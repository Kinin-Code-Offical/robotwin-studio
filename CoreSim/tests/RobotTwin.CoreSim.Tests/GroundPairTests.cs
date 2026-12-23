using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[zemin-cifti] A pair of materials the world gives its own friction rubs with it on the floor too: a block pushed level under and over it.</summary>
    public class GroundPairTests
    {
        [Theory]
        [InlineData("AHŞAP", "ÇELİK", 0.6)]
        [InlineData("AHŞAP", "ÇELİK", 0.1)]
        public void TheWorldsOwnPairHoldsOnTheFloor(string floor, string block, double mu)
        {
            foreach (var (share, slides) in new[] { (0.9, false), (1.1, true) })
            {
                var w = new WorldDocument();
                w.Environment.FloorMaterial = floor;
                w.FrictionPairs = new List<FrictionPair> { new FrictionPair { A = block, B = floor, StaticFriction = mu, KineticFriction = mu } };
                var o = w.AddBody("box", 0.05, 0.05, 0.02, new WorldPose(), block);
                o.MassKg = 0.2;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                r.Step(0.2);
                var b = r.Physics!.Scene.Bodies.Single(x => x.Id == o.Id);
                double at = b.Position.X;
                for (int i = 0; i < 500; i++)
                {
                    b.AddForce(new Mechanics.Vec3(share * mu * 0.2 * 9.80665, 0, 0));
                    r.Step(1e-3);
                }

                double moved = b.Position.X - at;
                Assert.True(slides ? moved > 0.01 : moved < 1e-4, $"{share} of the pair's grip moved it {moved * 1000:F2} mm");
            }
        }
    }
}
