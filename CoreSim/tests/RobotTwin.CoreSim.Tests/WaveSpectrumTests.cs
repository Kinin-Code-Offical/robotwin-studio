using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dalga-spektrum] An irregular sea from its spectrum: the Pierson–Moskowitz and JONSWAP spectra hold Hs²/16 under
    /// them, the sea made of their waves stands at the significant height they were given (4σ of a ten-minute record at a
    /// point), its strongest wave at the peak period, each wave on the dispersion relation of the water's depth.
    /// </summary>
    public class WaveSpectrumTests
    {
        private readonly ITestOutputHelper _out;

        public WaveSpectrumTests(ITestOutputHelper output) => _out = output;

        private static double Area(Func<double, double> s, double tp)
        {
            double wp = 2 * Math.PI / tp, lo = 0.05 * wp, hi = 20 * wp, sum = 0;
            const int n = 200_000;
            double dw = (hi - lo) / n;
            for (int i = 0; i < n; i++) sum += s(lo + (i + 0.5) * dw) * dw;
            return sum;
        }

        [Fact]
        public void TheSpectraHoldASixteenthOfHsSquared()
        {
            const double Hs = 2.0, Tp = 8.0;
            double pm = Area(w => WaveSpectrum.PiersonMoskowitz(w, Hs, Tp), Tp), js = Area(w => WaveSpectrum.Jonswap(w, Hs, Tp, 3.3), Tp), m0 = Hs * Hs / 16;
            double peak = Enumerable.Range(1, 4000).Select(i => i * 0.0005).OrderByDescending(w => WaveSpectrum.Jonswap(w, Hs, Tp)).First();
            _out.WriteLine($"m0 = Hs²/16 = {m0:F5} m²; Pierson–Moskowitz {pm:F5}, JONSWAP γ 3.3 {js:F5}; its peak at {2 * Math.PI / peak:F3} s");
            Assert.InRange(pm, m0 * 0.999, m0 * 1.001);
            Assert.InRange(js, m0 * 0.98, m0 * 1.02);   // DNV's 1 − 0.287·ln γ keeps it within about a per cent
            Assert.InRange(2 * Math.PI / peak, Tp * 0.99, Tp * 1.01);
            Assert.Equal(WaveSpectrum.PiersonMoskowitz(0.7, Hs, Tp), WaveSpectrum.Jonswap(0.7, Hs, Tp, 1), 12);   // γ = 1 is Pierson–Moskowitz
        }

        [Fact]
        public void EachWaveKeepsTheDispersionOfItsDepth()
        {
            foreach (var (w, d) in new[] { (0.5, 100.0), (2.0, 1.0), (6.0, 0.05), (1.0, 0.2) })
            {
                double k = WaveSpectrum.WaveNumber(w, d);
                Assert.InRange(9.81 * k * Math.Tanh(k * d), w * w * (1 - 1e-9), w * w * (1 + 1e-9));
            }

            Assert.InRange(WaveSpectrum.WaveNumber(2, 1000), 4 / 9.81 * 0.999999, 4 / 9.81 * 1.000001);   // deep water: ω²/g
        }

        /// <summary>A JONSWAP sea (Hs 0.1 m, Tp 1.2 s) in a tank 1 m deep: 4σ of ten minutes of its surface at a point is Hs within 3 %.</summary>
        [Fact]
        public void TheSeaStandsAtItsSignificantHeight()
        {
            const double Hs = 0.1, Tp = 1.2;
            var water = new WaterBody { Min = new Vec3(-50, -50, 0), Max = new Vec3(50, 50, 1), SurfaceZ = 1 };
            water.SetSea("jonswap", Hs, Tp, 3.3, 30, 128, 7);
            double sum = 0, sum2 = 0;
            int n = 0;
            for (double t = 0; t < 600; t += 0.02)
            {
                double eta = water.SurfaceAt(0.3, -0.2, t) - 1;
                sum += eta;
                sum2 += eta * eta;
                n++;
            }

            double mean = sum / n, sigma = Math.Sqrt(sum2 / n - mean * mean), hs = 4 * sigma;
            var strongest = water.Sea.OrderByDescending(c => c.Amplitude).First();
            _out.WriteLine($"{water.Sea.Count} waves; 4σ = {hs * 1000:F1} mm (Hs {Hs * 1000:F0} mm), the mean level {mean * 1000:F2} mm; strongest wave {2 * Math.PI / strongest.Omega:F3} s (Tp {Tp}); highest crest bound {water.MaxElevation * 1000:F0} mm, shortest wave {water.ShortestWave * 1000:F0} mm");
            ValidationRecord.Row("water.sea-hs", Hs * 1000, hs * 1000, "mm", 1, 1);
            Assert.InRange(hs, Hs * 0.97, Hs * 1.03);
            Assert.InRange(Math.Abs(mean), 0, 0.02 * Hs);
            Assert.InRange(2 * Math.PI / strongest.Omega, Tp * 0.93, Tp * 1.07);   // within a band of the peak
            Assert.All(water.Sea, c => Assert.InRange(9.81 * c.K * Math.Tanh(c.K * 1.0), c.Omega * c.Omega * 0.999999, c.Omega * c.Omega * 1.000001));
            var again = new WaterBody { Min = water.Min, Max = water.Max, SurfaceZ = 1 };
            again.SetSea("jonswap", Hs, Tp, 3.3, 30, 128, 7);
            Assert.Equal(water.SurfaceAt(1, 2, 3.4), again.SurfaceAt(1, 2, 3.4));   // the same seed, the same sea
            var copy = water.Snapshot();
            water.SetSea("pm", 0.5, 2, 1, 0, 8, 3);   // the original changes; the copy keeps its sea
            Assert.Equal(again.SurfaceAt(1, 2, 3.4), copy.SurfaceAt(1, 2, 3.4));
            Assert.Equal(128, copy.Sea.Count);
        }

        /// <summary>A world's open water takes its sea from its parameters, and its slope and orbits follow it.</summary>
        [Fact]
        public void AWorldsWaterTakesItsSeaFromItsParameters()
        {
            var w = new WorldDocument();
            var lake = w.AddBody("box", 20, 20, 2, new WorldPose(), "PLA");
            lake.IsStatic = true;
            lake.Parameters[WorldPhysics.WaterKey] = "water";
            lake.Parameters["water.sea"] = "pm";
            lake.Parameters["water.hs"] = "0.3";
            lake.Parameters["water.tp"] = "2.5";
            var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = 1, Shape = "box" }, null);
            var water = p.Waters.Single();
            Assert.Equal("pm", water.SeaSpectrum);
            Assert.Equal(64, water.Sea.Count);
            // the slope is the elevation's gradient; the orbit at the surface is a·ω for each wave
            double x = 1.3, y = -0.7, t = 4.2, e = 1e-5;
            var n = water.NormalAt(x, y, t);
            double gx = (water.SurfaceAt(x + e, y, t) - water.SurfaceAt(x - e, y, t)) / (2 * e), gy = (water.SurfaceAt(x, y + e, t) - water.SurfaceAt(x, y - e, t)) / (2 * e);
            var expect = new Vec3(-gx, -gy, 1).Normalized();
            Assert.InRange((n - expect).Length, 0, 1e-6);
        }
    }
}
