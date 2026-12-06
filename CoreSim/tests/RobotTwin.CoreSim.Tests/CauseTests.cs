using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [nedensel-ariza] A box dropped from 2 m lands too fast and is struck hard, one dropped from 5 cm is not: the fault is the
    /// impact the passing run did not have, and trying the failed run again with the low drop makes it go, so the height is the
    /// certain cause.
    /// </summary>
    public sealed class CauseTests
    {
        private readonly ITestOutputHelper _out;

        public CauseTests(ITestOutputHelper output) => _out = output;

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
        public void TheHeightIsTheCertainCauseOfTheImpact()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.05]}]}");
            Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.8,\"repeats\":1,\"firmware\":false,"
                + "\"factors\":[{\"target\":\"Kutu.z\",\"values\":[0.05,2.0]}],"
                + "\"metrics\":[{\"name\":\"fast\",\"source\":\"Kutu.speed\",\"reduce\":\"max\",\"accept\":\"< 3\"}]}}");
            var c = Ok(s, "experiment.cause", "{\"verify\":true}");
            _out.WriteLine(c.ToJsonString());
            Assert.NotNull(c["event"]);
            Assert.Equal("Kutu.z", (string)c["causes"]![0]!["factor"]!);
            Assert.Equal("certain", (string)c["causes"]![0]!["verdict"]!);
            Assert.Equal("2", (string)c["causes"]![0]!["failed_level"]!);
            Assert.Equal("impact", (string)c["event"]!["code"]!);   // the hard landing the 5 cm drop did not have
        }
    }
}
