using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kaynak-yonetimi] Experiments in the background: one paused does not advance while another runs to its end and is kept
    /// (its run id answers experiment.result); the paused one finishes once resumed; one cancelled stops; one over its time
    /// budget says so; the estimate is made from one run before anything starts.
    /// </summary>
    public sealed class ExperimentPoolTests
    {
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

        private const string Spec = "{\"name\":\"drop\",\"duration\":0.2,\"repeats\":1,\"firmware\":false,\"parallel\":false,"
            + "\"factors\":[{\"target\":\"environment.Gravity\",\"values\":[9.81,5,3,1.62]}],"
            + "\"metrics\":[{\"name\":\"low\",\"source\":\"Kutu.z\",\"reduce\":\"min\",\"accept\":\"< 0.1\"}]}";

        [Fact]
        public void BackgroundExperimentsAreSteered()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.2]}]}");
            var est = Ok(s, "experiment.estimate", "{\"spec\":" + Spec + "}");
            Assert.Equal(4, (int)est["runs"]!);
            Assert.True((double)est["estimate_s"]! > 0);

            string held = (string)Ok(s, "experiment.start", "{\"spec\":" + Spec + ",\"budget\":{\"cores\":1}}")["experiment_id"]!;
            Ok(s, "experiment.pause", "{\"experiment_id\":\"" + held + "\"}");
            string free = (string)Ok(s, "experiment.start", "{\"spec\":" + Spec + "}")["experiment_id"]!;
            var done = Ok(s, "experiment.status", "{\"experiment_id\":\"" + free + "\",\"wait_s\":60}");
            Assert.Equal("done", (string)done["state"]!);
            Assert.Equal(4, (int)done["done"]!);
            string runId = (string)done["result"]!["provenance"]!["run_id"]!;
            Assert.Equal(runId, (string)Ok(s, "experiment.result", "{\"run_id\":\"" + runId + "\"}")["provenance"]!["run_id"]!);

            var paused = Ok(s, "experiment.status", "{\"experiment_id\":\"" + held + "\"}");
            Assert.Equal("paused", (string)paused["state"]!);
            Assert.True((int)paused["done"]! <= 1, "a paused experiment starts no new run: " + paused.ToJsonString());
            Ok(s, "experiment.resume", "{\"experiment_id\":\"" + held + "\"}");
            Assert.Equal("done", (string)Ok(s, "experiment.status", "{\"experiment_id\":\"" + held + "\",\"wait_s\":60}")["state"]!);

            string stopped = (string)Ok(s, "experiment.start", "{\"spec\":" + Spec.Replace("\"duration\":0.2", "\"duration\":30") + "}")["experiment_id"]!;
            Thread.Sleep(100);
            Ok(s, "experiment.cancel", "{\"experiment_id\":\"" + stopped + "\"}");
            Assert.Equal("cancelled", (string)Ok(s, "experiment.status", "{\"experiment_id\":\"" + stopped + "\",\"wait_s\":30}")["state"]!);

            // far more than 0.3 s however fast the machine: a resting box sleeps, so one 30 s run alone could end in time (CI said "done")
            string over = (string)Ok(s, "experiment.start", "{\"spec\":" + Spec.Replace("\"duration\":0.2", "\"duration\":30").Replace("\"repeats\":1", "\"repeats\":100") + ",\"budget\":{\"seconds\":0.3}}")["experiment_id"]!;
            Assert.Equal("over_budget", (string)Ok(s, "experiment.status", "{\"experiment_id\":\"" + over + "\",\"wait_s\":30}")["state"]!);
            Assert.Equal(4, ((JsonArray)Ok(s, "experiment.status")).Count);
        }
    }
}
