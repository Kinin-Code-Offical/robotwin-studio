using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yapisma] The glued face between two parts as cells, each holding what its bit of glue holds. The parts are stiff: a load moves one against
    /// the other by a shift and a turn, so a cell is stretched by where it lies. It pulls back in proportion until it reaches what the glue bears,
    /// (σ/Pull)² + (τ/Slide)² = 1, then less and less until it has taken the energy that parting takes, and is gone; pressed, the parts bear on
    /// each other whether the glue holds or not. A pull at the end of a lever therefore opens the edge first and what is left has to carry on alone.
    /// Parting takes its time and its energy: more load than the face can carry only speeds the two parts away from each other, as heavy as they are
    /// (<see cref="Between"/>), so a short blow has to bring what the glue takes, and a weight just too heavy comes off slowly.
    /// </summary>
    public sealed class BondPatch
    {
        /// <summary>A bit of the glued face, in the held part's frame.</summary>
        public struct Cell
        {
            public Vec3 At;
            /// <summary>Out of the holder into the held part.</summary>
            public Vec3 Normal;
            public double Area;                    // m², of glue
            public double Stiff, SlideStiff;       // Pa/m, with what the two parts give behind it
            public double Pull, Slide;             // Pa
            public double OpenEnergy, SlideEnergy; // J/m²
            /// <summary>How much of it is lost: 0 whole, 1 gone.</summary>
            public double Lost;
            internal bool Shut;
        }

        public enum Parting { None, Pulled, Slid, Peeled }

        private const int Passes = 40;       // of one step; what is still on its way goes on in the next
        private readonly Cell[] _cells;
        private readonly double[] _k = new double[36], _whole = new double[36], _shift = new double[6];
        private readonly double[] _least = new double[6];
        private double[]? _gives;            // how a push at its middle moves one part against the other
        private double[]? _heavy;            // what a shift and a turn of one part against the other have to move, where the parts are given
        private readonly double[] _at = new double[6], _speed = new double[6], _pushed = new double[6], _load = new double[6];
        private readonly double[] _fast = new double[36];   // the whole face's factors with the parts' inertia
        private double _quick, _fastFor;     // rad/s of the whole face; the step its factors are of
        private readonly double[] _each = new double[6];    // how near a unit of each force and moment brings its hardest bit
        private bool _begun, _set, _easy;    // _easy: the load is far below what it bears, and it stands as that load leaves it
        private double _used, _soft = 1;

        public BondPatch(IReadOnlyList<Cell> cells)
        {
            _cells = new Cell[cells.Count];
            Vec3 middle = Vec3.Zero;
            for (int i = 0; i < _cells.Length; i++)
            {
                _cells[i] = cells[i];
                Area += cells[i].Area;
                middle += cells[i].At * cells[i].Area;
                Strongest += Math.Max(cells[i].Pull, cells[i].Slide) * cells[i].Area;
                Straight += cells[i].Pull * cells[i].Area;
            }

            Middle = Area > 0 ? middle / Area : Vec3.Zero;
            foreach (var c in _cells) _begun |= c.Lost > 0;
            Gather(_whole);
            Holds = _cells.Length > 2 && Factor(_whole, null);
            for (int i = 0; i < 6; i++) _least[i] = _whole[i * 7] * _whole[i * 7] * 1e-9;
            for (int i = 0; i < 6 && Holds; i++)
            {
                Array.Clear(_shift, 0, 6);
                _shift[i] = 1;
                Solve(_whole, _shift);
                _each[i] = Hardest(false);
            }
        }

        public IReadOnlyList<Cell> Cells => _cells;

        /// <summary>Whether it can hold a load from any side at all: three bits not in a line.</summary>
        public bool Holds { get; }

        /// <summary>The middle of the glued face (the held part's frame), which the moments are taken about.</summary>
        public Vec3 Middle { get; }

        /// <summary>The area of glue (m²).</summary>
        public double Area { get; }

        /// <summary>The most it could carry with every bit at its best (N).</summary>
        public double Strongest { get; }

        /// <summary>What it bears pulled straight off (N).</summary>
        public double Straight { get; }

        /// <summary>How near its hardest bit is to giving: 1, it begins.</summary>
        public double Used
        {
            get
            {
                if (!_easy) return _used;
                Array.Copy(_load, _shift, 6);
                Solve(_whole, _shift);
                return Hardest(true) / _soft;
            }
            private set => _used = value;
        }

        /// <summary>The share of the face that has parted.</summary>
        public double Open { get; private set; }

        /// <summary>The share of what it held that is lost.</summary>
        public double Weaker { get; private set; }

        /// <summary>What began it.</summary>
        public Parting Began { get; private set; }

        public bool Gone { get; private set; }

        /// <summary>What parting has taken so far (J).</summary>
        public double Spent { get; private set; }

        /// <summary>
        /// The two parts the glue is between, in the held part's frame: each one's mass (0: it does not move), the inverse of its inertia about its centre, its centre.
        /// </summary>
        public void Between(params (double Mass, Mat3 Turns, Vec3 Centre)[] parts)
        {
            // how a force and a moment at the middle of the face move the one against the other
            var gives = new double[36];
            foreach (var (mass, turns, centre) in parts)
            {
                if (!(mass > 0) || !double.IsFinite(mass)) continue;
                Vec3 r = Middle - centre;
                for (int j = 0; j < 6; j++)
                {
                    Vec3 e = j % 3 == 0 ? Vec3.UnitX : j % 3 == 1 ? Vec3.UnitY : Vec3.UnitZ, turn = turns * (j < 3 ? r.Cross(e) : e), shift = turn.Cross(r) + (j < 3 ? e / mass : Vec3.Zero);
                    gives[j] += shift.X;
                    gives[6 + j] += shift.Y;
                    gives[12 + j] += shift.Z;
                    gives[18 + j] += turn.X;
                    gives[24 + j] += turn.Y;
                    gives[30 + j] += turn.Z;
                }
            }

            (_heavy, _gives, _fastFor) = (null, (double[])gives.Clone(), 0);
            if (!Factor(gives, null))
            {
                _gives = null;
                return;
            }

            var heavy = new double[36];
            var one = new double[6];
            for (int j = 0; j < 6; j++)
            {
                Array.Clear(one, 0, 6);
                one[j] = 1;
                Solve(gives, one);
                for (int i = 0; i < 6; i++) heavy[6 * i + j] = one[i];
            }

            _heavy = heavy;
            _quick = 0;
            Gather(_k);
            for (int i = 0; i < 6; i++) _quick = Math.Max(_quick, Math.Sqrt(_k[i * 7] / heavy[i * 7]));
        }

        /// <summary>The energy (J) with which a blow (its impulse, N·s and N·m·s about the middle) would send the two parts from each other were there no glue.</summary>
        public double Brings(Vec3 impulse, Vec3 turning)
        {
            if (_gives == null) return 0;
            Span<double> p = stackalloc double[6] { impulse.X, impulse.Y, impulse.Z, turning.X, turning.Y, turning.Z };
            double sum = 0;
            for (int i = 0; i < 6; i++)
                for (int j = 0; j < 6; j++) sum += p[i] * _gives[6 * i + j] * p[j];
            return sum / 2;
        }

        /// <summary>
        /// As <see cref="Carry(Vec3, Vec3, double, out bool)"/> over <paramref name="dt"/> seconds, with the parts' own inertia: what the face cannot carry moves them apart
        /// for as long as it lasts. <paramref name="heavier"/>: how many times as heavy they are against each other while something else holds one of them.
        /// </summary>
        public bool Carry(Vec3 force, Vec3 moment, double strength, double dt, double heavier, out bool moving)
        {
            if (_heavy == null || !(dt > 0)) return Carry(force, moment, strength, out moving);
            moving = false;
            if (Gone) return false;
            strength = Math.Max(1e-6, strength);
            if (!_begun)
            {
                double near = (_each[0] * Math.Abs(force.X) + _each[1] * Math.Abs(force.Y) + _each[2] * Math.Abs(force.Z) + _each[3] * Math.Abs(moment.X) + _each[4] * Math.Abs(moment.Y) + _each[5] * Math.Abs(moment.Z)) / strength;
                if (near < 0.4)
                {
                    (_easy, _set, _soft) = (true, true, strength);
                    Keep();
                    return true;
                }

                if (_easy)
                {
                    Array.Copy(_load, _at, 6);
                    Solve(_whole, _at);
                    Array.Clear(_speed, 0, 6);
                    _easy = false;
                }
            }

            Keep();
            void Keep() => (_load[0], _load[1], _load[2], _load[3], _load[4], _load[5]) = (force.X, force.Y, force.Z, moment.X, moment.Y, moment.Z);

            if (!_set)
            {
                // a load that was there before the first step is borne at rest, not dropped on the glue
                _set = true;
                var (was, begun) = ((Cell[])_cells.Clone(), _begun);
                if (AtRest(force, moment, strength, 50 * Passes, out moving, out bool settled) && settled) Array.Copy(_shift, _at, 6);
                else
                {
                    // too much for it: from whole, and as fast as the load goes
                    Array.Copy(was, _cells, was.Length);
                    (Gone, _begun, Began) = (false, begun, Parting.None);
                }
            }

            int parts = _begun ? 8 : _quick * dt < 20 ? 4 : 1;
            double h = dt / parts, per = (_begun || parts > 1 ? Math.Max(1, heavier) : 1) / (h * h);   // (a stiff whole face follows its load whatever they weigh)
            for (int part = 0; part < parts; part++)
            {
                for (int i = 0; i < 6; i++)
                {
                    double v = _load[i];
                    for (int j = 0; j < 6; j++) v += _heavy[6 * i + j] * per * (_at[j] + h * _speed[j]);
                    _pushed[i] = v;
                }

                for (int pass = 0; pass < Passes; pass++)
                {
                    var k = _begun ? _k : _fast;
                    if (_begun || _fastFor != per)
                    {
                        Gather(k);
                        for (int i = 0; i < 6; i++)
                            for (int j = 0; j <= i; j++) k[6 * i + j] += _heavy[6 * i + j] * per;
                        if (!Factor(k, null)) return true;
                        if (!_begun) _fastFor = per;
                    }

                    Array.Copy(_pushed, _shift, 6);
                    Solve(k, _shift);
                    if (!Stretch(strength)) break;
                    moving = true;
                }

                for (int i = 0; i < 6; i++) (_speed[i], _at[i]) = ((_shift[i] - _at[i]) / h, _shift[i]);
                if (!moving) continue;
                Gather(_k);
                if (Factor(_k, _least)) continue;
                (Gone, Open, Weaker, Used) = (true, 1, 1, Math.Max(1, Used));
                return false;
            }

            return true;
        }

        /// <summary>
        /// The load on the held part, all but the glue's own, about <see cref="Middle"/> (its frame), on a glue as strong as <paramref name="strength"/> says (1: cold).
        /// False: nothing holds it any more. <paramref name="moving"/>: some of it gave in this call, and more may under the same load.
        /// </summary>
        public bool Carry(Vec3 force, Vec3 moment, double strength, out bool moving) => AtRest(force, moment, strength, Passes, out moving, out _);

        private bool AtRest(Vec3 force, Vec3 moment, double strength, int passes, out bool moving, out bool settled)
        {
            moving = settled = false;
            if (Gone) return false;
            strength = Math.Max(1e-6, strength);
            for (int pass = 0; pass < passes; pass++)
            {
                if (_begun)
                {
                    Gather(_k);
                    if (!Factor(_k, _least))
                    {
                        (Gone, Open, Weaker, Used) = (true, 1, 1, Math.Max(1, Used));
                        return false;
                    }
                }

                (_shift[0], _shift[1], _shift[2], _shift[3], _shift[4], _shift[5]) = (force.X, force.Y, force.Z, moment.X, moment.Y, moment.Z);
                Solve(_begun ? _k : _whole, _shift);
                if (!Stretch(strength))
                {
                    settled = true;
                    return true;
                }

                moving = true;
            }

            return true;
        }

        /// <summary>How near the hardest bit of the whole face is to giving at the shift found (cold); <paramref name="pressed"/>: what is pressed together does not count as pulled.</summary>
        private double Hardest(bool pressed)
        {
            Vec3 by = new Vec3(_shift[0], _shift[1], _shift[2]), turn = new Vec3(_shift[3], _shift[4], _shift[5]);
            double most = 0;
            foreach (ref readonly var c in _cells.AsSpan())
            {
                var d = by + turn.Cross(c.At - Middle);
                double away = d.Dot(c.Normal), p = (pressed ? Math.Max(0, away) : away) * c.Stiff / c.Pull, q = c.SlideStiff / c.Slide;
                most = Math.Max(most, p * p + (d - c.Normal * away).LengthSquared * q * q);
            }

            return Math.Sqrt(most);
        }

        /// <summary>Each cell at the shift found; true while one gives or opens and shuts, so that the others have to take over.</summary>
        private bool Stretch(double strength)
        {
            Vec3 by = new Vec3(_shift[0], _shift[1], _shift[2]), turn = new Vec3(_shift[3], _shift[4], _shift[5]);
            double most = 0, open = 0, left = 0;
            int hardest = -1;
            bool again = false;
            for (int i = 0; i < _cells.Length; i++)
            {
                ref var c = ref _cells[i];
                var d = by + turn.Cross(c.At - Middle);
                double away = d.Dot(c.Normal), slid = (d - c.Normal * away).LengthSquared;
                bool shut = away < 0;
                if (shut != c.Shut)
                {
                    c.Shut = shut;
                    again |= c.Lost > 0;
                }

                away = Math.Max(0, away);
                double p = away * c.Stiff / (c.Pull * strength), q = c.SlideStiff / (c.Slide * strength), e2 = p * p + slid * q * q;
                if (c.Lost < 1 && e2 > most) (most, hardest) = (e2, i);
                if (e2 > 1 && c.Lost < 1)
                {
                    double e = Math.Sqrt(e2), un = c.Stiff * away * away, us = c.SlideStiff * slid, share = un / (un + us);
                    double energy = strength / (share / c.OpenEnergy + (1 - share) / c.SlideEnergy);
                    double end = Math.Max(1 + 1e-6, 2 * energy * e2 / (un + us));   // how far it goes, where it began being 1
                    double lost = e >= end ? 1 : end * (e - 1) / (e * (end - 1));
                    if (lost > c.Lost + 1e-9)
                    {
                        // along the falling line the energy goes evenly with the way: from where it was left to here
                        double was = end / (end - c.Lost * (end - 1)), now = Math.Min(e, end);
                        Spent += c.Area * energy * strength * Math.Max(0, now - was) / (end - 1);
                        again |= lost > c.Lost + 1e-7;
                        c.Lost = lost;
                        if (!_begun)
                        {
                            _begun = true;
                            again = true;
                        }
                    }
                }

                if (c.Lost >= 1) open += c.Area;
                left += (1 - c.Lost) * c.Area;
            }

            Used = Math.Sqrt(most);
            (Open, Weaker) = (open / Area, 1 - left / Area);
            if (_begun && Began == Parting.None && hardest >= 0)
            {
                ref var c = ref _cells[hardest];
                var d = by + turn.Cross(c.At - Middle);
                double away = Math.Max(0, d.Dot(c.Normal)), un = c.Stiff * away * away, us = c.SlideStiff * (d - c.Normal * d.Dot(c.Normal)).LengthSquared;
                double even = Math.Max(0, by.Dot(c.Normal));
                Began = us > un ? Parting.Slid : even >= 0.5 * away ? Parting.Pulled : Parting.Peeled;
            }

            return again;
        }

        /// <summary>The face's stiffness against a shift and a turn: force and moment = K × (shift, turn).</summary>
        private void Gather(double[] k)
        {
            Array.Clear(k, 0, 36);
            foreach (ref readonly var c in _cells.AsSpan())
            {
                double hold = 1 - c.Lost, n = c.Area * c.Stiff * (c.Shut ? 1 : hold), s = c.Area * c.SlideStiff * hold;
                if (n <= 0 && s <= 0) continue;
                // the traction of a stretch: s of it, and n − s more of what lies along the normal
                Vec3 r = c.At - Middle, w = r.Cross(c.Normal);
                double m = n - s;
                Outer(k, c.Normal, w, m);
                double rr = r.LengthSquared;
                k[0] += s;
                k[7] += s;
                k[14] += s;
                k[21] += s * (rr - r.X * r.X);
                k[28] += s * (rr - r.Y * r.Y);
                k[35] += s * (rr - r.Z * r.Z);
                k[6 * 4 + 3] -= s * r.X * r.Y;
                k[6 * 5 + 3] -= s * r.X * r.Z;
                k[6 * 5 + 4] -= s * r.Y * r.Z;
                // the force of a turn, turn × r, and the moment of a shift, r × shift
                k[6 * 3 + 1] -= s * r.Z;
                k[6 * 3 + 2] += s * r.Y;
                k[6 * 4 + 0] += s * r.Z;
                k[6 * 4 + 2] -= s * r.X;
                k[6 * 5 + 0] -= s * r.Y;
                k[6 * 5 + 1] += s * r.X;
            }
        }

        private static void Outer(double[] k, Vec3 n, Vec3 w, double m)
        {
            Span<double> v = stackalloc double[6] { n.X, n.Y, n.Z, w.X, w.Y, w.Z };
            for (int i = 0; i < 6; i++)
                for (int j = 0; j <= i; j++) k[6 * i + j] += m * v[i] * v[j];
        }

        /// <summary>Cholesky, in the lower half; false where a direction holds next to nothing any more.</summary>
        private static bool Factor(double[] k, double[]? least)
        {
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j <= i; j++)
                {
                    double v = k[6 * i + j];
                    for (int m = 0; m < j; m++) v -= k[6 * i + m] * k[6 * j + m];
                    if (i != j) k[6 * i + j] = v / k[6 * j + j];
                    else
                    {
                        double floor = least != null ? least[i] : k[7 * i] * 1e-9;
                        if (!(v > floor) || !(v > 0)) return false;
                        k[7 * i] = Math.Sqrt(v);
                    }
                }
            }

            return true;
        }

        private static void Solve(double[] l, double[] x)
        {
            for (int i = 0; i < 6; i++)
            {
                double v = x[i];
                for (int m = 0; m < i; m++) v -= l[6 * i + m] * x[m];
                x[i] = v / l[7 * i];
            }

            for (int i = 5; i >= 0; i--)
            {
                double v = x[i];
                for (int m = i + 1; m < 6; m++) v -= l[6 * m + i] * x[m];
                x[i] = v / l[7 * i];
            }
        }
    }
}
