using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d10-7] An imported mesh mended as it comes in (a 10 mm cube with a face missing, a triangle turned inside out, one
    /// given twice and one of no area becomes the closed 1000 mm³ cube), and the history's features that fail or do
    /// nothing marked (K33): a cut that misses, an empty tool, a cut that takes the whole part; a mesh part's history baked.
    /// </summary>
    public class MeshRepairTests
    {
        private readonly ITestOutputHelper _out;

        public MeshRepairTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 10 mm cube as a triangle soup in metres (each triangle its own corners, as an STL holds them), with its faults.</summary>
        private static MeshModel BrokenCube()
        {
            var m = new MeshModel();
            var c = new[]
            {
                new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(1, 1, 0), new Vec3(0, 1, 0),
                new Vec3(0, 0, 1), new Vec3(1, 0, 1), new Vec3(1, 1, 1), new Vec3(0, 1, 1)
            }.Select(v => v * 0.01).ToArray();
            int[][] quads = { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 } };
            void Tri(int a, int b, int d)
            {
                foreach (int k in new[] { a, b, d })
                {
                    m.Indices.Add(m.Vertices.Count);
                    m.Vertices.Add(c[k]);
                }
            }

            for (int q = 0; q < quads.Length; q++)
            {
                var f = quads[q];
                if (q == 1) continue;   // the top is missing: a hole of four edges
                if (q == 3) Tri(f[0], f[2], f[1]);   // turned inside out
                else Tri(f[0], f[1], f[2]);
                Tri(f[0], f[2], f[3]);
                if (q == 4) Tri(f[0], f[2], f[3]);   // given twice
            }

            Tri(0, 1, 1);   // no area
            return m;
        }

        [Fact]
        public void ClosedBodiesThatTouchStayClosed()
        {
            // [agir-parca] two whole boxes, the corners of one on the edges of the other: no junction to mend, every edge has its two faces. The corners were
            // put into the other's edges on one side only, and a closed part came in with an open edge
            var m = new MeshModel();
            void Box(double x0, double x1, double y0, double y1, double z0, double z1)
            {
                var b = PrimitiveBuilder.Box(x1 - x0, y1 - y0, z1 - z0).Triangulate();
                var off = new Vec3(x0, y0, z0) - b.Bounds.Min;
                int n = m.Vertices.Count;
                foreach (var v in b.Vertices) m.Vertices.Add((v + off) * 0.001);
                foreach (int i in b.Indices) m.Indices.Add(n + i);
            }

            Box(0, 30, 0, 10, 0, 10);
            Box(10, 20, 10, 20, 10, 20);   // its two lower front corners stand on the first one's upper back edge
            Assert.True(m.AnalyzeTopology().IsClosed);
            var p = ModelOps.FromImported(m, out var report);
            Assert.Equal(0, report.TJunctions);
            Assert.True(report.Closed, report.Summary());
            Assert.True(p.IsClosed);
            Assert.Equal(30 * 10 * 10 + 10 * 10 * 10, p.Volume(), 6);
        }

        [Fact]
        public void ABrokenCubeIsMendedIntoAClosedSolid()
        {
            var raw = BrokenCube();
            Assert.False(raw.AnalyzeTopology().IsClosed);
            var p = ModelOps.FromImported(raw, out var report);
            _out.WriteLine(report.Summary());
            Assert.True(report.Closed, report.Summary());
            Assert.True(p.IsClosed);
            Assert.Equal(1000, p.Volume(), 3);   // mm³, outwards
            Assert.Equal(1, report.HolesFilled);
            Assert.Equal(1, report.Duplicates);
            Assert.True(report.Degenerate >= 1);
            Assert.True(report.Flipped >= 1);
            Assert.Equal(0, report.Welded);   // the corners a soup shares are not a repair
            Assert.Contains("1 delik dolduruldu", report.Summary());

            // a sound mesh comes in untouched and says nothing
            var cube = PrimitiveBuilder.Build(PrimitiveSchema.Create(PrimitiveKind.Box)).ToMeshModel();
            ModelOps.FromImported(cube, out var clean);
            Assert.False(clean.Changed, clean.Summary());
            Assert.Equal(string.Empty, clean.Summary());
        }

        [Fact]
        public void AHoleTooLargeIsLeftOpenAndSaid()
        {
            // a tube's open ends (48 edges each) are not filled when the limit is lower: they are counted
            var tube = PrimitiveBuilder.Build(PrimitiveSchema.Create(PrimitiveKind.Cylinder)).Clone();
            var ends = Enumerable.Range(0, tube.Faces.Count).Where(i => tube.Faces[i].Length > 4).ToList();
            foreach (int i in ends.OrderByDescending(i => i)) tube.Faces.RemoveAt(i);
            var report = MeshRepair.Repair(tube, 1e-6, maxHoleEdges: 16);
            Assert.Equal(0, report.HolesFilled);
            Assert.True(report.OpenEdges > 0);
            Assert.Contains("açık kenar", report.Summary());
            var filled = MeshRepair.Repair(tube, 1e-6);
            Assert.Equal(2, filled.HolesFilled);
            Assert.True(filled.Closed);
        }

        [Fact]
        public void FeaturesThatFailOrDoNothingAreMarked()
        {
            var doc = new ModelDocument();
            var block = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            block.Primitive!.Set("x", 40);
            block.Primitive.Set("y", 40);
            block.Primitive.Set("z", 20);
            var through = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
            through.Primitive!.Set("d", 10);
            through.Primitive.Set("h", 60);
            var away = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
            away.Primitive!.Set("d", 10);
            away.Primitive.Set("h", 10);
            away.Transform.Position = new Vec3(200, 0, 0);   // far from the block
            var huge = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            huge.Primitive!.Set("x", 500);
            huge.Primitive.Set("y", 500);
            huge.Primitive.Set("z", 500);
            ModelFeatures.AddBoolean(doc, block, new[] { through }, BooleanOp.Difference);
            ModelFeatures.AddBoolean(doc, block, new[] { away }, BooleanOp.Difference);
            var notes = block.FeatureNotes;
            Assert.Null(notes[0]);   // the hole through it did its work
            Assert.Contains("Etkisiz", notes[1]);
            ModelFeatures.AddBoolean(doc, block, new[] { huge }, BooleanOp.Difference);
            Assert.Contains("hepsini", block.FeatureNotes[2]);
            block.Features![2].Suppressed = true;   // suppressed: not judged
            Assert.Null(block.FeatureNotes[2]);
        }

        [Fact]
        public void AMeshPartsHistoryIsBakedIntoItsMesh()
        {
            var doc = new ModelDocument();
            var block = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            ModelOps.ConvertToMesh(block);   // a mesh part now
            Assert.Null(block.Primitive);
            var pin = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
            pin.Primitive!.Set("h", 100);
            ModelFeatures.AddBoolean(doc, block, new[] { pin }, BooleanOp.Difference);
            double cut = block.LocalMesh().Volume();
            ModelOps.ConvertToMesh(block);   // "Geçmişi ağa uygula" on a mesh part: it used to do nothing (K33)
            Assert.Null(block.Features);
            Assert.Equal(cut, block.LocalMesh().Volume(), 6);
        }
    }
}
