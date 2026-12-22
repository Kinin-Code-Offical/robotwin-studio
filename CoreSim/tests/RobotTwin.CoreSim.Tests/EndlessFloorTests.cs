using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sonsuz-taban] An endless floor: seen by the sensors everywhere, without walls, kept in the file only when it is on.</summary>
    public class EndlessFloorTests
    {
        [Fact]
        public void TheSensorsSeeAnEndlessFloorEverywhere()
        {
            var env = new WorldSpec { Width = 4, Depth = 3 };
            Assert.Equal(-2, new FloorOptics(env).At(2.5, 0).Tape);   // past the edge of a bounded floor
            env.Endless = true;
            var optics = new FloorOptics(env);
            foreach (double x in new[] { 0, 2.5, 500, -30000 })
                Assert.Equal(optics.At(0, 0).Diffuse, optics.At(x, -x).Diffuse, 9);
            Assert.Equal(-1, optics.At(500, 500).Tape);
        }

        [Fact]
        public void AnEndlessFloorHasNoWalls()
        {
            var env = new WorldSpec { Walls = true };
            Assert.True(env.HasWalls);
            Assert.True(env.ToArena().Walls);
            env.Endless = true;
            Assert.False(env.HasWalls);
            Assert.False(env.ToArena().Walls);
            Assert.True(env.Walls);   // the choice is kept for when it is bounded again
        }

        [Fact]
        public void TheFileKeepsItAndAnOlderFileIsBounded()
        {
            var world = WorldDocument.Empty("Boş");
            Assert.True(world.Environment.Endless);
            string json = world.ToJson();
            Assert.True(WorldDocument.FromJson(json).Environment.Endless);
            world.Environment.Endless = false;
            json = world.ToJson();
            Assert.DoesNotContain("endless", json, System.StringComparison.OrdinalIgnoreCase);
            Assert.False(WorldDocument.FromJson(json).Environment.Endless);
        }
    }
}
