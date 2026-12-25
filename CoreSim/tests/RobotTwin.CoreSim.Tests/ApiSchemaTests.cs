using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-sozlesme] The API's schema as published: the file in docs/schema is the code's document, every sensor's reading,
    /// a pose, a step's answer, the events and the actions sim.step takes are valid against it, and a client hears whether
    /// its version still fits.
    /// </summary>
    public class ApiSchemaTests
    {
        private readonly ITestOutputHelper _out;

        public ApiSchemaTests(ITestOutputHelper output) => _out = output;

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

        private static string Published()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string f = Path.Combine(d.FullName, "docs", "schema", "robotwin-api.schema.json");
                if (Directory.Exists(Path.Combine(d.FullName, "docs", "schema")) || File.Exists(f)) return f;
            }

            throw new InvalidOperationException("docs/schema not found above " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ThePublishedFileIsTheCodesDocument()
        {
            string path = Published();
            string text = ApiSchema.Text();
            if (Environment.GetEnvironmentVariable("ROBOTWIN_WRITE_SCHEMA") == "1") File.WriteAllText(path, text);
            Assert.True(File.Exists(path), "docs/schema/robotwin-api.schema.json is missing: run this test with ROBOTWIN_WRITE_SCHEMA=1");
            string published = File.ReadAllText(path).Replace("\r\n", "\n");
            // a changed schema is published on purpose, with its version raised (a field added: minor; taken away or renamed: major)
            Assert.True(published == text, "The schema changed: raise ApiSchema.Version and run this test with ROBOTWIN_WRITE_SCHEMA=1 to publish it");
            Assert.Equal(ApiSchema.Version, (string)JsonNode.Parse(published)!["version"]!);
        }

        [Fact]
        public void EveryReadingOfARunIsValid()
        {
            var schema = ApiSchema.Document();
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0.6,0,0.6],\"name\":\"Kutu\"}]}");
            var types = new Dictionary<string, string>
            {
                ["imu"] = "reading_imu", ["gps"] = "reading_gps", ["odometry"] = "reading_odometry", ["lidar"] = "reading_lidar", ["range"] = "reading_range",
                ["line"] = "reading_line", ["camera"] = "reading_camera", ["depth"] = "reading_camera", ["segmentation"] = "reading_camera",
                ["instance"] = "reading_camera", ["pointcloud"] = "reading_camera", ["contact"] = "reading_contact",
            };
            Assert.Empty(types.Keys.Except(SensorRegistry.Types).ToList());
            foreach (var t in types.Keys)
                Ok(s, "sensor.add", "{\"type\":\"" + t + "\",\"name\":\"s_" + t + "\",\"object\":\"O1\",\"width\":8,\"height\":6,\"samples\":9,\"layers\":2}");
            Ok(s, "sensor.add", "{\"type\":\"imu\",\"name\":\"on_box\",\"object\":\"Kutu\"}");

            var names = ((JsonArray)Ok(s, "sensor.list")).Select(x => (string)x!["name"]!).ToList();
            var observe = string.Join(",", names.Select(n => "\"" + n + "\"").Append("\"pose:O1\""));
            var step = Ok(s, "sim.step", "{\"dt\":0.05,\"steps\":12,\"observe\":[" + observe + "],\"events\":true,"
                + "\"actions\":[{\"drive\":{\"v\":0.2,\"w\":0.1}}]}");
            Valid(schema, "step_result", step);
            foreach (var n in names)
            {
                var reading = step["observation"]![n]!;
                Valid(schema, "sensor_reading", reading, n);
                var type = ((JsonArray)Ok(s, "sensor.list")).First(x => (string)x!["name"]! == n)!["type"]!.ToString();
                if (types.TryGetValue(type, out var def)) Valid(schema, def, reading, n);
                else if (type == "encoder") Valid(schema, "reading_encoder", reading, n);
            }

            Valid(schema, "pose", step["observation"]!["pose:O1"]!);
            var events = (JsonArray)step["events"]!;
            _out.WriteLine(events.Count + " events: " + string.Join(", ", events.Select(e => (string)e!["code"]!).Distinct()));
            Assert.NotEmpty(events);   // the box's landing, at least
            foreach (var e in events) Valid(schema, "event", e!);

            // a vehicle's own sensors
            Ok(s, "world.load", "{\"example\":\"line-follower\",\"firmware\":false}");
            var vehicle = ((JsonArray)Ok(s, "sensor.list")).Select(x => (string)x!["name"]!).ToList();
            Assert.NotEmpty(vehicle);
            var read = Ok(s, "sim.step", "{\"dt\":0.02,\"steps\":2,\"observe\":[" + string.Join(",", vehicle.Select(n => "\"" + n + "\"")) + "]}");
            foreach (var n in vehicle) Valid(schema, "sensor_reading", read["observation"]![n]!, n);
        }

        /// <summary>[arac-lidar] The modules a board reads, each as its own chip measured it: listed, read, and as the schema says.</summary>
        [Fact]
        public void AWorldsSensorModulesReadAsTheSchemaSays()
        {
            var schema = ApiSchema.Document();
            using var s = new ApiSession();
            var seen = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var world in new[] { "sensor-rover", "line-follower" })
            {
                var modules = Example(s, world);
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":40}");
                foreach (var m in modules)
                {
                    string name = (string)m["name"]!, type = (string)m["type"]!;
                    var read = Ok(s, "sensor.read", "{\"name\":\"" + name + "\",\"truth\":true}");
                    Valid(schema, "reading_module", read, name);
                    Assert.True(((JsonObject)read).ContainsKey("truth") && read["truth"] == null, name);
                    Assert.Equal(name, (string)m["object"]! + "." + type);
                    if (type == "gps") Assert.False((bool)read["valid"]!);   // it looks for satellites half a minute
                    else Assert.True((bool)read["valid"]!, name + " " + read.ToJsonString());
                    if (type == "lidar") Valid(schema, "reading_lidar", read, name);
                    if (type == "camera") Valid(schema, "reading_camera", read, name);
                    seen.Add(type);
                    if (type != "lidar" && type != "camera") _out.WriteLine(world + " " + read.ToJsonString());
                }
            }

            Assert.Equal(new[] { "camera", "compass", "gps", "imu", "lidar", "line" }, seen);
        }

        private static List<JsonObject> Example(ApiSession s, string name)
        {
            Ok(s, "world.load", "{\"example\":\"" + name + "\",\"firmware\":false,\"world\":true}");
            return ((JsonArray)Ok(s, "sensor.list")).Select(x => (JsonObject)x!).Where(x => x.ContainsKey("module")).ToList();
        }

        [Fact]
        public void TheActionsItTakesAreTheSchemasAndNoOthers()
        {
            var schema = ApiSchema.Document();
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\",\"firmware\":false}");
            var actuator = ((JsonArray)Ok(s, "actuator.list"))[0]!["id"]?.ToString() ?? ((JsonArray)Ok(s, "actuator.list"))[0]!["name"]!.ToString();
            var accepted = new[]
            {
                "{\"actuator\":\"" + actuator + "\",\"mode\":\"voltage\",\"value\":3}",
                "{\"name\":\"" + actuator + "\",\"mode\":\"release\"}",
                "{\"drive\":{\"v\":0.1,\"w\":0}}",
                "{\"method\":\"drive.stop\"}",
            };
            foreach (var a in accepted)
            {
                Ok(s, "sim.step", "{\"dt\":0.01,\"actions\":[" + a + "]}");
                Valid(schema, "action", JsonNode.Parse(a)!);
            }

            foreach (var bad in new[] { "{\"mode\":\"voltage\",\"value\":3}", "{\"actuator\":\"O2\",\"mode\":\"fly\"}", "{\"method\":\"world.load\"}", "{}" })
            {
                Assert.NotNull(Request(s, "sim.step", "{\"dt\":0.01,\"actions\":[" + bad + "]}")["error"]);
                Assert.False(Check(schema, Ref("action"), JsonNode.Parse(bad), out _), bad + " should not be an action");
            }
        }

        [Fact]
        public void AClientHearsWhetherItsVersionFits()
        {
            using var s = new ApiSession();
            var hello = Ok(s, "hello");
            Assert.Equal(ApiSchema.Version, (string)hello["schema_version"]!);
            var major = ApiSchema.Version.Split('.')[0];
            var same = Ok(s, "hello", "{\"schema_version\":\"" + major + ".0.0\"}");
            Assert.True((bool)same["schema_compatible"]!);
            var other = Ok(s, "hello", "{\"schema_version\":\"" + (int.Parse(major) + 1) + ".0.0\"}");
            Assert.False((bool)other["schema_compatible"]!);
            Assert.Contains("major", (string)other["schema_note"]!);
            Assert.False((bool)Ok(s, "hello", "{\"schema_version\":\"one\"}")["schema_compatible"]!);

            var one = Ok(s, "api.schema", "{\"def\":\"event\"}");
            Assert.Equal("event", (string)one["name"]!);
            Assert.Equal(ApiSchema.Version, (string)one["version"]!);
            Assert.Equal("https://json-schema.org/draft/2020-12/schema", (string)Ok(s, "api.schema")["$schema"]!);
            Assert.Equal("invalid_param", (string)Request(s, "api.schema", "{\"def\":\"nope\"}")["error"]!["data"]!["reason"]!);
        }

        // ------------------------------------------------------------------ the subset of JSON Schema the document uses

        private static JsonObject Ref(string def) => new JsonObject { ["$ref"] = "#/$defs/" + def };

        private void Valid(JsonObject root, string def, JsonNode value, string? what = null)
        {
            bool ok = Check(root, Ref(def), value, out string why);
            Assert.True(ok, (what ?? def) + " is not a valid " + def + ": " + why + "\n" + Trim(value.ToJsonString()));
        }

        private static string Trim(string s) => s.Length > 600 ? s.Substring(0, 600) + " …" : s;

        private static bool Check(JsonObject root, JsonNode? schema, JsonNode? v, out string why)
        {
            why = string.Empty;
            if (schema is not JsonObject sc) return true;
            if (sc["$ref"] is JsonNode r)
            {
                string name = r.ToString().Substring("#/$defs/".Length);
                return Check(root, root["$defs"]![name], v, out why);
            }

            if (sc["const"] is JsonNode c && !JsonNode.DeepEquals(c, v))
            {
                why = "not " + c.ToJsonString();
                return false;
            }

            if (sc["enum"] is JsonArray en && !en.Any(e => JsonNode.DeepEquals(e, v)))
            {
                why = (v?.ToJsonString() ?? "null") + " not one of " + en.ToJsonString();
                return false;
            }

            if (sc["type"] is JsonNode type)
            {
                var allowed = type is JsonArray ta ? ta.Select(x => x!.ToString()).ToList() : new List<string> { type.ToString() };
                if (!allowed.Contains(TypeOf(v)) && !(allowed.Contains("number") && TypeOf(v) == "integer"))
                {
                    why = TypeOf(v) + " where " + string.Join(" or ", allowed) + " belongs";
                    return false;
                }
            }

            if (sc["anyOf"] is JsonArray any)
            {
                var reasons = new List<string>();
                foreach (var option in any)
                {
                    if (Check(root, option, v, out string w)) goto anyDone;
                    reasons.Add(w);
                }

                why = "none of anyOf: " + string.Join(" | ", reasons);
                return false;
            anyDone:;
            }

            if (sc["oneOf"] is JsonArray one)
            {
                int n = one.Count(option => Check(root, option, v, out _));
                if (n != 1)
                {
                    why = n + " of oneOf match";
                    return false;
                }
            }

            if (v is JsonObject o)
            {
                if (sc["required"] is JsonArray req)
                    foreach (var k in req.Select(x => x!.ToString()))
                        if (!o.ContainsKey(k))
                        {
                            why = "'" + k + "' missing";
                            return false;
                        }

                var props = sc["properties"] as JsonObject;
                foreach (var kv in o)
                {
                    var sub = props?[kv.Key] ?? sc["additionalProperties"];
                    if (sub != null && !Check(root, sub, kv.Value, out string w))
                    {
                        why = kv.Key + ": " + w;
                        return false;
                    }
                }
            }

            if (v is JsonArray a)
            {
                if (sc["minItems"] is JsonNode min && a.Count < (int)min || sc["maxItems"] is JsonNode max && a.Count > (int)max)
                {
                    why = a.Count + " items";
                    return false;
                }

                for (int i = 0; i < a.Count; i++)
                    if (!Check(root, sc["items"], a[i], out string w))
                    {
                        why = "[" + i + "]: " + w;
                        return false;
                    }
            }

            return true;
        }

        private static string TypeOf(JsonNode? v) => v switch
        {
            null => "null",
            JsonObject => "object",
            JsonArray => "array",
            JsonValue x when x.TryGetValue(out bool _) => "boolean",
            JsonValue x when x.TryGetValue(out string? _) => "string",
            JsonValue x when x.TryGetValue(out long _) => "integer",
            JsonValue x when x.TryGetValue(out int _) => "integer",
            JsonValue x when x.TryGetValue(out double d) => d == Math.Floor(d) && Math.Abs(d) < 1e15 && x.ToJsonString().IndexOf('.') < 0 && x.ToJsonString().IndexOf('e') < 0 ? "integer" : "number",
            _ => "number",
        };
    }
}
