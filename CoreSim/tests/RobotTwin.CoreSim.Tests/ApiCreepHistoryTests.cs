using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sunme] Creep under a load that changes and in a temperature field: a PLA bar pulled for 50 h and let go keeps the
    /// creep strain it had at 50 h (the closed form there), its stress gone and its elastic stretch back; held at 60 °C at
    /// both ends it creeps at the law's Arrhenius coefficient for 60 °C, as the same bar does at a uniform 60 °C.
    /// </summary>
    public sealed class ApiCreepHistoryTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCreepHistoryTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static double[] Arr(JsonNode n) => ((JsonArray)n).Select(v => (double)v!).ToArray();

        private const string Setup = "\"fixed\":\"-x\",\"load\":\"+x\",\"force\":[500,0,0],\"material\":\"PLA\",\"element_size\":5,\"probe\":[0,0,5]";

        [Fact]
        public void ABarLetGoKeepsItsCreepAndGivesBackItsStretch()
        {
            using var s = new ApiSession();
            Ok(s, "model.new", "{}");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10}}]}");
            var r = Ok(s, "part.creep", "{" + Setup + ",\"A\":1.6e-7,\"n\":3,\"m\":-0.5,\"hours\":100,\"frames\":12,\"load_history\":[[0,1],[50,0]]}");
            var times = Arr(r["times"]!);
            var strain = Arr(r["creep_strain"]!);
            var stress = Arr(r["stress"]!);
            var disp = Arr(r["displacement"]!);
            var law = new NortonBailey(StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5), 3, -0.5);
            double at50 = law.StrainAt(5e6, 50 * 3600);
            int loaded = Enumerable.Range(0, times.Length).Last(k => times[k] < 50);
            _out.WriteLine($"{times[loaded]:F2} h: strain {strain[loaded]:E4}, σ {stress[loaded]:F3} MPa, u {disp[loaded]:F5} mm; {times[^1]:F0} h: strain {strain[^1]:E4} (closed form at 50 h {at50:E4}), σ {stress[^1]:F4} MPa, u {disp[^1]:F5} mm");
            Assert.InRange(strain[^1] / at50, 0.98, 1.02);   // the creep strain stays where the load left it
            Assert.InRange(Math.Abs(stress[^1]), 0, 0.02);   // no load, no stress
            Assert.InRange(stress[loaded], 4.95, 5.05);
            // the middle (50 mm from the clamp) moves back by its elastic stretch σ·L/E; the creep stays
            double elastic = 5e6 / StructuralMaterial.For("PLA").E * 50;
            double loadedCreep = law.StrainAt(5e6, times[loaded] * 3600) * 50;
            Assert.InRange((disp[loaded] - loadedCreep - elastic) / elastic, -0.05, 0.05);
            Assert.InRange((disp[^1] - at50 * 50) / (at50 * 50), -0.05, 0.05);   // the clamp holds the bar's end from narrowing: a little less
        }

        [Fact]
        public void ABarHeldAtATemperatureCreepsAtItsArrheniusRate()
        {
            using var s = new ApiSession();
            Ok(s, "model.new", "{}");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10}}]}");
            const string law = "\"A\":1.6e-7,\"n\":3,\"m\":-0.5,\"hours\":100,\"frames\":4,\"q\":30,\"reference_c\":20";
            var held = Ok(s, "part.creep", "{" + Setup + "," + law + ",\"temperatures\":[{\"faces\":\"-x\",\"celsius\":60},{\"faces\":\"+x\",\"celsius\":60}]}");
            var uniform = Ok(s, "part.creep", "{" + Setup + "," + law + ",\"celsius\":60}");
            var nb = new NortonBailey(StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5), 3, -0.5, 30000, 293.15);
            double expected = nb.StrainAt(5e6, 100 * 3600, 333.15);
            double h = Arr(held["creep_strain"]!)[^1], u = Arr(uniform["creep_strain"]!)[^1];
            _out.WriteLine($"faces held at 60 °C: {h:E4}; uniform 60 °C {u:E4}; closed form {expected:E4} (Arrhenius ×{nb.CoefficientAt(333.15) / nb.A:F3})");
            Assert.InRange(h / expected, 0.98, 1.02);
            Assert.InRange(h / u, 0.995, 1.005);
        }
    }
}
