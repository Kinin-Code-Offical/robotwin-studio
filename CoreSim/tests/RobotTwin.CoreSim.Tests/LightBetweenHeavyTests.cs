using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yigin-oturma] A ball of 2 to 5 kg falls on a tumbling box of 5 to 12 g: the box is caught between it and the floor by thousands of newtons, and is thrown
    /// off by no more than the ball brought. Where its points did not settle at once they were left half solved: one drop in thirty gave the two over a
    /// hundredth more energy than there was, one in fifty over a tenth, at any step.
    /// </summary>
    public class LightBetweenHeavyTests
    {
        private readonly ITestOutputHelper _out;

        public LightBetweenHeavyTests(ITestOutputHelper output) => _out = output;

        private static readonly string[] Stuff = { "steel", "wood", "PLA", "rubber", "aluminium", "glass" };

        private static PhysicsScene Drop(int seed)
        {
            var rng = new Random(70000 + seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            Vec3 Any(double most) => new Vec3(U(-most, most), U(-most, most), U(-most, most));
            var s = new PhysicsScene { AirDensity = 0 };
            var floor = s.AddBody(SceneBody.Box("floor", new Vec3(2, 2, 0.1), 10, new Vec3(0, 0, -0.05), Stuff[rng.Next(6)]));
            floor.IsStatic = true;
            var box = s.AddBody(SceneBody.Box("box", new Vec3(U(0.02, 0.05), U(0.02, 0.05), U(0.01, 0.05)), U(0.005, 0.012), new Vec3(0, 0, U(0.044, 0.05)), Stuff[rng.Next(6)]));
            box.Orientation = Quat.FromAxisAngle((Any(1) + new Vec3(0, 0, 1e-3)).Normalized(), U(0, 3));
            (box.Velocity, box.AngularVelocity) = (Any(1), Any(60));
            double r = U(0.012, 0.025);
            var ball = s.AddBody(SceneBody.Sphere("ball", r, U(2, 5), new Vec3(U(-0.02, 0.02), U(-0.02, 0.02), 0.1 + r), Stuff[rng.Next(6)]));
            (ball.Velocity, ball.AngularVelocity) = (new Vec3(U(-1, 1), U(-1, 1), U(-2.5, -0.5)), Any(20));
            foreach (var x in s.Bodies) x.DragArea = Vec3.Zero;
            return s;
        }

        [Fact]
        public void ABallOnALightBoxThrowsItNoHarderThanItCame()
        {
            const int Drops = 600;
            var found = new (double Deep, double Gain)[Drops];
            System.Threading.Tasks.Parallel.For(0, Drops, seed =>
            {
                var s = Drop(seed);
                double Energy() => s.KineticEnergy() + s.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass * 9.81 * b.Position.Z);
                double least = Energy(), began = least, gain = 0, deep = 0;
                var list = new List<ContactSample>();
                for (int i = 0; i < 300; i++)
                {
                    s.Step(1e-3);
                    double now = Energy();
                    list.Clear();
                    s.CopyContacts(list);
                    gain = Math.Max(gain, (now - least) / began);
                    double pressed = list.Count > 0 ? list.Max(c => c.Penetration) : 0;
                    if (pressed < 2e-4) least = Math.Min(least, now);   // (what is pressed in is pushed out, and that takes work)
                    deep = Math.Max(deep, pressed);
                }

                found[seed] = (deep, gain);
            });

            int gained = found.Count(x => x.Gain > 0.01), deeper = found.Count(x => x.Deep > 2e-3);
            _out.WriteLine($"{Drops} drops: {gained} gained over 1 %, the most {found.Max(x => x.Gain):P2}; {deeper} went over 2 mm in, the deepest {found.Max(x => x.Deep) * 1000:F2} mm");
            Assert.True(gained <= 1, $"{gained} of {Drops} gained over 1 %");   // (of 4000: 126 before, 1 now)
            Assert.True(deeper <= 1, $"{deeper} of {Drops} over 2 mm in");   // (of 4000: 210 before, 1 now)
        }
    }
}
