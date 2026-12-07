using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [yorulma-omur] Spectral fatigue, each against what it must be: Γ from its tables; for a narrow band Dirlik's damage is
    /// the Rayleigh one; for a broad two-peaked spectrum it is the damage a rainflow count of a long Gaussian signal of that
    /// spectrum gives (Dirlik's own accuracy, about 10 %), where the narrow-band formula overestimates; Welch's estimate of the
    /// signal gives its variance back. Engelmaier's solder life: its exponent and its power law.
    /// </summary>
    public sealed class SpectralFatigueTests
    {
        private readonly ITestOutputHelper _out;

        public SpectralFatigueTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void GammaIsItsTables()
        {
            Assert.Equal(24, SpectralFatigue.Gamma(5), 10);
            Assert.Equal(Math.Sqrt(Math.PI), SpectralFatigue.Gamma(0.5), 12);
            Assert.Equal(11.631728396567448, SpectralFatigue.Gamma(4.5), 10);
            Assert.Equal(3628800, SpectralFatigue.Gamma(11), 4);
        }

        [Fact]
        public void ANarrowBandIsRayleigh()
        {
            // 1 MPa rms in a band 1 Hz wide at 50 Hz
            double[] f = { 49.5, 50.5 }, g = { 1e12, 1e12 };
            double k = 6, c = 1e40;
            double dirlik = SpectralFatigue.DirlikDamageRate(f, g, k, c), rayleigh = SpectralFatigue.RayleighDamageRate(f, g, k, c);
            _out.WriteLine($"Dirlik {dirlik:E4}, Rayleigh {rayleigh:E4} per second ({dirlik / rayleigh:F4})");
            Assert.InRange(dirlik / rayleigh, 0.97, 1.03);
        }

        [Fact]
        public void ABroadBandIsTheRainflowCountOfItsSignal()
        {
            // two peaks, 10 Hz and 80 Hz, the high one weaker; 2^20 samples at 400 Hz (44 minutes)
            double[] f = { 5, 8, 12, 15, 60, 75, 85, 100 }, g = { 0, 4e12, 4e12, 0, 0, 1e12, 1e12, 0 };
            const double dt = 1.0 / 400, k = 5, c = 1e40;
            var x = SpectralFatigue.Synthesize(f, g, dt, 1 << 20, 7);
            double seconds = x.Length * dt;
            double counted = Fatigue.Rainflow(x).Sum(r => r.Count / (c * Math.Pow(r.Range / 2, -k))) / seconds;
            double dirlik = SpectralFatigue.DirlikDamageRate(f, g, k, c), rayleigh = SpectralFatigue.RayleighDamageRate(f, g, k, c);
            var (m0, _, _, _) = SpectralFatigue.Moments(f, g);
            double variance = x.Select(v => v * v).Average();
            _out.WriteLine($"variance {variance:E4} (m0 {m0:E4}); damage per second: rainflow {counted:E4}, Dirlik {dirlik:E4} ({dirlik / counted:F3}), Rayleigh {rayleigh:E4} ({rayleigh / counted:F3})");
            Assert.InRange(variance / m0, 0.97, 1.03);
            Assert.InRange(dirlik / counted, 0.9, 1.1);
            Assert.True(rayleigh > 1.2 * counted, "the narrow-band formula overestimates a broad band");

            var (wf, wg) = SpectralFatigue.Welch(x, dt, 4096);
            var (wm0, _, _, _) = SpectralFatigue.Moments(wf, wg);
            Assert.InRange(wm0 / variance, 0.98, 1.02);
            double welch = SpectralFatigue.DirlikDamageRate(wf, wg, k, c);
            _out.WriteLine($"from Welch's spectrum: Dirlik {welch:E4} ({welch / counted:F3})");
            Assert.InRange(welch / counted, 0.85, 1.15);
        }

        [Fact]
        public void EngelmaiersSolderLifeFollowsItsPowerLaw()
        {
            // its exponent at a 25 °C mean, 24 cycles a day: −0.442 − 0.015 + 0.0174·ln 25
            Assert.Equal(-0.442 - 6e-4 * 25 + 1.74e-2 * Math.Log(25), SolderLife.Exponent(25, 24), 12);
            // a 2512 resistor 3 mm from its middle, alumina on FR-4 (6.5 and 17 ppm/K), 0–100 °C, a 0.1 mm joint
            double strain = SolderLife.ShearStrain(0.003, 17e-6 - 6.5e-6, 100, 0.0001);
            Assert.Equal(0.0315, strain, 6);
            double n = SolderLife.CyclesToFailure(strain, 50, 2);
            double c = SolderLife.Exponent(50, 2);
            Assert.Equal(0.5 * Math.Pow(strain / 0.65, 1 / c), n, 6);
            // twice the strain: 2^(1/c) as many cycles
            Assert.Equal(Math.Pow(2, 1 / c), SolderLife.CyclesToFailure(2 * strain, 50, 2) / n, 9);
            _out.WriteLine($"Δγ {strain:F4}, c {c:F4}, N_f {n:F0} cycles");
            Assert.InRange(n, 100, 50000);   // the hundreds to thousands of cycles such parts last in published cycling tests
        }
    }
}
