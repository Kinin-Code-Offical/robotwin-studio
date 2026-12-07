using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gpu-toplu-deney] The world's setup shared between the runs of an experiment: a model's collision hulls follow from its
    /// mesh alone, so two bodies of the same mesh (two runs, or two copies in one world) share them, while each keeps its own
    /// mass from its own density, its own list of pieces and its own state.
    /// </summary>
    public sealed class SharedSetupTests
    {
        [Fact]
        public void TwoBodiesOfOneMeshShareTheirHullsButNotTheirMass()
        {
            var plate = PrimitiveBuilder.Box(80, 80, 10);
            for (int hx = -1; hx <= 1; hx += 2) plate = Csg.Difference(plate, PrimitiveBuilder.Cylinder(6, 20, 32).Translate(new Vec3(25 * hx, 0, 0)));
            var tray = Csg.Difference(PrimitiveBuilder.Box(60, 40, 20), PrimitiveBuilder.Box(50, 30, 20).Translate(new Vec3(0, 0, 5))).ToMeshModel(0.001);

            var a = SceneBody.FromMesh("a", tray, 1240, concave: true);
            var b = SceneBody.FromMesh("b", tray, 7850, concave: true);
            Assert.Same(a.EffectiveShape, b.EffectiveShape);
            Assert.NotNull(a.Pieces);
            Assert.NotSame(a.Pieces, b.Pieces);
            Assert.True(a.Pieces!.Zip(b.Pieces!, (x, y) => ReferenceEquals(x, y)).All(same => same));
            Assert.Equal(7850 / 1240.0, b.Mass / a.Mass, 9);   // its own density
            Assert.Equal(a.ModelOffset.X, b.ModelOffset.X, 12);   // the same centre for a uniform density

            var other = SceneBody.FromMesh("c", plate.ToMeshModel(0.001), 1240, concave: true);
            Assert.NotSame(a.EffectiveShape, other.EffectiveShape);   // another mesh, its own hull
            b.Position = new Vec3(1, 2, 3);
            Assert.NotEqual(a.Position, b.Position);   // the state stays each body's
        }
    }
}
