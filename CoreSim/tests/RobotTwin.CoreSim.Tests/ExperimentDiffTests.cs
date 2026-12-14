using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [deney-karsilastirma] The same drop on the Earth and on the Moon, compared at 0.2 s: the box is where free fall puts it
    /// in each, so their difference is ½(g₁ − g₂)t²; the picture colours it; an event one of them never has is named.
    /// </summary>
    public sealed class ExperimentDiffTests
    {
        private readonly ITestOutputHelper _out;

        public ExperimentDiffTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TwoExperimentsDifferByTheirFreeFalls()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.5]}]}");
            string Run(double g) => (string)Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.35,\"repeats\":1,\"firmware\":false,"
                + "\"factors\":[{\"target\":\"environment.Gravity\",\"values\":[" + g.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]}],"
                + "\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\"}]}}")["provenance"]!["run_id"]!;
            string earth = Run(9.81), moon = Run(1.62);
            var d = Ok(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + moon + "\",\"at\":{\"time\":0.2},\"width\":64,\"height\":48}");
            double expected = 0.5 * (9.81 - 1.62) * 0.2 * 0.2;
            Assert.Equal("Kutu", (string)d["largest"]!["name"]!);
            Assert.Equal(expected, (double)d["largest"]!["value"]!, 2);
            Assert.NotEmpty(Convert.FromBase64String((string)d["picture"]!["png"]!));
            Assert.Equal("m", (string)d["picture"]!["scale"]!["unit"]!);
            Assert.Equal("unknown_event", (string)Request(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + moon + "\",\"at\":{\"event\":\"impact\"}}")["error"]!["data"]!["reason"]!);
        }

        private static string Gravity(ApiSession s, string name, double g, double seconds, string watch) => (string)Ok(s, "experiment.run", "{\"spec\":{\"name\":\"" + name + "\",\"duration\":" + seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"repeats\":1,\"firmware\":false,"
            + "\"factors\":[{\"target\":\"environment.Gravity\",\"values\":[" + g.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]}],"
            + "\"metrics\":[{\"name\":\"z\",\"source\":\"" + watch + ".z\",\"reduce\":\"final\"}]}}")["provenance"]!["run_id"]!;

        /// <summary>
        /// [deney-karsilastirma] Inside a part: a block resting on the floor under twice the gravity carries twice the stress and
        /// bends twice as far (linear elasticity), so the difference node by node is the first run's own stress and
        /// displacement; a run against itself differs by nothing.
        /// </summary>
        [Fact]
        public void TwiceTheGravityDiffersInsideABlockByItsOwnStress()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.12,0.04,0.03],\"name\":\"Blok\",\"position\":[0,0,0],\"material\":\"PLA\"}]}");
            string earth = Gravity(s, "g", 9.81, 0.3, "Blok"), heavy = Gravity(s, "2g", 19.62, 0.3, "Blok");
            var d = Ok(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + heavy + "\",\"at\":{\"time\":0.25},\"quantity\":\"stress\",\"object\":\"Blok\",\"width\":64,\"height\":48}");
            var part = d["part"]!;
            double sa = (double)part["a"]!["max_von_mises_pa"]!, sb = (double)part["b"]!["max_von_mises_pa"]!;
            _out.WriteLine($"stress: max {sa:F1} Pa and {sb:F1} Pa (ratio {sb / sa:F3}); largest difference {(double)part["max"]!:F1} Pa");
            Assert.Equal("Pa", (string)part["unit"]!);
            Assert.InRange(sb / sa, 1.9, 2.1);
            Assert.InRange((double)part["max"]! / sa, 0.9, 1.1);
            Assert.NotEmpty(Convert.FromBase64String((string)d["picture"]!["png"]!));

            var g = Ok(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + heavy + "\",\"at\":{\"time\":0.25},\"quantity\":\"geometry\",\"object\":\"Blok\",\"width\":64,\"height\":48}")["part"]!;
            double ua = (double)g["a"]!["max_displacement_m"]!;
            _out.WriteLine($"geometry: max displacement {ua * 1e9:F3} nm; largest difference {(double)g["max"]! * 1e9:F3} nm");
            Assert.Equal("m", (string)g["unit"]!);
            Assert.InRange((double)g["max"]! / ua, 0.9, 1.1);

            var same = Ok(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + earth + "\",\"at\":{\"time\":0.25},\"quantity\":\"stress\",\"object\":\"Blok\",\"width\":32,\"height\":24}")["part"]!;
            Assert.InRange((double)same["max"]!, 0, 1e-6 * sa);
        }

        /// <summary>
        /// [deney-karsilastirma] The same cycle: a cylinder rolling down a ramp from rest moves as gravity scales its time, t ∝ 1/√g,
        /// so it reaches its second turn √2 sooner under twice the gravity.
        /// </summary>
        [Fact]
        public void TwiceTheGravityRollsToTheSameTurnRootTwoSooner()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[1.2,0.4,0.02],\"material\":\"steel\",\"name\":\"Rampa\",\"position\":[0,0,0.3],\"rpy_deg\":[0,15,0],\"fixed\":true},"
                + "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"size\":[0.1,0.1,0.04],\"material\":\"steel\",\"name\":\"Silindir\",\"position\":[-0.45,0,0.49305],\"rpy_deg\":[90,0,0]}]}");
            string earth = Gravity(s, "g", 9.81, 2, "Silindir"), heavy = Gravity(s, "2g", 19.62, 2, "Silindir");
            var d = Ok(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + heavy + "\",\"at\":{\"cycle\":2,\"object\":\"Silindir\"},\"width\":32,\"height\":24}");
            double ta = (double)d["a"]!["time"]!, tb = (double)d["b"]!["time"]!;
            _out.WriteLine($"second turn at {ta:F3} s and {tb:F3} s: {ta / tb:F4} (√2 {Math.Sqrt(2):F4})");
            Assert.InRange(ta / tb, Math.Sqrt(2) * 0.97, Math.Sqrt(2) * 1.03);
            // two turns down the ramp's top at 2/3 g sin 15° (set into the ramp it had fallen through and rolled along the underside)
            Assert.InRange(ta, 0.99 * Math.Sqrt(2 * 4 * Math.PI * 0.05 / (9.81 * Math.Sin(15 * Math.PI / 180) / 1.5)), 1.02 * Math.Sqrt(2 * 4 * Math.PI * 0.05 / (9.81 * Math.Sin(15 * Math.PI / 180) / 1.5)));
            Assert.Equal("invalid_param", (string)Request(s, "experiment.diff", "{\"a\":\"" + earth + "\",\"b\":\"" + heavy + "\",\"at\":{\"cycle\":2,\"object\":\"Silindir\",\"by\":\"scan\"}}")["error"]!["data"]!["reason"]!);
        }
    }
}
