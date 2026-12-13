using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-lab] [en-yakin] Every convex shape dropped on every other at random: nothing gets in. The meetings of corners, rims and
    /// faces left some out (a box's edge across a cylinder's side, two cylinders crossing, a pointed hull on a ball), and a hull's
    /// outside was told by its faces' planes, so a ball beside a sharp edge was pushed by a contact that was not there.
    /// </summary>
    public class RandomLabShapePairTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabShapePairTests(ITestOutputHelper output) => _out = output;

        private static Vec3 Around(Random rng)
        {
            double z = 2 * rng.NextDouble() - 1, t = 2 * Math.PI * rng.NextDouble(), r = Math.Sqrt(1 - z * z);
            return new Vec3(r * Math.Cos(t), r * Math.Sin(t), z);
        }

        private static CollisionShape Hull(Random rng, Vec3 size, int corners) =>
            CollisionShape.ConvexHull(Enumerable.Range(0, corners).Select(_ => Around(rng)).Select(d => new Vec3(d.X * size.X / 2, d.Y * size.Y / 2, d.Z * size.Z / 2)).ToList());

        private static SceneBody Make(string id, string shape, Random rng, Vec3 size, double mass, Vec3 at)
        {
            var b = shape == "sphere" ? SceneBody.Sphere(id, size.X / 2, mass, at, "wood")
                : shape == "cylinder" ? SceneBody.Cylinder(id, size.X / 2, size.Z, mass, at, "wood") : SceneBody.Box(id, size, mass, at, "wood");
            if (shape == "hull") b.Shape = Hull(rng, size, 14);
            // a third of them square to the axes, where faces and edges lie along each other
            b.Orientation = Quat.FromAxisAngle(Around(rng), rng.Next(3) == 0 ? Math.PI / 2 * rng.Next(4) : Math.PI * rng.NextDouble());
            return b;
        }

        [Theory]
        [InlineData("box")]
        [InlineData("cylinder")]
        [InlineData("hull")]
        [InlineData("sphere")]
        public void NoShapeGetsIntoAnother(string low)
        {
            foreach (string top in new[] { "box", "cylinder", "hull", "sphere" })
            {
                double worst = 0;
                int worstSeed = -1;
                for (int seed = 0; seed < 80; seed++)
                {
                    var rng = new Random(seed);
                    double U(double a, double b) => a + (b - a) * rng.NextDouble();
                    var s = new PhysicsScene { AirDensity = 0 };
                    var under = s.AddBody(Make("low", low, rng, new Vec3(U(0.08, 0.2), U(0.08, 0.2), U(0.05, 0.2)), 5, new Vec3(0, 0, 0.5)));
                    under.IsStatic = true;
                    var on = s.AddBody(Make("top", top, rng, new Vec3(U(0.01, 0.08), U(0.01, 0.08), U(0.01, 0.08)), 0.2, new Vec3(U(-0.02, 0.02), U(-0.02, 0.02), 0.75)));
                    for (int i = 0; i < 800; i++)
                    {
                        s.Step(1e-3);
                        // the faller's middle inside the fixed solid
                        if (!under.EffectiveShape!.SignedDistance(under.Orientation.InverseRotate(on.Position - under.Position), 1, out double d, out _) || -d <= worst) continue;
                        (worst, worstSeed) = (-d, seed);
                    }
                }

                _out.WriteLine($"{top} on {low}: {worst * 1000:F2} mm in at most");
                Assert.True(worst < 1e-3, $"a {top} on a {low} (seed {worstSeed}) got {worst * 1000:F1} mm in");
            }
        }

        /// <summary>[keskin-govde] A point off a hull is as far from it as its nearest point, past its edges and tips too.</summary>
        [Fact]
        public void AHullsOutsideIsAsFarAsItsNearestPoint()
        {
            double worst = 0;
            for (int seed = 0; seed < 300; seed++)
            {
                var rng = new Random(seed);
                var size = new Vec3(0.01 + 0.1 * rng.NextDouble(), 0.01 + 0.1 * rng.NextDouble(), 0.01 + 0.1 * rng.NextDouble());
                var corners = Enumerable.Range(0, 4 + rng.Next(10)).Select(_ => Around(rng)).Select(d => new Vec3(d.X * size.X, d.Y * size.Y, d.Z * size.Z)).ToList();
                var hull = CollisionShape.ConvexHull(corners);
                if (!hull.HasSolid) continue;
                var p = Around(rng) * (0.15 + 0.1 * rng.NextDouble());
                Assert.True(hull.SignedDistance(p, 1, out double d, out var n));
                // no corner is nearer along its normal (a lower bound), and some of the hull is that near (its own point there is inside or on it)
                double reach = corners.Max(c => c.Dot(n));
                worst = Math.Max(worst, Math.Abs(p.Dot(n) - reach - d));
                Assert.True(hull.SignedDistance(p - n * (d + 1e-6), 1, out double at, out _) && at < 2e-6, $"seed {seed}: the hull is not where it is said to be");
            }

            _out.WriteLine($"within {worst * 1e9:F3} nm of the support along the normal");
            Assert.True(worst < 1e-6, $"{worst * 1000:F4} mm");
        }
    }
}
