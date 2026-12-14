using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [fem-rastgele] Random parts, materials, loads of every kind and fixtures through the strength solver, held to the rules every
    /// one of them keeps: what is put on is what was asked and the fixtures answer it, force and moment; answers add up and
    /// grow with their loads; the work of one set of loads over another's displacements is the other's over its own; a part
    /// turned, moved, scaled or with its faces in another order answers alike; the solvers agree; a finer mesh gives way
    /// more, towards a limit.
    /// </summary>
    public class RandomStrengthTests
    {
        private readonly ITestOutputHelper _out;

        public RandomStrengthTests(ITestOutputHelper output) => _out = output;

        /// <summary>A part with the groups of faces a load or a fixture goes on: its flats, and its round walls.</summary>
        private sealed class Part
        {
            public string Shape = "";
            public PolyMesh Mesh = new PolyMesh();
            public List<List<int>> Flats = new List<List<int>>();
            public List<List<int>> Holes = new List<List<int>>();
            public double Size, Thin;

            public bool Curved => Holes.Count > 0;
        }

        private static Part Make(Random rng)
        {
            bool round = rng.Next(2) == 0;   // half the parts in whole millimetres, as parts are drawn: their steps meet the grid's lines and middles
            double U(double a, double b) => a + (b - a) * rng.NextDouble() is var v && round && b > 2 ? Math.Max(1, Math.Round(v)) : v;
            var p = new Part();
            switch (rng.Next(6))
            {
                case 0:
                    p.Shape = "box";
                    (double a, double b, double c) = (U(10, 60), U(8, 30), U(4, 20));
                    p.Mesh = PrimitiveBuilder.Box(a, b, c);
                    p.Thin = Math.Min(a, Math.Min(b, c));
                    break;
                case 1:
                    p.Shape = "tube";
                    double ro = U(8, 25), ri = ro * U(0.4, 0.8);
                    p.Mesh = PrimitiveBuilder.Tube(ro, ri, U(8, 40), 32);
                    p.Thin = ro - ri;
                    break;
                case 2:
                case 3:
                    p.Shape = "plate";
                    double w = U(30, 80), d = U(20, 50), r = U(2.5, 5);
                    p.Thin = U(3, 8);
                    p.Mesh = PrimitiveBuilder.Plate(w, d, p.Thin, 0, 2 * r, r * U(2, 2.6), null, 48);
                    break;
                case 4:
                    p.Shape = "bracket";
                    double leg = U(20, 50), up = U(20, 50), t = U(4, 9), wide = U(10, 30);
                    var outline = new List<Vec2> { new Vec2(0, 0), new Vec2(leg, 0), new Vec2(leg, t), new Vec2(t, t), new Vec2(t, up), new Vec2(0, up) };
                    int start = rng.Next(6);   // an outline starts at any of its corners
                    p.Mesh = PrimitiveBuilder.Extrude(outline.Skip(start).Concat(outline.Take(start)).ToList(), new List<List<Vec2>>(), wide);
                    p.Thin = t;
                    break;
                default:
                    // as a file brings it in: triangles only, a block with a corner cut out of it
                    p.Shape = "imported";
                    double q = U(20, 50), s = U(15, 30), h = U(10, 25);
                    var cut = PrimitiveBuilder.Box(q, s, h).Translate(new Vec3(q * U(0.4, 0.6), s * U(0.4, 0.6), h * U(0.4, 0.6)));
                    p.Mesh = PolyMesh.FromMeshModel(Csg.Difference(PrimitiveBuilder.Box(q, s, h), cut).Triangulate());
                    p.Thin = 0.35 * Math.Min(q, Math.Min(s, h));
                    break;
            }

            var m = p.Mesh;
            double total = m.SurfaceArea();
            var taken = new HashSet<int>();
            if (p.Shape is "tube" or "plate")
            {
                // the small upright faces, put together wall by wall
                var small = Enumerable.Range(0, m.Faces.Count).Where(f => Math.Abs(m.FaceNormal(f).Z) < 0.5 && (p.Shape == "tube" || m.FaceCenter(f) is var at && Math.Abs(at.X) < m.Bounds.Max.X - 1e-6 && Math.Abs(at.Y) < m.Bounds.Max.Y - 1e-6)).ToList();
                while (small.Count > 0)
                {
                    var wall = new List<int> { small[0] };
                    var corners = new HashSet<int>(m.Faces[small[0]]);
                    small.RemoveAt(0);
                    for (bool more = true; more;)
                    {
                        more = false;
                        for (int i = small.Count - 1; i >= 0; i--)
                        {
                            if (!m.Faces[small[i]].Any(corners.Contains)) continue;
                            wall.Add(small[i]);
                            corners.UnionWith(m.Faces[small[i]]);
                            small.RemoveAt(i);
                            more = true;
                        }
                    }

                    if (RoundWall.Of(m, wall) == null) continue;
                    p.Holes.Add(wall);
                    taken.UnionWith(wall);
                }
            }

            foreach (int f in Enumerable.Range(0, m.Faces.Count).Where(f => !taken.Contains(f)))
            {
                var group = p.Flats.FirstOrDefault(g => m.FaceNormal(g[0]).Dot(m.FaceNormal(f)) > 0.99999 && Math.Abs((m.FaceCenter(g[0]) - m.FaceCenter(f)).Dot(m.FaceNormal(f))) < 1e-4);
                if (group == null) p.Flats.Add(new List<int> { f });
                else group.Add(f);
            }

            p.Flats.RemoveAll(g => g.Sum(f => m.FaceArea(f)) < 0.02 * total);
            p.Size = m.Bounds.Size.Length;
            return p;
        }

        private static readonly string[] Materials = { "ÇELİK", "ALÜMİNYUM", "PLA", "ABS", "BAKIR" };

        private static StudyLoad Load(Random rng, Part p, string kind, List<int>? away)
        {
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var m = p.Mesh;
            var dir = new Vec3(U(-1, 1), U(-1, 1), U(-1, 1)).Normalized();
            if (rng.Next(3) == 0) dir = new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }[rng.Next(3)] * (rng.Next(2) * 2 - 1);
            var flats = p.Flats.Where(g => g != away).ToList();
            var on = flats[rng.Next(flats.Count)];
            var l = new StudyLoad { Kind = kind, X = dir.X, Y = dir.Y, Z = dir.Z, Faces = on.ToList() };
            double newtons = Math.Pow(10, U(0, 3));
            var lo = m.Bounds.Min;
            var size = m.Bounds.Size;
            switch (kind)
            {
                case StudyLoad.Pressure:
                    l.Magnitude = Math.Pow(10, U(4, 6.5));
                    if (p.Holes.Count > 0 && rng.Next(2) == 0) l.Faces = p.Holes[rng.Next(p.Holes.Count)].ToList();
                    break;
                case StudyLoad.Torque:
                    l.Magnitude = newtons * 0.01;
                    break;
                case StudyLoad.Remote:
                    l.Magnitude = newtons;
                    l.At = new[] { lo.X + size.X * U(-1, 2), lo.Y + size.Y * U(-1, 2), lo.Z + size.Z * U(-1, 2) };
                    break;
                case StudyLoad.Point:
                    // a place inside one of the face's triangles
                    l.Magnitude = newtons;
                    var tri = m.Triangulate(out int[] owner);
                    int t = Enumerable.Range(0, owner.Length).Where(i => on.Contains(owner[i])).OrderByDescending(i => Area(tri.Triangle(i))).First();
                    var (a, b, c) = tri.Triangle(t);
                    var at = (a + b + c) / 3;
                    l.At = new[] { at.X, at.Y, at.Z };
                    l.Radius = 0.5 * p.Thin;
                    if (rng.Next(2) == 0) l.Faces = new List<int>();
                    break;
                case StudyLoad.Bearing:
                case StudyLoad.Bolt:
                    l.Magnitude = newtons;
                    l.Faces = p.Holes[rng.Next(p.Holes.Count)].ToList();
                    if (kind == StudyLoad.Bolt && p.Shape == "tube") l.Faces = p.Holes.OrderBy(w => RoundWall.Of(m, w)!.Value.Radius).First().ToList();
                    break;
                case StudyLoad.Acceleration:
                    l.Magnitude = U(1, 1000);
                    l.Faces = new List<int>();
                    break;
                case StudyLoad.Spin:
                    l.Magnitude = U(500, 20000);
                    l.Faces = new List<int>();
                    if (rng.Next(2) == 0) l.At = new[] { lo.X + size.X * U(0, 1), lo.Y + size.Y * U(0, 1), lo.Z + size.Z * U(0, 1) };
                    break;
                default:
                    l.Magnitude = newtons;
                    break;
            }

            return l;
        }

        private static double Area((Vec3 A, Vec3 B, Vec3 C) t) => (t.B - t.A).Cross(t.C - t.A).Length / 2;

        /// <summary>A part and a study of it: one to four loads, held by a fixed face, by rollers on three sides or on an elastic pad.</summary>
        private static (Part Part, PartStudy Study) Draw(int seed)
        {
            var rng = new Random(91000 + seed);
            var p = Make(rng);
            var m = p.Mesh;
            var study = new PartStudy { Material = Materials[rng.Next(Materials.Length)] };
            study.ElementSize = Math.Max(p.Thin / 2, Math.Pow(m.Volume() / 120, 1.0 / 3));   // a few hundred cells to the part
            var held = p.Flats[rng.Next(p.Flats.Count)];
            List<int>? Side(int axis) => p.Flats.FirstOrDefault(g => Math.Abs(Axis(m.FaceNormal(g[0]), axis)) > 0.999);
            int how = rng.Next(5);
            if (how == 0 && Enumerable.Range(0, 3).All(k => Side(k) != null))
                for (int k = 0; k < 3; k++) study.Fixtures.Add(new StudyFixture { Faces = Side(k)!.ToList(), X = k == 0, Y = k == 1, Z = k == 2 });
            else if (how == 1) study.Supports.Add(new StudySupport { Faces = held.ToList(), Stiffness = Math.Pow(10, -1 + 4 * rng.NextDouble()) });
            else study.Fixtures.Add(new StudyFixture { Faces = held.ToList() });
            var kinds = StudyLoad.Kinds.Where(k => p.Holes.Count > 0 || k != StudyLoad.Bearing && k != StudyLoad.Bolt).ToArray();
            int count = 1 + rng.Next(4);
            for (int k = 0; k < count; k++) study.Loads.Add(Load(rng, p, kinds[(k == 0 ? seed : rng.Next(kinds.Length)) % kinds.Length], held));
            study.Gravity = rng.Next(4) == 0;
            return (p, study);
        }

        /// <summary>A part's volume (m³), centroid (m) and second moments ∫ x xᵀ dV about its origin.</summary>
        private static (double V, Vec3 C, Mat3 Second) Solid(PolyMesh part)
        {
            double v = 0;
            var first = Vec3.Zero;
            var second = Mat3.Zero;
            var t = part.Triangulate();
            for (int i = 0; i < t.TriangleCount; i++)
            {
                var (a, b, c) = t.Triangle(i);
                (a, b, c) = (a * 0.001, b * 0.001, c * 0.001);
                double dv = a.Dot(b.Cross(c)) / 6;
                var s = a + b + c;
                v += dv;
                first += s * (dv / 4);
                second += (Mat3.Outer(a, a) + Mat3.Outer(b, b) + Mat3.Outer(c, c) + Mat3.Outer(s, s)) * (dv / 20);
            }

            return (v, first / v, second);
        }

        /// <summary>What a load asks for, worked out from the part alone: its total force, its moment about the part's origin and the size of its forces.</summary>
        private static (Vec3 F, Vec3 M, double Scale) Asked(PolyMesh part, StudyLoad l, double rho)
        {
            var dir = new Vec3(l.X, l.Y, l.Z).Normalized();

            // the faces as triangles, each with its signed area (a fan is right for a hollow outline too)
            IEnumerable<(Vec3 N, double A, Vec3 Middle)> Pieces()
            {
                foreach (int f in l.Faces)
                {
                    var pts = part.FacePoints(f);
                    var n = part.FaceNormal(f);
                    for (int k = 1; k + 1 < pts.Length; k++)
                        yield return (n, (pts[k] - pts[0]).Cross(pts[k + 1] - pts[0]).Dot(n) * 0.5e-6, (pts[0] + pts[k] + pts[k + 1]) * (0.001 / 3));
                }
            }

            var force = dir * l.Magnitude;
            switch (l.Kind)
            {
                case StudyLoad.Pressure:
                {
                    Vec3 f = Vec3.Zero, m = Vec3.Zero;
                    double size = 0;
                    foreach (var (n, a, at) in Pieces())
                    {
                        var one = n * (-l.Magnitude * a);
                        f += one;
                        m += at.Cross(one);
                        size += l.Magnitude * a;
                    }

                    return (f, m, size);
                }

                case StudyLoad.Torque: return (Vec3.Zero, force, l.Magnitude / (part.Bounds.Size.Length * 0.001));
                case StudyLoad.Bolt: return (Vec3.Zero, Vec3.Zero, l.Magnitude);
                case StudyLoad.Bearing: return (force, (RoundWall.Of(part, l.Faces)!.Value.Centre * 0.001).Cross(force), l.Magnitude);
                case StudyLoad.Remote:
                case StudyLoad.Point: return (force, (new Vec3(l.At![0], l.At[1], l.At[2]) * 0.001).Cross(force), l.Magnitude);
                case StudyLoad.Acceleration:
                {
                    var (v, c, _) = Solid(part);
                    var f = force * (rho * v);
                    return (f, c.Cross(f), f.Length);
                }

                case StudyLoad.Spin:
                {
                    var (v, c, s) = Solid(part);
                    var w = dir * (l.Magnitude * 2 * Math.PI / 60);
                    var at = l.At != null ? new Vec3(l.At[0], l.At[1], l.At[2]) * 0.001 : c;
                    // −ω × (ω × r) = A·r with A = ω²·1 − ω ωᵀ, r = x − p: F = ρ·A·∫r dV, M = ρ ∫ x × A·r dV
                    var a = Mat3.Identity * w.Dot(w) - Mat3.Outer(w, w);
                    var f = a * ((c - at) * (rho * v));
                    var m = Vec3.Zero;
                    Vec3[] e = { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ };
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                            m += e[i].Cross(a * e[j]) * (rho * (s[i, j] - v * Axis(c, i) * Axis(at, j)));
                    return (f, m, rho * v * w.Dot(w) * part.Bounds.Size.Length * 0.00025);
                }

                default:
                {
                    double sum = 0;
                    var middle = Vec3.Zero;
                    foreach (var (_, a, at) in Pieces())
                    {
                        sum += a;
                        middle += at * a;
                    }

                    return (force, (middle / sum).Cross(force), l.Magnitude);
                }
            }
        }

        private static double Axis(Vec3 v, int k) => k == 0 ? v.X : k == 1 ? v.Y : v.Z;

        private static double Dot(double[] a, double[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }

        private static double Far(double[] a, double[] b, double size = 0)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) s += (a[i] - b[i]) * (a[i] - b[i]);
            return Math.Sqrt(s) / Math.Max(1e-300, size > 0 ? size : Math.Sqrt(Math.Max(Dot(a, a), Dot(b, b))));
        }

        private static (Vec3 F, Vec3 M) Sum(IReadOnlyList<Vec3> nodes, double[] f)
        {
            Vec3 force = Vec3.Zero, moment = Vec3.Zero;
            for (int n = 0; n < nodes.Count; n++)
            {
                var v = new Vec3(f[3 * n], f[3 * n + 1], f[3 * n + 2]);
                force += v;
                moment += nodes[n].Cross(v);
            }

            return (force, moment);
        }

        private static FemLoadCase CaseOf(FemLoadCase all, IEnumerable<int> loads)
        {
            var lc = new FemLoadCase { InertiaRelief = false };
            foreach (int k in loads) lc.Include(all.Parts[k]);
            return lc;
        }

        /// <summary>The same study on the part turned or moved (<paramref name="put"/>, mm) after growing it <paramref name="scale"/> times, its loads so that its stresses stay.</summary>
        private static (PolyMesh Part, PartStudy Study) Put(PolyMesh part, PartStudy study, Affine put, double scale = 1)
        {
            var q = part.Transformed(put * Affine.Scale(scale));
            var s = study.Clone();
            s.ElementSize *= scale;
            foreach (var l in s.Loads)
            {
                var d = put.ApplyVector(new Vec3(l.X, l.Y, l.Z));
                (l.X, l.Y, l.Z) = (d.X, d.Y, d.Z);
                if (l.At != null)
                {
                    var at = put.Apply(new Vec3(l.At[0], l.At[1], l.At[2]) * scale);
                    l.At = new[] { at.X, at.Y, at.Z };
                }

                l.Radius *= scale;
                l.Magnitude *= l.Kind switch { StudyLoad.Pressure => 1, StudyLoad.Torque => scale * scale * scale, StudyLoad.Acceleration or StudyLoad.Spin => 1 / scale, _ => scale * scale };
            }

            foreach (var u in s.Supports) u.Stiffness /= scale;
            return (q, s);
        }

        /// <summary>Each rule's worst numbers and where they were.</summary>
        private sealed class Book
        {
            private readonly Dictionary<string, List<(double Value, string Where)>> _all = new Dictionary<string, List<(double, string)>>();

            public void Note(string rule, double value, string where)
            {
                if (double.IsNaN(value)) value = double.PositiveInfinity;
                if (!_all.TryGetValue(rule, out var list)) _all[rule] = list = new List<(double, string)>();
                list.Add((value, where));
            }

            /// <summary>The worst of the rules beginning so stays under a bound.</summary>
            public void Under(double bound, string rule)
            {
                foreach (var kv in _all.Where(k => k.Key.StartsWith(rule, StringComparison.Ordinal)))
                {
                    var (value, where) = kv.Value.OrderByDescending(v => v.Value).First();
                    Assert.True(value <= bound, $"{kv.Key}: {value:E1} over {bound:E0}, {where}");
                }
            }

            public IEnumerable<string> Lines(int top) => _all.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} [{k.Value.Count}]: " + string.Join(" | ", k.Value.OrderByDescending(v => v.Value).Take(top).Select(v => $"{v.Value:E1} {v.Where}")));
        }

        private static double Given(string name, double or) => double.TryParse(Environment.GetEnvironmentVariable(name), out double v) ? v : or;

        private static void Try(int seed, Book book)
        {
            var (p, study) = Draw(seed);
            var part = p.Mesh;
            string held = study.Supports.Count > 0 ? "pad" : study.Fixtures.Count > 1 ? "rollers" : "fixed", kind = p.Curved ? " (curved)" : " (flat)";
            string who = $"#{seed} {p.Shape} {held} {string.Join("+", study.Loads.Select(l => l.Kind))}{(study.Gravity ? "+g" : "")}";
            var check = PartStudyRunner.Check(part, study);
            if (!check.Ready)
            {
                book.Note("z not ready", 1, who + ": " + check.Errors[0]);
                return;
            }

            ElasticModel model;
            FemLoadCase loads;
            TetMesh mesh;
            try
            {
                (model, loads, mesh) = PartStudyRunner.PrepareWith(part, study, null, study.ElementSize * 0.001);
            }
            catch (InvalidOperationException e)
            {
                book.Note("z refused", 1, who + ": " + e.Message);
                return;
            }

            model.Tolerance = 1e-10;
            double size = p.Size * 0.001, rho = model.Material.Density;
            var nodes = mesh.Nodes;
            who += $" {nodes.Count}n";

            // 1. each load puts on what it asks for, and what holds the part lies on the faces chosen and covers them
            void PutOn(string how, PolyMesh on, PartStudy st, FemLoadCase lc, ElasticModel with, TetMesh net)
            {
                for (int k = 0; k < st.Loads.Count; k++)
                {
                    var (f, m, scale) = Asked(on, st.Loads[k], rho);
                    var (gf, gm) = Sum(net.Nodes, with.Loads(lc.Parts[k], out _, out _, out _));
                    book.Note($"1 asked force{kind}{how}", (gf - f).Length / scale, $"{who}: {st.Loads[k].Kind}");
                    book.Note($"1 asked moment{kind}{how}", (gm - m).Length / (scale * Math.Max(size, on.Bounds.Center.Length * 0.001)), $"{who}: {st.Loads[k].Kind}");
                }

                var surface = new StudySurface(on, net);
                foreach (var faces in st.Fixtures.Select(f => f.Faces).Concat(st.Supports.Select(u => u.Faces)))
                {
                    var tris = surface.Triangles(faces);
                    book.Note($"1 held off its face (elements){kind}{how}", surface.NodesOn(faces).Max(n => tris.Min(t => PartStudyRunner.TriangleDistance(net.Nodes[n], t.A, t.B, t.C))) / net.ElementSize, who);
                    double area = faces.Sum(f => on.FaceArea(f)) * 1e-6, got = surface.FacesOn(faces).Sum(s => (net.Nodes[s[1]] - net.Nodes[s[0]]).Cross(net.Nodes[s[2]] - net.Nodes[s[0]]).Length / 2);
                    book.Note($"1 held area{kind}{how}", Math.Abs(got / area - 1), who);
                }

                book.Note($"1 volume{kind}{how}", Math.Abs(with.Mass / rho / (on.Volume() * 1e-9) - 1), who);
            }

            PutOn("", part, study, loads, model, mesh);

            // 2. the fixtures answer the loads, force and moment, and every free node balances
            var force = model.Loads(loads, out _, out _, out double total);
            var sol = model.Solve(loads);
            var react = new double[force.Length];
            model.Stiffness!.Multiply(sol.Displacement, react);
            for (int i = 0; i < react.Length; i++) react[i] -= force[i];
            double free = 0;
            for (int i = 0; i < react.Length; i++)
                if (!model.Fixed[i]) free = Math.Max(free, Math.Abs(react[i]));
            book.Note("2 a free node out of balance", free / Math.Sqrt(Dot(force, force)), who);
            if (study.Supports.Count == 0)
            {
                var (rf, rm) = Sum(nodes, react);
                var (af, am) = Sum(nodes, force);
                book.Note("2 reactions' force", (rf + af).Length / total, who);
                book.Note("2 reactions' moment", (rm + am).Length / (total * size), who);
            }

            // 3. the loads' answers add up, and Betti: one's loads over the other's displacements
            if (study.Loads.Count > 1)
            {
                int half = study.Loads.Count / 2;
                var a = CaseOf(loads, Enumerable.Range(0, half));
                var b = CaseOf(loads, Enumerable.Range(half, study.Loads.Count - half));
                b.Gravity = loads.Gravity - a.Gravity;
                var sa = model.Solve(a);
                var sb = model.Solve(b);
                book.Note("3 superposed stress", Far(sol.Stress, sa.Stress.Zip(sb.Stress, (x, y) => x + y).ToArray(), Math.Sqrt(Dot(sa.Stress, sa.Stress) + Dot(sb.Stress, sb.Stress))), who);
                double[] fa = model.Loads(a, out _, out _, out _), fb = model.Loads(b, out _, out _, out _);
                double ab = Dot(fa, sb.Displacement), ba = Dot(fb, sa.Displacement);
                book.Note("3 Betti", Math.Abs(ab - ba) / Math.Sqrt(Math.Max(1e-300, Dot(fa, sa.Displacement) * Dot(fb, sb.Displacement))), who);
            }

            // 4. the solvers: conjugate gradients alone, with the multigrid, the factorization
            if (nodes.Count < 6000 || seed % 8 == 0)
            {
                var k = model.Stiffness!;
                var plain = new double[force.Length];
                var rep = ConjugateGradient.Solve(k, force, plain, model.Fixed, 1e-11, 0);
                book.Note("4 conjugate gradients' answer", rep.Converged ? Far(plain, sol.Displacement) : double.PositiveInfinity, $"{who} {rep}");
                var factor = SkylineCholesky.TryFactor(k, model.Fixed);
                if (factor == null) book.Note("z does not factor", 1, who);
                else
                {
                    var direct = new double[force.Length];
                    factor.Solve(force, direct);
                    book.Note("4 the factorization's answer", Far(plain, direct), who);
                }

                var grid = ElasticMultigrid.TryBuild(k, nodes, model.Fixed);
                if (grid == null) book.Note("z no multigrid", 1, who);
                else
                {
                    var multi = new double[force.Length];
                    rep = ConjugateGradient.Solve(k, force, multi, model.Fixed, 1e-11, 2000, default, grid);
                    book.Note("4 the multigrid's answer", rep.Converged ? Far(plain, multi) : double.PositiveInfinity, $"{who} {rep}");
                    book.Note("4 the multigrid's iterations", rep.Iterations, who);
                }
            }

            double work = Dot(force, sol.Displacement);
            if (work < 1e-9 * total * total / (model.Material.E * size)) return;   // pressed straight into what holds it: nothing moves, and nothing is left to compare but rounding

            // 5. the study moved, scaled, its axes exchanged, its faces in another order
            void Same(string rule, PolyMesh part2, PartStudy study2, double scale, bool alike = true)
            {
                try
                {
                    var (m2, l2, t2) = PartStudyRunner.PrepareWith(part2, study2, null, study2.ElementSize * 0.001);
                    m2.Tolerance = 1e-10;
                    var s2 = m2.Solve(l2);
                    double w2 = Dot(m2.Loads(l2, out _, out _, out _), s2.Displacement) / (scale * scale * scale);
                    book.Note(rule + ": work", Math.Abs(w2 / work - 1), who);
                    if (!alike)
                    {
                        PutOn(" askew", part2, study2, l2, m2, t2);
                        return;
                    }

                    book.Note(rule + ": mesh", t2.Nodes.Count == nodes.Count && t2.Elements.Count == mesh.Elements.Count ? 0 : 1, $"{who} {t2.Nodes.Count}n");
                    book.Note(rule + ": peak", Math.Abs(s2.MaxVonMises / sol.MaxVonMises - 1), who);
                }
                catch (InvalidOperationException e)
                {
                    book.Note("z refused: " + rule, 1, who + ": " + e.Message);
                }
            }

            var own = study.Clone();
            if (own.Gravity)
            {
                // the part's weight points down whatever the part does: here it goes with the part
                own.Gravity = false;
                own.Loads.Add(new StudyLoad { Kind = StudyLoad.Acceleration, Magnitude = 9.81, Z = -1 });
            }

            var (moved, movedStudy) = Put(part, own, Affine.Translate(new Vec3(130, -70, 1000)));
            Same("5 moved", moved, movedStudy, 1);
            foreach (double s in new[] { seed % 2 == 0 ? 0.1 : 50 })
            {
                var (big, bigStudy) = Put(part, own, Affine.Identity, s);
                Same($"5 scaled {s}", big, bigStudy, s);
            }

            var (swapped, swappedStudy) = Put(part, own, new Affine(0, 0, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0));   // x → y → z → x: the same grid, the same cells
            for (int i = 0; i < own.Fixtures.Count; i++)
                (swappedStudy.Fixtures[i].X, swappedStudy.Fixtures[i].Y, swappedStudy.Fixtures[i].Z) = (own.Fixtures[i].Z, own.Fixtures[i].X, own.Fixtures[i].Y);
            Same("5 axes exchanged", swapped, swappedStudy, 1);

            var order = Enumerable.Range(0, part.Faces.Count).OrderBy(f => (f * 7919 + 13) % 10007).ToArray();
            var mixed = new PolyMesh();
            foreach (var v in part.Vertices) mixed.Vertices.Add(v);
            foreach (int f in order) mixed.Faces.Add(part.Faces[f].Skip(1).Concat(part.Faces[f].Take(1)).ToArray());
            var place = new int[order.Length];
            for (int i = 0; i < order.Length; i++) place[order[i]] = i;
            var mixedStudy = own.Clone();
            foreach (var faces in mixedStudy.Loads.Select(l => l.Faces).Concat(mixedStudy.Fixtures.Select(f => f.Faces)).Concat(mixedStudy.Supports.Select(u => u.Faces)))
                for (int i = 0; i < faces.Count; i++) faces[i] = place[faces[i]];
            Same("5 faces in another order", mixed, mixedStudy, 1);

            if (held != "rollers")
            {
                var (askew, askewStudy) = Put(part, own, Affine.Rotate(new Vec3(1, 2, 3).Normalized(), 35));
                Same("5 askew on the grid" + kind, askew, askewStudy, 1, false);

                // 6. the mesh itself turned with its loads: the same stress
                var turn = Quat.FromAxisAngle(new Vec3(1, 2, 3).Normalized(), 0.7 + seed);
                if (held == "fixed")
                {
                    var was = nodes.ToArray();
                    for (int n = 0; n < was.Length; n++) nodes[n] = turn.Rotate(was[n]) + new Vec3(0.3, -0.2, 0.1);
                    var other = new ElasticModel(mesh, model.Material) { Tolerance = 1e-10 };
                    for (int i = 0; i < model.Fixed.Length; i++) other.Fixed[i] = model.Fixed[i];
                    other.Assemble();
                    var f2 = new double[force.Length];
                    for (int n = 0; n < was.Length; n++)
                    {
                        var v = turn.Rotate(new Vec3(force[3 * n], force[3 * n + 1], force[3 * n + 2]));
                        (f2[3 * n], f2[3 * n + 1], f2[3 * n + 2]) = (v.X, v.Y, v.Z);
                    }

                    book.Note("6 the mesh turned: stress", Far(sol.VonMises, other.Solve(f2, other.Fixed).VonMises), who);
                    for (int n = 0; n < was.Length; n++) nodes[n] = was[n];
                }
            }
        }

        /// <summary>The same part and loads on finer and finer elements: the work the loads do grows (a mesh is stiffer than the part), by less each time.</summary>
        private static void Refine(int seed, Book book)
        {
            var (p, study) = Draw(seed);
            if (p.Curved || study.Loads.Any(l => l.Kind == StudyLoad.Point) || !PartStudyRunner.Check(p.Mesh, study).Ready) return;   // a point load's patch is laid anew on each mesh
            var works = new List<double>();
            foreach (double k in new[] { 1.4, 0.9, 0.6 })
            {
                var (model, loads, _) = PartStudyRunner.PrepareWith(p.Mesh, study, null, study.ElementSize * 0.001 * k);
                model.Tolerance = 1e-10;
                works.Add(Dot(model.Loads(loads, out _, out _, out _), model.Solve(loads).Displacement));
            }

            string who = $"#{seed} {p.Shape} {(study.Supports.Count > 0 ? "pad" : study.Fixtures.Count > 1 ? "rollers" : "fixed")} {string.Join("+", study.Loads.Select(l => l.Kind))}: {works[0] / works[2]:F4} {works[1] / works[2]:F4}";
            book.Note("7 finer: the work falls by", Math.Max(1 - works[1] / works[0], 1 - works[2] / works[1]), who);
            book.Note("7 finer: the last step over the one before", works[2] / works[1] - 1 < 1e-4 ? 0 : (works[2] - works[1]) / Math.Max(1e-300, works[1] - works[0]), who);
            book.Note("7 finer: the last step", works[2] / works[1] - 1, who);
        }

        [Fact]
        public void EveryStudyKeepsTheRules()
        {
            int first = (int)Given("ROBOTWIN_STRENGTH_FIRST", 0), count = (int)Given("ROBOTWIN_STRENGTH_COUNT", 4);
            var book = new Book();
            var clock = Stopwatch.StartNew();
            for (int seed = first; seed < first + count; seed++)
            {
                double at = clock.Elapsed.TotalSeconds;
                try
                {
                    Try(seed, book);
                    if (seed % 2 == 0) Refine(seed, book);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    book.Note("z failed", 1, $"#{seed}: {e.Message} {e.StackTrace?.Split('\n').Skip(1).FirstOrDefault()?.Trim()}");
                }

                book.Note("z seconds", clock.Elapsed.TotalSeconds - at, "#" + seed);
            }

            _out.WriteLine($"{count} studies, {clock.Elapsed.TotalSeconds:F0} s");
            foreach (string line in book.Lines(count > 20 ? 6 : 3)) _out.WriteLine(line);

            // a part of flat faces is meshed as it is drawn, so what is put on it is exact; a round wall is drawn in the mesh's chords
            foreach (string how in new[] { "", " askew" })
            {
                book.Under(1e-11, "1 asked force (flat)" + how);
                book.Under(1e-9, "1 asked moment (flat)" + how);
                book.Under(1e-9, "1 held area (flat)" + how);
                book.Under(1e-9, "1 held off its face (elements) (flat)" + how);
                book.Under(1e-9, "1 volume (flat)" + how);
                book.Under(0.03, "1 asked force (curved)" + how);
                book.Under(0.01, "1 asked moment (curved)" + how);
                book.Under(0.03, "1 held area (curved)" + how);
                book.Under(0.2, "1 held off its face (elements) (curved)" + how);
                book.Under(0.03, "1 volume (curved)" + how);
            }

            book.Under(3e-6, "2 a free node");
            book.Under(1e-9, "2 reactions");
            book.Under(1e-6, "3 ");
            foreach (string solver in new[] { "conjugate gradients' answer", "the factorization's", "the multigrid's answer" }) book.Under(3e-6, "4 " + solver);
            book.Under(150, "4 the multigrid's iterations");
            foreach (string how in new[] { "moved", "scaled", "axes exchanged", "faces in another order" })
            {
                // seldom a distance on the edge of a choice falls to its other side and the mesh is another one
                foreach (string part in how == "scaled" ? new[] { " 0,1", " 0.1", " 50" } : new[] { "" })
                {
                    book.Under(how == "axes exchanged" ? 2e-3 : 1e-4, $"5 {how}{part}: work");
                    book.Under(0.05, $"5 {how}{part}: peak");
                }
            }

            book.Under(0.08, "5 askew");
            book.Under(1e-8, "6 ");
            book.Under(3e-3, "7 finer: the work falls by");
            book.Under(0, "z refused");
            book.Under(0, "z failed");
            book.Under(0, "z not ready");
        }
    }
}
