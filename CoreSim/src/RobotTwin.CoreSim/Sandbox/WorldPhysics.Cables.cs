using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>Pin positions of a cable's two plugs, each in its own object's frame (metres).</summary>
    public readonly struct CablePins
    {
        public CablePins(Vec3 a, Vec3 b)
        {
            A = OnGrid(a);
            B = OnGrid(b);
        }

        public Vec3 A { get; }
        public Vec3 B { get; }

        /// <summary>
        /// [uc-izgara] To a nanometre: a wire that could lie to either side chose by its pin's last bit, and the same pin worked out from
        /// the model and read from the core's table lay 3.5 mm apart (a mini drone 13 mm away after its first second).
        /// </summary>
        private static Vec3 OnGrid(Vec3 v) => new Vec3(Math.Round(v.X * 1e9) / 1e9, Math.Round(v.Y * 1e9) / 1e9, Math.Round(v.Z * 1e9) / 1e9);
    }

    // [phys] Cables as physical ropes, the floor's material and grip, sleeping.
    public sealed partial class WorldPhysics
    {
        private sealed class CableLink
        {
            public WorldCable Cable = null!;
            public CableRope Rope = null!;
        }

        private readonly List<CableLink> _cables = new List<CableLink>();

        /// <summary>
        /// [yalniz-elektrik] A cable that only carries its current (<see cref="WorldCable.ElectricalOnly"/>): the way it was laid, each
        /// point in the frames of the parts at its two ends and how far along the way it is. Drawn where the two frames put it,
        /// mixed by that share: carried whole when both ends are on one rigid set, drawn out evenly when a door at one end opens.
        /// </summary>
        private sealed class CarriedCable
        {
            public SceneBody A = null!, B = null!;
            public Vec3[] InA = Array.Empty<Vec3>(), InB = Array.Empty<Vec3>(), Now = Array.Empty<Vec3>();
            public double[] Along = Array.Empty<double>();
            public double Length;
        }

        private readonly Dictionary<string, CarriedCable> _carried = new Dictionary<string, CarriedCable>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[yalniz-elektrik] How many cables only carry their current (no rope).</summary>
        public int CarriedCables => _carried.Count;

        private void Carry(WorldCable cable, RopeEnd endA, RopeEnd endB, IReadOnlyList<Vec3> way)
        {
            int n = way.Count;
            var c = new CarriedCable { A = endA.Body, B = endB.Body, InA = new Vec3[n], InB = new Vec3[n], Now = new Vec3[n], Along = new double[n] };
            for (int i = 1; i < n; i++) c.Length += (way[i] - way[i - 1]).Length;
            double run = 0;
            for (int i = 0; i < n; i++)
            {
                if (i > 0) run += (way[i] - way[i - 1]).Length;
                c.Along[i] = c.Length > 0 ? run / c.Length : i / (double)Math.Max(1, n - 1);
                c.InA[i] = c.A.Orientation.InverseRotate(way[i] - c.A.Position);
                c.InB[i] = c.B.Orientation.InverseRotate(way[i] - c.B.Position);
            }

            _carried[cable.Id] = c;
        }

        private IReadOnlyList<Vec3>? CarriedPoints(string cableId)
        {
            if (!_carried.TryGetValue(cableId, out var c)) return null;
            for (int i = 0; i < c.Now.Length; i++)
            {
                var a = c.A.Position + c.A.Orientation.Rotate(c.InA[i]);
                var b = c.B.Position + c.B.Orientation.Rotate(c.InB[i]);
                c.Now[i] = a + (b - a) * c.Along[i];
            }

            return c.Now;
        }

        /// <summary>Ropes of the world's cables (after <see cref="AttachCables"/>).</summary>
        public IEnumerable<CableRope> Ropes => _cables.Select(c => c.Rope);

        /// <summary>
        /// Floor: the material pair of every part against the floor material (wood unless the
        /// environment names one) scaled to the environment's tyre grip μ, so a rubber wheel grips
        /// with μ while a PLA chassis or a steel caster slides as those materials do. Sleeping on.
        /// </summary>
        private void ConfigureGround(WorldSpec env)
        {
            Scene.GroundFriction = null;
            Scene.GroundMaterial = string.IsNullOrWhiteSpace(env.FloorMaterial) ? "wood" : env.FloorMaterial!;
            Scene.GroundGrip = env.Friction >= 0 && double.IsFinite(env.Friction) ? env.Friction : (double?)null;   // [dr-sifir-surtunme] 0: a frictionless floor
            Scene.Regions.Clear();
            foreach (var r in env.Regions) Scene.Regions.Add(new SurfaceRegion(r.X, r.Y, r.SizeX, r.SizeY, r.Material));
            if (env.AirDensity is double rho) Scene.AirDensity = rho;
            Scene.Wind = new Vec3(env.WindX, env.WindY, env.WindZ);
            Scene.GustIntensity = env.Gust;
            Scene.SleepEnabled = true;
        }

        /// <summary>
        /// Gives every cable a rope with its real length (or the distance between its pins plus
        /// slack), pinned to the bodies its plugs sit in, and lets it settle over whatever lies
        /// below. <paramref name="pins"/> returns the plug positions in the objects' frames;
        /// <paramref name="seed"/> may give an earlier shape of a cable (by id) to start from.
        /// </summary>
        /// <summary>[perf] Relaxes every cable by part of a <paramref name="total"/>-step relax (see <see cref="CableRope.RelaxPart"/>).</summary>
        public void RelaxCables(int from, int count, int total) =>
            Settle(_cables.Select(l => l.Rope).ToList(), rope => rope.RelaxPart(Scene, from, count, total));

        /// <summary>
        /// [perf] Settles ropes side by side on the processor's cores. While settling a rope only reads the scene (it
        /// pushes on no body) and never touches another rope, so each comes out exactly as it would alone: 20 cables in
        /// the PS5 plane's fuselage took 7.8 s one after another, held on the thread that pressed Run.
        /// </summary>
        private void Settle(List<CableRope> ropes, Action<CableRope> relax)
        {
            if (ropes.Count == 0) return;
            if (ropes.Count == 1)
            {
                relax(ropes[0]);
                return;
            }

            foreach (var b in Scene.Bodies) _ = b.WireShape;   // built once here, not raced for by the workers
            System.Threading.Tasks.Parallel.ForEach(ropes, relax);
        }

        /// <summary>[perf] Time the last <see cref="AttachCables"/> spent (ms): exits, routes, laying, relaxing.</summary>
        public (double Exits, double Routes, double Laying, double Relaxing) LastCableTimes { get; private set; }

        public void AttachCables(WorldDocument world, Func<WorldCable, CablePins?> pins, int relaxSteps = 300, Func<string, IReadOnlyList<Vec3>?>? seed = null)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double exits = 0, routes = 0, laying = 0, relaxing = 0;
            double Lap()
            {
                double ms = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                return ms;
            }

            foreach (var old in _cables) old.Rope.DetachTether(Scene);   // [d20-8] the old wires' tethers go with them
            _cables.Clear();
            _carried.Clear();
            _ropeById = null;   // [perf] the ropes are new
            var settle = new List<(CableRope Rope, int Steps)>();
            ShortCables.Clear();
            BlockedCables.Clear();
            _routes.Clear();
            // Propeller discs are swept volumes, not solids: a wire never rests on one. Nor does it run through one: the
            // spinning blades would cut it, so routes keep out of each disc with a margin (on a real quad the motor and
            // battery leads run along the arms, under the props, held by cable ties).
            var ignore = new HashSet<SceneBody>();
            foreach (var pm in _props) ignore.Add(pm.It.Body);
            _keepOut = PropellerKeepOut();
            // The plugs and the way each wire leaves its pin, in turn (each looks at the parts around its own pin).
            var wires = new List<(WorldCable Cable, Item A, Item B, RopeEnd EndA, RopeEnd EndB)>();
            foreach (var cable in world.Cables)
            {
                if (!_items.TryGetValue(cable.A.ObjectId, out var ia) || !_items.TryGetValue(cable.B.ObjectId, out var ib)) continue;
                if (pins(cable) is not { } p) continue;
                var endA = MakeEnd(ia, p.A);
                var endB = MakeEnd(ib, p.B);
                FreeExit(endA, ia, ignore, CableRope.RadiusOf(cable.Awg));
                FreeExit(endB, ib, ignore, CableRope.RadiusOf(cable.Awg));
                wires.Add((cable, ia, ib, endA, endB));
            }

            exits += Lap();
            // [perf] [route] Where each wire can really run, around the parts and through openings, never through a solid:
            // the searches only read the scene, so they run side by side (20 routes took 630 ms one after another).
            var found = new List<Vec3>?[wires.Count];
            if (wires.Count > 1)
            {
                foreach (var b in Scene.Bodies) _ = b.WireShape;   // built once here, not raced for by the workers
                System.Threading.Tasks.Parallel.For(0, wires.Count, i => found[i] = RouteOf(wires[i].EndA, wires[i].EndB, wires[i].A.Body, wires[i].B.Body, wires[i].Cable.Awg, ignore));
            }
            else if (wires.Count == 1)
            {
                found[0] = RouteOf(wires[0].EndA, wires[0].EndB, wires[0].A.Body, wires[0].B.Body, wires[0].Cable.Awg, ignore);
            }

            routes += Lap();
            for (int w = 0; w < wires.Count; w++)
            {
                var (cable, ia, ib, endA, endB) = wires[w];
                double span = (endA.World - endB.World).Length;
                var route = found[w];
                double run = route != null ? CableRouter.Length(route) + 2 * RouteLead : span;
                if (cable.ElectricalOnly)
                {
                    // [yalniz-elektrik] no rope: the shape it had in the editor, else its way round the parts, else straight
                    _routes[cable.Id] = route;
                    var way = seed?.Invoke(cable.Id) is { Count: >= 2 } laid ? laid : route is { Count: >= 2 } ? route : new List<Vec3> { endA.World, endB.World };
                    Carry(cable, endA, endB, way);
                    continue;
                }

                if (route == null) BlockedCables.Add(cable.Id);
                _routes[cable.Id] = route;
                double length = cable.Length > 0 ? cable.Length : cable.Tied ? CableRope.TiedLength(Math.Max(span, run)) : CableRope.DefaultLength(Math.Max(span, run));
                // A wire shorter than its way between the pins could not be plugged in: it starts stretched and pulls the parts together.
                if (cable.Length > 0 && cable.Length < Math.Max(span, run)) ShortCables.Add((cable.Id, Math.Max(span, run), cable.Length));
                var rope = new CableRope(cable.Id, endA, endB, length, cable.Awg);
                rope.Ignore = ignore;
                if (_discs.Count > 0) rope.KeepOut = (x, clearance) => KeepOutPush(x, clearance, true);
                var rigid = WeldedSet(ia.Body);   // [weld] both plugs on one rigid body: its forces on that body are internal
                if (rigid.Contains(ib.Body)) rope.InternalTo = rigid;
                rope.HeldAlong = cable.Tied;   // [bagli-tasima] its ties hold it to the body it lies in
                // [d20-8] a soldered end does not come out of a socket: pulled hard enough, the wire breaks there
                rope.A.Soldered = cable.SolderedA;
                rope.B.Soldered = cable.SolderedB;
                rope.AttachTether(Scene);   // the copper's pull, once the wire is pulled straight, is the solver's
                var link = new CableLink { Cable = cable, Rope = rope };
                rope.Unplugged += (end, force) => OnUnplugged(link, end, force);
                rope.Broke += (end, force) => OnBroke(link, end, force);
                if (seed?.Invoke(cable.Id) is { Count: >= 2 } previous) rope.Lay(previous);
                else if (cable.Tied && route != null && route.Count > 2) rope.LayAlong(WayOf(rope, route));   // tied along its way
                else rope.LayClear(Scene);   // its slack bowed the way with the fewest parts in it
                // A shape through a solid (a bow through a fuselage wall, an earlier shape a part was moved onto) is not
                // where a wire can be: it is laid along the route instead.
                if (route != null && (rope.Crossings(Scene).Count > 0 || rope.KeepOutDepth() > 0)) rope.LayAlong(WayOf(rope, route));
                laying += Lap();
                rope.OpenPassages(Scene);   // [gecit] where it could only be laid across a part, it passes that part
                // Settled in full even from the editor's settled shape: a short warm-up let a wire kick its parts at the
                // start of a run (the glass-pouring servo's world never drew its next frame).
                if (relaxSteps > 0) settle.Add((rope, relaxSteps));
                _cables.Add(link);
            }

            Lap();
            var bySteps = settle.ToDictionary(x => x.Rope, x => x.Steps);
            Settle(settle.Select(x => x.Rope).ToList(), rope => rope.Relax(Scene, bySteps[rope]));
            relaxing += Lap();
            LastCableTimes = (exits, routes, laying, relaxing);
        }

        private readonly Dictionary<string, List<Vec3>?> _routes = new Dictionary<string, List<Vec3>?>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[route] The way found for a cable between its plugs (world points), null when it has none.</summary>
        public IReadOnlyList<Vec3>? RouteOf(string cableId) => _routes.TryGetValue(cableId, out var r) ? r : null;

        /// <summary>How far the plugged end of a wire leaves its pin straight before it can turn (m).</summary>
        internal const double RouteLead = 0.012;

        /// <summary>
        /// [route] A wire leaves its pin straight out along the part's up axis, unless another part is right there (a
        /// motor's terminals pressed up against the plate it hangs under): then the first clear direction of the part's
        /// frame, sideways before downwards, as a wire really bends off the terminal. [tel-kose] Clear of its own part too: a motor's
        /// lead whose way up a plate shuts went sideways into the motor. A pin deep in its part has no such way and leaves as before.
        /// [yere-cikis] Nor straight down at the ground: a wire needs room to turn, and those of a rover's motor mounted upside down lay on the road.
        /// </summary>
        private void FreeExit(RopeEnd end, Item it, HashSet<SceneBody> ignore, double radius)
        {
            var pin = end.World;
            var q = it.Body.Orientation;
            var up = end.ExitWorld.Normalized();
            var frame = PoseOf(it.Object.Id)?.Orientation ?? q;
            var candidates = new[]
            {
                up, frame.Rotate(Vec3.UnitX), frame.Rotate(-Vec3.UnitX), frame.Rotate(Vec3.UnitY), frame.Rotate(-Vec3.UnitY), -up
            };
            foreach (bool own in new[] { true, false })
                for (int k = 0; k < candidates.Length; k++)
                {
                    if (ExitBlocked(pin, candidates[k], it.Body, ignore, radius) || (own && AtTheGround(pin, candidates[k])) || (own && Meets(it.Body, pin + candidates[k] * RouteLead, radius))) continue;
                    if (k > 0) end.Exit = q.InverseRotate(candidates[k]);
                    return;
                }
        }

        /// <summary>Room a wire that leaves its pin downwards needs over the ground before it lies level (m): a jumper's own stiffness turns it in about 3 cm.</summary>
        private const double TurnRoom = 0.04;

        private bool AtTheGround(Vec3 pin, Vec3 dir)
        {
            if (!Scene.GroundEnabled || dir.Z > -0.5) return false;
            var at = pin + dir * TurnRoom;
            return at.Z < Scene.GroundHeight(at.X, at.Y);
        }

        /// <summary>Where no wire may go: inside a propeller's swept disc or within its margin (radius and clearance in m).</summary>
        private Func<Vec3, double, bool>? _keepOut;

        /// <summary>The discs wires keep clear of: each propeller's body, the radius and the half thickness kept out (m).</summary>
        private List<(SceneBody Body, double Radius, double Half)> _discs = new List<(SceneBody, double, double)>();

        /// <summary>A propeller's disc a wire keeps clear of: the blades' circle plus 8 mm, their height plus 6 mm above and below.</summary>
        private Func<Vec3, double, bool>? PropellerKeepOut()
        {
            _discs = _props.Select(pm =>
            {
                var body = pm.It.Body;
                double radius = pm.Spec.Diameter / 2;
                // The body is the swept disc, a cylinder of the blades' height: its half height from its bounding sphere.
                double br = body.EffectiveShape?.BoundingRadius ?? radius;
                double half = br > radius ? Math.Sqrt(br * br - radius * radius) : 0.002;
                return (Body: body, Radius: radius + 0.008, Half: Math.Max(0.001, half) + 0.006);
            }).ToList();
            if (_discs.Count == 0) return null;
            return (x, clearance) => KeepOutPush(x, clearance, false) != null;
        }

        /// <summary>
        /// The shortest move that takes a point (with a wire's clearance) out of every propeller disc it is in: above or
        /// below the disc, or out past its rim. Null when it is in none. <paramref name="seen"/>: the propellers as the ropes see them
        /// ([uc-serit] the bodies may be under way on another thread), else as they stand.
        /// </summary>
        private Vec3? KeepOutPush(Vec3 x, double clearance, bool seen)
        {
            Vec3? total = null;
            foreach (var (body, radius, half) in _discs)
            {
                var axis = (seen ? body.Seen.Orientation : body.Orientation).Rotate(Vec3.UnitZ);
                var d = x - (seen ? body.Seen.Position : body.Position);
                double along = d.Dot(axis);
                double h = half + clearance, r = radius + clearance;
                if (Math.Abs(along) >= h) continue;
                var radial = d - axis * along;
                double rl = radial.Length;
                if (rl >= r) continue;
                var axial = axis * ((along >= 0 ? h : -h) - along);
                var outward = rl > 1e-9 ? radial * ((r - rl) / rl) : axis.Cross(Vec3.UnitX).Length > 1e-6 ? axis.Cross(Vec3.UnitX).Normalized() * r : axis.Cross(Vec3.UnitY).Normalized() * r;
                var push = axial.Length <= outward.Length ? axial : outward;
                x += push;
                total = (total ?? Vec3.Zero) + push;
            }

            return total;
        }

        /// <summary>Whether a wire at a place (world) meets a body.</summary>
        private static bool Meets(SceneBody body, Vec3 at, double radius) => body.WireShape is { HasSolid: true } shape
            && body.SignedDistanceSolid(shape, body.Orientation.InverseRotate(at - body.Position), radius, out double d, out _) && d < radius;

        /// <summary>
        /// [tel-kose] The way found for a wire as its bits are laid along it: from its first plugged piece to its last. Where the way
        /// begins and ends past those pieces, its ends are corners too.
        /// </summary>
        private static List<Vec3> WayOf(CableRope rope, List<Vec3> route) => rope.SegmentLength < RouteLead ? route : route.GetRange(1, route.Count - 2);

        private bool ExitBlocked(Vec3 pin, Vec3 dir, SceneBody own, HashSet<SceneBody> ignore, double radius)
        {
            var tip = pin + dir * RouteLead;
            if (Scene.GroundEnabled && tip.Z < Scene.GroundHeight(tip.X, tip.Y) + radius) return true;
            if (_keepOut != null && _keepOut(tip, radius)) return true;
            foreach (var b in Scene.Bodies)
            {
                if (ReferenceEquals(b, own) || ignore.Contains(b) || !b.Collides || b.WireShape is not { HasSolid: true } shape) continue;
                if (shape.Kind != ShapeKind.Mesh && (tip - b.Position).Length > shape.BoundingRadius + RouteLead + radius) continue;
                var lo = b.Orientation.InverseRotate(pin + dir * 0.001 - b.Position);
                var ld = b.Orientation.InverseRotate(dir);
                if (b.RaycastSolid(shape, lo, ld, RouteLead, out _, out _)) return true;
                var lt = b.Orientation.InverseRotate(tip - b.Position);
                if (b.SignedDistanceSolid(shape, lt, radius, out double d, out _) && d < radius) return true;
            }

            return false;
        }

        /// <summary>[route] Path a wire between two plugs can take through free space (null when there is none).</summary>
        private List<Vec3>? RouteOf(RopeEnd a, RopeEnd b, SceneBody bodyA, SceneBody bodyB, double awg, HashSet<SceneBody> ignore)
        {
            var pinA = a.World;
            var pinB = b.World;
            var from = pinA + a.ExitWorld.Normalized() * RouteLead;
            var to = pinB + b.ExitWorld.Normalized() * RouteLead;
            // The plug and its housing sit in the part around the pin: there the wire may run through it. [tel-kose] Only where it
            // comes out of the part inside it, and no further than the wire itself passes it by (one that stands clear of its part
            // went back through a corner of it); a pin deeper in its part than that is reached as before.
            const double housing = 0.025;
            double radius = CableRope.RadiusOf(awg);
            bool inA = Meets(bodyA, from, radius), inB = Meets(bodyB, to, radius);
            List<Vec3>? Way(Vec3 a0, Vec3 b0, double room) => CableRouter.Route(Scene, from, to, radius, (body, x) =>
                ignore.Contains(body)
                || (inA && ReferenceEquals(body, bodyA) && (x - a0).Length < room)
                || (inB && ReferenceEquals(body, bodyB) && (x - b0).Length < room), keepOut: _keepOut);
            return Way(from, to, housing - RouteLead) ?? (inA || inB ? Way(pinA, pinB, housing) : null);
        }

        /// <summary>Cables whose set length is shorter than their way between the pins (id, that way, length; m).</summary>
        public List<(string CableId, double Span, double Length)> ShortCables { get; } = new List<(string, double, double)>();

        /// <summary>
        /// [route] Cables that have no way between their plugs except through a solid: a wire into a closed box with no
        /// cable hole. They are laid through it, and reported, since a real one could not be.
        /// </summary>
        public List<string> BlockedCables { get; } = new List<string>();

        /// <summary>Bodies welded rigidly to <paramref name="body"/> (fixed, unbreakable joints), itself included.</summary>
        private HashSet<SceneBody> WeldedSet(SceneBody body)
        {
            var set = new HashSet<SceneBody> { body };
            var queue = new Queue<SceneBody>();
            queue.Enqueue(body);
            while (queue.Count > 0)
            {
                var b = queue.Dequeue();
                foreach (var j in Scene.Joints)
                {
                    if (!j.Weld || !j.Enabled || j.Broken || j.ParentBody == null) continue;
                    var other = ReferenceEquals(j.ChildBody, b) ? j.ParentBody : ReferenceEquals(j.ParentBody, b) ? j.ChildBody : null;
                    if (other != null && set.Add(other)) queue.Enqueue(other);
                }
            }

            return set;
        }

        private RopeEnd MakeEnd(Item it, Vec3 objectLocal)
        {
            var pose = PoseOf(it.Object.Id)!.Value;
            var world = pose.Position + pose.Orientation.Rotate(objectLocal);
            var body = it.Body;
            return new RopeEnd
            {
                Body = body,
                Local = body.Orientation.InverseRotate(world - body.Position),
                // Plugs leave their pins along the object's up axis (pin headers, terminal blocks); [isik-arkasi] a lamp's leads
                // leave behind its light
                Exit = body.Orientation.InverseRotate(pose.Orientation.Rotate(ShinesUp(it) ? -Vec3.UnitZ : Vec3.UnitZ))
            };
        }

        /// <summary>
        /// [isik-arkasi] Whether the part is a lamp that shines along its up axis: an LED (a single one, an RGB one, a power LED) or a
        /// bulb, by its catalogue entry; not a strip, which lies flat, nor a board that carries an LED. Its dome is its up axis and
        /// its legs are behind it: a wire that left "up" came out through the lens, and with the lamp set in a hole of a body, out of
        /// the body in front of its own light. Told from the part alone, so the editor's laid cables and the run's leave the same way.
        /// </summary>
        private static bool ShinesUp(Item it)
        {
            if (it.Object.Kind != WorldObjectKind.Component || string.IsNullOrEmpty(it.Object.PartId)) return false;
            var def = Design.PartLibrary.Default.Find(it.Object.PartId!);
            return def != null && def.Id != "led-strip" && Sensing.WorldLights.IsLight(def);
        }

        /// <summary>
        /// A sphere fixed under a chassis is a ball caster: the ball sits in a socket and rolls in
        /// every direction (steel ball on the floor: rolling resistance only), it is not welded.
        /// Under means below the parent's underside, in the parent's own frame (its origin is its bottom):
        /// a ball fixed at a pendulum arm's end or on a rocket's tip is welded on and turns with it (as a
        /// socket it kept still while the arm swung, its own inertia left out of the swing).
        /// </summary>
        private static JointKind CasterKind(JointKind kind, Item child, SceneBody? parent, WorldObject? parentObject) =>
            kind == JointKind.Fixed && parent != null && child.Object.Kind == WorldObjectKind.Body && child.Object.Shape == "sphere"
            && (parentObject == null || Under(child.Object, parentObject))
                ? JointKind.Ball
                : kind;

        /// <summary>Whether a sphere's middle lies below its parent's underside (the parent's frame).</summary>
        private static bool Under(WorldObject ball, WorldObject parent)
        {
            var middle = ball.Pose.ToWorld(new Vec3(0, 0, ball.SizeX / 2));
            return parent.Pose.Orientation.InverseRotate(middle - parent.Pose.Position).Z < 0;
        }

        /// <summary>
        /// [kablo-baslangic] Settling steps a run's cables get before its first step. A rope that has come to rest ends its
        /// settling early, so a long budget costs only the ropes that need it (six jumpers: ~40 ms); 120 or 320 steps left
        /// a jumper still swinging, its speed zeroed, and it swung for 2 to 3.5 s after Run, each step paid in full.
        /// </summary>
        public const int StartRelaxSteps = 1500;

        /// <summary>[perf] From this many cables they are stepped side by side on the cores (each against the same scene).</summary>
        internal static int CablesSideBySideFrom = 4;

        // [yan-kablo] the ropes' own steps, taken ahead beside the circuit; what they do to the bodies and the plugs waits for the plan
        private bool _ropesAhead;
        private long _ropesAheadTicks;

        /// <summary>[yan-kablo] How many steps had their ropes stepped ahead, beside the circuit.</summary>
        public long RopeStepsAhead { get; private set; }

        /// <summary>
        /// [yan-kablo] What the ropes do to the scene waits from now on, until the cables' turn in the plan (<see cref="StepCables"/>): the
        /// forces they give the bodies and the plugs they pull out.
        /// </summary>
        private void HoldRopes()
        {
            _ropesAheadTicks = 0;
            _ropesAhead = true;
            foreach (var c in _cables)
            {
                if (c.Rope.Shown == c.Rope.Points) c.Rope.KeepShown();   // (before its first step off the caller's thread)
                c.Rope.Deferred = true;
            }
        }

        /// <summary>
        /// [uc-serit] These ropes' step against the bodies as the scene last showed them (they may be under way on another thread); how long
        /// it took (stopwatch ticks). Each reads the bodies only.
        /// </summary>
        private long RopesAhead(List<CableLink> ropes, double dt)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (ropes.Count >= CablesSideBySideFrom && Mechanics.WorkTeam.Hands > 0) Mechanics.WorkTeam.Each(ropes.Count, i => ropes[i].Rope.StepSeen(Scene, dt, true));
            else
                foreach (var c in ropes) c.Rope.StepSeen(Scene, dt, true);
            long took = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            System.Threading.Interlocked.Add(ref _ropesAheadTicks, took);
            return took;
        }

        /// <summary>
        /// [uc-serit] From this share of a wire's own give up, a part's answer to the wire's push is waited for: the wire is stepped
        /// after the bodies. Beside them its next push comes two steps after the part's answer, and from 0.42 up the two throw each
        /// other further every step (an LED of 0.3 g on three wires went up eleven metres).
        /// </summary>
        internal const double AnswersFrom = 0.25;

        private readonly List<CableLink> _ropesBeside = new List<CableLink>(), _ropesAfter = new List<CableLink>();

        /// <summary>[uc-serit] Which ropes go beside the bodies' step and which after it, by what the parts they push weigh.</summary>
        private void PartRopes()
        {
            _ropesBeside.Clear();
            _ropesAfter.Clear();
            foreach (var c in _cables) (c.Rope.AnswerOf(Scene) < AnswersFrom ? _ropesBeside : _ropesAfter).Add(c);
        }

        private void StepCables(double dt)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_ropesAhead)
            {
                // stepped ahead: what they held back is handed over now, rope by rope in the cables' order
                _ropesAhead = false;
                RopeStepsAhead++;
                foreach (var c in _cables) c.Rope.Deferred = false;
                foreach (var c in _cables)
                {
                    c.Rope.Flush();
                    UpdateContacts(c);
                    c.Rope.KeepShown();
                }

                CableSeconds += (_ropesAheadTicks + System.Diagnostics.Stopwatch.GetTimestamp() - t0) / (double)System.Diagnostics.Stopwatch.Frequency;
                // (their cost is their own time, not the caller's slices that ran beside them: the laps that follow take it in)
                _opStamp -= _ropesAheadTicks;
                _lapStamp -= _ropesAheadTicks;
                return;
            }

            Scene.SeeBodies();
            if (_cables.Count >= CablesSideBySideFrom && Mechanics.WorkTeam.Hands > 0)
            {
                // [perf] Each rope moves against the scene as it stands, reading it only; what a rope does to the bodies and
                // the plugs it pulls out wait, and are handed over rope by rope in the cables' order afterwards: the same
                // forces in the same order as one rope after the other.
                foreach (var c in _cables) c.Rope.Deferred = true;
                try
                {
                    Mechanics.WorkTeam.Each(_cables.Count, i => _cables[i].Rope.StepSeen(Scene, dt, true));
                }
                finally
                {
                    foreach (var c in _cables) c.Rope.Deferred = false;
                }

                foreach (var c in _cables)
                {
                    c.Rope.Flush();
                    UpdateContacts(c);
                }

            }
            else
            {
                foreach (var c in _cables)
                {
                    c.Rope.StepSeen(Scene, dt, true);
                    UpdateContacts(c);
                }
            }

            CableSeconds += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) / (double)System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>Wall-clock time spent stepping the cables so far (s), for the performance overlay and checks.</summary>
        public double CableSeconds { get; private set; }

        /// <summary>
        /// A plug under pull sits less firmly in its socket: its contact resistance rises with the
        /// rope tension (relative to the pull-out force) until it comes out and the circuit opens.
        /// </summary>
        private void UpdateContacts(CableLink c)
        {
            if (_circuit == null || !_circuit.CableDevices.TryGetValue(c.Cable.Id, out var wire)) return;
            var rope = c.Rope;
            if (!rope.A.Attached || !rope.B.Attached) return;
            double pullOut = Math.Max(1e-6, rope.PullOutForce);
            double contacts = c.Cable.EndContact(true, rope.A.Tension / pullOut) + c.Cable.EndContact(false, rope.B.Tension / pullOut);
            if (wire is Analog.Devices.HeatedWire heated)
            {
                // [tel-isinma] its copper's resistance is its own (with its temperature): only the plugs' contacts change
                if (Math.Abs(contacts - heated.ContactResistance) > 1e-6) heated.ContactResistance = contacts;
                return;
            }

            double r = WorldCable.Resistance(c.Cable.Awg, rope.Length) + contacts;
            if (Math.Abs(r - wire.Resistance) > 1e-6) wire.Resistance = r;
        }

        private void OnUnplugged(CableLink link, RopeEnd end, double force)
        {
            var cable = link.Cable;
            bool isA = ReferenceEquals(end, link.Rope.A);
            var at = isA ? cable.A : cable.B;
            // The contact is gone: the conductor no longer joins the two nets.
            if (_circuit != null && _circuit.CableDevices.TryGetValue(cable.Id, out var wire))
            {
                wire.Resistance = 1e12;
                _circuit.Openings++;
            }

            string message = force > 0
                ? $"{at.Pin} pinindeki kablo ({cable.Name}) {force:F1} N ile gerilip yuvasından çıktı; devre açıldı"
                : $"{at.Pin} pinindeki kablo ({cable.Name}) yuvasından çıktı; devre açıldı";
            string english = force > 0
                ? Invariant($"the cable ({cable.Name}) on pin {at.Pin} was pulled out of its socket by {force:F1} N; the circuit opened")
                : Invariant($"the cable ({cable.Name}) on pin {at.Pin} came out of its socket; the circuit opened");
            Scene.Report(new PhysicsEvent(Scene.Time, at.ObjectId, PhysicsEventKind.Detached, EventCodes.CableUnplugged, message, english, force, true));
        }

        /// <summary>[d20-8] A wire pulled past its elongation at break broke at a plug: the conductor no longer joins the nets.</summary>
        private void OnBroke(CableLink link, RopeEnd end, double force)
        {
            var cable = link.Cable;
            bool isA = ReferenceEquals(end, link.Rope.A);
            var at = isA ? cable.A : cable.B;
            if (_circuit != null && _circuit.CableDevices.TryGetValue(cable.Id, out var wire))
            {
                wire.Resistance = 1e12;
                _circuit.Openings++;
            }

            double stretched = link.Rope.PlasticStrain * 100;
            string message = $"{at.Pin} pinindeki kablo ({cable.Name}) {force:F1} N ile gerilip koptu, %{stretched:F0} uzamıştı; devre açıldı";
            string english = Invariant($"the cable ({cable.Name}) on pin {at.Pin} broke under {force:F1} N, stretched {stretched:F0} %; the circuit opened");
            Scene.Report(new PhysicsEvent(Scene.Time, at.ObjectId, PhysicsEventKind.Detached, EventCodes.CableBroken, message, english, force, true));
        }

        /// <summary>[d20-8] Whether a cable's wire has broken.</summary>
        public bool CableBroken(string cableId) => RopeOf(cableId)?.Broken ?? false;

        /// <summary>Points of a cable's rope from end A to end B (world), or null when it has none.</summary>
        public IReadOnlyList<Vec3>? CablePoints(string cableId) => (RopesRunning ? RopeOf(cableId)?.Shown : RopeOf(cableId)?.Points) ?? CarriedPoints(cableId);

        /// <summary>
        /// [tel-neden] The cables whose wires are stepped now, each with why it is not carried with the body it lies in
        /// (<see cref="CableRope.SteppedBecause"/>) and, where a part within its reach keeps it awake, that part's object, how
        /// far its surface is from the wire's axis (m) and how far along the wire (0 at end A, 1 at end B).
        /// A wire carried or asleep costs next to nothing; where a world with wiring runs slowly these are the ones that cost.
        /// </summary>
        public IReadOnlyList<(string Cable, string Because, string? By, double Gap, double Along)> CablesStepped()
        {
            var list = new List<(string, string, string?, double, double)>();
            foreach (var c in _cables)
            {
                string why = c.Rope.SteppedBecause;
                if (why.Length == 0) continue;
                var (gap, along) = c.Rope.SteppedGap;
                list.Add((c.Cable.Id, why, c.Rope.SteppedBy is { } part ? IdOfBody(part) : null, gap, along));
            }

            return list;
        }

        /// <summary>
        /// [tel-duraklama] A cable's wire where a frame that reads the run itself draws it: with the part its first end is
        /// plugged in, as that part is drawn (null without a rope). A paused world (or one run in the interface's frames) has
        /// no published state: its parts were drawn between their last two steps and the wire where it lay after the last,
        /// 3 to 4 mm off its plug on a car stopped at speed.
        /// </summary>
        public IReadOnlyList<Vec3>? DrawnCablePoints(string cableId)
        {
            var points = CablePoints(cableId);
            if (points is not { Count: > 1 }) return points;
            if (_cableById == null || _cableByIdCount != _cables.Count)
            {
                _cableById = new Dictionary<string, CableLink>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in _cables)
                    if (!_cableById.ContainsKey(c.Cable.Id)) _cableById[c.Cable.Id] = c;
                _cableByIdCount = _cables.Count;
            }

            return _cableById.TryGetValue(cableId, out var link) ? Drawn(link, points) : points;
        }

        private Dictionary<string, CableLink>? _cableById;
        private int _cableByIdCount = -1;

        /// <summary>A copy of a cable's wire moved with the part its first end is plugged in, from where that part stands to where it is drawn.</summary>
        private Vec3[] Drawn(CableLink c, IReadOnlyList<Vec3> points)
        {
            var copy = new Vec3[points.Count];
            var moved = CarrierMove(c);
            for (int i = 0; i < copy.Length; i++) copy[i] = moved.Of(points[i]);
            return copy;
        }

        /// <summary>From where the part a wire's first end is plugged in stands to where it is drawn.</summary>
        private WireMove CarrierMove(CableLink c)
        {
            // The part its first end is plugged in is drawn between its last two steps (or ahead of the last), not where it
            // stands: the wire goes with it, or it would lie up to a step's way off the part at every frame, each frame
            // by another share (2 mm on a car at 4.4 m/s).
            if (!_items.TryGetValue(c.Cable.A.ObjectId, out var carrier) || carrier.Body is not { } body || (body.IsStatic && !body.IsKinematic)) return default;
            var (at, turned) = DrawnBody(carrier);
            // [halat-yaninda] With ropes under way beside the circuit the wire read here is the one last shown, which
            // lies as the part stood before its last step (the ropes move against the bodies after each step of
            // theirs): taken from there, not from where the part stands now, a step on.
            var (stood, faced) = RopesRunning && carrier.HasPrev ? (carrier.PrevPosition, carrier.PrevOrientation) : (body.Position, body.Orientation);
            return at.Equals(stood) && turned.Equals(faced) ? default : new WireMove(at, turned * faced.Conjugate, stood);
        }

        private readonly struct WireMove
        {
            private readonly Vec3 _at, _stood;
            private readonly Quat _turn;
            private readonly bool _any;

            public WireMove(Vec3 at, Quat turn, Vec3 stood) => (_at, _turn, _stood, _any) = (at, turn, stood, true);

            public Vec3 Of(Vec3 p) => _any ? _at + _turn.Rotate(p - _stood) : p;
        }

        /// <summary>The rope of a cable, or null.</summary>
        public CableRope? RopeOf(string cableId)
        {
            // [perf] by id: asked for every cable every frame (600 cables walked a 600 list each time)
            if (_ropeById == null || _ropeByIdCount != _cables.Count)
            {
                _ropeById = new Dictionary<string, CableRope>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in _cables)
                    if (!_ropeById.ContainsKey(c.Cable.Id)) _ropeById[c.Cable.Id] = c.Rope;
                _ropeByIdCount = _cables.Count;
            }

            return _ropeById.TryGetValue(cableId, out var rope) ? rope : null;
        }

        private Dictionary<string, CableRope>? _ropeById;
        private int _ropeByIdCount = -1;

        /// <summary>Whether each plug of a cable is still in its pin (true, true when the cable has no rope).</summary>
        public (bool A, bool B) PlugState(string cableId) =>
            RopeOf(cableId) is { } r ? (r.A.Attached, r.B.Attached) : (true, true);

        /// <summary>
        /// Puts every body back at its object's document pose (editor: parts dragged around while
        /// not simulating) without rebuilding the scene.
        /// </summary>
        public void SyncPoses()
        {
            foreach (var it in _items.Values)
            {
                var q = it.Object.Pose.Orientation;
                var oldQ = it.Body.Orientation;
                var oldX = it.Body.Position;
                it.Body.Orientation = q * it.ShapeTurn;
                it.Body.Position = it.Object.Pose.Position + q.Rotate(it.Centre);
                it.Body.Velocity = Vec3.Zero;
                it.Body.AngularVelocity = Vec3.Zero;
                if (it.Walls != null)   // [shell] walls ride along with the floor
                {
                    foreach (var wall in it.Walls)
                    {
                        var rw = oldQ.Conjugate * wall.Orientation;
                        var ow = oldQ.InverseRotate(wall.Position - oldX);
                        wall.Orientation = it.Body.Orientation * rw;
                        wall.Position = it.Body.Position + it.Body.Orientation.Rotate(ow);
                    }
                }

                if (it.Rotor != null)
                {
                    // The rotor rides along rigidly with its body.
                    var rel = oldQ.Conjugate * it.Rotor.Orientation;
                    var off = oldQ.InverseRotate(it.Rotor.Position - oldX);
                    it.Rotor.Orientation = it.Body.Orientation * rel;
                    it.Rotor.Position = it.Body.Position + it.Body.Orientation.Rotate(off);
                }
            }
        }
    }
}
