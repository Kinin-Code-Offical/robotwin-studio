using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [montaj-ortami] Parts inside each other, by their real geometry: each part's triangle mesh (the app's model through
    /// <see cref="AssemblyGeometry.Body"/>, else the part's own; its box without one) in its pose. In the common box of
    /// two parts a grid of lines along z is cast through both meshes; where a line is inside both, that length times the
    /// line's cell is shared volume. So a shaft in a hole with clearance shares nothing (a convex hull would fill the hole),
    /// two faces only touching share nothing, and a pressed pin shares its ring. A pair a mate marks as pressed on purpose
    /// (<see cref="WorldMate.PressFit"/>) is left out, and so are parts joined by a joint (a horn on its servo).
    /// </summary>
    public static class AssemblyInterference
    {
        /// <summary>Lines a side of the common box (at most).</summary>
        public const int Grid = 64;

        /// <summary>Shared length below this along a line is a touch, not an overlap (m).</summary>
        private const double TouchM = 1e-6;

        public static List<InterferencePair> Find(WorldDocument w, AssemblyGeometry geometry)
        {
            var approx = new ApproximateGeometry(w, PartLibrary.Default);
            var solids = new List<(WorldObject O, List<(Vec3 A, Vec3 B, Vec3 C)> Tris, Vec3 Min, Vec3 Max)>();
            foreach (var o in w.Objects)
            {
                if (o.Kind == WorldObjectKind.Empty || WorldBuilding.IsProp(o)) continue;
                var g = geometry.Body?.Invoke(o) ?? approx.GeometryOf(o);
                var mesh = g.Mesh ?? approx.GeometryOf(o).Mesh;
                var tris = new List<(Vec3, Vec3, Vec3)>();
                if (mesh != null && mesh.Indices.Count >= 12)
                {
                    for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
                        tris.Add((o.Pose.ToWorld(mesh.Vertices[mesh.Indices[t]]), o.Pose.ToWorld(mesh.Vertices[mesh.Indices[t + 1]]), o.Pose.ToWorld(mesh.Vertices[mesh.Indices[t + 2]])));
                }
                else
                {
                    var (lo, hi) = (g.Min, g.Max);
                    if (hi.X - lo.X <= 0 || hi.Y - lo.Y <= 0 || hi.Z - lo.Z <= 0) continue;
                    tris.AddRange(BoxTriangles(lo, hi).Select(t => (o.Pose.ToWorld(t.A), o.Pose.ToWorld(t.B), o.Pose.ToWorld(t.C))));
                }

                if (tris.Count == 0) continue;
                var all = tris.SelectMany(t => new[] { t.Item1, t.Item2, t.Item3 }).ToList();
                solids.Add((o, tris, new Vec3(all.Min(p => p.X), all.Min(p => p.Y), all.Min(p => p.Z)), new Vec3(all.Max(p => p.X), all.Max(p => p.Y), all.Max(p => p.Z))));
            }

            var skip = Interference.JoinedPairs(w);
            foreach (var m in w.Mates ?? new List<WorldMate>())
                if (m.PressFit)
                {
                    skip.Add((m.A.Object, m.B.Object));
                    skip.Add((m.B.Object, m.A.Object));
                }

            var result = new List<InterferencePair>();
            for (int i = 0; i < solids.Count; i++)
            for (int k = i + 1; k < solids.Count; k++)
            {
                var a = solids[i];
                var b = solids[k];
                if (skip.Contains((a.O.Id, b.O.Id))) continue;
                var lo = new Vec3(Math.Max(a.Min.X, b.Min.X), Math.Max(a.Min.Y, b.Min.Y), Math.Max(a.Min.Z, b.Min.Z));
                var hi = new Vec3(Math.Min(a.Max.X, b.Max.X), Math.Min(a.Max.Y, b.Max.Y), Math.Min(a.Max.Z, b.Max.Z));
                if (hi.X <= lo.X || hi.Y <= lo.Y || hi.Z <= lo.Z) continue;
                if (Overlap(a.Tris, b.Tris, lo, hi) is { } found)
                    result.Add(new InterferencePair { A = a.O.Id, B = b.O.Id, VolumeMm3 = found.Volume * 1e9, Center = found.Centre, Min = found.Min, Max = found.Max });
            }

            return result.OrderByDescending(r => r.VolumeMm3).ToList();
        }

        /// <summary>The volume two closed meshes share inside a box, by lines along z; null when they share none.</summary>
        private static (double Volume, Vec3 Centre, Vec3 Min, Vec3 Max)? Overlap(List<(Vec3 A, Vec3 B, Vec3 C)> ta, List<(Vec3 A, Vec3 B, Vec3 C)> tb, Vec3 lo, Vec3 hi)
        {
            double sx = hi.X - lo.X, sy = hi.Y - lo.Y;
            double cell = Math.Max(sx, sy) / Grid;
            int nx = Math.Max(1, (int)Math.Ceiling(sx / cell)), ny = Math.Max(1, (int)Math.Ceiling(sy / cell));
            double cx = sx / nx, cy = sy / ny;
            // only the triangles over the box
            var ra = ta.Where(t => Over(t, lo, hi)).ToList();
            var rb = tb.Where(t => Over(t, lo, hi)).ToList();
            double volume = 0;
            var sum = Vec3.Zero;
            Vec3 bmin = hi, bmax = lo;
            var za = new List<double>();
            var zb = new List<double>();
            for (int ix = 0; ix < nx; ix++)
            for (int iy = 0; iy < ny; iy++)
            {
                // off the grid's rational points, so a line does not run along a mesh edge
                double x = lo.X + (ix + 0.5 + 1.234e-4) * cx, y = lo.Y + (iy + 0.5 + 2.71e-4) * cy;
                Crossings(ra, x, y, za);
                Crossings(rb, x, y, zb);
                if (za.Count < 2 || zb.Count < 2) continue;
                for (int p = 0; p + 1 < za.Count; p += 2)
                for (int q = 0; q + 1 < zb.Count; q += 2)
                {
                    double z0 = Math.Max(Math.Max(za[p], zb[q]), lo.Z), z1 = Math.Min(Math.Min(za[p + 1], zb[q + 1]), hi.Z);
                    if (z1 - z0 <= TouchM) continue;
                    double v = (z1 - z0) * cx * cy;
                    volume += v;
                    sum += new Vec3(x, y, (z0 + z1) / 2) * v;
                    bmin = new Vec3(Math.Min(bmin.X, x - cx / 2), Math.Min(bmin.Y, y - cy / 2), Math.Min(bmin.Z, z0));
                    bmax = new Vec3(Math.Max(bmax.X, x + cx / 2), Math.Max(bmax.Y, y + cy / 2), Math.Max(bmax.Z, z1));
                }
            }

            if (!(volume > 0)) return null;
            return (volume, sum / volume, bmin, bmax);
        }

        private static bool Over((Vec3 A, Vec3 B, Vec3 C) t, Vec3 lo, Vec3 hi) =>
            Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)) >= lo.X && Math.Min(t.A.X, Math.Min(t.B.X, t.C.X)) <= hi.X &&
            Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y)) >= lo.Y && Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)) <= hi.Y;

        /// <summary>Where the line along z through (x, y) crosses a mesh's triangles, sorted (pairs in and out).</summary>
        private static void Crossings(List<(Vec3 A, Vec3 B, Vec3 C)> tris, double x, double y, List<double> into)
        {
            into.Clear();
            foreach (var (a, b, c) in tris)
            {
                double d = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (Math.Abs(d) < 1e-24) continue;   // edge-on to the line
                double u = ((b.X - x) * (c.Y - y) - (c.X - x) * (b.Y - y)) / d;
                double v = ((c.X - x) * (a.Y - y) - (a.X - x) * (c.Y - y)) / d;
                double s = 1 - u - v;
                if (u < 0 || v < 0 || s < 0) continue;
                into.Add(u * a.Z + v * b.Z + s * c.Z);
            }

            into.Sort();
            // a crossing found twice on a shared edge counts once
            for (int i = into.Count - 1; i > 0; i--)
                if (into[i] - into[i - 1] < 1e-12) into.RemoveAt(i);
        }

        private static IEnumerable<(Vec3 A, Vec3 B, Vec3 C)> BoxTriangles(Vec3 lo, Vec3 hi)
        {
            Vec3 P(int i) => new Vec3((i & 1) != 0 ? hi.X : lo.X, (i & 2) != 0 ? hi.Y : lo.Y, (i & 4) != 0 ? hi.Z : lo.Z);
            int[][] faces = { new[] { 0, 2, 3, 1 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 6, 7, 3 }, new[] { 0, 4, 6, 2 }, new[] { 1, 3, 7, 5 } };
            foreach (var f in faces)
            {
                yield return (P(f[0]), P(f[1]), P(f[2]));
                yield return (P(f[0]), P(f[2]), P(f[3]));
            }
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

            // the shaft's span along the axis against the hole's: past a closed end it cannot be
            double s0 = (shaft.EndA - p).Dot(d), s1 = (shaft.EndB - p).Dot(d);
            double h0 = (hole.EndA - p).Dot(d), h1 = (hole.EndB - p).Dot(d);
            if (s0 > s1) (s0, s1) = (s1, s0);
            if (h0 > h1) (h0, h1) = (h1, h0);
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
