using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuzey-gerilim-dogrulama] The liquid's surface tension and wetting against Young and Laplace: water put down on a surface it meets at θ
    /// stands as high as the sessile drop of its volume, whose pressure below its top is what its two curvatures hold. A puddle much wider than
    /// the capillary length l_c = √(γ/(ρg)) (2.7 mm for water) goes to h = 2·l_c·sin(θ/2) (de Gennes, Brochard-Wyart and Quéré, Capillarity and
    /// Wetting Phenomena, §2.1), but from above: 1.7 mL on PLA, 29 mm across, stands 7 % higher than that, and it was that the water was held to.
    /// </summary>
    public class SurfaceTensionValidationTests
    {
        private readonly ITestOutputHelper _out;

        public SurfaceTensionValidationTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [Trait("Speed", "Slow")]   // 14 000 particles for 3 s: 16 + 13 min on Windows CI, 58 + 21 on Linux
        [InlineData("ptfe", 110.0, false)]
        [InlineData("pla", 75.0, false)]
        [InlineData("ptfe", 110.0, true)]   // its pressure solved to a tolerance, as in a render
        [InlineData("pla", 75.0, true)]
        public void APuddleStandsAsHighAsTheDropOfItsVolumeAndAngle(string material, double angle, bool solved)
        {
            const double s = 0.5e-3;
            double side = solved ? 0.008 : 0.012;
            var scene = new PhysicsScene { GroundEnabled = false };
            var floor = new SceneBody { Shape = CollisionShape.Box(new Vec3(0.08, 0.08, 0.004)), Position = new Vec3(0, 0, -0.002), IsStatic = true, Material = material };
            scene.AddBody(floor);
            // [sivi-degme-cizgisi] its edge holding nothing, so that it comes to the one angle its wall's pull gives (DropHoldTests: between two when it holds)
            var water = new LiquidBody("w", LiquidKind.Water, s) { CompressionTolerance = solved ? 0.005 : 0, ContactHoldFactor = 0 };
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
            double lc = Math.Sqrt(LiquidKind.Water.SurfaceTension / (998.2 * 9.81)), expected = lc * SessileHeight(water.Count * Math.Pow(s / lc, 3), angle * Math.PI / 180);
            _out.WriteLine($"{material} ({angle}°): puddle {top * 1000:0.00} mm high, {2 * radius * 1000:0.0} mm across; the drop of its volume {expected * 1000:0.00} mm (a wide puddle {2 * lc * Math.Sin(angle * Math.PI / 360) * 1000:0.00} mm), {water.Count} particles");
            Assert.InRange(top / expected, 0.9, 1.12);
        }

        /// <summary>
        /// [sivi-gerilim] How deep the middle of 0.7 mL of water lies, twice its particles' mean height, against the drop of its volume. Set by the rows of a lattice,
        /// the pull of a liquid's surface was 5.7 % too hard and a wall's, by the rows it does lie in there, 2.7 % too weak: on PLA it stood 6 to 7 % too deep.
        /// </summary>
        [Theory]
        [InlineData("pla")]
        [InlineData("acrylic")]
        [InlineData("ptfe")]
        public void ASmallPuddleLiesAsDeepAsItsAngleAndItsTensionSay(string material)
        {
            const double s = 0.75e-3, middle = 5e-3;
            double angle = LiquidBody.ContactAngle(material, LiquidKind.Water) * Math.PI / 180, lc = Math.Sqrt(LiquidKind.Water.SurfaceTension / (LiquidKind.Water.Density * 9.81));
            double high = Math.Round(2 * lc * Math.Sin(angle / 2) / s) * s, wide = 2 * Math.Sqrt(0.72e-6 / (Math.PI * high));
            var scene = new PhysicsScene { GroundEnabled = false };
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.08, 0.08, 0.004)), Position = new Vec3(0, 0, -0.002), IsStatic = true, Material = material });
            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false, ContactHoldFactor = 0 };   // (one angle, as above)
            water.Add(LiquidBody.Lattice(new Vec3(-wide / 2, -wide / 2, s / 2), new Vec3(wide / 2, wide / 2, high), s, p => p.X * p.X + p.Y * p.Y < wide * wide / 4));
            double depth = 0;
            for (int i = 1; i <= 1000; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i <= 500 || i % 20 != 0) continue;
                var all = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                double x = all.Average(p => p.X), y = all.Average(p => p.Y);
                depth += 2 * all.Where(p => (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y) < middle * middle).Average(p => p.Z) / 25;
            }

            SessileHeight(water.Count * Math.Pow(s / lc, 3), angle, middle / lc, out double says);
            says *= lc;
            _out.WriteLine($"{material}: {water.Count} particles lie {depth * 1e3:0.00} mm deep in the middle, Young and Laplace {says * 1e3:0.00} mm ({100 * (depth / says - 1):+0.0;-0.0} %)");
            if (material is "pla" or "ptfe") ValidationRecord.Row(material == "pla" ? "liq.puddle" : "liq.puddle-ptfe", says * 1e3, depth * 1e3, "mm", 2, 0);
            Assert.InRange(depth / says, 0.95, 1.05);
        }

        /// <summary>
        /// The height of a drop of the given volume that meets its floor at the given angle, all in capillary lengths: from its top, where both
        /// curvatures are 1/b, the outline turns by dφ/ds = 2/b + z − sin φ/r until it stands at the angle; b is found by halving.
        /// </summary>
        private static double SessileHeight(double volume, double angle) => SessileHeight(volume, angle, 1, out _);

        /// <summary>And twice the mean height of what lies within <paramref name="middle"/> of its axis.</summary>
        private static double SessileHeight(double volume, double angle, double middle, out double deep)
        {
            (double Height, double Volume, double Deep) Outline(double b)
            {
                const double ds = 5e-4;
                double r = 0, z = 0, phi = 0, v = 0, w = 0, m = 0, n = 0;   // (w, m, n: 2∫r dr, and its z and z² within the middle)
                double Turn(double r, double z, double phi) => 2 / b + z - (r > 1e-9 ? Math.Sin(phi) / r : 1 / b);
                while (phi < angle)
                {
                    double half = phi + ds / 2 * Turn(r, z, phi), rm = r + ds / 2 * Math.Cos(phi), zm = z + ds / 2 * Math.Sin(phi);
                    phi += ds * Turn(rm, zm, half);
                    r += ds * Math.Cos(half);
                    z += ds * Math.Sin(half);
                    v += Math.PI * rm * rm * ds * Math.Sin(half);
                    if (rm > middle || half > Math.PI / 2) continue;
                    double ring = 2 * rm * ds * Math.Cos(half);
                    w += ring;
                    m += ring * zm;
                    n += ring * zm * zm;
                }

                return (z, v, (z * z * w - 2 * z * m + n) / (z * w - m));
            }

            double small = 0.05, large = 1000;
            for (int i = 0; i < 50; i++)
            {
                double b = Math.Sqrt(small * large);
                if (Outline(b).Volume < volume) small = b; else large = b;
            }

            var at = Outline(large);
            deep = at.Deep;
            return at.Height;
        }
    }
}
