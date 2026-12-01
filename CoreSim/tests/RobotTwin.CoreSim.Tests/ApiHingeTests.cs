using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [canli-mentese] A living hinge through the API: the hinged parts, each band's size and limits (its stiffness
    /// E·w·t³/(12·L), the folds at which it yields and tears), its fold and moment as it runs, and a band's quantities as an
    /// experiment's metric.
    /// </summary>
    public class ApiHingeTests
    {
        private readonly ITestOutputHelper _out;

        public ApiHingeTests(ITestOutputHelper output) => _out = output;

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
        public void AHingesBandsAreReadAndMeasured()
        {
            // a polypropylene strip 80 × 20 × 2 mm held at one half, its 0.4 mm band across the middle: the free half sags
            var w = new WorldDocument();
            var strip = w.AddBody("box", 0.08, 0.02, 0.002, new WorldPose { Z = 0.5 }, "PP");
            strip.Name = "Strip";
            strip.MassKg = StructuralMaterial.For("PP").Density * 0.08 * 0.02 * 0.002;
            strip.IsStatic = true;
            strip.Parameters[WorldPhysics.HingeAtKey] = "0";
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"world_json\":" + System.Text.Json.JsonSerializer.Serialize(w.ToJson()) + ",\"firmware\":false}");

            var listed = Assert.Single((JsonArray)Ok(s, "hinge.list"));
            Assert.Equal("Strip", (string)listed!["name"]!);
            Assert.Equal(1, (int)listed["bands"]!);

            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":30}");
            var h = Ok(s, "hinge.get", "{\"id\":\"Strip\"}");
            _out.WriteLine(h.ToJsonString());
            var pp = StructuralMaterial.For("PP");
            double k = pp.E * 0.02 * Math.Pow(0.0004, 3) / (12 * 0.0015);
            Assert.Equal(k, (double)h["stiffness_nm_per_rad"]!, 6);
            Assert.Equal(2 * 0.0015 * pp.Elongation / 0.0004 * 180 / Math.PI, (double)h["tear_fold_deg"]!, 6);
            var band = h["bands"]![0]!;
            Assert.True((double)band["angle_deg"]! < 0, "the free half sags");
            Assert.False((bool)band["broken"]!);
            Assert.Equal("unknown_object", (string)Request(s, "hinge.get", "{\"id\":\"nobody\"}")["error"]!["data"]!["reason"]!);

            // a band's fold as an experiment's metric; a band the part does not have is refused before any run
            var ex = Ok(s, "experiment.run", "{\"spec\":{\"duration\":0.3,\"repeats\":1,\"firmware\":false,\"metrics\":[{\"name\":\"sag\",\"source\":\"hinge:Strip.1.angle\",\"reduce\":\"min\"},{\"name\":\"folds\",\"source\":\"hinge:Strip.1.cycles\",\"reduce\":\"final\"}]}}");
            double sag = (double)ex["runs"]![0]!["values"]!["sag"]!;
            _out.WriteLine($"sag {sag:F4}°");
            Assert.InRange(sag, -5, -0.01);
            Assert.Contains("1", (string)Request(s, "experiment.run", "{\"spec\":{\"duration\":0.1,\"metrics\":[{\"source\":\"hinge:Strip.2.angle\"}]}}")["error"]!["message"]!);
        }
    }
}
