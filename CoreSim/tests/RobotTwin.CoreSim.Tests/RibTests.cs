using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[rib] SolidWorks' rib as a feature: a gusset filled from its line to the part, editable afterwards.</summary>
    public class RibTests
    {
        /// <summary>An L bracket: a 40 mm floor and a 40 mm wall, both 5 mm thick, 20 mm wide (along Z).</summary>
        private static (ModelDocument Doc, ModelObject Bracket) Bracket()
        {
            var outline = new List<Vec2> { new Vec2(0, 0), new Vec2(40, 0), new Vec2(40, 5), new Vec2(5, 5), new Vec2(5, 40), new Vec2(0, 40) };
            var mesh = PrimitiveBuilder.Extrude(outline, new List<List<Vec2>>(), 20);
            var doc = new ModelDocument();
            return (doc, ModelOps.AddMesh(doc, mesh, "Braket"));
        }

        [Fact]
        public void ARibInTheCornerFillsTheTriangleToTheWalls()
        {
            var (_, bracket) = Bracket();
            double bare = bracket.LocalMesh().Volume();
            Assert.Equal(375 * 20, bare, 3);
            double z = (bracket.LocalMesh().Bounds.Min.Z + bracket.LocalMesh().Bounds.Max.Z) / 2;
            var f = ModelFeatures.AddRib(bracket, new Vec3(5, 30, z), new Vec3(30, 5, z), Vec3.UnitZ, 4);
            Assert.True(bracket.LocalMesh().IsClosed);
            Assert.Equal(bare + 25 * 25 / 2.0 * 4, bracket.LocalMesh().Volume(), 1);   // the triangle (5,5)-(30,5)-(5,30), 4 mm thick

            f.Thickness = 6;   // edited afterwards: thicker
            Assert.Equal(bare + 25 * 25 / 2.0 * 6, bracket.LocalMesh().Volume(), 1);
            f.Suppressed = true;
            Assert.Equal(bare, bracket.LocalMesh().Volume(), 3);
        }

        [Fact]
        public void TheRibGoesTowardsThePartWhicheverWayItsLineIsDrawn()
        {
            var (_, a) = Bracket();
            var (_, b) = Bracket();
            double z = (a.LocalMesh().Bounds.Min.Z + a.LocalMesh().Bounds.Max.Z) / 2;
            ModelFeatures.AddRib(a, new Vec3(5, 30, z), new Vec3(30, 5, z), Vec3.UnitZ, 4);
            ModelFeatures.AddRib(b, new Vec3(30, 5, z), new Vec3(5, 30, z), Vec3.UnitZ * -1, 4);   // drawn the other way, the normal flipped
            Assert.Equal(a.LocalMesh().Volume(), b.LocalMesh().Volume(), 1);
            Assert.True(a.LocalMesh().Bounds.Max.X <= 40 + 1e-6);   // never past the part's bounds
        }

        /// <summary>
        /// [kaburga-ucu] A boss on the middle of a plate, a rib each side of it: the first one's line ran on through the boss, and the
        /// whole of its far side was filled up to the boss's top.
        /// </summary>
        [Theory]
        [InlineData(20)]   // the line starts on the boss's wall
        [InlineData(17)]   // or inside it
        public void ARibBesideABossLeavesTheFarSideEmpty(double from)
        {
            var doc = new ModelDocument();
            var plate = PrimitiveBuilder.Box(100, 44, 10).Translate(new Vec3(0, 0, 5));
            var boss = PrimitiveBuilder.Box(40, 40, 24).Translate(new Vec3(0, 0, 22));   // a square one, its walls at ±20
            var part = ModelOps.AddMesh(doc, Csg.Union(plate, boss), "Yatak");
            double bare = part.LocalMesh().Volume(), slope = 20.0 / 25, high = 10 + 20;
            Assert.Equal(100 * 44 * 10 + 40 * 40 * 24, bare, 3);
            Vec3 On(double x, int way) => new Vec3(way * x, 0, high - slope * (x - 20));   // 30 high at the wall, on the plate at 45
            var shift = part.LocalMesh().Bounds.Min - new Vec3(-50, -22, 0);

            ModelFeatures.AddRib(part, On(from, 1) + shift, On(45, 1) + shift, Vec3.UnitY, 6);
            Assert.Equal(bare + 25 * 20 / 2.0 * 6, part.LocalMesh().Volume(), 1);
            ModelFeatures.AddRib(part, On(45, -1) + shift, On(from, -1) + shift, Vec3.UnitY, 6);
            Assert.Equal(bare + 2 * (25 * 20 / 2.0 * 6), part.LocalMesh().Volume(), 1);
            Assert.True(part.LocalMesh().IsClosed);
        }

        /// <summary>[kaburga-ucu] A line drawn over the whole part, both sides of the boss: it fills both, as it always did.</summary>
        [Fact]
        public void ARibWhoseLineRunsOverTheBossFillsBothSides()
        {
            var doc = new ModelDocument();
            var part = ModelOps.AddMesh(doc, Csg.Union(PrimitiveBuilder.Box(100, 44, 10).Translate(new Vec3(0, 0, 5)), PrimitiveBuilder.Box(40, 40, 24).Translate(new Vec3(0, 0, 22))), "Yatak");
            double bare = part.LocalMesh().Volume();
            var shift = part.LocalMesh().Bounds.Min - new Vec3(-50, -22, 0);
            ModelFeatures.AddRib(part, new Vec3(-45, 0, 20) + shift, new Vec3(45, 0, 20) + shift, Vec3.UnitY, 6);
            Assert.Equal(bare + 2 * 30 * 10 * 6, part.LocalMesh().Volume(), 0);   // a wall 10 high from the boss to the plate's ends
        }
    }
}
