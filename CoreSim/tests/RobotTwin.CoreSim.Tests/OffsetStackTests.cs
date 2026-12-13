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

        /// <summary>An imported part meets as a convex hull: prisms of four and six sides and a wedge, 5 mm aside and turned 4°, on a box and on their like.</summary>
        [Theory]
        [InlineData("block", "box")]
        [InlineData("block", "block")]
        [InlineData("hexagon", "box")]
        [InlineData("hexagon", "hexagon")]
        [InlineData("wedge", "box")]
        [InlineData("wedge", "wedge")]
        [InlineData("cylinder", "box")]
        public void AHullLaidALittleAsideStands(string kind, string under)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            SceneBody Make(string id, string what, double x, double y, double z, double yaw)
            {
                var at = new Vec3(x, y, z + 0.015);
                var b = what == "cylinder" ? SceneBody.Cylinder(id, 0.03, 0.03, 0.3, at, "wood") : SceneBody.Box(id, new Vec3(0.06, 0.06, 0.03), 0.3, at, "wood");
                if (what != "box" && what != "cylinder")
                {
                    int n = what == "hexagon" ? 6 : 4;
                    double r = what == "hexagon" ? 0.032 : 0.03 * Math.Sqrt(2);
                    b.Shape = CollisionShape.ConvexHull(Enumerable.Range(0, 2 * n).Select(k =>
                    {
                        double a = 2 * Math.PI * (k / 2 + (n == 4 ? 0.5 : 0)) / n;
                        return new Vec3(r * Math.Cos(a) * (what == "wedge" && k % 2 == 1 ? 0.8 : 1), r * Math.Sin(a), k % 2 == 0 ? -0.015 : 0.015);
                    }).ToList());
                }

                b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, yaw * Math.PI / 180);
                return s.AddBody(b);
            }

            Make("low", under, 0, 0, 0, 0);
            var top = Make("top", kind, 0.004, 0.003, 0.03, 4);
            var start = top.Position;
            for (int i = 0; i < 3000; i++) s.Step(1e-3);
            double moved = (top.Position - start).Length, tilt = Math.Acos(Math.Min(1, top.Orientation.Rotate(Vec3.UnitZ).Z)) * 180 / Math.PI;
            _out.WriteLine($"{kind} on {under}: moved {moved * 1000:F3} mm, tilted {tilt:F3} deg");
            Assert.True(moved < 3e-4, $"moved {moved * 1000:F2} mm");
            Assert.True(tilt < 0.2, $"tilted {tilt:F2} degrees");
        }
    }
}
