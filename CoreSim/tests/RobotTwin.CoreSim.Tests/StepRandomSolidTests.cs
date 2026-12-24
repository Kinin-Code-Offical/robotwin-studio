using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [step-kesisim] Random solids (boxes, bars, cones, balls, tubes and rings joined, cut and met) written as STEP and read back by
    /// Open CASCADE: closed, and as large as the same solid cut four times as fine.
    /// </summary>
    public class StepRandomSolidTests
    {
        private readonly ITestOutputHelper _out;

        public StepRandomSolidTests(ITestOutputHelper output)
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

        /// <summary>One random solid with its round surfaces in n segments; a seed gives the same solid at any n.</summary>
        private static PolyMesh Solid(int seed, int n)
        {
            var r = new Random(seed);
            double U(double a, double b) => Math.Round(a + (b - a) * r.NextDouble(), 2);
            PolyMesh One(double size, bool first)
            {
                int k = r.Next(first ? 8 : 6);
                double a = U(0.4, 1) * size, b = U(0.4, 1) * size, c = U(0.4, 1) * size;
                var m = k switch
                {
                    0 or 1 => PrimitiveBuilder.Box(a, b, c),
                    2 or 3 => PrimitiveBuilder.Cylinder(a / 2, c, n),
                    4 => PrimitiveBuilder.Cone(a / 2, r.Next(3) == 0 ? 0 : b / 3, c, n),
                    5 => PrimitiveBuilder.Sphere(a / 2, n, n / 2),
                    6 => PrimitiveBuilder.Tube(a / 2, a / 2 * 0.6, c, n),
                    _ => PrimitiveBuilder.Torus(a / 2, a / 7, n, n / 2),
                };
                if (first && r.Next(3) != 0) return m;
                int how = r.Next(4);
                var turn = how == 0 ? Vec3.Zero : how == 1 ? new Vec3(90 * r.Next(4), 90 * r.Next(4), 0) : new Vec3(U(-180, 180), U(-90, 90), U(-180, 180));
                var at = first ? Vec3.Zero : new Vec3(U(-0.5, 0.5) * 40, U(-0.5, 0.5) * 40, U(-0.5, 0.5) * 30);
                return m.Transform(Affine.Trs(at, turn, new Vec3(1, 1, 1)));
            }

            var solid = One(40, true);
            int cuts = r.Next(4);
            for (int i = 0; i < cuts; i++)
            {
                var op = (BooleanOp)r.Next(3);
                if (op == BooleanOp.Intersection && r.Next(2) == 0) op = BooleanOp.Difference;
                solid = Csg.Apply(solid, One(op == BooleanOp.Intersection ? 40 : 24, false), op);
            }

            return solid;
        }

        [Theory]
        [InlineData(65, true)]     // a ball with a corner of a box in it: the edge's end went past its next point, and the arc the long way round
        [InlineData(8, true)]      // a ring cut through twice: the same, 890 % of its volume
        [InlineData(29, true)]
        [InlineData(180, true)]
        [InlineData(187, true)]
        [InlineData(48, true)]     // a narrow flat across a bar and a chord on each side of it: no cylinder of its own
        [InlineData(167, true)]    // a ring a bar cut into is still a ring
        [InlineData(57, true)]     // a cone's foot joined to a box: the box's sides are no reason to write the cone in flats
        [InlineData(143, true)]
        [InlineData(211, true)]    // an edge bulged over the next one: a face no reader takes
        [InlineData(894, true)]    // four flats round a corner of a ball's net are not a cone
        [InlineData(482, false)]   // a flat the round faces beside it left nothing of: the file was not written at all
        [InlineData(53, false)]    // given up for flats, and whole all the same
        public void ASolidComesBackWhole(int seed, bool round)
        {
            var mesh = Solid(seed, 48);
            var w = new StepWriter("solid");
            w.Add(mesh, "solid", "#3B82C4");
            Assert.Empty(w.Open);
            string path = Path.Combine(Path.GetTempPath(), "rw-step-" + Guid.NewGuid().ToString("N") + ".step");
            try
            {
                w.Save(path);
                _out.WriteLine($"{seed}: {mesh.Faces.Count} mesh faces → {w.Faces} faces, {w.Curved} round; given up: {string.Join("; ", w.GivenUp)}");
                Assert.Equal(round, w.Curved > 0);
                if (!OcctBridge.Available) return;
                double chords = Math.Abs(mesh.Volume()), fine = Math.Abs(Solid(seed, 192).Volume());
                var back = OcctBridge.Read(path, 0.004, 4);
                double got = Math.Abs(PolyMesh.FromMeshModel(back, 1000).Volume());
                _out.WriteLine($"  read back {got:0.000} mm³, cut fine {fine:0.000}, the mesh {chords:0.000}");
                Assert.True(back.AnalyzeTopology().IsClosed, "not closed when read back");
                Assert.InRange(got / fine, round ? 0.998 : 0.99, 1.002);
                Vec3 low = back.Bounds.Min * 1000 - mesh.Bounds.Min, high = back.Bounds.Max * 1000 - mesh.Bounds.Max;
                Assert.All(new[] { low.X, low.Y, low.Z, high.X, high.Y, high.Z }, d => Assert.InRange(d, -0.15, 0.15));
            }
            finally
            {
                Scratch.Delete(path);
            }
        }
    }
}
