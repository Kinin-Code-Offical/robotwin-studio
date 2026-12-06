using System;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sunme] Creep and viscoelasticity against their closed forms: Norton–Bailey under a constant stress, its strain
    /// hardening after a stress change and its Arrhenius temperature law; a Prony series' relaxation under a held strain
    /// (Maxwell's σ₀·e^(−t/τ) for one arm) and its stress under a constant strain rate.
    /// </summary>
    public class CreepTests
    {
        private readonly ITestOutputHelper _out;

        public CreepTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void NortonBaileyCreepsAsItsClosedForm()
        {
            var law = new NortonBailey(1e-40, 4.5, -0.6, 300e3, 873);   // primary creep of a steel at 600 °C, Q 300 kJ/mol
            double sigma = 120e6, e = 0;
            for (int k = 0; k < 1000; k++) e = law.Step(e, sigma, 36, 873);   // 10 h in 36 s steps
            double closed = law.StrainAt(sigma, 36000, 873);
            _out.WriteLine($"10 h at 120 MPa: stepped {e:E6}, closed form {closed:E6}");
            Assert.InRange(e / closed, 1 - 1e-12, 1 + 1e-12);

            // the stress drops to 80 MPa: strain hardening goes on from the time 80 MPa would have needed to reach that strain
            double c2 = 1e-40 * Math.Pow(80e6, 4.5) / 0.4, t0 = Math.Pow(e / c2, 1 / 0.4);
            double after = law.Step(e, 80e6, 3600, 873);
            Assert.InRange(after / (c2 * Math.Pow(t0 + 3600, 0.4)), 1 - 1e-12, 1 + 1e-12);

            // 50 K hotter: the Arrhenius factor exp(−Q/R·(1/T − 1/T_ref))
            Assert.Equal(Math.Exp(-300e3 / NortonBailey.GasConstant * (1 / 923.0 - 1 / 873.0)), law.CoefficientAt(923) / law.CoefficientAt(873), 12);
        }

        [Fact]
        public void AMaxwellArmRelaxesAndAPronySeriesFollowsItsHistory()
        {
            // one Maxwell arm: a held strain relaxes as σ₀·e^(−t/τ)
            var maxwell = new PronySeries(0).Arm(2e9, 10);
            double s0 = maxwell.Step(0.01, 1e-9);
            double s = s0;
            for (int k = 0; k < 100; k++) s = maxwell.Step(0.01, 0.5);
            _out.WriteLine($"Maxwell: {s0 / 1e6:0.000} MPa at once, {s / 1e6:0.0000} MPa after 50 s (σ₀·e^(−5) {s0 * Math.Exp(-5) / 1e6:0.0000})");
            Assert.InRange(s0 / (2e9 * 0.01), 1 - 1e-9, 1 + 1e-9);
            Assert.InRange(s / (s0 * Math.Exp(-5)), 0.999999, 1.000001);

            // a polymer of three arms pulled at a constant rate: σ(t) = ε̇·[E∞·t + Σ Eᵢ·τᵢ·(1 − e^(−t/τᵢ))]
            var pp = new PronySeries(0.4e9).Arm(0.5e9, 0.1).Arm(0.3e9, 1).Arm(0.2e9, 10);
            double rate = 1e-3, stress = 0;
            for (int k = 1; k <= 300; k++) stress = pp.Step(rate * k * 0.1, 0.1);
            double t = 30, expected = rate * (0.4e9 * t + 0.5e9 * 0.1 * (1 - Math.Exp(-t / 0.1)) + 0.3e9 * 1 * (1 - Math.Exp(-t / 1)) + 0.2e9 * 10 * (1 - Math.Exp(-t / 10)));
            _out.WriteLine($"constant rate, 30 s: {stress / 1e6:0.000000} MPa (closed form {expected / 1e6:0.000000})");
            Assert.InRange(stress / expected, 1 - 1e-12, 1 + 1e-12);
            Assert.Equal(1.4e9, pp.Instant);
            Assert.Equal(0.4e9 + 0.5e9 * Math.Exp(-1) + 0.3e9 * Math.Exp(-0.1) + 0.2e9 * Math.Exp(-0.01), pp.Relaxation(0.1), 3);
        }

        [Fact]
        public void KelvinVoigtAndMaxwellCreepAreTheirLaws()
        {
            Assert.Equal(1e6 / 1e9 * (1 - Math.Exp(-2)), PronySeries.KelvinVoigtCreep(1e6, 1e9, 1e10, 20), 15);
            Assert.Equal(1e6 / 1e9 + 1e6 * 20 / 1e10, PronySeries.MaxwellCreep(1e6, 1e9, 1e10, 20), 15);
        }
    }
}
