using System;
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
    }
}
