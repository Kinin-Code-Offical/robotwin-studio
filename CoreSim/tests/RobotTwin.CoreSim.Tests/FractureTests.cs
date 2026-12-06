using System;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirilma-mekanigi] Fracture mechanics against the handbook: Tada's single edge crack in tension (F 1.12 shallow, 2.83
    /// at half the width), Feddersen's centre crack, G = K²/E', the critical crack at K_IC, and Paris's law against its
    /// closed form.
    /// </summary>
    public class FractureTests
    {
        private readonly ITestOutputHelper _out;

        public FractureTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheHandbooksFactorsAreTadas()
        {
            Assert.Equal(1.12, Fracture.EdgeCrackFactor(0, 1), 9);
            Assert.InRange(Fracture.EdgeCrackFactor(0.5, 1), 2.81, 2.84);   // Tada's table: 2.83 at a/b 0.5
            Assert.InRange(Fracture.EdgeCrackFactor(0.3, 1), 1.65, 1.67);   // and 1.66 at 0.3
            Assert.Equal(Math.Sqrt(Math.Sqrt(2)), Fracture.CentreCrackFactor(0.25, 1), 12);   // 2a/W = 0.5: √sec(π/4)
            double k = Fracture.StressIntensity(Fracture.EdgeCrackFactor(0.005, 0.05), 100e6, 0.005);
            _out.WriteLine($"5 mm edge crack in a 50 mm strip at 100 MPa: K_I {k / 1e6:0.00} MPa·√m");
            Assert.Equal(1.12 - 0.0231 + 0.1055 - 0.02172 + 0.003039, Fracture.EdgeCrackFactor(0.005, 0.05), 9);
            Assert.Equal(2 * 1e6 * Math.Sqrt(0.01 / Math.PI), Fracture.PennyCrack(1e6, 0.01), 9);
        }

        [Fact]
        public void TheEnergyReleaseAndTheCriticalCrackFollowK()
        {
            double k = 30e6, g = Fracture.EnergyRelease(k, 200e9, 0.3, true);
            Assert.Equal(k * k * (1 - 0.09) / 200e9, g, 9);
            // a steel of K_IC 50 MPa·√m with an edge crack in a 100 mm strip at 300 MPa: K_I(a) = K_IC
            double a = Fracture.CriticalCrack(x => Fracture.EdgeCrackFactor(x, 0.1), 300e6, 50e6, 0.06);
            _out.WriteLine($"critical edge crack at 300 MPa: {a * 1000:0.000} mm");
            Assert.Equal(50e6, Fracture.StressIntensity(Fracture.EdgeCrackFactor(a, 0.1), 300e6, a), 0);
        }

        [Fact]
        public void ParissLawIntegratesToItsClosedForm()
        {
            // a steel (C 6.9·10⁻¹² m/cycle per (MPa√m)^3: 6.9e-12·1e-18 in Pa) with Y 1.12, Δσ 100 MPa, 1 mm to 10 mm
            double c = 6.9e-12 * Math.Pow(1e-6, 3), n = Fracture.ParisCycles(_ => 1.12, 100e6, 1e-3, 10e-3, c, 3);
            double closed = Fracture.ParisCyclesConstant(1.12, 100e6, 1e-3, 10e-3, c, 3);
            _out.WriteLine($"1 → 10 mm at Δσ 100 MPa: {n:0} cycles (closed form {closed:0})");
            Assert.InRange(n / closed, 1 - 1e-9, 1 + 1e-9);
            // in a finite strip the crack speeds up as Y grows: fewer cycles than the constant 1.12 gives
            Assert.True(Fracture.ParisCycles(x => Fracture.EdgeCrackFactor(x, 0.02), 100e6, 1e-3, 10e-3, c, 3) < closed);
        }
    }
}
