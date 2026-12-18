using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [kose-butce] The cuts round concave surfaces (TetMesh.Grade, [d5-1]) stay within <see cref="TetMesh.GradeBudget"/>
    /// times the grid's cells. A printed clip, a U with hooked arms, notches at their roots and a hole in its floor, has
    /// sharp inner corners all over: each cut ran along a whole line of cells, and the mesh came out many times what its
    /// cells give. Within the budget it rings as a finer one does, and the hole, which has a radius, is cut first.
    /// </summary>
    public class CornerBudgetTests
    {
        private readonly ITestOutputHelper _out;

        public CornerBudgetTests(ITestOutputHelper output) => _out = output;

        private const double Mm = 1e-3;

        private static Solid Clip() =>
            Solid.Box(Vec3.Zero, new Vec3(30, 10, 24) * Mm)
                .Minus(Solid.Box(new Vec3(3, -1, 3) * Mm, new Vec3(27, 11, 18) * Mm))      // the channel between the arms
                .Minus(Solid.Box(new Vec3(5, -1, 17) * Mm, new Vec3(25, 11, 25) * Mm))     // its mouth, narrower: a hook on each arm
                .Minus(Solid.Box(new Vec3(-1, -1, 3) * Mm, new Vec3(1, 11, 5) * Mm))       // notches at the arms' roots
                .Minus(Solid.Box(new Vec3(29, -1, 3) * Mm, new Vec3(31, 11, 5) * Mm))
                .Minus(Solid.CylinderAt(new Vec3(15, 5, 1.5) * Mm, 2 * Mm, 10 * Mm));     // a hole through its floor

        private static double Volume() =>
            (30 * 10 * 24 - 24 * 10 * 15 - 20 * 10 * 6 - 2 * (1 * 10 * 2) - Math.PI * 2 * 2 * 3) * 1e-9;

        private static double FirstFrequency(TetMesh mesh)
        {
            var model = new ElasticModel(mesh, StructuralMaterial.For("PLA").Clone());
            model.Assemble();
            return model.NaturalFrequencies(8, null, true).Frequencies.First(f => f > 1);
        }

        [Fact]
        public void AClipWithSharpCornersAllOverIsMeshedWithinTheBudgetAndRingsAsAFinerOne()
        {
            var clip = Clip();
            var size = clip.Bounds.Size;
            double h = TetMesh.CellFor(clip, Math.Pow(size.X * size.Y * size.Z / 700, 1.0 / 3));
            var mesh = TetMesh.FromSolid(clip, h, 2);
            var fine = TetMesh.FromSolid(clip, 0.6 * h, 2);
            double f = FirstFrequency(mesh), ff = FirstFrequency(fine);
            _out.WriteLine($"cells of {h / Mm:F2} mm: {mesh.Elements.Count} elements (finest {mesh.MinElementSize / Mm:F2} mm), volume {mesh.Volume() / Volume():F4}, first mode {f:F0} Hz; " +
                           $"cells of {0.6 * h / Mm:F2} mm: {fine.Elements.Count} elements, {ff:F0} Hz ({(f / ff - 1) * 100:+0.0;-0.0} %)");
            Assert.InRange(mesh.Volume() / Volume(), 0.99, 1.01);
            Assert.True(mesh.Elements.Count < 20000, $"{mesh.Elements.Count} elements");
            Assert.InRange(f / ff, 0.98, 1.04);
            Assert.True(mesh.MinElementSize < 0.5 * h, "the hole is cut finer");
        }
    }
}
