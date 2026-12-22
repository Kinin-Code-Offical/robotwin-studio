using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d4-7] Water draining through a hole in a tank's wall (Torricelli): it leaves at √(2gh) less the jet's contraction,
    /// so the head falls as √h = √h₀ − Cd·A·√(2g)/(2·A_tank)·t. The discharge coefficient Cd the particles give is set against a
    /// sharp-edged orifice's 0.61 (a slot at the floor contracts on three sides only, 0.6–0.7). A gap narrower than a
    /// particle holds the water: the liquid is solved at its particles' spacing.
    /// </summary>
    public class OrificeTests
    {
        private readonly ITestOutputHelper _out;

        public OrificeTests(ITestOutputHelper output) => _out = output;

        private static void Wall(PhysicsScene scene, Vec3 centre, Vec3 size) =>
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = centre, IsStatic = true });

        /// <summary>A tank L long, W wide, its +x wall open at the floor by a slot as high as <paramref name="slot"/>.</summary>
        private static (PhysicsScene Scene, LiquidBody Water) Tank(double slot, double s)
        {
            const double L = 0.08, W = 0.03, H = 0.2, t = 0.01, h0 = 0.12;
            var scene = new PhysicsScene();
            Wall(scene, new Vec3(-t / 2, W / 2, H / 2), new Vec3(t, W + 2 * t, H));
            Wall(scene, new Vec3(L + t / 2, W / 2, slot + (H - slot) / 2), new Vec3(t, W + 2 * t, H - slot));   // the wall over the slot
            Wall(scene, new Vec3(L / 2 + 0.15, -t / 2, H / 2), new Vec3(L + 0.3, t, H));   // the side walls run on past the slot
            Wall(scene, new Vec3(L / 2 + 0.15, W + t / 2, H / 2), new Vec3(L + 0.3, t, H));
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(Vec3.Zero, new Vec3(L, W, h0), s, _ => true));
            return (scene, water);
        }

        /// <summary>
        /// The 16 mm slot four and 5.3 particles high: Cd 0.533 and 0.554 (8 high, 2 mm: 0.572). Its shortfall is the
        /// resolution's, first order in the particles across the hole: from the two, Cd → 0.617 as they grow finer.
        /// </summary>
        [Fact]
        public void WaterDrainsThroughAHoleAsTorricelliSays()
        {
            double coarse = DischargeCoefficient(0.004), fine = DischargeCoefficient(0.003);
            double n1 = 0.016 / 0.004, n2 = 0.016 / 0.003, c = (fine - coarse) / (1 / n1 - 1 / n2), limit = fine + c / n2;
            _out.WriteLine($"Cd {coarse:F3} at {n1:F1} particles across, {fine:F3} at {n2:F1}: towards {limit:F3} as they grow finer");
            ValidationRecord.Cells("liq.orifice", ValidationRecord.Cell.Of("0,61 (keskin kenarlı)", "0.61 (sharp-edged)"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} → {2}", "{0} / {1} → {2}", ValidationRecord.Num(coarse, "0.000"), ValidationRecord.Num(fine, "0.000"), ValidationRecord.Num(limit, "0.000")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Text("{0}", "{0}", ValidationRecord.Pct((limit / 0.61 - 1) * 100, "+0")));
            Assert.InRange(coarse, 0.5, 0.6);
            Assert.True(fine > coarse, "a finer liquid drains closer to the real orifice");
            Assert.InRange(limit, 0.58, 0.66);   // a sharp-edged orifice's 0.61
        }

        private double DischargeCoefficient(double s)
        {
            const double slot = 0.016, L = 0.08, W = 0.03;
            var (scene, water) = Tank(slot, s);
            double cell = water.Mass / water.RestDensity, area = slot * W, tankArea = L * W;
            var samples = new List<(double T, double RootH)>();
            for (int i = 0; i < 600; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i % 20 != 19) continue;
                int inside = Enumerable.Range(0, water.Count).Count(k => water.Position(k).X < L);
                double level = inside * cell / tankArea, head = level - slot / 2;   // over the slot's middle
                if (head > 2 * slot) samples.Add(((i + 1) * 1e-3, Math.Sqrt(head)));
            }

            // fit √h against t from 0.1 s on (the first tenth the jet forms)
            var fit = samples.Where(x => x.T >= 0.1).ToList();
            double mt = fit.Average(x => x.T), mr = fit.Average(x => x.RootH);
            double slope = fit.Sum(x => (x.T - mt) * (x.RootH - mr)) / fit.Sum(x => (x.T - mt) * (x.T - mt));
            double cd = -2 * tankArea * slope / (area * Math.Sqrt(2 * 9.81));
            _out.WriteLine($"spacing {s * 1000} mm ({slot / s:F1} across the slot), {water.Count} particles, {fit.Count} samples from {fit[0].T:F2} to {fit[^1].T:F2} s: head {fit[0].RootH * fit[0].RootH * 1000:F1} → {fit[^1].RootH * fit[^1].RootH * 1000:F1} mm, Cd {cd:F3}");
            return cd;
        }

        /// <summary>
        /// Under 4 mm particles a gap of half a particle holds the water. One of three quarters lets it through as a real one would, though less of it:
        /// never more than Torricelli's jet.
        /// </summary>
        [Fact]
        public void AGapNarrowerThanAParticleHoldsTheWaterOrLetsLessThrough()
        {
            const double s = 0.004;
            int held = Out(0.002, s, out int all), let = Out(0.003, s, out _);
            double jet = 0.61 * 0.003 * 0.03 * Math.Sqrt(2 * 9.81 * 0.118) * 0.5 / (s * s * s);
            _out.WriteLine($"under 4 mm particles, out in 0.5 s of {all}: {held} through a 2 mm gap, {let} through a 3 mm one (Torricelli {jet:F0})");
            ValidationRecord.Cells("liq.gap", ValidationRecord.Text("tutar; ≤ {0}", "holds; ≤ {0}", ValidationRecord.Num(jet, "0")),   // [d21-1b]
                ValidationRecord.Text("{0}; {1} / {2} dışarıda", "{0}; {1} of {2} out", ValidationRecord.Num(held, "0"), ValidationRecord.Num(let, "0"), ValidationRecord.Num(all, "0")), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(held <= all / 100, "nothing passes a gap of half a particle");
            Assert.True(let < jet, "a gap narrower than a particle lets no more through than the real one");
        }

        private static int Out(double gap, double s, out int all)
        {
            var (scene, water) = Tank(gap, s);
            for (int i = 0; i < 500; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
            }

            all = water.Count;
            return Enumerable.Range(0, water.Count).Count(k => water.Position(k).X > 0.09);
        }
    }
}
