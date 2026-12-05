using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-fem-cfd] An outside tester's 0.12 report: not every FEM and CFD setting reached the headless API. analysis.run
    /// takes the analysis window's settings: the FEM's method, size and modes, the heat grid, the air flow, what is recorded.
    /// </summary>
    public class ApiSolverSettingsTests
    {
        private readonly ITestOutputHelper _out;

        public ApiSolverSettingsTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheSettingsReachTheSolvers()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "sarkac", ["world"] = true });
            Ok(s, "analysis.run", JsonNode.Parse("{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":50,\"stress\":true,\"fem\":{\"method\":\"tet\",\"cells\":400,\"instants\":3,\"modal\":true},"
                + "\"cfd\":{\"speed_m_s\":3,\"resolution\":16,\"passes\":2},\"record\":{\"nodes\":false}}")!.AsObject());
            var modes = (JsonArray)Ok(s, "analysis.modal");
            _out.WriteLine("modal: " + modes.ToJsonString().Substring(0, System.Math.Min(200, modes.ToJsonString().Length)));
            Assert.NotEmpty(modes);   // fem.modal reached the solver
            var flow = Ok(s, "analysis.flow");
            _out.WriteLine("flow: " + flow.ToJsonString().Substring(0, System.Math.Min(200, flow.ToJsonString().Length)));
            Assert.True(flow is JsonArray { Count: > 0 }, "cfd reached the air flow");
        }

        [Fact]
        public void ASettingWithASlipOrOutOfRangeIsRefused()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "sarkac", ["world"] = true });
            var e = Send(s, "analysis.run", JsonNode.Parse("{\"seconds\":0.1,\"fem\":{\"methd\":\"tet\"}}")!.AsObject())["error"]!["data"]!;
            Assert.Equal("fem.methd", (string)e["param"]!);
            Assert.Equal("method", (string)e["suggestions"]![0]!);
            e = Send(s, "analysis.run", JsonNode.Parse("{\"seconds\":0.1,\"cfd\":{\"axis\":\"+Q\"}}")!.AsObject())["error"]!["data"]!;
            Assert.Equal("cfd.axis", (string)e["param"]!);
            e = Send(s, "analysis.run", JsonNode.Parse("{\"seconds\":0.1,\"heat\":{\"cell_mm\":-1}}")!.AsObject())["error"]!["data"]!;
            Assert.Equal("cell_mm", (string)e["param"]!);
        }
    }
}
