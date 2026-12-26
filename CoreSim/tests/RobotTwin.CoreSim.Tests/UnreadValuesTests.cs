using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [okunmayan-deger] A value a part does not read is told of wherever the part runs: "47 kohmm", and 47 kΩ written under "resistnace", were
    /// solved as the resistor's own 1 kΩ. The run said nothing, and a project so written was found clean.
    /// </summary>
    public class UnreadValuesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "robotwin-okunmayan-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public UnreadValuesTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

        private static readonly PartLibrary Lib = PartLibrary.Default;

        /// <summary>10 V over R1 as given and 47 kΩ.</summary>
        private static Schematic Divider(string key, string value)
        {
            var s = new Schematic { Title = "divider" };
            SchematicPart Put(string preset, int x, params (string Pin, string Net)[] pins)
            {
                var part = s.AddPart(Lib, preset, new GridPoint(x, 0));
                foreach (var (pin, net) in pins)
                {
                    var at = Lib.Get(part.PartId).FindPin(pin)!;
                    s.Labels.Add(new NetLabel { Name = net, Position = part.Transform(at.X, at.Y) });
                }

                return part;
            }

            Put("psu-5v", 0, ("+", "VIN"), ("-", "GND")).Parameters["voltage"] = "10";
            Put("resistor", 20, ("A", "VIN"), ("B", "MID")).Parameters[key] = value;
            Put("resistor", 40, ("A", "MID"), ("B", "GND")).Parameters["resistance"] = "47k";
            s.Parts[1].RefDes = "R1";
            s.Parts[2].RefDes = "R2";
            return s;
        }

        [Theory]
        [InlineData("resistance", "47 kohmm", "R1: '47 kohmm' can't be read for 'resistance'; the simulation uses its default.")]
        [InlineData("resistnace", "47k", "R1: it has no setting 'resistnace' ('resistance' perhaps); its value is not used.")]
        [InlineData("resistance", "47 kohm", null)]
        [InlineData("footprint", "R0805", null)]
        public void ACircuitTellsIt(string key, string value, string? told)
        {
            var sch = Divider(key, value);
            var r = new CircuitRunner(sch, null, new RunnerOptions { Library = Lib });
            Assert.Equal(told == null ? Array.Empty<string>() : new[] { told }, r.Compiled!.WarningsTold.Select(w => w.English));
            Assert.Equal(told != null, r.DrainEvents().Any(e => e.Kind == RunnerEventKind.Warning));
            Assert.Equal(told == null ? 0 : 1, ElectricalRulesChecker.Check(sch, Lib).Count(v => v.Code == "value-unreadable" && v.RefDes == "R1"));

            new ProjectPackage { Schematic = sch }.Save(Path.Combine(_dir, "p.rwproj"));
            var found = ProjectValidator.Validate(Path.Combine(_dir, "p.rwproj"), Lib).Where(i => i.Code == "unread_value").ToList();
            Assert.Equal(told == null ? Array.Empty<string>() : new[] { "warning R1" }, found.Select(i => i.Severity + " " + i.Subject));
        }

        /// <summary>In an alternative, on a world's board and on a part standing in the world, a ready part that is missing too.</summary>
        [Fact]
        public void AnAlternativeAndAWorldTellIt()
        {
            var sch = Divider("resistance", "47k");
            sch.EnsurePartUids();
            sch.Variants.Add(new DesignVariant { Name = "mine", Parts = { [sch.Parts[1].Uid] = new PartOverride { Parameters = { ["resistance"] = "lots" } } } });
            var w = new WorldDocument();
            w.Designs.Add(new WorldDesign { Id = "d", Name = "board", Package = new ProjectPackage { Schematic = sch } });
            w.Objects.Add(new WorldObject { Id = "b1", Name = "b1", Kind = WorldObjectKind.Board, DesignId = "d", IsStatic = true });
            w.Objects.Add(new WorldObject { Id = "r1", Name = "r1", Kind = WorldObjectKind.Component, PartId = "resistor", PresetId = "nobodys-47k", Parameters = { ["resistnace"] = "47k" } });
            w.Save(Path.Combine(_dir, "w.rwworld"));
            var issues = ProjectValidator.Validate(Path.Combine(_dir, "w.rwworld"), Lib);
            Assert.Equal(new[] { "board/R1 (mine)", "r1" }, issues.Where(i => i.Code == "unread_value").Select(i => i.Subject).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal("r1", issues.Single(i => i.Code == "unknown_part").Subject);

            sch.ActiveVariant = "mine";
            var said = WorldCompiler.Compile(w, Lib).Compiled.WarningsTold.Select(x => x.English).ToList();
            Assert.Contains("b1: R1: 'lots' can't be read for 'resistance'; the simulation uses its default.", said);
            Assert.Contains("r1: unknown part 'nobodys-47k', its values are the defaults.", said);
            Assert.Contains("r1: it has no setting 'resistnace' ('resistance' perhaps); its value is not used.", said);
        }

        /// <summary>A name a part's model reads is one of its settings: what is not listed can neither be seen nor set.</summary>
        [Fact]
        public void EveryNameAPartReadsIsListed()
        {
            var unlisted = new SortedSet<string>();
            foreach (var preset in Lib.Presets.Select(x => (Part: x.PartId, Preset: (PartPreset?)x)).Concat(Lib.Parts.Select(d => (Part: d.Id, Preset: (PartPreset?)null))))
            {
                var def = Lib.Get(preset.Part);
                if (def.Build == null) continue;
                var values = def.Parameters.GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().DefaultValue, StringComparer.OrdinalIgnoreCase);
                if (preset.Preset != null) foreach (var kv in preset.Preset.Parameters) values[kv.Key] = kv.Value;
                var read = new Asked(values);
                int node = 1;
                var circuit = new AnalogCircuit();
                var ctx = new PartBuildContext("X1", circuit, pin => circuit.Node("n" + node++ + pin), read, new List<AnalogDevice>());
                try
                {
                    def.Build(ctx);
                }
                catch (Exception e) when (e is InvalidOperationException || e is ArgumentException || e is InvalidDataException)
                {
                }

                foreach (string key in read.Names.Where(k => !def.Parameters.Any(p => string.Equals(p.Key, k, StringComparison.OrdinalIgnoreCase)))) unlisted.Add(def.Id + "." + key);
            }

            Assert.True(unlisted.Count == 0, string.Join(", ", unlisted));
        }

        /// <summary>A part's values, and the names it was asked for.</summary>
        private sealed class Asked : IReadOnlyDictionary<string, string>
        {
            private readonly Dictionary<string, string> _values;
            public Asked(Dictionary<string, string> values) => _values = values;
            public HashSet<string> Names { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public string this[string key] => TryGetValue(key, out string v) ? v : throw new KeyNotFoundException(key);
            public bool TryGetValue(string key, out string value)
            {
                Names.Add(key);
                return _values.TryGetValue(key, out value!);
            }

            public bool ContainsKey(string key)
            {
                Names.Add(key);
                return _values.ContainsKey(key);
            }

            public IEnumerable<string> Keys => _values.Keys;
            public IEnumerable<string> Values => _values.Values;
            public int Count => _values.Count;
            public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _values.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
