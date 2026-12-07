using System;
using System.Linq;
using System.Text.Json;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d10-6] A chamfer or a fillet on a chosen edge stays a feature of the part's history: its width and segments can be
    /// changed and the part rebuilt, the part stays parametric, and the edge is found again when a feature before it splits it.
    /// A 40 × 40 × 20 mm box, its top front edge (40 mm long).
    /// </summary>
    public class BevelFeatureTests
    {
        private readonly ITestOutputHelper _out;

        public BevelFeatureTests(ITestOutputHelper output) => _out = output;

        private static (ModelDocument Doc, ModelObject Block) Block()
        {
            var doc = new ModelDocument();
            var block = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            block.Primitive!.Set("x", 40);
            block.Primitive.Set("y", 40);
            block.Primitive.Set("z", 20);
            block.Transform.Position = new Vec3(0, 0, 10);
            return (doc, block);
        }

        /// <summary>The evaluated part's top front edges (front: lowest y, top: highest z).</summary>
        private static (int, int)[] TopFront(PolyMesh m)
        {
            var b = m.Bounds;
            return m.Edges().Where(e =>
            {
                var p = m.Vertices[e.A];
                var q = m.Vertices[e.B];
                return Math.Abs(p.Y - b.Min.Y) < 1e-6 && Math.Abs(q.Y - b.Min.Y) < 1e-6 && Math.Abs(p.Z - b.Max.Z) < 1e-6 && Math.Abs(q.Z - b.Max.Z) < 1e-6;
            }).Select(e => (e.A, e.B)).ToArray();
        }

        [Fact]
        public void AChamferAndAFilletStayInTheHistoryAndTheirSizeCanChange()
        {
            var (doc, block) = Block();
            double box = 40 * 40 * 20;
            var edge = TopFront(block.LocalMesh());
            Assert.Single(edge);

            var f = ModelFeatures.AddBevel(block, block.LocalMesh(), edge, 2, 1);
            Assert.NotNull(block.Primitive);   // still a parametric box
            Assert.Equal("Pah 2 mm · 1 kenar", f.Name);
            double chamfer = box - block.LocalMesh().Volume();
            _out.WriteLine($"chamfer 2 mm: {chamfer:0.00} mm³ off (theory 80)");
            Assert.InRange(chamfer, 79.5, 80.5);   // ½·2·2·40

            f.Width = 3;   // edited in the history
            block.Invalidate();
            Assert.InRange(box - block.LocalMesh().Volume(), 179.5, 180.5);   // ½·3·3·40

            f.Width = 2;
            f.Segments = 16;   // a fillet of radius 2
            block.Invalidate();
            double fillet = box - block.LocalMesh().Volume();
            double theory = 2 * 2 * (1 - Math.PI / 4) * 40;
            _out.WriteLine($"fillet r 2, 16 segments: {fillet:0.00} mm³ off (theory {theory:0.00})");
            Assert.InRange(fillet, theory * 0.97, theory * 1.03);

            block.Primitive!.Set("x", 60);   // the box made wider: the longer edge is found whole and rounded along all of it
            double wide = 60 * 40 * 20 - block.LocalMesh().Volume();
            Assert.InRange(wide, theory * 1.5 * 0.97, theory * 1.5 * 1.03);
            block.Primitive.Set("x", 40);

            // saved and read back: the feature with its edges, width and segments
            var back = JsonSerializer.Deserialize<ModelFeature>(JsonSerializer.Serialize(f))!;
            Assert.Equal(FeatureKind.Bevel, back.Kind);
            Assert.Equal(16, back.Segments);
            Assert.Equal(6, back.Edges!.Length);
            Assert.Equal(f.Width, f.Clone().Width);
        }

        [Fact]
        public void AnEdgeSplitByAFeatureBeforeItIsFoundInBothPieces()
        {
            var (doc, block) = Block();
            var edge = TopFront(block.LocalMesh());
            ModelFeatures.AddBevel(block, block.LocalMesh(), edge, 2, 1);
            // a notch 6 mm wide across the top front edge, put before the chamfer: the edge is in two pieces when it is found
            var notch = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            notch.Primitive!.Set("x", 6);
            notch.Primitive.Set("y", 10);
            notch.Primitive.Set("z", 6);
            notch.Transform.Position = new Vec3(0, -20, 20);
            ModelFeatures.AddBoolean(doc, block, new[] { notch }, BooleanOp.Difference);
            Assert.True(ModelFeatures.Move(block, 1, -1));
            Assert.Equal(FeatureKind.Bevel, block.Features![1].Kind);

            var pieces = ModelFeatures.FindEdges(ModelFeatures.Apply(new ModelObject { Primitive = block.Primitive }.LocalMesh(), block.Features.Take(1).ToList()), block.Features[1].Edges);
            Assert.Equal(2, pieces.Count);
            var notes = block.FeatureNotes;
            Assert.All(notes, n => Assert.Null(n));
            // the same as chamfering the two pieces of the notched part by hand
            var notched = ModelFeatures.Apply(new ModelObject { Primitive = block.Primitive }.LocalMesh(), block.Features.Take(1).ToList());
            var byHand = notched.Clone();
            MeshCut.Bevel(byHand, pieces, 2, 1);
            double off = 40 * 40 * 20 - block.LocalMesh().Volume();
            _out.WriteLine($"notch and chamfer: {off:0.0} mm³ off (the notch 90, the two 17 mm pieces' chamfers and their ends at its walls)");
            Assert.Equal(byHand.Volume(), block.LocalMesh().Volume(), 6);
            Assert.InRange(off, 90 + 2 * 17 * 2 * 0.8, 90 + 2 * 17 * 2 * 1.05);

            // an edge no longer there: the feature says so and leaves the part as it was
            block.Features[1].Edges = new double[] { 100, 100, 100, 101, 100, 100 };
            block.Invalidate();
            Assert.Contains("Kenar bulunamadı", block.FeatureNotes[1]);
        }

        /// <summary>
        /// [basliksiz-uretim] Edges picked by hand that are all of the box's sharp vertical edges (or all of its sharp edges) are
        /// that rule, and a fillet kept as the rule follows the box when it grows; any other set is no rule.
        /// </summary>
        [Fact]
        public void PickedEdgesThatAreARuleAreKeptAsTheRule()
        {
            var (_, block) = Block();
            var m = block.LocalMesh();
            var vertical = ModelFeatures.SharpEdges(m, "vertical");
            Assert.Equal(4, vertical.Count);
            Assert.Equal("vertical", ModelFeatures.RuleOf(m, vertical.Select(e => (e.B, e.A)).Reverse().ToList()));   // either way round, any order
            Assert.Equal("all", ModelFeatures.RuleOf(m, ModelFeatures.SharpEdges(m, "all")));
            Assert.Null(ModelFeatures.RuleOf(m, vertical.Take(3).ToList()));
            Assert.Null(ModelFeatures.RuleOf(m, TopFront(m)));

            var f = ModelFeatures.AddBevel(block, m, vertical, 4, 8);
            f.EdgeRule = ModelFeatures.RuleOf(m, vertical);
            f.Edges = null;
            block.Invalidate();
            double off = 40 * 40 * 20 - block.LocalMesh().Volume();
            block.Primitive!.Set("x", 60);   // the part grows: the rule finds its four corners again
            block.Invalidate();
            double offLarger = 60 * 40 * 20 - block.LocalMesh().Volume();
            _out.WriteLine($"rounded corners: {off:0.0} mm³ off at 40 mm, {offLarger:0.0} at 60 mm (theory (4 − π)·4²·20 = {(4 - Math.PI) * 16 * 20:0.0})");
            Assert.InRange(off, 250, 300);
            Assert.InRange(offLarger, 0.98 * off, 1.02 * off);
        }
    }
}
