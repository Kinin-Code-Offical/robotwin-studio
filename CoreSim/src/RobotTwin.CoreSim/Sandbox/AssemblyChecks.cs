using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [montaj-ortami] An assembly's parts inside each other: <see cref="Interference"/> with the bodies the app gives
    /// (<see cref="AssemblyGeometry.Body"/>), the world's props left out.
    /// </summary>
    public static class AssemblyInterference
    {
        public static List<InterferencePair> Find(WorldDocument w, AssemblyGeometry geometry)
        {
            var props = new HashSet<string>(w.Objects.Where(WorldBuilding.IsProp).Select(o => o.Id));
            var all = Interference.Find(w, new Given(geometry, new ApproximateGeometry(w, PartLibrary.Default)));
            return props.Count == 0 ? all : all.Where(p => !props.Contains(p.A) && !props.Contains(p.B)).ToList();
        }

        private sealed class Given : IWorldGeometry
        {
            private readonly AssemblyGeometry _given;
            private readonly ApproximateGeometry _own;

            public Given(AssemblyGeometry given, ApproximateGeometry own) => (_given, _own) = (given, own);

            public WorldBodyGeometry GeometryOf(WorldObject o) => _given.Body?.Invoke(o) ?? _own.GeometryOf(o);

            public MeshModel? MeshOf(WorldObject o) => GeometryOf(o).Mesh ?? _own.GeometryOf(o).Mesh;

            public double CableLength(WorldCable cable) => _own.CableLength(cable);
        }
    }

    /// <summary>[montaj-ortami] How a shaft sits in its hole.</summary>
    public enum FitKind
    {
        /// <summary>The shaft is smaller than the hole: it turns and slides (the gap is <see cref="FitResult.AmountM"/>).</summary>
        Clearance,

        /// <summary>Within the two diameters' tolerance of each other: either way.</summary>
        Transition,

        /// <summary>The shaft is bigger than the hole: it has to be pressed in (the overlap is <see cref="FitResult.AmountM"/>).</summary>
        Interference
    }

    /// <summary>[montaj-ortami] A concentric mate's shaft and hole: the fit, its amount, the diameters, and whether it goes through.</summary>
    public sealed class FitResult
    {
        public FitKind Kind { get; init; }

        /// <summary>The diametral gap (clearance) or overlap (interference), m.</summary>
        public double AmountM { get; init; }

        public double ShaftDiameterM { get; init; }
        public double HoleDiameterM { get; init; }

        /// <summary>The shaft can go as deep as the mates seat it (the hole is open or deep enough and wide enough).</summary>
        public bool ThroughOk { get; init; }

        /// <summary>Why not (Turkish), or what was not found; null when it fits through.</summary>
        public string? Reason { get; init; }

        public string? ReasonEnglish { get; init; }

        /// <summary>No shaft and hole could be read from the two parts.</summary>
        public bool Unknown { get; init; }
    }

    /// <summary>
    /// [montaj-ortami] The shaft and hole a concentric mate names, read from their parts' meshes: the round walls lying on
    /// the mate's axis, inward on one part (the hole) and outward on the other (the shaft). The diametral difference
    /// sorts the fit (within ±<see cref="TransitionM"/> a transition, as no tolerances are given), and the shaft goes
    /// where the mates put it unless it is wider than the hole or runs past a blind hole's closed end.
    /// </summary>
    public static class AssemblyFit
    {
        /// <summary>Half the band of a transition fit (m, diametral): a hundredth of a millimetre either way.</summary>
        public const double TransitionM = 1e-5;

        /// <summary>The widest a shaft standing outside its hole may be and still be meant for it (a share of the hole's width).</summary>
        private const double PressedMost = 0.1;

        /// <summary>How far off the mate's axis a round wall may lie and still be its shaft or hole (m), and how far askew (cos).</summary>
        private const double OnAxisM = 2e-4;

        private static readonly double AlongCos = Math.Cos(2 * Math.PI / 180);

        public static FitResult Of(WorldDocument w, WorldMate concentric, AssemblyGeometry? geometry = null)
        {
            var a = w.Find(concentric.A.Object);
            var b = w.Find(concentric.B.Object);
            if (a == null || b == null || concentric.Kind != MateKind.Concentric)
                return Unknown("eş eksenli bir bağ değil", "not a concentric mate");
            var approx = new ApproximateGeometry(w, PartLibrary.Default);
            MeshModel? MeshOf(WorldObject o) => geometry?.Body?.Invoke(o).Mesh ?? approx.GeometryOf(o).Mesh;
            var ma = MeshOf(a);
            var mb = MeshOf(b);
            if (ma == null || mb == null) return Unknown("parçaların 3B modeli yok", "the parts have no 3D model");
            // the mate's axis in the world, where the parts now stand
            var p = a.Pose.ToWorld(concentric.A.Origin);
            var d = a.Pose.Orientation.Rotate(concentric.A.Direction).Normalized();
            var holeA = OnAxis(ma, a, false, p, d);
            var shaftB = OnAxis(mb, b, true, p, d);
            var holeB = OnAxis(mb, b, false, p, d);
            var shaftA = OnAxis(ma, a, true, p, d);
            MeshHole hole, shaft;
            WorldObject holder, inserted;
            MeshModel holderMesh;
            if (holeA != null && shaftB != null && (holeB == null || shaftA == null || holeA.Radius >= shaftB.Radius))
            {
                (hole, shaft, holder, inserted, holderMesh) = (holeA, shaftB, a, b, ma);
            }
            else if (holeB != null && shaftA != null)
            {
                (hole, shaft, holder, inserted, holderMesh) = (holeB, shaftA, b, a, mb);
            }
            else
            {
                return Unknown("bağın ekseninde bir mil ve bir delik bulunamadı", "no shaft and hole found on the mate's axis");
            }

            // the two walls' spans along the axis
            double s0 = (shaft.EndA - p).Dot(d), s1 = (shaft.EndB - p).Dot(d);
            double h0 = (hole.EndA - p).Dot(d), h1 = (hole.EndB - p).Dot(d);
            if (s0 > s1) (s0, s1) = (s1, s0);
            if (h0 > h1) (h0, h1) = (h1, h0);
            // [gecme-uzakta] a boss under a screw's hole: beside each other on one axis, and far wider than anything is
            // pressed in by, it is no shaft of that hole
            if (shaft.Diameter > (1 + PressedMost) * hole.Diameter && Math.Min(s1, h1) - Math.Max(s0, h0) < 1e-6)
                return Unknown("mil deliğin içinde değil", "the shaft is not in the hole");

            double gap = hole.Diameter - shaft.Diameter;
            var kind = gap > TransitionM ? FitKind.Clearance : gap < -TransitionM ? FitKind.Interference : FitKind.Transition;
            string mm(double m) => (m * 1000).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            string tr(double m) => (m * 1000).ToString("0.###", RobotTwin.CoreSim.Formats.TextCulture.Turkish);
            if (kind == FitKind.Interference && !concentric.PressFit)
            {
                return new FitResult
                {
                    Kind = kind, AmountM = -gap, ShaftDiameterM = shaft.Diameter, HoleDiameterM = hole.Diameter, ThroughOk = false,
                    Reason = $"mil (Ø{tr(shaft.Diameter)} mm) delikten (Ø{tr(hole.Diameter)} mm) {tr(-gap)} mm geniş: ancak bastırılarak girer",
                    ReasonEnglish = $"the shaft (Ø{mm(shaft.Diameter)} mm) is {mm(-gap)} mm wider than the hole (Ø{mm(hole.Diameter)} mm): it goes in only pressed"
                };
            }

            // past a closed end the shaft cannot be
            double past = 0;
            foreach (var (end, beyond) in new[] { (h0, s0 < h0 - 1e-6), (h1, s1 > h1 + 1e-6) })
            {
                if (!beyond) continue;
                // closed: the holder's material lies just past the wall's end, on the axis
                var probe = p + d * (end + (end == h0 ? -1 : 1) * Math.Max(2e-4, 0.05 * hole.Diameter));
                if (Inside(holderMesh, holder.Pose.Orientation.InverseRotate(probe - holder.Pose.Position)))
                    past = Math.Max(past, end == h0 ? h0 - s0 : s1 - h1);
            }

            if (past > 0)
            {
                return new FitResult
                {
                    Kind = kind, AmountM = Math.Abs(gap), ShaftDiameterM = shaft.Diameter, HoleDiameterM = hole.Diameter, ThroughOk = false,
                    Reason = $"delik kör: mil kapalı ucun {tr(past)} mm ötesine giremez",
                    ReasonEnglish = $"a blind hole: the shaft cannot go {mm(past)} mm past its closed end"
                };
            }

            return new FitResult { Kind = kind, AmountM = Math.Abs(gap), ShaftDiameterM = shaft.Diameter, HoleDiameterM = hole.Diameter, ThroughOk = true };
        }

        private static FitResult Unknown(string tr, string en) => new FitResult { Unknown = true, ThroughOk = false, Reason = tr, ReasonEnglish = en };

        /// <summary>The round wall (hole or shaft) of a part lying on the axis through <paramref name="p"/> along <paramref name="d"/> (world).</summary>
        private static MeshHole? OnAxis(MeshModel mesh, WorldObject o, bool shafts, Vec3 p, Vec3 d)
        {
            MeshHole? best = null;
            double nearest = double.MaxValue;
            foreach (var local in HoleFinder.Find(mesh, shafts))
            {
                var h = local.Transformed(o.Pose.ToWorld);
                if (Math.Abs(h.Axis.Dot(d)) < AlongCos) continue;
                var off = h.Center - p;
                double across = (off - d * off.Dot(d)).Length;
                if (across > OnAxisM + 0.02 * h.Radius || across >= nearest) continue;
                nearest = across;
                best = h;
            }

            return best;
        }

        /// <summary>Whether a point (the mesh's frame) is inside a closed mesh: crossings of a ray along a skewed direction, counted.</summary>
        internal static bool Inside(MeshModel mesh, Vec3 q)
        {
            var dir = new Vec3(0.5773, 0.5774, 0.5772).Normalized();
            int crossings = 0;
            var v = mesh.Vertices;
            var ix = mesh.Indices;
            for (int t = 0; t + 2 < ix.Count; t += 3)
            {
                Vec3 a = v[ix[t]], b = v[ix[t + 1]], c = v[ix[t + 2]];
                var e1 = b - a;
                var e2 = c - a;
                var h = dir.Cross(e2);
                double det = e1.Dot(h);
                if (Math.Abs(det) < 1e-18) continue;
                double f = 1 / det;
                var s = q - a;
                double u = f * s.Dot(h);
                if (u < 0 || u > 1) continue;
                var qq = s.Cross(e1);
                double w = f * dir.Dot(qq);
                if (w < 0 || u + w > 1) continue;
                if (f * e2.Dot(qq) > 0) crossings++;
            }

            return (crossings & 1) == 1;
        }
    }

    /// <summary>[montaj-ortami] An assembly's mass, centre of mass and inertia (about its centre of mass, world axes).</summary>
    public sealed class MassResult
    {
        public double MassKg { get; init; }
        public Vec3 CentreOfMass { get; init; }
        public Mat3 Inertia { get; init; }

        /// <summary>Objects whose mass was assumed (no mass given and none in the part library).</summary>
        public List<string> Assumed { get; } = new List<string>();
    }

    /// <summary>
    /// [montaj-ortami] An assembly's mass properties: each part's mass at its solid's middle, its inertia as a solid box of
    /// its bounds (a part's real inertia where its geometry gives it), moved to the whole's centre of mass (parallel axes).
    /// </summary>
    public static class AssemblyMass
    {
        public static MassResult Of(WorldDocument w, Func<WorldObject, WorldBodyGeometry>? geometry = null)
        {
            geometry ??= new ApproximateGeometry(w, PartLibrary.Default).GeometryOf;
            var parts = new List<(double M, Vec3 C, Mat3 I)>();
            var assumed = new List<string>();
            foreach (var o in w.Objects)
            {
                if (WorldBuilding.IsProp(o)) continue;
                var g = geometry(o);
                double m = o.MassKg is > 0 and var given ? given : g.MassKg;
                if (!(m > 0)) continue;
                if (!(o.MassKg > 0) && g.Assumed && !g.Weighed) assumed.Add(o.Id);
                var size = g.Max - g.Min;
                var q = o.Pose.Orientation;
                var c = o.Pose.Position + q.Rotate((g.Min + g.Max) * 0.5);
                var local = new Vec3(m * (size.Y * size.Y + size.Z * size.Z) / 12, m * (size.X * size.X + size.Z * size.Z) / 12, m * (size.X * size.X + size.Y * size.Y) / 12);
                parts.Add((m, c, Mat3.RotatedDiagonal(q, local)));
            }

            double total = parts.Sum(p => p.M);
            if (!(total > 0)) return new MassResult();
            var com = parts.Aggregate(Vec3.Zero, (s, p) => s + p.C * p.M) / total;
            var inertia = Mat3.Zero;
            foreach (var (m, c, i) in parts)
            {
                var d = c - com;
                inertia = inertia + i + (Mat3.Identity * d.Dot(d) - Mat3.Outer(d, d)) * m;
            }

            var result = new MassResult { MassKg = total, CentreOfMass = com, Inertia = inertia };
            result.Assumed.AddRange(assumed);
            return result;
        }
    }

    /// <summary>
    /// [montaj-ortami] An assembly's mates as the physics' joints when it is put into a world:
    /// <list type="bullet">
    /// <item>A part left nothing by its mates becomes a fixed joint.</item>
    /// <item>A part left one turn becomes a hinge, one slide a slider.</item>
    /// <item>A part whose one turn is a motor's or a servo's output axis rides on that output (fixed to its shaft or horn), so the motor drives it.</item>
    /// <item>A gear mate becomes a gear coupling between its two parts' turning joints (their hinges, or a motor's rotor).</item>
    /// </list>
    /// </summary>
    public static class MatesToJoints
    {
        /// <summary>How far off a motor's output axis a part's turning axis may lie and still be on it (m), and how askew (cos).</summary>
        private const double OnOutputM = 1e-3;

        private static readonly double AlongCos = Math.Cos(2 * Math.PI / 180);

        /// <param name="notes">Why a part got no joint (Turkish), when asked.</param>
        /// <param name="couplings">The gear mates as couplings (their joints are the returned ones or a motor's rotor), when asked.</param>
        /// <param name="geometry">Where each part's output is (a motor's shaft, a servo's horn); the library's otherwise.</param>
        public static List<WorldJoint> Convert(WorldDocument montaj, List<string>? notes = null, List<WorldCoupling>? couplings = null,
            Func<WorldObject, WorldBodyGeometry>? geometry = null)
        {
            geometry ??= new ApproximateGeometry(montaj, PartLibrary.Default).GeometryOf;
            var joints = new List<WorldJoint>();
            var mates = montaj.Mates ?? new List<WorldMate>();
            var mated = new HashSet<string>(mates.Where(m => m.Kind != MateKind.Gear).SelectMany(m => m.Features.Select(f => f.Object)), StringComparer.Ordinal);
            var turning = new Dictionary<string, string>(StringComparer.Ordinal);   // object → the joint that turns it (for gears)
            var joinedAlready = new HashSet<string>(montaj.Joints.SelectMany(j => new[] { j.ObjectA, j.ObjectB ?? "" }), StringComparer.Ordinal);
            var ids = new HashSet<string>(montaj.Joints.Select(j => j.Id), StringComparer.Ordinal);
            int next = 1;
            foreach (var o in montaj.Objects)
            {
                if (!mated.Contains(o.Id) || o.IsStatic || joinedAlready.Contains(o.Id)) continue;
                var (joint, why) = WorldMates.JointFor(montaj, o.Id);
                if (joint == null)
                {
                    if (why != null) notes?.Add($"{o.Name}: {why}");
                    continue;
                }

                while (!ids.Add("J" + next)) next++;   // each joint its own id (JointFor names each the assembly's next)
                joint.Id = "J" + next;
                if (joint.Kind == WorldJointKind.Hinge && OutputOf(montaj, joint, geometry) is { } port)
                {
                    // on a motor's shaft or a servo's horn: it turns with the output
                    joint.Kind = WorldJointKind.Fixed;
                    joint.PortB = port;
                    turning[o.Id] = joint.ObjectB + ":" + port;
                }
                else if (joint.Kind == WorldJointKind.Hinge) turning[o.Id] = joint.Id;

                joints.Add(joint);
            }

            if (couplings == null) return joints;
            foreach (var m in mates.Where(m => m.Kind == MateKind.Gear))
            {
                if (!turning.TryGetValue(m.A.Object, out var ja) || !turning.TryGetValue(m.B.Object, out var jb))
                {
                    notes?.Add($"{montaj.Find(m.A.Object)?.Name} – {montaj.Find(m.B.Object)?.Name}: dişlilerin ikisi de dönebilmeli");
                    continue;
                }

                couplings.Add(new WorldCoupling { Id = "dişli-" + m.Id, Kind = WorldCoupling.Gear, JointA = ja, JointB = jb, SizeA = Math.Max(1, m.Value), SizeB = Math.Max(1, m.Value2) });
            }

            return joints;
        }

        /// <summary>The output (port name) of the hinge's other part whose axis the hinge turns about, or null.</summary>
        private static string? OutputOf(WorldDocument w, WorldJoint hinge, Func<WorldObject, WorldBodyGeometry> geometry)
        {
            if (hinge.ObjectB == null || w.Find(hinge.ObjectB) is not { } m) return null;
            var g = geometry(m);
            if (g.PortName == null) return null;
            var axis = m.Pose.Orientation.Rotate(g.PortAxis).Normalized();
            var pivot = m.Pose.ToWorld(g.PortPivot);
            var along = new Vec3(hinge.AxisX, hinge.AxisY, hinge.AxisZ).Normalized();
            if (Math.Abs(axis.Dot(along)) < AlongCos) return null;
            var off = pivot - new Vec3(hinge.AnchorX, hinge.AnchorY, hinge.AnchorZ);
            return (off - along * off.Dot(along)).Length <= OnOutputM ? g.PortName : null;
        }
    }
}
