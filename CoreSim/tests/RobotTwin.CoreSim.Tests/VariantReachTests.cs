using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [varyant-her-yerde] A project with an alternative chosen is that alternative everywhere: whatever is solved, listed, written or
    /// put into a world from it is the same as from a twin project drawn that way.
    /// </summary>
    public class VariantReachTests : IDisposable
    {
        private static PartLibrary Lib => PartLibrary.Default;
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-varyant-" + Guid.NewGuid().ToString("N"));

        public VariantReachTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose() => Directory.Delete(_dir, true);

        /// <summary>A divider with a load and a filter; the alternative has another lower resistor and no load.</summary>
        private static Schematic Divider(out DesignVariant variant)
        {
            var sch = new Schematic { Title = "divider" };
            SchematicPart Add(string id, string a, string b, params (string Key, string Value)[] values)
            {
                var part = sch.AddPart(Lib, id, new GridPoint(sch.Parts.Count * 16, 0));
                foreach (var (key, value) in values) part.Parameters[key] = value;
                var pins = Lib.Find(part.PartId)!.Pins;
                foreach (var (pin, net) in new[] { (pins[0], a), (pins[1], b) }) sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pin.X, pin.Y) });
                return part;
            }

            Add("dc-source", "IN", "GND", ("voltage", "10"), ("rs", "0"));
            Add("resistor", "IN", "OUT", ("resistance", "1k"));
            var r2 = Add("resistor", "OUT", "GND", ("resistance", "1k"));
            var load = Add("resistor", "OUT", "GND", ("resistance", "2k"));
            Add("capacitor", "OUT", "GND", ("capacitance", "1u"));
            variant = new DesignVariant { Name = "light" };
            variant.Edit(r2).Parameters["resistance"] = "3k";
            variant.Edit(load).NotFitted = true;
            sch.Variants.Add(variant);
            return sch;
        }

        /// <summary>The project with the alternative chosen, and its twin drawn that way.</summary>
        private (ProjectPackage Chosen, ProjectPackage Twin) Twins(Schematic sch, DesignVariant variant)
        {
            sch.EnsurePartUids();
            sch.ActiveVariant = variant.Name;
            var twin = Schematic.FromJson(Variants.Active(sch).ToJson());
            return (ProjectPackage.FromBytes(new ProjectPackage().WithSchematic(sch).ToBytes()), ProjectPackage.FromBytes(new ProjectPackage().WithSchematic(twin).ToBytes()));
        }

        private string Saved(ProjectPackage pkg, string name)
        {
            string path = Path.Combine(_dir, name + ".rwproj");
            pkg.Save(path);
            return path;
        }

        private static JsonNode? Call(ApiSession s, string method, JsonObject? p = null)
        {
            var r = JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p ?? new JsonObject() }.ToJsonString())!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"];
        }

        [Fact]
        public void EveryAnalysisIsTheChosenAlternatives()
        {
            var (chosen, twin) = Twins(Divider(out var v), v);
            using var a = new ApiSession();
            using var b = new ApiSession();
            Call(a, "circuit.open", new JsonObject { ["path"] = Saved(chosen, "a") });
            Call(b, "circuit.open", new JsonObject { ["path"] = Saved(twin, "b") });
            var wrong = new List<string>();
            foreach (var (method, p) in new (string, string)[]
            {
                ("circuit.dc_sweep", "{\"source\":\"V1\",\"from\":0,\"to\":10,\"points\":3}"),
                ("circuit.ac", "{\"source\":\"V1\",\"output\":\"OUT\",\"to\":1e5}"),
                ("circuit.noise", "{\"source\":\"V1\",\"output\":\"OUT\",\"to\":1e5}"),
                ("circuit.param_sweep", "{\"ref\":\"R1\",\"param\":\"resistance\",\"from\":500,\"to\":5000,\"points\":4,\"nets\":[\"OUT\"]}"),
                ("circuit.export_spice", "{}"),
                ("circuit.tolerances", "{\"mode\":\"monte_carlo\",\"seed\":4}"),
                ("circuit.monte_carlo", "{\"net\":\"OUT\",\"runs\":4}"),
                ("circuit.run", "{\"start\":\"steady\"}"),
                ("circuit.voltage", "{\"node\":\"OUT\"}"),
            })
            {
                string x = Call(a, method, (JsonObject)JsonNode.Parse(p)!)!.ToJsonString(), y = Call(b, method, (JsonObject)JsonNode.Parse(p)!)!.ToJsonString();
                if (x != y) wrong.Add(method + "\n   " + x.Substring(0, Math.Min(300, x.Length)) + "\n   " + y.Substring(0, Math.Min(300, y.Length)));
            }

            foreach (var w in wrong) _out.WriteLine(w);
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        /// <summary>The factory's list of parts and their places are the alternative's; its pads stay on the board.</summary>
        [Fact]
        public void TheFabsListsAreTheChosenAlternatives()
        {
            var sch = Divider(out var v);
            sch.ActiveVariant = v.Name;
            using var s = new ApiSession();
            Call(s, "circuit.open", new JsonObject { ["path"] = Saved(new ProjectPackage().WithSchematic(sch), "fab") });
            Call(s, "pcb.layout");
            string zip = Path.Combine(_dir, "fab.zip");
            Call(s, "pcb.gerber", new JsonObject { ["path"] = zip });
            using var z = ZipFile.OpenRead(zip);
            foreach (var e in z.Entries.Where(e => e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
            {
                using var r = new StreamReader(e.Open());
                string text = r.ReadToEnd();
                _out.WriteLine(e.Name + "\n" + text);
                Assert.Contains("R2", text);
                Assert.DoesNotContain("R3", text);
            }

            // the same in the KiCad package, the readiness count and the board's picture
            Assert.Equal(2, z.Entries.Count(e => e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)));
            Call(s, "circuit.save", new JsonObject { ["path"] = Path.Combine(_dir, "laid.rwproj") });
            var laid = ProjectPackage.Load(Path.Combine(_dir, "laid.rwproj")).Schematic;
            var files = KiCadExporter.GenerateProject(laid, Lib, laid.Board!, "fab");
            string cir = files.Single(f => f.Key.EndsWith(".cir", StringComparison.Ordinal)).Value;
            Assert.DoesNotContain("R3", cir);
            foreach (var f in files.Where(f => f.Key.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))) Assert.DoesNotContain("R3", f.Value);
            Assert.Contains("R3", files.Single(f => f.Key.EndsWith(".kicad_pcb", StringComparison.Ordinal)).Value);
            string ready = Call(s, "pcb.readiness")!.ToJsonString();
            _out.WriteLine(ready.Substring(0, Math.Min(1500, ready.Length)));
            Assert.Equal(laid.Board!.Components.Count - 1, BoardMesh.Build(laid.Board, Variants.LeftOff(laid)).Bodies.Count);
        }

        /// <summary>A vehicle weighs what its chosen alternative weighs, and drives as it.</summary>
        [Fact]
        public void AVehicleIsBuiltOfTheChosenAlternative()
        {
            var sch = VehicleRunner.Template("line-follower", Lib)!;
            sch.EnsurePartUids();
            var v = new DesignVariant { Name = "other" };
            var battery = sch.Parts.First(p => p.PartId == "battery");
            double was = AssemblyDocument.PartMass(battery, Lib);
            v.Edit(battery).PresetId = Lib.Presets.First(x => x.PartId == "battery" && Math.Abs(AssemblyDocument.PartMass(new SchematicPart { PartId = "battery", PresetId = x.Id }, Lib) - was) > 0.03).Id;
            sch.Variants.Add(v);
            var (chosen, twin) = Twins(sch, v);
            using var a = new VehicleRunner(chosen.Schematic, chosen);
            using var b = new VehicleRunner(twin.Schematic, twin);
            _out.WriteLine(a.Mechanics!.TotalMass + " " + b.Mechanics!.TotalMass);
            Assert.Equal(b.Mechanics.TotalMass, a.Mechanics.TotalMass, 12);
            a.Step(0.3);
            b.Step(0.3);
            Assert.Equal(b.Describe().ToJsonString(), a.Describe().ToJsonString());
            Assert.Equal(b.Mechanics.Body.Position, a.Mechanics.Body.Position);
        }

        /// <summary>In a world the board's radio, lights and sensors are those of the alternative.</summary>
        [Fact]
        public void ABoardInAWorldIsTheChosenAlternative()
        {
            var sch = new Schematic { Title = "board" };
            var bat = sch.AddPart(Lib, "bat-9v", new GridPoint(0, 0));
            var bt = sch.AddPart(Lib, "hc-05", new GridPoint(30, 0));
            var bt2 = sch.AddPart(Lib, "hc-05", new GridPoint(60, 0));
            bt2.Parameters["name"] = "DRAWN";
            var tall = sch.AddPart(Lib, "relay-srd-05", new GridPoint(90, 0));
            sch.Board = PinPlaces.BoardOf(sch, Lib);
            var v = new DesignVariant { Name = "one radio" };
            v.Edit(tall).NotFitted = true;
            v.Edit(bt).NotFitted = true;
            v.Edit(bt2).Parameters["name"] = "CHOSEN";
            sch.Variants.Add(v);
            var (chosen, twin) = Twins(sch, v);
            twin.Schematic.Board!.Components.RemoveAll(c => twin.Schematic.FindPart(c.RefDes) == null);
            string Of(ProjectPackage pkg)
            {
                var world = new WorldDocument();
                world.AddBoard(world.AddDesign(pkg), new WorldPose { Z = 0.5 });
                using var r = new WorldRunner(world);
                r.Step(0.01);
                var medium = r.Radio;
                var body = r.Physics!.MassesOf(world.Objects[0].Id);
                return string.Join(", ", medium!.SerialModules.Select(m => m.Node.Name)) + " | " + string.Join(", ", body.Select(b => (b.Mass * 1000).ToString("F3", System.Globalization.CultureInfo.InvariantCulture)))
                    + " | " + r.Describe().ToJsonString();
            }

            string x = Of(chosen), y = Of(twin);
            _out.WriteLine(x.Substring(0, Math.Min(900, x.Length)));
            _out.WriteLine(y.Substring(0, Math.Min(900, y.Length)));
            Assert.Equal(y, x);
        }
    }
}
