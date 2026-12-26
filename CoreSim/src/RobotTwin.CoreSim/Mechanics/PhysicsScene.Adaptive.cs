using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[adaptif-adim] How a scene picks its substeps.</summary>
    public enum StepMode
    {
        /// <summary>Every body at <see cref="PhysicsScene.MaxSubstep"/> (and what the CCD guard and a flexible body add).</summary>
        Fixed,

        /// <summary>Each body at the substep its own error estimate allows (<see cref="PhysicsScene.Tolerance"/>).</summary>
        Adaptive,
    }

    public sealed partial class SceneBody
    {
        /// <summary>
        /// [adaptif-adim] The longest substep the error estimate lets this body take in the next step (s); NaN until it has
        /// been measured (it takes the scene's fixed one).
        /// </summary>
        public double AdaptiveLimit { get; internal set; } = double.NaN;

        /// <summary>[adaptif-adim] The last step's error estimate (m/s): the position error its substeps gather in a second.</summary>
        public double AdaptiveError { get; internal set; }

        internal double AdaptiveH;
        internal int AdaptiveSamples;
        internal bool AdaptiveHasA;
        internal Vec3 AdaptiveV, AdaptiveW, AdaptiveA, AdaptiveAl;
    }

    /// <summary>
    /// [adaptif-adim] Adaptive substeps. Each body's error is estimated from its motion: a, its velocity's change over the
    /// step (contacts and joints in it) a second, and ȧ, how much a changed from the step before. Semi-implicit Euler moves
    /// a body by its velocity at the substep's end, so its position runs ahead by ½·h·|a| a second; and it takes a as
    /// constant over the substep, so its velocity misses ½·h²·|ȧ| a substep, which over a second moves it by ¼·h·|ȧ|.
    /// Their sum, its turning's at its radius added, is the error the tolerance bounds: the position error the body
    /// gathers in a second (m/s). Both go as h (the method is of the first order), so step doubling would halve it. Over
    /// a whole step the solver's own scatter between substeps (a jointed body's few µm/s) averages out: measured from one
    /// substep to the next it grows as 1/h, and a finer substep would only have measured more of it.
    /// <para>
    /// Above the tolerance the next step's substep shrinks at once by the ratio (down to <see cref="MinSubstep"/>); under
    /// half of it, it grows by the ratio, at most twice; between, it stays. Under 1 g a body in free fall gathers 2.5 mm/s
    /// at the fixed 0.5 ms: the default tolerance (3 mm/s) keeps it there. The estimate is measured a posteriori, from the
    /// step just taken (no step is solved twice): an impact is met at the substep the body had, the steps after it finer.
    /// The sequence depends only on the state, so a run repeats exactly.
    /// </para>
    /// <para>
    /// A body that touches something, is near the ground or a fixed body, or is joined (a joint, a weld, a wire, a
    /// coupling) keeps at most the fixed substep: contacts and joints are springs tuned to it (<see cref="ContactHertz"/>
    /// is held under half of the substep's rate), and a coarser one makes them softer, which no truncation estimate
    /// sees (at 1 ms a box on a 20° steel ramp slid a fifth as far). Only a body in free flight takes longer substeps.
    /// The bodies' substeps are the multi-rate islands' (<see cref="MultiRate"/>): each island at its most demanding body's.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>[adaptif-adim] Fixed (default: the substeps as they always were) or adaptive.</summary>
        public StepMode StepMode { get; set; } = StepMode.Fixed;

        /// <summary>[adaptif-adim] The error an adaptive step allows (m/s: the position error it may gather in a second).</summary>
        public double Tolerance { get; set; } = DefaultTolerance;

        /// <summary>[adaptif-adim] The default tolerance: 3 mm/s (a free fall under 1 g keeps the fixed 0.5 ms).</summary>
        public const double DefaultTolerance = 3e-3;

        /// <summary>[adaptif-adim] The shortest substep an adaptive step takes (s).</summary>
        public double MinSubstep { get; set; } = 2e-5;

        /// <summary>[adaptif-adim] The shortest and the longest substep any moving body took in the last step (s); 0 before one.</summary>
        public double LastFinestSubstep { get; private set; }

        public double LastCoarsestSubstep { get; private set; }

        /// <summary>[adaptif-adim] The largest error estimate of the last step (m/s), and its body (id).</summary>
        public double LastStepError { get; private set; }

        public string LastStepErrorBody { get; private set; } = string.Empty;

        private bool[] _heldFixed = Array.Empty<bool>();

        /// <summary>The longest substep a body may take (s): its own limit (a flexible body's pieces) and its error's.</summary>
        private double LimitOf(SceneBody b)
        {
            double own = Math.Min(Math.Min(b.SubstepLimit, b.TurnLimit), Math.Min(b.PairLimit, b.LoadLimit));
            return StepMode != StepMode.Adaptive || double.IsNaN(b.AdaptiveLimit) ? own : Math.Min(own, b.AdaptiveLimit);
        }

        /// <summary>
        /// The coarse substeps of an adaptive step: as long as the longest any moving body may take (the islands that need
        /// shorter ones take several in each), the fixed count while none has been measured.
        /// </summary>
        private int AdaptiveCoarse(double dt, int n)
        {
            double longest = 0;
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || Asleep(i)) continue;
                if (double.IsNaN(b.AdaptiveLimit)) return n;
                longest = Math.Max(longest, Math.Min(b.SubstepLimit, b.AdaptiveLimit));
            }

            if (longest <= 0) return n;
            return Math.Max(1, (int)Math.Ceiling(dt / longest - 1e-9));
        }

        /// <summary>The step begins: each body's estimate starts from its velocity now.</summary>
        private void AdaptiveBegin()
        {
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (_mends && SitsOut(b)) continue;   // [kirbac-geri]
                b.AdaptiveSamples = 0;
                b.AdaptiveV = b.Velocity;
                b.AdaptiveW = b.AngularVelocity;
                if (b.IsStatic || Asleep(i)) b.AdaptiveHasA = false;   // woken, it starts afresh
            }

            if (_mends) return;
            LastFinestSubstep = 0;
            LastCoarsestSubstep = 0;
        }

        /// <summary>A substep ended: the substep each moving body took.</summary>
        private void AdaptiveSample(double h)
        {
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || Asleep(i)) continue;
                b.AdaptiveH = h;
                b.AdaptiveSamples++;
                if (LastFinestSubstep == 0 || h < LastFinestSubstep) LastFinestSubstep = h;
                if (h > LastCoarsestSubstep) LastCoarsestSubstep = h;
            }
        }

        /// <summary>The step ended: each moving body's substep for the next one, from its error and what holds it to the fixed one.</summary>
        private void AdaptiveEnd(double dt)
        {
            int count = Bodies.Count;
            HeldToFixed(count, dt);
            double fixedH = MaxSubstep / Math.Max(1e-9, _clock), tol = Math.Max(1e-12, Tolerance);
            double floor = Math.Max(1e-7, Math.Min(MinSubstep, fixedH));
            LastStepError = 0;
            LastStepErrorBody = string.Empty;
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || Asleep(i) || b.AdaptiveSamples == 0) continue;
                double h = b.AdaptiveH, next = double.IsNaN(b.AdaptiveLimit) ? h : Math.Max(h, b.AdaptiveLimit);   // within the band: as it was
                var a = (b.Velocity - b.AdaptiveV) / dt;
                var al = (b.AngularVelocity - b.AdaptiveW) / dt;
                double r = b.EffectiveShape?.BoundingRadius ?? 0.05;
                double acc = a.Length + r * al.Length;
                double jerk = b.AdaptiveHasA ? ((a - b.AdaptiveA).Length + r * (al - b.AdaptiveAl).Length) / dt : 0;
                b.AdaptiveA = a;
                b.AdaptiveAl = al;
                b.AdaptiveHasA = true;
                double e = h * (0.5 * acc + 0.25 * jerk);
                b.AdaptiveError = e;
                if (e > tol) next = h * 0.9 * tol / e;
                else if (e < 0.5 * tol) next = e > 0 ? h * Math.Min(2, 0.9 * tol / e) : 2 * h;
                double cap = _heldFixed[i] ? fixedH : dt;
                b.AdaptiveLimit = Math.Max(floor, Math.Min(cap, next));
                if (b.AdaptiveError > LastStepError)
                {
                    LastStepError = b.AdaptiveError;
                    LastStepErrorBody = b.Id ?? string.Empty;
                }
            }
        }

        /// <summary>
        /// Which bodies keep at most the fixed substep: those that touched something in the step, are joined to anything, or
        /// can reach the ground or a fixed body within the next step (a moving one that can reach them shares their island).
        /// </summary>
        private void HeldToFixed(int count, double dt)
        {
            if (_heldFixed.Length < count) _heldFixed = new bool[Math.Max(count, 2 * _heldFixed.Length)];
            Array.Clear(_heldFixed, 0, count);
            void Hold(SceneBody? b)
            {
                if (b != null && b.Slot >= 0 && b.Slot < count) _heldFixed[b.Slot] = true;
            }

            foreach (var j in Joints)
                if (j.Enabled && !j.Broken)
                {
                    Hold(j.ChildBody);
                    Hold(j.ParentBody);
                }

            foreach (var o in Holds) Hold(o.Body);   // [yuk-cizelgesi]
            foreach (var t in Tethers)
            {
                Hold(t.A);
                Hold(t.B);
                foreach (var w in t.Wraps) Hold(w.Body);   // [tel-halka] and what it runs round or through
            }

            foreach (var c in Couplings)
            {
                Hold(c.A.ChildBody);
                Hold(c.A.ParentBody);
                Hold(c.B.ChildBody);
                Hold(c.B.ParentBody);
            }

            foreach (var g in _weldGroups)
                foreach (int m in g.Members)
                    if (m >= 0 && m < count) _heldFixed[m] = true;

            double fall = 0.5 * Gravity.Length * 4 * dt * dt;
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (_heldFixed[i] || b.IsStatic || Asleep(i)) continue;
                if (b.PeakContactForce > 0) { _heldFixed[i] = true; continue; }
                if (!b.Collides) continue;
                double reach = (b.EffectiveShape?.BoundingRadius ?? 0.05) + b.Velocity.Length * 2 * dt + fall + 0.005;
                if (GroundEnabled && b.Position.Z - reach <= GroundHeight(b.Position.X, b.Position.Y)) { _heldFixed[i] = true; continue; }
                for (int k = 0; k < count; k++)
                {
                    var o = Bodies[k];
                    if (k == i || !o.IsStatic || !o.Collides) continue;
                    double r = reach + (o.EffectiveShape?.BoundingRadius ?? 0.05) + o.Velocity.Length * 2 * dt;
                    if ((o.Position - b.Position).LengthSquared <= r * r)
                    {
                        _heldFixed[i] = true;
                        break;
                    }
                }
            }
        }
    }
}
