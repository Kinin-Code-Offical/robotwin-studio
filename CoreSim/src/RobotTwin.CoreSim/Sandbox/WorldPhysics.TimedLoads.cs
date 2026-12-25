using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yuk-cizelgesi] The world's timed loads (<see cref="TimedLoad"/>): forces, torques, blows, speeds and accelerations put
    /// on its parts at their times. A step gives the mean of the load's shape over it, so a blow of 0.2 ms and a push of 2 s
    /// both give their whole impulse. A force at a place turns the part by where that place is now. A speed is held by the
    /// solver itself (<see cref="SceneHold"/>), as exactly on a machine's link as on a loose box.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private const string TimedLoadSite = "zamanlı yük";

        private sealed class RunningLoad
        {
            public TimedLoad Load = null!;
            public Item? Item;
            public SceneJoint? Joint;                // [yuk-eklem] the hinge or the slide it acts on
            public (JointDrive Drive, double Speed, double Angle, double Most, double Stiffness, double Damping)? Own;   // and that joint's own drive, while the load has it
            public bool On;
            public double Since;                     // the start of the one that is on
            public bool Told;                        // its start is in the log
            public double? Fired;                    // [yuk-tetik] when what it waits for happened (Sandbox/WorldPhysics.LoadEvents.cs)
            public double? MetAt;                    // the last step the parts it waits for touched
            public HashSet<string>? Inside;          // who was in its zone
            public bool Past;                        // its pin was past its level
            public bool Parted;                      // [canli-kirilma] what it acts on broke: its solids gathered again
            public List<List<SceneBody>> Bodies = new List<List<SceneBody>>();   // what it acts on, by what is bolted together
            public readonly List<SceneHold> Holds = new List<SceneHold>();
            public double Path;                      // how far a held speed should have gone
            public Vec3 Force, Torque, Point;        // in the last step
            public double Level;                     // its mean over the last step, of its full value
            public Vec3 Value;                       // that mean itself, in its unit (world axes)
            public int Way = 1;                      // [yuk-kayit] −1: its size's function has turned it round
            public readonly double[] Ways = new double[3];   // [yuk-formul] how far each held part of a speed should have gone
            public readonly List<int> HoldPart = new List<int>();   // and which part each hold keeps
            public SceneBody? Piece;                 // [canli-kirilma] the piece of a broken part its point is on, where on it, and how the part lies to it
            public Vec3 PieceAt;
            public Quat PieceTurn;
            public double Follows;                   // [kirik-itis] and how fast what pushes there goes by now, along its push
            public (Vec3 Vector, Quat Pose, double From, double To, double Path, Vec3 Ways) Asked;   // [kirik-firlatma] a speed's step as it began, for the pieces of what breaks in it
        }

        private List<RunningLoad> _timedLoads = new List<RunningLoad>();

        /// <summary>The timed loads of the world, as they run.</summary>
        public IReadOnlyList<TimedLoad> TimedLoads => _timedLoads.Select(r => r.Load).ToList();

        /// <summary>What a timed load does now: its force and torque (N, N·m, world axes, the step's mean), where, and how much of its value is on (−1 … 1); null when it is not on.</summary>
        public (Vec3 Force, Vec3 Torque, Vec3 Point, double Level)? TimedLoadNow(string id)
        {
            foreach (var r in _timedLoads)
                if (r.On && string.Equals(r.Load.Id, id, StringComparison.OrdinalIgnoreCase)) return (r.Force, r.Torque, r.Point, r.Level);
            return null;
        }

        /// <summary>[yuk-formul] A timed load's value now, in its unit: the step's mean, world axes; null when it is not on.</summary>
        public Vec3? TimedLoadValue(string id)
        {
            foreach (var r in _timedLoads)
                if (r.On && string.Equals(r.Load.Id, id, StringComparison.OrdinalIgnoreCase)) return r.Value;
            return null;
        }

        /// <summary>[yuk-kayit] How many times the loads that run were put in place of others: who keeps their curves looks for new ones then.</summary>
        internal int TimedLoadsGiven { get; private set; }

        /// <summary>
        /// [yuk-kayit] A timed load in three numbers, as a recording keeps it: its value with its sign (its unit; along its vector, a joint's
        /// along its axis, its size where its direction turns), and the size of the force and of the torque it takes (N, N·m); nought when it is not on.
        /// </summary>
        public (double Value, double Force, double Torque) TimedLoadReading(string id)
        {
            foreach (var r in _timedLoads)
            {
                if (!r.On || !string.Equals(r.Load.Id, id, StringComparison.OrdinalIgnoreCase)) continue;
                var l = r.Load;
                double value = l.OfJoint ? r.Value.X : l.HasFunctions ? r.Way * r.Value.Length : l.Track != null ? r.Value.Length : r.Level * l.Vector.Length;
                return (value, r.Force.Length, r.Torque.Length);
            }

            return (0, 0, 0);
        }

        /// <summary>
        /// Puts these loads in place of the ones that run: the document's after an edit while the world runs. A load that did not
        /// change goes on as it was; a changed one is taken up where its new times have it now.
        /// </summary>
        public void SetTimedLoads(IEnumerable<TimedLoad>? loads)
        {
            var next = new List<RunningLoad>();
            foreach (var l in loads ?? Enumerable.Empty<TimedLoad>())
            {
                if (l.Problem() != null) continue;
                var old = _timedLoads.FirstOrDefault(r => r.Load.Same(l));
                if (old != null)
                {
                    next.Add(old);
                    _timedLoads.Remove(old);
                }
                else
                {
                    var r = new RunningLoad { Load = l.Clone(), Item = !l.OfJoint && _items.TryGetValue(l.Target, out var it) ? it : null };
                    if (l.OfJoint) r.Joint = Scene.Joints.FirstOrDefault(j => j.Kind is JointKind.Hinge or JointKind.Slider && string.Equals(j.Id, l.Target, StringComparison.OrdinalIgnoreCase));
                    if (l.When != null && _timedLoads.FirstOrDefault(x => x.Load.Id == l.Id && x.Load.Target == l.Target && LoadTrigger.Same(x.Load.When, l.When)) is { } was)
                        (r.Fired, r.MetAt, r.Inside, r.Past) = (was.Fired, was.MetAt, was.Inside, was.Past);   // [yuk-tetik] what it waits for has happened all the same
                    next.Add(r);
                }
            }

            foreach (var gone in _timedLoads) Release(gone);
            _timedLoads = next;
            TimedLoadsGiven++;
            if (next.Count == 0) Scene.Applied.Clear();
            if (!next.Any(r => r.Load.OfWorld)) SetAround(Vec3.Zero, Vec3.Zero);
            KeepForLoadEvents();
        }

        private void StepTimedLoads()
        {
            Scene.Applied.Clear();
            StepPull();   // [elle-cekme] Sandbox/WorldPhysics.Pull.cs
            WatchLoadEvents();   // [yuk-tetik] Sandbox/WorldPhysics.LoadEvents.cs
            double t0 = Scene.Time, t1 = t0 + Step;
            StepAround(t0, t1);
            foreach (var r in _timedLoads)
            {
                if (r.Load.OfWorld) continue;
                if (r.Load.OfJoint)
                {
                    StepJointLoad(r, t0, t1);   // [yuk-eklem] Sandbox/WorldPhysics.JointLoads.cs
                    continue;
                }

                double zero = r.Load.When == null ? 0 : r.Fired ?? double.NaN;   // its times are counted from here
                var on = r.Item == null || double.IsNaN(zero) ? null : r.Load.On(t0 - zero, t1 - zero) + zero;
                if (on is not { } since)
                {
                    if (r.On) Finish(r);
                    continue;
                }

                if (!r.On || since != r.Since)
                {
                    Release(r);
                    r.On = true;
                    r.Since = since;
                    r.Path = 0;
                    r.Bodies = LoadedBodies(r.Item!, r.Load.Whole);
                    TellStart(r);
                }

                if (r.Parted)
                {
                    r.Parted = false;
                    r.Bodies = LoadedBodies(r.Item!, r.Load.Whole);
                }

                r.Force = r.Torque = Vec3.Zero;
                if (PoseOf(r.Item!.Object.Id) is not { } pose) continue;
                if (r.Piece is { } piece) pose = (piece.Position, (piece.Orientation * r.PieceTurn).Normalized());
                r.Point = r.Piece is { } on1 ? on1.Position + on1.Orientation.Rotate(r.PieceAt)
                    : r.Load.Point is { } at ? pose.Position + pose.Orientation.Rotate(at) : MiddleOf(r.Bodies.SelectMany(g => g));
                var vector = r.Load.Local ? pose.Orientation.Rotate(r.Load.Vector) : r.Load.Vector;
                r.Asked = (vector, pose.Orientation, t0 - since, t1 - since, r.Path, new Vec3(r.Ways[0], r.Ways[1], r.Ways[2]));
                if (r.Load.HasFunctions) Follow(r, pose.Orientation, t0 - since, t1 - since);   // [yuk-formul] Sandbox/WorldPhysics.LoadFunctions.cs
                else if (r.Load.IsSpeed) GiveSpeed(r, vector, t0 - since, t1 - since);
                else Push(r, vector, t0 - since, t1 - since);
                if (r.Level == 0 && !r.Load.IsSpeed) continue;
                foreach (var group in r.Bodies)
                    foreach (var b in group) Scene.Wake(b);
            }
        }

        // ------------------------------------------------------------------ the whole world

        private Vec3 _gravityAdded;

        /// <summary>[yuk-ortam] The step's winds and gravities over the whole world, each its mean over the step, added to the world's own.</summary>
        private void StepAround(double t0, double t1)
        {
            Vec3 wind = Vec3.Zero, gravity = Vec3.Zero;
            bool any = false;
            foreach (var r in _timedLoads)
            {
                if (!r.Load.OfWorld) continue;
                any = true;
                double zero = r.Load.When == null ? 0 : r.Fired ?? double.NaN;
                if ((double.IsNaN(zero) ? null : r.Load.On(t0 - zero, t1 - zero) + zero) is not { } since)
                {
                    if (r.On) Finish(r);
                    continue;
                }

                if (!r.On || since != r.Since)
                {
                    r.On = true;
                    r.Since = since;
                    TellStart(r);
                }

                var l = r.Load;
                r.Value = (l.HasFunctions ? l.VectorSum(t0 - since, t1 - since, new LoadState(t0, Vec3.Zero, Vec3.Zero)) : l.Vector * l.ShapeSum(t0 - since, t1 - since)) / Step;
                r.Way = l.Turning || r.Value.Dot(l.Vector) >= 0 ? 1 : -1;
                double most = l.Peak().Most;
                r.Level = l.HasFunctions ? most > 0 ? r.Value.Length / most : 0 : l.ShapeSum(t0 - since, t1 - since) / Step;
                if (l.Kind == TimedLoadKind.Wind) wind += r.Value;
                else gravity += r.Value;
            }

            if (any) SetAround(wind, gravity);
        }

        private void SetAround(Vec3 wind, Vec3 gravity)
        {
            Scene.WindAdded = wind;
            if (gravity.Equals(_gravityAdded)) return;
            // what is higher or lower under the new gravity than under the old is the gravity's to give
            double before = Energy.Started ? MechanicalEnergy() : 0;
            Scene.Gravity += gravity - _gravityAdded;
            _gravityAdded = gravity;
            if (gravity.LengthSquared == 0 && Scene.Gravity is var g) Scene.Gravity = new Vec3(Tidy(g.X), Tidy(g.Y), Tidy(g.Z));
            if (Energy.Started)
            {
                double gave = MechanicalEnergy() - before;
                _markStore += gave;
                Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, gave, TimedLoadSite);
            }

            foreach (var b in Scene.Bodies)
                if (!b.IsStatic) Scene.Wake(b);

            static double Tidy(double v) => Math.Abs(v) < 1e-12 ? 0 : v;
        }

        // ------------------------------------------------------------------ pushes

        private void Push(RunningLoad r, Vec3 vector, double from, double to)
        {
            var l = r.Load;
            bool blow = l.Kind is TimedLoadKind.Impulse or TimedLoadKind.Twist;
            double mean;
            if (!blow) mean = r.Level = l.ShapeSum(from, to) / Step;
            else
            {
                double part = l.AtOnce ? 1 : l.ShapeSum(0, l.Duration) is var whole && whole > 0 ? l.ShapeSum(from, to) / whole : 0;   // of the blow, in this step
                mean = part / Step;
                r.Level = l.AtOnce ? 1 : l.ShapeSum(from, to) / Step;
            }

            var value = vector * mean;
            if (l.Track != null)
            {
                value = l.TrackSum(from, to) / Step;   // [elle-cekme] a recorded pull's force as it was, each way
                r.Level = vector.Length > 0 ? value.Length / vector.Length : 0;
            }

            Apply(r, value);
        }

        /// <summary>A push or a twist on the part over the step.</summary>
        private void Apply(RunningLoad r, Vec3 value)
        {
            var l = r.Load;
            r.Value = value;
            if (value.LengthSquared == 0) return;
            if (l.Turns)
            {
                // a twist is the part's own, whatever is joined to it: the joints carry it on
                var own = SolidsOf(r.Item!).Where(b => !b.IsStatic).ToList();
                double mass = own.Sum(b => Math.Max(0, b.Mass));
                if (!(mass > 0)) return;
                foreach (var b in own) Give(b, b.Position, Vec3.Zero, value * (b.Mass / mass), false);
                r.Torque = value;
                return;
            }

            // through the part's centre of mass, shared by its solids as their masses (the whole's, when it is on the whole)
            var bodies = l.Whole ? r.Bodies.SelectMany(g => g).ToList() : SolidsOf(r.Item!).Where(b => !b.IsStatic).ToList();
            double total = bodies.Sum(b => Math.Max(0, b.Mass));
            if (!(total > 0)) return;
            if (!l.Whole) r.Point = l.Point == null ? MiddleOf(bodies) : r.Point;
            bool field = l.Kind == TimedLoadKind.Acceleration;
            r.Force = field ? value * total : value;
            if (field || l.Point == null || l.Whole)
            {
                foreach (var b in bodies) Give(b, b.Position, r.Force * (b.Mass / total), Vec3.Zero, true);
                return;
            }

            // (a part that only bent is still one: it holds what pushes it, [canli-hasar])
            if (r.Piece is { IsStatic: false } piece && l.Kind == TimedLoadKind.Force && _breaks.Exists(b => string.Equals(b.ObjectId, r.Item!.Object.Id, StringComparison.OrdinalIgnoreCase))) Follow(r, piece, value);
            else if ((r.Piece ?? Nearest(bodies, r.Point)) is { } near) Give(near, r.Point, value, Vec3.Zero, false);
        }

        /// <summary>
        /// [kirik-itis] A force on a piece of what broke under it. What pushes has a mass of its own, the one that weighs the force: it
        /// goes after a piece that gives way no faster than it would fall, and pushes as hard as it did on one that something holds.
        /// The bare force drove a 0.4 g chip at 200 N, thousands of metres a second, into everything round it, and left the part dust.
        /// </summary>
        private void Follow(RunningLoad r, SceneBody piece, Vec3 value)
        {
            double size = value.Length;
            var along = value / size;
            double now = (piece.Velocity + piece.AngularVelocity.Cross(piece.Orientation.Rotate(r.PieceAt))).Dot(along);
            if (r.Holds.Count != 1 || !ReferenceEquals(r.Holds[0].Body, piece))
            {
                foreach (var old in r.Holds) Scene.Holds.Remove(old);
                r.Holds.Clear();
                r.HoldPart.Clear();
                var made = new SceneHold(piece, along, false) { Local = r.PieceAt, Pushes = true };
                r.Holds.Add(made);
                r.HoldPart.Add(0);
                Scene.Holds.Add(made);
                r.Follows = now;
            }
            // what holds the piece back holds back what pushes it, which leans on the piece and is not thrown back by it
            else if (r.Holds[0].Enabled) r.Follows = Math.Max(0, r.Follows - Math.Max(0, r.Holds[0].Asked - now));

            var h = r.Holds[0];
            h.Direction = along;
            h.Limit = size;
            h.SpeedFrom = r.Follows;
            h.SpeedTo = r.Follows += StandardFall * Step;
            h.Enabled = now <= h.SpeedTo;   // it only pushes: a piece that runs ahead goes on by itself
            r.Force = along * (h.Enabled ? h.Force : 0);
        }

        private const double StandardFall = 9.80665;

        private void Give(SceneBody b, Vec3 point, Vec3 force, Vec3 torque, bool spread)
        {
            if (spread) b.AddForce(force);
            else if (force.LengthSquared > 0) b.AddForceAtPoint(force, point);
            if (torque.LengthSquared > 0) b.AddTorque(torque);
            Scene.Applied.Add(new AppliedLoad(b, point, force, torque, spread));
        }

        /// <summary>The solid a place belongs to: the one whose box is nearest to it.</summary>
        private static SceneBody? Nearest(List<SceneBody> bodies, Vec3 point)
        {
            if (bodies.Count == 1) return bodies[0];
            SceneBody? best = null;
            double least = double.PositiveInfinity;
            foreach (var b in bodies)
            {
                var p = b.Orientation.InverseRotate(point - b.Position);
                double d = p.Length;
                if (b.EffectiveShape is { } shape)
                {
                    var (lo, hi) = AssemblyDrag.LocalBounds(shape);
                    d = (p - new Vec3(Math.Max(lo.X, Math.Min(hi.X, p.X)), Math.Max(lo.Y, Math.Min(hi.Y, p.Y)), Math.Max(lo.Z, Math.Min(hi.Z, p.Z)))).Length;
                }

                if (!(d < least)) continue;
                least = d;
                best = b;
            }

            return best;
        }

        // ------------------------------------------------------------------ speeds

        /// <summary>
        /// [kirik-firlatma] Before a step is lived again for what broke in it (<paramref name="again"/>): a speed held on that is held on its pieces as it was asked.
        /// The hold went with the part it was on, and the pieces began the step with nothing: a strip thrown at a block that broke as it was thrown stood still before it.
        /// </summary>
        private void HoldAgain(HashSet<SceneBody> again)
        {
            foreach (var r in _timedLoads)
            {
                if (!r.On || !r.Parted || !r.Load.IsSpeed || r.Item == null) continue;
                var bodies = LoadedBodies(r.Item, r.Load.Whole);
                if (!bodies.Any(g => g.Any(again.Contains))) continue;
                r.Parted = false;
                r.Bodies = bodies;
                r.Path = r.Asked.Path;
                (r.Ways[0], r.Ways[1], r.Ways[2]) = (r.Asked.Ways.X, r.Asked.Ways.Y, r.Asked.Ways.Z);
                if (r.Load.HasFunctions) Follow(r, r.Asked.Pose, r.Asked.From, r.Asked.To);
                else if (!r.Load.AtOnce || !Free(r)) GiveSpeed(r, r.Asked.Vector, r.Asked.From, r.Asked.To);
            }
        }

        /// <summary>[kirik-firlatma] Nothing but what a load acts on is joined to it.</summary>
        private bool Free(RunningLoad r)
        {
            bool On(SceneBody? b) => b != null && r.Bodies.Any(g => g.Contains(b));
            return !Scene.Joints.Any(j => j.Enabled && !j.Broken && On(j.ChildBody) != On(j.ParentBody));
        }

        /// <summary>
        /// [kirik-firlatma] A speed given at once to what is joined to nothing else: it has it as the step begins, and goes on as what it meets lets it. Held for the step it was
        /// pushed on into what it struck in it, and began the step at rest: at 100 m/s it had gone through 50 mm of steel before the first look at what was in its way.
        /// </summary>
        private void ThrowIt(RunningLoad r, Vec3 vector)
        {
            var all = r.Bodies.SelectMany(g => g).ToList();
            (Vec3 At, Vec3 V) Middle(List<SceneBody> of) => (MiddleOf(of), of.Aggregate(Vec3.Zero, (sum, b) => sum + b.Velocity * b.Mass) / of.Sum(b => b.Mass));
            bool spins = r.Load.Kind == TimedLoadKind.Spin;
            var whole = Middle(all);
            Vec3 linear = Vec3.Zero, angular = Vec3.Zero;
            foreach (var g in r.Bodies)
            {
                // (turned: about the middle of the whole, or of what is bolted together; moved: as fast as it goes about its own middle)
                var (at, v) = r.Load.Whole ? whole : Middle(g);
                var drift = spins ? Vec3.Zero : vector - Middle(g).V;
                foreach (var b in g)
                {
                    var (p, l) = Scene.Throw(b, spins ? v + vector.Cross(b.Position - at) : b.Velocity + drift, spins ? vector : b.AngularVelocity);
                    (linear, angular) = (linear + p, angular + l);
                }
            }

            _momentumSites.TryGetValue(TimedLoadSite, out var s);
            _momentumSites[TimedLoadSite] = (s.Linear + linear, s.Angular + angular);
            (r.Force, r.Torque) = (linear / Step, spins ? (angular - whole.At.Cross(linear)) / Step : Vec3.Zero);
        }

        private void GiveSpeed(RunningLoad r, Vec3 vector, double from, double to)
        {
            var l = r.Load;
            double size = vector.Length, full = 1, s0 = 1, s1 = 1;
            if (!l.AtOnce)
            {
                double a = Math.Max(0, from), b = Math.Min(l.Duration, to), eps = Math.Min(1e-7, (b - a) / 4);
                full = l.ShapeSum(a, b) / (b - a);
                s0 = l.ShapeAt(a + eps);
                s1 = l.ShapeAt(b - eps);
            }

            r.Level = full;
            r.Value = vector * full;
            if (r.Item!.Body is { IsStatic: true, IsKinematic: true } moved)
            {
                // a kinematic part goes as it is told, whatever it meets
                var along = size > 0 ? vector / size : Vec3.Zero;
                if (l.Kind == TimedLoadKind.Spin) moved.AngularVelocity = vector * full;
                else moved.Velocity = l.AtOnce ? vector : moved.Velocity - along * moved.Velocity.Dot(along) + vector * full;
                return;
            }

            if (l.AtOnce && l.Limit == null && Free(r))
            {
                ThrowIt(r, vector);
                return;
            }

            if (r.Holds.Count == 0) MakeHolds(r, l.AtOnce || vector.LengthSquared == 0 ? new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ } : new[] { vector });
            bool one = !l.AtOnce && size > 0, throws = l.AtOnce && l.Whole && l.Kind == TimedLoadKind.Spin;
            Vec3 middle = Vec3.Zero, drift = Vec3.Zero;
            if (throws)
            {
                // the whole turned about its own centre of mass, which goes on as it went
                var all = r.Bodies.SelectMany(g => g).ToList();
                double mass = all.Sum(b => b.Mass);
                middle = MiddleOf(all);
                foreach (var b in all) drift += b.Velocity * (b.Mass / mass);
            }

            for (int i = 0; i < r.Holds.Count; i++)
            {
                var h = r.Holds[i];
                if (!one)
                {
                    h.SpeedFrom = h.SpeedTo = (throws && !h.Angular ? drift + vector.Cross(h.WorldPoint - middle) : vector).Dot(h.Direction);
                    continue;
                }

                // straight over the step, with the shape's own way gone in it, and what the steps before left of the way
                // caught up; at its limit it gives up what it could not do
                h.Direction = vector / size;
                if (i == 0 && h.Saturated) r.Path = h.Travel;
                double more = size * (full - (s0 + s1) / 2) + (h.Saturated ? 0 : (r.Path - h.Travel) * 0.2 / Step);
                h.SpeedFrom = size * s0 + more;
                h.SpeedTo = size * s1 + more;
            }

            if (one) r.Path += size * full * Step;
        }

        private void MakeHolds(RunningLoad r, Vec3[] axes)
        {
            var l = r.Load;
            bool turns = l.Kind == TimedLoadKind.Spin;
            // a turning held for a while is the part's own: what is joined to it follows through its joints
            var groups = turns && !l.AtOnce ? r.Bodies.Where(g => g.Contains(r.Item!.Body)).ToList() : r.Bodies;
            double total = groups.Sum(g => g.Sum(b => b.Mass));
            foreach (var g in groups)
            {
                var b = g.Contains(r.Item!.Body) ? r.Item.Body : g[0];
                var local = b.Orientation.InverseRotate(MiddleOf(g) - b.Position);
                double? share = l.Limit is { } limit && total > 0 ? limit * g.Sum(x => x.Mass) / total : (double?)null;
                for (int k = 0; k < axes.Length; k++)
                {
                    var axis = axes[k];
                    if (turns) Add(new SceneHold(b, axis, true) { Limit = share }, k);
                    if (!turns || (l.AtOnce && l.Whole)) Add(new SceneHold(b, axis, false) { Local = local, Limit = turns ? null : share }, k);
                }
            }

            void Add(SceneHold h, int part)
            {
                r.Holds.Add(h);
                r.HoldPart.Add(part);
                Scene.Holds.Add(h);
            }
        }

        // ------------------------------------------------------------------ what it acts on

        /// <summary>
        /// The moving solids a load acts on, those bolted together in one list: the part with what is fixed to it, and with
        /// everything joined to it when the load is on the whole.
        /// </summary>
        private List<List<SceneBody>> LoadedBodies(Item it, bool whole)
        {
            var seen = new HashSet<SceneBody>();
            var groups = new List<List<SceneBody>>();
            var next = new Queue<SceneBody>(SolidsOf(it).Where(b => !b.IsStatic));
            var by = new Dictionary<SceneBody, List<SceneJoint>>();
            foreach (var j in Scene.Joints)
            {
                if (!j.Enabled || j.Broken || j.ParentBody == null) continue;
                foreach (var b in new[] { j.ChildBody, j.ParentBody })
                {
                    if (!by.TryGetValue(b, out var list)) by[b] = list = new List<SceneJoint>();
                    list.Add(j);
                }
            }

            while (next.Count > 0)
            {
                var first = next.Dequeue();
                if (first.IsStatic || !seen.Add(first)) continue;
                var group = new List<SceneBody> { first };
                for (int i = 0; i < group.Count; i++)
                {
                    if (!by.TryGetValue(group[i], out var joints)) continue;
                    foreach (var j in joints)
                    {
                        var other = ReferenceEquals(j.ChildBody, group[i]) ? j.ParentBody! : j.ChildBody;
                        if (other.IsStatic) continue;
                        if (j.Kind == JointKind.Fixed)
                        {
                            if (seen.Add(other)) group.Add(other);
                        }
                        else if (whole) next.Enqueue(other);
                    }
                }

                groups.Add(group);
            }

            return groups;
        }

        private static Vec3 MiddleOf(IEnumerable<SceneBody> bodies)
        {
            double m = 0;
            var sum = Vec3.Zero;
            foreach (var b in bodies)
            {
                sum += b.Position * b.Mass;
                m += b.Mass;
            }

            return m > 0 ? sum / m : Vec3.Zero;
        }

        // ------------------------------------------------------------------ after the bodies' step

        /// <summary>The held speeds' forces after the step, and their work and momentum in the books.</summary>
        private void BookTimedLoads()
        {
            if (Scene.Holds.Count == 0) return;
            BookPull();   // [elle-cekme]
            foreach (var r in _timedLoads)
            {
                if (r.Holds.Count == 0) continue;
                BookHolds(r);
            }
        }

        private void BookHolds(RunningLoad r)
        {
            r.Force = r.Torque = Vec3.Zero;
            foreach (var h in r.Holds)
            {
                var push = h.Direction * h.Force;
                if (h.Angular) r.Torque += push;
                else r.Force += push;
                _momentumSites.TryGetValue(TimedLoadSite, out var s);
                _momentumSites[TimedLoadSite] = (h.Angular ? s.Linear : s.Linear + push * Step, s.Angular + h.StepTwist);
                Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, h.TakeWork(), TimedLoadSite);
            }
        }

        private void Finish(RunningLoad r)
        {
            Release(r);
            if (r.Load.AtOnce) return;
            if (r.Load.IsSpeed && r.Item?.Body is { IsStatic: true, IsKinematic: true } moved)
            {
                if (r.Load.Kind == TimedLoadKind.Spin) moved.AngularVelocity = Vec3.Zero;
                else moved.Velocity = Vec3.Zero;
            }

            if (Scene.Time + Step >= r.Load.End + (r.Load.When == null ? 0 : r.Fired ?? 0)) Tell(r, EventCodes.LoadEnded, "bitti", "ended");
        }

        /// <summary>[canli-kirilma] A part broke: a load on a point of it goes with the piece that point is on, a held speed is held on the pieces.</summary>
        private void LoadsOnPieces(Item it, SceneBody body, Func<Vec3, int> pieceAt, IReadOnlyList<SceneBody> pieces, Func<int, Vec3> middle)
        {
            if (Pull is { } pull && ReferenceEquals(pull.Body, body))
            {
                int held = pieceAt(pull.Local);
                pull.Body = pieces[held];
                pull.Local -= middle(held);
                TakeHold(pull);
            }

            if (PoseOf(it.Object.Id) is not { } pose) return;
            foreach (var r in _timedLoads)
            {
                if (ReferenceEquals(r.Item, it) && r.Load.Point is { } at && (r.Piece == null || ReferenceEquals(r.Piece, body)))
                {
                    if (r.Piece == null)
                    {
                        r.PieceAt = body.Orientation.InverseRotate(pose.Position + pose.Orientation.Rotate(at) - body.Position);
                        r.PieceTurn = (body.Orientation.Conjugate * pose.Orientation).Normalized();
                    }

                    int on = pieceAt(r.PieceAt);
                    r.Piece = pieces[on];
                    r.PieceAt -= middle(on);
                }

                if (!r.On || !r.Bodies.Any(g => g.Contains(body))) continue;
                if (r.Holds.Count > 0)
                {
                    BookHolds(r);   // [kirik-firlatma] (nothing where the step comes again for it)

                    // (its pieces' holds count their way from here: only what was left of it is still owed. Owed the whole of it, a half of a bar turned until it flew apart was turned at 53 000 rad/s for 3800)
                    double Gone(int part) => r.HoldPart.IndexOf(part) is var i && i >= 0 ? r.Holds[i].Travel : 0;
                    r.Path -= Gone(0);
                    var gone = new Vec3(Gone(0), Gone(1), Gone(2));
                    (r.Ways[0], r.Ways[1], r.Ways[2]) = (r.Ways[0] - gone.X, r.Ways[1] - gone.Y, r.Ways[2] - gone.Z);
                    (r.Asked.Path, r.Asked.Ways) = (r.Asked.Path - gone.X, r.Asked.Ways - gone);
                }

                foreach (var h in r.Holds) Scene.Holds.Remove(h);
                r.Holds.Clear();
                r.HoldPart.Clear();
                r.Parted = true;
            }
        }

        private void Release(RunningLoad r)
        {
            foreach (var h in r.Holds) Scene.Holds.Remove(h);
            r.Holds.Clear();
            r.HoldPart.Clear();
            GiveBack(r);   // [yuk-eklem]
            r.On = false;
            r.Force = r.Torque = r.Value = Vec3.Zero;
            r.Level = 0;
        }

        // ------------------------------------------------------------------ the log

        private void TellStart(RunningLoad r)
        {
            if (r.Told) return;   // one that comes again and again is told once
            r.Told = true;
            if (r.Load.AtOnce) Tell(r, EventCodes.LoadGiven, "verildi", "given");
            else Tell(r, EventCodes.LoadStarted, "başladı", "started");
        }

        private void Tell(RunningLoad r, string code, string turkish, string english)
        {
            var l = r.Load;
            var (tr, en) = NameOf(l.Kind);
            string unit = TimedLoad.UnitOf(l.Kind, r.Joint?.Kind == JointKind.Slider), name = r.Joint?.Id ?? r.Item?.Object.Name ?? "Ortam", inEnglish = r.Joint?.Id ?? r.Item?.Object.Name ?? "Environment";
            double value = l.HasFunctions ? l.Peak().Most : l.Vector.Length;
            Scene.Report(new PhysicsEvent(Scene.Time, r.Joint?.Id ?? r.Item?.Object.Id ?? "dünya", PhysicsEventKind.Information, code,
                $"{name}: {value.ToString("0.###", TextCulture.Turkish)} {unit} {tr} {turkish}",
                $"{inEnglish}: {en} of {value.ToString("0.###", CultureInfo.InvariantCulture)} {unit} {english}", value, false));
        }

        /// <summary>A kind's name in Turkish and English, as the log writes it.</summary>
        public static (string Turkish, string English) NameOf(TimedLoadKind kind) => kind switch
        {
            TimedLoadKind.Force => ("kuvvet", "force"),
            TimedLoadKind.Torque => ("tork", "torque"),
            TimedLoadKind.Impulse => ("darbe", "blow"),
            TimedLoadKind.Twist => ("döndürme darbesi", "turning blow"),
            TimedLoadKind.Velocity => ("hız", "speed"),
            TimedLoadKind.Spin => ("dönme hızı", "turning speed"),
            TimedLoadKind.Wind => ("rüzgâr", "wind"),
            TimedLoadKind.Gravity => ("yerçekimi", "gravity"),
            TimedLoadKind.JointForce => ("eklem yükü", "joint load"),
            TimedLoadKind.JointSpeed => ("eklem hızı", "joint speed"),
            TimedLoadKind.JointPosition => ("eklem konumu", "joint position"),
            _ => ("ivme", "acceleration")
        };
    }
}
