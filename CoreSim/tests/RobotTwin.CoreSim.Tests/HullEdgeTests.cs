using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kenar-govde] Two wedges crossing edge on edge, one pressed a known way into the other: they meet where the edges cross,
    /// along what is square to both, as deep as they were put. No face of either says so, and the nearest one had them
    /// millimetres inside each other in the substep they touched.
    /// </summary>
    public class HullEdgeTests
    {
        private readonly ITestOutputHelper _out;

        public HullEdgeTests(ITestOutputHelper output) => _out = output;

        /// <summary>A prism over a ridge along x at the origin, opening upwards (or downwards).</summary>
        private static SceneBody Wedge(string id, double half, double wide, double tall, bool up)
        {
            double z = up ? tall : -tall;
            var body = SceneBody.Box(id, new Vec3(2 * half, 2 * wide, tall), 0.2, Vec3.Zero, "steel");
            body.Shape = CollisionShape.ConvexHull(new[]
            {
                new Vec3(-half, 0, 0), new Vec3(half, 0, 0), new Vec3(-half, -wide, z), new Vec3(half, -wide, z), new Vec3(-half, wide, z), new Vec3(half, wide, z),
            });
            return body;
        }

        [Fact]
        public void WedgesMeetWhereTheirEdgesCross()
        {
            double worst = 0, lean = 0, aside = 0;
            int met = 0;
            string who = string.Empty;
            for (int seed = 0; seed < 300; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false };
                var a = s.AddBody(Wedge("a", U(0.01, 0.04), U(0.01, 0.03), U(0.01, 0.03), true));
                var b = s.AddBody(Wedge("b", U(0.01, 0.04), U(0.01, 0.03), U(0.01, 0.03), false));
                double deep = U(0.0001, 0.0005);
                var turn = new Quat(U(-1, 1), U(-1, 1), U(-1, 1), U(-1, 1)).Normalized();
                var up = turn.Rotate(Vec3.UnitZ);
                var at = new Vec3(U(-1, 1), U(-1, 1), U(-1, 1));
                // a's ridge over b's, crossing at 30 to 150 degrees near both their middles
                Vec3 Ridge(SceneBody body) => body.Orientation.Rotate(Vec3.UnitX);
                a.Orientation = turn;
                b.Orientation = turn * Quat.FromAxisAngle(Vec3.UnitZ, U(Math.PI / 6, Math.PI * 5 / 6));
                a.Position = at - up * deep + Ridge(a) * U(-0.004, 0.004);
                b.Position = at + Ridge(b) * U(-0.004, 0.004);
                var list = new List<ContactSample>();
                a.Velocity = up * -0.01;
                s.Step(1e-5);
                s.CopyContacts(list);
                if (list.Count == 0) continue;   // (the list is of contacts that push)
                met++;
                double off = list.Max(c => Math.Abs(c.Penetration - deep)), bent = list.Max(c => 1 - Math.Abs(c.Normal.Dot(up))), far = list.Max(c => (c.Point - at).Length);
                if (off > worst) (worst, who) = (off, $"seed {seed}: {list.Max(c => c.Penetration) * 1000:F3} mm for {deep * 1000:F3}");
                lean = Math.Max(lean, bent);
                aside = Math.Max(aside, far);
            }

            _out.WriteLine($"{met} of 300 met; depth off by {worst * 1e6:F1} um at most ({who}), the normal by {Math.Acos(1 - lean) * 180 / Math.PI:F2} deg, the point {aside * 1000:F3} mm from the crossing");
            Assert.Equal(300, met);
            Assert.True(worst < 3e-5, who);
            Assert.True(lean < 1e-4, $"the normal is {Math.Acos(1 - lean) * 180 / Math.PI:F1} degrees off");
            Assert.True(aside < 1e-3, $"{aside * 1000:F2} mm from where the edges cross");
        }
    }
}
