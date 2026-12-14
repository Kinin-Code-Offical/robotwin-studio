using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[acik-yuzey] An imported part whose surface has gaps, or whose faces share no corners, is solved as the part it is.</summary>
    public class ClosedPartTests
    {
        private readonly ITestOutputHelper _out;

        public ClosedPartTests(ITestOutputHelper output) => _out = output;

        private static PolyMesh Bar(bool gap)
        {
            var bar = PolyMesh.FromMeshModel(PrimitiveBuilder.Box(60, 10, 10).Triangulate());
            if (gap) bar.Faces.RemoveAt(Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).Z > 0.9));   // half of its top
            return bar;
        }

        private static PartStudy Study(PolyMesh bar)
        {
            int[] On(double x) => Enumerable.Range(0, bar.Faces.Count).Where(f => bar.FaceNormal(f).X * x > 0.9).ToArray();
            return new PartStudy { Material = "ÇELİK", ElementSize = 2.5, Fixtures = { new StudyFixture { Faces = On(-1).ToList() } }, Loads = { new StudyLoad { Faces = On(1).ToList(), Magnitude = 100 } } };
        }

        [Fact]
        public void ABarWithAGapBendsAsTheWholeOne()
        {
            PolyMesh whole = Bar(false), open = Bar(true);
            Assert.False(open.IsClosed);
            var check = PartStudyRunner.Check(open, Study(open));
            Assert.True(check.Ready && check.Warnings.Count == 1);
            double a = PartStudyRunner.Run(whole, Study(whole)).MaxDisplacement, b = PartStudyRunner.Run(open, Study(open)).MaxDisplacement;
            _out.WriteLine($"{a * 1e6:F4} and {b * 1e6:F4} um");
            Assert.Equal(1, b / a, 9);

            // a pressure on the half of the top that is left presses that half alone
            var study = Study(open);
            int top = Enumerable.Range(0, open.Faces.Count).Single(f => open.FaceNormal(f).Z > 0.9);
            study.Loads = new() { new StudyLoad { Kind = StudyLoad.Pressure, Faces = { top }, Magnitude = 1e5 } };
            var (nodes, f) = PartStudyRunner.LoadField(open, study);
            Assert.Equal(-1e5 * open.FaceArea(top) * 1e-6, Enumerable.Range(0, nodes.Length).Sum(i => f[3 * i + 2]), 9);
        }

        [Fact]
        public void ARenderSolvesAMeshWithGapsOnItsOwnShape()
        {
            // an angle as a file may hold it: every triangle its own three corners, one of them missing
            var angle = Csg.Difference(PrimitiveBuilder.Box(40, 20, 40), PrimitiveBuilder.Box(40, 30, 40).Translate(new Vec3(8, 0, 8))).ToMeshModel(0.001);
            (string? Note, PartGeometry Part) Shape(MeshModel mesh)
            {
                var w = new WorldDocument();
                var o = w.AddModel(mesh, "angle", new WorldPose(), "steel");
                var geometry = new ApproximateGeometry(w, PartLibrary.Default);
                var p = WorldPhysics.Build(w, geometry.GeometryOf, null);
                var part = AnalysisRun.PartOf(w, p.Scene, o.Id, p)!;
                return (AnalysisRun.OwnShape(part, o, geometry), part);
            }

            MeshModel Soup(int without)
            {
                var m = new MeshModel();
                for (int t = 0; t < angle.TriangleCount; t++)
                {
                    if (t == without) continue;
                    var (a, b, c) = angle.Triangle(t);
                    int n = m.Vertices.Count;
                    m.Vertices.AddRange(new[] { a, b, c });
                    m.AddTriangle(n, n + 1, n + 2);
                }

                return m;
            }

            foreach (int without in new[] { -1, 3 })
            {
                var (note, part) = Shape(Soup(without));
                _out.WriteLine($"without {without}: {part.Shape}, {note ?? "no note"}");
                Assert.Equal("mesh", part.Shape);
                Assert.Equal(without >= 0, note != null);
                var b = part.Solid.Bounds;
                Assert.True(part.Solid.Distance((b.Min + b.Max) / 2 + (b.Max - b.Min) * 0.1) > 0, "the angle's inside corner is empty");
            }
        }
    }
}
