using System;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>
    /// [sessiz-kenar] An edge that bends nothing. After a discontinuity the solver starts again: two short steps of the
    /// backward Euler rule, a cautious third, and the pace climbs back. That is for what is integrated (a capacitor's
    /// voltage, a winding's current): its slope jumps with the edge, and what follows may be far quicker than the pace
    /// before. But what is integrated goes on from where it was, and if its slope is after the edge what it was before,
    /// nothing follows from the edge at all: the state and its slope are the whole future. A line of bits into a
    /// board's input, a chip select, an LED on a pin are such edges, and a serial line has 176 000 of them a second.
    ///
    /// So the state is kept at the edge, and after each of the two short steps the slopes are held against those before it. Where
    /// they agree within what a step may be off by, the part goes on at its pace, with the points it had before the edge: every
    /// unknown's are moved by its own jump, so the next steps are judged as if there had been no edge.
    ///
    /// What the edge began may still be on its way: a gate's ramp passes the threshold microseconds after its first corner, and
    /// until then no slope has changed. The first step taken so must therefore find every unknown where it was heading; if one is
    /// not there the step is thrown away and the edge is followed from the short step on, as any other.
    /// </summary>
    public sealed partial class AnalogSimulator
    {
        private double[] _edgeX = Array.Empty<double>(), _edgePrev = Array.Empty<double>(), _edgePrev2 = Array.Empty<double>();
        private double[] _shortPrev = Array.Empty<double>(), _shortPrev2 = Array.Empty<double>();

        /// <summary>Laid out with the solution itself, not where they are first used: parts are solved side by side.</summary>
        private void LayOutEdges()
        {
            _edgeX = new double[_size];
            _edgePrev = new double[_size];
            _edgePrev2 = new double[_size];
            _shortPrev = new double[_size];
            _shortPrev2 = new double[_size];
            _walked = new double[_size];
            _aimed = new double[_size];
        }

        /// <summary>The part's points before an edge that begins now, and the step it would have gone on at.</summary>
        private void KeepBeforeEdge(Part p, double pace)
        {
            p.Kept = false;
            if (!Options.ErrorControl || !Options.ErrorOnStates || p.Checked == null || p.HPrev <= 0 || p.HPrev2 <= 0) return;
            foreach (int k in p.Unknowns)
            {
                _edgeX[k] = _x[k];
                _edgePrev[k] = _xPrev[k];
                _edgePrev2[k] = _xPrev2[k];
            }

            p.EdgeTime = p.Time;
            p.EdgeH = p.HPrev;
            p.EdgeH2 = p.HPrev2;
            p.EdgePace = pace;
            p.Kept = true;
        }

        /// <summary>The unknown's slope at the edge, from the three points before it.</summary>
        private double SlopeBefore(Part p, int i)
        {
            double last = (_edgeX[i] - _edgePrev[i]) / p.EdgeH, earlier = (_edgePrev[i] - _edgePrev2[i]) / p.EdgeH2;
            return last + (last - earlier) * p.EdgeH / (p.EdgeH + p.EdgeH2);
        }

        /// <summary>After a short step: does all that is integrated go on as before the edge? Then the part goes on at its pace too.</summary>
        private bool GoesOnAsBefore(Part p)
        {
            if (!p.Kept || p.Checked is not { } check) return false;
            double h = p.HPrev, most = double.PositiveInfinity;
            var u = p.Unknowns;
            for (int c = 0; c < check.Length; c++)
            {
                byte kind = p.Kinds![c];
                if (kind == Following) continue;
                int i = u[check[c]];
                double off = Math.Abs((_x[i] - _xPrev[i]) / h - SlopeBefore(p, i));
                if (off * h <= (kind == Branch ? Options.CurrentTol : Options.VoltageTol) + 1e-9 * Math.Abs(_x[i])) continue;   // what the iteration leaves
                // what the new slope could come to within a step is a quarter of what the step may be off by
                most = Math.Min(most, 0.25 * (Options.ErrorRelTol * Math.Abs(_x[i]) + (kind == Branch ? Options.ErrorAbsTolBranch : Options.ErrorAbsTol)) / off);
            }

            if (!(most >= p.Stride(Options)))
            {
                p.Kept = p.StepsSinceDiscontinuity < 2;   // looked at once more after the second short step
                return false;
            }

            double since = p.Time - p.EdgeTime;
            p.ResumedAfter = p.StepsSinceDiscontinuity;
            p.ShortH = p.HPrev;
            p.ShortH2 = p.HPrev2;
            foreach (int k in u)
            {
                _shortPrev[k] = _xPrev[k];
                _shortPrev2[k] = _xPrev2[k];
                double jump = _x[k] - _edgeX[k] - SlopeBefore(p, k) * since;
                _xPrev[k] = _edgePrev[k] + jump;
                _xPrev2[k] = _edgePrev2[k] + jump;
            }

            p.HPrev = p.EdgeH + since;
            p.HPrev2 = p.EdgeH2;
            p.Kept = false;
            p.StepsSinceDiscontinuity = 3;
            p.ForceBackwardEuler = false;
            p.HNext = Math.Max(Options.MinStep, Math.Min(Math.Min(p.EdgePace, most), Options.MaxStep));
            return true;
        }

        /// <summary>
        /// The first step after an edge that bent nothing: is an unknown away from where its three points before were taking it, by
        /// more than a step may be off (or than the pace before the edge gave it: a third difference of allowed / (h³/2))?
        /// </summary>
        private bool Bent(Part p, double h)
        {
            if (p.Checked is not { } check) return false;
            var u = p.Unknowns;
            double h1 = p.HPrev, h2 = p.HPrev2, reach = h * (h + h1) * (h + h1 + h2);
            double share = Math.Max(1.0, Math.Min(12.0, 2 * reach / (h1 * h1 * h1)));
            for (int c = 0; c < check.Length; c++)
            {
                int i = u[check[c]];
                byte kind = p.Kinds![c];
                double d1 = (_x[i] - _xPrev[i]) / h1, d2 = (d1 - (_xPrev[i] - _xPrev2[i]) / h2) / (h1 + h2);
                double off = Math.Abs(_xNew[i] - _x[i] - h * d1 - h * (h + h1) * d2);
                double floor = kind == Integrated ? Options.ErrorAbsTol : kind == Branch ? Options.ErrorAbsTolBranch : Options.ErrorAbsTolFollowing;
                if (off > share * (Options.ErrorRelTol * Math.Max(Math.Abs(_xNew[i]), Math.Abs(_x[i])) + floor)) return true;
            }

            return false;
        }

        /// <summary>The edge is followed after all, from the short step after it: the points as they were then.</summary>
        private void FollowTheEdge(Part p)
        {
            foreach (int k in p.Unknowns)
            {
                _xPrev[k] = _shortPrev[k];
                _xPrev2[k] = _shortPrev2[k];
            }

            p.HPrev = p.ShortH;
            p.HPrev2 = p.ShortH2;
            p.StepsSinceDiscontinuity = p.ResumedAfter;
            p.ResumedAfter = 0;
            AfterShortStep(p);
        }
    }
}
