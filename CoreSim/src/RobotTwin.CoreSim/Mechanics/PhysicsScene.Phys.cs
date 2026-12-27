using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    // [phys] Engine extensions: island sleeping, adaptive substeps for fast thin bodies (CCD guard),
    // torsional friction of round contact patches and floor grip that keeps the material pairs.
    public sealed partial class PhysicsScene
    {
        // ================================================================== floor grip

        /// <summary>
        /// When set, ground contacts use the measured material pair (body material on
        /// <see cref="GroundMaterial"/>) scaled so that a rubber tyre gets this static friction
        /// coefficient. Unlike <see cref="GroundFriction"/> a PLA chassis then still slides more
        /// easily than a rubber wheel and a steel caster than both.
        /// </summary>
        public double? GroundGrip { get; set; }

        private static readonly int RubberIndex = Materials.IndexOf("rubber");

        private static ContactProperties GripScaled(int bodyMaterial, int floor, double grip)
        {
            var pair = Materials.Pair(bodyMaterial, floor);
            var tyre = Materials.Pair(RubberIndex, floor);
            double k = tyre.StaticFriction > 1e-6 ? Math.Max(0, grip) / tyre.StaticFriction : 1;
            return new ContactProperties(pair.StaticFriction * k, pair.KineticFriction * k, pair.Restitution, pair.RollingResistance, pair.Stiffness);
        }

        /// <summary>Gauss-Seidel passes of the restitution solve (symmetric bounces of multi-point contacts).</summary>
        public int RestitutionPasses { get; set; } = 6;

        // ================================================================== torsional friction

        /// <summary>
        /// Radius of the contact patch of round bodies as a fraction of their radius (spin about the contact normal is resisted
        /// by μ·N·r_patch·2/3, the uniform-pressure disc result); null: Hertz's, from the load, the radius and the two materials.
        /// 0 leaves it out. Flat faces resolve spin through their several contact points.
        /// </summary>
        public double? SpinPatchFraction { get; set; }

        /// <summary>1/E* (1/Pa) of a body's material by its name: (1 − ν²)/E; a floor's as concrete.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _compliance = new System.Collections.Concurrent.ConcurrentDictionary<string, double>();

        private static double Compliance(SceneBody? b) => b == null ? (1 - 0.2 * 0.2) / 30e9 : _compliance.GetOrAdd(b.Material ?? string.Empty, name =>
        {
            var m = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(name);
            return m.E > 0 ? (1 - m.Nu * m.Nu) / m.E : 0;
        });

        private void SetupSpin(ref Contact c, Mat3 invIA, Mat3 invIB, in ContactProperties props, double rollRadius)
        {
            c.SpinR = 0;
            c.MassS = 0;
            c.SpinK = 0;
            c.Creep = 0;
            if (rollRadius <= 0 || SpinPatchFraction <= 0) return;
            double k = c.N.Dot((invIA + invIB) * c.N);
            if (k <= 0) return;
            c.MassS = 1 / k;
            if (SpinPatchFraction is { } fraction)
            {
                c.SpinR = fraction * rollRadius * (2.0 / 3.0);
                return;
            }

            // [hertz-leke] a ball's patch is a = ∛(3·N·R / 4E*) and its pressure Hertz's, which turning about the normal rubs with
            // (3π/16)·μ·N·a. One patch of 6 % of the radius for every ball held a steel ball's pivoting four to five times too
            // hard (its own is about 1 %), and it crept where a floor meets a wall, rolling on the one and pivoting on the other.
            c.SpinK = 3 * Math.PI / 16 * Math.Cbrt(0.75 * rollRadius * (Compliance(Bodies[c.A]) + Compliance(c.B >= 0 ? Bodies[c.B] : null)) / _h);
            c.SpinR = 0.5 * rollRadius;   // at most: the solve takes the load's
        }

        // ================================================================== tyre tread

        /// <summary>The tread points of a cylinder lying on its side that touch, gathered before their contacts are made.</summary>
        private struct TreadPoints
        {
            public Vec3 P0, P1, P2, N0, N1, N2;
            public double S0, S1, S2;
            public int F0, F1, F2, Count;
            public ContactProperties Props;

            public void Add(Vec3 p, Vec3 n, double sep, int feature, in ContactProperties props)
            {
                switch (Count)
                {
                    case 0: P0 = p; N0 = n; S0 = sep; F0 = feature; break;
                    case 1: P1 = p; N1 = n; S1 = sep; F1 = feature; break;
                    case 2: P2 = p; N2 = n; S2 = sep; F2 = feature; break;
                    default: return;
                }

                if (Count == 0) Props = props;
                Count++;
            }

            /// <summary>
            /// [dik-disk] Leaves the points that lie on the line it touches with: not those behind the lowest, farther off by more than they are aside of it (as of a box's corners,
            /// [ince-kenar]). A disc of 5 mm gliding on its end at 0.5 m/s, tilted by a millionth, had the middle of its side within the contact margin, 2.5 mm up: it was taken
            /// for a wheel on its tread, and the water under its face for none. It fell the last 0.13 mm to the floor and struck it with five times its weight.
            /// </summary>
            public void DropBehind()
            {
                int low = Count > 1 && S1 < S0 ? 1 : 0;
                if (Count > 2 && S2 < (low == 0 ? S0 : S1)) low = 2;
                var (at, n, s) = low == 0 ? (P0, N0, S0) : low == 1 ? (P1, N1, S1) : (P2, N2, S2);
                if (Count > 2 && Behind(P2, S2)) Count--;
                if (Count > 1 && Behind(P1, S1))
                {
                    (P1, N1, S1, F1) = (P2, N2, S2, F2);
                    Count--;
                }

                if (Count > 1 && Behind(P0, S0))
                {
                    (P0, N0, S0, F0) = (P1, N1, S1, F1);
                    (P1, N1, S1, F1) = (P2, N2, S2, F2);
                    Count--;
                }

                bool Behind(Vec3 p, double sep)
                {
                    double farther = sep - s;
                    if (!(farther > 0)) return false;
                    var aside = p - at;
                    return (aside - n * aside.Dot(n)).LengthSquared < farther * farther;
                }
            }
        }

        /// <summary>
        /// [phys] A tyre's tread on the ground: its points (edges and middle) hold it up, and one
        /// more contact at the patch's centre carries the friction and resists the rolling with their whole load. Two or three rigid points cannot
        /// share friction: one took the whole load and stuck while the others slid, so a turning wheel rolled about its
        /// edge, not its middle. The patch's centre weighs each point by how far it is pressed in, within
        /// <see cref="TreadDeflection"/> of the lowest (the middle for a level wheel, the lower edge for a cambered one).
        /// </summary>
        private void AddTread(int a, int b, ref TreadPoints t, double radius, double halfWidth, int featureBase, double h, bool roundB = false)
        {
            var nw = Narrow;
            if (t.Count == 0) return;
            t.DropBehind();
            if (t.Count == 1)
            {
                AddContact(a, b, t.P0, t.N0, t.S0, t.F0, t.Props, radius * RollsBy(a, b, roundB ? b : a, t.N0, t.S0, radius), h);
                ref var rim = ref nw.Contacts[nw.Count - 1];
                rim.RoundB = roundB;
                NoSpot(ref rim);
                rim.Runs = RunsBy(in rim, radius, halfWidth, h);
                return;
            }

            double low = Math.Min(t.S0, Math.Min(t.S1, t.Count > 2 ? t.S2 : double.PositiveInfinity));
            double deflect = Math.Max(1e-6, TreadDeflection);
            double w0 = Math.Max(0, deflect - (t.S0 - low)), w1 = Math.Max(0, deflect - (t.S1 - low)), w2 = t.Count > 2 ? Math.Max(0, deflect - (t.S2 - low)) : 0;
            double sw = w0 + w1 + w2;
            var centre = (t.P0 * w0 + t.P1 * w1 + t.P2 * w2) / sw;
            var normal = (t.N0 * w0 + t.N1 * w1 + t.N2 * w2).Normalized();
            double sep = (t.S0 * w0 + t.S1 * w1 + t.S2 * w2) / sw;
            int first = nw.Count;
            AddContact(a, b, t.P0, t.N0, t.S0, t.F0, t.Props, radius, h);
            AddContact(a, b, t.P1, t.N1, t.S1, t.F1, t.Props, radius, h);
            if (t.Count > 2) AddContact(a, b, t.P2, t.N2, t.S2, t.F2, t.Props, radius, h);
            for (int i = first; i < nw.Count; i++)
            {
                // their friction is the patch's: what one carried on its own a substep ago (a cylinder come down on its length from
                // one end) goes with it. Kept, nothing bounded or took back 0.06 N of it, and a cylinder at rest against a wall
                // rolled off by itself
                nw.Contacts[i].Mu = 0;
                nw.Contacts[i].Pt1 = nw.Contacts[i].Pt2 = 0;
                NoSpot(ref nw.Contacts[i]);
                // [sirt-yuvarlanma] and so is what resists its rolling: they all roll as it does, so each one's share points the same way as the others'
                // and one couple with the whole load is all of them together. A car's four wheels had sixteen of them to work out, and four do
                nw.Contacts[i].Rolling = false;
                nw.Contacts[i].Pr1 = nw.Contacts[i].Pr2 = 0;
            }

            int count = nw.Count - first;
            AddContact(a, b, centre, normal, sep, featureBase + 15, t.Props, radius, h);
            ref var c = ref nw.Contacts[nw.Count - 1];
            c.TreadFirst = first;
            c.TreadCount = count;
            c.RoundB = roundB;
            NoSpot(ref c);
            // The patch also resists turning on the spot (scrub): a line of uniform pressure across a level tread, μ·N·w/4.
            var sa = _state[c.SA];
            var invI = sa.InvI;
            if (c.SB >= 0) invI = invI + _state[c.SB].InvI;
            double k = c.N.Dot(invI * c.N);
            c.MassS = k > 0 ? 1 / k : 0;
            c.SpinR = c.MassS > 0 && !(c.Drag > 0) ? ScrubArm(roundB ? b : a, first, c.N, halfWidth, h, out double load, out double deep) : (load = deep = 0);   // (a roller touches at one place)
            if (c.SpinR > 0) TreadCreeps(ref c, roundB ? b : a, radius, load, deep);
            if (c.SpinR > 0 && _warm.TryGetValue(c.Key, out var ws)) c.Ps = ws.In(_h).Ps;

            // a cylinder on its tread touches along a line, not in a ball's spot: its points across its width hold it from turning. Told by the first body's shape alone,
            // a roller that came second had a ball's few microns for its whole width, and one on a pulley's side had none
            static void NoSpot(ref Contact c) => c.SpinR = c.SpinK = c.MassS = c.Creep = c.Ps = 0;
        }

        /// <summary>
        /// [egik-tekerlek] How far from its middle the patch of a tread rubs as it turns on the spot. It presses as deep as its load does what the two are made of (a steel coin 70 nm,
        /// a tyre 0.2 mm), and what a tilt lifts one side by, that much less there: across its whole width while level (w/4), a triangle at its lower edge when tilted
        /// further. A coin rolling 15° to 30° off upright had the couple of one flat on the floor: it lost energy six times as fast as on a slab, and rolled another way.
        /// </summary>
        private double ScrubArm(int round, int first, Vec3 n, double halfWidth, double h, out double load, out double deep)
        {
            var nw = Narrow;
            load = 0;
            for (int i = first; i < nw.Count; i++) load += nw.Contacts[i].Pn;
            ref var c = ref nw.Contacts[first];
            double lift = 2 * halfWidth * Math.Abs(Bodies[round].Orientation.Rotate(Vec3.UnitZ).Dot(n));
            deep = Math.Min(TreadDeflection, load / (h * c.Stiff));
            if (lift > deep) return 2 * halfWidth * (16.0 / 81) * deep / lift;
            double less = lift > 0 ? lift / deep : 0, whole = 1 - less / 2, middle = (0.5 - less / 3) / whole;
            return 2 * halfWidth * middle * middle * (1 - less * middle / 3) / whole;
        }

        /// <summary>
        /// [devrilme-direnci] How much of a cylinder's turning on its rim is rolling: about its axle, where the rim runs along what it stands on. Tipping over the corner takes
        /// it nowhere along the rim, and rolling resistance held that back too: a can fell 1 to 2 % slower than the closed form.
        /// [dik-silindir] And as far as its other side is off what it stands on: one that stands on its whole end rolls nowhere. A cylinder in a pile was held from giving way
        /// to its load that way, and the pile crept 1.2 mm a minute.
        /// </summary>
        private double RollsBy(int a, int b, int round, Vec3 n, double sep, double radius)
        {
            var axle = Bodies[round].Orientation.Rotate(Vec3.UnitZ);
            axle -= n * axle.Dot(n);
            double level = axle.Length;
            double off = Math.Min(1, (sep + 2 * radius * level) / TreadDeflection);
            if (level < 1e-9 || !(off > 0)) return 0;
            var turn = _state[SolverIndex(a)].W - (b >= 0 && SolverIndex(b) is var o && o >= 0 ? _state[o].W : Vec3.Zero);
            turn -= n * turn.Dot(n);
            double rolls = turn.Dot(axle) / level;
            const double Still = 1e-3;   // rad/s: at rest it is held from rolling as it was
            return off * Math.Sqrt((rolls * rolls + Still * Still) / (turn.LengthSquared + Still * Still));
        }

        /// <summary>A tread's friction contact: its own normal load and its points'.</summary>
        private double TreadLoad(in Contact c)
        {
            double pn = c.Pn;
            for (int i = c.TreadFirst; i < c.TreadFirst + c.TreadCount; i++) pn += _contacts[i].Pn;
            return pn;
        }

        private void SolveSpin(ref Contact c)
        {
            ref var sa = ref _state[c.SA];
            var dw = sa.W;
            if (c.B >= 0) dw -= _state[c.SB].W;
            double creep = CreepOf(in c, c.MassS), lambda = -(dw.Dot(c.N) + creep * c.Ps) * c.MassS / (1 + creep * c.MassS);
            double load = c.TreadCount > 0 ? TreadLoad(in c) : c.Pn;
            double max = c.Mu * load * (c.SpinK > 0 ? Math.Min(c.SpinR, c.SpinK * Math.Cbrt(Math.Max(0, load))) : c.SpinR);
            double next = Math.Max(-max, Math.Min(max, c.Ps + lambda));
            double d = next - c.Ps;
            c.Ps = next;
            if (d != 0) ApplyAngular(c.SA, c.SB, c.N * d);
        }

        // ================================================================== CCD guard

        /// <summary>Largest fraction of its thinnest half-size a body may travel in one substep.</summary>
        public double MaxTravelFraction { get; set; } = 0.5;

        /// <summary>Upper bound of substeps per <see cref="Step"/> added by the CCD guard.</summary>
        public int MaxCcdSubsteps { get; set; } = 64;

        /// <summary>
        /// Speculative contacts catch most fast bodies; this guard additionally shortens the
        /// substep when a small or thin body would otherwise move more than half its thickness
        /// per substep (bullets, flicked parts, a 3 mm arm swung by a servo).
        /// </summary>
        private int CcdSubsteps(double dt, int n)
        {
            if (MaxTravelFraction <= 0) return n;
            int need = n;
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if ((b.IsStatic && !b.IsKinematic) || !b.Collides) continue;   // [rigidbody] a kinematic body can be fast too
                var s = b.EffectiveShape;
                if (s == null || s.Kind == ShapeKind.Mesh) continue;
                // Linear speed only: a body spinning in place (propeller, wheel, rotor) does not tunnel,
                // and counting its tip speed forced up to MaxCcdSubsteps for the whole scene.
                double speed = b.Velocity.Length;
                if (speed < 1e-6) continue;
                double thin = Thickness(s);
                double allowed = Math.Max(2e-4, MaxTravelFraction * thin);
                int k = (int)Math.Ceiling(speed * dt / allowed);
                if (k > need) need = Math.Max(need, Closing(i, b, s, dt, allowed));
            }

            return Math.Min(Math.Max(n, need), Math.Max(n, MaxCcdSubsteps));
        }

        /// <summary>
        /// [perf] The substeps a fast body needs for what it can reach in this step, by how fast it closes on each: the floor
        /// at its own speed, another body it may touch (its layers, its joints and its welds allowing) at the speed between
        /// them. Nothing in reach, or everything moving with it, nothing to tunnel through: a drone climbing at full throttle
        /// made the whole scene step four times finer for its 1 mm props, which climbed with the frame they were on.
        /// </summary>
        private int Closing(int i, SceneBody b, CollisionShape s, double dt, double allowed)
        {
            int k = 0;
            double travel = b.Velocity.Length * dt, reach = s.BoundingRadius + travel;
            if (GroundEnabled && (Terrain != null || b.Position.Z - reach <= GroundHeight(b.Position.X, b.Position.Y)))
            {
                // [ccd-zemin] a flat ground is closed on only by the speed toward it: a 3 mm shaft in a car running at 4 m/s along
                // it, its length's sphere touching the ground, stepped the whole scene six times finer for a fall it was not taking
                double toward = Terrain != null ? travel : Math.Max(0, -b.Velocity.Z) * dt;
                k = (int)Math.Ceiling(toward / allowed);
            }
            // [ccd-obek] what is welded to it is left out first: a part of a body of 364 parts fixed together looked at the other 363
            // at every step the body moved, their speeds and distances, to find at the end that it rides with each (the car's thin
            // parts took a third of its step so)
            var group = i < _groupOf.Length ? _groupOf[i] : null;
            var groups = _groupOf;
            int count = Bodies.Count, grouped = Math.Min(count, groups.Length);
            var velocity = b.Velocity;
            var position = b.Position;
            for (int j = 0; j < count; j++)
            {
                if (j == i || (group != null && j < grouped && ReferenceEquals(groups[j], group))) continue;
                ClosingLooks++;
                var o = Bodies[j];
                if (!o.Collides || o.EffectiveShape is not { } os) continue;
                double closing = (velocity - o.Velocity).Length * dt;
                int kj = (int)Math.Ceiling(closing / allowed);
                if (kj <= k) continue;
                double far = s.BoundingRadius + os.BoundingRadius + closing;
                if ((o.Position - position).LengthSquared > far * far) continue;
                if (!LayersMeet(b, o) || (b.PieceOf != 0 && b.PieceOf == o.PieceOf)) continue;
                if (_noCollide.Count > 0 && _noCollide.Contains(PairKey(i, j))) continue;
                k = kj;
            }

            return k;
        }

        /// <summary>[ccd-obek] How many other bodies the fast bodies were set against so far (for tests and the profiler).</summary>
        internal long ClosingLooks { get; private set; }

        private static double Thickness(CollisionShape s)
        {
            switch (s.Kind)
            {
                case ShapeKind.Box:
                    return Math.Min(s.HalfExtents.X, Math.Min(s.HalfExtents.Y, s.HalfExtents.Z));
                case ShapeKind.Sphere:
                    return s.Radius;
                case ShapeKind.Cylinder:
                    return Math.Min(s.Radius, s.HalfHeight);
                default:
                    return Math.Max(1e-3, 0.3 * s.BoundingRadius);
            }
        }

        // ================================================================== sleeping

        private sealed partial class SleepInfo
        {
            public double Timer;
            public bool Asleep;
            public Vec3 Position;
            public Quat Orientation;
            public Vec3 Force, Torque;
        }

        /// <summary>
        /// Islands of touching/jointed bodies that stay below <see cref="SleepLinearSpeed"/> and
        /// <see cref="SleepAngularSpeed"/> for <see cref="SleepTime"/> are frozen (no gravity, no
        /// solving, no creeping) until something moving reaches them, a force or a drive acts, or
        /// they are moved by hand. Islands with active drives, motors, wheels or propellers never sleep, nor a body that no
        /// contact pushes and no joint ties (it is falling or sinking, however slowly).
        /// </summary>
        public bool SleepEnabled { get; set; }

        public double SleepLinearSpeed { get; set; } = 0.002;
        public double SleepAngularSpeed { get; set; } = 0.03;
        public double SleepTime { get; set; } = 0.4;

        private readonly Dictionary<SceneBody, SleepInfo> _sleep = new Dictionary<SceneBody, SleepInfo>();
        private bool[] _asleep = new bool[16];
        private int[] _island = new int[16];
        private bool[] _held = new bool[16];
        private Vec3 _sleepGravity;
        private Vec3[] _extF = new Vec3[16], _extT = new Vec3[16];

        private bool Asleep(int slot) => slot >= 0 && slot < _asleep.Length && _asleep[slot];

        private bool JointAsleep(SceneJoint j)
        {
            int c = j.ChildBody.Slot;
            if (c < 0 || c >= _asleep.Length || c >= Bodies.Count || !ReferenceEquals(Bodies[c], j.ChildBody)) return false;
            bool child = _asleep[c] || j.ChildBody.IsStatic;
            if (!child) return false;
            if (j.ParentBody == null) return _asleep[c];
            int p = j.ParentBody.Slot;
            if (p < 0 || p >= Bodies.Count || !ReferenceEquals(Bodies[p], j.ParentBody)) return false;
            return (_asleep[p] || j.ParentBody.IsStatic) && (_asleep[c] || _asleep[p]);
        }

        /// <summary>True when the body is frozen by the sleep system.</summary>
        public bool IsSleeping(SceneBody body) => _sleep.TryGetValue(body, out var s) && s.Asleep;

        /// <summary>Wakes a body and all that fell asleep touching it.</summary>
        public void Wake(SceneBody body)
        {
            if (!_sleep.TryGetValue(body, out var s)) return;
            int pile = s.Pile;
            Rouse(s);
            if (pile != 0)
                foreach (var o in _sleep.Values)
                    if (o.Pile == pile) Rouse(o);
        }

        /// <summary>Wakes a body and leaves what it lies on asleep; one that carries far more than itself wakes with all of its pile.</summary>
        internal void WakeAlone(SceneBody body)
        {
            if (!_sleep.TryGetValue(body, out var s)) return;
            if (s.Bears) Wake(body);
            else Rouse(s);
        }

        private static void Rouse(SleepInfo s)
        {
            s.Asleep = false;
            s.Timer = 0;
            s.Pile = 0;
        }

        private static bool ActiveJoint(SceneJoint j) =>
            j.MotorTorque != 0 || j.Drive != JointDrive.None || j.Flows != 0;

        /// <summary>
        /// [uyku-kisa] Whether any body may be asleep: set where one is put to sleep, cleared when a step's look finds none. While
        /// none is, the step's start does not ask each body whether it sleeps (four look-ups a body in the bodies' table: a moving
        /// car of 364 parts spent a twentieth of its step asking).
        /// </summary>
        private bool _anyAsleep;

        // [uyku-kisa] the islands a driven joint, a wheel or a propeller has already kept awake in this step's start
        private int[] _wokenIsland = Array.Empty<int>();
        private int _wokenTick;

        private void BeginSleep(double dt)
        {
            int count = Bodies.Count;
            if (_asleep.Length < count)
            {
                Array.Resize(ref _asleep, Math.Max(count, _asleep.Length * 2));
                Array.Resize(ref _island, Math.Max(count, _island.Length * 2));
                Array.Resize(ref _extF, _asleep.Length);
                Array.Resize(ref _extT, _asleep.Length);
            }

            for (int i = 0; i < count; i++)
            {
                if (SitsOut(Bodies[i])) continue;
                _extF[i] = Bodies[i].ExternalForce;
                _extT[i] = Bodies[i].ExternalTorque;
            }

            Array.Clear(_asleep, 0, _asleep.Length);
            if (!SleepEnabled)
            {
                if (_sleep.Count > 0) _sleep.Clear();
                return;
            }

            bool gravityChanged = !(Gravity.X == _sleepGravity.X && Gravity.Y == _sleepGravity.Y && Gravity.Z == _sleepGravity.Z);
            _sleepGravity = Gravity;

            // Wake bodies that were disturbed from outside since they fell asleep.
            for (int i = 0; _anyAsleep && i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || !_sleep.TryGetValue(b, out var s) || !s.Asleep) continue;
                double w = b.Mass * Math.Max(0.1, Gravity.Length);
                bool moved = (b.Position - s.Position).LengthSquared > 1e-12 || Math.Abs(QDot(b.Orientation, s.Orientation)) < 1 - 1e-10;
                bool pushed = (b.ExternalForce - s.Force).Length > 0.05 * w + 1e-3 ||
                              (b.ExternalTorque - s.Torque).Length > 0.05 * w * Math.Max(0.01, b.EffectiveShape?.BoundingRadius ?? 0.05) + 1e-5;
                bool kicked = b.Velocity.LengthSquared > 1e-12 || b.AngularVelocity.LengthSquared > 1e-12;
                if (moved || pushed || kicked || gravityChanged) WakeIsland(i);
            }

            WakeUnheld();   // [uyku-uyan] Mechanics/PhysicsScene.SleepHolds.cs

            // Islands that contain anything actively driven stay awake.
            if (_wokenIsland.Length < count) _wokenIsland = new int[Math.Max(count, 2 * _wokenIsland.Length)];
            if (++_wokenTick == int.MaxValue)
            {
                Array.Clear(_wokenIsland, 0, _wokenIsland.Length);
                _wokenTick = 1;
            }

            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || !ActiveJoint(j)) continue;
                KeepAwake(j.ChildBody);
                if (j.ParentBody != null) KeepAwake(j.ParentBody);
            }

            foreach (var wh in Wheels)
                if (wh.Body is SceneBody sb)
                    KeepAwake(sb);
            foreach (var pr in Propellers)
                if (pr.Body is SceneBody sb)
                    KeepAwake(sb);

            // A moving awake body that reaches a sleeping one wakes its island. [bigscene] The sleepers sorted along x: each
            // mover looks only at those within its reach along x (every pair before: a thousand-body scene spent two thirds
            // of its rigid-body time here). Waking only ever wakes, and a body woken now has no speed to wake others in this
            // pass, so the order the pairs are met in does not change which islands wake.
            _sleepers.Clear();
            double maxR = 0;
            for (int k = 0; _anyAsleep && k < count; k++)
            {
                var b = Bodies[k];
                if (b.IsStatic || b.EffectiveShape is not { } sb || !IsAsleep(b)) continue;
                _sleepers.Add((b.Position.X, k));
                maxR = Math.Max(maxR, sb.BoundingRadius);
            }

            if (_sleepers.Count > 0)
            {
                _sleepers.Sort(SleeperOrder);
                for (int i = 0; i < count; i++)
                {
                    var a = Bodies[i];
                    if ((a.IsStatic && !a.IsKinematic) || IsAsleep(a)) continue;   // [rigidbody] a moving kinematic body wakes what it reaches
                    var sa = a.EffectiveShape;
                    if (sa == null || !a.Collides) continue;
                    double va = a.Velocity.Length + a.AngularVelocity.Length * sa.BoundingRadius;
                    if (va < SleepLinearSpeed) continue;
                    double ra = sa.BoundingRadius + va * dt * 2 + 0.003;
                    double reach = ra + maxR, from = a.Position.X - reach, to = a.Position.X + reach;
                    int lo = 0, hi = _sleepers.Count;
                    while (lo < hi)
                    {
                        int mid = (lo + hi) >> 1;
                        if (_sleepers[mid].X < from) lo = mid + 1;
                        else hi = mid;
                    }

                    for (int s = lo; s < _sleepers.Count && _sleepers[s].X <= to; s++)
                    {
                        int k = _sleepers[s].K;
                        var b = Bodies[k];
                        if (k == i || !IsAsleep(b)) continue;
                        double r = ra + b.EffectiveShape!.BoundingRadius;
                        if ((a.Position - b.Position).LengthSquared <= r * r) WakeIsland(k);
                    }
                }
            }

            bool any = false;
            for (int i = 0; _anyAsleep && i < count; i++)   // (all false already: cleared above)
            {
                var b = Bodies[i];
                _asleep[i] = !b.IsStatic && IsAsleep(b);
                if (_asleep[i])
                {
                    any = true;
                    Still(b);
                }
            }

            _anyAsleep = any;
        }

        /// <summary>
        /// [uyku-defteri] A part put to sleep is stopped by what it rests on: the last of its motion (a rolling cylinder's 4e-7 m/s) goes into
        /// the ground's book. Left out, a world of dropped parts was short of a hundred-millionth of its momentum, and by one jump.
        /// </summary>
        private void Still(SceneBody b)
        {
            if (b.Velocity.LengthSquared + b.AngularVelocity.LengthSquared == 0) return;
            if (b.Sheet == null)
            {
                var (p, l) = Own(b, b.Mass, b.Inertia);
                _momLinear[(int)MomentumSource.Ground] -= p;
                _momAngular[(int)MomentumSource.Ground] -= l;
            }

            b.Velocity = Vec3.Zero;
            b.AngularVelocity = Vec3.Zero;
        }

        /// <summary>
        /// [uyku-kisa] A driven body keeps its island awake: once for an island in a step's start (each of a car's ten driven joints,
        /// its wheels too, went over every body of the scene to rouse the same island again).
        /// </summary>
        private void KeepAwake(SceneBody b)
        {
            int slot = b.Slot;
            if (slot < 0 || slot >= Bodies.Count || !ReferenceEquals(Bodies[slot], b))
            {
                Wake(b);
                return;
            }

            int id = slot < _island.Length ? _island[slot] : -1;
            if (id >= 0 && id < _wokenIsland.Length)
            {
                if (_wokenIsland[id] == _wokenTick)
                {
                    Wake(b);   // the island has been roused; the body itself and what sleeps in its pile, as before
                    return;
                }

                _wokenIsland[id] = _wokenTick;
            }

            WakeIsland(slot);
        }

        private readonly List<(double X, int K)> _sleepers = new List<(double X, int K)>();
        private static readonly Comparison<(double X, int K)> SleeperOrder = (p, q) => p.X != q.X ? p.X.CompareTo(q.X) : p.K.CompareTo(q.K);

        private static double QDot(Quat a, Quat b) => a.W * b.W + a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        internal bool IsAsleep(SceneBody b) => _sleep.TryGetValue(b, out var s) && s.Asleep;

        private void WakeBody(SceneBody b)
        {
            if (b.Slot >= 0 && b.Slot < Bodies.Count && ReferenceEquals(Bodies[b.Slot], b)) WakeIsland(b.Slot);
            else Wake(b);
        }

        private void WakeIsland(int slot)
        {
            Wake(Bodies[slot]);
            int id = slot < _island.Length ? _island[slot] : -1;
            for (int i = 0; i < Bodies.Count; i++)
            {
                if (i == slot || id < 0 || i >= _island.Length || _island[i] != id) continue;
                if (_sleep.TryGetValue(Bodies[i], out var s)) Rouse(s);
            }
        }

        private int[] _uf = new int[16];

        private int Find(int x)
        {
            while (_uf[x] != x) x = _uf[x] = _uf[_uf[x]];
            return x;
        }

        private void EndSleep(double dt)
        {
            if (!SleepEnabled) return;
            int count = Bodies.Count;
            if (_uf.Length < count) Array.Resize(ref _uf, Math.Max(count, _uf.Length * 2));
            for (int i = 0; i < count; i++) _uf[i] = i;

            // Islands: last substep's contacts between dynamic bodies and every live joint.
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.B < 0 || Bodies[c.B].IsStatic || Bodies[c.A].IsStatic) continue;
                _uf[Find(c.A)] = Find(c.B);
            }

            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || j.ParentBody == null) continue;
                int a = j.ChildBody.Slot, b = j.ParentBody.Slot;
                if (a < 0 || b < 0 || a >= count || b >= count || Bodies[a].IsStatic || Bodies[b].IsStatic) continue;
                _uf[Find(a)] = Find(b);
            }

            // [d20-8] a taut wire ties its ends' islands (a slack one ties nothing)
            foreach (var t in Tethers)
            {
                if (!t.Taut) continue;
                int a = TetherSlot(t.A), b = TetherSlot(t.B), before = Ties(a) ? a : -1;
                foreach (var w in t.Wraps) Tie(TetherSlot(w.Body));   // [tel-halka] and what it runs round or through
                Tie(b);
                bool Ties(int s) => s >= 0 && s < count && !Bodies[s].IsStatic;
                void Tie(int s)
                {
                    if (!Ties(s)) return;
                    if (before >= 0) _uf[Find(before)] = Find(s);
                    before = s;
                }
            }

            // [couple] A gear, belt or screw ties its two shafts into one island: a driven screw keeps its nut awake.
            foreach (var c in Couplings)
            {
                int a = c.A.ChildBody.Slot, b = c.B.ChildBody.Slot;
                if (a < 0 || b < 0 || a >= count || b >= count || Bodies[a].IsStatic || Bodies[b].IsStatic) continue;
                _uf[Find(a)] = Find(b);
            }

            // Bodies that must stay awake (driven, wheels, propellers) taint their islands.
            var awakeRoots = new HashSet<int>();
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || !ActiveJoint(j)) continue;
                int c = j.ChildBody.Slot;
                if (c >= 0 && c < count) awakeRoots.Add(Find(c));
                if (j.ParentBody is { } pb && pb.Slot >= 0 && pb.Slot < count) awakeRoots.Add(Find(pb.Slot));
            }

            foreach (var wh in Wheels)
                if (wh.Body is SceneBody sb && sb.Slot >= 0 && sb.Slot < count)
                    awakeRoots.Add(Find(sb.Slot));
            foreach (var pr in Propellers)
                if (pr.Body is SceneBody sb && sb.Slot >= 0 && sb.Slot < count)
                    awakeRoots.Add(Find(sb.Slot));

            // [d20-1] Only what something holds can rest: a body no contact pushes and no joint ties is falling, or sinking
            // through the air or water under it however slowly (a sheet on its air cushion slept half a millimetre up).
            if (_held.Length < count) _held = new bool[Math.Max(count, 2 * _held.Length)];
            Array.Clear(_held, 0, _held.Length);
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (!(c.Pn > 0)) continue;
                if (c.A >= 0 && c.A < count) _held[c.A] = true;
                if (c.B >= 0 && c.B < count) _held[c.B] = true;
            }

            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                int a = j.ChildBody.Slot;
                if (a >= 0 && a < count) _held[a] = true;
                if (j.ParentBody is { } pb && pb.Slot >= 0 && pb.Slot < count) _held[pb.Slot] = true;
            }

            // [d20-8] a weight hanging on a taut wire is held; on a slack one it is falling
            foreach (var t in Tethers)
            {
                if (!t.Taut) continue;
                int a = TetherSlot(t.A), b = TetherSlot(t.B);
                if (a >= 0 && a < count) _held[a] = true;
                if (b >= 0 && b < count) _held[b] = true;
                foreach (var w in t.Wraps)
                    if (TetherSlot(w.Body) is var on && on >= 0 && on < count) _held[on] = true;
            }

            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic) continue;
                if (!_sleep.TryGetValue(b, out var s)) _sleep[b] = s = new SleepInfo();
                if (s.Asleep) continue;
                var shape = b.EffectiveShape;
                double r = shape?.BoundingRadius ?? 0.05;
                bool slow = _held[i] && b.Velocity.Length < SleepLinearSpeed && b.AngularVelocity.Length < SleepAngularSpeed &&
                            b.AngularVelocity.Length * r < SleepLinearSpeed;
                s.Timer = slow ? s.Timer + dt : 0;
            }

            // Island = min timer of its members.
            var islandReady = new Dictionary<int, bool>();
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic) continue;
                int root = Find(i);
                _island[i] = root;
                bool ready = !awakeRoots.Contains(root) && _sleep[b].Timer >= SleepTime || _sleep[b].Asleep;
                islandReady[root] = islandReady.TryGetValue(root, out var prev) ? prev && ready : ready;
            }

            List<int>? asleep = null;
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic) continue;
                var s = _sleep[b];
                if (s.Asleep || !islandReady[_island[i]]) continue;
                (asleep ??= new List<int>()).Add(i);
                s.Asleep = true;
                _anyAsleep = true;   // [uyku-kisa]
                s.Position = b.Position;
                s.Orientation = b.Orientation;
                s.Force = _extF[i];
                s.Torque = _extT[i];
                Still(b);
            }

            if (asleep != null) NoteSupports(asleep);   // [uyku-uyan]
            if (_sleep.Count > 2 * count + 16)
            {
                var live = new HashSet<SceneBody>(Bodies);
                foreach (var k in new List<SceneBody>(_sleep.Keys))
                    if (!live.Contains(k))
                        _sleep.Remove(k);
            }
        }
    }
}
