using System;
using System.Linq;
using RobotTwin.CoreSim.Aero;
using RobotTwin.CoreSim.Mechanics;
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

        /// <summary>
        /// [pervane-kavitasyon] The B4-70 of P/D 1.0 against the series' published open-water curve, as Heliciel's validation
        /// page quotes it from Bernitsas, Ray and Kinley: K_T 0.455 at rest, the efficiency's peak 0.695 at J 0.842, no thrust at
        /// J 1.062. Read off a printed curve, so to about 1 % in K_T and η, 0.01 in J.
        /// </summary>
        [Fact]
        public void TheB4_70MatchesThePublishedCurvesPoints()
        {
            double kt0 = WageningenB.ThrustCoefficient(0, 1.0, 0.70, 4);
            double bestJ = 0, bestEta = 0;
            for (double j = 0.5; j <= 1.0; j += 0.0005)
            {
                double eta = WageningenB.Efficiency(j, 1.0, 0.70, 4);
                if (eta > bestEta) (bestEta, bestJ) = (eta, j);
            }

            double lo = 0.8, hi = 1.3;
            for (int k = 0; k < 60; k++)
            {
                double mid = (lo + hi) / 2;
                if (WageningenB.ThrustCoefficient(mid, 1.0, 0.70, 4) > 0) lo = mid;
                else hi = mid;
            }

            _out.WriteLine($"B4-70, P/D 1.0: K_T(0) {kt0:F4} (0.455), η max {bestEta:F4} at J {bestJ:F3} (0.695 at 0.842), K_T = 0 at J {lo:F4} (1.062)");
            Assert.InRange(kt0, 0.455 * 0.99, 0.455 * 1.01);
            Assert.InRange(bestEta, 0.695 * 0.99, 0.695 * 1.01);
            Assert.InRange(bestJ, 0.832, 0.852);
            Assert.InRange(lo, 1.052, 1.072);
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

        [Fact]
        public void CarmichaelsExampleIsTheNotes()
        {
            Assert.Equal(8.88, WageningenB.CarmichaelPercent(0.2, 0.4), 2);   // MIT 2.611's worked example: σ 0.4, τ_c 0.2
            Assert.Equal(0, WageningenB.CarmichaelPercent(0.05, 1.5));
        }

        /// <summary>
        /// [pervane-kavitasyon] A B3-50 screw in water turns at 30 rev/s while moving ahead at 0.6 m/s: its thrust and torque are
        /// the series' K_T(J)·ρn²D⁴ and K_Q(J)·ρn²D⁵ at J = V/(nD), its efficiency η₀(J); near the surface and spun hard its
        /// blades cavitate as Carmichael's correlation says, and deeper they do not.
        /// </summary>
        [Fact]
        public void AMarineScrewInWaterFollowsTheSeriesAndCavitatesNearTheSurface()
        {
            const double d = 0.040, pd = 1.0, ae = 0.50, rho = 998;
            var spec = Sandbox.ReadyParts.Find("prop-b3-40-ccw")!;
            Assert.Equal((3, 0.50), (spec.Blades, spec.AreaRatio));
            Propeller Screw(double n, double v, double depth, out Mechanics.PhysicsScene scene)
            {
                scene = new Mechanics.PhysicsScene { GroundEnabled = false };
                scene.LiquidDensityAt = (_, _) => rho;
                scene.LiquidDepthAt = _ => depth;
                var body = new Mechanics.SceneBody { Shape = Mechanics.CollisionShape.Box(new Vec3(0.01, 0.01, 0.01)), Mass = 0.01, Velocity = new Vec3(0, 0, v) };
                scene.AddBody(body);
                var p = new Propeller
                {
                    Body = body, Diameter = d, Pitch = pd * d, AreaRatio = ae, Blades = 3,
                    ThrustCoefficient = Sandbox.PropellerAero.ThrustPerOmega2(spec), TorqueCoefficient = Sandbox.PropellerAero.TorquePerOmega2(spec),
                    AngularVelocity = 2 * Math.PI * n
                };
                p.Apply(scene, 1e-3);
                return p;
            }

            var screw = Screw(30, 0.6, 1.0, out _);
            double j = 0.6 / (30 * d), kt = WageningenB.ThrustCoefficient(j, pd, ae, 3), kq = WageningenB.TorqueCoefficient(j, pd, ae, 3);
            _out.WriteLine($"J {screw.AdvanceRatio:0.000}: thrust {screw.Thrust:0.0000} N (K_T·ρn²D⁴ {kt * rho * 900 * Math.Pow(d, 4):0.0000}), torque {screw.DragTorque * 1000:0.0000} mN·m (K_Q·ρn²D⁵ {kq * rho * 900 * Math.Pow(d, 5) * 1000:0.0000}), η₀ {screw.OpenWaterEfficiency:0.000}, σ0.7R {screw.CavitationNumber:0.00}, cavitating {screw.CavitationPercent:0.0} %");
            Assert.Equal(j, screw.AdvanceRatio, 9);
            Assert.Equal(kt * rho * 900 * Math.Pow(d, 4), screw.Thrust, 9);
            Assert.Equal(kq * rho * 900 * Math.Pow(d, 5), screw.DragTorque, 9);
            Assert.Equal(WageningenB.Efficiency(j, pd, ae, 3), screw.OpenWaterEfficiency, 12);
            Assert.Equal(0, screw.CavitationPercent);

            var hard = Screw(120, 0, 0.02, out _);   // 7200 rpm just under the surface
            var deep = Screw(120, 0, 10, out _);     // the same 10 m down
            double sigma = WageningenB.CavitationNumber(101325, 0.02, Propeller.VapourPressure, rho, 0, 120, d);
            double tau = hard.Thrust / (ae * Math.PI / 4 * d * d * WageningenB.ProjectedShare(pd) * 0.5 * rho * Math.Pow(0.7 * Math.PI * 120 * d, 2));
            _out.WriteLine($"120 rev/s at 2 cm: σ {hard.CavitationNumber:0.000}, τ_c {tau:0.000}, cavitating {hard.CavitationPercent:0.0} %; at 10 m: σ {deep.CavitationNumber:0.000}, {deep.CavitationPercent:0.0} %");
            Assert.Equal(sigma, hard.CavitationNumber, 9);
            Assert.Equal(WageningenB.CarmichaelPercent(tau, sigma), hard.CavitationPercent, 9);
            Assert.True(hard.CavitationPercent > 0 && deep.CavitationPercent < hard.CavitationPercent);
        }
    }
}
