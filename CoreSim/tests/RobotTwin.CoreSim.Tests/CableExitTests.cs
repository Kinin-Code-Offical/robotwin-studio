using System;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [isik-arkasi] A wire leaves an LED behind its light: its legs are under its dome. Held upright it leaves straight down its
    /// legs; set on its side, as in a hole of a body's wall, away from where it shines; never out through the lens. A part that
    /// is no lamp still leaves its pins upwards.
    /// </summary>
    public class CableExitTests
    {
        private readonly ITestOutputHelper _out;

        public CableExitTests(ITestOutputHelper output) => _out = output;

        /// <summary>From the pin of the part to the wire's first free point by it (m), the part held in the air at <paramref name="pose"/>.</summary>
        private Vec3 Leaves(string partId, WorldPose pose)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { Y = -0.3 });
            var part = w.AddComponent(lib, partId, pose);
            part.IsStatic = true;
            var cable = w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = part.Id, Pin = "A" }, 24);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true }, new ApproximateGeometry(w, lib));
            var pts = r.Physics!.CablePoints(cable.Id)!;
            var way = pts[pts.Count - 2] - pts[pts.Count - 1];
            _out.WriteLine($"{partId} (pitch {pose.Pitch:F0}°): from its pin the wire goes {way.X * 1000:F1}, {way.Y * 1000:F1}, {way.Z * 1000:F1} mm");
            return way;
        }

        [Fact]
        public void AWireLeavesAnLedDownItsLegsNotThroughItsLens()
        {
            var way = Leaves("led5-red", new WorldPose { Z = 0.15 });
            Assert.True(way.Z < -0.005, $"upright, its wire goes down from the pin: {way.Z * 1000:F1} mm");
        }

        [Fact]
        public void AnLedOnItsSideLetsItsWireOutBehindItsLight()
        {
            // turned to shine along +x (a lamp in a hole of a wall): the wire leaves along −x, into the body behind it
            var way = Leaves("led5-red", new WorldPose { Z = 0.15, Pitch = 90 });
            Assert.True(way.X < -0.005, $"behind its light: {way.X * 1000:F1} mm along x");
            Assert.True(Math.Abs(way.Z) < 0.004, $"not up or down: {way.Z * 1000:F1} mm");
        }

        /// <summary>[yere-cikis] Turned over, a part's pins face down: high up its wire leaves them so, close over the ground sideways.</summary>
        [Theory]
        [InlineData(0.15, true)]
        [InlineData(0.03, false)]
        public void AWireDoesNotLeaveStraightAtTheGround(double height, bool down)
        {
            var way = Leaves("resistor", new WorldPose { Z = height, Roll = 180 });
            if (down) Assert.True(way.Z < -0.005, $"{way.Z * 1000:F1} mm");
            else Assert.True(Math.Abs(way.Z) < 0.003, $"{way.Z * 1000:F1} mm");
        }

        [Fact]
        public void APartThatIsNoLampStillLeavesItsPinsUpwards()
        {
            var way = Leaves("resistor", new WorldPose { Z = 0.15 });
            Assert.True(way.Z > 0.005, $"a resistor's wire leaves upwards as before: {way.Z * 1000:F1} mm");
        }
    }
}
