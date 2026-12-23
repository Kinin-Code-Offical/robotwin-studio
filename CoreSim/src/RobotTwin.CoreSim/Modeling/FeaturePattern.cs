using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>[api-cad] How a pattern sets its copies out.</summary>
    public enum PatternKind
    {
        /// <summary>In a row, and in rows of rows with a second step.</summary>
        Linear,

        /// <summary>Round an axis.</summary>
        Circular,

        /// <summary>Beyond a plane, mirrored.</summary>
        Mirror
    }

    /// <summary>
    /// [api-cad] A pattern of a part's features: which ones it makes again (by their ids, so moving them in the history does not
    /// lose them) and where, in the part's own frame. The counts include the original.
    /// </summary>
    public sealed class FeaturePattern
    {
        public PatternKind Kind { get; set; }
        public List<string> Sources { get; set; } = new List<string>();
        public int Count { get; set; } = 2;

        /// <summary>A row's step from one to the next (mm: x, y, z).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Step { get; set; }

        /// <summary>The number of rows (1: one row) and the step from one to the next.</summary>
        public int Count2 { get; set; } = 1;

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Step2 { get; set; }

        /// <summary>A point of the axis and its direction, or of the mirror plane and its normal (x, y, z, x, y, z).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Axis { get; set; }

        /// <summary>The angle a circular pattern spreads over (degrees); 360 shares out the whole turn.</summary>
        public double Angle { get; set; } = 360;

        public FeaturePattern Clone()
        {
            var c = (FeaturePattern)MemberwiseClone();
            c.Sources = new List<string>(Sources);
            c.Step = (double[]?)Step?.Clone();
            c.Step2 = (double[]?)Step2?.Clone();
            c.Axis = (double[]?)Axis?.Clone();
            return c;
        }

        private static Vec3 At(double[]? v, int i = 0) => v != null && v.Length >= i + 3 ? new Vec3(v[i], v[i + 1], v[i + 2]) : Vec3.Zero;

        /// <summary>Where the copies go (the original's own place left out).</summary>
        public List<Affine> Places()
        {
            var list = new List<Affine>();
            switch (Kind)
            {
                case PatternKind.Mirror:
                    var normal = At(Axis, 3);
                    if (normal.Length > 1e-9) list.Add(Affine.Mirror(normal, At(Axis)));
                    break;
                case PatternKind.Circular:
                {
                    var axis = At(Axis, 3);
                    if (axis.Length < 1e-9) axis = Vec3.UnitZ;
                    double each = Count <= 1 ? 0 : Math.Abs(Angle) >= 359.999 ? 360.0 * Math.Sign(Angle) / Count : Angle / (Count - 1);
                    for (int i = 1; i < Count; i++)
                        list.Add(Affine.Translate(At(Axis)) * Affine.Rotate(axis.Normalized(), each * i) * Affine.Translate(-At(Axis)));
                    break;
                }

                default:
                    for (int j = 0; j < Math.Max(1, Count2); j++)
                        for (int i = 0; i < Math.Max(1, Count); i++)
                            if (i + j > 0) list.Add(Affine.Translate(At(Step) * i + At(Step2) * j));
                    break;
            }

            return list;
        }

        internal string Stamp()
        {
            static string N(double[]? v) => v == null ? "-" : string.Join(",", v.Select(x => x.ToString("R", CultureInfo.InvariantCulture)));
            return $"{(int)Kind}:{Count}:{Count2}:{Angle.ToString("R", CultureInfo.InvariantCulture)}:{N(Step)}:{N(Step2)}:{N(Axis)}:{string.Join(",", Sources)}";
        }

        /// <summary>Its name in the history: "Dairesel desen: 6 adet", "Doğrusal desen: 4 × 3", "Ayna".</summary>
        public string Describe() => Kind switch
        {
            PatternKind.Mirror => "Ayna",
            PatternKind.Circular => string.Format(CultureInfo.InvariantCulture, "Dairesel desen: {0} adet", Count),
            _ => Count2 > 1 ? string.Format(CultureInfo.InvariantCulture, "Doğrusal desen: {0} × {1}", Count, Count2) : string.Format(CultureInfo.InvariantCulture, "Doğrusal desen: {0} adet", Count)
        };
    }

    public static partial class ModelFeatures
    {
        /// <summary>The most copies one pattern makes.</summary>
        public const int MostCopies = 2000;

        /// <summary>The feature's id, given one if it has none.</summary>
        public static string IdOf(ModelObject o, ModelFeature f)
        {
            if (!string.IsNullOrEmpty(f.Id)) return f.Id!;
            var used = new HashSet<string>((o.Features ?? new List<ModelFeature>()).Select(x => x.Id ?? ""), StringComparer.Ordinal);
            int n = 1;
            while (used.Contains("F" + n)) n++;
            return f.Id = "F" + n;
        }

        /// <summary>A pattern added to the part's history after the features it makes again.</summary>
        public static ModelFeature AddPattern(ModelObject o, IEnumerable<ModelFeature> sources, FeaturePattern pattern)
        {
            pattern.Sources = sources.Select(f => IdOf(o, f)).Distinct().ToList();
            var made = new ModelFeature { Kind = FeatureKind.Pattern, Pattern = pattern, Name = pattern.Describe() };
            (o.Features ??= new List<ModelFeature>()).Add(made);
            IdOf(o, made);
            o.Invalidate();
            return made;
        }

        /// <summary>The features a pattern's copies are made of and where each goes: a pattern of a pattern takes what that one makes and what it makes it from.</summary>
        private static List<(ModelFeature Feature, Affine Place)> Expand(ModelFeature pattern, IReadOnlyList<ModelFeature> features, int depth)
        {
            var whole = new List<(ModelFeature Feature, Affine Place)>();
            if (depth > 8) throw new ToldException("desen kendini çoğaltıyor", "the pattern repeats itself");
            foreach (string id in pattern.Pattern!.Sources)
            {
                var f = features.FirstOrDefault(x => x.Id == id) ?? throw new ToldException("çoğaltılan özellik geçmişte yok", "the repeated feature is not in the history");
                if (f == pattern) throw new ToldException("desen kendini çoğaltıyor", "the pattern repeats itself");
                if (f.Suppressed) continue;
                if (f.Kind != FeatureKind.Pattern)
                {
                    whole.Add((f, Affine.Identity));
                    continue;
                }

                var inner = Expand(f, features, depth + 1);
                whole.AddRange(inner);
                foreach (var place in f.Pattern!.Places()) whole.AddRange(inner.Select(x => (x.Feature, place * x.Place)));
            }

            // a feature named twice (itself, and in a pattern that is named too) is made once at each place
            return whole.GroupBy(x => (x.Feature, Key(x.Place))).Select(g => g.First()).ToList();
        }

        private static (long, long, long, long, long, long) Key(Affine a)
        {
            static long R(double v) => (long)Math.Round(v * 1e6);
            return (R(a.Tx), R(a.Ty), R(a.Tz), R(a.M00 + 2 * a.M01 + 4 * a.M02), R(a.M10 + 2 * a.M11 + 4 * a.M12), R(a.M20 + 2 * a.M21 + 4 * a.M22));
        }

        private static PolyMesh MakePattern(PolyMesh mesh, ModelFeature f, IReadOnlyList<ModelFeature> features, out Told? note)
        {
            note = null;
            if (f.Pattern == null) return mesh;
            var sources = Expand(f, features, 0);
            if (sources.Count == 0)
            {
                note = new Told("Etkisiz: çoğaltılacak özellik bastırılmış.", "No effect: the feature to repeat is suppressed.");
                return mesh;
            }

            var places = f.Pattern.Places();
            if ((long)places.Count * sources.Count > MostCopies) throw new ToldException($"en çok {MostCopies} kopya", $"at most {MostCopies} copies");
            // copies that only take away are taken away together
            if (sources.TrueForAll(s => s.Item1.Kind is FeatureKind.Hole or FeatureKind.Cut))
            {
                var part = mesh;
                return Csg.Apply(mesh, places.SelectMany(place => sources.SelectMany(s => CutTools(part, Placed(s.Item1, place * s.Item2)))), BooleanOp.Difference);
            }

            foreach (var place in places)
                foreach (var (source, at) in sources)
                    mesh = ApplyOne(mesh, Placed(source, place * at), out _);
            return mesh;
        }

        /// <summary>A copy of a feature carried to another place of the part.</summary>
        internal static ModelFeature Placed(ModelFeature f, Affine place)
        {
            var c = f.Clone();
            if (f.EdgeRule != null) throw new ToldException("kuralla seçilen kenarlar çoğaltılmaz", "edges chosen by a rule are not repeated");
            if (f.Matrix != null || f.Primitive != null || f.Mesh != null || f.Drill != null)
            {
                var at = place * f.Placement;
                // a thread keeps its hand in a mirror, as the screw that goes into it does
                if (at.Determinant < 0 && IsThread(f)) at *= new Affine(-1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0);
                c.Placement = at;
            }

            if (f.Rib is { Length: 9 } r)
            {
                Vec3 a = place.Apply(new Vec3(r[0], r[1], r[2])), b = place.Apply(new Vec3(r[3], r[4], r[5])), n = place.ApplyVector(new Vec3(r[6], r[7], r[8]));
                c.Rib = new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, n.X, n.Y, n.Z };
            }

            if (f.Edges != null)
            {
                c.Edges = new double[f.Edges.Length];
                for (int i = 0; i + 2 < f.Edges.Length; i += 3)
                {
                    var p = place.Apply(new Vec3(f.Edges[i], f.Edges[i + 1], f.Edges[i + 2]));
                    (c.Edges[i], c.Edges[i + 1], c.Edges[i + 2]) = (p.X, p.Y, p.Z);
                }
            }

            return c;
        }

        /// <summary>
        /// A screw thread cut into the part from a point of its face along <paramref name="into"/> (both in the part's own frame): into
        /// a hole, with its core, or round a bar of its diameter. A pitch of 0 is the coarse one; a depth of 0 goes right through.
        /// </summary>
        public static ModelFeature AddThread(ModelObject o, Vec3 at, Vec3 into, double d, double pitch, double depth, bool external, double clearance = 0)
        {
            var tool = RobotParts.CreateSpec(external ? "thread-die" : "thread-tap");
            tool.Set("d", d);
            tool.Set("p", pitch);
            tool.Set("clr", clearance);
            if (depth > 0) tool.Set("l", depth);
            string name = "Diş: M" + d.ToString("0.##", CultureInfo.InvariantCulture);
            if (pitch > 0 && Math.Abs(pitch - RobotParts.CoarsePitch(d)) > 1e-9) name += " × " + pitch.ToString("0.###", CultureInfo.InvariantCulture);
            var f = new ModelFeature { Kind = FeatureKind.Cut, Primitive = tool, OnFace = true, Through = depth <= 0, Placement = HoleWizard.Frame(at, into), Name = name + (external ? " (dış)" : "") };
            (o.Features ??= new List<ModelFeature>()).Add(f);
            IdOf(o, f);
            o.Invalidate();
            return f;
        }

        /// <summary>Whether the feature cuts a screw thread (a tap or a die).</summary>
        public static bool IsThread(ModelFeature f) => f.Primitive?.Template is "thread-tap" or "thread-die";
    }
}
