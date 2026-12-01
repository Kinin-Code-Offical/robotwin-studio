using System.Diagnostics;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [profil] Wall-clock seconds the rigid-body scene spent in each phase of its steps, summed since it was made: which
    /// part of the solver holds a world back (a flexible body's hundred pieces on stiff joints at fine substeps, a pile of
    /// contacts, a long joint chain). Read two of them apart to get the cost over that stretch.
    /// </summary>
    public sealed class ScenePhaseTimes
    {
        /// <summary>Collision, broad phase: every moving body's bounds and the sort along x.</summary>
        public double Bounds;

        /// <summary>Collision, the sweep and the narrow phase: the pairs whose bounds overlap and their contacts.</summary>
        public double Contacts;

        /// <summary>Constraint setup: the joints', tethers' and couplings' rows, the islands, the joint chains' systems.</summary>
        public double Setup;

        /// <summary>The solver's passes over the contacts and joints (with the joint chains' solves).</summary>
        public double Solve;

        /// <summary>Moving the bodies by their velocities.</summary>
        public double Integrate;

        /// <summary>The relaxation passes (with the joint chains refactored) and restitution.</summary>
        public double Relax;

        /// <summary>The joints' loads, breakage and reports after each substep.</summary>
        public double Finish;

        /// <summary>The rest of a step: forces, sleep, welded groups, the bodies' state for the solver.</summary>
        public double Other;

        /// <summary>Steps and substeps taken.</summary>
        public long Steps, Substeps;

        public double Total => Bounds + Contacts + Setup + Solve + Integrate + Relax + Finish + Other;

        public ScenePhaseTimes Copy() => (ScenePhaseTimes)MemberwiseClone();

        internal static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>[profil] Where the scene's steps went (see <see cref="ScenePhaseTimes"/>).</summary>
        public ScenePhaseTimes PhaseTimes { get; } = new ScenePhaseTimes();

        private long _phaseMark;

        /// <summary>[profil] The time since the last mark, as seconds, the mark moved to now.</summary>
        private double Lap()
        {
            long now = Stopwatch.GetTimestamp();
            double s = ScenePhaseTimes.Seconds(now - _phaseMark);
            _phaseMark = now;
            return s;
        }
    }
}
