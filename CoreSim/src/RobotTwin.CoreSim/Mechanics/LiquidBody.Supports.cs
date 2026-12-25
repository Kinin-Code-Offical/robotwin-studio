using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-govde] What holds a body up while the liquid pushes it. A cup of 10 g on a table bears 600 g of water: taken as free to go, its floor would fall away under the
    /// water. The contacts it had in the scene's last step hold it here too, as long as it presses on them, with their friction, and those it is a millimetre or two from
    /// once it has gone that far: a cup bouncing on the table went on through it with its water, which then stood on the table itself. What lies free on something else in
    /// the water is held by that.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>A contact of a mover: on something that goes its own way (B −1), or on another mover.</summary>
        internal struct Support
        {
            public int A, B;
            public Vec3 At, Normal, Across, Along, Speed, Force;   // Speed: of what holds it, where it does not give way; Force: on A in the last step (N)
            public double Mu, Pn, P1, P2, Gap;   // Gap: how far they are from meeting
            public Vec3 Twist;   // about At, of the film its face stands on (N·m)
        }

        private readonly List<Support> _supports = new List<Support>();
        private Support[] _holding = Array.Empty<Support>();
        private int _held1;
        private const int Sweeps = 12;

        /// <summary>The scene's contacts on the movers, and what they gave them.</summary>
        private void FindSupports(PhysicsScene scene)
        {
            _supports.Clear();
            if (_moving > 0) scene.HoldingUp(_moverBy, _supports);
            _held1 = _supports.Count;
            if (_holding.Length < _held1) _holding = new Support[2 * _held1];
            _supports.CopyTo(_holding);
            for (int s = 0; s < _held1; s++)
            {
                ref var c = ref _holding[s];
                var other = Math.Abs(c.Normal.X) < 0.6 ? Vec3.UnitX : Vec3.UnitY;
                c.Across = c.Normal.Cross(other).Normalized();
                c.Along = c.Normal.Cross(c.Across);
                if (c.A >= 0) Held(_movers[c.A], c.Force, c.At, c.Twist);
                if (c.B >= 0) Held(_movers[c.B], c.Force * -1, c.At, c.Twist * -1);
            }

            static void Held(Mover m, Vec3 force, Vec3 at, Vec3 twist)
            {
                m.HeldBy += force;
                m.HeldTurn += (at - m.Centre).Cross(force) + twist;
            }
        }

        /// <summary>
        /// [inis-adimi] Whether what moves in it is about to come down on something within a step that long (s). The liquid's push acts evenly over its whole step: in one of 3 ms
        /// a landing cup was pressed onto the table by its water before it had met it, and fell at twice its weight.
        /// </summary>
        internal bool Landing(PhysicsScene scene, double within) => !Asleep && GivesWay && scene.AboutToMeet(_moverBy, _moving, within);

        /// <summary>
        /// The speeds the movers come to under the pushes so far (<see cref="Mover.V"/>, <see cref="Mover.W"/>), their supports pushing back as much as it takes to keep them off:
        /// one after the other, over and over.
        /// </summary>
        private void HoldUp()
        {
            for (int s = 0; s < _held1; s++) Push(ref _holding[s], _holding[s].Pn, _holding[s].P1, _holding[s].P2);
            for (int k = 0; k < Sweeps; k++)
            {
                double most = 0;
                for (int s = 0; s < _held1; s++)
                {
                    ref var c = ref _holding[s];
                    var v = Meets(c);
                    double was = c.Pn;
                    c.Pn = Math.Max(0, was - (v.Dot(c.Normal) + c.Gap / _substep) / Gives(c, c.Normal));   // (they may still close what is between them)
                    Push(ref c, c.Pn - was, 0, 0);
                    v = Meets(c);
                    double a = c.P1 - v.Dot(c.Across) / Gives(c, c.Across), b = c.P2 - v.Dot(c.Along) / Gives(c, c.Along), all = Math.Sqrt(a * a + b * b), bears = c.Mu * c.Pn;
                    if (all > bears) (a, b) = (a * bears / all, b * bears / all);
                    (double d1, double d2) = (a - c.P1, b - c.P2);
                    (c.P1, c.P2) = (a, b);
                    Push(ref c, 0, d1, d2);
                    most = Math.Max(most, Math.Abs(c.Pn - was) + Math.Abs(d1) + Math.Abs(d2) - 1e-3 * c.Pn);
                }

                if (most <= 0) break;
            }
        }

        private Vec3 Meets(in Support c)
        {
            var v = c.Speed * -1;
            if (c.A >= 0) v += SpeedAt(_movers[c.A], c.At);
            if (c.B >= 0) v -= SpeedAt(_movers[c.B], c.At);
            return v;

            static Vec3 SpeedAt(Mover m, Vec3 at) => m.Speed + m.V + (m.Turning + m.W).Cross(at - m.Centre);
        }

        private double Gives(in Support c, Vec3 n)
        {
            double sum = 0;
            for (int side = 0; side < 2; side++)
            {
                int g = side == 0 ? c.A : c.B;
                if (g < 0) continue;
                var m = _movers[g];
                var r = (c.At - m.Centre).Cross(n);
                sum += 1 / m.Mass + r.Dot(m.Inverse * r);
            }

            return sum;
        }

        private void Push(ref Support c, double n, double p1, double p2)
        {
            var p = c.Normal * n + c.Across * p1 + c.Along * p2;
            if (p.LengthSquared == 0) return;
            if (c.A >= 0)
            {
                var m = _movers[c.A];
                m.V += p / m.Mass;
                m.W += m.Inverse * (c.At - m.Centre).Cross(p);
            }

            if (c.B >= 0)
            {
                var m = _movers[c.B];
                m.V -= p / m.Mass;
                m.W -= m.Inverse * (c.At - m.Centre).Cross(p);
            }
        }

        /// <summary>
        /// Which ways each mover is held now, for the coarse nodes' equations: along the normals it presses on and, where it does not slide, across them. Kept as unit
        /// vectors of the motion weighed by the root of its inertia (<see cref="Mover.Root"/>), so taking those parts out of a push leaves how the mover goes held.
        /// </summary>
        private void FindHolds()
        {
            for (int g = 0; g < _moving; g++) (_movers[g].Holds, _movers[g].Floor) = (0, 0);
            // from the ground up: a cup on a tray on a table is held by the tray
            bool more = true;
            for (int floor = 1; more && floor < 8; floor++)
            {
                more = false;
                for (int s = 0; s < _held1; s++)
                {
                    ref var c = ref _holding[s];
                    if (!(c.Pn > 0)) continue;
                    for (int side = 0; side < 2; side++)
                    {
                        int g = side == 0 ? c.A : c.B, by = side == 0 ? c.B : c.A;
                        if (g < 0 || (by < 0 ? 0 : _movers[by].Floor > 0 ? _movers[by].Floor : 99) != floor - 1) continue;
                        var m = _movers[g];
                        if (m.Floor > 0 && m.Floor < floor) continue;
                        m.Floor = floor;
                        more = true;
                        AddHold(m, c.At, c.Normal);
                        if (Math.Sqrt(c.P1 * c.P1 + c.P2 * c.P2) >= 0.999 * c.Mu * c.Pn) continue;
                        AddHold(m, c.At, c.Across);
                        AddHold(m, c.At, c.Along);
                    }
                }
            }
        }

        private static void AddHold(Mover m, Vec3 at, Vec3 n)
        {
            if (m.Holds == 6) return;
            Vec3 a = n / Math.Sqrt(m.Mass), b = m.Root.Transpose() * (at - m.Centre).Cross(n);
            double full = a.LengthSquared + b.LengthSquared;
            for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k < m.Holds; k++)
                {
                    double d = a.Dot(m.HoldA[k]) + b.Dot(m.HoldB[k]);
                    a -= m.HoldA[k] * d;
                    b -= m.HoldB[k] * d;
                }

            double left = a.LengthSquared + b.LengthSquared;
            if (left < 1e-6 * full) return;
            left = Math.Sqrt(left);
            (m.HoldA[m.Holds], m.HoldB[m.Holds]) = (a / left, b / left);
            m.Holds++;
        }

        /// <summary>How a push and a twist speed a mover up, held as it is (N·s to m/s and rad/s).</summary>
        private static (Vec3 V, Vec3 W) Speeds(Mover m, Vec3 push, Vec3 twist)
        {
            double root = 1 / Math.Sqrt(m.Mass);
            Vec3 a = push * root, b = m.Root.Transpose() * twist;
            Vec3 a0 = a, b0 = b;
            for (int k = 0; k < m.Holds; k++)
            {
                double d = a0.Dot(m.HoldA[k]) + b0.Dot(m.HoldB[k]);
                a -= m.HoldA[k] * d;
                b -= m.HoldB[k] * d;
            }

            return (a * root, m.Root * b);
        }

        /// <summary>L of L·Lᵀ, a symmetric matrix' lower root.</summary>
        private static Mat3 RootOf(Mat3 k)
        {
            double a = Math.Sqrt(k[0, 0]), b = k[1, 0] / a, c = k[2, 0] / a, d = Math.Sqrt(k[1, 1] - b * b), e = (k[2, 1] - b * c) / d, f = Math.Sqrt(k[2, 2] - c * c - e * e);
            return new Mat3(a, 0, 0, b, d, 0, c, e, f);
        }
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>Whether one of the bodies asked for, by the number each has, meets something in that time (s), faster than its weight would press it there anyway.</summary>
        internal bool AboutToMeet(Dictionary<SceneBody, int> movers, int count, double within)
        {
            if (!(_h > 0) || count == 0) return false;
            Span<bool> held = count <= 64 ? stackalloc bool[count] : new bool[count];
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < _contactCount; i++)
                {
                    ref var c = ref _contacts[i];
                    if (c.Far || c.A < 0 || c.A >= Bodies.Count || c.B >= Bodies.Count) continue;
                    SceneBody a = Bodies[c.A];
                    var b = c.B >= 0 ? Bodies[c.B] : null;
                    int ma = movers.TryGetValue(a, out int x) && x < count ? x : -1, mb = b != null && movers.TryGetValue(b, out int y) && y < count ? y : -1;
                    if (ma == mb) continue;
                    bool bears = c.Pn > 0;
                    if (pass == 0)
                    {
                        if (bears && ma >= 0) held[ma] = true;
                        if (bears && mb >= 0) held[mb] = true;
                        continue;
                    }

                    if (bears) continue;
                    var at = _state[c.SA].X + c.RA;
                    var v = a.Velocity + a.AngularVelocity.Cross(at - a.Position);
                    if (b != null) v -= b.Velocity + b.AngularVelocity.Cross(at - b.Position);
                    if (ma >= 0 && !held[ma]) v += Gravity * within;
                    if (mb >= 0 && !held[mb]) v -= Gravity * within;
                    double closing = -v.Dot(c.N);
                    if (closing > 0.5 * Gravity.Length * within && closing > 1e-3 && closing * within > Math.Max(0, c.Left)) return true;
                }

            return false;
        }

        /// <summary>[sivi-govde] The last substep's contacts on the bodies asked for, by the number each has.</summary>
        internal void HoldingUp(Dictionary<SceneBody, int> movers, List<LiquidBody.Support> into)
        {
            bool first = !(_h > 0);
            if (first) MeetFirst(movers);
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.A < 0 || c.A >= Bodies.Count || c.B >= Bodies.Count) continue;
                SceneBody a = Bodies[c.A];
                var b = c.B >= 0 ? Bodies[c.B] : null;
                int ma = movers.TryGetValue(a, out int x) ? x : -1, mb = b != null && movers.TryGetValue(b, out int y) ? y : -1;
                if (ma == mb) continue;
                Vec3 film = Vec3.Zero, twist = Vec3.Zero;
                double mu = c.Mu;
                if (!first && c.Film > 0)
                {
                    // [film-kayma] What rides on its film is held back by the film's shear and by no more: taken for dry, it was foreseen to stop where it glides on.
                    ref var f = ref _films[c.Film - 1];
                    film = FilmPush(in f);
                    double bears = c.Pn + f.P;
                    if (bears > 0) mu = Math.Min(mu, (c.Mu * c.Pn + Math.Sqrt(f.Ps1 * f.Ps1 + f.Ps2 * f.Ps2)) / bears);
                }

                var force = first ? Vec3.Zero : (c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2 + film) / _h;
                // [emen-film] The film pulls at its face's middle and holds the face from tilting, not at the one corner that keeps its number: taken there, a steel cylinder of
                // 1 N, its film pulling with 97 N against its corners' 98, was tipped up off its glass's floor in the liquid's eyes, 34 mm in a quarter of a second, and threw
                // the water up that stood on it.
                if (!first && c.Film > 0)
                {
                    ref var f = ref _films[c.Film - 1];
                    twist = ((f.RA - c.RA).Cross(film) + FilmCouple(in f)) / _h;
                }

                double gap = force.LengthSquared == 0 ? Math.Max(0, first ? c.Sep : c.Left) : 0;
                if (c.Far) continue;
                // [film-kayma] under the mover where it has gone, not where the substep found it: gliding at 0.5 m/s it was held up half a millimetre behind its middle, and tipped back.
                var at = ma >= 0 ? _state[c.SA].X + _state[c.SA].DX + c.RA : _state[c.SB].X + _state[c.SB].DX + c.RB;
                var other = ma < 0 ? a : mb < 0 ? b : null;
                var speed = other == null ? Vec3.Zero : other.IsStatic && !other.IsKinematic ? other.SurfaceVelocity : other.Velocity + other.AngularVelocity.Cross(at - other.Position);
                into.Add(new LiquidBody.Support { A = ma, B = mb, At = at, Normal = c.N, Speed = ma < 0 ? speed * -1 : speed, Force = force, Mu = mu, Gap = gap, Twist = twist });
            }

            if (first) _contactCount = 0;
        }

        /// <summary>
        /// [ilk-temas] What the bodies asked for touch before the scene's first step. The liquids are stepped before the bodies, so a run began with no contact known: a glass on a
        /// table was taken to fall with its water, which was 7 µm down before the table was found, and weighed up to a third more or less than it does for the next 25 ms.
        /// </summary>
        private void MeetFirst(Dictionary<SceneBody, int> movers)
        {
            const double h = 1e-3;   // (for how far apart they may be, and how fast)
            int count = Bodies.Count;
            _contactCount = 0;
            if (movers.Count == 0) return;
            EnsureBodyArrays(count);
            if (_solverOf.Length < count) (_solverOf, _groupOf, _weldUf, _welded) = (new int[count], new WeldGroup?[count], new int[count], new bool[count]);
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                b.Slot = _solverOf[i] = i;
                _groupOf[i] = null;
                bool goes = !b.IsStatic;
                _state[i] = new BodyState { X = b.Position, V = b.Velocity, V0 = b.Velocity, W = b.AngularVelocity, W0 = b.AngularVelocity, InvMass = goes ? 1 / b.Mass : 0, InvI = goes ? b.InverseInertiaWorld() : Mat3.Zero };
            }

            foreach (var j in Joints) (j.ChildSlot, j.ParentSlot) = (j.ChildBody.Slot, j.ParentBody?.Slot ?? -1);
            KeyApart(0);
            _apartKeyed = false;   // the step keys them itself
            ComputeBounds(h);
            var work = _narrowMain;
            (work.Contacts, work.Count) = (_contacts, 0);
            foreach (var (body, m) in movers)
            {
                int a = body.Slot;
                if (a < 0 || a >= count || _shapes[a] == null) continue;
                if (GroundEnabled) CollideGroundSoil(a, h);
                for (int b = 0; b < count; b++)
                    if (b != a && _shapes[b] != null && Overlap(a, b) && !(movers.TryGetValue(Bodies[b], out int other) && (other == m || b < a))) TryPair(a, body, b, h, null);
            }

            (_contacts, _contactCount) = (work.Contacts, work.Count);
        }
    }
}
