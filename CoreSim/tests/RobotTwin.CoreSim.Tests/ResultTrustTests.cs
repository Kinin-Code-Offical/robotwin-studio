using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-guvenilirlik] Each result says where it comes from, how far it was seen to move and what its method was checked against; a run
    /// that was not compared, went past a model's range or holds what the engine does not compute is not called converged.
    /// </summary>
    public class ResultTrustTests
    {
        private readonly ITestOutputHelper _out;

        public ResultTrustTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private JsonObject Trust(ApiSession s, string result)
        {
            var all = Ok(s, "analysis.trust", "{}");
            var o = all["results"]!.AsArray().Single(x => (string)x!["result"]! == result)!.AsObject();
            var shown = (JsonObject)JsonNode.Parse(o.ToJsonString())!;
            shown["validated"]!.AsObject().Remove("ids");
            _out.WriteLine(shown.ToJsonString());
            return o;
        }

        private static ApiSession World(string ops, string analysis, string environment = "")
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false" + (environment.Length > 0 ? ",\"environment\":{" + environment + "}" : string.Empty) + "}");
            Ok(s, "world.edit", "{\"ops\":[" + ops + "]}");
            Ok(s, "analysis.run", analysis);
            return s;
        }

        private const string Ball = "{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.3],\"material\":\"steel\",\"name\":\"Ball\"}";

        [Fact]
        public void AMotionIsCheckedOnceItsStepIsCompared()
        {
            using (var plain = World(Ball, "{\"seconds\":0.5,\"accuracy\":\"fast\"}"))
            {
                var o = Trust(plain, "motion");
                Assert.Equal("unchecked", (string)o["class"]!);
                Assert.Contains("accuracy: auto", (string)o["enable"]!);
                Assert.Null(o["uncertainty"]);   // not measured: no number
            }

            using var compared = World(Ball, "{\"seconds\":0.5,\"accuracy\":\"auto\"}");
            var m = Trust(compared, "motion");
            Assert.Equal("verified", (string)m["class"]!);
            Assert.InRange((double)m["uncertainty"]!["value"]!, 0, 1);   // mm
            Assert.True((int)m["validated"]!["rows"]! > 50);
            Assert.Contains("bodies", m["method"]!["operators"]!.AsArray().Select(x => (string)x!));
            var known = WorldPhysics.Operators.Select(x => x.Id).ToHashSet();
            foreach (var r in Ok(compared, "analysis.trust", "{}")["results"]!.AsArray())
                Assert.All(r!["method"]!["operators"]!.AsArray(), x => Assert.Contains((string)x!, known));
        }

        [Fact]
        public void ARunPastAModelsRangeSaysWhich()
        {
            // a ball thrown at half the speed of sound: the air is taken as incompressible to a third of it
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[" + Ball.Replace("0,0,0.3", "0,0,5") + "]}");
            Ok(s, "load.add", "{\"target\":\"Ball\",\"kind\":\"velocity\",\"vector\":[170,0,0],\"start\":0,\"duration\":0}");
            Ok(s, "analysis.run", "{\"seconds\":0.2,\"accuracy\":\"auto\"}");
            var events = Ok(s, "analysis.trust", "{\"results\":[\"drag_and_lift\",\"motion\"]}")["results"]!.AsArray();
            foreach (var e in events) _out.WriteLine((string)e!["result"]! + " " + (string)e["class"]! + ": " + (string)e["why"]!);
            Assert.Equal(new[] { "motion", "drag_and_lift" }, events.Select(x => (string)x!["result"]!));
            Assert.Equal("out_of_range", (string)events[1]!["class"]!);
            Assert.Equal("verified", (string)events[0]!["class"]!);   // its own range it did not leave
        }

        [Fact]
        public void TwoLiquidsThatWouldMixAreNotSupported()
        {
            string Glass(double x, string liquid) =>
                "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.04,0.04,0.02],\"position\":[" + x.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",0,0],\"name\":\"" + liquid + "\",\"params\":{\"liquid\":\"" + liquid + "\"}}";
            using var s = World(Glass(0, "water") + "," + Glass(0.05, "ethanol"), "{\"seconds\":0.05,\"accuracy\":\"fast\"}");
            var o = Trust(s, "liquids");
            Assert.Equal("unsupported", (string)o["class"]!);
            Assert.Contains("water and ethanol", (string)o["why"]!);
            using var apart = World(Glass(0, "water") + "," + Glass(0.05, "oil"), "{\"seconds\":0.05,\"accuracy\":\"fast\"}");
            Assert.NotEqual("unsupported", (string)Trust(apart, "liquids")["class"]!);   // [sivi-karismaz] these push each other and stay apart
        }

        [Fact]
        public void TheValidationPageIsCarriedWhole()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "docs", "en", "guide", "12-validation.md"))) root = root.Parent;
            string page = File.ReadAllText(Path.Combine(root!.FullName, "docs", "en", "guide", "12-validation.md"));
            var rows = ValidationTable.Rows;
            Assert.Equal(System.Text.RegularExpressions.Regex.Matches(page, "(?m)^\\| <!--v:").Count, rows.Count);
            Assert.Equal(rows.Count, rows.Select(r => r.Id).Distinct().Count());
            Assert.All(rows, r => Assert.True(r.Quantity.Length > 0 && r.Cells.Count >= 2, r.Id));
            using var s = new ApiSession();
            var ball = Ok(s, "validation.list", "{\"id\":\"heat.ball\"}").AsArray().Single()!;
            _out.WriteLine($"{rows.Count} rows; {ball.ToJsonString()}");
            Assert.Contains("°C", (string)ball["theory"]!);
            Assert.Equal(0, (double)ball["deviation_pct"]!);
            Assert.InRange(Ok(s, "validation.list", "{\"subject\":\"fem\"}").AsArray().Count, 35, 90);
            // every kind of result whose method claims checks has them, and every subject belongs to a kind or to the page's own sections
            foreach (string subject in rows.Select(r => r.Id.Split('.')[0]).Distinct()) Assert.NotEmpty(Ok(s, "validation.list", "{\"subject\":\"" + subject + "\"}").AsArray());
        }
    }
}
