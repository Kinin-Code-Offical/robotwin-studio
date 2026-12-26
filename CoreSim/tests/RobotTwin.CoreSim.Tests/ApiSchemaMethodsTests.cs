using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-tam-sema] Every method has a schema read from its signature (api.schema {method}, api.openrpc); a parameter name
    /// a slip away from one of the method's is refused with it, one far from all is answered with a warning; a number out of
    /// its range says the range it must be in.
    /// </summary>
    public class ApiSchemaMethodsTests
    {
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

        [Fact]
        public void EveryMethodHasASchema()
        {
            using var s = new ApiSession();
            var methods = ((JsonObject)Ok(s, "methods")).Select(kv => kv.Key).ToList();
            Assert.True(methods.Count > 100);
            int checkedCount = 0;
            foreach (var m in methods)
            {
                var sc = Ok(s, "api.schema", "{\"method\":\"" + m + "\"}");
                Assert.Equal("object", (string)sc["params"]!["type"]!);
                if ((bool)sc["checked"]!) checkedCount++;
            }

            Assert.True(checkedCount > methods.Count * 0.8, checkedCount + " of " + methods.Count + " methods have a checked signature");
            var run = Ok(s, "api.schema", "{\"method\":\"analysis.run\"}");
            Assert.Equal("number", (string)run["params"]!["properties"]!["seconds"]!["type"]!);
            Assert.Contains("fast", ((JsonArray)run["params"]!["properties"]!["accuracy"]!["enum"]!).Select(x => (string)x!));

            var doc = Ok(s, "api.openrpc");
            Assert.Equal("1.3.2", (string)doc["openrpc"]!);
            Assert.Equal(methods.Count, ((JsonArray)doc["methods"]!).Count);
        }

        /// <summary>
        /// [ariza-api] A help that sends the reader to another method names one there is. (A method's fields are named the same
        /// way; those told so are listed.)
        /// </summary>
        [Fact]
        public void AMethodNamedInAHelpExists()
        {
            using var s = new ApiSession();
            var help = ((JsonObject)Ok(s, "methods")).ToDictionary(kv => kv.Key, kv => (string)kv.Value!);
            var families = help.Keys.Select(m => m.Split('.')[0]).ToHashSet();
            string[] fields = { "actuator.mode", "experiment.json", "object.setting", "object.x", "sensor.field" };
            var wrong = help.SelectMany(kv => Regex.Matches(kv.Value, @"(?<![\w./])([a-z]+)\.[a-z_]+\b").Where(m => families.Contains(m.Groups[1].Value) && !help.ContainsKey(m.Value) && !fields.Contains(m.Value))
                .Select(m => kv.Key + ": " + m.Value)).ToList();
            Assert.Empty(wrong);
        }

        /// <summary>[sema-api] "format=json: json|csv" had "json: json" for its default and no choices; "string|null" did not let a null in.</summary>
        [Fact]
        public void AChoiceHasItsDefaultAmongItsValuesAndANullIsTold()
        {
            using var s = new ApiSession();
            var bom = Ok(s, "api.schema", "{\"method\":\"circuit.bom\"}")["params"]!["properties"]!;
            Assert.Equal("json", (string?)bom["format"]!["default"]);
            Assert.Equal(5, bom["format"]!["enum"]!.AsArray().Count);
            Assert.Equal("[\"string\",\"null\"]", bom["variant"]!["type"]!.ToJsonString());

            var wrong = new System.Collections.Generic.List<string>();
            foreach (string method in ((JsonObject)Ok(s, "methods")).Select(kv => kv.Key))
            {
                if (Ok(s, "api.schema", "{\"method\":\"" + method + "\"}")["params"]?["properties"] is not JsonObject told) continue;
                foreach (var p in told)
                {
                    if (p.Value!["default"] is not JsonValue d) continue;
                    if (d.ToString().Contains(": ") || (p.Value["enum"] is JsonArray of && !of.Any(x => x?.ToString() == d.ToString()))) wrong.Add($"{method} {p.Key} = {d}");
                }
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        [Fact]
        public void ASlipInANameIsRefusedAFarNameWarned()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            var e = Send(s, "sim.step", "{\"durationn\":0.1}")["error"]!["data"]!;
            Assert.Equal("duration", (string)e["suggestions"]![0]!);
            Assert.Equal("durationn", (string)e["received"]!);
            Assert.Equal(0.0, (double)Ok(s, "sim.status")["time"]!);   // refused before it ran
            var w = Ok(s, "sim.status", "{\"my_own_note\":1}");
            Assert.Contains("my_own_note", w["warnings"]![0]!.ToString());
            var u = Send(s, "methodz")["error"]!;
            Assert.Equal(-32601, (int)u["code"]!);
            var r = Send(s, "analysis.run", "{\"seconds\":10000}")["error"]!["data"]!;
            Assert.Equal(600, (double)r["expected"]!["max"]!);
        }

        /// <summary>Every name a method reads is in ApiParamNames.All: a real parameter is never refused as a slip.</summary>
        [Fact]
        public void TheReadNamesAreKnown()
        {
            string? dir = System.AppContext.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "CoreSim", "src", "RobotTwin.CoreSim", "Automation"))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            var read = new Regex("J\\.(?:Str|Num|Int|Bool|Get|Vec|ReqStr|StrList|Strs|ReqNum|Arr|Long|ReqInt|ReqVec|IntList|NumList)\\(\\s*\\w+\\s*,\\s*\"([a-z][a-z0-9_]*)\"");
            var known = (System.Collections.Generic.HashSet<string>)typeof(ApiSession).Assembly.GetType("RobotTwin.CoreSim.Automation.ApiParamNames")!
                .GetField("All")!.GetValue(null)!;
            var missing = Directory.GetFiles(Path.Combine(dir!, "CoreSim", "src", "RobotTwin.CoreSim", "Automation"), "*.cs")
                .SelectMany(f => read.Matches(File.ReadAllText(f)).Cast<Match>().Select(m => m.Groups[1].Value)).Distinct().Where(n => !known.Contains(n)).ToList();
            Assert.True(missing.Count == 0, "read by a method but not in ApiParamNames.All (tools: regenerate): " + string.Join(", ", missing));
        }
    }
}
