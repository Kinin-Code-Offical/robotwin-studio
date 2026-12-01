using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [d20-1] A flexible sheet flying free: a lattice of pieces joined by its bending springs (Sandbox/WorldPhysics.FlexPlate.cs)
    /// that flies as one plate. The air the whole sheet meets (its circulation's lift, its drag, its rotation damped, the air it
    /// carries, buoyancy and the cushion under it, <see cref="PlateAero"/>) is taken on its mean motion, the motion a rigid
    /// sheet in its place would have, and spread over the pieces as that motion; each piece's own flapping across it is damped
    /// by the pressure on its face. So the air turns and slows the sheet as a whole and only resists its bending, and a sheet
    /// whose edge meets the floor bends there instead of stopping all at once.
    /// </summary>
    public sealed class PlateSheet
    {
        private readonly RigidBody _whole = new RigidBody { LinearDrag = 0, AngularDrag = 0 };
        private readonly int[] _low, _high;
        private Mat3 _inertia, _inverse;
        private Vec3[] _arm = Array.Empty<Vec3>();

        /// <param name="plate">The whole sheet's plate (its sides, its thickness, its face along <paramref name="normal"/>).</param>
        /// <param name="pieces">Its pieces, all with the sheet's own axes as their body axes.</param>
        /// <param name="along">The body axis its pieces are laid along (its longest side).</param>
        /// <param name="normal">The body axis its face looks along.</param>
        /// <param name="low">The pieces along its −<paramref name="along"/> edge.</param>
        /// <param name="high">The pieces along its +<paramref name="along"/> edge.</param>
        public PlateSheet(PlateAero plate, IReadOnlyList<SceneBody> pieces, int along, int normal, int[] low, int[] high)
        {
            if (pieces.Count == 0) throw new ArgumentException("a sheet needs its pieces", nameof(pieces));
            Plate = plate;
            Pieces = pieces;
            Along = along;
            NormalAxis = normal;
            _low = low;
            _high = high;
            foreach (var p in pieces) p.Sheet = this;
        }

        public PlateAero Plate { get; }
        public IReadOnlyList<SceneBody> Pieces { get; }
        public int Along { get; }
        public int NormalAxis { get; }

        /// <summary>The sheet as one body this step: its mass, centre, mean orientation, velocity and turn, its whole inertia.</summary>
        public RigidBody Whole => _whole;

        /// <summary>Its face's normal now (world), its pieces' mean.</summary>
        public Vec3 Face => _whole.Orientation.Rotate(Axis(NormalAxis));

        private static Vec3 Axis(int i) => i == 0 ? Vec3.UnitX : i == 1 ? Vec3.UnitY : Vec3.UnitZ;

        private static Mat3 WorldInertia(RigidBody b)
        {
            var r = Mat3.FromQuat(b.Orientation * b.PrincipalAxes);
            var i = b.Inertia;
            return r * new Mat3(i.X, 0, 0, 0, i.Y, 0, 0, 0, i.Z) * r.Transpose();
        }

        /// <summary>
        /// The sheet as one body from its pieces now: their mass and centre, their momentum and angular momentum about it (its
        /// velocity and the turn a rigid sheet with that momentum would have), its axes from its two ends and its pieces' mean
        /// face, and the force and torque on the pieces so far.
        /// </summary>
        internal void Gather()
        {
            int n = Pieces.Count;
            if (_arm.Length != n) _arm = new Vec3[n];
            double mass = 0;
            Vec3 centre = Vec3.Zero, momentum = Vec3.Zero, face = Vec3.Zero;
            foreach (var p in Pieces)
            {
                mass += p.Mass;
                centre += p.Position * p.Mass;
                momentum += p.Velocity * p.Mass;
                face += p.Orientation.Rotate(Axis(NormalAxis)) * p.Mass;
            }

            centre /= mass;
            var velocity = momentum / mass;
            var inertia = new Mat3(0, 0, 0, 0, 0, 0, 0, 0, 0);
            Vec3 spin = Vec3.Zero, force = Vec3.Zero, torque = Vec3.Zero;
            for (int k = 0; k < n; k++)
            {
                var p = Pieces[k];
                var r = p.Position - centre;
                _arm[k] = r;
                var own = WorldInertia(p);
                inertia += own + (Mat3.Identity * r.LengthSquared - Mat3.Outer(r, r)) * p.Mass;
                spin += r.Cross(p.Velocity - velocity) * p.Mass + own * p.AngularVelocity;
                force += p.Force;
                torque += p.Torque + r.Cross(p.Force);
            }

            _inertia = inertia;
            _inverse = inertia.Inverse();

            // its axes: along its length from one end to the other, its face the pieces' mean, the third across both
            Vec3 lo = Vec3.Zero, hi = Vec3.Zero;
            foreach (int k in _low) lo += Pieces[k].Position;
            foreach (int k in _high) hi += Pieces[k].Position;
            var nrm = face.Normalized();
            var u = hi / Math.Max(1, _high.Length) - lo / Math.Max(1, _low.Length);
            u = (u - nrm * u.Dot(nrm)).Normalized();
            var cols = new Vec3[3];
            cols[Along] = u;
            cols[NormalAxis] = nrm;
            int third = 3 - Along - NormalAxis;
            cols[third] = cols[(third + 1) % 3].Cross(cols[(third + 2) % 3]);
            var q = Mat3.FromColumns(cols[0], cols[1], cols[2]).ToQuat();
            var rq = Mat3.FromQuat(q);

            _whole.Mass = mass;
            _whole.Position = centre;
            _whole.Orientation = q;
            _whole.PrincipalAxes = Quat.Identity;
            _whole.Inertia = (rq.Transpose() * inertia * rq).Diag;
            _whole.Velocity = velocity;
            _whole.AngularVelocity = _inverse * spin;
            _whole.Force = force;
            _whole.Torque = torque;
        }

        /// <summary>
        /// The air on the sheet over the next <paramref name="dt"/>, after <see cref="Gather"/>: the whole sheet's (the plate's
        /// <see cref="PlateAero.Apply"/> and <see cref="PlateAero.Settle"/> on its mean motion) spread over the pieces as the
        /// motion it gives, each piece's flapping across that motion damped by the pressure on its face.
        /// </summary>
        internal void Fly(double rho, Vec3 wind, Vec3 gravity, double dt, bool touched, bool near, Vec3 surface, Vec3 surfaceNormal)
        {
            var f0 = _whole.Force;
            var t0 = _whole.Torque;
            Plate.Apply(_whole, rho, wind, gravity);
            Plate.Settle(_whole, rho, dt, touched, near, surface, surfaceNormal);
            var a = (_whole.Force - f0) / _whole.Mass;
            var alpha = _inverse * (_whole.Torque - t0);
            double damping = Plate.FlappingDrag;
            for (int k = 0; k < Pieces.Count; k++)
            {
                var p = Pieces[k];
                var r = _arm[k];
                p.Force += (a + alpha.Cross(r)) * p.Mass;
                p.Torque += WorldInertia(p) * alpha;

                // its own flapping across the sheet's motion, pressed by the air on its face
                var n = p.Orientation.Rotate(Axis(NormalAxis));
                double across = (p.Velocity - _whole.Velocity - _whole.AngularVelocity.Cross(r)).Dot(n);
                var e = p.EffectiveShape?.HalfExtents ?? Vec3.Zero;
                double area = NormalAxis == 0 ? 4 * e.Y * e.Z : NormalAxis == 1 ? 4 * e.X * e.Z : 4 * e.X * e.Y;
                double push = 0.5 * rho * damping * area * Math.Abs(across) * across;
                double cap = p.Mass / dt * Math.Abs(across);   // never more than stops it within the step
                if (Math.Abs(push) > cap) push = Math.Sign(push) * cap;
                p.Force -= n * push;
            }
        }
    }
}
