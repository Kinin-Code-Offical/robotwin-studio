using System;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d2-9] A round body's blow is Hertz's elastic contact: a 20 mm steel ball dropped 0.5 m on a steel block presses
    /// (4/3)·E*·√R·δ^(3/2) at most, δ = (15·m·v²/(16·E*·√R))^⅖, for 2.87·(m²/(R·E*²·v))^⅕; a rubber ball on the same block
    /// presses far less, for far longer.
    /// </summary>
    public class HertzImpactTests
    {
        private readonly ITestOutputHelper _out;

        public HertzImpactTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("steel")]
        [InlineData("rubber")]
        public void ABallDroppedOnSteelPressesAndLastsAsHertzSays(string material)
        {
            const double R = 0.01, Drop = 0.5;
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.1, 0.1, 0.05), 10, new Vec3(0, 0, -0.025), "steel"));
            block.IsStatic = true;
            var mat = StructuralMaterial.For(material);
            var ball = s.AddBody(SceneBody.Sphere("ball", R, mat.Density * 4.0 / 3 * Math.PI * R * R * R, new Vec3(0, 0, R + Drop), material));
            ball.DragArea = Vec3.Zero;
            double impact = 0;
            for (int i = 0; i < 400 && impact == 0; i++)
            {
                s.Step(1e-3);
                if (ball.PeakImpactForce > 0) impact = ball.PeakImpactForce;
            }

            var steel = StructuralMaterial.For("steel");
            double v = Math.Sqrt(2 * 9.81 * Drop), m = ball.Mass;
            double es = 1 / ((1 - mat.Nu * mat.Nu) / mat.E + (1 - steel.Nu * steel.Nu) / steel.E);
            double delta = Math.Pow(15 * m * v * v / (16 * es * Math.Sqrt(R)), 0.4);
            double peak = 4.0 / 3 * es * Math.Sqrt(R) * Math.Pow(delta, 1.5), duration = 2.868 * Math.Pow(m * m / (R * es * es * v), 0.2);
            _out.WriteLine($"{material}: {impact:F0} N for {ball.PeakImpactDuration * 1e6:F1} µs at {ball.PeakImpactSpeed:F3} m/s (Hertz {peak:F0} N for {duration * 1e6:F1} µs at {v:F3})");
            double took = ball.PeakImpactDuration;   // [d21-1b] steel and rubber in one row
            ValidationRecord.Gather("mech.hertz", material == "steel" ? 0 : 1, 2, (Peak: peak, Dur: duration, Got: impact, Took: took), r =>
            {
                ValidationRecord.Cell Pair(Func<int, double> f, Func<int, double> t) => ValidationRecord.Text("{0} µs'de {1} N / {2} µs'de {3} N", "{1} N for {0} µs / {3} N for {2} µs",
                    ValidationRecord.Num(t(0) * 1e6, "0.0"), ValidationRecord.Num(f(0), "0"), ValidationRecord.Num(t(1) * 1e6, "0.0"), ValidationRecord.Num(f(1), "0"));
                ValidationRecord.Cells("mech.hertz", Pair(i => r[i].Peak, i => r[i].Dur), Pair(i => r[i].Got, i => r[i].Took),
                    ValidationRecord.Text("{0} N; {1}", "{0} N; {1}", ValidationRecord.Num(r[0].Got - r[0].Peak, "+0"), ValidationRecord.Num(r[1].Got - r[1].Peak, "+0")),
                    ValidationRecord.Text("{0}; {1}", "{0}; {1}", ValidationRecord.Pct((r[0].Got / r[0].Peak - 1) * 100, "+0.0"), ValidationRecord.Pct((r[1].Got / r[1].Peak - 1) * 100, "+0")));
            });
            Assert.InRange(impact, 0.95 * peak, 1.05 * peak);
            Assert.InRange(ball.PeakImpactDuration, 0.95 * duration, 1.05 * duration);
        }
    }
}
