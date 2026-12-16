using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>What a section stands against a moment about one direction: where its outside begins to flow, where all of it does, and how stiff it is before.</summary>
    public readonly struct SectionYield
    {
        public SectionYield(double first, double full, double rigidity, double hardening)
        {
            First = first;
            Full = full;
            Rigidity = rigidity;
            Hardening = hardening;
        }

        /// <summary>S·σ_y and Z·σ_y (N·m); for a twist W_t·τ_y and 4/3 of it.</summary>
        public double First { get; }

        public double Full { get; }

        /// <summary>E·I, or G·J (N·m²), and what is left of it once it flows.</summary>
        public double Rigidity { get; }

        public double Hardening { get; }

        /// <summary>The moment at a curvature: an elastic core between flowing sides, (1 − η)·Z·σ_y·(1 − (1 − S/Z)·(κ_y/κ)²) + η·E·I·κ.</summary>
        public double MomentAt(double curvature)
        {
            double yields = First / Rigidity;
            if (curvature <= yields) return Rigidity * curvature;
            double core = yields / curvature;
            return (1 - Hardening) * Full * (1 - (1 - First / Full) * core * core) + Hardening * Rigidity * curvature;
        }

        /// <summary>The curvature a moment takes (1/m).</summary>
        public double CurvatureAt(double moment)
        {
            if (moment <= First) return moment / Rigidity;
            double lo = First / Rigidity, hi = Math.Max(2 * lo, moment / (Hardening * Rigidity));
            for (int i = 0; i < 48; i++)
            {
                double mid = (lo + hi) / 2;
                if (MomentAt(mid) < moment) lo = mid;
                else hi = mid;
            }

            return (lo + hi) / 2;
        }

        /// <summary>What of it stays when the moment goes.</summary>
        public double SetAt(double moment) => moment <= First ? 0 : CurvatureAt(moment) - moment / Rigidity;
    }

    /// <summary>
    /// [canli-hasar] A part's bend gathered in one hinge: how far the whole of it that flows turns, by the moment at its hardest place. The
    /// moment falls away on both sides as it did when it began to flow, so the bend that stays, ∫κ_p dx, is a function of the hinge's
    /// moment alone. It stiffens as the material does and ends where the section parts.
    /// </summary>
    public sealed class BendLaw
    {
        private const int Steps = 96, Between = 8;
        private readonly double[] _moments = new double[Steps + 1], _turns = new double[Steps + 1];
        private readonly IReadOnlyList<(double At, double Share, SectionYield Yield)> _along;
        private readonly double _outer;

        /// <summary>Along the part: each section's place (m), its share of the hinge's moment, and what it stands.</summary>
        public BendLaw(IReadOnlyList<(double At, double Share, SectionYield Yield)> along, int hinge, StructuralMaterial material)
        {
            _along = along;
            Hinge = along[hinge].Yield;
            At = along[hinge].At;
            double last = Hinge.Full * material.Ultimate / material.Yield;
            for (int i = 0; i <= Steps; i++)
            {
                _moments[i] = Hinge.First + (last - Hinge.First) * i / Steps;
                _turns[i] = TurnAt(_moments[i]);
            }

            _outer = material.Yield / material.E * Hinge.Rigidity / Hinge.First;   // how far its outside is from the middle, by σ_y = M·c/I
        }

        public SectionYield Hinge { get; }
        public double At { get; }

        /// <summary>Where it parts: the moment (N·m) and how far it has bent by then (rad).</summary>
        public double LastMoment => _moments[Steps];

        public double LastTurn => _turns[Steps];

        /// <summary>The bend that stays at a moment of the hinge (rad).</summary>
        public double TurnAt(double moment)
        {
            double sum = 0;
            for (int i = 0; i + 1 < _along.Count; i++)
            {
                var (a, b) = (_along[i], _along[i + 1]);
                double least = Math.Min(a.Yield.First, b.Yield.First);
                if (Math.Max(a.Share, b.Share) * moment <= least) continue;
                double dx = (b.At - a.At) / Between;
                for (int k = 0; k < Between; k++)
                {
                    double t = (k + 0.5) / Between, m = moment * (a.Share + (b.Share - a.Share) * t);
                    if (!(m > 0)) continue;
                    var y = new SectionYield(a.Yield.First + (b.Yield.First - a.Yield.First) * t, a.Yield.Full + (b.Yield.Full - a.Yield.Full) * t, a.Yield.Rigidity + (b.Yield.Rigidity - a.Yield.Rigidity) * t, a.Yield.Hardening);
                    sum += y.SetAt(m) * dx;
                }
            }

            return sum;
        }

        /// <summary>The moment that bends it further once it has bent so far.</summary>
        public double MomentAt(double turn)
        {
            if (!(turn > _turns[0])) return _moments[0];
            int i = Array.BinarySearch(_turns, turn);
            if (i >= 0) return _moments[i];
            i = ~i;
            if (i > Steps) return _moments[Steps];
            double span = _turns[i] - _turns[i - 1];
            return span > 0 ? _moments[i - 1] + (_moments[i] - _moments[i - 1]) * (turn - _turns[i - 1]) / span : _moments[i];
        }

        /// <summary>The strain at the hinge's outside once it has bent so far.</summary>
        public double StrainAt(double turn) => Hinge.CurvatureAt(MomentAt(turn)) * _outer;

        /// <summary>
        /// How the bend lies along the part, for its picture: from where to where about the hinge (m), and at even steps between the two how much of the
        /// turn is made by there (0 … 1). Taken where the metal has stiffened half way: nearer the hinge before, wider after.
        /// </summary>
        public (double From, double To, double[] Turned) Spread(int steps)
        {
            double moment = (Hinge.First + LastMoment) / 2, from = 0, to = 0;
            const int fine = 400;
            double lo = _along[0].At, hi = _along[_along.Count - 1].At;
            var set = new double[fine];
            for (int i = 0, k = 0; i < fine; i++)
            {
                double at = lo + (hi - lo) * (i + 0.5) / fine;
                while (k + 2 < _along.Count && _along[k + 1].At < at) k++;
                var (a, b) = (_along[k], _along[k + 1]);
                double t = b.At > a.At ? (at - a.At) / (b.At - a.At) : 0;
                set[i] = Math.Max(0, (a.Yield.SetAt(moment * a.Share) + (b.Yield.SetAt(moment * b.Share) - a.Yield.SetAt(moment * a.Share)) * t));
                if (set[i] > 0) (from, to) = (Math.Min(from, at - At), Math.Max(to, at - At));
            }

            var turned = new double[steps + 1];
            double all = set.Sum(), so = 0;
            for (int i = 0, k = 0; i <= steps; i++)
            {
                double at = At + from + (to - from) * i / steps;
                while (k < fine && lo + (hi - lo) * (k + 0.5) / fine <= at + 1e-12) so += set[k++];
                turned[i] = all > 0 ? so / all : i * 1.0 / steps;
            }

            (turned[0], turned[steps]) = (0, 1);
            return (from, to, turned);
        }

        /// <summary>How far on each side of the hinge it flows before it parts (m): this hinge's own bend, no other's.</summary>
        public (double Before, double After) Reach
        {
            get
            {
                double before = 0, after = 0;
                foreach (var (at, share, yield) in _along)
                {
                    if (share * LastMoment <= yield.First) continue;
                    before = Math.Max(before, At - at);
                    after = Math.Max(after, at - At);
                }

                return (before, after);
            }
        }
    }

    /// <summary>
    /// [canli-hasar] Where a bend is on its law. The first bend follows it; bent back, the metal flows again once its moment has gone
    /// down by twice what it first flowed at, along the law drawn twice as large from where it turned (Masing), until it is back on it on the
    /// other side: a wire straightened gives way before it is straight.
    /// </summary>
    public sealed class BendState
    {
        /// <summary>The least turn back that is one (rad).</summary>
        private const double Swing = 2e-4;

        private readonly BendLaw _law;
        private int _way = 1;
        private double _turn, _moment, _most;                // where it is, the moment that takes it further the way it last went, and the farthest it has been
        private readonly List<(double Turn, double Moment)> _turned = new List<(double, double)>();   // where it turned back, the outer bends first; none: on the law itself

        public BendState(BendLaw law, double turn = 0)
        {
            _law = law;
            _turn = _most = turn;
            _moment = law.MomentAt(turn);
        }

        /// <summary>The moments it flows at, one way and the other (N·m; the second is negative).</summary>
        public (double Forth, double Back) Stands
        {
            get
            {
                double first = _law.Hinge.First, other = _moment - _way * 2 * first;
                double back = _way > 0 ? Math.Min(other, -0.02 * first) : _moment, forth = _way > 0 ? _moment : Math.Max(other, 0.02 * first);
                return (forth, back);
            }
        }

        /// <summary>It is bent to here now (rad).</summary>
        public void Go(double turn)
        {
            double by = turn - _turn;
            if (by == 0) return;
            int way = Math.Sign(by);
            if (way != _way && Math.Abs(by) < Swing) return;   // what it swung back as it was caught
            if (way != _way) _turned.Add((_turn, _moment));
            (_turn, _way) = (turn, way);
            if (way * turn >= _most)
            {
                // as far as it has been, either way: back on the law
                _most = way * turn;
                _turned.Clear();
            }

            // past where it turned back before, a smaller bend within a larger is over: the larger goes on (Madelung)
            while (_turned.Count > 1 && way * turn >= way * _turned[_turned.Count - 2].Turn) _turned.RemoveRange(_turned.Count - 2, 2);
            _moment = _turned.Count == 0 ? way * _law.MomentAt(Math.Max(0, way * turn)) : _turned[_turned.Count - 1].Moment + way * 2 * _law.MomentAt(Math.Abs(turn - _turned[_turned.Count - 1].Turn) / 2);
        }
    }
}
