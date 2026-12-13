using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kayik-yigin] A box set on another a little aside both ways has one corner of each inside the other's face: two points on
    /// a diagonal, and it tipped about them. Their faces overlap in a rectangle, and its four corners carry it: ten blocks
    /// laid with up to 2 mm of slip stand, as they do.
    /// </summary>
    public class OffsetStackTests
    {
        private readonly ITestOutputHelper _out;

        public OffsetStackTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(1, 0.002, 0)]
        [InlineData(10, 0.002, 0)]
        [InlineData(10, 0.002, 3)]
        [InlineData(10, 0.005, 5)]
        public void BlocksLaidALittleAsideStand(int high, double aside, double turned)
        {
            double worst = 0, worstTilt = 0;
            for (int seed = 0; seed < 6; seed++)
            {
                var rng = new Random(seed);
                double U(double r) => (2 * rng.NextDouble() - 1) * r;
                var s = new PhysicsScene { AirDensity = 0 };
                var size = new Vec3(0.06, 0.06, 0.03);
                var blocks = Enumerable.Range(0, high + 1).Select(i =>
                {
                    var b = s.AddBody(SceneBody.Box("b" + i, size, 0.3, new Vec3(i == 0 ? 0 : high == 1 ? aside : U(aside), i == 0 ? 0 : high == 1 ? aside : U(aside), size.Z * (i + 0.5)), "wood"));
                    b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, U(turned) * Math.PI / 180);
                    return b;
                }).ToList();
                var start = blocks.Select(b => b.Position).ToList();
                for (int i = 0; i < 3000; i++) s.Step(1e-3);
                for (int i = 0; i < blocks.Count; i++)
                {
                    worst = Math.Max(worst, (blocks[i].Position - start[i]).Length);
                    worstTilt = Math.Max(worstTilt, Math.Acos(Math.Min(1, blocks[i].Orientation.Rotate(Vec3.UnitZ).Z)) * 180 / Math.PI);
                }
            }

            _out.WriteLine($"{high} on one, {aside * 1000} mm aside, {turned} deg: moved {worst * 1000:F3} mm, tilted {worstTilt:F3} deg at most");
            Assert.True(worst < 1e-3, $"a block moved {worst * 1000:F2} mm");
            Assert.True(worstTilt < 0.5, $"a block tilted {worstTilt:F2} degrees");
        }
    }
}
