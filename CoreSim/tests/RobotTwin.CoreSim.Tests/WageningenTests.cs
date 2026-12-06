using System;
using System.Linq;
using RobotTwin.CoreSim.Aero;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [pervane-kavitasyon] The Wageningen B-series polynomials (Oosterveld and van Oossanen 1975, as Bernitsas, Ray and
    /// Kinley 1981 reprint them): 39 thrust and 47 torque terms; a B4-70 of P/D 1.0 gives thrust at rest, loses it near
    /// J ≈ P/D and peaks in efficiency between 0.6 and 0.7, a finer pitch at a lower J; the cavitation number and Keller's
    /// least blade area follow their definitions.
    /// </summary>
    public class WageningenTests
    {
        private readonly ITestOutputHelper _out;

        public WageningenTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheB4_70sOpenWaterCurveIsAPropellers()
        {
            Assert.Equal(39, WageningenB.ThrustTerms);
            Assert.Equal(47, WageningenB.TorqueTerms);
            double Zero(double pd)
            {
                double lo = 0.2, hi = 2;
                for (int k = 0; k < 60; k++)
                {
                    double mid = (lo + hi) / 2;
                    if (WageningenB.ThrustCoefficient(mid, pd, 0.70, 4) > 0) lo = mid;
                    else hi = mid;
                }

                return lo;
            }

            foreach (double pd in new[] { 0.6, 1.0, 1.4 })
            {
                var js = Enumerable.Range(1, 120).Select(k => k * 0.0125).Where(j => j < Zero(pd)).ToList();
                double best = js.Max(j => WageningenB.Efficiency(j, pd, 0.70, 4)), at = js.First(j => WageningenB.Efficiency(j, pd, 0.70, 4) == best);
                _out.WriteLine($"B4-70, P/D {pd}: K_T(0) {WageningenB.ThrustCoefficient(0, pd, 0.7, 4):0.0000}, 10·K_Q(0) {10 * WageningenB.TorqueCoefficient(0, pd, 0.7, 4):0.0000}, K_T = 0 at J {Zero(pd):0.000}, η₀ peaks at {best:0.000} at J {at:0.000}");
                Assert.InRange(Zero(pd), 0.95 * pd, 1.2 * pd);
                Assert.True(WageningenB.ThrustCoefficient(0, pd, 0.7, 4) > 0 && WageningenB.TorqueCoefficient(0, pd, 0.7, 4) > 0);
            }

            double peak = Enumerable.Range(1, 80).Select(k => WageningenB.Efficiency(k * 0.0125, 1.0, 0.70, 4)).Max();
            Assert.InRange(peak, 0.6, 0.72);
            double j0 = 0.6;
            Assert.Equal(j0 * WageningenB.ThrustCoefficient(j0, 1, 0.7, 4) / (2 * Math.PI * WageningenB.TorqueCoefficient(j0, 1, 0.7, 4)), WageningenB.Efficiency(j0, 1, 0.7, 4), 12);
        }

        [Fact]
        public void TheCavitationNumberAndKellersAreaAreTheirDefinitions()
        {
            // a 0.2 m propeller at 20 rev/s, 2 m/s inflow, 0.5 m under the surface of 20 °C water (p_v 2339 Pa)
            double sigma = WageningenB.CavitationNumber(101325, 0.5, 2339, 998, 2, 20, 0.2);
            double v2 = 4 + Math.Pow(0.7 * Math.PI * 20 * 0.2, 2);
            Assert.Equal((101325 + 998 * 9.81 * 0.5 - 2339) / (0.5 * 998 * v2), sigma, 12);
            double area = WageningenB.KellerAreaRatio(4, 500, 101325, 0.5, 2339, 998, 0.2);
            Assert.Equal(2.5 * 500 / ((101325 + 998 * 9.81 * 0.5 - 2339) * 0.04) + 0.2, area, 12);
            _out.WriteLine($"σ0.7R {sigma:0.000}; Keller's least A_E/A_0 for 500 N {area:0.000}");
        }
    }
}
