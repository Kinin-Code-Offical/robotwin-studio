using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>A test's own file or folder deleted when Windows lets it go: a scanner may still look at what was just written.</summary>
    internal static class Scratch
    {
        public static void Delete(string path)
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    if (Directory.Exists(path)) Directory.Delete(path, true);
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    System.Threading.Thread.Sleep(100);
                }
            }
        }
    }

    /// <summary>
    /// [api-cad] The engine's own STEP writer, judged by what the file says and, on Windows, by Open CASCADE reading it back: the
    /// volume is the part's own (π·r²·h), not its mesh's, and what was a hole is a cylinder.
    /// </summary>
    public class StepWriterTests
    {
        private readonly ITestOutputHelper _out;

        public StepWriterTests(ITestOutputHelper output)
        {
            _out = output;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "third_party", "occt", "win-x64");
                if (!Directory.Exists(candidate)) continue;
                OcctBridge.AddSearchFolder(candidate);
                break;
            }
        }

        private static PolyMesh Cylinder(double r, double h, int n, double x = 0, double y = 0, double z = 0) => PrimitiveBuilder.Cylinder(r, h, n).Translate(new Vec3(x, y, z));

        public static IEnumerable<object[]> Parts()
        {
            yield return new object[] { "box", 40.0 * 20 * 10, 6, 0 };
            yield return new object[] { "bar", Math.PI * 25 * 20, 4, 2 };
            yield return new object[] { "cone", Math.PI * 20 * (64 + 8 * 3 + 9) / 3, 4, 2 };
            yield return new object[] { "spike", Math.PI * 64 * 20 / 3, 3, 2 };
            yield return new object[] { "ball", 4.0 / 3 * Math.PI * 1000, 2, 2 };
            yield return new object[] { "odd ball", 4.0 / 3 * Math.PI * 1000, 2, 2 };   // [kure-step] no great circle of edges parts it
            yield return new object[] { "tube", Math.PI * (100 - 49) * 15, 6, 4 };
            yield return new object[] { "plate", 60 * 40 * 5 - 4 * Math.PI * 4 * 5 - (4 - Math.PI) * 25 * 5, 18, 12 };
            yield return new object[] { "countersunk", double.NaN, 10, 4 };
            yield return new object[] { "slanted", 4000 - Math.PI * 9 * 20 / Math.Cos(Math.PI / 6), 8, 2 };
            yield return new object[] { "crossed", double.NaN, 6, 4 };
            yield return new object[] { "dshaft", double.NaN, 4, 1 };
            yield return new object[] { "dome", 2.0 / 3 * Math.PI * 1000, 2, 1 };
            yield return new object[] { "ring", 2 * Math.PI * Math.PI * 15 * 9, 4, 4 };
            yield return new object[] { "shoulder", double.NaN, 9, 6 };
            yield return new object[] { "rounded", 20 * 14 * 8 + 2 * 2 * (20 * 14 + 20 * 8 + 14 * 8) + Math.PI * 4 * (20 + 14 + 8) + 4.0 / 3 * Math.PI * 8, 26, 20 };
            yield return new object[] { "hollow", 8000 - 4.0 / 3 * Math.PI * 125, 8, 2 };
            yield return new object[] { "odd hollow", 8000 - 4.0 / 3 * Math.PI * 125, 8, 2 };
        }

        internal static PolyMesh Make(string part)
        {
            switch (part)
            {
                case "box": return PrimitiveBuilder.Box(40, 20, 10);
                case "bar": return Cylinder(5, 20, 48);
                case "cone": return PrimitiveBuilder.Cone(8, 3, 20, 48);
                case "spike": return PrimitiveBuilder.Cone(8, 0, 20, 48);
                case "ball": return PrimitiveBuilder.Sphere(10, 48, 24);
                case "odd ball": return PrimitiveBuilder.Sphere(10, 33, 21).Transform(Affine.Rotate(new Vec3(1, 2, 3), 40));
                case "tube": return PrimitiveBuilder.Tube(10, 7, 15, 64);
                case "plate": return PrimitiveBuilder.Plate(60, 40, 5, 5, 4, 8, null, 48);
                case "countersunk":
                {
                    var b = PrimitiveBuilder.Box(30, 30, 8);
                    foreach (var t in HoleWizard.Tools(new DrillSpec { Size = "M6", Type = HoleType.Countersink }, 10, 48)) b = Csg.Difference(b, t.Transformed(Affine.Translate(new Vec3(0, 0, 4))));
                    return b;
                }

                case "slanted": return Csg.Difference(PrimitiveBuilder.Box(20, 20, 10), PrimitiveBuilder.Cylinder(3, 60, 48).Transform(Affine.Rotate(Vec3.UnitY, 30)).Translate(new Vec3(0, 0, 0)));
                case "crossed": return Csg.Difference(Cylinder(10, 40, 96), PrimitiveBuilder.Cylinder(4, 60, 64).Transform(Affine.Rotate(Vec3.UnitX, 90)));
                case "dshaft": return Csg.Difference(Cylinder(5, 20, 48), PrimitiveBuilder.Box(10, 20, 30).Translate(new Vec3(8.3, 0, 0)));
                case "dome": return Csg.Difference(PrimitiveBuilder.Sphere(10, 48, 24), PrimitiveBuilder.Box(30, 30, 20).Translate(new Vec3(0, 0, -10)));
                case "ring": return PrimitiveBuilder.Torus(15, 3, 64, 24);
                case "shoulder":
                {
                    // a Ø10 pin on a Ø20 disc, the corner between them filled to a 2 mm radius
                    var pts = new List<Vec2> { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 5) };
                    for (int i = 0; i <= 8; i++) pts.Add(new Vec2(7 - 2 * Math.Sin(Math.PI / 16 * i), 7 - 2 * Math.Cos(Math.PI / 16 * i)));
                    pts.Add(new Vec2(5, 15));
                    pts.Add(new Vec2(0, 15));
                    return PrimitiveBuilder.Revolve(pts, 360, 64);
                }

                case "rounded": return PrimitiveBuilder.RoundedBox(24, 18, 12, 2, 6, false);
                case "odd hollow": return Csg.Difference(PrimitiveBuilder.Box(20, 20, 20), PrimitiveBuilder.Sphere(5, 27, 17));
                default: return Csg.Difference(PrimitiveBuilder.Box(20, 20, 20), PrimitiveBuilder.Sphere(5, 48, 24));
            }
        }

        internal static double Exact(string part, double given)
        {
            if (!double.IsNaN(given)) return part == "slanted" ? 20 * 20 * 10 - Math.PI * 9 * 10 / Math.Cos(Math.PI / 6) : given;
            switch (part)
            {
                case "countersunk":
                {
                    // the bore, and the cone from the mouth down to it
                    double r = HoleWizard.Find("M6").Normal / 2, R = HoleWizard.Find("M6").Countersink / 2, sink = R - r;
                    return 30 * 30 * 8 - Math.PI * r * r * (8 - sink) - Math.PI * sink * (r * r + r * R + R * R) / 3;
                }

                case "shoulder":
                    // the disc, the pin, and the square corner less its quarter circle turned about the axis (Pappus)
                    double square = 4, quarter = Math.PI, inner = 5 + 1, about = 7 - 4 * 2 / (3 * Math.PI);
                    return Math.PI * 100 * 5 + Math.PI * 25 * 10 + 2 * Math.PI * (square * inner - quarter * about);
                case "dshaft":
                {
                    // the circle less the segment past the flat at x = 3.3
                    double a = Math.Acos(3.3 / 5);
                    return 20 * (Math.PI * 25 - 25 * (a - Math.Sin(a) * Math.Cos(a)));
                }

                default:
                {
                    // two bars crossed at right angles: the common volume by the slice, 8∫√(R²−y²)·√(r²−y²) dy
                    double sum = 0;
                    const int n = 200000;
                    for (int i = 0; i < n; i++)
                    {
                        double t = (i + 0.5) / n * Math.PI / 2, y = 4 * Math.Sin(t);
                        sum += Math.Sqrt(100 - y * y) * 4 * Math.Cos(t) * 4 * Math.Cos(t) * (Math.PI / 2 / n);
                    }

                    return Math.PI * 100 * 40 - 8 * sum;
                }
            }
        }

        private static string Temp() => Path.Combine(Path.GetTempPath(), "rw-step-" + Guid.NewGuid().ToString("N") + ".step");

        [Theory]
        [MemberData(nameof(Parts))]
        public void RoundSurfacesAreWrittenAsWhatTheyAre(string part, double volume, int faces, int curved)
        {
            var mesh = Make(part);
            var w = new StepWriter("Parça " + part);
            w.Add(mesh, part, "#3B82C4");
            string path = Temp();
            try
            {
                w.Save(path);
                string text = File.ReadAllText(path);
                _out.WriteLine($"{part}: {mesh.Faces.Count} mesh faces → {w.Faces} faces, {w.Curved} of them round, {text.Length / 1024} KB; solids {w.Solids}");
                Assert.Equal(1, w.Solids);
                Assert.Empty(w.Open);
                Assert.Equal(curved, w.Curved);
                Assert.Equal(faces, w.Faces);
                Assert.Contains("\\X2\\00E7\\X0\\", text);   // the name's ç
                if (!OcctBridge.Available) return;
                double exact = Exact(part, volume);
                var back = OcctBridge.Read(path, 0.002, 3);
                double got = Math.Abs(PolyMesh.FromMeshModel(back, 1000).Volume());
                _out.WriteLine($"  read back {got:0.000} mm³, exact {exact:0.000}, the mesh {Math.Abs(mesh.Volume()):0.000}");
                Assert.True(back.AnalyzeTopology().IsClosed, "not closed when read back");
                Assert.InRange(got / exact, 0.9995, 1.0005);
            }
            finally
            {
                Scratch.Delete(path);
            }
        }
    }
}
