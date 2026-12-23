using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-yuzey-modeli] The divergence-free solver (Mechanics/LiquidBody.Dfsph.cs) and Akinci's surface tension. A
    /// weightless water drop, settled round and given its l = 2 mode as a flow, swings out and back past round; Rayleigh's
    /// ω² = 8σ/(ρR³) (5 mm: 10.9 Hz) is the target the tension's γ is calibrated against. Water standing in a box stands
    /// as under the position-based solver.
    /// <para>
    /// Measured at 0.5 mm particles, inviscid, Akinci γ = 64σ. In the steps its capillary waves bear (0.29 ms, [sivi-ince-adim]) the swings are
    /// 48 → −10 → 0 %, and the solver's own damping takes five sixths of the mode's 788 nJ in half a second. In steps of 1 ms, twice what those waves
    /// bear, the energy seemed to stay (786 → 782 nJ) and the swings went on longer: the drop boiled, with 1 100 nJ of its own before it was given any.
    /// </para>
    /// </summary>
    [Collection("Alone")]
    public class DropOscillationTests
    {
        private readonly ITestOutputHelper _out;

        public DropOscillationTests(ITestOutputHelper output) => _out = output;

        /// <summary>The drop's stretch along x over time: its second moment's ratio against the other axes, minus one.</summary>
        private static (List<double> T, List<double> S) Ring(LiquidBody water, double seconds)
        {
            var scene = new PhysicsScene { GroundEnabled = false, Gravity = Vec3.Zero };
            var t = new List<double>();
            var s = new List<double>();
            int steps = (int)Math.Round(seconds / 1e-3);
            for (int i = 1; i <= steps; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i % 5 != 0) continue;
                var ps = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                double cx = ps.Average(p => p.X), cy = ps.Average(p => p.Y), cz = ps.Average(p => p.Z);
                double xx = ps.Average(p => (p.X - cx) * (p.X - cx)), yy = ps.Average(p => (p.Y - cy) * (p.Y - cy)), zz = ps.Average(p => (p.Z - cz) * (p.Z - cz));
                t.Add(i * 1e-3);
                s.Add(Math.Sqrt(xx / (0.5 * (yy + zz))) - 1);
            }

            return (t, s);
        }

        private static double Frequency(List<double> t, List<double> s)
        {
            double mean = s.Average();
            var crossings = new List<double>();
            for (int k = 1; k < t.Count; k++)
            {
                double a = s[k - 1] - mean, b = s[k] - mean;
                if (a * b < 0) crossings.Add(t[k - 1] + (t[k] - t[k - 1]) * a / (a - b));
            }

            return crossings.Count < 3 ? 0 : (crossings.Count - 1) / (2 * (crossings[^1] - crossings[0]));
        }

        [Fact]
        public void ADropGivenItsSecondModeSwingsOutAndBackAndBringsNoEnergyOfItsOwn()
        {
            const double r = 5e-3, sp = 0.5e-3;
            var water = new LiquidBody("w", LiquidKind.Water, sp)
            {
                DivergenceFree = true, ViscosityFactor = 0, Smagorinsky = 0, Tension = LiquidBody.TensionModel.Akinci, AkinciScale = 64,
            };
            water.Add(LiquidBody.Lattice(new Vec3(-r, -r, -r), new Vec3(r, r, r), sp, p => p.LengthSquared <= r * r));
            Ring(water, 0.3);   // settled round
            double own = water.KineticEnergy();
            var ps = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
            var c = new Vec3(ps.Average(p => p.X), ps.Average(p => p.Y), ps.Average(p => p.Z));
            for (int i = 0; i < water.Count; i++)
            {
                var d = water.Position(i) - c;
                water.SetVelocity(i, new Vec3(d.X, -0.5 * d.Y, -0.5 * d.Z) * (0.1 / r));   // the l = 2 mode, 0.1 m/s at the poles
            }

            Assert.InRange(own, 0, 0.25 * water.KineticEnergy());   // settled, it stirs little: 149 nJ of the mode's 788
            double ke0 = water.KineticEnergy();
            var (t, s) = Ring(water, 0.5);
            double ke1 = water.KineticEnergy();
            double rayleigh = Math.Sqrt(8 * LiquidKind.Water.SurfaceTension / (998.2 * r * r * r)) / (2 * Math.PI);
            _out.WriteLine($"{water.Count} particles: {Frequency(t, s):0.00} Hz (Rayleigh {rayleigh:0.00}); kinetic energy {ke0 * 1e9:0.0} → {ke1 * 1e9:0.0} nJ ({own * 1e9:0.0} of its own before); stretch "
                           + string.Join(" ", Enumerable.Range(0, t.Count).Where(k => k % 4 == 0).Select(k => (s[k] * 100).ToString("0.0"))));
            Assert.True(s.Max() > 0.3 && s.Min() < -0.05, "it swings out along x and back past round");
            Assert.True(ke1 < ke0, "nothing drives it");
        }

        [Fact]
        public void WaterInABoxStandsAsUnderThePositionBasedSolver()
        {
            (double Top, double Level, double Energy) Stand(bool dfsph)
            {
                const double sp = 1e-3;
                var scene = new PhysicsScene { GroundEnabled = true };
                var water = new LiquidBody("w", LiquidKind.Water, sp) { DivergenceFree = dfsph, SurfaceTensionFactor = 0 };
                foreach (var (x, y, sx, sy) in new[] { (0.0115, 0.0, 0.003, 0.03), (-0.0115, 0.0, 0.003, 0.03), (0.0, 0.0115, 0.03, 0.003), (0.0, -0.0115, 0.03, 0.003) })
                    scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(sx, sy, 0.06)), Position = new Vec3(x, y, 0.03), IsStatic = true, Material = "glass" });
                water.Add(LiquidBody.Lattice(new Vec3(-0.0095, -0.0095, sp / 2), new Vec3(0.0095, 0.0095, 0.02), sp, _ => true));
                for (int i = 1; i <= 1000; i++)
                {
                    scene.Step(1e-3);
                    water.Step(scene, 1e-3);
                    water.ApplyForces();
                }

                var ps = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                return (ps.OrderByDescending(p => p.Z).Take(50).Average(p => p.Z), 2 * ps.Average(p => p.Z) / (water.TotalMass / water.RestDensity / (0.02 * 0.02)), water.KineticEnergy());
            }

            var pbf = Stand(false);
            var dfsph = Stand(true);
            _out.WriteLine($"after 1 s: position-based top {pbf.Top * 1000:0.00} mm, {pbf.Energy * 1e6:0.000} µJ; divergence-free top {dfsph.Top * 1000:0.00} mm, {dfsph.Energy * 1e6:0.000} µJ; levels {pbf.Level:0.000} and {dfsph.Level:0.000} of what they hold");
            Assert.InRange(dfsph.Top / pbf.Top, 0.98, 1.03);   // (the position-based one stands 1.9 % low at 1 mm: [sivi-sikisma])
            Assert.True(dfsph.Energy < 1e-6, "it stands still");
        }
    }
}
