using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [flex] A flexible body: a box or plate that bends and twists as a beam along its longest side, as a steel ruler, a
    /// PCB, a carbon rod or a robot's thin arm does. It is a chain of rigid pieces (Bileşen ekle → Esnek gövde; parameters
    /// "flex" = "true", "flex.segments" N, default 10, "flex.damping" the damping ratio, default 0.02) whose joints are
    /// springs: bending about each cross-section axis with E·I/ℓ (I = b·h³/12 across the height, h·b³/12 across the width),
    /// twisting with G·J/ℓ (J of the rectangle, Saint-Venant), E and G from the object's material. The pieces follow the
    /// midpoint rule: half pieces at the two ends, a joint every ℓ = L/N from ℓ/2, so a cantilever's tip deflection is the
    /// beam's within 1/(4N²) (0.25 % at 10) for a tip load and the first bending frequency within a fraction of a percent.
    /// The ends stay where they are put: a static flexible body is clamped at its −axis end (the rest of it free), and a
    /// joint to it holds the piece nearest its anchor (a mass hung at the tip pulls the tip).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public const string FlexKey = "flex", FlexSegmentsKey = "flex.segments", FlexDampingKey = "flex.damping";

        /// <summary>
        /// [flex] [shared] The name the structural and thermal models look the object's material up by: its own (the material
        /// list's, or an alias). Looked up through the contact table's name it lost glass, acrylic, copper, lead, balsa, PET and
        /// cardboard to PLA in a flexible body, while its heat and its vessel walls had the real one.
        /// </summary>
        public static string PhysicsMaterialOf(WorldObject o) => o.Material ?? string.Empty;

        public static bool IsFlexible(WorldObject o) =>
            o.Kind == WorldObjectKind.Body && Flag(o, FlexKey) && !IsShell(o) && !IsVessel(o) && (o.Shape == "box" || o.Shape == "plate" || IsFlexRod(o) || IsFlexWing(o));   // [shared] a vessel stays rigid, as the app offers it

        /// <summary>[flex-wing] A wing across both sides (not a single fin standing on its edge) may bend along its span.</summary>
        public static bool IsFlexWing(WorldObject o) =>
            IsWing(o) && !(o.Parameters.TryGetValue("symmetric", out var s) && string.Equals(s, "false", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// [flex-rod] A cylinder longer than it is wide bends as a round beam along its axis: a solid rod, or with "tube.wall" a
        /// thin-walled tube (a carbon tube, an aluminium pipe), its section a ring.
        /// </summary>
        public static bool IsFlexRod(WorldObject o) => o.Shape == "cylinder" && o.SizeZ > o.SizeX;

        /// <summary>[flex] The body's extent as the physics builds it: a cylinder is its diameter across both sides.</summary>
        public static Vec3 FlexSize(WorldObject o) => o.Shape == "cylinder" ? new Vec3(o.SizeX, o.SizeX, o.SizeZ) : new Vec3(o.SizeX, o.SizeY, o.SizeZ);

        /// <summary>
        /// [tube] A body's own volume (m³): a box's, a cylinder's, and a tube's ring with its bottom disc when it has one (a
        /// tube used to weigh as the solid cylinder unless its mass was given).
        /// </summary>
        public static double BodyVolume(WorldObject o)
        {
            if (o.Shape == "sphere") return Math.PI / 6 * o.SizeX * o.SizeX * o.SizeX;
            if (o.Shape == "wheel") return 0.55 * Math.PI / 4 * o.SizeX * o.SizeX * o.SizeZ;   // a tyre on a spoked rim
            if (o.Shape != "cylinder") return o.SizeX * o.SizeY * o.SizeZ;
            double area = Math.PI * o.SizeX * o.SizeX / 4, wall = Param(o, "tube.wall", 0);
            if (wall <= 0 || wall >= o.SizeX / 2) return area * o.SizeZ;
            double bore = Math.PI * Math.Pow(o.SizeX - 2 * wall, 2) / 4;
            double bottom = Math.Max(0, Math.Min(o.SizeZ, Param(o, "tube.bottom", 0)));
            return (area - bore) * o.SizeZ + bore * bottom;
        }

        /// <summary>[flex-rod] A rod's outer and inner radius (the bore of a tube; 0 for a solid rod).</summary>
        public static (double Outer, double Inner) RodRadii(WorldObject o, Vec3 size)
        {
            double ro = size.X / 2, wall = Param(o, "tube.wall", 0);
            return (ro, wall > 0 ? Math.Max(0, ro - Math.Min(wall, ro)) : 0);
        }

        /// <summary>A flexible body's pieces along it: 2 to 40, 10 unless "flex.segments" says. Solved together they may be as short as asked [esnek-birlikte].</summary>
        public static int FlexSegments(WorldObject o) => (int)Math.Round(Within(o, FlexSegmentsKey, 10));

        /// <summary>
        /// [oto-incelik] A copy of a world whose flexible bodies are cut <paramref name="times"/> finer, those whose "flex.segments" is asked for as it is;
        /// a beam stays a beam and a plate a plate.
        /// </summary>
        public static WorldDocument Refined(WorldDocument world, double times)
        {
            var copy = world.Clone();
            foreach (var o in copy.Objects)
            {
                if (!IsFlexible(o) || o.Parameters.ContainsKey(FlexSegmentsKey)) continue;
                var size = FlexSize(o);
                bool plate = FlexPlateFor(o, size) != null;
                int own = plate ? PlateSegments : FlexSegments(o), n = (int)Math.Max(2, Math.Min(40, Math.Round(own * times)));
                while (n > own && FlexPlateLayout(size, n) != null != plate) n--;
                if (n != own) o.Parameters[FlexSegmentsKey] = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return copy;
        }

        /// <summary>
        /// [shell] "flex.radius": a curved flexible body's radius (m) along its length: a beam curves across its thin side (an
        /// arch, a ring's segment, a hook), a plate along its long side toward its face (a cylindrical panel); 0 straight, a
        /// negative radius curves it the other way. Held to a full ring at most.
        /// </summary>
        public const string FlexRadiusKey = "flex.radius";

        /// <summary>
        /// [shared] "flex.layer": a bimetal strip's second layer (its material) on its thin side's + face, "flex.layer.share" its
        /// share of the thickness (0.5 by default).
        /// </summary>
        public const string FlexLayerKey = "flex.layer", FlexLayerShareKey = "flex.layer.share";

        public static StructuralMaterial? FlexLayer(WorldObject o) =>
            o.Parameters.TryGetValue(FlexLayerKey, out var name) && !string.IsNullOrWhiteSpace(name) ? StructuralMaterial.For(name) : null;

        public static double FlexLayerShare(WorldObject o) => Within(o, FlexLayerShareKey, 0.5);

        public static double FlexRadius(WorldObject o) => Param(o, FlexRadiusKey, 0);

        private static double ClampRadius(double radius, double length) =>
            radius == 0 || double.IsNaN(radius) || double.IsInfinity(radius) ? 0 : Math.Sign(radius) * Math.Max(Math.Abs(radius), length / (2 * Math.PI));

        /// <summary>
        /// [shell] Along an arc of <paramref name="radius"/> that starts running along <paramref name="along"/> and turns toward
        /// <paramref name="toward"/> (away from it for a negative radius): the point <paramref name="s"/> along it from its start
        /// and the turn there; a straight line for radius 0.
        /// </summary>
        public static (Vec3 Offset, Quat Turn) Arc(Vec3 along, Vec3 toward, double s, double radius)
        {
            if (radius == 0 || double.IsNaN(radius) || double.IsInfinity(radius)) return (along * s, Quat.Identity);
            double r = Math.Abs(radius), a = s / r;
            var n = radius > 0 ? toward : toward * -1;
            return (along * (r * Math.Sin(a)) + n * (r * (1 - Math.Cos(a))), Quat.FromAxisAngle(along.Cross(n), a));
        }

        /// <summary>
        /// [shell] A curved flexible body's bend: the object axis it runs along, the one it curves toward and its radius
        /// (signed, held to a full ring), as <see cref="FlexRestPieces"/> lays it out; null when it is straight or rigid.
        /// </summary>
        public static (int Along, int Toward, double Radius)? FlexCurve(WorldObject o)
        {
            if (!IsFlexible(o) || FlexRadius(o) == 0) return null;
            var size = FlexSize(o);
            if (FlexPlateFor(o, size) is { } p) return (p.AxisU, p.AxisN, ClampRadius(FlexRadius(o), p.Lu));
            var (axis, _, _) = FlexLayout(size, FlexSegments(o));
            double length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z;
            var (sa, sb) = axis == 0 ? (size.Y, size.Z) : axis == 1 ? (size.Z, size.X) : (size.X, size.Y);
            return (axis, IsFlexRod(o) || sb <= sa ? (axis + 2) % 3 : (axis + 1) % 3, ClampRadius(FlexRadius(o), length));
        }

        /// <summary>
        /// [shell] Each piece's rest pose in the object's frame (its centre and its turn), in the order of
        /// <see cref="FlexPieceSizes"/>, as the physics lays it out: straight, or along its arc from its root piece; null for a
        /// rigid body. The app draws a curved body with it while the world is stopped.
        /// </summary>
        public static List<(Vec3 Position, Quat Orientation)>? FlexRestPieces(WorldObject o)
        {
            if (!IsFlexible(o)) return null;
            var size = FlexSize(o);
            var centre = new Vec3(0, 0, size.Z / 2);   // a primitive's origin is its bottom centre
            var list = new List<(Vec3, Quat)>();
            if (FlexPlateFor(o, size) is { } p)
            {
                double pr = ClampRadius(FlexRadius(o), p.Lu);
                var corner = centre + Along(p.AxisU, p.CentresU[0]) + Along(p.AxisV, p.CentresV[0]);
                for (int i = 0; i <= p.Nu; i++)
                {
                    var (offset, turn) = Arc(Along(p.AxisU, 1), Along(p.AxisN, 1), p.CentresU[i] - p.CentresU[0], pr);
                    for (int j = 0; j <= p.Nv; j++) list.Add((corner + offset + Along(p.AxisV, p.CentresV[j] - p.CentresV[0]), turn));
                }

                return list;
            }

            var (axis, centres, _) = FlexLayout(size, FlexSegments(o));
            double length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z;
            var (sa, sb) = axis == 0 ? (size.Y, size.Z) : axis == 1 ? (size.Z, size.X) : (size.X, size.Y);
            var toward = Along(IsFlexRod(o) || sb <= sa ? (axis + 2) % 3 : (axis + 1) % 3, 1);
            double radius = ClampRadius(FlexRadius(o), length);
            var start = centre + Along(axis, centres[0]);
            for (int i = 0; i < centres.Length; i++)
            {
                var (offset, turn) = Arc(Along(axis, 1), toward, centres[i] - centres[0], radius);
                list.Add((start + offset, turn));
            }

            return list;
        }

        /// <summary>The beam's axis (0 x, 1 y, 2 z: the longest side) and its pieces' centres and lengths along it, from the −end.</summary>
        public static (int Axis, double[] Centres, double[] Lengths) FlexLayout(Vec3 size, int segments)
        {
            int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
            double length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z, l = length / segments;
            var centres = new double[segments + 1];
            var lengths = new double[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                double from = i == 0 ? 0 : (i - 0.5) * l, to = i == segments ? length : (i + 0.5) * l;
                centres[i] = -length / 2 + (from + to) / 2;
                lengths[i] = to - from;
            }

            return (axis, centres, lengths);
        }

        private static Vec3 Along(int axis, double v) => axis == 0 ? new Vec3(v, 0, 0) : axis == 1 ? new Vec3(0, v, 0) : new Vec3(0, 0, v);

        private static Vec3 WithLength(Vec3 size, int axis, double v) =>
            axis == 0 ? new Vec3(v, size.Y, size.Z) : axis == 1 ? new Vec3(size.X, v, size.Z) : new Vec3(size.X, size.Y, v);

        /// <summary>The first piece (the object's own body, at the −axis end); the rest follow in <see cref="AddFlexPieces"/>.</summary>
        private SceneBody FlexRoot(WorldObject o, Vec3 size, Vec3 centre, double mass, string material, Item it)
        {
            if (FlexPlateFor(o, size) is { } plate) return FlexPlateRoot(o, centre, mass, material, it, plate);   // [flex-plate]
            var (axis, centres, lengths) = FlexLayout(size, FlexSegments(o));
            double length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z;
            it.Centre = centre + Along(axis, centres[0]);
            if (IsFlexRod(o)) return SceneBody.Cylinder(o.Id, size.X / 2, lengths[0], mass * lengths[0] / length, default, material);   // [flex-rod] a tube's ring follows
            return SceneBody.Box(o.Id, WithLength(size, axis, lengths[0]), mass * lengths[0] / length, default, material);
        }

        /// <summary>The beam's section stiffnesses: E·I about the two cross-section axes, G·J in torsion, and the mass per metre.</summary>
        public static (double EIa, double EIb, double GJ, double MassPerMetre, Vec3 AxisA, Vec3 AxisB) FlexSection(WorldObject o, Vec3 size, double mass)
        {
            var (axis, _, _) = FlexLayout(size, 2);   // its axis is its longest side, however it is cut
            var mat = FlexStuff(o, size, axis);
            // the two cross-section sides (a after the beam's axis, b after that), each axis the section bends about
            double a = axis == 0 ? size.Y : axis == 1 ? size.Z : size.X, b = axis == 0 ? size.Z : axis == 1 ? size.X : size.Y;
            Vec3 axisA = Along((axis + 1) % 3, 1), axisB = Along((axis + 2) % 3, 1);
            double ia = a * b * b * b / 12, ib = b * a * a * a / 12;   // about A: deflection along B (height b); about B: along A
            double lo = Math.Min(a, b), hi = Math.Max(a, b), r = lo / hi;
            double j = (1.0 / 3 - 0.21 * r * (1 - Math.Pow(r, 4) / 12)) * hi * lo * lo * lo;   // Saint-Venant, Roark's rectangle
            if (IsFlexRod(o))
            {
                // [flex-rod] a ring (a disc when solid): I = π(ro⁴ − ri⁴)/4 every way across, J = 2I (a round section does not warp)
                var (ro, ri) = RodRadii(o, size);
                ia = ib = Math.PI * (Math.Pow(ro, 4) - Math.Pow(ri, 4)) / 4;
                j = 2 * ia;
            }

            double length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z;
            return (mat.E * ia, mat.E * ib, mat.ShearModulus * j, mass / length, axisA, axisB);
        }

        private readonly HashSet<SceneJoint> _flexJoints = new HashSet<SceneJoint>();
        private int _flexBodies;   // [esnek-birlikte] numbered, for the solver to take each one's joints together

        // [shared] The substep the pieces need. Alone, ω·h ≤ 6 keeps their springs stable (the solver's springs are implicit);
        // touching another solid (a part lying on them, the floor, a ball landing) the contacts need ω·h ≤ 1.5: at 6 a 50 g
        // box dropped on a clamped steel ruler gained up to five times its energy and walked off it, at 1.5 it lands and rests.
        // The finer step holds while a piece touches anything or a solid comes near, and 50 ms after.
        private double _flexOmega, _flexBase = double.NaN, _flexSet = double.NaN, _flexFineUntil = double.NegativeInfinity;

        /// <summary>[shared] Every substep scales by this (an analysis's time-step check halves it); 1 for a live run.</summary>
        public double SubstepScale { get; set; } = 1;

        /// <summary>
        /// [esnek-birlikte] The substep of a flexible body: solved together its pieces' own swings set no bound, and it goes by the
        /// body's first one, followed to half a percent, four substeps a millisecond at most; as its pieces' rate asks otherwise.
        /// Spun as a whole it turns no more than 1/40 rad in one: its springs' axes turn with it, and a ruler at 300 rad/s flew
        /// apart at 0.075 rad.
        /// </summary>
        private double FlexSubstepOf(Item it, bool fine)
        {
            bool together = it.FlexFirst > 0 && Scene.FlexBlocksOn;
            double pieces = Math.Max(it.FlexFloor, (together || fine || it.FlexWide ? 1.5 : 6) / it.FlexOmega);
            if (!together) return pieces;
            double whole = Math.Max(pieces, Math.Min(2.5e-4, 0.25 / it.FlexFirst));
            if (it.Flex != null)
            {
                var turn = Vec3.Zero;
                foreach (var b in it.Flex) turn += b.AngularVelocity;
                double rate = turn.Length / it.Flex.Count;
                if (rate * whole > 0.025) whole = Math.Max(it.FlexFloor, 0.025 / rate);
            }

            return whole;
        }

        private void NoteFlexOmega(Item it, double omega, double floor, bool wide = false, double first = 0)
        {
            if (!(omega > 0)) return;
            it.FlexFirst = it.FlexOmega > 0 ? 0 : first;   // (a living hinge's bands beside it are solved one after another)
            it.FlexOmega = Math.Max(it.FlexOmega, omega);   // [cok-oranli] each body's own rate
            it.FlexFloor = Math.Min(it.FlexFloor, floor);
            it.FlexWide |= wide;
            _flexOmega = Math.Max(_flexOmega, omega);
            FlexSubstep(false);
        }

        /// <summary>
        /// [shared] Before each step: the coarse or the fine substep for the flexible bodies, under what the scene was given
        /// (an analysis's accuracy sets its own: it is kept as the upper bound, never overridden by a coarser one).
        /// </summary>
        private void FlexSubstep(bool look = true)
        {
            if (_flexOmega <= 0) return;
            if (double.IsNaN(_flexBase) || Scene.MaxSubstep != _flexSet) _flexBase = Scene.MaxSubstep;   // set from outside since
            if (look && Scene.Time >= _flexFineUntil - 0.04 && FlexNearAnything()) _flexFineUntil = Scene.Time + 0.05;
            double k = Math.Max(0.05, Math.Min(1, SubstepScale));
            bool fine = Scene.Time < _flexFineUntil;
            double limit = _flexBase;
            foreach (var it in _items.Values)
                if (it.FlexOmega > 0) limit = Math.Min(limit, FlexSubstepOf(it, fine));
            _flexSet = Math.Min(_flexBase, limit * k);
            if (Scene.MultiRate && _items.Values.All(x => x.FlexOmega <= 0 || x.Flex != null))
            {
                // [cok-oranli] each flexible body's island takes its own fine substep (its own swing's), the rest of the world
                // keeps the scene's
                Scene.MaxSubstep = _flexBase;
                foreach (var it in _items.Values)
                {
                    if (it.Flex == null || it.FlexOmega <= 0) continue;
                    double set = Math.Min(_flexBase, FlexSubstepOf(it, fine) * k);
                    foreach (var b in it.Flex) b.SubstepLimit = set;
                }

                return;
            }

            Scene.MaxSubstep = _flexSet;
        }

        /// <summary>[shared] Whether a flexible body's piece touched anything last step, or another moving solid is within reach of it.</summary>
        private bool FlexNearAnything()
        {
            foreach (var it in _items.Values)
            {
                if (it.Flex == null) continue;
                foreach (var b in it.Flex)
                    if (b.PeakContactForce > 0) return true;
                // its pieces' bounds: the bent body as a sphere around its middle piece, and each other moving solid's reach in 50 ms
                var mid = it.Flex[it.Flex.Count / 2].Position;
                double reach = 0;
                foreach (var b in it.Flex) reach = Math.Max(reach, (b.Position - mid).Length + (b.EffectiveShape?.BoundingRadius ?? 0.01));
                if (Scene.GroundEnabled && mid.Z - reach < 0.002) return true;
                foreach (var o in Scene.Bodies)
                {
                    if (o.IsStatic && !o.IsKinematic) continue;
                    if (o.Tag is WorldObject w && ReferenceEquals(w, it.Object)) continue;
                    double r = (o.EffectiveShape?.BoundingRadius ?? 0.01) + o.Velocity.Length * 0.05 + reach;
                    if ((o.Position - mid).LengthSquared < r * r) return true;
                }
            }

            return false;
        }

        private void AddFlexPieces(Item it, Vec3 size, double mass, string material)
        {
            var o = it.Object;
            int n = FlexSegments(o);
            if (FlexPlateFor(o, size) is { } plate)
            {
                AddFlexPlate(it, mass, material, plate);   // [flex-plate] wide as well as long: it bends both ways
                return;
            }

            var (axis, centres, lengths) = FlexLayout(size, n);
            var structure = FlexStuff(o, size, axis);
            double length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z, l = length / n;
            var (eiA, eiB, gj, perMetre, axisA, axisB) = FlexSection(o, size, mass);
            // [d2-9] its own material's damping unless set: ζ = η/2 (steel 0.0003, PLA 0.015, rubber 0.05)
            double zeta = Within(o, FlexDampingKey, MaterialOf(o).LossFactor / 2);
            // stiffness-proportional damping tuned at each motion's first cantilever mode (β₁L = 1.875; torsion π/2)
            double Omega(double stiffness, double inertiaPerMetre) => Math.Sqrt(stiffness / Math.Max(1e-12, inertiaPerMetre)) / (length * length);
            double wA = 1.875 * 1.875 * Omega(eiA, perMetre), wB = 1.875 * 1.875 * Omega(eiB, perMetre);
            var (sa, sb) = axis == 0 ? (size.Y, size.Z) : axis == 1 ? (size.Z, size.X) : (size.X, size.Y);
            bool rod = IsFlexRod(o);
            var (rOut, rIn) = rod ? RodRadii(o, size) : (0.0, 0.0);
            // [shared] a bimetal: its bending across its thin side is its two layers' (the transformed section about their
            // neutral axis)
            var layer = rod ? null : FlexLayer(o);
            double layerShare = layer != null ? FlexLayerShare(o) : 0;
            bool layerOnB = sb <= sa;
            if (layer != null)
            {
                var m1 = structure;
                double th = layerOnB ? sb : sa, wd = layerOnB ? sa : sb, t2 = layerShare * th, t1 = th - t2;
                double zn = (m1.E * t1 * t1 / 2 + layer.E * t2 * (t1 + t2 / 2)) / (m1.E * t1 + layer.E * t2);
                double ei = wd * (m1.E * (t1 * t1 * t1 / 12 + t1 * (t1 / 2 - zn) * (t1 / 2 - zn)) + layer.E * (t2 * t2 * t2 / 12 + t2 * (t1 + t2 / 2 - zn) * (t1 + t2 / 2 - zn)));
                if (layerOnB) eiA = ei;
                else eiB = ei;
                wA = 1.875 * 1.875 * Omega(eiA, perMetre);
                wB = 1.875 * 1.875 * Omega(eiB, perMetre);
            }

            double ring = rOut * rOut + rIn * rIn;   // [flex-rod] a ring's r² sum: its polar mass moment m·(ro² + ri²)/2
            double polar = rod ? perMetre * ring / 2 : perMetre * (sa * sa + sb * sb) / 12;   // the section's polar mass moment per metre
            double wT = Math.PI / 2 / length * Math.Sqrt(gj / Math.Max(1e-12, polar));
            var k = new Vec3(gj / l, eiA / l, eiB / l);            // the joint frame: twist about the beam's axis, then A, then B
            var c = new Vec3(2 * zeta * k.X / Math.Max(1e-9, wT), 2 * zeta * k.Y / Math.Max(1e-9, wA), 2 * zeta * k.Z / Math.Max(1e-9, wB));

            // The substep resolves the pieces' own motion: two neighbours swinging against each other about the soft bending
            // axis or in torsion (ω = 2·√(k/I), I each piece's own) within ω·h ≤ 6; past that the beam's first mode came out
            // low (20 pieces of a ruler 3.5 %) and then wrong (40 pieces). The stiff in-plane bending stays as good as rigid.
            double pieceMass = mass / n;
            double iA = pieceMass * (l * l + sb * sb) / 12, iB = pieceMass * (l * l + sa * sa) / 12, iT = pieceMass * (sa * sa + sb * sb) / 12;
            if (rod)
            {
                iA = iB = pieceMass * (3 * ring + l * l) / 12;   // a ring across, and about its axis
                iT = pieceMass * ring / 2;
            }
            double soft = Math.Min(k.Y / iA, k.Z / iB);   // the softer bending axis (the one gravity shows across a strip)
            double omegaMax = 2 * Math.Sqrt(Math.Max(soft, k.X / iT));
            NoteFlexOmega(it, omegaMax, 2e-5, false, 22.37 / (1.875 * 1.875) * Math.Min(wA, wB));   // both ends free
            // A section far stiffer one way (a strip, a wing, a plate edge-on: its width bending in its own plane) bends that way
            // faster than the substep can follow: its spring rang at the step's own frequency, the pieces' velocity with it, and
            // anything reading velocities (a wing's air, an IMU) read the ringing. Such an axis is held rigid; its moment is read
            // from the joint's reaction torque.
            bool lockA = !rod && k.Y > 4 * k.Z && 2 * Math.Sqrt(k.Y / iA) * Scene.MaxSubstep > 2;
            bool lockB = !rod && k.Z > 4 * k.Y && 2 * Math.Sqrt(k.Z / iB) * Scene.MaxSubstep > 2;

            var q = o.Pose.Orientation;
            var root = it.Body;
            it.Flex = new List<SceneBody> { root };
            it.FlexLengths = lengths;
            it.FlexAxis = axis;
            it.FlexInfo = NewFlexInfo(o, structure, k, length, l, centres[0], sa, sb);
            it.FlexInfo.C = c;
            if (layer == null) it.FlexInfo.Weak = FlexWeak(o, size, structure, axis);   // [katman-esnek]
            it.FlexInfo.Layer = layer;
            it.FlexInfo.LayerShare = layerShare;
            it.FlexInfo.LayerOnB = layerOnB;
            it.FlexInfo.LockA = lockA;
            it.FlexInfo.LockB = lockB;
            if (rod)
            {
                it.FlexInfo.Rod = true;
                it.FlexInfo.RodOuter = rOut;
                it.FlexInfo.RodInner = rIn;
            }
            // [shell] a curved beam (an arch, a ring's segment, a hook): its pieces along an arc of "flex.radius" from its root
            // piece, curving across its thin side; its joints' rest turns hold the curve, so its springs work about it
            double radius = ClampRadius(FlexRadius(o), length);
            var toward = Along(rod || sb <= sa ? (axis + 2) % 3 : (axis + 1) % 3, 1);
            var straight = Along(axis, 1);
            var previous = root;
            int flexBody = ++_flexBodies;   // [esnek-birlikte]
            // and its length stretches and its section shears as its material does (Timoshenko's 5/6; a round one's 0.9)
            double area = rod ? Math.PI * (rOut * rOut - rIn * rIn) : sa * sb, shear = structure.ShearModulus * area * (rod ? 0.9 : 5.0 / 6) / l;
            var stretch = new Vec3(structure.E * area / l, shear, shear);
            for (int i = 1; i <= n; i++)
            {
                var piece = rod
                    ? SceneBody.Cylinder(o.Id + ":esnek" + i, rOut, lengths[i], Math.Max(1e-5, mass * lengths[i] / length), default, material)
                    : SceneBody.Box(o.Id + ":esnek" + i, WithLength(size, axis, lengths[i]), Math.Max(1e-5, mass * lengths[i] / length), default, material);
                if (rod && rIn > 0) MakeTube(piece, rOut - rIn);   // [flex-rod] each piece a length of the tube
                var (offset, turn) = Arc(straight, toward, centres[i] - centres[0], radius);
                piece.Orientation = q * turn;
                piece.Position = o.Pose.Position + q.Rotate(it.Centre + offset);
                piece.IsStatic = false;   // only the root of a static beam is held
                piece.Tag = o;
                piece.LinearDamping = root.LinearDamping;
                piece.AngularDamping = root.AngularDamping;
                Scene.AddBody(piece);
                var (at, bend) = Arc(straight, toward, -length / 2 + (i - 0.5) * l - centres[0], radius);
                var anchor = o.Pose.Position + q.Rotate(it.Centre + at);
                var joint = Scene.AddJoint(JointKind.Configurable, previous, piece, anchor, q.Rotate(bend.Rotate(straight)), o.Id + ":esnek" + i);
                joint.SetSecondaryAxis(q.Rotate(bend.Rotate(axisA)));
                joint.MotionX = joint.MotionY = joint.MotionZ = AxisMotion.Locked;
                joint.AngularMotionX = joint.AngularMotionY = joint.AngularMotionZ = AxisMotion.Free;
                if (lockA) joint.AngularMotionY = AxisMotion.Locked;   // the joint's Y: the beam's A axis
                if (lockB) joint.AngularMotionZ = AxisMotion.Locked;   // its Z: B
                joint.AngularDriveStiffnessAxes = k;
                joint.AngularDriveDampingAxes = c;
                joint.HardPoint = true;   // the material between the pieces: it bends at the springs, it does not open
                _flexJoints.Add(joint);
                joint.FlexBody = flexBody;
                joint.PointStiffness = stretch;
                it.FlexInfo.Joints.Add(joint);
                Scene.NoCollide.Add((previous, piece));
                previous.JoinSide(axis, true);   // [esnek-dikis]
                piece.JoinSide(axis, false);
                if (previous.IsStatic) piece.HoldSide(axis, false, lengths[i], rod ? 2 * rOut : Math.Min(sa, sb));
                it.Flex.Add(piece);
                previous = piece;
            }

            it.FlexInfo.Rest = new Vec3[it.FlexInfo.Joints.Count];
            var last = it.Flex[it.Flex.Count - 1];   // [shell] where its tip rests in its root's frame: a rigid body's, straight or curved
            it.FlexInfo.RestTip = root.Orientation.Conjugate.Rotate(last.Position + last.Orientation.Rotate(Along(axis, lengths[lengths.Length - 1] / 2)) - root.Position);
        }

        /// <summary>[flex] A flexible body's pieces now, from its −axis end: each one's pose (as drawn) and its length along the beam; null otherwise.</summary>
        public List<(Vec3 Position, Quat Orientation, double Length)>? FlexPieces(string objectId, bool render = true)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Flex == null || it.FlexLengths == null) return null;
            var list = new List<(Vec3, Quat, double)>(it.Flex.Count);
            for (int i = 0; i < it.Flex.Count; i++)
            {
                var b = it.Flex[i];
                list.Add((DrawnMiddle(it, i), b.Orientation, it.FlexLengths[i]));
            }

            return list;
        }

        /// <summary>
        /// [flex] A flexible body's pieces in its own frame now (the frame its first piece carries, as <see cref="PoseOf"/>):
        /// each piece's centre, turn and length along the beam, for drawing it bent; null for any other object.
        /// </summary>
        public List<(Vec3 Position, Quat Orientation, double Length)>? FlexPiecesLocal(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Flex == null || it.FlexLengths == null || PoseOf(objectId) is not { } pose) return null;
            var back = pose.Orientation.Conjugate;
            var list = new List<(Vec3, Quat, double)>(it.Flex.Count);
            for (int i = 0; i < it.Flex.Count; i++)
            {
                var b = it.Flex[i];
                list.Add((back.Rotate(DrawnMiddle(it, i) - pose.Position), back * b.Orientation, it.FlexLengths[i]));
            }

            return list;
        }

        /// <summary>[canli-mentese] Where piece <paramref name="i"/> is drawn: its body, or a living hinge's piece's middle (its solid stops short of the band).</summary>
        private static Vec3 DrawnMiddle(Item it, int i)
        {
            var b = it.Flex![i];
            return it.FlexOffsets is { } off ? b.Position + b.Orientation.Rotate(Along(it.FlexAxis, off[i])) : b.Position;
        }

        /// <summary>[flex] The axis (0 x, 1 y, 2 z of the object) a flexible body bends along, or −1.</summary>
        public int FlexAxisOf(string objectId) => _items.TryGetValue(objectId, out var it) && it.Flex != null ? it.FlexAxis : -1;

        /// <summary>[flex] Where a flexible body's tip (+axis end) is now (world), or null.</summary>
        public Vec3? FlexTip(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Flex == null || it.FlexLengths == null) return null;
            var tip = it.Flex[^1];
            return DrawnMiddle(it, it.Flex.Count - 1) + tip.Orientation.Rotate(Along(it.FlexAxis, it.FlexLengths[^1] / 2));
        }

        /// <summary>[flex] For a joint on a flexible body: the piece nearest the anchor (world), else the object's own body.</summary>
        private SceneBody PieceNear(Item it, Vec3 anchor)
        {
            if (it.Flex == null) return it.Body;
            SceneBody best = it.Body;
            double bestD = double.PositiveInfinity;
            foreach (var b in it.Flex)
            {
                double d = (b.Position - anchor).Length;
                if (d < bestD)
                {
                    bestD = d;
                    best = b;
                }
            }

            return best;
        }
    }
}
