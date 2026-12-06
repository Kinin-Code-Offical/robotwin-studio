using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [basliksiz-esitlik] world.edit's join makes a hinge or a slider as well as a fixed joint, as the app's joint tool
    /// does: the pendulum's hinge taken off and made again through the API swings as the template does.
    /// </summary>
    public class ApiJoinKindTests
    {
        private readonly ITestOutputHelper _out;

        public ApiJoinKindTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, string args)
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

        private const string Period = "{\"spec\":{\"duration\":2.5,\"repeats\":1,\"firmware\":false,\"metrics\":[{\"name\":\"T\",\"source\":\"O7.x\",\"reduce\":\"period\"}]}}";

        [Fact]
        public void AHingeMadeThroughTheApiSwingsAsTheTemplates()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            double template = (double)Ok(s, "experiment.run", Period)["runs"]![0]!["values"]!["T"]!;

            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"unjoin\",\"joint\":\"J2\"},{\"op\":\"join\",\"a\":\"O6\",\"b\":\"O5\",\"kind\":\"hinge\",\"axis\":[0,2,0],\"anchor\":[0,0,0.408]}]}");
            var hinge = ((JsonArray)Ok(s, "world.describe")["joints"]!).Single(j => (string)j!["kind"]! == "hinge")!;
            Assert.Equal(("O6", "O5"), ((string)hinge["child"]!, (string)hinge["parent"]!));
            Assert.Equal(1, (double)hinge["axis"]![1]!, 9);   // made a unit vector
            Assert.Equal(0.408, (double)hinge["anchor"]![2]!, 9);
            double remade = (double)Ok(s, "experiment.run", Period)["runs"]![0]!["values"]!["T"]!;
            _out.WriteLine($"period: template {template:F4} s, the hinge made again {remade:F4} s");
            Assert.InRange(template, 1.05, 1.16);
            Assert.InRange(remade, template * 0.998, template * 1.002);   // the joint comes last in the list now: the solver's order moves the last digits
        }

        /// <summary>
        /// [basliksiz-uretim] A hinge given neither axis nor point finds them from the parts, as the app's joint tool does: the
        /// pendulum's bar swings about its flat side (y) at the bearing's middle, where the template has its hinge, and swings
        /// with the template's period.
        /// </summary>
        [Fact]
        public void AHingeFindsItsAxisAndPointFromTheParts()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            var template = ((JsonArray)Ok(s, "world.describe")["joints"]!).Single(j => (string)j!["kind"]! == "hinge")!;
            double period = (double)Ok(s, "experiment.run", Period)["runs"]![0]!["values"]!["T"]!;
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"unjoin\",\"joint\":\"J2\"},{\"op\":\"join\",\"a\":\"O6\",\"b\":\"O5\",\"kind\":\"hinge\"}]}");
            var found = ((JsonArray)Ok(s, "world.describe")["joints"]!).Single(j => (string)j!["kind"]! == "hinge")!;
            _out.WriteLine("template " + template.ToJsonString() + " found " + found.ToJsonString());
            Assert.Equal(1, Math.Abs((double)found["axis"]![1]!), 9);   // the bar's flat side
            for (int k = 0; k < 3; k++) Assert.Equal((double)template["anchor"]![k]!, (double)found["anchor"]![k]!, 3);   // the bearing's middle, within 1 mm
            double remade = (double)Ok(s, "experiment.run", Period)["runs"]![0]!["values"]!["T"]!;
            Assert.InRange(remade, period * 0.998, period * 1.002);
        }

        [Fact]
        public void ASliderRunsAlongItsAxisAndWrongJoinsAreRefused()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"unjoin\",\"joint\":\"J2\"},{\"op\":\"join\",\"a\":\"O6\",\"b\":\"O5\",\"kind\":\"slider\",\"axis\":[0,0,1],\"anchor\":[0,0,0.408]}]}");
            Assert.Contains((JsonArray)Ok(s, "world.describe")["joints"]!, j => (string)j!["kind"]! == "slider");

            string Reason(string op) => (string)Send(s, "world.edit", "{\"ops\":[" + op + "]}")["error"]!["data"]!["reason"]!;
            Assert.Equal("invalid_param", Reason("{\"op\":\"join\",\"a\":\"O6\",\"b\":\"O5\",\"kind\":\"hinge\",\"axis\":[0,0,0],\"anchor\":[0,0,0.4]}"));
            Assert.Equal("invalid_param", Reason("{\"op\":\"join\",\"a\":\"O6\",\"b\":\"O5\",\"axis\":[0,1,0]}"));   // a fixed joint has no axis
            Assert.Equal("invalid_param", Reason("{\"op\":\"join\",\"a\":\"O6\",\"b\":\"O5\",\"kind\":\"ball\"}"));
        }
    }
}
