using System;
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
    /// [sunme] A part's creep through the API: a 100 × 10 × 10 mm PLA bar held at one end and pulled at the other for 100 h
    /// creeps in its middle Norton–Bailey's closed form at the bar's stress at every moment; the law in SI gives the same run;
    /// one moment's field is the part's; each wrong value of the law is named.
    /// </summary>
    public class ApiPartCreepTests
    {
        private readonly ITestOutputHelper _out;

        public ApiPartCreepTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Send(ApiSession s, string method, string paramsJson = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Send(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static double[] Arr(JsonNode n) => ((JsonArray)n).Select(v => (double)v!).ToArray();

        private const string Setup = "\"fixed\":\"-x\",\"load\":\"+x\",\"force\":[500,0,0],\"material\":\"PLA\",\"element_size\":5";

        private const string Law = "\"A\":1.6e-7,\"n\":3,\"m\":-0.5,\"hours\":100,\"frames\":4";

        [Fact]
        public void APulledBarCreepsTheClosedFormInItsMiddle()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10},\"infill\":1}]}");

            var first = Ok(s, "part.creep", "{" + Setup + "," + Law + ",\"field\":\"creep_strain\"}");
            var nodes = ((JsonArray)first["field"]!["nodes"]!).Select(n => Arr(n!)).ToArray();
            var values = Arr(first["field"]!["values"]!);
            Assert.Equal(nodes.Length, values.Length);
            Assert.Equal(100, (double)first["field"]!["at"]!, 9);
            Assert.Equal(Arr(first["max"]!["creep_strain"]!).Last(), values.Max());
            var centre = Enumerable.Range(0, 3).Select(a => (nodes.Min(p => p[a]) + nodes.Max(p => p[a])) / 2).ToArray();

            var r = Ok(s, "part.creep", "{" + Setup + "," + Law + ",\"probe\":[" + string.Join(",", centre.Select(c => c.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]}");
            var times = Arr(r["times"]!);
            var strain = Arr(r["creep_strain"]!);
            var stress = Arr(r["stress"]!);
            var law = new NortonBailey(StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5), 3, -0.5);
            Assert.Equal(5, times.Length);
            for (int k = 0; k < times.Length; k++)
            {
                double expected = law.StrainAt(5e6, times[k] * 3600);
                _out.WriteLine($"{times[k],8:0.###} h: creep strain {strain[k]:E4} (closed form {expected:E4}), σ {stress[k]:F4} MPa");
                Assert.InRange(stress[k], 4.95, 5.05);
                if (k > 0) Assert.InRange(strain[k] / expected, 0.98, 1.02);
            }

            // the same law in SI is the same run
            double si = StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5);
            var again = Ok(s, "part.creep", "{" + Setup + ",\"A\":" + si.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ",\"units\":\"SI\",\"n\":3,\"m\":-0.5,\"hours\":100,\"frames\":4}");
            Assert.Equal(Arr(first["displacement"]!), Arr(again["displacement"]!));
        }

        [Theory]
        [InlineData("\"n\":3,\"hours\":10", "A")]
        [InlineData("\"A\":0,\"n\":3,\"hours\":10", "A")]
        [InlineData("\"A\":1e-7,\"n\":0.5,\"hours\":10", "n")]
        [InlineData("\"A\":1e-7,\"n\":3,\"m\":-1,\"hours\":10", "m")]
        [InlineData("\"A\":1e-7,\"n\":3,\"q\":80,\"hours\":10", "reference_c")]
        [InlineData("\"A\":1e-7,\"n\":3", "hours")]
        [InlineData("\"A\":1e-7,\"n\":3,\"hours\":10,\"units\":\"psi\"", "units")]
        [InlineData("\"A\":1e-7,\"n\":3,\"hours\":10,\"field\":\"heat\"", "field")]
        public void AWrongLawIsNamed(string law, string param)
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10},\"infill\":1}]}");
            var e = Send(s, "part.creep", "{" + Setup + "," + law + ",\"frames\":1}")["error"]!;
            Assert.Equal(param, (string)e["data"]!["param"]!);
        }
    }
}
