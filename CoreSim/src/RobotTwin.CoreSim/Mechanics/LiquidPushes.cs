using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yuzen-titreme] Gives the bodies their liquids' pushes, with the water they take along counted in. A body that speeds up takes water with it, and the liquid tells
    /// of that only a step later: a float as light as the water it moves was pushed back each step by the whole of what it had just gained, and shook for ever. Here it
    /// speeds up as the body and its water together would, m·(m + M)⁻¹ of the push, and what is held back is owed to it: over the steps it gets all of it, no more and no
    /// less. Bodies welded into one are taken as one. A liquid goes ahead of the bodies by its own step, which may be several of theirs
    /// ([sivi-adim]): its pushes last that long, and give the bodies what the liquid gave.
    /// </summary>
    public sealed class LiquidPushes
    {
        private readonly Dictionary<SceneBody, (Vec3 Force, Vec3 Torque)> _owed = new Dictionary<SceneBody, (Vec3 Force, Vec3 Torque)>();
        private readonly Dictionary<SceneBody, (Vec3 Force, Vec3 Torque)> _change = new Dictionary<SceneBody, (Vec3 Force, Vec3 Torque)>();
        private readonly Dictionary<SceneBody, (double Over, double Left)> _lasts = new Dictionary<SceneBody, (double Over, double Left)>();   // how long what is given a body now is given, and still will be (s)
        private readonly HashSet<SceneBody> _done = new HashSet<SceneBody>();
        private readonly List<SceneBody> _wet = new List<SceneBody>(), _with = new List<SceneBody>();

        /// <summary>What the bodies have still to get of what the liquids gave (N·s): held back, or of a push that is not over.</summary>
        public Vec3 Owed(List<LiquidBody> liquids)
        {
            var sum = Vec3.Zero;
            foreach (var (body, (force, _)) in _owed) sum += force * _lasts[body].Over;
            foreach (var (body, (force, _)) in _change) sum += force * _lasts[body].Left;
            foreach (var l in liquids)
                foreach (var (body, force) in l.LastForces)
                    if (!body.IsStatic) sum += force * l.Ahead;
            return sum;
        }

        /// <summary>Applies the pushes for one physics step of <paramref name="dt"/>.</summary>
        public void Apply(List<LiquidBody> liquids, PhysicsScene scene, double dt)
        {
            bool weigh = false;
            foreach (var l in liquids) weigh |= l.Fresh;
            foreach (var (_, left) in _lasts.Values) weigh |= left <= 1e-12;
            if (weigh) Weigh(liquids, scene, dt);
            foreach (var l in liquids)
            {
                l.ApplyForces();
                l.Went(dt);
            }

            foreach (var (body, (force, torque)) in _change)
            {
                body.AddForce(force);
                body.AddTorque(torque);
            }

            _with.Clear();
            _with.AddRange(_lasts.Keys);
            foreach (var body in _with) _lasts[body] = (_lasts[body].Over, _lasts[body].Left - dt);
        }

        private void Weigh(List<LiquidBody> liquids, PhysicsScene scene, double dt)
        {
            _done.Clear();
            _wet.Clear();
            foreach (var l in liquids)
                foreach (var b in l.Pushed)
                    if (!b.IsStatic && !_wet.Contains(b)) _wet.Add(b);
            foreach (var b in _lasts.Keys)
                if (!_wet.Contains(b)) _wet.Add(b);
            foreach (var b in _wet)
            {
                if (_done.Contains(b)) continue;
                _with.Clear();
                bool goes = scene.RideWith(b, _with);
                foreach (var m in _with) _done.Add(m);
                bool wet = false, fresh = false;
                double over = double.MaxValue;
                foreach (var l in liquids)
                    foreach (var m in _with)
                        if (l.LastForces.ContainsKey(m)) (wet, fresh, over) = (true, fresh | l.Fresh, Math.Min(over, l.Ahead));
                if (!wet) over = dt;
                if (goes && !fresh && _with.TrueForAll(m => _lasts.TryGetValue(m, out var t) && t.Left > 1e-12)) continue;   // what they are given is not over
                bool owes = false;
                foreach (var m in _with)
                {
                    _change.Remove(m);
                    owes |= _owed.ContainsKey(m);
                }

                if (goes && (wet || owes)) Weigh(liquids, over);
                foreach (var m in _with)
                {
                    if (!goes || !wet) _owed.Remove(m);   // held to what does not move it takes no water along; out of the water it has just been given all of it
                    if (_change.ContainsKey(m)) _lasts[m] = (over, over);
                    else _lasts.Remove(m);
                }
            }
        }

        /// <summary>One rigid body: those of <see cref="_with"/>.</summary>
        private void Weigh(List<LiquidBody> liquids, double over)
        {
            double mass = 0;
            var centre = Vec3.Zero;
            foreach (var m in _with)
            {
                mass += m.Mass;
                centre += m.Position * m.Mass;
            }

            centre /= mass;
            var inertia = Mat3.Zero;
            Vec3 force = Vec3.Zero, torque = Vec3.Zero, owedForce = Vec3.Zero, owedTorque = Vec3.Zero;
            Span<double> water = stackalloc double[36], all = stackalloc double[36];
            foreach (var m in _with)
            {
                var at = m.Position - centre;
                inertia += Mat3.RotatedDiagonal(m.Orientation * m.PrincipalAxes, m.Inertia) + (Mat3.Identity * at.LengthSquared - Mat3.Outer(at, at)) * m.Mass;
                foreach (var l in liquids)
                {
                    if (l.LastForces.TryGetValue(m, out var f))
                    {
                        l.LastTorques.TryGetValue(m, out var t);
                        force += f;
                        torque += t + at.Cross(f);
                    }

                    l.AddCarried(m, at, water);
                }

                if (!_owed.TryGetValue(m, out var o)) continue;
                if (_lasts.TryGetValue(m, out var t0) && t0.Over != over) o = (o.Force * (t0.Over / over), o.Torque * (t0.Over / over));   // the same push over another time
                owedForce += o.Force;
                owedTorque += o.Torque + at.Cross(o.Force);
            }

            // (m + M)·a = what pushes it: how it speeds up with its water, and what push alone would do that
            water.CopyTo(all);
            for (int r = 0; r < 3; r++)
            {
                all[7 * r] += mass;
                for (int c = 0; c < 3; c++) all[6 * (r + 3) + c + 3] += inertia[r, c];
            }

            Span<double> a = stackalloc double[6] { force.X + owedForce.X, force.Y + owedForce.Y, force.Z + owedForce.Z, torque.X + owedTorque.X, torque.Y + owedTorque.Y, torque.Z + owedTorque.Z };
            if (!Solve(all, a)) return;
            Vec3 speeding = new Vec3(a[0], a[1], a[2]), turning = new Vec3(a[3], a[4], a[5]);
            Vec3 leftForce = owedForce + force - speeding * mass, leftTorque = owedTorque + torque - inertia * turning;
            Share(_change, speeding - force / mass, turning - inertia.Inverse() * torque, centre);
            Share(_owed, leftForce / mass, inertia.Inverse() * leftTorque, centre);
        }

        /// <summary>Gives each part what speeds all of them up as one: their welds carry none of it.</summary>
        private void Share(Dictionary<SceneBody, (Vec3 Force, Vec3 Torque)> to, Vec3 speeding, Vec3 turning, Vec3 centre)
        {
            foreach (var m in _with)
                to[m] = ((speeding + turning.Cross(m.Position - centre)) * m.Mass, Mat3.RotatedDiagonal(m.Orientation * m.PrincipalAxes, m.Inertia) * turning);
        }

        /// <summary>Solves the symmetric 6 × 6 in place (Cholesky); false when it is not positive.</summary>
        internal static bool Solve(Span<double> k, Span<double> x)
        {
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j <= i; j++)
                {
                    double s = k[6 * i + j];
                    for (int c = 0; c < j; c++) s -= k[6 * i + c] * k[6 * j + c];
                    if (i != j) k[6 * i + j] = s / k[7 * j];
                    else if (s > 0) k[7 * i] = Math.Sqrt(s);
                    else return false;
                }

                for (int c = 0; c < i; c++) x[i] -= k[6 * i + c] * x[c];
                x[i] /= k[7 * i];
            }

            for (int i = 5; i >= 0; i--)
            {
                for (int c = i + 1; c < 6; c++) x[i] -= k[6 * c + i] * x[c];
                x[i] /= k[7 * i];
            }

            return true;
        }
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>[yuzen-titreme] The bodies that move as one with it, itself among them; false when they are held to what does not move.</summary>
        internal bool RideWith(SceneBody b, List<SceneBody> with)
        {
            var g = b.Slot >= 0 && b.Slot < _groupOf.Length && b.Slot < Bodies.Count && ReferenceEquals(Bodies[b.Slot], b) ? _groupOf[b.Slot] : null;
            if (g == null) with.Add(b);
            else
                foreach (int m in g.Members) with.Add(Bodies[m]);
            return g?.Anchored != true && !b.IsKinematic;
        }
    }

    public sealed partial class LiquidBody
    {
        /// <summary>[sivi-adim] How far it is ahead of the bodies (s): how long its last step's pushes have still to act.</summary>
        public double Ahead { get; private set; }

        /// <summary>Whether it was stepped since its pushes were applied last.</summary>
        internal bool Fresh { get; private set; }

        private void Goes(double dt) => (Ahead, Fresh) = (dt, true);

        internal void Went(double dt) => (Ahead, Fresh) = (Ahead - dt > 1e-12 ? Ahead - dt : 0, false);

        /// <summary>The bodies its last step pushed.</summary>
        internal Dictionary<SceneBody, Vec3>.KeyCollection Pushed => _forces.Keys;

        // [yuzen-titreme] over the patches of a body's face it wets, Σ g·gᵀ·dA with g = (n, r × n): how much water goes along with it, whichever way it goes
        private readonly Dictionary<SceneBody, double[]> _faces6 = new Dictionary<SceneBody, double[]>();

        private void NoteFace(SceneBody body, Vec3 at, Vec3 n)
        {
            if (!_faces6.TryGetValue(body, out var g)) _faces6[body] = g = new double[36];
            var arm = at.Cross(n);
            Span<double> v = stackalloc double[6] { n.X, n.Y, n.Z, arm.X, arm.Y, arm.Z };
            double area = Spacing * Spacing;
            for (int r = 0; r < 6; r++)
                for (int c = 0; c < 6; c++) g[6 * r + c] += v[r] * v[c] * area;
        }

        /// <summary>
        /// Adds the mass of the water a body takes along (6 × 6, about a point it is <paramref name="arm"/> from): ρ·ℓ on each patch of its face, across it, with ℓ a
        /// quarter of the root of the face it turns to the water. A sphere's ½ρV is 0.244 of that root, a square plate's 0.455ρa³ is 0.23 on each side.
        /// </summary>
        internal void AddCarried(SceneBody body, Vec3 arm, Span<double> to)
        {
            if (GivesWay || !_faces6.TryGetValue(body, out var g)) return;   // [sivi-govde] solved with the liquid, it needs none
            double mass = TakenAlong(g);
            if (!(mass > 0)) return;
            Carry(g, mass, arm, to);
        }

        /// <summary>The water a face takes along, per area across it (kg/m²): see <see cref="AddCarried"/>.</summary>
        private double TakenAlong(double[] g)
        {
            double four = 0;
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    double s = 0;
                    for (int k = 0; k < 3; k++) s += g[6 * r + k] * g[6 * k + c];
                    four += s * s;
                }

            return RestDensity * 0.25 * Math.Sqrt(Math.Sqrt(Math.Sqrt(four)));
        }

        private static void Carry(double[] g, double mass, Vec3 arm, Span<double> to)
        {
            // g about the other point: (n, r × n + arm × n)
            Span<double> x = stackalloc double[36];
            for (int i = 0; i < 6; i++) x[7 * i] = 1;
            (x[19], x[20], x[24], x[26], x[30], x[31]) = (-arm.Z, arm.Y, arm.Z, -arm.X, -arm.Y, arm.X);
            for (int r = 0; r < 6; r++)
                for (int c = 0; c < 6; c++)
                {
                    double s = 0;
                    for (int p = 0; p < 6; p++)
                    {
                        double q = 0;
                        for (int k = 0; k < 6; k++) q += g[6 * p + k] * x[6 * c + k];
                        s += x[6 * r + p] * q;
                    }

                    to[6 * r + c] += mass * s;
                }
        }
    }
}
