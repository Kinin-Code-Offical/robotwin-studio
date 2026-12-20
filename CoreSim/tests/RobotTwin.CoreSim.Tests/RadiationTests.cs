using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d4-11] Radiation between parts (Sandbox/WorldPhysics.Radiation.cs): two 100 × 100 × 0.5 mm PLA plates face to face,
    /// one at 120 °C, exchange σ·A·(T₁⁴ − T₂⁴)/(2(1 − ε)/ε + 1/F) with F the exact view factor of two aligned parallel squares
    /// (Howell's catalogue, C-11) found by rays; their thin edges see each other a little as well. A third plate between
    /// them shadows them.
    /// </summary>
    public class RadiationTests
    {
        private readonly ITestOutputHelper _out;

        public RadiationTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private const double A = 0.1, H = 0.0005, Sigma = 5.670374419e-8;

        private static WorldObject Plate(WorldDocument w, double z, double temperature)
        {
            var o = w.AddBody("box", A, A, H, new WorldPose { Z = z }, "PLA");
            o.MassKg = 1240 * A * A * H;
            o.IsStatic = true;
            o.Parameters["temperature"] = temperature.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return o;
        }

        [Theory]
        [InlineData(0.01)]
        [InlineData(0.03)]
        [InlineData(0.1)]
        public void TwoPlatesFaceToFaceExchangeWhatTheirViewFactorGives(double gap)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = Plate(w, 0.5, 120);
            var cold = Plate(w, 0.5 + H + gap, 20);
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 20; i++) p.Advance(0.05, null);
            double watts = p.RadiationBetween(hot.Id, cold.Id);
            double t1 = p.PartTemperatures(hot.Id)[0].T + 273.15, t2 = p.PartTemperatures(cold.Id)[0].T + 273.15;   // each plate's mean
            double eps = 0.92, f = WorldPhysics.ParallelViewFactor(A, A, gap), face = A * A;
            double expected = Sigma * (t1 * t1 * t1 * t1 - t2 * t2 * t2 * t2) * face / (2 * (1 - eps) / eps + 1 / f);
            _out.WriteLine($"gap {gap * 1000:F0} mm: F {f:F3}; {watts * 1000:F2} mW from {t1 - 273.15:F1} to {t2 - 273.15:F1} °C (the exact view factor's grey exchange {expected * 1000:F2} mW)");
            ValidationRecord.Row("heat.radiation-" + (gap * 1000).ToString("0", System.Globalization.CultureInfo.InvariantCulture), expected * 1000, watts * 1000, "mW", 1, 1);
            // its rays' grid sees a close plate's rim a little fuller, and the plates' thin edges each other; the hot plate is 0.7 %
            // wider than the drawn plates of the formula ([isi-genlesme]: their exact A·F +0.7 / +0.9 / +1.1 % at 10 / 30 / 100 mm)
            Assert.InRange(watts, 0.97 * expected, 1.08 * expected);
        }

        [Fact]
        public void APlateBetweenThemShadowsThem()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = Plate(w, 0.5, 120);
            var cold = Plate(w, 0.5 + 2 * H + 0.04, 20);
            var shield = w.AddBody("box", 0.14, 0.14, H, new WorldPose { Z = 0.5 + H + 0.02 }, "PLA");
            shield.MassKg = 1240 * 0.14 * 0.14 * H;
            shield.IsStatic = true;
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 20; i++) p.Advance(0.05, null);
            double toCold = p.RadiationBetween(hot.Id, cold.Id), toShield = p.RadiationBetween(hot.Id, shield.Id);
            _out.WriteLine($"hot plate to the cold one {toCold * 1000:F3} mW, to the shield between them {toShield * 1000:F3} mW");
            Assert.True(toShield > 0);
            Assert.True(toCold < 0.02 * toShield, "the shield hides the cold plate");
        }

        /// <summary>
        /// [isi-genlesme] A PLA plate at 120 °C is 0.7 % wider (α 68·10⁻⁶/K), and its view of a plate at the room's temperature
        /// 100 mm above is its grown faces' view: against the same plate in a PLA that does not grow, its exchange per
        /// σ·(T₁⁴ − T₂⁴) rises by what the exact factor of the two sizes gives in the grey exchange (+1.1 %), cast from its side
        /// alone. Its A·F counted its drawn faces with its grown faces' rays, and fell 1.4 % short of the cold plate's side.
        /// </summary>
        [Fact]
        public void AHotPlateSeesTheOtherFromItsGrownFaces()
        {
            const double gap = 0.1, eps = 0.92;
            var still = ProjectMaterial.From("PLA", "PLA genleşmez [isi-genlesme]");
            still.Alpha = 1e-12;   // 0 is the base's
            (double G, double Wide) Run(string material)
            {
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                w.Materials = new List<ProjectMaterial> { still };
                var hot = Plate(w, 0.5, 120);
                hot.Material = material;
                var cold = Plate(w, 0.5 + H + gap, 20);
                var p = WorldPhysics.Build(w, Geometry, null);
                for (int i = 0; i < 20; i++) p.Advance(0.05, null);
                double t1 = p.PartTemperatures(hot.Id)[0].T, t2 = p.PartTemperatures(cold.Id)[0].T;
                double k1 = t1 + 273.15, k2 = t2 + 273.15;
                double wide = A * (1 + StructuralMaterial.For(material).Alpha * (t1 - 20));
                return (p.RadiationBetween(hot.Id, cold.Id) / (Sigma * (k1 * k1 * k1 * k1 - k2 * k2 * k2 * k2)), wide);
            }

            // the grey exchange of two aligned squares, sides a below and b above: 1 / ((1 − ε)/(ε·a²) + 1/(A·F) + (1 − ε)/(ε·b²))
            static double Grey(double a, double b, double z) => 1 / ((1 - eps) / (eps * a * a) + 1 / SquaresAF(a, b, z) + (1 - eps) / (eps * b * b));
            var grows = Run("PLA");
            var stays = Run(still.Name);
            double expected = Grey(grows.Wide, A, gap) / Grey(A, A, gap);
            _out.WriteLine($"conductance {grows.G * 1e4:F3} cm² grown to {grows.Wide * 1000:F2} mm, {stays.G * 1e4:F3} cm² not grown: " +
                           $"{(grows.G / stays.G - 1) * 100:+0.00;-0.00} % (the exact factors' {(expected - 1) * 100:+0.00} %)");
            Assert.InRange(stays.Wide / A, 1, 1 + 1e-9);
            Assert.InRange(grows.G / stays.G / expected, 0.997, 1.003);
        }

        /// <summary>
        /// [isi-genlesme] A PLA plate warmed from the room's temperature to 120 °C in a still world, nothing moving: its views
        /// follow its growth (cast again once it has grown by a thousandth), and its exchange with the plate above is that of a
        /// plate at 120 °C from the start, not that of its size at the room's temperature.
        /// </summary>
        [Fact]
        public void APlateWarmedInAStillWorldSeesFromItsGrownFaces()
        {
            const double gap = 0.1;
            (double G, int Casts) Run(bool warmed)
            {
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                var hot = Plate(w, 0.5, warmed ? 21 : 120);   // (21 °C: uneven, its views cast at that size)
                var cold = Plate(w, 0.5 + H + gap, 20);
                var p = WorldPhysics.Build(w, Geometry, null);
                if (warmed)
                {
                    for (int i = 0; i < 20; i++) p.Advance(0.05, null);
                    p.SetTemperature(hot.Id, 120);
                }

                for (int i = 0; i < 20; i++) p.Advance(0.05, null);
                double k1 = p.PartTemperatures(hot.Id)[0].T + 273.15, k2 = p.PartTemperatures(cold.Id)[0].T + 273.15;
                return (p.RadiationBetween(hot.Id, cold.Id) / (Sigma * (k1 * k1 * k1 * k1 - k2 * k2 * k2 * k2)), p.ViewCasts);
            }

            var warmed = Run(true);
            var from = Run(false);
            _out.WriteLine($"conductance warmed in place {warmed.G * 1e4:F4} cm² ({warmed.Casts} casts), at 120 °C from the start {from.G * 1e4:F4} cm² " +
                           $"({from.Casts}): {(warmed.G / from.G - 1) * 100:F3} %");
            Assert.InRange(warmed.G / from.G, 0.998, 1.002);
            Assert.Equal(2, warmed.Casts);
            Assert.Equal(1, from.Casts);
        }

        /// <summary>
        /// A·F of two aligned parallel squares a distance z apart, sides a and b about one axis: the corners' sum over
        /// (x√(y² + z²)·atan(x/√(y² + z²)) + y√(x² + z²)·atan(y/√(x² + z²)) − z²/2·ln(x² + y² + z²)) / 2π.
        /// </summary>
        private static double SquaresAF(double a, double b, double z)
        {
            static double G(double x, double y, double z)
            {
                double p = Math.Sqrt(y * y + z * z), q = Math.Sqrt(x * x + z * z);
                return (x * p * Math.Atan(x / p) + y * q * Math.Atan(y / q) - z * z / 2 * Math.Log(x * x + y * y + z * z)) / (2 * Math.PI);
            }

            double[] one = { -a / 2, a / 2 }, two = { -b / 2, b / 2 };
            double sum = 0;
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    for (int k = 0; k < 2; k++)
                        for (int l = 0; l < 2; l++)
                            sum += ((i + j + k + l) % 2 == 0 ? 1 : -1) * G(one[i] - two[k], one[j] - two[l], z);
            return sum;
        }
    }
}