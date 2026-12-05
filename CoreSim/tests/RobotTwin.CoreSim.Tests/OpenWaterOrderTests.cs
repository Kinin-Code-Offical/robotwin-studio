using System;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bug] An outside test of 0.12: a float in an upper pool, with a second pool below it, floated at 860 mm when the
    /// upper pool was made first and sank to 276 mm when the lower one was. A part takes the water of the basin it is in,
    /// whatever order the basins were made in.
    /// </summary>
    public class OpenWaterOrderTests
    {
        private readonly ITestOutputHelper _out;

        public OpenWaterOrderTests(ITestOutputHelper output) => _out = output;

        private static double FloatHeight(bool lowerFirst)
        {
            var w = new WorldDocument();
            WorldObject Pool(double z)
            {
                var p = w.AddBody("box", 1.0, 1.0, 0.3, new WorldPose { Z = z }, "PLA");
                p.Parameters[WorldPhysics.WaterKey] = "water";
                return p;
            }

            if (lowerFirst)
            {
                Pool(0.0);
                Pool(0.6);
            }
            else
            {
                Pool(0.6);
                Pool(0.0);
            }

            // a 0.2 m wooden cube (about half the density of water) dropped into the upper pool, whose surface is at 0.9 m
            var cube = w.AddBody("box", 0.2, 0.2, 0.2, new WorldPose { Z = 0.85 }, "AHŞAP");
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            return p.Scene.FindBody(cube.Id)!.Position.Z;
        }

        [Fact]
        public void AFloatTakesItsOwnPoolsWaterWhicheverPoolWasMadeFirst()
        {
            double upperFirst = FloatHeight(false), lowerFirst = FloatHeight(true);
            _out.WriteLine($"cube centre after 3 s: upper pool first {upperFirst * 1000:F1} mm, lower pool first {lowerFirst * 1000:F1} mm (upper surface 900 mm)");
            Assert.InRange(upperFirst, 0.8, 0.95);
            Assert.Equal(upperFirst, lowerFirst, 6);
        }
    }
}
