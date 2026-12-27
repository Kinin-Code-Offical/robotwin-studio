using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [teker-kivrim] A rolling wheel turns on the spot for the least couple, a standing one only for as much as its whole tread rubs with. While it rolls its tread goes through the patch:
    /// a strip of it at y from the middle slips by ξ = y·ω/v of its way, and as long as that is little it does not slide, it gives, the more the farther it has come from the edge where it
    /// was laid down. What it pulls with is μ·p·(1 − (1 − ξ/ξk)²), ξk = μ·a/R at which the last of it slides (F. W. Carter, Proc. R. Soc. A 112, 1926, 151; a half the patch's
    /// length), so across the tread the couple is the whole one by 4u/3 − u²/2, and past u = 1 by 1 − 1/(6u²), u the slip at its edge of ξk.
    /// <para>
    /// Held as it is while it stands, a robot on two wheels went straight on with 60 of 255 on the one motor and 90 on the other, its wheels turning alike to the last figure, and turned
    /// only from 110 on.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>What creeps less than this, of what a push turns it by, is held as if it stood.</summary>
        private const double LeastCreep = 0.1;

        /// <summary>By how many times its edge outslips what it comes to slide at, where a tread is taken to turn on the spot (it rubs with 0.999 of its whole couple there).</summary>
        private const double MostCreep = 13;

        /// <summary>
        /// How fast a tread's friction contact turns on the spot for each N·m·s that resists it, as it rolls and turns now. <paramref name="load"/> (N·s) presses it <paramref name="deep"/>
        /// into what it rolls on. One that all but turns on the spot rubs with the whole of its tread.
        /// </summary>
        private void TreadCreeps(ref Contact c, int round, double radius, double load, double deep)
        {
            var turn = _state[c.SA].W;
            if (c.SB >= 0) turn -= _state[c.SB].W;
            double rolls = radius * Math.Abs(turn.Dot(Bodies[round].Orientation.Rotate(Vec3.UnitZ))), most = c.Mu * load * c.SpinR;
            if (!(rolls > 0) || !(most > 0) || !(deep > 0)) return;
            double edge = rolls * c.Mu * Math.Sqrt(2 * deep / radius) / (2 * c.SpinR), u = Math.Abs(turn.Dot(c.N)) / edge;   // (how fast it turns as its edge comes to slide)
            if (u < MostCreep) c.Creep = edge / (most * (u < 1 ? 4.0 / 3 - u / 2 : (1 - 1 / (6 * u * u)) / u));
        }

        /// <summary>A contact's <see cref="Contact.Creep"/>, where that is something beside what a push turns it by (1 over <paramref name="mass"/>); else none.</summary>
        private static double CreepOf(in Contact c, double mass) => c.Creep * mass > LeastCreep ? c.Creep : 0;
    }
}
