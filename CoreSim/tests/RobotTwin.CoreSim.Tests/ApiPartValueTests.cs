using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-parca-degeri] A part's setting is taken as the part reads it: "abc" for a resistance and "purple" for a mode were kept and
    /// the part ran with its default, "20 ms" was 0.02 ms to it. Each is read, or refused with what the setting takes.
    /// </summary>
    public class ApiPartValueTests
    {
        private static JsonObject Send(ApiSession s, string method, JsonObject args)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static ApiSession Loaded()
        {
            var s = new ApiSession();
            Assert.Null(Send(s, "world.load", new JsonObject { ["example"] = "empty", ["world"] = true })["error"]);
            return s;
        }

        private static JsonObject Add(string part, string key, JsonNode value) =>
            new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_part", ["part"] = part, ["params"] = new JsonObject { [key] = value } }) };

        /// <summary>The first part of the library with a setting that suits, so the test needs no part's name.</summary>
        private static (string Part, ParameterDefinition P) First(System.Func<ParameterDefinition, bool> suits) =>
            PartLibrary.Default.Parts.SelectMany(d => d.Parameters.Select(p => (d.Id, p))).First(x => suits(x.p));

        [Theory]
        [InlineData("circuit.edit")]
        [InlineData("world.edit")]
        public void AValueThePartCannotReadIsRefused(string method)
        {
            using var s = Loaded();
            if (method == "circuit.edit") Assert.Null(Send(s, "circuit.new", new JsonObject { ["title"] = "Values" })["error"]);
            var error = Send(s, method, Add("resistor", "resistance", "abc"))["error"]!["data"]!;
            Assert.Equal("not_a_number", (string)error["reason"]!);
            Assert.Equal("abc", (string)error["received"]!);

            var (part, mode) = First(p => p.Choices is { Length: > 2 } c && !c.Any(x => double.TryParse(x, out _)));
            error = Send(s, method, Add(part, mode.Key, "purple"))["error"]!["data"]!;
            Assert.Equal("unknown_choice", (string)error["reason"]!);

            Assert.Null(Send(s, method, Add("resistor", "resistance", "4k7"))["error"]);
            Assert.Null(Send(s, method, Add("resistor", "resistance", 220))["error"]);
            Assert.Null(Send(s, method, Add(part, mode.Key, mode.Choices![1]))["error"]);
        }

        [Theory]
        [InlineData("Ω", "4k7", "4k7")]
        [InlineData("Ω", "10 kΩ", "10 kΩ")]
        [InlineData("Ω", "1M", "1M")]
        [InlineData("ms", "20 ms", "20")]
        [InlineData("°", "45°", "45")]
        [InlineData("%", "80 %", "80")]
        [InlineData("mm", "20*2", "40")]
        [InlineData("mm", "2,5", "2,5")]
        [InlineData("V", "12 V", "12 V")]
        [InlineData("m", "30m", "30m")]
        [InlineData("m", "30 m", "30")]
        [InlineData("%", "-20/+80", "-20/+80")]
        [InlineData("V", "", "")]
        [InlineData("V", "twelve", null)]
        [InlineData("V", "NaN", null)]
        public void AQuantityIsReadInItsUnit(string unit, string given, string? kept)
        {
            var p = new ParameterDefinition("x", "x", "1", unit);
            Assert.Equal(kept, PartValues.Read(p, given));
            if (kept is { Length: > 0 } && !PartValues.IsBand(kept)) Assert.True(SiValue.TryParse(kept, out _), "the part reads " + kept);
        }

        [Theory]
        [InlineData(new[] { "açık", "kapalı" }, "on", "açık")]
        [InlineData(new[] { "kapalı", "açık" }, "false", "kapalı")]
        [InlineData(new[] { "true", "false" }, "True", "true")]
        [InlineData(new[] { "0", "1" }, "true", "1")]
        [InlineData(new[] { "8N1", "8E1" }, "8n1", "8N1")]
        [InlineData(new[] { "8N1", "8E1" }, "9N1", null)]
        [InlineData(new[] { "16", "20", "25" }, "22", "22")]
        [InlineData(new[] { "16", "20", "25" }, "wide", null)]
        [InlineData(new[] { "uyar", "durdur", "kapalı" }, "off", null)]
        public void AChoiceIsOneOfItsList(string[] list, string given, string? kept) =>
            Assert.Equal(kept, PartValues.Read(new ParameterDefinition("x", "x", list[0], string.Empty, list), given));

        /// <summary>A world from a file is opened with such a value, and said so: the part's own default was taken without a word.</summary>
        [Fact]
        public void AnOpenedWorldSaysWhatItCannotRead()
        {
            var w = new WorldDocument();
            var plate = w.AddBody("box", 0.1, 0.1, 0.01, new WorldPose());
            plate.Name = "Plate";
            plate.Parameters["temperature"] = "hot";
            plate.Parameters["rb.kinvel"] = "0,0,0.1";
            var r = w.AddComponent(PartLibrary.Default, "resistor", new WorldPose { X = 0.3 });
            r.Name = "Shunt";
            r.Parameters["resistance"] = "abc";
            var pool = w.AddBody("box", 1, 1, 0.5, new WorldPose { X = 2 });   // a basin of a liquid nobody knows stays a solid box
            pool.Name = "Pool";
            pool.Parameters["water"] = "wat";
            var warnings = WorldCompiler.Compile(w, PartLibrary.Default).Compiled.Warnings.Where(x => x.Contains("okunamıyor")).ToList();
            Assert.Equal(3, warnings.Count);
            Assert.Contains(warnings, x => x.StartsWith("Pool: 'water'") && x.Contains("'wat'"));
            Assert.Contains(warnings, x => x.StartsWith("Plate: 'temperature'") && x.Contains("'hot'"));
            Assert.Contains(warnings, x => x.StartsWith("Shunt: 'resistance'") && x.Contains("'abc'"));
        }

        /// <summary>Every value the library, its presets and the example worlds come with is one the check takes, and reads as the same.</summary>
        [Fact]
        public void EveryBuiltInValueIsTaken()
        {
            var refused = new SortedSet<string>();
            void Look(string where, PartDefinition def, IEnumerable<KeyValuePair<string, string>> values)
            {
                foreach (var kv in values)
                    if (def.Parameters.FirstOrDefault(p => string.Equals(p.Key, kv.Key, System.StringComparison.OrdinalIgnoreCase)) is { } p && PartValues.Read(p, kv.Value) != kv.Value)
                        refused.Add(where + " " + def.Id + "." + kv.Key + " = '" + kv.Value + "' (" + (p.Choices == null ? p.Unit : string.Join("/", p.Choices)) + ") → '" + PartValues.Read(p, kv.Value) + "'");
            }

            var lib = PartLibrary.Default;
            foreach (var def in lib.Parts) Look("default", def, def.Parameters.Select(p => new KeyValuePair<string, string>(p.Key, p.DefaultValue)));
            foreach (var preset in lib.Presets)
                if (lib.Find(preset.PartId) is { } def) Look("preset " + preset.Id, def, preset.Parameters);
            foreach (string name in WorldCatalog.Names)
                foreach (var o in WorldCatalog.Build(name, lib)!.Objects)
                {
                    var def = o.PartId != null ? lib.Find(o.PartId) : null;
                    if (def != null) Look("world " + name, def, o.Parameters);
                    foreach (var (key, value) in BodyParameters.Unreadable(o, def)) refused.Add("world " + name + " " + o.Name + "." + key + " = '" + value + "'");
                }

            Assert.True(refused.Count == 0, string.Join("\n", refused));
        }
    }
}
