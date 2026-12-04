using System;
using System.Linq;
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
            Assert.InRange(watts, 0.97 * expected, 1.08 * expected);   // its rays' grid sees a close plate's rim a little fuller, and the plates' thin edges each other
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
    }
}