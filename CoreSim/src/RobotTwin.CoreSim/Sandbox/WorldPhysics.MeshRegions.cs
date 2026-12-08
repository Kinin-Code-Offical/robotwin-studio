using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[mesh-bolge] A rigid piece of a model split by its flexible regions.</summary>
    public sealed class MeshPiece
    {
        /// <summary>The model's triangles the piece is made of (its mesh's, in order).</summary>
        public int[] Triangles { get; internal set; } = Array.Empty<int>();

        /// <summary>The piece as a closed mesh (object frame, m): its triangles and a cap over each cut where a band was.</summary>
        public MeshModel Mesh { get; internal set; } = new MeshModel();

        /// <summary>Its volume (m³), for its share of the part's mass.</summary>
        public double Volume { get; internal set; }
    }

    /// <summary>[mesh-bolge] A flexible band of a model between two of its pieces, measured from its own faces.</summary>
    public sealed class MeshBand
    {
        public MeshRegion Region { get; internal set; } = new MeshRegion();

        /// <summary>The model's triangles the band is made of.</summary>
        public int[] Triangles { get; internal set; } = Array.Empty<int>();

        /// <summary>The pieces it joins (indices into the layout's pieces).</summary>
        public int A { get; internal set; }

        public int B { get; internal set; }

        /// <summary>The band's middle (object frame, m): where it turns, as a short flexure does (Howell's pivot).</summary>
        public Vec3 Pivot { get; internal set; }

        /// <summary>The fold line's direction (object frame): along the band's edges on its pieces.</summary>
        public Vec3 Axis { get; internal set; }

        /// <summary>Thickness, length (from piece to piece) and width (along the fold line), m.</summary>
        public double Thickness { get; internal set; }

        public double Length { get; internal set; }

        public double Width { get; internal set; }
    }

    /// <summary>[mesh-bolge] A model split by its flexible regions: its rigid pieces, the bands between them, and what did not fit.</summary>
    public sealed class MeshRegionLayout
    {
        public List<MeshPiece> Pieces { get; } = new List<MeshPiece>();
        public List<MeshBand> Bands { get; } = new List<MeshBand>();

        /// <summary>Regions the physics could not use (Turkish, English): they stay rigid with the part.</summary>
        public List<(string Message, string English)> Problems { get; } = new List<(string, string)>();
    }

    // [mesh-bolge] A model's flexible regions: the part bends where its picked faces are, the rest stays rigid.
    public sealed partial class WorldPhysics
    {
        /// <summary>[mesh-bolge] Whether a model has a flexible region to split it by.</summary>
        public static bool HasFlexRegions(WorldObject o) =>
            o.Kind == WorldObjectKind.Model && o.Regions != null && o.Regions.Any(r => r.Flexible && r.Faces.Count > 0);

        /// <summary>
        /// [mesh-bolge] Splits a model's mesh by its flexible regions. The faces outside every region fall into pieces that
        /// share no vertex (welded by position); each piece is closed with a cap over every cut a band leaves. Each connected
        /// set of a region's faces is a band; a band touching exactly two pieces joins them, measured from its faces: its
        /// edges on the two pieces give the fold line (their main direction) and the length between them, the extent of its
        /// faces across both the thickness (unless the region gives it), its middle the pivot. A band that does not split
        /// the part, or touches more than two pieces, is reported and stays rigid.
        /// </summary>
        public static MeshRegionLayout RegionLayout(WorldObject o, MeshModel mesh)
        {
            var layout = new MeshRegionLayout();
            int n = mesh.TriangleCount;
            if (n == 0 || o.Regions == null) return layout;

            // weld by position: meshes split into groups (or imported as triangle soup) share no indices
            var size = mesh.Bounds.Size;
            double tol = Math.Max(1e-9, 1e-7 * Math.Max(size.X, Math.Max(size.Y, size.Z)));
            var canon = new int[mesh.Vertices.Count];
            var at = new Dictionary<(long, long, long), int>();
            var points = new List<Vec3>();
            for (int v = 0; v < mesh.Vertices.Count; v++)
            {
                var p = mesh.Vertices[v];
                var key = ((long)Math.Round(p.X / tol), (long)Math.Round(p.Y / tol), (long)Math.Round(p.Z / tol));
                if (!at.TryGetValue(key, out int c))
                {
                    at[key] = c = points.Count;
                    points.Add(p);
                }

                canon[v] = c;
            }

            int V(int t, int k) => canon[mesh.Indices[3 * t + k]];

            // which flexible region each triangle is in (the first that names it)
            var region = new int[n];
            for (int t = 0; t < n; t++) region[t] = -1;
            for (int r = 0; r < o.Regions.Count; r++)
            {
                if (!o.Regions[r].Flexible) continue;
                foreach (int t in o.Regions[r].Faces)
                    if (t >= 0 && t < n && region[t] < 0) region[t] = r;
            }

            // pieces: the other triangles joined through shared vertices
            var uf = new UnionFind(points.Count);
            for (int t = 0; t < n; t++)
            {
                if (region[t] >= 0) continue;
                uf.Join(V(t, 0), V(t, 1));
                uf.Join(V(t, 1), V(t, 2));
            }

            var pieceOfRoot = new Dictionary<int, int>();
            var pieceTriangles = new List<List<int>>();
            var vertexPiece = new int[points.Count];
            for (int v = 0; v < points.Count; v++) vertexPiece[v] = -1;
            for (int t = 0; t < n; t++)
            {
                if (region[t] >= 0) continue;
                int root = uf.Find(V(t, 0));
                if (!pieceOfRoot.TryGetValue(root, out int piece))
                {
                    pieceOfRoot[root] = piece = pieceTriangles.Count;
                    pieceTriangles.Add(new List<int>());
                }

                pieceTriangles[piece].Add(t);
                for (int k = 0; k < 3; k++) vertexPiece[V(t, k)] = piece;
            }

            // bands: each region's triangles joined through shared vertices
            var bandUf = new UnionFind(points.Count);
            for (int t = 0; t < n; t++)
            {
                if (region[t] < 0) continue;
                bandUf.Join(V(t, 0), V(t, 1));
                bandUf.Join(V(t, 1), V(t, 2));
            }

            var bandOf = new Dictionary<(int Region, int Root), List<int>>();
            for (int t = 0; t < n; t++)
            {
                if (region[t] < 0) continue;
                var key = (region[t], bandUf.Find(V(t, 0)));
                if (!bandOf.TryGetValue(key, out var list)) bandOf[key] = list = new List<int>();
                list.Add(t);
            }

            var bandVertices = new List<HashSet<int>>();
            foreach (var entry in bandOf.OrderBy(e => e.Value[0]))
            {
                var r = o.Regions[entry.Key.Region];
                string name = string.IsNullOrWhiteSpace(r.Name) ? (entry.Key.Region + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : r.Name;
                var verts = new HashSet<int>();
                foreach (int t in entry.Value)
                    for (int k = 0; k < 3; k++) verts.Add(V(t, k));
                var touches = verts.Where(v => vertexPiece[v] >= 0).Select(v => vertexPiece[v]).Distinct().OrderBy(p => p).ToList();
                if (touches.Count != 2)
                {
                    layout.Problems.Add(touches.Count < 2
                        ? ($"{o.Name}: '{name}' bölgesi parçayı ayırmıyor; esnemez, parçayla rijit kalır", Invariant($"{o.Name}: region '{name}' does not split the part; it stays rigid with it"))
                        : ($"{o.Name}: '{name}' bölgesi {touches.Count} parçaya değiyor (en çok iki); esnemez", Invariant($"{o.Name}: region '{name}' touches {touches.Count} pieces (two at most); it stays rigid")));
                    continue;
                }

                var band = Measure(points, verts, vertexPiece, touches[0], touches[1], r);
                if (band == null)
                {
                    layout.Problems.Add(($"{o.Name}: '{name}' bölgesinin kalınlığı, boyu ya da eni ölçülemedi; esnemez", Invariant($"{o.Name}: region '{name}' has no measurable thickness, length or width; it stays rigid")));
                    continue;
                }

                band.Region = r;
                band.Triangles = entry.Value.ToArray();
                layout.Bands.Add(band);
                bandVertices.Add(verts);
            }

            if (layout.Bands.Count == 0) return layout;

            // pieces as closed meshes: a cap over each cut, fanned from the middle of the band's edge on that piece
            for (int p = 0; p < pieceTriangles.Count; p++)
            {
                var tris = pieceTriangles[p];
                var piece = new MeshPiece { Triangles = tris.ToArray() };
                var m = new MeshModel();
                var local = new Dictionary<int, int>();
                int Local(int v)
                {
                    if (!local.TryGetValue(v, out int l))
                    {
                        local[v] = l = m.Vertices.Count;
                        m.Vertices.Add(points[v]);
                    }

                    return l;
                }

                var edges = new Dictionary<(int, int), int>();
                foreach (int t in tris)
                {
                    int a = V(t, 0), b = V(t, 1), c = V(t, 2);
                    if (a == b || b == c || c == a) continue;
                    m.AddTriangle(Local(a), Local(b), Local(c));
                    foreach (var (u, w) in new[] { (a, b), (b, c), (c, a) })
                        edges[(u, w)] = edges.TryGetValue((u, w), out int k) ? k + 1 : 1;
                }

                for (int bi = 0; bi < layout.Bands.Count; bi++)
                {
                    var band = layout.Bands[bi];
                    if (band.A != p && band.B != p) continue;
                    var rim = bandVertices[bi];
                    var open = edges.Keys.Where(e => !edges.ContainsKey((e.Item2, e.Item1)) && rim.Contains(e.Item1) && rim.Contains(e.Item2)).ToList();
                    if (open.Count == 0) continue;
                    var centre = Vec3.Zero;
                    var ends = new HashSet<int>();
                    foreach (var (u, w) in open)
                    {
                        ends.Add(u);
                        ends.Add(w);
                    }

                    foreach (int v in ends) centre += points[v];
                    centre /= ends.Count;
                    int ci = m.Vertices.Count;
                    m.Vertices.Add(centre);
                    foreach (var (u, w) in open) m.AddTriangle(Local(w), Local(u), ci);
                }

                piece.Mesh = m;
                piece.Volume = Math.Abs(MassProperties.FromMesh(m, 1).Mass);
                layout.Pieces.Add(piece);
            }

            return layout;
        }

        /// <summary>A band's fold line, pivot and size from its vertices on its two pieces.</summary>
        private static MeshBand? Measure(List<Vec3> points, HashSet<int> verts, int[] vertexPiece, int a, int b, MeshRegion r)
        {
            var onA = verts.Where(v => vertexPiece[v] == a).Select(v => points[v]).ToList();
            var onB = verts.Where(v => vertexPiece[v] == b).Select(v => points[v]).ToList();
            if (onA.Count < 2 || onB.Count < 2) return null;
            Vec3 Mean(List<Vec3> list) => list.Aggregate(Vec3.Zero, (s, p) => s + p) / list.Count;
            var ca = Mean(onA);
            var cb = Mean(onB);
            var d = cb - ca;
            if (d.Length < 1e-9) return null;
            var dn = d.Normalized();

            // the fold line: the edges' main direction in the plane across the band's run (the major axis of their spread)
            var u = dn.AnyPerpendicular().Normalized();
            var v = dn.Cross(u).Normalized();
            double cuu = 0, cvv = 0, cuv = 0;
            foreach (var p in onA.Select(p => p - ca).Concat(onB.Select(p => p - cb)))
            {
                double pu = p.Dot(u), pv = p.Dot(v);
                cuu += pu * pu;
                cvv += pv * pv;
                cuv += pu * pv;
            }

            double angle = 0.5 * Math.Atan2(2 * cuv, cuu - cvv);
            var axis = (u * Math.Cos(angle) + v * Math.Sin(angle)).Normalized();

            double Extent(IEnumerable<Vec3> pts, Vec3 dir)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                foreach (var p in pts)
                {
                    double s = p.Dot(dir);
                    lo = Math.Min(lo, s);
                    hi = Math.Max(hi, s);
                }

                return hi - lo;
            }

            var across = axis.Cross(dn).Normalized();
            double width = Extent(onA.Concat(onB), axis);
            double length = (d - axis * d.Dot(axis)).Length;
            double thickness = r.Thickness > 0 ? r.Thickness : Extent(verts.Select(v => points[v]), across);
            if (!(width > 1e-6 && length > 1e-7 && thickness > 1e-7)) return null;
            return new MeshBand { A = a, B = b, Pivot = (ca + cb) / 2, Axis = axis, Thickness = thickness, Length = length, Width = width };
        }

        private sealed class UnionFind
        {
            private readonly int[] _parent;

            public UnionFind(int n)
            {
                _parent = new int[n];
                for (int i = 0; i < n; i++) _parent[i] = i;
            }

            public int Find(int x)
            {
                while (_parent[x] != x) x = _parent[x] = _parent[_parent[x]];
                return x;
            }

            public void Join(int a, int b)
            {
                a = Find(a);
                b = Find(b);
                if (a != b) _parent[Math.Max(a, b)] = Math.Min(a, b);
            }
        }

        /// <summary>[mesh-bolge] Regions the physics could not use, by object (they stay rigid with their part).</summary>
        public List<(string ObjectId, string Message, string English)> RegionProblems { get; } = new List<(string, string, string)>();

        /// <summary>[mesh-bolge] A model's layout when it splits into pieces joined by bands; null otherwise (its problems noted).</summary>
        private MeshRegionLayout? RegionsFor(WorldObject o, WorldBodyGeometry g)
        {
            if (!HasFlexRegions(o) || g.Shape != "mesh" || g.Mesh == null) return null;
            var layout = RegionLayout(o, g.Mesh);
            foreach (var (message, english) in layout.Problems) RegionProblems.Add((o.Id, message, english));
            return layout.Bands.Count > 0 && layout.Pieces.Count >= 2 ? layout : null;
        }

        /// <summary>[mesh-bolge] The largest piece is the part's own body (held when the part is fixed); the others follow.</summary>
        private SceneBody RegionRoot(WorldObject o, MeshRegionLayout layout, double mass, string material, Item it)
        {
            int root = 0;
            for (int p = 1; p < layout.Pieces.Count; p++)
                if (layout.Pieces[p].Volume > layout.Pieces[root].Volume) root = p;
            double total = layout.Pieces.Sum(p => p.Volume);
            it.RegionLayout = layout;
            it.RegionRoot = root;
            var body = SceneBody.FromMesh(o.Id, layout.Pieces[root].Mesh, null, Math.Max(1e-6, mass * layout.Pieces[root].Volume / Math.Max(1e-18, total)), material, concave: true);
            it.Centre = body.ModelOffset;
            return body;
        }

        /// <summary>
        /// [mesh-bolge] The other pieces as bodies where they are in the part, and each band a living hinge between its two
        /// (Sandbox/WorldPhysics.LivingHinge.cs): its 40-layer elastic–plastic section of the band's thickness, length,
        /// width and material at the pivot, its strain counted for fatigue, torn past the material's elongation.
        /// </summary>
        private void AddRegionPieces(Item it, double mass, string material)
        {
            var o = it.Object;
            var layout = it.RegionLayout!;
            var q = SaneTurn(o);
            var place = SanePlace(o);
            double total = Math.Max(1e-18, layout.Pieces.Sum(p => p.Volume));
            var bodies = new SceneBody[layout.Pieces.Count];
            bodies[it.RegionRoot] = it.Body;
            for (int p = 0; p < layout.Pieces.Count; p++)
            {
                if (p == it.RegionRoot) continue;
                var piece = SceneBody.FromMesh(o.Id + ":parça" + (p + 1), layout.Pieces[p].Mesh, null, Math.Max(1e-6, mass * layout.Pieces[p].Volume / total), material, concave: true);
                piece.Orientation = it.Body.Orientation;
                piece.Position = place + q.Rotate(piece.ModelOffset);
                piece.IsStatic = false;   // only the part's own piece of a fixed part is held
                piece.Tag = o;
                piece.LinearDamping = it.Body.LinearDamping;
                piece.AngularDamping = it.Body.AngularDamping;
                Scene.AddBody(piece);
                bodies[p] = piece;
            }

            it.Pieces = bodies.ToList();
            it.Hinges = new List<LivingHinge>();
            for (int k = 0; k < layout.Bands.Count; k++)
            {
                var band = layout.Bands[k];
                var a = bodies[band.A];
                var b = bodies[band.B];
                var anchor = place + q.Rotate(band.Pivot);
                var axis = q.Rotate(band.Axis);
                var joint = Scene.AddJoint(JointKind.Hinge, a, b, anchor, axis, o.Id + ":bölge" + (k + 1));
                joint.HardPoint = true;   // the band's material: it bends, it does not open
                joint.CollideConnected = true;   // the pieces meet when it folds far enough
                var mat = string.IsNullOrWhiteSpace(band.Region.Material) ? MaterialOf(o).Structure() : StructuralMaterial.For(band.Region.Material);
                var hinge = new LivingHinge(joint, double.NaN, band.Thickness, band.Length, band.Width, mat);   // not at a cut along an axis: at_m null
                joint.SpringStiffness = hinge.Stiffness;

                // the band's own damping at the pieces' swing about it (each piece's inertia about the fold line)
                double Swing(SceneBody body)
                {
                    if (body.IsStatic || body.Mass <= 0) return double.PositiveInfinity;
                    var r = body.Position - anchor;
                    var off = r - axis * r.Dot(axis);
                    return axis.Dot(body.InverseInertiaWorld().Inverse() * axis) + body.Mass * off.LengthSquared;
                }

                double omega = Math.Sqrt(hinge.Stiffness * (1 / Swing(a) + 1 / Swing(b)));
                double zeta = Math.Max(0, Math.Min(1, band.Region.Damping));
                joint.SpringDamping = omega > 0 ? 2 * zeta * hinge.Stiffness / omega : 0;
                if (omega > 0) NoteFlexOmega(it, omega, 2e-5);
                it.Hinges.Add(hinge);
            }
        }

        /// <summary>[mesh-bolge] How a model is split by its flexible regions; null when it is one rigid body.</summary>
        public MeshRegionLayout? RegionLayoutOf(string objectId) => _items.TryGetValue(objectId, out var it) ? it.RegionLayout : null;

        /// <summary>
        /// [mesh-bolge] How a model splits by its flexible regions, from its own mesh (without a run: for the recorder, the
        /// API and an experiment's checks); null when it has none or they do not split it.
        /// </summary>
        public static MeshRegionLayout? SplitByRegions(WorldObject o)
        {
            if (!HasFlexRegions(o) || o.Mesh == null) return null;
            try
            {
                var layout = RegionLayout(o, MeshModel.FromEmbedded(o.Mesh));
                return layout.Bands.Count > 0 && layout.Pieces.Count >= 2 ? layout : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>[mesh-bolge] Each piece of a split model in the model's own frame now (as <see cref="PoseOf"/> carries it), for a replay.</summary>
        public (Vec3 Position, Quat Orientation)[]? RegionPiecesLocal(string objectId)
        {
            if (RegionPosesOf(objectId) is not { } poses || PoseOf(objectId) is not { } pose) return null;
            var back = pose.Orientation.Conjugate;
            return poses.Select(x => (back.Rotate(x.Position - pose.Position), back * x.Orientation)).ToArray();
        }

        /// <summary>
        /// [mesh-bolge] Where each piece of a split model is now, as the pose its triangles (in the model's frame) are drawn
        /// with, in the layout's order; null when the model is not split.
        /// </summary>
        public (Vec3 Position, Quat Orientation)[]? RegionPosesOf(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Pieces == null) return null;
            return it.Pieces.Select(b => (b.Position - b.Orientation.Rotate(b.ModelOffset), b.Orientation)).ToArray();
        }
    }
}
