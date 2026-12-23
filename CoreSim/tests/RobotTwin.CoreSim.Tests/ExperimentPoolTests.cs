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
            var done = Ok(s, "experiment.status", "{\"experiment_id\":\"" + free + "\",\"wait_s\":180}");
            Assert.Equal("done", (string)done["state"]!);
            Assert.Equal(4, (int)done["done"]!);
            string runId = (string)done["result"]!["provenance"]!["run_id"]!;
            Assert.Equal(runId, (string)Ok(s, "experiment.result", "{\"run_id\":\"" + runId + "\"}")["provenance"]!["run_id"]!);

            var paused = Ok(s, "experiment.status", "{\"experiment_id\":\"" + held + "\"}");
            Assert.Equal("paused", (string)paused["state"]!);
            Assert.True((int)paused["done"]! <= 1, "a paused experiment starts no new run: " + paused.ToJsonString());
            Ok(s, "experiment.resume", "{\"experiment_id\":\"" + held + "\"}");
            Assert.Equal("done", (string)Ok(s, "experiment.status", "{\"experiment_id\":\"" + held + "\",\"wait_s\":180}")["state"]!);

            string stopped = (string)Ok(s, "experiment.start", "{\"spec\":" + Spec.Replace("\"duration\":0.2", "\"duration\":30") + "}")["experiment_id"]!;
            Thread.Sleep(100);
            Ok(s, "experiment.cancel", "{\"experiment_id\":\"" + stopped + "\"}");
            Assert.Equal("cancelled", (string)Ok(s, "experiment.status", "{\"experiment_id\":\"" + stopped + "\",\"wait_s\":180}")["state"]!);

            // far more than 0.3 s however fast the machine: a resting box sleeps, so one 30 s run alone could end in time (CI said "done")
            string over = (string)Ok(s, "experiment.start", "{\"spec\":" + Spec.Replace("\"duration\":0.2", "\"duration\":30").Replace("\"repeats\":1", "\"repeats\":100") + ",\"budget\":{\"seconds\":0.3}}")["experiment_id"]!;
            Assert.Equal("over_budget", (string)Ok(s, "experiment.status", "{\"experiment_id\":\"" + over + "\",\"wait_s\":180}")["state"]!);
            Assert.Equal(4, ((JsonArray)Ok(s, "experiment.status")).Count);
        }
            private static double[] Values(JsonNode result) => ((JsonArray)result["runs"]!).Select(r => (double)r!["values"]![0]!).ToArray();

        /// <summary>
        /// [kaynak-yonetimi] The same experiment again with the cache on takes every run from it, with the same values and far
        /// sooner; a world changed since is run anew.
        /// </summary>
        [Fact]
        public void TheSameRunsComeFromTheCache()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.2]}]}");
            JsonNode Done(string id) => Ok(s, "experiment.status", "{\"experiment_id\":\"" + id + "\",\"wait_s\":180}")["result"]!;
            var first = Done((string)Ok(s, "experiment.start", "{\"spec\":" + Spec + ",\"cache\":true}")["experiment_id"]!);
            var again = Done((string)Ok(s, "experiment.start", "{\"spec\":" + Spec + ",\"cache\":true}")["experiment_id"]!);
            Assert.Equal(0, (int)first["cached"]!);
            Assert.Equal(4, (int)again["cached"]!);
            Assert.Equal(Values(first), Values(again));

            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Öteki\",\"position\":[0.3,0,0.2]}]}");
            var changed = Done((string)Ok(s, "experiment.start", "{\"spec\":" + Spec + ",\"cache\":true}")["experiment_id"]!);
            Assert.Equal(0, (int)changed["cached"]!);   // another world: run again
        }

        /// <summary>
        /// [kaynak-yonetimi] An experiment cancelled half way and started again from its checkpoint runs only what was left, and
        /// ends with the values a run straight through gives; a checkpoint of another experiment is refused.
        /// </summary>
        [Fact]
        public void ACheckpointResumesWhereItStopped()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.2]}]}");
            // eight runs one after another, cancelled once two are done: at least two kept, never all of them, however fast the machine
            string spec = Spec.Replace("\"duration\":0.2", "\"duration\":1.5").Replace("[9.81,5,3,1.62]", "[9.81,8,7,6,5,4,3,1.62]");
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-checkpoint-" + Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                string path = JsonValue.Create(file)!.ToJsonString();
                string id = (string)Ok(s, "experiment.start", "{\"spec\":" + spec + ",\"checkpoint\":" + path + "}")["experiment_id"]!;
                for (int k = 0; k < 18000 && (int)Ok(s, "experiment.status", "{\"experiment_id\":\"" + id + "\"}")["done"]! < 2; k++) Thread.Sleep(10);
                Ok(s, "experiment.cancel", "{\"experiment_id\":\"" + id + "\"}");
                var halted = Ok(s, "experiment.status", "{\"experiment_id\":\"" + id + "\",\"wait_s\":180}");
                int kept = System.IO.File.ReadAllLines(file).Length - 1;
                Assert.InRange(kept, 2, 7);

                // [deney-durdur] what it had made is its result, and says it was stopped
                Assert.Equal("cancelled", (string)halted["state"]!);
                Assert.True((bool)halted["result"]!["stopped"]!);
                Assert.Equal(8, (int)halted["result"]!["planned"]!);
                Assert.Equal(kept, (int)halted["result"]!["runs_total"]!);

                var start = Ok(s, "experiment.start", "{\"spec\":" + spec + ",\"resume\":" + path + ",\"checkpoint\":" + path + "}");
                Assert.Equal(kept, (int)start["resumed"]!);
                var resumed = Ok(s, "experiment.status", "{\"experiment_id\":\"" + (string)start["experiment_id"]! + "\",\"wait_s\":180}")["result"]!;
                Assert.Equal(kept, (int)resumed["resumed"]!);
                var straight = Ok(s, "experiment.status", "{\"experiment_id\":\"" + (string)Ok(s, "experiment.start", "{\"spec\":" + spec + "}")["experiment_id"]! + "\",\"wait_s\":180}")["result"]!;
                Assert.Equal(Values(straight), Values(resumed));

                string other = spec.Replace("\"duration\":1.5", "\"duration\":1.25");
                var refused = Request(s, "experiment.start", "{\"spec\":" + other + ",\"resume\":" + path + "}");
                Assert.Equal("resume", (string)refused["error"]!["data"]!["param"]!);
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }

        /// <summary>
        /// [kaynak-yonetimi] The render queue draws the scene as it was when queued, on the cores given, while the session steps
        /// on: its pictures are the ones render.frame drew at that moment, bit for bit.
        /// </summary>
        [Fact]
        public void TheRenderQueueDrawsTheMomentItWasGiven()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.4]}]}");
            Ok(s, "sim.step", "{\"dt\":0.001,\"steps\":50}");
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-queue-" + Guid.NewGuid().ToString("N"));
            try
            {
                string[] views = { "front", "top", "left", "iso" };
                var now = views.Select(v => Convert.FromBase64String((string)Ok(s, "render.frame", "{\"view\":\"" + v + "\",\"width\":80,\"height\":60}")["data"]!)).ToArray();
                var jobs = string.Join(",", views.Select(v => "{\"path\":" + JsonValue.Create(System.IO.Path.Combine(dir, v + ".png"))!.ToJsonString() + ",\"view\":\"" + v + "\",\"width\":80,\"height\":60}"));
                string id = (string)Ok(s, "render.queue", "{\"jobs\":[" + jobs + "],\"cores\":2}")["queue_id"]!;
                Ok(s, "sim.step", "{\"dt\":0.001,\"steps\":200}");   // the box falls on meanwhile
                JsonNode status = Ok(s, "render.queue_status", "{\"queue_id\":\"" + id + "\"}");
                for (int k = 0; k < 600 && (string)status["state"]! == "running"; k++)
                {
                    Thread.Sleep(50);
                    status = Ok(s, "render.queue_status", "{\"queue_id\":\"" + id + "\"}");
                }

                Assert.Equal("done", (string)status["state"]!);
                Assert.Equal(4, ((JsonArray)status["files"]!).Count);
                Assert.Empty((JsonArray)status["errors"]!);
                for (int k = 0; k < views.Length; k++)
                {
                    var png = System.IO.File.ReadAllBytes(System.IO.Path.Combine(dir, views[k] + ".png"));
                    Assert.Equal(RobotTwin.CoreSim.Formats.PngImage.Encode(now[k], 80, 60), png);
                }
            }
            finally
            {
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            }
        }
    }
}
