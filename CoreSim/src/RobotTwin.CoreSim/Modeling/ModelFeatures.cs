using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>[history] What a feature does to the part it belongs to.</summary>
    public enum FeatureKind
    {
        /// <summary>Takes the tool body's volume away (SolidWorks' cut).</summary>
        Cut,

        /// <summary>Adds the tool body's volume (a boss, merged).</summary>
        Join,

        /// <summary>Keeps only what the part and the tool body share.</summary>
        Intersect,

        /// <summary>A hole of the hole wizard's kind, drilled at a point along a direction.</summary>
        Hole,

        /// <summary>
        /// [rib] SolidWorks' rib: a wall of a thickness standing on a line in a plane through the part, filled from the
        /// line to the part (a gusset in a bracket's corner).
        /// </summary>
        Rib,

        /// <summary>
        /// [d10-6] A fillet (several segments) or a chamfer (one) on chosen edges: the edges are kept as their two ends in the
        /// part's frame and found again on the part as the features before it leave it, so the width and the segments stay
        /// editable and the part is rebuilt (Modeling/MeshCut.Bevel does the cut).
        /// </summary>
        Bevel,

        /// <summary>
        /// [api-cad] Earlier features made again along a line, round an axis or beyond a plane (Modeling/FeaturePattern.cs): the
        /// copies follow their originals whenever those change.
        /// </summary>
        Pattern
    }

    /// <summary>
    /// [history] One step of a part's feature history: a tool body (a primitive with its parameters, or a mesh) placed in
    /// the part's own frame and cut from, joined to or intersected with it, or a hole wizard hole. It stays editable: its
    /// size and place can change, it can be suppressed, moved up or down the list, or deleted, and the part is rebuilt.
    /// </summary>
    public sealed class ModelFeature
    {
        public string Name { get; set; } = "";

        /// <summary>[api-cad] A name that stays with the feature wherever it stands in the history (a pattern's sources); null until one is needed.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Id { get; set; }

        public FeatureKind Kind { get; set; }

        /// <summary>[api-cad] What a <see cref="FeatureKind.Pattern"/> makes again, and where.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public FeaturePattern? Pattern { get; set; }

        /// <summary>
        /// [api-cad] The tool stands on the face it works on: its placement is a point of that face with Z running on into the part
        /// (a cut) or out of it (a join), and the tool's own height is how far it goes. False: the placement is the tool's middle.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool OnFace { get; set; }

        /// <summary>[api-cad] A cut from its face right through the part, however thick that is when the part is rebuilt.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Through { get; set; }

        /// <summary>[api-cad] Measures given by a formula of the model's parameters (Modeling/FeatureDimensions.cs: name → formula); null when none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, string>? Expressions { get; set; }

        /// <summary>Left out of the part while set (SolidWorks' Suppress).</summary>
        public bool Suppressed { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public PrimitiveSpec? Primitive { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public MeshData? Mesh { get; set; }

        /// <summary>The tool's (or the hole's) placement in the part's frame: M00 … M22 then the translation, row by row.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Matrix { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DrillSpec? Drill { get; set; }

        /// <summary>[rib] The rib's line and plane in the part's frame: start x, y, z, end x, y, z, the plane's normal x, y, z.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Rib { get; set; }

        /// <summary>[d10-6] A bevel's edges: each edge's two ends x, y, z, x, y, z in the part's frame.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Edges { get; set; }

        /// <summary>
        /// [basliksiz-uretim] A bevel's edges as a rule instead ("vertical": the part's sharp edges along its z; "all": all of
        /// its sharp edges), found again on the part as it is every time it is rebuilt, so a part made larger keeps its fillets.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? EdgeRule { get; set; }

        /// <summary>[d10-6] A bevel's set-back from each edge on both faces (mm) and its segments (1: a chamfer, more: a fillet).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Width { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Segments { get; set; }

        /// <summary>[rib] The rib's thickness (mm), half each side of its plane.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Thickness { get; set; }

        /// <summary>
        /// [islem-yuz] What the feature keeps its place from when the part changes size (Modeling/FeatureStands.cs); null until the part
        /// first does. It says nothing of the part's shape.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<StandRef>? Stand { get; set; }

        [JsonIgnore]
        public Affine Placement
        {
            get => Matrix is { Length: 12 } m ? new Affine(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11]) : Affine.Identity;
            set => Matrix = new[] { value.M00, value.M01, value.M02, value.M10, value.M11, value.M12, value.M20, value.M21, value.M22, value.Tx, value.Ty, value.Tz };
        }

        public ModelFeature Clone() => new ModelFeature
        {
            Name = Name,
            Id = Id,
            Kind = Kind,
            Pattern = Pattern?.Clone(),
            OnFace = OnFace,
            Through = Through,
            Expressions = Expressions == null ? null : new Dictionary<string, string>(Expressions, StringComparer.Ordinal),
            Suppressed = Suppressed,
            Primitive = Primitive?.Clone(),
            Mesh = Mesh == null ? null : new MeshData { VertexCount = Mesh.VertexCount, FaceCount = Mesh.FaceCount, Positions = Mesh.Positions, Faces = Mesh.Faces },
            Matrix = (double[]?)Matrix?.Clone(),
            Drill = Drill == null ? null : new DrillSpec { Type = Drill.Type, Size = Drill.Size, Fit = Drill.Fit, Depth = Drill.Depth },
            Rib = (double[]?)Rib?.Clone(),
            Thickness = Thickness,
            Edges = (double[]?)Edges?.Clone(),
            EdgeRule = EdgeRule,
            Width = Width,
            Segments = Segments,
            Stand = Stand?.ConvertAll(r => r.Clone())
        };
    }

    /// <summary>
    /// [history] SolidWorks' editable feature history for a part: its base (a primitive with its parameters, or a mesh)
    /// and the features after it, applied in order every time the part is rebuilt. A boolean or a hole made in the
    /// modeller becomes a feature instead of being baked into a mesh, so its tool keeps its parameters.
    /// </summary>
    public static partial class ModelFeatures
    {
        /// <summary>The part with its features applied in order (the suppressed ones left out).</summary>
        public static PolyMesh Apply(PolyMesh mesh, IReadOnlyList<ModelFeature> features) => Apply(mesh, features, null);

        /// <summary>
        /// [d10-7] As <see cref="Apply(PolyMesh, IReadOnlyList{ModelFeature})"/>, and for each feature why it did nothing or
        /// failed (null where it did its work): an empty tool, a cut or a hole that misses the part, a join that leaves it as it
        /// was, a cut that takes all of it, an operation that failed (the part is kept as it was before that feature).
        /// </summary>
        public static PolyMesh Apply(PolyMesh mesh, IReadOnlyList<ModelFeature> features, IList<Told?>? notes)
        {
            foreach (var f in features)
            {
                Told? note = null;
                if (f.Suppressed)
                {
                    notes?.Add(null);
                    continue;
                }

                var before = mesh;
                try
                {
                    mesh = f.Kind == FeatureKind.Pattern ? MakePattern(mesh, f, features, out note) : ApplyOne(mesh, f, out note);
                    if (note == null && notes != null) note = Effect(before, mesh, f) ?? Enclosed(before, f);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IndexOutOfRangeException)
                {
                    mesh = before;
                    note = Told.Of(ex).Under(Failed, "Could not be applied: ");
                }

                notes?.Add(note);
            }

            return mesh;
        }

        private const string Failed = "Uygulanamadı: ";

        /// <summary>Whether a feature's note says it failed, rather than that it did nothing.</summary>
        public static bool SaysFailed(Told? note) => note is { } n && n.Turkish.StartsWith(Failed, StringComparison.Ordinal);

        /// <summary>One feature that works on the part itself (every kind but a pattern).</summary>
        private static PolyMesh ApplyOne(PolyMesh mesh, ModelFeature f, out Told? note)
        {
            note = null;
            if (f.Kind == FeatureKind.Hole)
            {
                mesh = Csg.Apply(mesh, HoleTools(mesh, f), BooleanOp.Difference);
            }
            else if (f.Kind == FeatureKind.Rib)
            {
                mesh = AddRib(mesh, f);
            }
            else if (f.Kind == FeatureKind.Bevel)
            {
                // [basliksiz-uretim] a cut before it leaves the part's corners as separate vertices: one for each, so the bevel reaches every face at its ends
                var cut = mesh.Clone();
                var wb = cut.Bounds;
                cut.Weld(Math.Max(1e-9, 1e-9 * (wb.Max - wb.Min).Length));
                var edges = f.EdgeRule != null ? SharpEdges(cut, f.EdgeRule) : FindEdges(cut, f.Edges);
                if (edges.Count == 0) note = new Told("Kenar bulunamadı: önceki bir adım onu değiştirmiş.", "Edge not found: a step before it changed it.");
                else
                {
                    MeshCut.Bevel(cut, edges, f.Width, Math.Max(1, f.Segments));
                    mesh = cut;
                }
            }
            else
            {
                var tool = ToolMesh(f, mesh);
                if (tool.IsEmpty)
                {
                    note = new Told("Araç boş: parçaya bir şey yapmıyor.", "The tool is empty: it does nothing to the part.");
                }
                else
                {
                    var op = f.Kind == FeatureKind.Join ? BooleanOp.Union : f.Kind == FeatureKind.Intersect ? BooleanOp.Intersection : BooleanOp.Difference;
                    mesh = Csg.Apply(mesh, tool, op);
                }
            }

            return mesh;
        }

        /// <summary>
        /// [basliksiz-uretim] A part's sharp edges (its faces either side meeting at more than 30°, or an open border): all
        /// of them, or ("vertical") those along its z.
        /// </summary>
        public static List<(int A, int B)> SharpEdges(PolyMesh mesh, string rule = "all")
        {
            var list = new List<(int A, int B)>();
            foreach (var kv in mesh.EdgeFaces())
            {
                if (kv.Value.Count == 2 && mesh.FaceNormal(kv.Value[0]).Dot(mesh.FaceNormal(kv.Value[1])) > Math.Cos(30 * Math.PI / 180)) continue;
                var e = PolyMesh.EdgeOf(kv.Key);
                if (rule == "vertical" && Math.Abs((mesh.Vertices[e.B] - mesh.Vertices[e.A]).Normalized().Z) < 0.9998) continue;
                list.Add(e);
            }

            return list;
        }

        /// <summary>
        /// [basliksiz-uretim] The rule <paramref name="edges"/> are, when they are exactly one: all of the part's sharp edges along
        /// its z ("vertical") or all of its sharp edges ("all"); null for any other set. A bevel on them is kept as the rule
        /// (<see cref="ModelFeature.EdgeRule"/>), so it is found again when the part changes.
        /// </summary>
        public static string? RuleOf(PolyMesh evaluated, IReadOnlyCollection<(int A, int B)> edges)
        {
            static (int, int) Key((int A, int B) e) => e.A < e.B ? (e.A, e.B) : (e.B, e.A);
            var mine = new HashSet<(int, int)>(edges.Select(Key));
            foreach (var rule in new[] { "vertical", "all" })
            {
                var sharp = SharpEdges(evaluated, rule);
                if (sharp.Count == mine.Count && sharp.All(e => mine.Contains(Key(e)))) return rule;
            }

            return null;
        }

        /// <summary>
        /// [basliksiz-uretim] The vertices that only lie along straight edges (in every face that has them, in line with
        /// their neighbours) taken out of the faces round the given vertices: a boolean's split points on an edge, which a
        /// bevel's set-back would run past. The part's shape does not change.
        /// </summary>
        public static int DropStraightVertices(PolyMesh m, IEnumerable<int> around)
        {
            var near = new HashSet<int>(around);
            var faces = Enumerable.Range(0, m.Faces.Count).Where(fi => m.Faces[fi].Any(near.Contains)).ToList();
            var candidates = new HashSet<int>(faces.SelectMany(fi => m.Faces[fi]).Where(v => !near.Contains(v)));
            if (candidates.Count == 0) return 0;
            var b = m.Bounds;
            double tol = Math.Max(1e-9, 1e-9 * (b.Max - b.Min).Length);
            var users = new Dictionary<int, List<int>>();
            for (int fi = 0; fi < m.Faces.Count; fi++)
                foreach (int v in m.Faces[fi].Distinct())
                    if (candidates.Contains(v))
                    {
                        if (!users.TryGetValue(v, out var l)) users[v] = l = new List<int>();
                        l.Add(fi);
                    }

            bool Straight(int[] f, int k)
            {
                Vec3 a = m.Vertices[f[(k - 1 + f.Length) % f.Length]], x = m.Vertices[f[k]], c = m.Vertices[f[(k + 1) % f.Length]];
                var ac = c - a;
                double l2 = ac.LengthSquared;
                if (l2 <= 0) return false;
                double t = (x - a).Dot(ac) / l2;
                return t > 0 && t < 1 && (a + ac * t - x).Length < tol;
            }

            int dropped = 0;
            foreach (var kv in users)
            {
                int v = kv.Key;
                bool all = kv.Value.All(fi =>
                {
                    var f = m.Faces[fi];
                    int count = f.Count(x => x == v);
                    return count == 1 && f.Length > 3 && Straight(f, Array.IndexOf(f, v));
                });
                if (!all) continue;
                foreach (int fi in kv.Value) m.Faces[fi] = m.Faces[fi].Where(x => x != v).ToArray();
                dropped++;
            }

            return dropped;
        }

        /// <summary>
        /// [d10-6] The part's edges lying along the stored edges: an edge whose two ends are on a stored edge's line (within a
        /// thousandth of a millimetre, or a millionth of the part's size) and which overlaps it, so an edge a feature before
        /// split in two is found in both pieces, and one the part's new size made longer is found whole.
        /// </summary>
        public static List<(int A, int B)> FindEdges(PolyMesh mesh, double[]? stored)
        {
            var found = new List<(int, int)>();
            if (stored == null || stored.Length < 6 || mesh.IsEmpty) return found;
            var b = mesh.Bounds;
            double tol = Math.Max(1e-3, 1e-6 * (b.Max - b.Min).Length);
            var refs = new List<(Vec3 P, Vec3 Q)>();
            for (int i = 0; i + 5 < stored.Length; i += 6)
                refs.Add((new Vec3(stored[i], stored[i + 1], stored[i + 2]), new Vec3(stored[i + 3], stored[i + 4], stored[i + 5])));
            // a point's place along a stored edge (0 at its first end, its length at the other) and its distance from the line
            static (double Along, double Off) OnLine(Vec3 x, Vec3 p, Vec3 q)
            {
                var d = q - p;
                double l = d.Length;
                if (l < 1e-12) return (0, (x - p).Length);
                var u = d * (1 / l);
                double t = (x - p).Dot(u);
                return (t, (x - (p + u * t)).Length);
            }

            foreach (var (a, c) in mesh.Edges())
            {
                var pa = mesh.Vertices[a];
                var pc = mesh.Vertices[c];
                if ((pa - pc).Length < tol) continue;
                foreach (var (p, q) in refs)
                {
                    var (ta, da) = OnLine(pa, p, q);
                    var (tc, dc) = OnLine(pc, p, q);
                    double len = (q - p).Length;
                    if (da <= tol && dc <= tol && Math.Max(ta, tc) > tol && Math.Min(ta, tc) < len - tol)
                    {
                        found.Add((a, c));
                        break;
                    }
                }
            }

            return found;
        }

        /// <summary>[d10-6] A bevel on a part's edges as a feature of its history (the part keeps its primitive and its features).</summary>
        public static ModelFeature AddBevel(ModelObject o, PolyMesh evaluated, IEnumerable<(int A, int B)> edges, double width, int segments)
        {
            var ends = new List<double>();
            foreach (var (a, c) in edges)
            {
                var p = evaluated.Vertices[a];
                var q = evaluated.Vertices[c];
                ends.AddRange(new[] { p.X, p.Y, p.Z, q.X, q.Y, q.Z });
            }

            segments = Math.Max(1, segments);
            var f = new ModelFeature
            {
                Kind = FeatureKind.Bevel, Edges = ends.ToArray(), Width = width, Segments = segments,
                Name = NewNames.Of(BevelName(width, segments, ends.Count / 6))
            };
            Put(o, f);
            o.Invalidate();
            return f;
        }

        /// <summary>A drilled hole's name in the history: "Delik: M3 geçiş deliği · Ø3,4 · boydan boya".</summary>
        public static string HoleName(DrillSpec spec) => NewNames.Of("Delik") + ": " + NewNames.Of(HoleWizard.Describe(spec));

        /// <summary>[adsiz-adlar] A drilled hole's size, kind or depth changed: a name the program made up goes with it, one somebody gave stays.</summary>
        public static void ChangeHole(ModelFeature f, Action<DrillSpec> change)
        {
            if (!(f.Drill is { } drill)) return;
            var named = NewNames.Following(f.Name, () => HoleName(drill));
            change(drill);
            f.Name = named();
        }

        /// <summary>[d10-6] A bevel's name in the history: "Yuvarlatma 2 mm · 4 kenar" or "Pah 1 mm · 1 kenar".</summary>
        public static string BevelName(double width, int segments, int edges) =>
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1:0.###} mm · {2} kenar", segments > 1 ? "Yuvarlatma" : "Pah", width, edges);

        /// <summary>[d10-7] Why a feature that ran left no mark: the part's volume and faces as they were, or nothing left.</summary>
        private static Told? Effect(PolyMesh before, PolyMesh after, ModelFeature f)
        {
            if (after.IsEmpty && !before.IsEmpty) return f.Kind == FeatureKind.Intersect ? new Told("Kesişim boş: araç parçayla örtüşmüyor.", "The intersection is empty: the tool does not overlap the part.")
                : new Told("Parçanın hepsini kaldırıyor: geriye bir şey kalmadı.", "It removes the whole part: nothing is left.");
            double v0 = Math.Abs(before.Volume()), v1 = Math.Abs(after.Volume());
            bool same = Math.Abs(v1 - v0) <= Math.Max(1e-6, v0 * 1e-7) && after.Faces.Count == before.Faces.Count;
            if (!same) return null;
            return f.Kind switch
            {
                FeatureKind.Hole => new Told("Etkisiz: delik parçaya değmiyor.", "No effect: the hole does not touch the part."),
                FeatureKind.Rib => new Told("Etkisiz: nervür parçaya değmiyor.", "No effect: the rib does not touch the part."),
                FeatureKind.Pattern => new Told("Etkisiz: kopyalar parçaya değmiyor.", "No effect: the copies do not touch the part."),
                FeatureKind.Join => new Told("Etkisiz: araç parçanın içinde kalıyor.", "No effect: the tool stays inside the part."),
                FeatureKind.Intersect => new Told("Etkisiz: parça aracın içinde kalıyor.", "No effect: the part stays inside the tool."),
                _ => new Told("Etkisiz: araç parçaya değmiyor.", "No effect: the tool does not touch the part.")
            };
        }

        /// <summary>A tool body where it sits in the part's frame; one that goes right through is as long as <paramref name="part"/> is deep there.</summary>
        public static PolyMesh ToolMesh(ModelFeature f, PolyMesh? part = null)
        {
            if (f.OnFace && f.Primitive != null) return FaceTool(f, part).Transform(f.Placement);   // [api-cad]
            var m = f.Primitive != null ? PrimitiveBuilder.Build(f.Primitive).Clone() : f.Mesh?.ToPolyMesh() ?? new PolyMesh();
            return m.Transform(f.Placement);
        }

        /// <summary>The measure a tool is drawn out along: its height.</summary>
        internal static string? HeightKey(PrimitiveSpec s) => s.Kind switch
        {
            PrimitiveKind.Box or PrimitiveKind.Wedge => "z",
            PrimitiveKind.Cylinder or PrimitiveKind.Cone or PrimitiveKind.Tube or PrimitiveKind.Extrude or PrimitiveKind.Loft => "h",
            PrimitiveKind.Plate => "t",
            PrimitiveKind.Part => PrimitiveSchema.For(s).Any(p => p.Key == "l") ? "l" : null,
            _ => null
        };

        /// <summary>
        /// [api-cad] A tool standing on a face, in the feature's frame: from the face (z = 0) on by its height. A cut begins a
        /// millimetre above the face, so no face of it lies on the part's; a through one ends past the far side.
        /// </summary>
        private static PolyMesh FaceTool(ModelFeature f, PolyMesh? part)
        {
            var spec = f.Primitive!.Clone();
            string? key = HeightKey(spec);
            double above = f.Kind == FeatureKind.Cut ? 1 : 0;
            if (key != null)
            {
                double deep = spec.Get(key);
                if (f.Through && part != null && !part.IsEmpty)
                {
                    var from = f.Placement.Apply(Vec3.Zero);
                    var along = f.Placement.ApplyVector(Vec3.UnitZ).Normalized();
                    deep = Math.Max(1, part.Vertices.Max(v => (v - from).Dot(along)) + 1);
                }

                spec.Set(key, deep + above);
            }

            var m = PrimitiveBuilder.Build(spec).Clone();
            return m.Translate(new Vec3(0, 0, -m.Bounds.Min.Z - above));
        }

        private static List<PolyMesh> HoleTools(PolyMesh mesh, ModelFeature f)
        {
            if (f.Drill == null) return new List<PolyMesh>();
            var frame = f.Placement;
            var point = frame.Apply(Vec3.Zero);
            var n = frame.ApplyVector(Vec3.UnitZ).Normalized();
            double through = mesh.Vertices.Select(v => (point - v).Dot(n)).DefaultIfEmpty(0).Max() + 1;
            return HoleWizard.Tools(f.Drill, through).ConvertAll(tool => tool.Transform(frame));
        }

        /// <summary>[desen-tek] What a hole or a cut takes away from the part.</summary>
        private static IEnumerable<PolyMesh> CutTools(PolyMesh mesh, ModelFeature f) =>
            f.Kind == FeatureKind.Hole ? HoleTools(mesh, f) : new[] { ToolMesh(f, mesh) }.Where(t => !t.IsEmpty);

        /// <summary>
        /// [rib] The rib: a slab of its thickness on its plane, from its line (run on past its ends) towards the side of
        /// the part that is nearer it, out to the part's bounds (kept a hair inside, so no face of it lies on one of the
        /// part's), joined to the part. In a bracket's corner it fills the triangle between the line and the walls. [kaburga-ucu] What
        /// the part itself parts from the line (the far side of a boss the line runs into) stays empty.
        /// </summary>
        private static PolyMesh AddRib(PolyMesh mesh, ModelFeature f)
        {
            if (f.Rib is not { Length: 9 } r || f.Thickness <= 0 || mesh.IsEmpty) return mesh;
            var a = new Vec3(r[0], r[1], r[2]);
            var b = new Vec3(r[3], r[4], r[5]);
            var n = new Vec3(r[6], r[7], r[8]).Normalized();
            var d = b - a;
            if (d.Length < 1e-9 || n.Length < 0.5) return mesh;
            d = d.Normalized();
            var across = n.Cross(d).Normalized();   // in the plane, square to the line
            var mid = Looks(a, b).OrderBy(p => (p - (a + b) * 0.5).Length).Prepend((a + b) * 0.5).Where(p => !Holds(mesh, p)).DefaultIfEmpty((a + b) * 0.5).First();   // [kaburga-ucu] where it is out of the part
            double toPlus = Hit(mesh, mid, across), toMinus = Hit(mesh, mid, across * -1);
            var side = toMinus < toPlus ? across * -1 : across;   // towards the part
            var bounds = mesh.Bounds;
            double reach = (bounds.Max - bounds.Min).Length * 2 + (b - a).Length;
            var p0 = a - d * reach;
            var p1 = b + d * reach;
            var p2 = p1 + side * reach;
            var p3 = p0 + side * reach;
            var half = n * (f.Thickness / 2);
            var slab = new PolyMesh();
            var lo = new[] { p0 - half, p1 - half, p2 - half, p3 - half }.Select(slab.AddVertex).ToArray();
            var hi = new[] { p0 + half, p1 + half, p2 + half, p3 + half }.Select(slab.AddVertex).ToArray();
            slab.AddFace(lo[3], lo[2], lo[1], lo[0]);
            slab.AddFace(hi[0], hi[1], hi[2], hi[3]);
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                slab.AddFace(lo[i], lo[j], hi[j], hi[i]);
            }

            if (slab.Volume() < 0) slab.FlipAll();
            const double inside = 1e-3;
            var size = bounds.Max - bounds.Min;
            var box = PrimitiveBuilder.Box(Math.Max(size.X - 2 * inside, 1e-3), Math.Max(size.Y - 2 * inside, 1e-3), Math.Max(size.Z - 2 * inside, 1e-3))
                .Translate((bounds.Min + bounds.Max) * 0.5);
            var rib = Csg.Apply(slab, box, BooleanOp.Intersection);
            return rib.IsEmpty ? mesh : Csg.Apply(mesh, ByItsLine(rib, mesh, a, b, side), BooleanOp.Union);
        }

        /// <summary>Points along a line, clear of its ends.</summary>
        private static IEnumerable<Vec3> Looks(Vec3 a, Vec3 b) => Enumerable.Range(0, 16).Select(i => a + (b - a) * ((i + 0.5) / 16));

        /// <summary>[kaburga-ucu] Of the pieces a part cuts a rib into, those the rib's line runs along; the whole rib where that is all of them or none.</summary>
        private static PolyMesh ByItsLine(PolyMesh rib, PolyMesh part, Vec3 a, Vec3 b, Vec3 side)
        {
            var free = Csg.Apply(rib, part, BooleanOp.Difference);
            var root = Enumerable.Range(0, free.Vertices.Count).ToArray();
            int Of(int v)
            {
                while (root[v] != v) v = root[v] = root[root[v]];
                return v;
            }

            foreach (var f in free.Faces)
                for (int i = 1; i < f.Length; i++) root[Of(f[i])] = Of(f[0]);
            var pieces = new List<PolyMesh>();
            foreach (var faces in free.Faces.GroupBy(f => Of(f[0])))
            {
                var piece = new PolyMesh();
                var at = new Dictionary<int, int>();
                foreach (var f in faces) piece.AddFace(f.Select(v => at.TryGetValue(v, out int k) ? k : at[v] = piece.AddVertex(free.Vertices[v])).ToArray());
                pieces.Add(piece);
            }

            if (pieces.Count < 2) return rib;
            var under = side * ((b - a).Length * 1e-4);
            var kept = pieces.Where(p => Looks(a, b).Any(q => Holds(p, q + under))).ToList();
            if (kept.Count == 0 || kept.Count == pieces.Count) return rib;
            foreach (var p in kept.Skip(1)) kept[0].Append(p);
            return kept[0];
        }

        /// <summary>The distance along a ray to the first face of the mesh it meets (infinity when none).</summary>
        private static double Hit(PolyMesh m, Vec3 origin, Vec3 dir)
        {
            double best = double.PositiveInfinity;
            foreach (var face in m.Faces)
            {
                foreach (var (i, j, k) in MeshModel.FaceTriangles(face.Length, c => m.Vertices[face[c]]))   // [ag-dosya] within the face, hollow somewhere or not
                {
                    var v0 = m.Vertices[face[i]];
                    var e1 = m.Vertices[face[j]] - v0;
                    var e2 = m.Vertices[face[k]] - v0;
                    var pv = dir.Cross(e2);
                    double det = e1.Dot(pv);
                    if (Math.Abs(det) < 1e-12) continue;
                    var tv = origin - v0;
                    double u = tv.Dot(pv) / det;
                    if (u < 0 || u > 1) continue;
                    var qv = tv.Cross(e1);
                    double v = dir.Dot(qv) / det;
                    if (v < 0 || u + v > 1) continue;
                    double t = e2.Dot(qv) / det;
                    if (t > 1e-9 && t < best) best = t;
                }
            }

            return best;
        }

        /// <summary>
        /// [rib] A rib as a feature: its line from <paramref name="start"/> to <paramref name="end"/> in the plane square to
        /// <paramref name="normal"/> (all in the part's own frame), <paramref name="thickness"/> mm thick.
        /// </summary>
        public static ModelFeature AddRib(ModelObject target, Vec3 start, Vec3 end, Vec3 normal, double thickness)
        {
            var f = new ModelFeature
            {
                Name = NewNames.Of("Kaburga"),
                Kind = FeatureKind.Rib,
                Rib = new[] { start.X, start.Y, start.Z, end.X, end.Y, end.Z, normal.X, normal.Y, normal.Z },
                Thickness = thickness
            };
            Put(target, f);
            target.Invalidate();
            return f;
        }

        /// <summary>A short text that changes whenever anything that shapes the features does (the part's cache key).</summary>
        public static string Stamp(IReadOnlyList<ModelFeature> features)
        {
            var sb = new StringBuilder();
            foreach (var f in features)
            {
                sb.Append((int)f.Kind).Append(f.Suppressed ? 's' : 'a').Append(':');
                if (f.Primitive != null) sb.Append(f.Primitive.CacheKey());
                // [api-cad] every measure of the feature: a fillet's width changed by a formula rebuilds the part too
                if (f.OnFace || f.Through) sb.Append(f.OnFace ? 'f' : ' ').Append(f.Through ? 't' : ' ');
                if (f.Id != null) sb.Append('#').Append(f.Id);
                if (f.Pattern != null) sb.Append('p').Append(f.Pattern.Stamp());
                if (f.Kind == FeatureKind.Bevel)
                {
                    sb.Append('b').Append(f.Width.ToString("R", CultureInfo.InvariantCulture)).Append('/').Append(f.Segments).Append(f.EdgeRule);
                    if (f.Edges != null)
                        foreach (var v in f.Edges) sb.Append(',').Append(v.ToString("R", CultureInfo.InvariantCulture));
                }

                if (f.Mesh != null) sb.Append('m').Append(f.Mesh.VertexCount).Append(',').Append(f.Mesh.FaceCount).Append(',').Append(f.Mesh.Positions.Length);
                if (f.Drill != null) sb.Append('d').Append(f.Drill.Type).Append(f.Drill.Size).Append(f.Drill.Fit).Append(f.Drill.Depth.ToString("R", CultureInfo.InvariantCulture));
                if (f.Matrix != null)
                    foreach (var v in f.Matrix) sb.Append(',').Append(v.ToString("R", CultureInfo.InvariantCulture));
                if (f.Rib != null)
                {
                    sb.Append('r').Append(f.Thickness.ToString("R", CultureInfo.InvariantCulture));
                    foreach (var v in f.Rib) sb.Append(',').Append(v.ToString("R", CultureInfo.InvariantCulture));
                }
                sb.Append(';');
            }

            return sb.ToString();
        }

        private static string OpName(BooleanOp op) => op == BooleanOp.Union ? "Birleşim" : op == BooleanOp.Intersection ? "Kesişim" : "Fark";

        /// <summary>
        /// A boolean as features: each tool becomes one, placed in the target's frame (its primitive and parameters kept),
        /// and leaves the model. The target keeps its own parameters too.
        /// </summary>
        public static List<ModelFeature> AddBoolean(ModelDocument doc, ModelObject target, IEnumerable<ModelObject> tools, BooleanOp op)
        {
            var inverse = doc.WorldMatrix(target).Inverse();
            var made = new List<ModelFeature>();
            foreach (var t in tools.Where(t => t != target && !t.IsReference).ToList())
            {
                bool plain = t.Primitive != null && t.Features == null;
                var f = new ModelFeature
                {
                    Name = NewNames.Of(OpName(op)) + ": " + t.Name,
                    Kind = op == BooleanOp.Union ? FeatureKind.Join : op == BooleanOp.Intersection ? FeatureKind.Intersect : FeatureKind.Cut,
                    Primitive = plain ? t.Primitive!.Clone() : null,
                    Mesh = plain ? null : MeshData.From(t.LocalMesh()),
                    Placement = inverse * doc.WorldMatrix(t)
                };
                Put(target, f);
                made.Add(f);
                doc.Remove(t);
            }

            target.Invalidate();
            return made;
        }

        /// <summary>A hole wizard hole as a feature, at a point of the model along the surface's outward normal there.</summary>
        public static ModelFeature AddHole(ModelDocument doc, ModelObject target, Vec3 worldPoint, Vec3 worldNormal, DrillSpec spec)
        {
            var inverse = doc.WorldMatrix(target).Inverse();
            var f = new ModelFeature
            {
                Name = HoleName(spec),
                Kind = FeatureKind.Hole,
                Drill = new DrillSpec { Type = spec.Type, Size = spec.Size, Fit = spec.Fit, Depth = spec.Depth },
                Placement = HoleWizard.Frame(inverse.Apply(worldPoint), inverse.ApplyVector(worldNormal).Normalized())
            };
            Put(target, f);
            target.Invalidate();
            return f;
        }

        /// <summary>
        /// [cubuk-yeri] A new feature goes in where the part's history stands: at its end, or just before the rollback bar, which goes on
        /// past it, so what is added is seen at once and what waits still waits. (It went to the end, behind the bar: a hole drilled in a
        /// part rolled back was not there.) What is made of features that wait (<paramref name="after"/>) waits behind the last of them.
        /// </summary>
        internal static void Put(ModelObject o, ModelFeature f, IEnumerable<ModelFeature>? after = null)
        {
            int bar = o.AppliedFeatures.Count;
            var list = o.Features ??= new List<ModelFeature>();
            bool rolled = bar < list.Count;
            int at = Math.Max(bar, (after ?? Enumerable.Empty<ModelFeature>()).Select(s => list.IndexOf(s) + 1).DefaultIfEmpty(0).Max());
            list.Insert(at, f);
            RollTo(o, !rolled ? list.Count : at == bar ? bar + 1 : bar);
        }

        /// <summary>[cubuk-yeri] The history rolled back to its first <paramref name="applied"/> features, the rest kept and waiting; as many as there are, or more: none waits.</summary>
        public static void RollTo(ModelObject o, int applied)
        {
            o.RollbackAt = applied >= (o.Features?.Count ?? 0) ? (int?)null : Math.Max(0, applied);
            o.Invalidate();
        }

        /// <summary>Moves a feature one step up or down the history.</summary>
        public static bool Move(ModelObject o, int index, int by) => MoveTo(o, index, index + by);

        /// <summary>Moves a feature to another place in the history. Past the rollback bar it begins to wait, or no longer does; the others stay on their side of it.</summary>
        public static bool MoveTo(ModelObject o, int index, int to)
        {
            if (o.Features == null || index < 0 || index >= o.Features.Count || to < 0 || to >= o.Features.Count) return false;
            int bar = o.AppliedFeatures.Count;
            bool rolled = bar < o.Features.Count, was = index < bar;
            var f = o.Features[index];
            o.Features.RemoveAt(index);
            o.Features.Insert(to, f);
            int others = was ? bar - 1 : bar;
            RollTo(o, !rolled ? o.Features.Count : to < others || (was && to == others) ? others + 1 : others);
            return true;
        }

        public static void Remove(ModelObject o, int index)
        {
            if (o.Features == null || index < 0 || index >= o.Features.Count) return;
            int bar = o.AppliedFeatures.Count;
            bool rolled = bar < o.Features.Count;
            o.Features.RemoveAt(index);
            RollTo(o, !rolled ? o.Features.Count : index < bar ? bar - 1 : bar);
            if (o.Features.Count == 0) o.Features = null;
        }

        /// <summary>Gives back a feature's tool as a model object of its own where it is (SolidWorks has no such step; it undoes a boolean).</summary>
        public static ModelObject? Extract(ModelDocument doc, ModelObject o, int index)
        {
            if (o.Features == null || index < 0 || index >= o.Features.Count) return null;
            var f = o.Features[index];
            if (f.Kind is FeatureKind.Hole or FeatureKind.Rib or FeatureKind.Bevel or FeatureKind.Pattern) return null;   // no tool body to give back
            var t = new ModelObject { Name = f.Name.Contains(": ") ? f.Name.Substring(f.Name.IndexOf(": ", StringComparison.Ordinal) + 2) : f.Name };
            var place = f.Placement;
            if (f.Primitive != null)
            {
                t.Primitive = f.Primitive.Clone();
                if (f.OnFace) place *= Affine.Translate(new Vec3(0, 0, PrimitiveSchema.BottomOffset(t.Primitive)));   // [api-cad] back on its own middle
            }
            else t.SetMesh(f.Mesh?.ToPolyMesh() ?? new PolyMesh());

            doc.Add(t);
            ModelOps.SetWorldMatrix(doc, t, doc.WorldMatrix(o) * place);
            Remove(o, index);
            return t;
        }
    }
}
