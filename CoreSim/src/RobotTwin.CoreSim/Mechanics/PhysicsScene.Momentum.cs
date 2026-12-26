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
        /// <summary>[hafif-parca] How many wires are plugged into it.</summary>
        internal int WirePlugs;

        /// <summary>
        /// [tel-ucu] What of its mass is the ends of the wires plugged into it (kg). A wire's first piece and a half is held in the plug and goes with the part, 41 mg of a jumper: it was
        /// weighed nowhere, and a part lighter than that was thrown about by its own wires.
        /// </summary>
        internal double WireMass { get; private set; }

        /// <summary>What of its inertia is those ends' (kg·m²).</summary>
        internal Vec3 WireInertia { get; private set; }

        /// <summary>Its mass without the wires' ends (kg).</summary>
        public double OwnMass => Mass - WireMass;

        /// <summary>[tel-ucu] A wire's end goes with it from now on, or (<paramref name="kg"/> negative) no longer: weighed at its centre, turning with it from where it lies.</summary>
        internal void TakeWireEnd(double kg, Vec3 inertia)
        {
            Mass += kg;
            WireMass += kg;
            Inertia += inertia;
            WireInertia += inertia;
        }

        /// <summary>[tel-ucu] Its mass as it is now is what its momentum is counted from: what it took on came with it.</summary>
        internal void BookItsMass() => (BookedMass, BookedInertia) = (Mass, Inertia);

        /// <summary>[enerji-momentum] The mass and principal inertia its momentum was last booked at (NaN until the books open).</summary>
        internal double BookedMass = double.NaN;

        internal Vec3 BookedInertia;
    }

    public sealed partial class PhysicsScene
    {
        private const int MomentumKinds = 8;
        private readonly Vec3[] _momLinear = new Vec3[MomentumKinds], _momAngular = new Vec3[MomentumKinds];

        /// <summary>
        /// [defter-ada] What the ground gave in this substep, by island (0: no island), folded into its book in the islands' order when
        /// the substep ends. Added straight to the book from inside the islands' passes, it was written by several cores at once when
        /// the islands were solved side by side, without a lock: two runs that reached the same poses to the bit held it apart (a robot
        /// cell's −0.383 and −0.366 N·s), and side by side it was summed in another order than in turn.
        /// </summary>
        private Vec3[] _groundLinear = new Vec3[1], _groundAngular = new Vec3[1];

        /// <summary>By body: its island's place in <see cref="_groundLinear"/> (0 none), and how many places are in use.</summary>
        private int[] _groundOf = Array.Empty<int>();

        private int _groundCount = 1;

        /// <summary>The linear impulse a source has given the bodies since the start (N·s).</summary>
        public Vec3 MomentumFrom(MomentumSource s)
        {
            var p = _momLinear[(int)s];
            if (s == MomentumSource.Ground)
                for (int k = 0; k < _groundCount; k++) p += _groundLinear[k];   // (a substep under way)
            return p;
        }

        /// <summary>The angular impulse about the world's origin a source has given the bodies since the start (N·m·s).</summary>
        public Vec3 AngularMomentumFrom(MomentumSource s)
        {
            var l = _momAngular[(int)s];
            if (s == MomentumSource.Ground)
                for (int k = 0; k < _groundCount; k++) l += _groundAngular[k];
            return l;
        }

        /// <summary>[defter-ada] The islands' shares of what the ground gave, into its book in their order.</summary>
        private void FoldGround()
        {
            for (int k = 0; k < _groundCount; k++)
            {
                _momLinear[(int)MomentumSource.Ground] += _groundLinear[k];
                _momAngular[(int)MomentumSource.Ground] += _groundAngular[k];
                _groundLinear[k] = Vec3.Zero;
                _groundAngular[k] = Vec3.Zero;
            }
        }

        /// <summary>[defter-ada] Each body's island for the ground's book, once the substep's islands are known.</summary>
        private void BookByIsland()
        {
            int slots = Bodies.Count;
            if (_groundOf.Length < slots) _groundOf = new int[2 * slots];
            if (_groundLinear.Length < _islandCount + 1)
            {
                Array.Resize(ref _groundLinear, 2 * (_islandCount + 1));
                Array.Resize(ref _groundAngular, 2 * (_islandCount + 1));
            }

            for (int i = 0; i < slots; i++) _groundOf[i] = _islandOfRoot[IslandRoot(i)] + 1;   // (in no island: −1 + 1)
            _groundCount = _islandCount + 1;
        }

        /// <summary>The place in the ground's book of the body at a slot.</summary>
        private int GroundPlace(int slot) => slot >= 0 && slot < _groundOf.Length ? _groundOf[slot] : 0;

        public void ResetMomentum()
        {
            Array.Clear(_momLinear, 0, MomentumKinds);
            Array.Clear(_momAngular, 0, MomentumKinds);
            Array.Clear(_groundLinear, 0, _groundLinear.Length);
            Array.Clear(_groundAngular, 0, _groundAngular.Length);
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

            return (p, l + DriveSpins());   // [rotor-tepki] and what the drives' rotors have of theirs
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
            int k = GroundPlace(slot);   // [defter-ada] its island's share: the islands may be solved side by side
            _groundLinear[k] += linear;
            _groundAngular[k] += s.X.Cross(linear) + angular;
        }
    }
}
