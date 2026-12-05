using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kosul-durdur] sim.run_until stops a run when a condition holds or an event comes, at the first check after it.</summary>
    public class ApiRunUntilTests
    {
        private readonly ITestOutputHelper _out;

        public ApiRunUntilTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, string args = "{}")
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static ApiSession Falling(out double z0)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.5]}]}");
            z0 = (double)Ok(s, "object.get_pose", "{\"id\":\"Kutu\"}")["position"]![2]!;
            return s;
        }

        [Fact]
        public void ARunStopsWhenItsConditionHolds()
        {
            using var s = Falling(out double z0);
            string until = "{\"until\":{\"expr\":\"Kutu.z < " + (z0 - 0.2).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"},\"timeout_s\":2,\"check_every_s\":0.005}";
            var r = Ok(s, "sim.run_until", until);
            double t = (double)r["time"]!, theory = Math.Sqrt(2 * 0.2 / 9.81);
            _out.WriteLine(r.ToJsonString());
            Assert.True((bool)r["met"]!);
            Assert.Equal("condition", (string)r["reason"]!);
            Assert.InRange(t, theory - 0.001, theory + 0.006);   // the first check after it crossed
            Assert.True((double)r["values"]!["Kutu.z"]! < z0 - 0.2);
        }

        [Fact]
        public void AnExperimentsRunsStopWhenTheirConditionHolds()
        {
            using var s = Falling(out double z0);
            string at = (z0 - 0.2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var r = Ok(s, "experiment.run", "{\"spec\":{\"duration\":2,\"sample_interval\":0.005,\"repeats\":1,\"firmware\":false,\"stop_when\":{\"expr\":\"Kutu.z < " + at + "\"},\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\"}]}}");
            double z = (double)r["runs"]![0]!["values"]!["z"]!;
            _out.WriteLine($"stopped at z {z:F4} (threshold {z0 - 0.2:F4})");
            Assert.InRange(z, z0 - 0.22, z0 - 0.2);   // stopped just past it, not fallen to the floor
        }

        [Fact]
        public void ARunStopsAtTheFirstImpactOrAtItsTimeout()
        {
            using var s = Falling(out double z0);
            var r = Ok(s, "sim.run_until", "{\"until\":{\"event\":{\"code\":\"impact\"}},\"timeout_s\":2}");
            _out.WriteLine(r.ToJsonString());
            Assert.Equal("event", (string)r["reason"]!);
            Assert.Equal("impact", (string)r["event"]!["code"]!);
            Assert.InRange((double)r["time"]!, 0.25, 0.4);   // the fall to the floor
            Assert.NotEmpty((JsonArray)Ok(s, "events.poll"));   // its events are still the client's to read

            var never = Ok(s, "sim.run_until", "{\"until\":{\"any\":[{\"expr\":\"Kutu.z < -1\"},{\"event\":{\"code\":\"body_broken\"}}]},\"timeout_s\":0.1}");
            Assert.False((bool)never["met"]!);
            Assert.Equal("timeout", (string)never["reason"]!);

            var e = Send(s, "sim.run_until", "{\"until\":{\"expr\":\"Kutuu.z < 0\"}}")["error"]!["data"]!;
            Assert.Equal("Kutu", (string)e["suggestions"]![0]!);
            e = Send(s, "sim.run_until", "{\"until\":{\"event\":{\"code\":\"impakt\"}}}")["error"]!["data"]!;
            Assert.Equal("unknown_event", (string)e["reason"]!);
        }
    }
}
