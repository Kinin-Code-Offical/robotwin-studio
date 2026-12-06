using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[enerji-momentum] Where the bodies' momentum comes from, beside the energy ledger's work.</summary>
    public enum MomentumSource
    {
        /// <summary>The earth's pull, m·g.</summary>
        Gravity,

        /// <summary>What holds the bodies from outside them: the floor, fixed and kinematic parts, a joint to the world, a resting (asleep) part.</summary>
        Ground,

        /// <summary>The air's drag and lift.</summary>
        Air,

        /// <summary>The wheel model's tyre forces (the ground under a wheel).</summary>
        Wheels,

        /// <summary>Propellers' thrust and drag (the air they throw).</summary>
        Propellers,

        /// <summary>Forces from outside the scene: liquids, cables, gas, fields, magnets, scripts.</summary>
        Outside,

        /// <summary>The bodies' damping (a Rigidbody's drag).</summary>
        Damping,

        /// <summary>
        /// [enerji-momentum] Mass a body gains or loses (a rocket's propellant and gas leaving, a vessel's water going out):
        /// the momentum that mass carries at the body's own velocity, Δm·v (its push relative to the body is the thrust).
        /// </summary>
        MassChange
    }

    /// <summary>
    /// [enerji-momentum] The momentum the bodies take from each source, the way <see cref="TakeAirWork"/> meters their
    /// energy: every force's impulse F·h (and its moment about the world's origin, x × F·h + τ·h), every solver impulse
    /// between a moving body and one that cannot move (the floor, a fixed part, the world through a joint), and what
    /// damping takes. Impulses between two moving bodies are equal and opposite and leave the bodies' total alone;
    /// what the bodies hold minus what they started with minus all these is what was not booked.
    /// </summary>
    public sealed partial class SceneBody
    {
        /// <summary>[enerji-momentum] The mass and principal inertia its momentum was last booked at (NaN until the books open).</summary>
        internal double BookedMass = double.NaN;

        internal Vec3 BookedInertia;
    }

    public sealed partial class PhysicsScene
    {
        private const int MomentumKinds = 8;
        private readonly Vec3[] _momLinear = new Vec3[MomentumKinds], _momAngular = new Vec3[MomentumKinds];

        /// <summary>The linear impulse a source has given the bodies since the start (N·s).</summary>
        public Vec3 MomentumFrom(MomentumSource s) => _momLinear[(int)s];

        /// <summary>The angular impulse about the world's origin a source has given the bodies since the start (N·m·s).</summary>
        public Vec3 AngularMomentumFrom(MomentumSource s) => _momAngular[(int)s];

        public void ResetMomentum()
        {
            Array.Clear(_momLinear, 0, MomentumKinds);
            Array.Clear(_momAngular, 0, MomentumKinds);
            foreach (var b in Bodies)
            {
                b.BookedMass = b.Mass;
                b.BookedInertia = b.Inertia;
            }
        }

        /// <summary>A body's own momentum at a mass and principal inertia: m·v and x × m·v + I·ω.</summary>
        private static (Vec3 Linear, Vec3 Angular) Own(SceneBody b, double mass, Vec3 inertia)
        {
            var mv = b.Velocity * mass;
            var frame = b.Orientation * b.PrincipalAxes;
            var w = frame.InverseRotate(b.AngularVelocity);
            return (mv, b.Position.Cross(mv) + frame.Rotate(new Vec3(inertia.X * w.X, inertia.Y * w.Y, inertia.Z * w.Z)));
        }

        /// <summary>
        /// [enerji-momentum] A body whose mass or inertia changed since the last step (its propellant burning away, its water
        /// spurting out): what it holds changed by its own momentum at the new mass less the old, with no force; booked as
        /// <see cref="MomentumSource.MassChange"/>.
        /// </summary>
        private void BookMassChange(SceneBody b)
        {
            if (b.IsStatic || b.Sheet != null || double.IsNaN(b.BookedMass))
            {
                b.BookedMass = b.Mass;
                b.BookedInertia = b.Inertia;
                return;
            }

            var i0 = b.BookedInertia;
            var i1 = b.Inertia;
            if (b.BookedMass == b.Mass && i0.X == i1.X && i0.Y == i1.Y && i0.Z == i1.Z) return;
            var (p0, l0) = Own(b, b.BookedMass, i0);
            var (p1, l1) = Own(b, b.Mass, i1);
            _momLinear[(int)MomentumSource.MassChange] += p1 - p0;
            _momAngular[(int)MomentumSource.MassChange] += l1 - l0;
            b.BookedMass = b.Mass;
            b.BookedInertia = i1;
        }

        /// <summary>What the moving bodies hold: Σ m·v, and Σ x × m·v + I·ω about the world's origin.</summary>
        public (Vec3 Linear, Vec3 Angular) BodiesMomentum()
        {
            Vec3 p = Vec3.Zero, l = Vec3.Zero;
            foreach (var b in Bodies)
            {
                if (b.IsStatic || b.Sheet != null) continue;   // a flexible sheet's pieces fly as one plate, outside these meters
                var mv = b.Velocity * b.Mass;
                p += mv;
                var frame = b.Orientation * b.PrincipalAxes;
                var w = frame.InverseRotate(b.AngularVelocity);
                var I = b.Inertia;
                l += b.Position.Cross(mv) + frame.Rotate(new Vec3(I.X * w.X, I.Y * w.Y, I.Z * w.Z));
            }

            return (p, l);
        }

        private void Impulse(MomentumSource s, Vec3 at, Vec3 linear, Vec3 angular)
        {
            _momLinear[(int)s] += linear;
            _momAngular[(int)s] += at.Cross(linear) + angular;
        }

        /// <summary>A solver impulse on a body whose partner cannot move: the ground gives it (state slot, its linear and angular impulse).</summary>
        private void FromGround(int slot, Vec3 linear, Vec3 angular)
        {
            ref var s = ref _state[slot];
            if (s.InvMass == 0) return;
            _momLinear[(int)MomentumSource.Ground] += linear;
            _momAngular[(int)MomentumSource.Ground] += s.X.Cross(linear) + angular;
        }
    }
}
