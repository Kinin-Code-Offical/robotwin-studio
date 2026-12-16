using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuzey-gerilim-dogrulama] The liquid's surface tension and wetting against the closed forms: a puddle much wider
    /// than the capillary length l_c = √(γ/(ρg)) (2.7 mm for water) stands at h = 2·l_c·sin(θ/2) on a surface it meets at
    /// θ (Young–Laplace for a flat puddle; de Gennes, Brochard-Wyart and Quéré, Capillarity and Wetting Phenomena, §2.1).
    /// Measured 6 December at 0.5 mm particles: PTFE 3.29 mm (4.47 expected, −26 %), PLA 2.24 mm (3.32, −33 %); 8 December,
    /// after the pressure push was made central (its spin no longer grows), PTFE 4.08 mm (−9 %), PLA 3.36 mm (+1 %).
    /// </summary>
    public class SurfaceTensionValidationTests
    {
        private readonly ITestOutputHelper _out;

        public SurfaceTensionValidationTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [Trait("Speed", "Slow")]   // 14 000 particles for 3 s: 16 + 13 min on Windows CI, 58 + 21 on Linux
        [InlineData("ptfe", 110.0, false)]
        [InlineData("pla", 75.0, false)]
        [InlineData("ptfe", 110.0, true)]   // [kilcal] its surface tension solved, as in a render: 4 000 particles at a ninth of the step
        [InlineData("pla", 75.0, true)]
        public void APuddleStandsAtTwiceTheCapillaryLengthTimesSinHalfTheAngle(string material, double angle, bool solved)
        {
            const double s = 0.5e-3;
            double side = solved ? 0.008 : 0.012;
            var scene = new PhysicsScene { GroundEnabled = false };
            var floor = new SceneBody { Shape = CollisionShape.Box(new Vec3(0.08, 0.08, 0.004)), Position = new Vec3(0, 0, -0.002), IsStatic = true, Material = material };
            scene.AddBody(floor);
            var water = new LiquidBody("w", LiquidKind.Water, s) { CompressionTolerance = solved ? 0.005 : 0 };
            Assert.Equal(solved, water.Capillary);
            water.Add(LiquidBody.Lattice(new Vec3(-side / 2, -side / 2, s / 2), new Vec3(side / 2, side / 2, side), s, _ => true));
            double Top(out double across)
            {
                var all = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                var r = all.Select(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)).OrderBy(x => x).ToList();
                double edge = r[(int)(0.95 * (r.Count - 1))];
                across = 2 * edge;
                return all.Where(p => Math.Sqrt(p.X * p.X + p.Y * p.Y) < edge / 3).Max(p => p.Z) + s / 2;
            }

            for (int i = 1; i <= (solved ? 2000 : 3000); i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i % 500 == 0) _out.WriteLine($"  {i / 1000.0:0.0} s: {Top(out double w) * 1000:0.00} mm high, {w * 1000:0.0} mm across");
            }

            var ps = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
            double radius = ps.Select(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)).OrderBy(x => x).ElementAt((int)(0.95 * (ps.Count - 1)));
            double top = ps.Where(p => Math.Sqrt(p.X * p.X + p.Y * p.Y) < radius / 3).Max(p => p.Z) + s / 2;
            double lc = Math.Sqrt(LiquidKind.Water.SurfaceTension / (998.2 * 9.81)), expected = 2 * lc * Math.Sin(angle * Math.PI / 360);
            _out.WriteLine($"{material} ({angle}°): puddle {top * 1000:0.00} mm high, {2 * radius * 1000:0.0} mm across; 2·l_c·sin(θ/2) {expected * 1000:0.00} mm (l_c {lc * 1000:0.00} mm), {water.Count} particles");
            Assert.InRange(top / expected, 0.8, 1.2);
        }
    }
}
