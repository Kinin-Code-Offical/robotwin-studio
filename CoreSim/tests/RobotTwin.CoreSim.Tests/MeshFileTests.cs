using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ag-dosya] Models as files: random ones with colours, groups, normals and names of every sort written as STL, OBJ and PLY
    /// and read back; and files whose faces have many corners and are hollow somewhere, read into what they enclose.
    /// </summary>
    public sealed class MeshFileTests : IDisposable
    {
        private static readonly string[] Names = { "", "gövde", "iki kelime", "a#b", "ç/ş", "part_1", "g 1", "Kd", "sonda ters\\", "alt\nsatır" };

        private readonly ITestOutputHelper _out;
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "rw-mesh-" + Guid.NewGuid().ToString("N"));

        public MeshFileTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_folder);
        }

        public void Dispose() => Directory.Delete(_folder, true);

        private static MeshModel Random(int seed, out MeshSaveOptions options)
        {
            var r = new Random(seed);
            double size = Math.Pow(10, r.NextDouble() * 5 - 4), far = r.Next(4) == 0 ? size * 50 : 0;
            int vertices = r.Next(4, 60), triangles = r.Next(1, 120);
            double At() => r.Next(8) == 0 ? (r.Next(2) == 0 ? 0.0 : -0.0) : (r.NextDouble() - 0.5) * size + far;
            MeshColor Colour() => new MeshColor((byte)r.Next(256), (byte)r.Next(256), (byte)r.Next(256), r.Next(3) == 0 ? (byte)r.Next(256) : (byte)255);
            var m = new MeshModel { Name = Names[r.Next(Names.Length)] };
            for (int i = 0; i < vertices; i++) m.AddVertex(new Vec3(At(), At(), At()));
            for (int t = 0; t < triangles; t++)
            {
                int a = r.Next(vertices), b = (a + 1 + r.Next(vertices - 1)) % vertices, c;
                do c = r.Next(vertices);
                while (c == a || c == b);
                m.AddTriangle(a, b, c);
            }

            int kind = r.Next(5);
            if (kind == 1 || r.Next(6) == 0) m.TriangleColors = Enumerable.Range(0, triangles).Select(_ => Colour()).ToList();
            if (kind == 2 || r.Next(6) == 0) m.VertexColors = Enumerable.Range(0, vertices).Select(_ => Colour()).ToList();
            if (kind >= 3)
            {
                int groups = r.Next(1, 5);
                for (int g = 0; g < groups; g++)
                    m.Groups.Add(new MeshGroup { Name = Names[r.Next(Names.Length)] + (r.Next(2) == 0 ? "" : g.ToString()), Material = r.Next(3) == 0 ? null : "mal " + r.Next(3), Color = r.Next(3) == 0 ? null : Colour() });
                m.TriangleGroups = Enumerable.Range(0, triangles).Select(_ => r.Next(-1, groups)).ToList();
                if (r.Next(2) == 0) m.TriangleGroups.Sort();
            }

            if (r.Next(2) == 0) m.Normals = Enumerable.Range(0, 3 * triangles).Select(_ => new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, r.NextDouble() - 0.5).Normalized()).ToList();
            options = new MeshSaveOptions { Units = r.Next(3) == 0 ? (MeshUnits?)null : (MeshUnits)r.Next(4), UpAxis = r.Next(3) == 0 ? MeshUpAxis.Y : MeshUpAxis.Z };
            return m;
        }

        [Theory]
        [InlineData(".stl", true)]
        [InlineData(".stl", false)]
        [InlineData(".obj", true)]
        [InlineData(".ply", true)]
        [InlineData(".ply", false)]
        public void AModelComesBackFromItsFile(string extension, bool binary)
        {
            var wrong = new List<string>();
            string path = Path.Combine(_folder, "my model" + extension);
            for (int seed = 1; seed <= 400; seed++)
            {
                var m = Random(seed, out var save);
                save.Binary = binary;
                var load = new MeshLoadOptions { Units = extension == ".stl" ? save.Units : null, UpAxis = save.UpAxis };   // (OBJ and PLY say their unit)
                m.Save(path, save);
                var back = MeshModel.Load(path, load);
                if (back.TriangleCount != m.TriangleCount)
                {
                    wrong.Add($"{seed}: {m.TriangleCount} triangles, {back.TriangleCount} read");
                    continue;
                }

                back.Save(path, save);
                var again = MeshModel.Load(path, load);
                bool coloured = (m.TriangleColors ?? m.VertexColors) != null || m.Groups.Any(g => g.Color.HasValue), stl = extension == ".stl";
                double scale = m.Vertices.Max(v => Math.Max(Math.Abs(v.X), Math.Max(Math.Abs(v.Y), Math.Abs(v.Z))));
                for (int t = 0; t < m.TriangleCount; t++)
                {
                    var (a, b, c) = m.Triangle(t);
                    var (x, y, z) = back.Triangle(t);
                    if (Math.Max((a - x).Length, Math.Max((b - y).Length, (c - z).Length)) > 2e-7 * scale) wrong.Add($"{seed} triangle {t}: {a} → {x}");
                    if (coloured && (!stl || binary))
                    {
                        MeshColor was = m.ColorOf(t), now = back.ColorOf(t);
                        int most = stl ? 5 : 0;   // (an STL face has 32 shades of each)
                        if (Math.Abs(was.R - now.R) > most || Math.Abs(was.G - now.G) > most || Math.Abs(was.B - now.B) > most || !stl && was.A != now.A) wrong.Add($"{seed} triangle {t}: {was} → {now}");
                        if (!now.Equals(again.ColorOf(t))) wrong.Add($"{seed} triangle {t}: {now} → {again.ColorOf(t)} when saved again");
                    }

                    if (extension != ".obj") continue;
                    if (m.Normals != null)
                        for (int k = 3 * t; k < 3 * t + 3; k++)
                            if ((m.Normals[k] - back.Normals![k]).Length > 1e-12) wrong.Add($"{seed} triangle {t}: normal");
                    if (m.TriangleGroups != null)
                    {
                        int g = m.TriangleGroups[t];
                        string name = g < 0 ? m.Name : m.Groups[g].Name.Length > 0 ? m.Groups[g].Name : "group" + g, read = back.TriangleGroups == null ? m.Name : back.Groups[back.TriangleGroups[t]].Name;
                        if (name.Replace('\n', ' ') != read.Replace('\n', ' ')) wrong.Add($"{seed} triangle {t}: group '{name}' → '{read}'");
                    }
                }
            }

            Assert.True(wrong.Count == 0, wrong.Count + " differences\n" + string.Join("\n", wrong.Take(15)));
        }

        /// <summary>
        /// Prisms on a random star-like outline, some with corners along their straight sides, turned and shifted: every face one
        /// polygon. Read, the surface is the outlines' own (a fan of a hollow one goes out over its hollows and back), it is
        /// closed, and nothing faces the wrong way.
        /// </summary>
        [Theory]
        [InlineData("obj")]
        [InlineData("ply")]
        [InlineData("dae")]
        [InlineData("wrl")]
        public void AFaceHollowSomewhereStaysWithinItsOutline(string format)
        {
            var wrong = new List<string>();
            for (int seed = 1; seed <= 120; seed++)
            {
                var r = new Random(seed);
                int n = seed == 100 ? 2000 : r.Next(4, 40);
                var ring = new List<Vec2>();
                for (int i = 0; i < n; i++)
                {
                    double a = 2 * Math.PI * i / n, q = r.Next(3) == 0 ? 1 : 0.3 + 0.7 * r.NextDouble();
                    ring.Add(new Vec2(q * Math.Cos(a), q * Math.Sin(a)));
                }

                if (r.Next(2) == 0) ring = ring.SelectMany((p, i) => r.Next(3) == 0 ? new[] { p, (p + ring[(i + 1) % n]) * 0.5 } : new[] { p }).ToList();
                n = ring.Count;
                double area = 0, round = 0, h = 0.5;
                for (int i = 0; i < n; i++)
                {
                    area += ring[i].Cross(ring[(i + 1) % n]) / 2;
                    round += (ring[(i + 1) % n] - ring[i]).Length;
                }

                var turn = Quat.FromAxisAngle(new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, r.NextDouble() - 0.5).Normalized(), r.NextDouble() * 6);
                var points = new[] { 0, h }.SelectMany(z => ring.Select(p => turn.Rotate(new Vec3(p.X, p.Y, z)) + new Vec3(3, -2, 7))).ToList();
                int start = r.Next(n);
                var faces = new List<int[]> { Enumerable.Range(0, n).Select(i => n + (i + start) % n).ToArray(), Enumerable.Range(0, n).Select(i => (2 * n - i + start) % n).ToArray() };
                for (int i = 0; i < n; i++) faces.Add(new[] { i, (i + 1) % n, n + (i + 1) % n, n + i });

                var m = format == "wrl" ? VrmlReader.Parse(Text(format, points, faces), VrmlUnits.Meter)
                    : MeshModel.Load(new MemoryStream(Encoding.UTF8.GetBytes(Text(format, points, faces))), format == "obj" ? MeshFileFormat.Obj : format == "ply" ? MeshFileFormat.Ply : MeshFileFormat.Dae,
                        new MeshLoadOptions { Units = MeshUnits.Meter });
                double want = 2 * area + round * h, volume = Enumerable.Range(0, m.TriangleCount).Sum(t => m.Triangle(t).A.Dot(m.Triangle(t).B.Cross(m.Triangle(t).C)) / 6);
                double close = format == "wrl" ? 1e-5 : 1e-9;   // (kept in single precision there)
                if (Math.Abs(m.SurfaceArea() - want) > close * want) wrong.Add($"{seed}: {want:F4} m² of surface, {m.SurfaceArea():F4} read");
                if (Math.Abs(volume - area * h) > close * Math.Max(1, area)) wrong.Add($"{seed}: {area * h:F4} m³, {volume:F4} read");
                if (m.TriangleCount != faces.Sum(f => f.Length - 2)) wrong.Add($"{seed}: {m.TriangleCount} triangles of {faces.Sum(f => f.Length - 2)}");
                if (format != "wrl" && !m.AnalyzeTopology().IsClosed) wrong.Add($"{seed}: open");
            }

            Assert.True(wrong.Count == 0, wrong.Count + " differences\n" + string.Join("\n", wrong.Take(15)));
        }

        private static string Text(string format, List<Vec3> points, List<int[]> faces)
        {
            string N(Vec3 v) => string.Join(" ", new[] { v.X, v.Y, v.Z }.Select(x => x.ToString("R", CultureInfo.InvariantCulture)));
            string Each<T>(IEnumerable<T> all, Func<T, string> one) => string.Concat(all.Select(one));
            return format switch
            {
                "obj" => Each(points, v => "v " + N(v) + "\n") + Each(faces, f => "f " + string.Join(" ", f.Select(i => i + 1)) + "\n"),
                "ply" => $"ply\nformat ascii 1.0\nelement vertex {points.Count}\nproperty double x\nproperty double y\nproperty double z\nelement face {faces.Count}\nproperty list int int vertex_indices\nend_header\n"
                         + Each(points, v => N(v) + "\n") + Each(faces, f => f.Length + " " + string.Join(" ", f) + "\n"),
                "wrl" => "#VRML V2.0 utf8\nShape { geometry IndexedFaceSet { coord Coordinate { point [" + string.Join(", ", points.Select(N)) + "] } coordIndex [" + Each(faces, f => string.Join(" ", f) + " -1 ") + "] } }\n",
                _ => "<COLLADA xmlns=\"http://www.collada.org/2005/11/COLLADASchema\" version=\"1.4.1\"><asset><unit meter=\"1\"/><up_axis>Z_UP</up_axis></asset><library_geometries><geometry id=\"g\"><mesh>"
                     + $"<source id=\"p\"><float_array id=\"pa\" count=\"{3 * points.Count}\">{string.Join(" ", points.Select(N))}</float_array><technique_common><accessor source=\"#pa\" count=\"{points.Count}\" stride=\"3\">"
                     + "<param name=\"X\" type=\"float\"/><param name=\"Y\" type=\"float\"/><param name=\"Z\" type=\"float\"/></accessor></technique_common></source><vertices id=\"v\"><input semantic=\"POSITION\" source=\"#p\"/></vertices>"
                     + $"<polylist count=\"{faces.Count}\"><input semantic=\"VERTEX\" source=\"#v\" offset=\"0\"/><vcount>{string.Join(" ", faces.Select(f => f.Length))}</vcount><p>{string.Join(" ", faces.SelectMany(f => f))}</p></polylist></mesh></geometry></library_geometries>"
                     + "<library_visual_scenes><visual_scene id=\"s\"><node><instance_geometry url=\"#g\"/></node></visual_scene></library_visual_scenes><scene><instance_visual_scene url=\"#s\"/></scene></COLLADA>"
            };
        }

        /// <summary>A U is its own mirror image though the middle of its corners is outside it; a plate with one notched side is not.</summary>
        [Fact]
        public void SymmetryIsJudgedWithinTheFace()
        {
            for (int start = 0; start < 8; start++)
            {
                Assert.Equal(0, Asymmetric(start, (-10, -10), (10, -10), (10, 10), (8, 10), (8, -8), (-8, -8), (-8, 10), (-10, 10)));
                Assert.True(Asymmetric(start, (-10, -10), (10, -10), (10, 10), (-10, 10), (-10, 3), (-7, 3), (-7, -3), (-10, -3)) > 2 * 380, "both notched faces");
            }
        }

        private static double Asymmetric(int start, params (double X, double Y)[] outline)
        {
            int n = outline.Length;
            var plate = new PolyMesh();
            foreach (double z in new[] { 0.0, 2 })
                foreach (var (x, y) in outline) plate.AddVertex(new Vec3(x, y, z));
            plate.AddFace(Enumerable.Range(0, n).Select(i => n + (i + start) % n).ToArray());
            plate.AddFace(Enumerable.Range(0, n).Select(i => (2 * n - 1 - i + start) % n).ToArray());
            for (int i = 0; i < n; i++) plate.AddFace(i, (i + 1) % n, n + (i + 1) % n, n + i);
            return FaceAnalysis.Symmetry(plate, Affine.Identity, Vec3.Zero, Vec3.UnitX).Area[FaceAnalysis.Asymmetric];
        }
    }
}
