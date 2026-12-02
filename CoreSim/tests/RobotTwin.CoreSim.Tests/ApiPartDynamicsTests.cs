using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d5-6] A part's dynamic analysis through the API: a 100 × 10 × 10 mm steel cantilever held at one end, 100 N down at the
    /// other. Its first mode by Euler–Bernoulli, f₁ = 1.875²/2π·√(EI/ρAL⁴); a slow swing gives the static deflection; the peak sits
    /// on f₁ with about 1/2ζ magnification; a load put on at once doubles the deflection for a moment, a slow ramp does not.
    /// </summary>
    public class ApiPartDynamicsTests
    {
        private readonly ITestOutputHelper _out;

        public ApiPartDynamicsTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static double[] Arr(JsonNode n) => ((JsonArray)n).Select(v => (double)v!).ToArray();

        private const string Setup = "\"fixed\":\"-x\",\"load\":\"+x\",\"force\":[0,0,-100],\"material\":\"ÇELİK\",\"element_size\":2.5";

        [Fact]
        public void ACantileverSwingsAndRingsAsBeamTheorySays()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10}}]}");
            var steel = StructuralMaterial.For("ÇELİK");
            double ei = steel.E * 0.01 * Math.Pow(0.01, 3) / 12, rhoA = steel.Density * 1e-4, l = 0.1;
            double f1Theory = 1.875 * 1.875 / (2 * Math.PI) * Math.Sqrt(ei / (rhoA * Math.Pow(l, 4)));

            var frf = Ok(s, "part.frequency_response", "{" + Setup + ",\"damping\":0.02,\"from\":50,\"to\":1500,\"points\":400}");
            var fn = Arr(frf["natural_frequencies"]!);
            var freqs = Arr(frf["frequencies"]!);
            var mag = Arr(frf["magnitude"]!);
            double stat = Math.Abs(Arr(frf["static"]!)[2]);
            double peakF = (double)frf["peak"]!["frequency"]!, peakA = (double)frf["peak"]!["amplitude"]!;
            _out.WriteLine($"f1 {fn[0]:0} Hz (beam theory {f1Theory:0}); static {stat:0.0000} mm, at 50 Hz {mag[0]:0.0000}; peak {peakF:0} Hz × {peakA / stat:0.0}");
            Assert.InRange(fn[0], f1Theory * 0.92, f1Theory * 1.05);   // shear and the held face soften it a little
            Assert.Equal(stat, mag[0], stat * 0.02);   // far below resonance: the static deflection (1 − (f/f₁)² ≈ 1)
            Assert.InRange(peakF, fn.Min() * 0.97, fn.Min() * 1.03);   // the peak on the bending mode the load drives
            Assert.InRange(peakA / stat, 15, 30);   // ≈ 1/2ζ = 25, the mode carrying most of the static deflection

            var step = Ok(s, "part.transient", "{" + Setup + ",\"damping\":0.02,\"history\":\"step\"}");
            double factor = (double)step["dynamic_factor"]!;
            var ramp = Ok(s, "part.transient", "{" + Setup + ",\"damping\":0.02,\"history\":\"ramp:0.05\",\"duration\":0.06}");
            double slow = (double)ramp["dynamic_factor"]!;
            _out.WriteLine($"step: dynamic factor {factor:0.00} at {(double)step["peak"]!["time"]! * 1000:0.00} ms; a 50 ms ramp: {slow:0.00}");
            Assert.InRange(factor, 1.8, 2.02);   // 1 + e^(−πζ/√(1−ζ²)) = 1.94 for the one mode
            Assert.InRange(slow, 0.97, 1.08);   // put on over 40 periods: as good as static

            // a side with no face there, a damping out of range
            var bad = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"part.transient\",\"params\":{" + Setup.Replace("\"+x\"", "\"+q\"") + "}}"))!;
            Assert.NotNull(bad["error"]);
            bad = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"part.frequency_response\",\"params\":{" + Setup + ",\"damping\":1.5}}"))!;
            Assert.NotNull(bad["error"]);
        }
    }
}
