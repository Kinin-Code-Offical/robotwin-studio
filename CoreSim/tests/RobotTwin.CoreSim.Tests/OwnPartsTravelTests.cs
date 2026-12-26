using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fmi;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [parca-yolculugu] A document opens where nobody has its author's library: 10 V over one's own 47 kΩ and the catalogue's make 5 V in every
    /// way it leaves the program. [kayip-parca] A part that is missing after all is told of: the 47 kΩ was solved as 1 kΩ, a module as nothing.
    /// </summary>
    public class OwnPartsTravelTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "robotwin-parca-yolu-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public OwnPartsTravelTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

        private string At(string name) => Path.Combine(_dir, name);

        /// <summary>A library with one's own 47 kΩ, a module made of it, a model of one's own and values resting on that model.</summary>
        private static PartLibrary Mine()
        {
            var lib = PartLibrary.Default.Catalogue();
            Resistor47().Register(lib);
            var inner = new Schematic { Title = "load" };
            Put(inner, lib, "my-47k", 0, ("A", "IN"), ("B", "OUT"));
            CustomPart.FromDesign(inner, lib, "my-module", "My module", new[] { "IN", "OUT" }).Register(lib);
            return lib;
        }

        private static CustomPart Resistor47() => new CustomPart { Id = "my-47k", Name = "My 47k", BasePartId = "resistor", Parameters = { ["resistance"] = "47k" } };

        private static PartLibrary Elsewhere() => PartLibrary.Default.Catalogue();

        private static SchematicPart Put(Schematic sch, PartLibrary lib, string preset, int x, params (string Pin, string Net)[] pins)
        {
            var part = sch.AddPart(lib, preset, new GridPoint(x, 0));
            foreach (var (pin, net) in pins)
            {
                var pd = lib.Get(part.PartId).FindPin(pin)!;
                sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pd.X, pd.Y) });
            }

            return part;
        }

        private static Schematic Divider(PartLibrary lib, string upper)
        {
            var s = new Schematic { Title = "divider" };
            Put(s, lib, "psu-5v", 0, ("+", "VIN"), ("-", "GND")).Parameters["voltage"] = "10";
            Put(s, lib, upper, 20, (upper == "my-module" ? "IN" : "A", "VIN"), (upper == "my-module" ? "OUT" : "B", "MID"));
            Put(s, lib, "resistor", 40, ("A", "MID"), ("B", "GND")).Parameters["resistance"] = "47k";
            return s;
        }

        private static ApiSession Session(PartLibrary library) => new ApiSession(new ApiHostOptions { Library = library });

        private static JsonNode? Ask(ApiSession s, string method, string json = "{}") => s.Call(method, JsonNode.Parse(json)!.AsObject());

        private static string J(string path) => JsonValue.Create(path)!.ToJsonString();

        /// <summary>What the net has in a run of the file, with the library given.</summary>
        private static double Runs(PartLibrary library, string path, string net = "MID")
        {
            using var s = Session(library);
            if (path.EndsWith(".rwworld", StringComparison.Ordinal)) Ask(s, "world.load", "{\"path\":" + J(path) + "}");
            else
            {
                Ask(s, "circuit.open", "{\"path\":" + J(path) + "}");
                Ask(s, "circuit.run", "{\"firmware\":false}");
            }

            Ask(s, "sim.step", "{\"steps\":2}");
            return (double)Ask(s, "circuit.voltage", "{\"node\":\"" + net + "\"}")!;
        }

        [Theory]
        [InlineData("my-47k")]
        [InlineData("my-module")]
        public void AProjectABoardAndAnFmuCarryThem(string part)
        {
            var lib = Mine();
            new ProjectPackage { Schematic = Divider(lib, part) }.Save(At("p.rwproj"));
            using (var s = Session(lib))
            {
                Ask(s, "circuit.open", "{\"path\":" + J(At("p.rwproj")) + "}");
                Ask(s, "circuit.save", "{\"path\":" + J(At("saved.rwproj")) + "}");
            }

            Assert.Equal(5, Runs(lib, At("p.rwproj")), 1e-3);
            Assert.Equal(5, Runs(Elsewhere(), At("saved.rwproj")), 1e-3);

            var w = new WorldDocument();
            w.Designs.Add(new WorldDesign { Id = "d", Name = "divider", Package = new ProjectPackage { Schematic = Divider(lib, part) } });
            w.Objects.Add(new WorldObject { Id = "b1", Name = "b1", Kind = WorldObjectKind.Board, DesignId = "d", IsStatic = true });
            w.Save(At("w.rwworld"));
            using (var s = Session(lib))
            {
                Ask(s, "world.load", "{\"path\":" + J(At("w.rwworld")) + "}");
                Ask(s, "world.save", "{\"path\":" + J(At("saved.rwworld")) + "}");
            }

            Assert.Equal(5, Runs(Elsewhere(), At("saved.rwworld"), "b1/MID"), 1e-3);

            var iface = CircuitFmuExporter.Interface("m", new System.Collections.Generic.List<CircuitFmuPort> { new CircuitFmuPort { Name = "MID", ValueReference = 0 } });
            using (var zip = new ZipArchive(new MemoryStream(CircuitFmuExporter.Export(Divider(lib, part), lib, iface, typeof(OwnPartsTravelTests).Assembly.Location))))
                foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("resources/", StringComparison.Ordinal))) e.ExtractToFile(At(e.Name));
            var model = CircuitFmuModel.Load(_dir);
            model.Initialise(0);
            Assert.True(model.Get(0, out double mid));
            Assert.Equal(5, mid, 1e-3);
        }

        /// <summary>An alternative's part travels as those drawn do, and is solved with the library at hand.</summary>
        [Fact]
        public void AnAlternativesPartsGoToo()
        {
            var sch = Divider(Elsewhere(), "resistor");
            sch.EnsurePartUids();
            var drawn = sch.Parts[1];
            drawn.Parameters["resistance"] = "10k";
            sch.Variants.Add(new DesignVariant { Name = "mine", Parts = { [drawn.Uid] = new PartOverride { PresetId = "my-47k" } } });
            sch.ActiveVariant = "mine";
            var p = new ProjectPackage { Schematic = sch };
            p.Save(At("bare.rwproj"));
            Assert.Equal(5, Runs(Mine(), At("bare.rwproj")), 1e-3);
            p.CarryParts(Mine());
            p.Save(At("carried.rwproj"));
            Assert.Equal(5, Runs(Elsewhere(), At("carried.rwproj")), 1e-3);

            var told = ProjectValidator.Validate(At("bare.rwproj"), Elsewhere()).Single(i => i.Code == "unknown_part");
            Assert.Equal("error " + drawn.RefDes + " (mine)", told.Severity + " " + told.Subject);
            Assert.Contains("the default values of 'resistor'", told.Detail);
            Assert.DoesNotContain(ProjectValidator.Validate(At("carried.rwproj"), Elsewhere()), i => i.Code == "unknown_part");
        }

        /// <summary>Values resting on a model of one's own bring the model, whichever is written first.</summary>
        [Fact]
        public void ValuesBringTheirModel()
        {
            var lib = Mine();
            var values = CustomPart.FromPreset(lib.FindPreset("my-module")!, "my-values", "My values");
            values.Register(lib);
            var p = new ProjectPackage { Schematic = Divider(lib, "my-module") };
            p.Schematic.Parts[1].PresetId = "my-values";
            p.CarryParts(lib);
            Assert.Equal(new[] { "my-47k", "my-module", "my-values" }, p.Parts.Select(x => x.Id).OrderBy(x => x));
            p.Parts.Reverse();
            p.Save(At("values.rwproj"));
            Assert.Equal(5, Runs(Elsewhere(), At("values.rwproj")), 1e-3);
        }

        /// <summary>A file that came without its parts: the run, the rules and the validation say which, inside a module and on a world's board too.</summary>
        [Fact]
        public void WhatIsMissingIsTold()
        {
            var lib = Mine();
            var sch = Divider(lib, "my-module");
            Put(sch, lib, "my-47k", 60, ("A", "VIN"), ("B", "MID"));
            var p = new ProjectPackage { Schematic = sch, Parts = { lib.OwnPart("my-module")! } };   // the module came, its inside did not
            string inside = sch.Parts[1].RefDes + "/R1", plain = sch.Parts[3].RefDes;
            p.Save(At("half.rwproj"));

            var here = Elsewhere();
            var issues = ProjectValidator.Validate(At("half.rwproj"), here).Where(i => i.Code == "unknown_part").ToList();
            Assert.Equal(new[] { inside, plain }, issues.Select(i => i.Subject).OrderBy(x => x));
            Assert.All(issues, i => Assert.Contains("'my-47k'", i.Detail));
            Assert.Null(here.FindPreset("my-module"));   // looked at, not taken in

            p.RegisterParts(here);
            var erc = ElectricalRulesChecker.Check(sch, here).Where(v => v.Code == "unknown-part").ToList();
            Assert.Equal(2, erc.Count);
            Assert.All(erc, v => Assert.Equal(ErcSeverity.Error, v.Severity));
            var warned = sch.BuildNetlist(here).WarningsTold.Select(w => w.English).ToList();
            Assert.Contains(inside + ": unknown part 'my-47k', its values are the defaults.", warned);
            Assert.Contains(plain + ": unknown part 'my-47k', its values are the defaults.", warned);

            var w = new WorldDocument();
            w.Designs.Add(new WorldDesign { Id = "d", Name = "board", Package = new ProjectPackage { Schematic = sch } });
            w.Objects.Add(new WorldObject { Id = "b1", Name = "b1", Kind = WorldObjectKind.Board, DesignId = "d", IsStatic = true });
            w.Objects.Add(new WorldObject { Id = "r1", Name = "r1", Kind = WorldObjectKind.Component, PartId = "resistor", PresetId = "my-47k" });
            w.Save(At("half.rwworld"));
            Assert.Equal(new[] { "board/" + sch.Parts[1].RefDes, "board/" + plain, "r1" },
                ProjectValidator.Validate(At("half.rwworld"), Elsewhere()).Where(i => i.Code == "unknown_part").Select(i => i.Subject).OrderBy(x => x, StringComparer.Ordinal));
        }

        /// <summary>Nothing the program itself draws names a part it does not have.</summary>
        [Fact]
        public void ReadyWorkNamesKnownParts()
        {
            var lib = PartLibrary.Default;
            foreach (string name in CircuitExamples.Names) Assert.Empty(lib.Unknown(CircuitExamples.Drawn(name, lib)!.Parts).Select(u => name + " " + u.Ref + " " + u.Id));
            foreach (string name in WorldCatalog.Names)
            {
                var w = WorldCatalog.Build(name, lib)!;
                Assert.Empty(w.Designs.SelectMany(d => lib.Unknown(d.Package.Schematic.Parts)).Select(u => name + " " + u.Ref + " " + u.Id));
                Assert.Empty(w.Objects.Where(o => o.Kind == WorldObjectKind.Component && o.PartId != null)
                    .SelectMany(o => lib.Unknown(new[] { new SchematicPart { RefDes = o.Name, PartId = o.PartId!, PresetId = o.PresetId } })).Select(u => name + " " + u.Ref + " " + u.Id));
            }
        }
    }
}
