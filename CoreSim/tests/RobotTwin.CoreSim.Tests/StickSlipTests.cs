using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d2-8] Stick-slip: a 1 kg wooden block on a wooden floor (μs 0.50, μk 0.30) dragged through a 50 N/m spring at
    /// 10 mm/s sticks until the spring pulls μs·m·g, lunges, and stops where the spring has fallen by 2(μs − μk)·m·g (the
    /// classical oscillator; its friction falls from static to kinetic along the Stribeck curve as it slides). Every cycle
    /// alike.
    /// </summary>
    public class StickSlipTests
    {
        private readonly ITestOutputHelper _out;

        public StickSlipTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ABlockDraggedThroughASpringSticksAndSlipsAsTheClassicalOscillatorSays()
        {
            const double K = 50, Vd = 0.01, G = 9.81;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var floor = s.AddBody(SceneBody.Box("floor", new Vec3(2, 0.4, 0.02), 10, new Vec3(0.5, 0, -0.01), "wood"));
            floor.IsStatic = true;
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(0, 0, 0.025), "wood"));
            var pair = Materials.Pair("wood", "wood");
            double x0 = block.Position.X;
            var slips = new List<(double Break, double Stop)>();
            bool moving = false;
            double broke = 0;
            for (int i = 0; i < 25000; i++)
            {
                double f = K * (Vd * i * 1e-3 - (block.Position.X - x0));   // the spring, its far end driven at Vd
                block.AddForce(new Vec3(f, 0, 0));
                s.Step(1e-3);
                double v = block.Velocity.X;
                if (!moving && v > 0.003)
                {
                    moving = true;
                    broke = f;
                }
                else if (moving && v < 0.0005)
                {
                    moving = false;
                    slips.Add((broke, f));
                }
            }

            double fs = pair.StaticFriction * G, drop = 2 * (pair.StaticFriction - pair.KineticFriction) * G;
            foreach (var sl in slips) _out.WriteLine($"broke at {sl.Break:F3} N (μs·m·g {fs:F3}), the spring fell {sl.Break - sl.Stop:F3} N (2(μs − μk)·m·g {drop:F3})");
            if (slips.Count >= 2)   // [d21-1b] the first cycle's numbers (every cycle alike, checked below)
                ValidationRecord.Cells("mech.stick-slip", ValidationRecord.Text("{0} N; {1} N", "{0} N; {1} N", ValidationRecord.Num(fs, "0.000"), ValidationRecord.Num(drop, "0.000")),
                    ValidationRecord.Text("{0} N; {1} N, {2} döngüde de", "{0} N; {1} N, all {2} cycles", ValidationRecord.Num(slips[0].Break, "0.000"), ValidationRecord.Num(slips[0].Break - slips[0].Stop, "0.000"),
                        (slips.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), slips.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                    ValidationRecord.Text("{0} N; {1} N", "{0} N; {1} N", ValidationRecord.Num(slips[0].Break - fs, "+0.000"), ValidationRecord.Num(slips[0].Break - slips[0].Stop - drop, "+0.000")),
                    ValidationRecord.Text("{0}; {1}", "{0}; {1}", ValidationRecord.Pct((slips[0].Break / fs - 1) * 100, "+0.0"), ValidationRecord.Pct(((slips[0].Break - slips[0].Stop) / drop - 1) * 100, "+0.0")));
            Assert.True(slips.Count >= 2, "it sticks and slips over and over");
            foreach (var sl in slips)
            {
                Assert.InRange(sl.Break, 0.99 * fs, 1.02 * fs);
                Assert.InRange(sl.Break - sl.Stop, 0.97 * drop, 1.03 * drop);
            }

            Assert.Equal(slips[0].Break, slips[^1].Break, 2 * K * Vd * 1e-3);   // every cycle alike, to what the spring gains in two steps
        }
    }
}
