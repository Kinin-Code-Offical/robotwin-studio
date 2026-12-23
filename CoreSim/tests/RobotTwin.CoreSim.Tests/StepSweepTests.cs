using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;
using GearGeometry = RobotTwin.CoreSim.Modeling.GearGeometry;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [step-dis] Screw threads, gear teeth and drawn curves in the engine's STEP: found in the mesh alone and written as the surfaces
    /// they are. The volume is the thread's or the tooth's own, by its formula, and no flat of a flank is left.
    /// </summary>
    public class StepSweepTests
    {
        private readonly ITestOutputHelper _out;

        public StepSweepTests(ITestOutputHelper output)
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

        /// <summary>The part, the flat faces it truly has, and the most faces it may take.</summary>
        public static IEnumerable<object[]> Parts()
        {
            yield return new object[] { "tapped plate", 6, 110 };
            yield return new object[] { "tapped plate of eight", 6, 800 };
            yield return new object[] { "tap", 2, 100 };
            yield return new object[] { "M6 rod", 2, 170 };
            yield return new object[] { "M20 rod", 2, 130 };
            yield return new object[] { "M3 rod", 2, 90 };
            yield return new object[] { "M6 sleeve", 2, 60 };
            yield return new object[] { "die-cut bar", 2, 110 };
            yield return new object[] { "spur gear", 2, 130 };
            yield return new object[] { "gear of eight", 2, 60 };
            yield return new object[] { "helical gear", 2, 130 };
            yield return new object[] { "steep helical gear", 2, 130 };
            yield return new object[] { "ring gear", 2, 210 };
            yield return new object[] { "helical ring gear", 2, 210 };
            yield return new object[] { "ellipse", 2, 6 };
            yield return new object[] { "hex-bolt", 9, 210 };
            yield return new object[] { "hex-nut", 8, 70 };
            yield return new object[] { "cap-screw", 10, 210 };
            yield return new object[] { "set-screw", 9, 100 };
        }

        private static PolyMesh Library(string id, params (string Key, double Value)[] set)
        {
            var part = RobotParts.All.Concat(RobotParts.Tools).First(x => x.Id == id);
            return part.BuildMesh(k => set.Where(s => s.Key == k).Select(s => (double?)s.Value).FirstOrDefault() ?? part.Params.First(q => q.Key == k).Default);
        }

        private static PolyMesh Tapped(int nx, int ny)
        {
            var b = PrimitiveBuilder.Box(20 * nx, 20 * ny, 10);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    foreach (var tool in HoleWizard.Tools(new DrillSpec { Size = "M6", Type = HoleType.Threaded, Depth = 10.5 }, 10, 32))
                        b = Csg.Difference(b, tool.Transformed(Affine.Translate(new Vec3(-10 * nx + 10 + 20 * i, -10 * ny + 10 + 20 * j, 5))));
            return b;
        }

        private static PolyMesh Sleeve(double d, double pitch, double length, double outer, int segments = 32)
        {
            var m = new PolyMesh();
            var (bottom, top) = ScrewThread.Hole(m, d, pitch, 0, length, segments);
            var low = ScrewThread.Ring(m, outer, 0, 48);
            var high = ScrewThread.Ring(m, outer, length, 48);
            ScrewThread.Wall(m, low, high);
            ScrewThread.Cap(m, low, bottom, false);
            ScrewThread.Cap(m, high, top, true);
            return m;
        }

        internal static PolyMesh Make(string part)
        {
            switch (part)
            {
                case "tapped plate": return Tapped(1, 1);
                case "tapped plate of eight": return Tapped(4, 2);
                case "tap": return ScrewThread.Tap(6, 1, 10, 32);
                case "M6 rod": return ScrewThread.Bar(6, 1, 17.3, 32);
                case "M20 rod": return ScrewThread.Bar(20, 2.5, 31, 48);
                case "M3 rod": return ScrewThread.Bar(3, 0.5, 4.1, 24);
                case "M6 sleeve": return Sleeve(6, 1, 5, 6);
                case "die-cut bar": return Csg.Difference(PrimitiveBuilder.Cylinder(4, 12, 48), ScrewThread.Die(8, 1.25, 20, 32).Translate(new Vec3(0, 0, -10)));
                case "spur gear": return Library("spur-gear");
                case "gear of eight": return Library("spur-gear", ("z", 8), ("bore", 2));
                case "helical gear": return Library("spur-gear", ("helix", 20));
                case "steep helical gear": return Library("spur-gear", ("helix", -30), ("bore", 0), ("t", 20));
                case "ring gear": return Library("ring-gear");
                case "helical ring gear": return Library("ring-gear", ("helix", 15));
                case "ellipse":
                    return PrimitiveBuilder.Extrude(Enumerable.Range(0, 64).Select(i => new Vec2(20 * Math.Cos(i * Math.PI / 32), 8 * Math.Sin(i * Math.PI / 32))).ToList(), new List<List<Vec2>>(), 5);
                default: return Library(part);
            }
        }

        /// <summary>The solid's volume by its formula (NaN: it has none here), mm³.</summary>
        internal static double Exact(string part)
        {
            const double bore = Math.PI * 6.25;
            switch (part)
            {
                case "tapped plate": return 400 * 10 - 10 * ThreadArea(6, 1, true);
                case "tapped plate of eight": return 80 * 40 * 10 - 8 * 10 * ThreadArea(6, 1, true);
                case "tap": return 10 * ThreadArea(6, 1, true);
                case "M6 rod": return Chamfered(6, 1, 17.3, false);
                case "M20 rod": return Chamfered(20, 2.5, 31, false);
                case "M3 rod": return Chamfered(3, 0.5, 4.1, false);
                case "M6 sleeve": return Math.PI * 36 * 5 - Chamfered(6, 1, 5, true);
                case "die-cut bar": return 12 * ThreadArea(8, 1.25, false);
                case "spur gear": return 6 * (GearArea(new GearSpec { Module = 1, Teeth = 20 }) - bore);
                case "gear of eight": return 6 * (GearArea(new GearSpec { Module = 1, Teeth = 8 }) - Math.PI);
                case "helical gear": return 6 * (GearArea(new GearSpec { Module = 1, Teeth = 20, Helix = 20 }) - bore);
                case "steep helical gear": return 20 * GearArea(new GearSpec { Module = 1, Teeth = 20, Helix = -30 });
                case "ring gear": return RingVolume(part, 0);
                case "helical ring gear": return RingVolume(part, 15);
                case "ellipse": return Math.PI * 160 * 5;
                default: return double.NaN;
            }
        }

        private static double Mean(double a, double b) => (a * a + a * b + b * b) / 3;   // of the square, on a straight line from a to b

        private static (double Outer, double Inner) Radii(double d, double pitch, bool nut)
            => (d / 2, (nut ? ScrewThread.MinorDiameter(d, pitch) : ScrewThread.RootDiameter(d, pitch)) / 2);

        /// <summary>A 60° thread's cross-section: the same at every height, so its area is the profile's mean square over one pitch.</summary>
        internal static double ThreadArea(double d, double pitch, bool nut)
        {
            var (outer, inner) = Radii(d, pitch, nut);
            double run = (outer - inner) * Math.Tan(Math.PI / 6), crest = pitch / 8;
            return Math.PI / pitch * (crest * outer * outer + (pitch - crest - 2 * run) * inner * inner + 2 * run * Mean(inner, outer));
        }

        /// <summary>A thread whose two ends are chamfered at 45°: at each height the profile's mean square, no farther than the cone (a nut's: no nearer).</summary>
        internal static double Chamfered(double d, double pitch, double length, bool nut)
        {
            var (outer, inner) = Radii(d, pitch, nut);
            double tan = Math.Tan(Math.PI / 6), run = (outer - inner) * tan, crest = pitch / 8, root = pitch - crest - 2 * run;
            double mouth = Math.Min(outer + 0.04 * d, inner + length * 0.45);
            double Square(double cone)
            {
                if (nut)
                {
                    if (cone >= outer) return cone * cone;
                    cone = Math.Max(cone, inner);
                    double part = (outer - cone) * tan;
                    return (crest * outer * outer + 2 * part * Mean(outer, cone) + (pitch - crest - 2 * part) * cone * cone) / pitch;
                }

                cone = Math.Min(cone, outer);
                double wide = (cone - inner) * tan;
                return (root * inner * inner + 2 * wide * Mean(inner, cone) + (pitch - root - 2 * wide) * cone * cone) / pitch;
            }

            const int n = 400000;
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double z = (i + 0.5) * length / n, end = Math.Min(z, length - z);
                sum += Square(nut ? mouth - end : inner + end);
            }

            return Math.PI * sum * length / n;
        }

        private static double Area(IReadOnlyList<Vec2> o)
        {
            double s = 0;
            for (int i = 0; i < o.Count; i++) s += o[i].Cross(o[(i + 1) % o.Count]);
            return s / 2;
        }

        private static double Segment(double r, double angle) => r * r / 2 * (angle - Math.Sin(angle));

        /// <summary>The area inside a gear's outline: its flanks followed in 2000 steps, and the arcs of tip and root the outline draws as chords.</summary>
        internal static double GearArea(GearSpec g)
        {
            var flank = GearGeometry.Flank(g, 2000, 2000);
            var tip = flank[flank.Count - 1];
            double root = 2 * Math.PI / g.Teeth - 2 * flank[0].Half;
            return Area(GearGeometry.Outline(g, 2000, 2000)) + g.Teeth * (3 * Segment(tip.R, 2 * tip.Half / 3) + 2 * Segment(flank[0].R, root / 2));
        }

        private static double RingVolume(string part, double helix)
        {
            var o = GearGeometry.InternalOutline(new GearSpec { Module = 1, Teeth = 48, Helix = helix }, 2000);
            double inside = Area(o);
            for (int i = 0; i < o.Count; i++)
            {
                Vec2 p = o[i], q = o[(i + 1) % o.Count];
                double r = p.Length;
                if (Math.Abs(r - q.Length) < 1e-9) inside += Segment(r, Math.Acos(Math.Max(-1, Math.Min(1, p.Dot(q) / r / r))));
            }

            double outer = Make(part).Vertices.Max(v => Math.Sqrt(v.X * v.X + v.Y * v.Y));
            return 6 * (Math.PI * outer * outer - inside);
        }

        private void Check(string name, PolyMesh mesh, int flats, int most, double exact)
        {
            var w = new StepWriter(name);
            w.Add(mesh, name, "#3B82C4");
            string path = Path.Combine(Path.GetTempPath(), "rw-step-" + Guid.NewGuid().ToString("N") + ".step");
            try
            {
                w.Save(path);
                _out.WriteLine($"{name}: {mesh.Faces.Count} mesh faces → {w.Faces} faces, {w.Curved} of them round, {new FileInfo(path).Length / 1024} KB");
                Assert.Equal(1, w.Solids);
                Assert.Empty(w.Open);
                Assert.Empty(w.GivenUp);
                Assert.Equal(flats, w.Faces - w.Curved);
                Assert.InRange(w.Faces, flats + 1, most);
                if (!OcctBridge.Available) return;
                var back = OcctBridge.Read(path, 0.002, 3);
                double got = Math.Abs(PolyMesh.FromMeshModel(back, 1000).Volume());
                _out.WriteLine($"  read back {got:0.0000} mm³, exact {exact:0.0000}, the mesh {Math.Abs(mesh.Volume()):0.0000}");
                Assert.True(back.AnalyzeTopology().IsClosed, name + ": not closed when read back");
                if (!double.IsNaN(exact)) Assert.InRange(got / exact, 1 - 3e-4, 1 + 3e-4);
            }
            finally
            {
                Scratch.Delete(path);
            }
        }

        [Theory]
        [MemberData(nameof(Parts))]
        public void ThreadsAndTeethAreWrittenAsTheSurfacesTheyAre(string part, int flats, int most) => Check(part, Make(part), flats, most, Exact(part));

        /// <summary>Whatever the size, however it lies: nothing in the file hangs on an axis of the world.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void AnyThreadOrGearInAnyDirectionKeepsItsSurfaces(int seed)
        {
            var random = new Random(seed);
            double Any(double a, double b) => a + (b - a) * random.NextDouble();
            var sizes = new (double D, double P)[] { (3, 0.5), (4, 0.7), (6, 1), (8, 1.25), (10, 1.5), (12, 1.75), (16, 2) };
            for (int i = 0; i < 5; i++)
            {
                var (d, p) = sizes[random.Next(sizes.Length)];
                double length = Any(2.5, 6) * p + Any(0, d);
                var place = Affine.Translate(new Vec3(Any(-40, 40), Any(-40, 40), Any(-40, 40))) * Affine.Rotate(new Vec3(Any(-1, 1), Any(-1, 1), Any(-1, 1)).Normalized(), Any(0, 180));
                switch (i)
                {
                    case 0: Check($"rod M{d}x{length:0.00}", ScrewThread.Bar(d, p, length, 32).Transformed(place), 2, 400, Chamfered(d, p, length, false)); break;
                    case 1:
                    {
                        double outer = Any(0.8, 1.3) * d;
                        Check($"sleeve M{d}x{length:0.00}", Sleeve(d, p, length, outer).Transformed(place), 2, 400, Math.PI * outer * outer * length - Chamfered(d, p, length, true));
                        break;
                    }

                    case 2:
                    {
                        double wide = Any(1.3, 2) * d;
                        Check($"block M{d}x{length:0.00}", Csg.Difference(PrimitiveBuilder.Box(wide, wide, length).Transformed(place), ScrewThread.Tap(d, p, length + 2, 32).Translate(new Vec3(0, 0, -length / 2 - 1)).Transformed(place)),
                              6, 400, wide * wide * length - length * ThreadArea(d, p, true));
                        break;
                    }

                    default:
                    {
                        var g = new GearSpec { Module = random.Next(1, 4), Teeth = random.Next(12, 50), Helix = i == 3 ? 0 : random.Next(2) == 0 ? 15 : -20 };
                        double thick = Any(2, 6) * g.Module;
                        Check($"gear m{g.Module} z{g.Teeth} {g.Helix}°", GearGeometry.Twisted(GearGeometry.Outline(g), new List<List<Vec2>>(), thick, thick * Math.Tan(g.Helix * Math.PI / 180) / g.PitchRadius).Transformed(place),
                              2, 8 * g.Teeth + 2, thick * GearArea(g));   // an undercut flank is two curves
                        break;
                    }
                }
            }
        }
    }
}
