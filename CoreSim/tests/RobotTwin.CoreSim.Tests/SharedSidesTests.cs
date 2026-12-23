using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ayni-kenar] Two parts of one size square on each other have their sides on one line. Whether a corner lies a rounding in or out
    /// of the other's side is chance, and between one in and one out the clip told of a crossing anywhere along the side: a contact
    /// where no corner is, elsewhere at every step, with a share of the load.
    /// </summary>
    public class SharedSidesTests
    {
        private readonly ITestOutputHelper _out;

        public SharedSidesTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void PartsOfOneSizeMeetAtTheCornersOfWhatTheyShare(bool hulls, bool aside)
        {
            int told = 0, strays = 0;
            string first = "";
            for (int seed = 0; seed < 40; seed++)
            {
                var r = new Random(seed * 71 + 9);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                var size = new Vec3(U(0.01, 0.1), U(0.01, 0.1), U(0.005, 0.05));
                double yaw = r.NextDouble() * 6.28;
                var turn = Quat.FromAxisAngle(Vec3.UnitZ, yaw);
                Vec3 at = new Vec3(U(-1, 1), U(-1, 1), U(0.5, 2));
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, SleepEnabled = false };
                var parts = new List<SceneBody>();
                for (int i = 0; i < 3; i++)
                {
                    // (aside: one along the other by up to a third, two of their sides still on one line)
                    var b = s.AddBody(SceneBody.Box("b" + i, size, 0.2, at + Vec3.UnitZ * (i * size.Z) + turn.Rotate(Vec3.UnitX) * (aside && i == 1 ? U(-0.3, 0.3) * size.X : 0)));
                    if (hulls) b.Shape = CollisionShape.ConvexHull(Corners(size));
                    b.Orientation = turn;
                    b.IsStatic = i == 0;
                    parts.Add(b);
                }

                var met = new List<ContactSample>();
                for (int k = 0; k < 200; k++)
                {
                    s.Step(1e-3);
                    met.Clear();
                    s.CopyContacts(met);
                    foreach (var c in met)
                    {
                        told++;
                        // at one part's side each way across the faces
                        Vec3 a = c.A.Orientation.InverseRotate(c.Point - c.A.Position), b = c.B!.Orientation.InverseRotate(c.Point - c.B.Position);
                        double Side(double p, double q, double l) => Math.Min(Math.Abs(Math.Abs(p) - 0.5 * l), Math.Abs(Math.Abs(q) - 0.5 * l));
                        double off = Math.Max(Side(a.X, b.X, size.X), Side(a.Y, b.Y, size.Y));
                        if (off <= 2e-5) continue;
                        if (strays++ == 0) first = $"seed {seed}, step {k}: {off * 1e3:F2} mm from the nearest corner, bearing {c.NormalForce:F3} N";
                    }
                }

                Assert.True((parts[2].Position - at - Vec3.UnitZ * (2 * size.Z)).Length < 1e-4, $"seed {seed}: the top one went {(parts[2].Position - at - Vec3.UnitZ * (2 * size.Z)).Length * 1e3:F3} mm");
            }

            _out.WriteLine($"{(hulls ? "hulls" : "boxes")}{(aside ? ", one aside" : "")}: {told} contacts, {strays} at no corner. {first}");
            Assert.True(told > 1000 && strays == 0, $"{strays} of {told} contacts at no corner; {first}");
        }

        private static Vec3[] Corners(Vec3 size) => (from x in new[] { -0.5, 0.5 } from y in new[] { -0.5, 0.5 } from z in new[] { -0.5, 0.5 } select new Vec3(x * size.X, y * size.Y, z * size.Z)).ToArray();
    }
}
