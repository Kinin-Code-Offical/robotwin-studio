using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [isil-temas] Thermal contact conductance against Incropera's Table 3.1 (metal interfaces in a vacuum at 100 kN/m²:
    /// aluminium 1.5–5.0, stainless steel 6–25 ×10⁻⁴ m²K/W) for surfaces of 1 µm RMS, the gas gap's share in air, and the
    /// elastic contact of polymers.
    /// </summary>
    public class ContactConductanceTests
    {
        private readonly ITestOutputHelper _out;

        public ContactConductanceTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(167, 276e6, 69e9, 0.33, 1.5e-4, 5.0e-4)]   // aluminium 6061-T6
        [InlineData(16, 215e6, 193e9, 0.29, 6e-4, 25e-4)]      // stainless steel 304
        public void AMetalInterfaceInAVacuumIsIncroperasAtLowPressure(double k, double yield, double e, double nu, double rMin, double rMax)
        {
            var h = ContactConductance.Of(k, k, 1e-6, 1e-6, 3 * yield, e, nu, e, nu, 100e3, air: false);
            _out.WriteLine($"k {k}: h_c {h.Solid:0} W/m²K, R {1 / h.Solid * 1e4:0.00}·10⁻⁴ m²K/W (Incropera {rMin * 1e4:0.0}–{rMax * 1e4:0.0})");
            Assert.Equal(0, h.Gas);
            Assert.InRange(1 / h.Solid, rMin, rMax);
        }

        [Fact]
        public void TheFormulasAreMikicsAndYovanovichs()
        {
            double sigma = Math.Sqrt(2) * 1e-6, m = Math.Sqrt(2) * 0.125, hc = 3 * 276e6, p = 1e6;
            var h = ContactConductance.Of(167, 167, 1e-6, 1e-6, hc, 69e9, 0.33, 69e9, 0.33, p);
            Assert.Equal(1.25 * 167 * (m / sigma) * Math.Pow(p / hc, 0.95), h.Solid, 6);
            double y = 1.185 * sigma * Math.Pow(-Math.Log(3.132 * p / hc), 0.547);
            Assert.Equal(0.026 / (y + 0.37e-6), h.Gas, 6);
            Assert.True(ContactConductance.Of(167, 167, 1e-6, 1e-6, hc, 69e9, 0.33, 69e9, 0.33, 2 * p).Solid > h.Solid * 1.9);   // nearly as the pressure

            using var s = new ApiSession();
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"assembly.contact\",\"params\":{\"material_a\":\"PLA\",\"pressure_kpa\":300,\"roughness_um\":10}}")!)!["result"]!;
            _out.WriteLine(r.ToJsonString());
            Assert.Equal("elastic", (string)r["regime"]!);
            Assert.True((double)r["gas_w_m2k"]! > (double)r["solid_w_m2k"]!);   // printed plastic touches little: the air in its gaps carries most
        }

        [Fact]
        public void TheFlatnessIsIso2768sClassK()
        {
            Assert.Equal(0.05e-3, ContactConductance.FlatnessK(0.008), 12);
            Assert.Equal(0.1e-3, ContactConductance.FlatnessK(0.025), 12);
            Assert.Equal(0.2e-3, ContactConductance.FlatnessK(0.05), 12);
            Assert.Equal(0.4e-3, ContactConductance.FlatnessK(0.2), 12);
        }

        /// <summary>
        /// [isil-temas] Incropera's Table 3.1 specimens are flat to a laboratory's standard; a part made to ISO 2768-2 K (a
        /// Ø25 mm face: 0.1 mm) touches over a small spot and its contact resists 5 to 15 times more. The deviation is the
        /// flatness, not the model: the spot is Hertz's and the spreading Yovanovich's.
        /// </summary>
        [Theory]
        [InlineData(167, 276e6, 69e9, 0.33, 100e3, 5.0e-4)]
        [InlineData(167, 276e6, 69e9, 0.33, 10e6, 0.4e-4)]
        [InlineData(16, 215e6, 193e9, 0.29, 100e3, 25e-4)]
        [InlineData(16, 215e6, 193e9, 0.29, 10e6, 4e-4)]
        public void AnIso2768FaceResistsMoreThanIncroperasSpecimens(double k, double yield, double e, double nu, double pressure, double incroperaMax)
        {
            double area = Math.PI * 0.0125 * 0.0125;
            var f = ContactConductance.Flat(k, k, e, nu, e, nu, 3 * yield, pressure * area, area, ContactConductance.FlatnessK(0.025), ContactConductance.MachinedSigma, air: false);
            double r = area / f.Contact;
            _out.WriteLine($"k {k}, {pressure / 1e3:0} kPa: R {r * 1e4:0.00}·10⁻⁴ m²K/W (Incropera at most {incroperaMax * 1e4:0.00}), spot a/b {f.SpotShare:0.00}");
            Assert.InRange(r / incroperaMax, 1, 20);
        }

        [Fact]
        public void TheSpotIsHertzsAndTheSpreadingYovanovichs()
        {
            double area = 0.0025, b = Math.Sqrt(area / Math.PI), delta = 0.2e-3, force = 4000;
            double eStar = 1 / (2 * (1 - 0.33 * 0.33) / 69e9), radius = b * b / (2 * delta) / 2, a = Math.Cbrt(3 * force * radius / (4 * eStar));
            var f = ContactConductance.Flat(167, 167, 69e9, 0.33, 69e9, 0.33, 3 * 276e6, force, area, delta, ContactConductance.MachinedSigma);
            Assert.Equal(a / b, f.SpotShare, 9);
            var micro = ContactConductance.Of(167, 167, ContactConductance.MachinedSigma, ContactConductance.MachinedSigma, 3 * 276e6, 69e9, 0.33, 69e9, 0.33, force / (Math.PI * a * a), air: false);
            double expected = 1 / (1 / (micro.Solid * Math.PI * a * a) + Math.Pow(1 - a / b, 1.5) / (2 * 167 * a));
            Assert.Equal(expected, f.Contact, 9);
            Assert.Equal(0.026 * (area - Math.PI * a * a) / (delta / 2 + 0.37e-6), f.Air, 9);
        }

        [Fact]
        public void TwoScrewedAluminiumPlatesPassHeatByTheirPreload()
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, string args = "{}")
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Ok("circuit.new");
            Ok("assembly.open");
            Ok("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"plate\",\"size\":[0.1,0.1,0.004],\"name\":\"Alt\",\"material\":\"aluminium\",\"fixed\":true},"
                             + "{\"op\":\"add_body\",\"shape\":\"plate\",\"size\":[0.05,0.05,0.003],\"name\":\"Üst\",\"material\":\"aluminium\",\"position\":[0,0,0.0035]},"
                             + "{\"op\":\"join\",\"a\":\"Üst\",\"b\":\"Alt\",\"fastening\":\"vida-somun\"}]}");
            Ok("sim.step", "{\"dt\":0.01,\"steps\":5}");
            var w = (WorldRunner)s.Runner!;
            var top = w.World.Objects.Single(o => o.Name == "Üst");
            var link = w.Physics!.HeatLinksOf(top.Id).Single();
            var bolt = w.Physics.BoltLives.Single();
            var flat = ContactConductance.Flat(167, 167, 69e9, 0.33, 69e9, 0.33, 3 * 276e6, 2 * bolt.Assembly, 0.0025, ContactConductance.FlatnessK(2 * Math.Sqrt(0.0025 / Math.PI)), ContactConductance.MachinedSigma);
            _out.WriteLine($"preload {2 * bolt.Assembly:0} N: {link.ConductanceWK:0.000} W/K (spot {flat.Contact:0.000} + air {flat.Air:0.000}); the old flat 400 W/m²K × 15 %: {400 * 0.15 * 0.0025:0.000} W/K");
            Assert.InRange(link.ConductanceWK / (flat.Contact + flat.Air), 0.9, 1.1);
            Assert.InRange(link.ConductanceWK, 1, 5);
        }
    }
}
