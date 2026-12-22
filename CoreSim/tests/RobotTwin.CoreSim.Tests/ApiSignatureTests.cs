using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-imza] A method's signature is what a client is told of it: every name its body reads is in it (render.frame's ghost,
    /// crop and section were left out, drawn all the same, and answered as "not used"), the names are the ones read, and the
    /// types and choices are those it takes. A name that says a parameter in another word or unit is refused with it.
    /// </summary>
    public class ApiSignatureTests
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

        [Fact]
        public void TheSignaturesNameNothingElse()
        {
            var known = (HashSet<string>)typeof(ApiSession).Assembly.GetType("RobotTwin.CoreSim.Automation.ApiParamNames")!.GetField("All")!.GetValue(null)!;
            using var s = new ApiSession();
            var words = ((JsonObject)Ok(s, "methods")).SelectMany(kv => ApiSession.SchemaOf(kv.Key, (string)kv.Value!).Params.Where(x => !known.Contains(x.Name)).Select(x => kv.Key + ": " + x.Name)).ToList();
            Assert.True(words.Count == 0, "in a signature, read by no method (a word of its text taken for a name?):\n" + string.Join("\n", words));
        }

        [Fact]
        public void TheTypesAndChoicesAreWhatItTakes()
        {
            using var s = new ApiSession();
            JsonObject P(string method, string name) => (JsonObject)Ok(s, "api.schema", "{\"method\":\"" + method + "\"}")["params"]!["properties"]![name]!;
            string Choices(string method, string name) => P(method, name)["enum"]!.ToJsonString();

            Assert.Equal("number", (string)P("render.frame", "height")["type"]!);   // "height=240 (≤ 4096)" was a string
            Assert.Equal(240, (double)P("render.frame", "height")["default"]!);
            Assert.Equal("[1,4,16]", Choices("render.frame", "samples"));   // had no 1, and the others as strings
            Assert.Equal("[\"flat\",\"real\"]", Choices("render.frame", "style"));
            Assert.Contains("center_of_lift", Choices("analysis.frame", "overlay"));   // named 4 of its 17 as all
            Assert.Null(P("render.frame", "camera")["enum"]);   // "camera?: name" is any name
            Assert.Null(P("analysis.run", "stress")["type"]);   // a bool, or a list of ids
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
            Assert.Contains("'samples' is not a setting of " + type, (string)Ok(s, "sensor.add", "{\"name\":\"x\",\"type\":\"" + type + "\",\"samples\":9}")["warnings"]![0]!);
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

            public Source(string text)
            {
                _text = text;
                _code = Blank(text);
                // the methods given a JsonObject: which argument it is, what it is called, and the body
                foreach (Match m in Regex.Matches(_code, @"\b(?:private|internal|public|protected)[\w\s<>\[\]?,.()]*?\s(\w+)\(([^()]*\bJsonObject\??\s+\w+[^()]*)\)\s*(\{|=>)"))
                {
                    int from = m.Groups[3].Index, k = 0;
                    foreach (string a in m.Groups[2].Value.Split(','))
                    {
                        if (Regex.Match(a, @"\bJsonObject\??\s+(\w+)") is { Success: true } p)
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
                    if (Regex.Match(code, @"^\s*(\w+)\s*=>") is { Success: true } lambda) Read(from + lambda.Length, to, lambda.Groups[1].Value, names, new HashSet<string>());
                    else if (_taking.TryGetValue(code.Trim(), out var bodies))
                        foreach (var b in bodies) Read(b.From, b.To, b.Name, names, new HashSet<string> { code.Trim() + b.Argument });
                    _read[name.Groups[1].Value] = names;
                }
            }

            public IReadOnlyCollection<string> ReadBy(string method) => _read.TryGetValue(method, out var names) ? names : throw new KeyNotFoundException("no Add(\"" + method + "\", …) in the source");

            private void Read(int from, int to, string p, HashSet<string> names, HashSet<string> been)
            {
                string text = _text.Substring(from, to - from), code = _code.Substring(from, to - from);
                foreach (Match m in Regex.Matches(text, @"\(\s*" + p + @"!?\s*,\s*""(\w+)""|\b" + p + @"[!?]?\s*\[\s*""(\w+)""\s*\]|\b" + p + @"[!?]?\.(?:TryGetPropertyValue|ContainsKey)\(\s*""(\w+)"""))
                    if (code[m.Index] == text[m.Index]) names.Add(m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value);
                foreach (Match m in Regex.Matches(code, @"\b(\w+)\("))
                {
                    if (!_taking.TryGetValue(m.Groups[1].Value, out var bodies)) continue;
                    var args = Arguments(from + m.Index + m.Length);
                    // every body of the name: a runner's method has one a runner
                    foreach (var same in bodies.Where(b => b.Argument < args.Count).GroupBy(b => b.Argument))
                    {
                        var (a, z) = args[same.Key];
                        string given = _code.Substring(a, z - a).Split(new[] { "??" }, StringSplitOptions.None)[0].Trim().TrimEnd('!');
                        if (given != p || !been.Add(m.Groups[1].Value + same.Key)) continue;
                        foreach (var b in same) Read(b.From, b.To, b.Name, names, been);
                    }
                }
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
