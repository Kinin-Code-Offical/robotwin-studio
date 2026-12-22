using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kilcal] Water that its surface tension moves, with particles fine enough for it (<see cref="LiquidBody.Capillary"/>): two narrow legs joined below
    /// stand apart by 2σ·cos θ/(ρg)·(1/d₁ − 1/d₂), as Jurin's law has it for each, and a drop let go stretched goes round and rings.
    /// </summary>
    [Collection("Alone")]
    [Trait("Speed", "Slow")]
    public class CapillaryRiseTests
    {
        private readonly ITestOutputHelper _out;

        public CapillaryRiseTests(ITestOutputHelper output) => _out = output;

        private const double Fine = 0.5e-3;

        private static LiquidBody Water() => new LiquidBody("w", LiquidKind.Water, Fine) { CompressionTolerance = 0.005, Iterations = 8 };

        /// <summary>
        /// How much higher the water stands in a leg of 3 mm than in one of 9 (m), each 6 mm deep, joined under the wall between them, from its volume in
        /// each: read at its highest particles, what climbs the walls was taken for the level.
        /// </summary>
        private static double Apart(string material, double start)
        {
            const double d1 = 3e-3, d2 = 9e-3, between = 1e-3, deep = 6e-3, high = 25e-3, under = 4e-3, level = 7e-3, seconds = 0.4;
            var scene = new PhysicsScene { GroundEnabled = false };
            void Wall(double x0, double x1, double y0, double y1, double z0, double z1, string of) => scene.AddBody(new SceneBody
            {
                Shape = CollisionShape.Box(new Vec3(x1 - x0, y1 - y0, z1 - z0)), Position = new Vec3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), IsStatic = true, Material = of
            });
            const double whole = d1 + between + d2;
            Wall(-0.01, whole + 0.01, -0.01, deep + 0.01, -0.004, 0, "abs");
            Wall(-0.004, 0, -0.004, deep + 0.004, 0, high, material);
            Wall(whole, whole + 0.004, -0.004, deep + 0.004, 0, high, material);
            Wall(d1, d1 + between, 0, deep, under, high, material);
            Wall(0, whole, -0.004, 0, 0, high, "abs");
            Wall(0, whole, deep, deep + 0.004, 0, high, "abs");
            double h1 = level + start * d2 / (d1 + d2), h2 = level - start * d1 / (d1 + d2);
            var water = Water();
            water.Add(LiquidBody.Lattice(Vec3.Zero, new Vec3(whole, deep, high), Fine, p => p.Z < (p.X < d1 ? h1 : p.X > d1 + between ? h2 : under)));
            Assert.True(water.Capillary);
            double sum = 0;
            int samples = 0, steps = (int)(seconds * 1000);
            for (int i = 1; i <= steps; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i <= steps * 5 / 6 || i % 5 != 0) continue;
                int n1 = 0, n2 = 0;
                for (int k = 0; k < water.Count; k++)
                {
                    var p = water.Position(k);
                    if (p.Z < under) continue;
                    if (p.X < d1) n1++;
                    else if (p.X > d1 + between) n2++;
                }

                sum += (n1 / (d1 * deep) - n2 / (d2 * deep)) * Fine * Fine * Fine;
                samples++;
            }

            return sum / samples;
        }

        /// <summary>
        /// Let go level, and with the narrow leg 6 mm higher: on glass from level 3.4 to 4.1 mm and from 6 mm 3.0 to 4.0 over eight nudged runs (a Linux run 4.3
        /// and 2.9), for the law's 3.0: the contact line holds and slips, and where it comes to rest hangs on the way, 0.7 mm at most between the two in those
        /// runs (the levels stand still from some 0.3 s, and over 0.8 s the two stay as far apart); on PTFE from level to
        /// −1.1 for −1.1, from 6 mm to −0.1. With the particles' pulls as they lay it stood where it was put: 0.5 and 5.6 mm apart on glass, −0.2 and 3.9 on
        /// PTFE; while the surface's skin held its own shear ([sivi-deri]) 3.9 and 2.6 on glass, −0.2 and −0.1 on PTFE.
        /// </summary>
        [Theory]
        [InlineData("glass", 25.0)]
        [InlineData("ptfe", 110.0)]
        public void WaterInJoinedNarrowLegsStandsApartAsJurinSays(string material, double angle)
        {
            double law = 2 * LiquidKind.Water.SurfaceTension * Math.Cos(angle * Math.PI / 180) / (998.2 * 9.80665) * (1 / 3e-3 - 1 / 9e-3);
            double level = Apart(material, 0), above = Apart(material, 6e-3);
            _out.WriteLine($"{material} ({angle}°): {level * 1000:F2} mm apart from level, {above * 1000:F2} from 6 mm; by Jurin's law {law * 1000:F2}");
            ValidationRecord.Row(material == "glass" ? "liquid.capillary-glass" : "liquid.capillary-ptfe", law * 1000, (level + above) * 500, "mm", 2, 0);
            Assert.InRange((level + above) / 2 - law, -1.2e-3, 1.2e-3);
            Assert.InRange(above - level, -1.8e-3, 1.8e-3);   // (5.1 and 4.1 mm as the pulls lay; on glass −0.7 to +0.2 over eight nudged runs, −1.35 on Linux)
        }

        /// <summary>
        /// A weightless drop 5 mm in radius let go 15 % longer one way: it goes past round and back, its swing dies away and it stays round; with the pulls as
        /// they lay it stayed at 21 %. It rings a third faster than Rayleigh's √(8σ/ρR³) at a render's substep, 71 ms for 92 (3 and 7 mm drops 0.78 and
        /// 0.76 of theirs), nearer the finer the step (at 16 µs 0.84, a 3 mm drop at its own): a known limit. While its surface's skin held its own shear
        /// ([sivi-deri]) it rang at 60 ms and a 3 mm drop kept 1 % of its stretch; without the pressure's evening its packing holds shear like a soft
        /// solid (it stays 17 % long and shakes at 60 ms, G ≈ 39 Pa).
        /// </summary>
        [Fact]
        public void ADropLetGoStretchedRingsAndComesToRestRound()
        {
            const double r = 5e-3, longer = 1.15;
            double across = 1 / Math.Sqrt(longer);
            var scene = new PhysicsScene { GroundEnabled = false, Gravity = Vec3.Zero };
            var water = Water();
            water.Add(LiquidBody.Lattice(new Vec3(-r * longer, -r, -r), new Vec3(r * longer, r, r), Fine, p => p.X * p.X / (longer * longer) + (p.Y * p.Y + p.Z * p.Z) / (across * across) <= r * r));
            double Stretch()
            {
                var ps = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                var c = new Vec3(ps.Average(p => p.X), ps.Average(p => p.Y), ps.Average(p => p.Z));
                double xx = ps.Average(p => (p.X - c.X) * (p.X - c.X)), yz = ps.Average(p => (p.Y - c.Y) * (p.Y - c.Y) + (p.Z - c.Z) * (p.Z - c.Z)) / 2;
                return Math.Sqrt(xx / yz) - 1;
            }

            var s = new double[301];
            s[0] = Stretch();
            for (int i = 1; i < s.Length; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                s[i] = Stretch();
            }

            int least = Enumerable.Range(5, 50).OrderBy(i => s[i]).First(), next = Enumerable.Range(least + 40, 100).OrderBy(i => s[i]).First();
            double period = next - least, rayleigh = 2000 * Math.PI / Math.Sqrt(8 * LiquidKind.Water.SurfaceTension / (998.2 * r * r * r));
            _out.WriteLine($"{water.Count} particles: {s[0]:P0} long, {s[least]:P1} after {least} ms, a swing {period} ms ({rayleigh:F0} by Rayleigh), {s[^1]:P1} after 300 ms; " +
                           $"swings {s.Take(100).Max(Math.Abs):P1} in its first 100 ms, {s.Skip(200).Max(Math.Abs):P1} in its last; {s.Skip(200).Average():P2} long on average in its last 100 ms");
            ValidationRecord.Row("liquid.drop-swing", rayleigh, period, "ms", 0, 0);
            Assert.True(s[least] < -0.05, "it goes past round");
            Assert.InRange(s.Skip(s.Length - (int)period).Average(), -0.015, 0.015);   // over its last whole swing: it still rings
            Assert.InRange(period / rayleigh, 0.68, 0.9);
        }
    }
}
