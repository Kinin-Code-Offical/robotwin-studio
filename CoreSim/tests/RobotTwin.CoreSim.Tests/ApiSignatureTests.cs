using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-imza] A method's signature is what a client is told of it: every name its body reads is in it (render.frame's ghost,
    /// crop and section were left out, drawn all the same, and answered as "not used"), the names are the ones read, and the
    /// types and choices are those it takes. A name that says a parameter in another word or unit is refused with it.
    /// </summary>
    public class ApiSignatureTests
    {
        private readonly ITestOutputHelper _out;

        public ApiSignatureTests(ITestOutputHelper output) => _out = output;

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

        private static string Folder()
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "CoreSim", "src", "RobotTwin.CoreSim", "Automation"))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            return Path.Combine(dir!, "CoreSim", "src", "RobotTwin.CoreSim", "Automation");
        }

        [Fact]
        public void TheSignaturesNameWhatTheBodiesRead()
        {
            var source = new Source(string.Join("\n", Directory.GetFiles(Folder(), "*.cs").OrderBy(f => f, StringComparer.Ordinal).Select(File.ReadAllText)));
            using var s = new ApiSession();
            var missing = new List<string>();
            int seen = 0;
            foreach (var (method, help) in ((JsonObject)Ok(s, "methods")).Select(kv => (kv.Key, (string)kv.Value!)))
            {
                var read = source.ReadBy(method);
                seen += read.Count;
                var left = read.Except(ApiSession.SchemaOf(method, help).Params.Select(x => x.Name)).Where(x => x != "token").OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (left.Count > 0) missing.Add(method + ": " + string.Join(", ", left));
            }

            Assert.True(seen > 800, "only " + seen + " names read: the source was not understood");
            Assert.Contains("ghost", source.ReadBy("render.frame"));
            Assert.Contains("base", source.ReadBy("drive.differential"));   // read past the runner's method
            Assert.True(missing.Count == 0, "read by the body, not in the signature:\n" + string.Join("\n", missing));
        }

        /// <summary>
        /// [api-ic-ad] The same inside the objects a method takes: a field its body reads is in the signature, unless the signature leaves
        /// that object open ("…", a map); else the field would be refused as a slip.
        /// </summary>
        [Fact]
        public void TheSignaturesNameTheFieldsOfTheirObjects()
        {
            var source = new Source(string.Join("\n", Directory.GetFiles(Folder(), "*.cs").OrderBy(f => f, StringComparer.Ordinal).Select(File.ReadAllText)));
            using var s = new ApiSession();
            var missing = new List<string>();
            var untold = new List<string>();
            int seen = 0;
            foreach (var (method, help) in ((JsonObject)Ok(s, "methods")).Select(kv => (kv.Key, (string)kv.Value!)))
                foreach (string path in source.FieldsReadBy(method).OrderBy(x => x, StringComparer.Ordinal))
                {
                    var fields = ApiSession.SchemaOf(method, help);
                    var names = path.Split('.');
                    seen++;
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (fields.Params.FirstOrDefault(x => x.Name == names[i]) is not { } param)
                        {
                            if (i > 0) missing.Add(method + ": " + path);   // the parameters themselves: the test above
                            break;
                        }

                        if (i == names.Length - 1) break;
                        if (param.Fields == null)
                        {
                            untold.Add(method + ": " + path);
                            break;
                        }

                        fields = param.Fields;
                    }
                }

            var idle = new List<string>();
            foreach (var (method, help) in ((JsonObject)Ok(s, "methods")).Select(kv => (kv.Key, (string)kv.Value!)))
            {
                var read = source.FieldsReadBy(method);
                void Told(ApiMethodSchema fields, string at)
                {
                    foreach (var x in fields.Params)
                    {
                        if (at.Length > 0 && !read.Contains(at + x.Name)) idle.Add(method + ": " + at + x.Name);
                        if (x.Fields != null) Told(x.Fields, at + x.Name + ".");
                    }
                }

                Told(ApiSession.SchemaOf(method, help), string.Empty);
            }

            _out.WriteLine("told, not seen read:\n" + string.Join("\n", idle));
            _out.WriteLine(seen + " fields read; in objects not told:\n" + string.Join("\n", untold));
            Assert.True(missing.Count == 0, "read by the body, not among the object's fields in the signature:\n" + string.Join("\n", missing));
            Assert.Contains("randomize.sensor_noise", source.FieldsReadBy("world.reset"));
            Assert.Contains("params.target", source.FieldsReadBy("analysis.calibrate"));   // of each object of a list
            Assert.Contains("panel.edges.left", source.FieldsReadBy("part.laminate"));
            Assert.True(seen > 150, "only " + seen + " fields read: the source was not understood");
        }

        /// <summary>
        /// [api-tur] The type each parameter is told with is the one its body reads it as, and none is left without one unless it takes more
        /// than one: half of them had none. A type that comes from the name alone (ApiParamKinds) has to be seen read so; one read as a
        /// node, or handed on whole, is said in the signature.
        /// </summary>
        [Fact]
        public void TheTypesAreWhatTheBodiesRead()
        {
            var source = new Source(string.Join("\n", Directory.GetFiles(Folder(), "*.cs").OrderBy(f => f, StringComparer.Ordinal).Select(File.ReadAllText)));
            using var s = new ApiSession();
            var wrong = new List<string>();
            int seen = 0;
            foreach (var (method, help) in ((JsonObject)Ok(s, "methods")).Select(kv => (kv.Key, (string)kv.Value!)))
            {
                var with = source.ReadWith(method);
                void Check(ApiMethodSchema schema, string at)
                {
                    foreach (var x in schema.Params)
                    {
                        var kinds = with[at + x.Name].Where(r => !r.EndsWith("?", StringComparison.Ordinal) && !r.EndsWith("Has", StringComparison.Ordinal)).Select(KindRead).Distinct().ToList();
                        if (kinds.Any(k => k != null)) seen++;
                        // a whole number told where any number is read: a count, refused with a fraction
                        if (x.Usual ? kinds.Count != 1 || kinds[0] != x.Type : x.Kinds.Count == 0 || kinds.Any(k => k != null && !x.Kinds.Contains(k) && !(k == "number" && x.Kinds.Contains("integer"))))
                            wrong.Add($"{method}: {at}{x.Name} is told {(x.Kinds.Count == 0 ? "nothing" : string.Join(" or ", x.Kinds))}{(x.Usual ? " by its name" : string.Empty)}, read {(kinds.Count == 0 ? "nowhere seen" : string.Join(" and ", kinds.Select(k => k ?? "as a node")))}");
                        if (x.Fields != null) Check(x.Fields, at + x.Name + ".");
                    }
                }

                Check(ApiSession.SchemaOf(method, help), string.Empty);
            }

            Assert.True(wrong.Count == 0, wrong.Count + " told as another kind than they are read:\n" + string.Join("\n", wrong));
            Assert.True(seen > 800, "only " + seen + " readings understood");
        }

        /// <summary>The kind of value a reader of the bodies takes ("J.Num", "Point"), null for one that takes the node as it is.</summary>
        private static string? KindRead(string reader) => reader.Substring(reader.LastIndexOf('.') + 1) switch
        {
            "Num" or "ReqNum" or "Celsius" => "number",
            "Int" or "Count" => "integer",
            "Str" or "ReqStr" or "NetName" or "MaterialOf" or "Stiff" or "Solids" => "string",
            "Bool" => "boolean",
            "StrList" or "Vec" or "Quat" or "Point" or "Points" or "Dir" or "Numbers" or "Three" or "Items" or "Stick" => "array",
            "Options" => "object",
            _ => null
        };

        [Fact]
        public void TheSignaturesNameNothingElse()
        {
            var known = (HashSet<string>)typeof(ApiSession).Assembly.GetType("RobotTwin.CoreSim.Automation.ApiParamNames")!.GetField("All")!.GetValue(null)!;
            using var s = new ApiSession();
            var words = ((JsonObject)Ok(s, "methods")).SelectMany(kv => ApiSession.SchemaOf(kv.Key, (string)kv.Value!).Params.Where(x => !known.Contains(x.Name)).Select(x => kv.Key + ": " + x.Name)).ToList();
            Assert.True(words.Count == 0, "in a signature, read by no method (a word of its text taken for a name?):\n" + string.Join("\n", words));
        }

        /// <summary>[api-ingilizce] What a method says of itself goes out with the English schema (api.openrpc, the MCP server's tools).</summary>
        [Fact]
        public void TheMethodsAreDescribedInEnglish()
        {
            using var s = new ApiSession();
            var left = ((JsonObject)Ok(s, "methods")).Where(kv => Regex.IsMatch((string)kv.Value!, "[çğıöşüÇĞİÖŞÜ]|\\b(ve|nesneler|yoksa|hepsi|iken|derleyici|ya da|bir|olarak|için|ile|hep|yalnız|taslak|okuma)\\b")).Select(kv => kv.Key).ToList();
            Assert.True(left.Count == 0, "described in Turkish: " + string.Join(", ", left));
        }

        [Fact]
        public void TheTypesAndChoicesAreWhatItTakes()
        {
            using var s = new ApiSession();
            JsonObject P(string method, string name) => (JsonObject)Ok(s, "api.schema", "{\"method\":\"" + method + "\"}")["params"]!["properties"]![name]!;
            string Choices(string method, string name) => P(method, name)["enum"]!.ToJsonString();

            Assert.Equal("integer", (string)P("render.frame", "height")["type"]!);   // "height=240 (≤ 4096)" was a string
            Assert.Equal(240, (double)P("render.frame", "height")["default"]!);
            Assert.Equal("[1,4,16]", Choices("render.frame", "samples"));   // had no 1, and the others as strings
            Assert.Equal("[\"flat\",\"real\"]", Choices("render.frame", "style"));
            Assert.Contains("center_of_lift", Choices("analysis.frame", "overlay"));   // named 4 of its 17 as all
            Assert.Null(P("render.frame", "camera")["enum"]);   // "camera?: name" is any name
            Assert.Equal("[\"boolean\",\"array\"]", P("analysis.run", "stress")["type"]!.ToJsonString());   // a bool, or a list of ids
            Assert.Equal("[\"number\",\"string\"]", P("model.feature", "depth")["type"]!.ToJsonString());   // a formula of the model's too
            Assert.Equal("integer", (string)P("render.frame", "width")["type"]!);
            Assert.Equal("boolean", (string)P("switch.set", "closed")["type"]!);   // half of the parameters told none
            Assert.Equal("[\"auto\",\"fast\",\"standard\",\"fine\",\"reference\"]", Choices("analysis.run", "accuracy"));
            Assert.Equal("standard", (string)P("analysis.run", "accuracy")["default"]!);
            Assert.Equal("[\"data\",\"flash\",\"eeprom\"]", Choices("firmware.memory", "space"));
            Assert.Null(P("circuit.part", "ref")["enum"]);   // "O3" is an example

            var crack = Ok(s, "api.schema", "{\"method\":\"part.crack\"}")["params"]!;
            Assert.Equal("[\"loads\"]", crack["properties"]!["force"]!["x-instead-of"]!.ToJsonString());   // "load & force | loads"
            Assert.Equal("[\"crack\"]", crack["required"]!.ToJsonString());
            Assert.DoesNotContain("accuracy", (Ok(s, "api.schema", "{\"method\":\"analysis.run\"}")["params"]!["required"] as JsonArray ?? new JsonArray()).Select(x => (string)x!));
        }

        [Theory]
        [InlineData("sim.step", "{\"seconds\":1}", "duration")]
        [InlineData("sim.step", "{\"n\":50}", "steps")]
        [InlineData("sim.run_until", "{\"until\":{\"expr\":\"t > 5\"},\"seconds\":0.2}", "timeout_s")]
        [InlineData("sim.run_until", "{\"until\":{\"expr\":\"t > 5\"},\"timeout_ms\":200}", "timeout_s")]
        [InlineData("analysis.run", "{\"duration\":0.3}", "seconds")]
        [InlineData("contacts.list", "{\"id\":\"O1\"}", "object")]
        [InlineData("contacts.list", "{\"objects\":[\"O1\"]}", "object")]
        public void AnotherWordForAParameterIsRefusedWithIt(string method, string args, string meant)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            var e = Send(s, method, args)["error"]!["data"]!;
            Assert.Equal("invalid_param", (string)e["reason"]!);
            Assert.Equal(meant, (string)e["suggestions"]![0]!);
            Assert.False((bool)e["world_modified"]!);
            Assert.Equal(0.0, (double)Ok(s, "sim.status")["time"]!);
        }

        [Fact]
        public void ANameBesideTheOneItMeansIsOnlyWarned()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            var w = Ok(s, "sim.step", "{\"duration\":0.05,\"seconds\":0.05}");
            Assert.Contains("'seconds' is not a parameter of sim.step", (string)w["warnings"]![0]!);
            Assert.Equal(0.05, (double)w["time"]!, 6);
            // a list's answer has no place for a warning
            var e = Send(s, "contacts.list", "{\"my_own_note\":1}")["error"]!["data"]!;
            Assert.Equal("my_own_note", (string)e["param"]!);
            Assert.Equal("my_own_note", (string)Send(s, "analysis.query", "{\"channel\":\"body/O1/pz\",\"op\":\"max\",\"my_own_note\":1}")["error"]!["data"]!["param"]!);   // a list when channels are asked
            Assert.Equal("my_own_note", (string)Send(s, "circuit.voltage", "{\"node\":\"GND\",\"my_own_note\":1}")["error"]!["data"]!["param"]!);   // a number
        }

        [Fact]
        public void AStepsActionTakesItsMethodsFieldsOnly()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\",\"firmware\":false}");
            var e = Send(s, "sim.step", "{\"dt\":0.01,\"actions\":[{\"drive\":{\"v\":0.2,\"omega\":1}}]}")["error"]!;
            Assert.Contains("'omega'", (string)e["message"]!);
            Assert.Contains("v, w", (string)e["message"]!);
            Assert.Equal(0.0, (double)Ok(s, "sim.status")["time"]!);
            Ok(s, "sim.step", "{\"dt\":0.01,\"actions\":[{\"drive\":{\"v\":0.2,\"w\":1,\"mode\":\"speed\"}}]}");
            // the call a restore makes again is made as it was
            Ok(s, "sim.snapshot", "{\"name\":\"a\"}");
            Ok(s, "sim.step", "{\"dt\":0.01}");
            Assert.Equal(0.01, (double)Ok(s, "sim.restore", "{\"id\":\"a\"}")["time"]!, 6);
        }

        [Theory]
        [InlineData("experiment.run", "{\"seconds\":1}", "seconds", "duration")]
        [InlineData("experiment.run", "{\"duration\":0.1,\"repeat\":1}", "repeat", "repeats")]
        [InlineData("experiment.estimate", "{\"duration\":0.1,\"factors\":[{\"taget\":\"env.wind\"}]}", "taget", "target")]
        [InlineData("experiment.optimize", "{\"sampleinterval\":0.1}", "sampleinterval", "sample_interval")]
        [InlineData("experiment.optimize", "{\"objective\":{\"metrik\":\"h\"}}", "metrik", "metric")]
        public void AnExperimentsSpecTakesItsFieldsOnly(string method, string spec, string sent, string meant)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            var e = Send(s, method, "{\"spec\":" + spec + "}")["error"]!;
            Assert.Equal(sent, (string)e["data"]!["param"]!);
            Assert.Equal(meant, (string)e["data"]!["suggestions"]![0]!);
        }

        /// <summary>[api-ic-ad] A field inside an object is checked as a parameter is: it was left out, and nothing said so.</summary>
        [Theory]
        [InlineData("world.reset", "{\"randomize\":{\"masss\":0.5}}", "randomize.masss", "mass")]
        [InlineData("world.reset", "{\"randomize\":{\"yaw\":5}}", "randomize.yaw", "yaw_deg")]
        [InlineData("experiment.start", "{\"spec\":{\"duration\":0.1},\"budget\":{\"second\":1}}", "budget.second", "seconds")]
        [InlineData("sim.run_until", "{\"until\":{\"exprs\":\"t > 5\"},\"timeout_s\":0.1}", "until.exprs", "expr")]
        [InlineData("sim.run_until", "{\"until\":{\"event\":{\"cod\":\"world.contact\"}},\"timeout_s\":0.1}", "until.event.cod", "code")]
        [InlineData("experiment.gpu_batch", "{\"boxes\":[{\"size\":[1,1,1],\"position\":[0,0,1],\"mass_kg\":2}],\"seconds\":0.1}", "boxes[0].mass_kg", "mass")]
        [InlineData("render.queue", "{\"jobs\":[{\"path\":\"a.png\",\"eye\":[1,1,1],\"fov\":40}]}", "fov", "fov_deg")]
        public void AFieldInsideAnObjectIsCheckedToo(string method, string args, string sent, string meant)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            var e = Send(s, method, args)["error"]!["data"]!;
            Assert.Equal("invalid_param", (string)e["reason"]!);
            Assert.Equal(sent, (string)e["param"]!);
            Assert.Equal(meant, (string)e["suggestions"]![0]!);
            Assert.False((bool)e["world_modified"]!);
        }

        /// <summary>
        /// [api-deger-turu] A value of another kind than the signature tells is refused by every method, read in this call or not:
        /// thirty of them answered as if it had not been given.
        /// </summary>
        [Fact]
        public void AValueOfAnotherKindIsRefusedByEveryMethod()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            var taken = new List<string>();
            int tried = 0;
            foreach (var (method, help) in ((JsonObject)Ok(s, "methods")).Select(kv => (kv.Key, (string)kv.Value!)))
                foreach (var x in ApiSession.SchemaOf(method, help).Params)
                {
                    string? other = x.Type switch { "number" or "integer" or "boolean" => "\"zzz\"", "object" or "array" => "5", "string" => "{\"a\":1}", _ => null };
                    if (other == null) continue;
                    tried++;
                    var e = Send(s, method, "{\"" + x.Name + "\":" + other + "}")["error"]?["data"];
                    if ((string?)e?["param"] != x.Name || (string?)e["expected"]?["type"] != x.Type) taken.Add(method + "." + x.Name);
                }

            Assert.True(tried > 400, "only " + tried + " tried");
            Assert.True(taken.Count == 0, "taken, or refused for something else: " + string.Join(", ", taken));
            Assert.Equal(0.0, (double)Ok(s, "sim.status")["time"]!);
            // inside an object too; a list may be one name
            Assert.Equal("randomize.mass", (string)Send(s, "world.reset", "{\"randomize\":{\"mass\":\"0.1\"}}")["error"]!["data"]!["param"]!);
            Ok(s, "world.reset", "{\"observe\":\"pose:O1\"}");
        }

        [Fact]
        public void SeveralSensorsAreReadWithTheirTruthToo()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            foreach (string name in new[] { "a", "b" }) Ok(s, "sensor.add", "{\"name\":\"" + name + "\",\"type\":\"imu\",\"object\":\"O1\"}");
            Ok(s, "sim.step", "{\"duration\":0.05}");
            foreach (string which in new[] { "\"names\":[\"a\",\"b\",\"status\"],", string.Empty })
            {
                var both = Ok(s, "sensor.read", "{" + which + "\"truth\":true}");
                Assert.Equal((double)both["a"]!["time"]!, (double)both["a"]!["truth"]!["time"]!);
                Assert.NotNull(both["b"]!["truth"]);
            }

            Assert.Null(Ok(s, "sensor.read", "{\"names\":[\"a\"]}")["a"]!["truth"]);
        }

        [Fact]
        public void AFilmsCamerasAndAnExportsFilmTakeAFilmsParametersOnly()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            Ok(s, "analysis.run", "{\"seconds\":0.1}");
            string At(string name) => Path.Combine(Path.GetTempPath(), "rw-ic-ad-" + Guid.NewGuid().ToString("N") + name).Replace('\\', '/');
            var e = Send(s, "analysis.video", "{\"path\":\"" + At(".gif") + "\",\"cameras\":[{\"name\":\"a\",\"fov\":40}]}")["error"]!["data"]!;
            Assert.Equal("fov_deg", (string)e["suggestions"]![0]!);
            e = Send(s, "analysis.export", "{\"path\":\"" + At(".json") + "\",\"video\":{\"around\":{\"time\":0.05,\"before\":0.1}}}")["error"]!["data"]!;
            Assert.Equal("video.around.before", (string)e["param"]!);
            Assert.Equal("before_s", (string)e["suggestions"]![0]!);
        }

        [Fact]
        public void TheSchemaTellsTheFieldsOfItsObjects()
        {
            using var s = new ApiSession();
            JsonObject P(string method, string name) => (JsonObject)Ok(s, "api.schema", "{\"method\":\"" + method + "\"}")["params"]!["properties"]![name]!;
            var randomize = P("world.reset", "randomize");
            Assert.Equal("object", (string)randomize["type"]!);
            Assert.False((bool)randomize["additionalProperties"]!);
            Assert.Equal(0.02, (double)randomize["properties"]!["position"]!["default"]!);
            Assert.Equal("[\"heat\",\"viridis\",\"inferno\",\"coolwarm\",\"grey\"]", P("analysis.frame", "scale")["properties"]!["palette"]!["enum"]!.ToJsonString());
            var load = P("part.stress", "loads")["items"]!["properties"]!;   // the kinds of its three shapes together
            Assert.Equal(new[] { "force", "pressure", "torque", "remote", "point", "bearing", "acceleration", "spin", "bolt", "world" }, ((JsonArray)load["kind"]!["enum"]!).Select(x => (string)x!));
            Assert.NotNull(load["preload"]);
            // a map's keys are the caller's, and an open end stays open
            Assert.Null(P("model.sketch", "set")["additionalProperties"]);
            Assert.Null(P("render.queue", "jobs")["items"]);
        }

        /// <summary>[sensor-ad] The settings sensor.add tells of each type are the ones its class reads.</summary>
        [Fact]
        public void ASensorsSettingsAreTheOnesItReads()
        {
            string text = string.Join("\n", Directory.GetFiles(Folder(), "*.cs").Select(File.ReadAllText)).Replace("\r", "");
            using var s = new ApiSession();
            string help = (string)Ok(s, "methods")["sensor.add"]!;
            var told = Regex.Matches(help, @"(?<=— |; )(\w+): ([\w, ]+)").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Split(',').Select(x => x.Trim()).OrderBy(x => x, StringComparer.Ordinal).ToList());
            var types = Regex.Matches(text, @"\[""(\w+)""\] = \(r, s\) => new (\w+)\(").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
            Assert.Equal(((JsonArray)Ok(s, "sensor.types")).Select(x => (string)x!).OrderBy(x => x, StringComparer.Ordinal), types.Keys.OrderBy(x => x, StringComparer.Ordinal));
            foreach (var (type, name) in types)
            {
                int from = text.IndexOf(" class " + name + " ", StringComparison.Ordinal), to = text.IndexOf("\n    }\n", from, StringComparison.Ordinal);
                var read = Regex.Matches(text.Substring(from, to - from), @"Spec(?:\.Num\(|\.Params, )""(\w+)""").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (name == "RayCamera" && type != "camera") read.Remove("exposure_ms");   // one class draws them all: only a colour picture blurs,
                if (name == "RayCamera" && type is not ("camera" or "depth")) read.Remove("noise");   // and a mask has no grain
                Assert.True(read.Count > 0 && read.SequenceEqual(told[type]), type + " reads " + string.Join(", ", read) + "; told " + string.Join(", ", told[type]));
            }
        }

        [Theory]
        [InlineData("range", "max_range", "2", "range_max")]
        [InlineData("range", "range_max_m", "2", "range_max")]
        [InlineData("imu", "gyro_nois", "0.1", "gyro_noise")]
        [InlineData("camera", "fov", "60", "fov_deg")]
        public void ASensorsSettingUnderAnotherNameIsRefusedWithIt(string type, string sent, string value, string meant)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            foreach (string args in new[] { "\"" + sent + "\":" + value, "\"params\":{\"" + sent + "\":" + value + "}" })
            {
                var e = Send(s, "sensor.add", "{\"name\":\"x\",\"type\":\"" + type + "\"," + args + "}")["error"]!["data"]!;
                Assert.Equal("invalid_param", (string)e["reason"]!);
                Assert.Equal(meant, (string)e["suggestions"]![0]!);
            }

            Assert.DoesNotContain(((JsonArray)Ok(s, "sensor.list")).Select(x => (string)x!["name"]!), x => x == "x");
            // another type's setting is told, not refused; its own says nothing
            Assert.Contains("'netd_k' is not a setting of " + type, (string)Ok(s, "sensor.add", "{\"name\":\"x\",\"type\":\"" + type + "\",\"netd_k\":9}")["warnings"]![0]!);
            Assert.Null(Ok(s, "sensor.add", "{\"name\":\"x\",\"type\":\"" + type + "\",\"" + meant + "\":" + value + ",\"rate_hz\":10}")["warnings"]);
        }

        /// <summary>The API's source, read as far as its methods and the names they take from their parameters.</summary>
        private sealed class Source
        {
            private readonly string _text;

            /// <summary>The text with its strings, characters and comments blanked: brackets and commas are the code's.</summary>
            private readonly string _code;

            private readonly Dictionary<string, List<(int Argument, string Name, int From, int To)>> _taking = new Dictionary<string, List<(int, string, int, int)>>(StringComparer.Ordinal);
            private readonly Dictionary<string, HashSet<string>> _read = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            /// <summary>[api-tur] By method, a name's path and what it is read with ("J.Num", "" for a node): the kind it takes.</summary>
            private readonly Dictionary<string, HashSet<(string Path, string With)>> _with = new Dictionary<string, HashSet<(string, string)>>(StringComparer.Ordinal);

            private HashSet<(string Path, string With)> _now = new HashSet<(string, string)>();

            public Source(string text)
            {
                _text = text;
                _code = Blank(text);
                // the methods given a JsonObject: which argument it is, what it is called, and the body
                foreach (Match m in Regex.Matches(_code, @"\b(?:private|internal|public|protected)[\w\s<>\[\]?,.()]*?\s(\w+)\(([^()]*\bJson(?:Object|Array|Node)\??\s+\w+[^()]*)\)\s*(\{|=>)"))
                {
                    int from = m.Groups[3].Index, k = 0;
                    foreach (string a in m.Groups[2].Value.Split(','))
                    {
                        if (Regex.Match(a, @"\bJson(?:Object|Array|Node)\??\s+(\w+)") is { Success: true } p)
                        {
                            if (!_taking.TryGetValue(m.Groups[1].Value, out var list)) _taking[m.Groups[1].Value] = list = new List<(int, string, int, int)>();
                            list.Add((k, p.Groups[1].Value, from, End(from)));
                        }

                        k++;
                    }
                }

                foreach (Match m in Regex.Matches(_code, @"\bAdd\(\s*("")"))
                {
                    var name = Regex.Match(_text.Substring(m.Groups[1].Index, Math.Min(80, _text.Length - m.Groups[1].Index)), "^\"([a-z_]+(?:\\.[a-z_0-9]+)*)\"\\s*,");
                    if (!name.Success) continue;
                    var args = Arguments(m.Index + "Add(".Length);
                    var (from, to) = args[args.Count - 1];
                    string code = _code.Substring(from, to - from);
                    var names = new HashSet<string>(StringComparer.Ordinal);
                    _now = new HashSet<(string, string)>();
                    if (Regex.Match(code, @"^\s*(\w+)\s*=>") is { Success: true } lambda) Read(from + lambda.Length, to, lambda.Groups[1].Value, names, new HashSet<string>());
                    else if (_taking.TryGetValue(code.Trim(), out var bodies))
                        foreach (var b in bodies) Read(b.From, b.To, b.Name, names, new HashSet<string> { code.Trim() + b.Argument });
                    _read[name.Groups[1].Value] = names;
                    _with[name.Groups[1].Value] = _now;
                }
            }

            /// <summary>The parameters a method's body reads.</summary>
            public IReadOnlyCollection<string> ReadBy(string method) => Of(method).Where(x => !x.Contains('.')).ToList();

            /// <summary>The fields it reads inside them, as paths ("randomize.mass"; of a list's objects the same way).</summary>
            public IReadOnlyCollection<string> FieldsReadBy(string method) => Of(method).Where(x => x.Contains('.')).ToList();

            /// <summary>What each name is read with, by its path.</summary>
            public ILookup<string, string> ReadWith(string method) => _with[method].ToLookup(x => x.Path, x => x.With);

            private HashSet<string> Of(string method) => _read.TryGetValue(method, out var names) ? names : throw new KeyNotFoundException("no Add(\"" + method + "\", …) in the source");

            /// <summary>
            /// The names read from p in a stretch of code, under <paramref name="path"/> ("" for the parameters themselves), and those read
            /// from what p holds: a field given to another method, or a variable that stands for a field, a list, or one of its objects.
            /// </summary>
            private void Read(int from, int to, string p, HashSet<string> names, HashSet<string> been, string path = "")
            {
                string text = _text.Substring(from, to - from), code = _code.Substring(from, to - from);
                foreach (Match m in Regex.Matches(text, @"\(\s*" + p + @"!?\s*,\s*""(\w+)""|\b" + p + @"[!?]?\s*\[\s*""(\w+)""\s*\]|\b" + p + @"[!?]?\.(?:TryGetPropertyValue|ContainsKey)\(\s*""(\w+)"""))
                {
                    string name = m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
                    if (code[m.Index] == text[m.Index] && !("." + path).EndsWith("." + name + ".", StringComparison.Ordinal))
                    {
                        names.Add(path + name);   // "loads" beside a load is a message's word
                        _now.Add((path + name, Regex.Match(text.Substring(Math.Max(0, m.Index - 40), Math.Min(40, m.Index)), @"[\w.]+$").Value + (m.Value[0] == '(' ? string.Empty : "[]")
                            + (Regex.IsMatch(text.Substring(m.Index + m.Length), @"^\s*\)?\s*(?:[=!]=\s*null\b|is\s+(?:not\s+)?(?:null\b|\{\s*\}\s*[)&|]))") ? "?" : string.Empty)));   // only whether it is given
                    }
                }

                // foreach (string key in new[] { "eye", "target" }) … J.Get(p, key)
                foreach (Match m in Regex.Matches(text, @"\bforeach\s*\((?:string|var)\s+(?<k>\w+)\s+in\s+new\[\]\s*\{(?:\s*""(?<x>\w+)""\s*,?)+\s*\}\s*\)", RegexOptions.ExplicitCapture))
                {
                    int start = from + m.Index + m.Length;
                    if (code[m.Index] == text[m.Index] && Regex.IsMatch(_code.Substring(start, Math.Max(0, Statement(start) - start)), @"\(\s*" + p + @"!?\s*,\s*" + m.Groups["k"].Value + @"\b|\b" + p + @"!?\[\s*" + m.Groups["k"].Value + @"\s*\]"))
                        foreach (Capture x in m.Groups["x"].Captures) names.Add(path + x.Value);
                }

                // Items(p, "loads").Select(x => LoadOf(x.Item, …))
                foreach (Match m in Regex.Matches(text, @"\bItems\(\s*" + p + @"\s*,\s*""(\w+)""\s*\)\.Select\(\s*(\w+)\s*=>"))
                    Read(from + m.Index + m.Length, Statement(from + m.Index + m.Length), m.Groups[2].Value + ".Item", names, been, path + m.Groups[1].Value + ".");

                // what p holds, by the expression it is read with: p itself (a node, a list's object), or one of its fields
                string field = @"(?:(?:J\.Get|Options)\(\s*" + p + @"!?\s*,\s*""(?<x>\w+)""(?:\s*,\s*""(?<told>\w+)"")*\s*\)|\b" + p + @"[!?]?\[\s*""(?<x>\w+)""\s*\])", itself = @"\b" + p + @"(?:!?\[\s*\w+\s*\])?";
                string held = @"\(?(?:\(Json\w+\??\))?(?:" + field + "|" + itself + ")";
                foreach (Match m in Regex.Matches(text, held + @"\s+is\s+(?:not\s+)?(?:Json(?:Object|Array|Node)(?:\s*\{[^{}]*\})?|\{\s*\})\s+(?<v>\w+)"
                                                        + @"|\b(?:var|Json(?:Object|Array|Node)\??)\s+(?<v>\w+)\s*=\s*" + held + @"(?=\s*(?:;|!|\?\?|as\b|\)))"
                                                        + @"|\bforeach\s*\((?:var|JsonNode\??)\s+(?<v>\w+)\s+in\s+" + held + @"(?<each>)(?:!?\.OfType<JsonObject>\(\))?\s*\)"
                                                        + @"|\bforeach\s*\(var\s+\((?<v>\w+),\s*\w+\)\s+in\s+Items\(\s*" + p + @"\s*,\s*""(?<x>\w+)""\s*\)\s*\)(?<each>)", RegexOptions.ExplicitCapture))
                {
                    if (code[m.Index] != text[m.Index]) continue;
                    string v = m.Groups["v"].Value, inside = m.Groups["x"].Success ? path + m.Groups["x"].Value + "." : path;
                    foreach (Capture told in m.Groups["told"].Captures) names.Add(inside + told.Value);   // Options(p, "fem", its fields…)
                    if (v == p) continue;
                    int start = from + m.Index + m.Length;
                    Read(start, m.Groups["each"].Success ? Statement(start) : Block(start), v, names, been, inside);
                }

                // switch (J.Get(p, "fluid")) { … case JsonObject o: … }
                foreach (Match m in Regex.Matches(text, @"\bswitch\s*\(" + field + @"\)\s*\{", RegexOptions.ExplicitCapture))
                {
                    int start = from + m.Index + m.Length, end = Block(start);
                    foreach (Match one in Regex.Matches(_code.Substring(start, end - start), @"\bcase\s+Json\w+\s+(\w+)"))
                        Read(start + one.Index + one.Length, end, one.Groups[1].Value, names, been, path + m.Groups["x"].Value + ".");
                }

                foreach (Match m in Regex.Matches(code, @"\b(\w+)\("))
                {
                    if (!_taking.TryGetValue(m.Groups[1].Value, out var bodies)) continue;
                    var args = Arguments(from + m.Index + m.Length);
                    // every body of the name: a runner's method has one a runner
                    foreach (var same in bodies.Where(b => b.Argument < args.Count).GroupBy(b => b.Argument))
                    {
                        var (a, z) = args[same.Key];
                        string given = _text.Substring(a, z - a).Split(new[] { "??", " as " }, StringSplitOptions.None)[0].Trim().TrimEnd('!');
                        string? inside = given == p ? path : Regex.Match(given, "^" + field + "$") is { Success: true } f ? path + f.Groups["x"].Value + "." : null;
                        if (inside == null || !been.Add(m.Groups[1].Value + same.Key + " " + inside)) continue;
                        foreach (var b in same) Read(b.From, b.To, b.Name, names, been, inside);
                    }
                }
            }

            /// <summary>The end of the block a place stands in: how far a variable declared there is known.</summary>
            private int Block(int from)
            {
                int depth = 0;
                for (int i = from; i < _code.Length; i++)
                    if (_code[i] == '{') depth++;
                    else if (_code[i] == '}' && --depth < 0) return i;
                return _code.Length;
            }

            /// <summary>The end of the statement that begins here: a loop's body.</summary>
            private int Statement(int from)
            {
                int depth = 0;
                for (int i = from; i < _code.Length; i++)
                {
                    char c = _code[i];
                    if (c is '(' or '[' or '{') depth++;
                    else if (c is ')' or ']' or '}') depth--;
                    if (depth < 0 || depth == 0 && c is ';' or '}') return i;
                }

                return _code.Length;
            }

            /// <summary>A call's arguments, from just past its bracket.</summary>
            private List<(int From, int To)> Arguments(int from)
            {
                var list = new List<(int, int)>();
                int depth = 0, start = from;
                for (int i = from; i < _code.Length; i++)
                {
                    char c = _code[i];
                    if (c is '(' or '[' or '{') depth++;
                    else if (c is ')' or ']' or '}')
                    {
                        if (depth-- > 0) continue;
                        list.Add((start, i));
                        break;
                    }
                    else if (c == ',' && depth == 0)
                    {
                        list.Add((start, i));
                        start = i + 1;
                    }
                }

                return list;
            }

            /// <summary>Where a body ends: its closing brace, or the semicolon of a "=>" one.</summary>
            private int End(int from)
            {
                int depth = 0;
                for (int i = from; i < _code.Length; i++)
                {
                    char c = _code[i];
                    if (c is '(' or '[' or '{') depth++;
                    else if (c is ')' or ']' or '}') depth--;
                    if (depth == 0 && (c == ';' || c == '}' && _code[from] == '{')) return i + 1;
                }

                return _code.Length;
            }

            private static string Blank(string s)
            {
                var o = s.ToCharArray();
                int i = 0;
                void Wipe(int from, int to)
                {
                    for (int k = from; k < to && k < o.Length; k++)
                        if (o[k] != '\n') o[k] = ' ';
                }

                while (i < s.Length)
                {
                    int j = i + 1;
                    if (s[i] == '/' && j < s.Length && s[j] == '/')
                    {
                        while (j < s.Length && s[j] != '\n') j++;
                        Wipe(i, j);
                    }
                    else if (s[i] == '/' && j < s.Length && s[j] == '*')
                    {
                        j = s.IndexOf("*/", j, StringComparison.Ordinal) + 2;
                        Wipe(i, j);
                    }
                    else if (s[i] == '"' || s[i] == '\'')
                    {
                        bool verbatim = s[i] == '"' && i > 0 && (s[i - 1] == '@' || i > 1 && s[i - 1] == '$' && s[i - 2] == '@');
                        while (j < s.Length)
                        {
                            if (!verbatim && s[j] == '\\') j++;
                            else if (s[j] == s[i])
                            {
                                if (!verbatim || j + 1 >= s.Length || s[j + 1] != '"') break;
                                j++;
                            }

                            j++;
                        }

                        Wipe(i + 1, j);   // its quotes stay
                        j++;
                    }

                    i = j;
                }

                return new string(o);
            }
        }
    }
}
