using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[degmeden-sekme] What falls bounces where it meets, not a substep's way above it, and as fast as it came by its bounce.</summary>
    public class ContactMeetTests
    {
        private readonly ITestOutputHelper _out;

        public ContactMeetTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.1)]
        [InlineData(0.37)]
        [InlineData(1.2)]
        public void ABallComesDownToTheFloorBeforeItBounces(double height)
        {
            var scene = new PhysicsScene();
            var ball = SceneBody.Sphere("b", 0.02, 0.25, new Vec3(0, 0, 0.02 + height), "steel");
            ball.LinearDrag = ball.AngularDrag = 0;
            scene.AddBody(ball);
            double h = scene.MaxSubstep, lowest = 1, down = 0, up = 0;
            for (int i = 0; i < 4000 && up == 0; i++)
            {
                double before = ball.Velocity.Z;
                scene.Step(h);
                lowest = Math.Min(lowest, ball.Position.Z - 0.02);
                if (before < 0 && ball.Velocity.Z > 0) (down, up) = (-before, ball.Velocity.Z);
            }

            _out.WriteLine($"from {height} m: {down:F4} → {up:F4} m/s ({up / down:F4}), lowest {lowest * 1e6:F2} µm, a substep's way {down * h * 1e6:F0} µm");
            Assert.InRange(lowest, -2e-5, 2e-5);
            Assert.InRange(down / Math.Sqrt(2 * 9.81 * height), 0.99, 1.001);
        }

        /// <summary>
        /// [eklemli-sekme] One of a pair on a joint comes down to the floor too: held to the speed that closes a contact within the next substep, it turned back a third of a
        /// millimetre above the floor on the average of these drops, and as much as a millimetre.
        /// </summary>
        [Theory]
        [InlineData(JointKind.Fixed)]
        [InlineData(JointKind.Hinge)]
        [InlineData(JointKind.Ball)]
        [InlineData(JointKind.Slider)]
        public void OneOfAPairOnAJointComesDownToTheFloorBeforeItBounces(JointKind kind)
        {
            var rng = new Random(3);
            double highest = 0, deepest = 0, gained = 0;
            for (int run = 0; run < 40; run++)
            {
                double U(double from, double to) => from + (to - from) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                s.AddBody(SceneBody.StaticBox("floor", new Vec3(2, 2, 0.1), new Vec3(0, 0, -0.05), Quat.Identity, "steel"));
                double height = U(0.05, 0.8);
                var low = s.AddBody(SceneBody.Sphere("low", 0.01, 0.05, new Vec3(0, 0, height + 0.01), "steel"));
                var high = s.AddBody(SceneBody.Sphere("high", 0.01, 0.05, new Vec3(U(-0.03, 0.03), 0, height + 0.05), "steel"));
                s.AddJoint(kind, low, high, (low.Position + high.Position) * 0.5, kind == JointKind.Slider ? Vec3.UnitZ : Vec3.UnitY);
                var (up, deep, gain) = Drop(s, new[] { low }, 0.01);
                (highest, deepest, gained) = (Math.Max(highest, up), Math.Max(deepest, deep), Math.Max(gained, gain));
            }

            _out.WriteLine($"{kind}: turns at most {highest * 1e6:F2} µm above the floor and {deepest * 1e6:F2} µm in it, {gained:P3} more energy after a substep");
            Assert.InRange(highest, 0, 2e-5);
            Assert.InRange(deepest, 0, 2e-5);
            Assert.InRange(gained, 0, 1e-3);
        }

        /// <summary>[eklemli-sekme] And so do three balls that fall side by side, a tenth of a millimetre between them: each has two others and the floor about it.</summary>
        [Fact]
        public void BallsThatFallSideBySideComeDownToTheFloorBeforeTheyBounce()
        {
            double highest = 0, deepest = 0, gained = 0;
            for (int run = 0; run < 40; run++)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                s.AddBody(SceneBody.StaticBox("floor", new Vec3(2, 2, 0.1), new Vec3(0, 0, -0.05), Quat.Identity, "steel"));
                double height = 0.05 + 0.0193 * run;
                var balls = Enumerable.Range(-1, 3).Select(i => s.AddBody(SceneBody.Sphere("b" + i, 0.01, 0.05, new Vec3(i * 0.0201, 0, height + 0.01), "steel"))).ToArray();
                var (up, deep, gain) = Drop(s, balls, 0.01);
                (highest, deepest, gained) = (Math.Max(highest, up), Math.Max(deepest, deep), Math.Max(gained, gain));
            }

            _out.WriteLine($"three balls: turn at most {highest * 1e6:F2} µm above the floor and {deepest * 1e6:F2} µm in it, {gained:P3} more energy after a substep");
            Assert.InRange(highest, 0, 2e-5);
            Assert.InRange(deepest, 0, 2e-5);
            Assert.InRange(gained, 0, 1e-3);
        }

        /// <summary>Until each of the spheres has turned back once: the highest above the floor one did, the deepest one was in it, and the most energy a substep gave (of what fell).</summary>
        private static (double Up, double Deep, double Gain) Drop(PhysicsScene s, SceneBody[] spheres, double radius)
        {
            double Energy() => s.Bodies.Where(b => !b.IsStatic).Sum(b =>
            {
                var w = b.Orientation.InverseRotate(b.AngularVelocity);
                return 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * (b.Inertia.X * w.X * w.X + b.Inertia.Y * w.Y * w.Y + b.Inertia.Z * w.Z * w.Z) + b.Mass * 9.81 * b.Position.Z;
            });
            var turned = new bool[spheres.Length];
            double first = Energy(), was = first, up = 0, deep = 0, gain = 0;
            for (int i = 0; i < 2000 && turned.Contains(false); i++)
            {
                var before = spheres.Select(b => b.Velocity.Z).ToArray();
                s.Step(s.MaxSubstep);
                for (int k = 0; k < spheres.Length; k++)
                {
                    double above = spheres[k].Position.Z - radius;
                    deep = Math.Max(deep, -above);
                    if (turned[k] || !(before[k] < -0.3) || !(spheres[k].Velocity.Z > before[k] + 0.3)) continue;
                    turned[k] = true;
                    up = Math.Max(up, above);
                }

                double now = Energy();
                (gain, was) = (Math.Max(gain, (now - was) / first), now);
            }

            Assert.DoesNotContain(false, turned);
            return (up, deep, gain);
        }
    }
}
