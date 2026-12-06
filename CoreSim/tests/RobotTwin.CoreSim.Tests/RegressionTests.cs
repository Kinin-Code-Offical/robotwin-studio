using System;
using System.IO;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [regresyon-uret] A box that must reach the floor fails on the Moon's gravity: the regression made from that run fails as
    /// it is, and passes once its world is fixed (the Earth's gravity back); its pytest runs the same experiment.
    /// </summary>
    public sealed class RegressionTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-regression-" + Guid.NewGuid().ToString("N"));

        public RegressionTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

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

        private static string Q(string s) => JsonValue.Create(s)!.ToJsonString();

        [Fact]
        public void TheRegressionFailsUntilTheWorldIsFixed()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.3]}]}");
            Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.35,\"repeats\":1,\"firmware\":false,"
                + "\"factors\":[{\"target\":\"environment.Gravity\",\"values\":[9.81,1.62]}],"
                + "\"metrics\":[{\"name\":\"low\",\"source\":\"Kutu.z\",\"reduce\":\"min\",\"accept\":\"< 0.06\"}]}}");
            var reg = Ok(s, "experiment.regression", "{\"out\":" + Q(_dir) + "}");
            Assert.True((bool)reg["reproduces"]!);
            Assert.Equal("1.62", (string)reg["run"]!["levels"]!["environment.Gravity"]!);
            string spec = Path.Combine(_dir, "experiment.json"), world = Path.Combine(_dir, "world.rwworld");
            Assert.Contains("def test_regression", File.ReadAllText(Path.Combine(_dir, "test_regression.py")));

            Assert.False((bool)Ok(s, "experiment.run", "{\"file\":" + Q(spec) + "}")["passed"]!);   // the fault is there: it fails
            var w = WorldDocument.Load(world);
            Assert.Equal(1.62, w.Environment.Gravity, 6);
            w.Environment.Gravity = 9.81;   // the fix
            w.Save(world);
            Assert.True((bool)Ok(s, "experiment.run", "{\"file\":" + Q(spec) + "}")["passed"]!);   // and now it passes

            Assert.Equal("no_failed_run", (string)Request(s, "experiment.regression", "{\"out\":" + Q(Path.Combine(_dir, "x")) + "}")["error"]!["data"]!["reason"]!);
        }
    }
}
