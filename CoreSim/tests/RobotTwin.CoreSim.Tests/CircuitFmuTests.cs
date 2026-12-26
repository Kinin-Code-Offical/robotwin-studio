using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fmi;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>Runs where the FMU runtime has been published (tools/scripts/build_fmu_runtime.ps1).</summary>
    public sealed class FmuRuntimeFactAttribute : FactAttribute
    {
        public FmuRuntimeFactAttribute()
        {
            if (!File.Exists(CircuitFmuTests.RuntimeDll)) Skip = "FMU çalışma zamanı derlenmemiş (tools/scripts/build_fmu_runtime.ps1, .sh).";
        }
    }

    /// <summary><see cref="FmuRuntimeFactAttribute"/> with data.</summary>
    public sealed class FmuRuntimeTheoryAttribute : TheoryAttribute
    {
        public FmuRuntimeTheoryAttribute() => Skip = new FmuRuntimeFactAttribute().Skip;
    }

    /// <summary>[fmu-export] A circuit exported as an FMI 2.0 co-simulation FMU: its labels as ports, our solver inside.</summary>
    public class CircuitFmuTests
    {
        private readonly ITestOutputHelper _out;

        public CircuitFmuTests(ITestOutputHelper output) => _out = output;

        internal static string RuntimeDll => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "RobotWin.FmuRuntime", "Release", "net10.0",
            OperatingSystem.IsWindows() ? "win-x64" : "linux-x64", "publish", OperatingSystem.IsWindows() ? "robotwin_fmu.dll" : "robotwin_fmu.so"));

        /// <summary>VIN (an input label) → 1 kΩ → VOUT (an output label) → 1 µF → GND: a 1 ms low-pass.</summary>
        private static Schematic LowPass()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic { Title = "RC alçak geçiren" };
            var r = sch.AddPart(lib, "resistor", new GridPoint(0, 0));
            var c = sch.AddPart(lib, "capacitor", new GridPoint(20, 0));
            r.Parameters["resistance"] = "1k";
            c.Parameters["capacitance"] = "1u";
            void Net(SchematicPart part, string pin, string net, LabelShape shape = LabelShape.Passive)
            {
                var pd = lib.Get(part.PartId).FindPin(pin)!;
                sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pd.X, pd.Y), Global = shape != LabelShape.Passive, Shape = shape });
            }

            Net(r, "A", "VIN", LabelShape.Input);
            Net(r, "B", "VOUT", LabelShape.Output);
            Net(c, "A", "VOUT");
            Net(c, "B", "GND");
            return sch;
        }

        [Fact]
        public void TheLabelsAreThePortsAndTheModelFollowsTheCircuit()
        {
            var sch = LowPass();
            var ports = CircuitFmuExporter.Ports(sch);
            Assert.Equal(new[] { ("VIN", true, 0u), ("VOUT", false, 1u) }, ports.Select(p => (p.Name, p.Input, p.ValueReference)));
            var model = new CircuitFmuModel(new CircuitFmuInterface { Guid = "{x}", ModelName = "rc", Ports = ports }, sch);
            model.Initialise(0);
            Assert.True(model.Get(1, out double v0));
            Assert.Equal(0, v0, 6);
            Assert.True(model.Set(0, 1.0));
            for (int k = 0; k < 30; k++) model.DoStep(1e-4);
            Assert.True(model.Get(1, out double v));
            Assert.Equal(1 - Math.Exp(-3), v, 2);   // 3 ms into a 1 ms time constant
            Assert.False(model.Set(1, 2.0));        // an output is not set

            string xml = CircuitFmuExporter.ModelDescription(model.Interface, "rc", "test");
            var d = FmuDescription.Parse(xml);
            Assert.Equal("rc", d.CoSimulationId);
            Assert.Equal(new[] { "VIN", "VOUT", "ambient" }, d.Variables.Select(x => x.Name));
            Assert.Equal("RC_alcak", CircuitFmuExporter.Identifier("RC alcak"));
            Assert.Equal("circuit_3D", CircuitFmuExporter.Identifier("3D"));
        }

        /// <summary>The exported FMU in another tool's place: unpacked, its native binary loaded and stepped by our FMI 2.0 importer.</summary>
        [FmuRuntimeFact]
        public void AnExportedCircuitRunsAsAnFmu()
        {
            var bytes = CircuitFmuExporter.Export(LowPass(), "RC alçak geçiren", RuntimeDll);
            if (Environment.GetEnvironmentVariable("RW_FMU_SAVE") is { Length: > 0 } save) File.WriteAllBytes(save, bytes);   // for an outside importer's check
            var fmu = FmuArchive.Open(bytes);
            Assert.Equal("RC_al_ak_ge_iren", fmu.Description.CoSimulationId);
            using var inst = FmuInstance.Open(fmu, "rc");
            inst.Initialise(0);
            var vin = fmu.Description.Find("VIN")!;
            var vout = fmu.Description.Find("VOUT")!;
            Assert.Equal(0, inst.Get(vout), 6);
            inst.Set(vin, 1.0);
            for (int k = 0; k < 30; k++) inst.Step(1e-4);
            double v = inst.Get(vout);
            _out.WriteLine($"VOUT after 3 ms: {v:0.0000} V (RC: {1 - Math.Exp(-3):0.0000} V); FMU {bytes.Length / 1048576.0:0.0} MB");
            Assert.Equal(1 - Math.Exp(-3), v, 2);
        }

        /// <summary>[fmi3] The same circuit exported as an FMI 3.0 co-simulation FMU, run through the FMI 3.0 importer: time is its independent variable.</summary>
        [FmuRuntimeFact]
        public void AnExportedCircuitRunsAsAnFmi3Fmu()
        {
            var bytes = CircuitFmuExporter.Export(LowPass(), "RC alçak geçiren", RuntimeDll, fmiVersion: 3);
            if (Environment.GetEnvironmentVariable("RW_FMU3_SAVE") is { Length: > 0 } save) File.WriteAllBytes(save, bytes);   // for an outside importer's check
            var fmu = FmuArchive.Open(bytes);
            Assert.Equal("3.0", fmu.Description.FmiVersion);
            using var inst = FmuInstance.Open(fmu, "rc3");
            inst.Initialise(0);
            var vin = fmu.Description.Find("VIN")!;
            var vout = fmu.Description.Find("VOUT")!;
            var time = fmu.Description.Find("time")!;
            Assert.Equal(0, inst.Get(vout), 6);
            inst.Set(vin, 1.0);
            for (int k = 0; k < 30; k++) inst.Step(1e-4);
            double v = inst.Get(vout);
            _out.WriteLine($"FMI 3.0: VOUT after 3 ms {v:0.0000} V, time {inst.Get(time):0.0000} s");
            Assert.Equal(1 - Math.Exp(-3), v, 2);
            Assert.Equal(3e-3, inst.Get(time), 9);
        }

        /// <summary>TEMP (an output label) on an LM35's output: the room in millivolts.</summary>
        private static Schematic Thermometer(string outputName = "TEMP")
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic { Title = "LM35" };
            var lm = sch.AddPart(lib, "lm35", new GridPoint(0, 0));
            foreach (var (pin, net, shape) in new[] { ("VCC", "V5", LabelShape.Input), ("OUT", outputName, LabelShape.Output), ("GND", "GND", LabelShape.Passive) })
            {
                var pd = lib.Get(lm.PartId).FindPin(pin)!;
                sch.Labels.Add(new NetLabel { Name = net, Position = lm.Transform(pd.X, pd.Y), Global = shape != LabelShape.Passive, Shape = shape });
            }

            return sch;
        }

        /// <summary>[fmu-oda] The room is a parameter, set before the first step; it was 25 °C in every importer.</summary>
        [Fact]
        public void TheRoomIsAParameterOfTheModel()
        {
            var sch = Thermometer();
            var iface = new CircuitFmuInterface { Guid = "{x}", ModelName = "lm35", Ports = CircuitFmuExporter.Ports(sch) };
            foreach (string xml in new[] { CircuitFmuExporter.ModelDescription(iface, "lm35", "t"), CircuitFmuExporter.ModelDescription3(iface, "lm35", "t") })
            {
                var room = Assert.Single(FmuDescription.Parse(xml).Parameters);
                Assert.Equal(("ambient", CircuitFmuExporter.AmbientReference(iface), "degC"), (room.Name, room.ValueReference, room.Unit));
            }

            uint ambient = CircuitFmuExporter.AmbientReference(iface);
            var model = new CircuitFmuModel(iface, sch);
            double Told()
            {
                Assert.True(model.Get(1, out double v));
                return Math.Round(v * 100, 2);
            }

            model.Set(0, 5);
            model.Initialise(0);
            Assert.Equal(25, Told());
            Assert.True(model.Set(ambient, 40));   // after an output was asked: it starts again
            Assert.Equal(40, Told());
            Assert.True(model.Get(ambient, out double back) && back == 40);
            foreach (double wrong in new[] { double.NaN, -300, 5000 }) Assert.False(model.Set(ambient, wrong));
            model.DoStep(1e-3);
            Assert.False(model.Set(ambient, 10));   // fixed once it runs
            Assert.Equal(40, Told());

            // labels of these names keep theirs
            var clash = new CircuitFmuInterface { Guid = "{x}", ModelName = "c", Ports = { new CircuitFmuPort { Name = "ambient", Input = true }, new CircuitFmuPort { Name = "time", ValueReference = 1 } } };
            Assert.Equal(new[] { "ambient", "ambient_", "time", "time_" }, FmuDescription.Parse(CircuitFmuExporter.ModelDescription3(clash, "c", "t")).Variables.Select(v => v.Name).OrderBy(n => n, StringComparer.Ordinal));
        }

        /// <summary>[fmu-oda] And through the native binary, in both versions, as another tool sets it.</summary>
        [FmuRuntimeTheory]
        [InlineData(2)]
        [InlineData(3)]
        public void AnotherToolSetsTheRoom(int version)
        {
            var fmu = FmuArchive.Open(CircuitFmuExporter.Export(Thermometer(), "lm35", RuntimeDll, fmiVersion: version));
            using var inst = FmuInstance.Open(fmu, "lm35");
            inst.Set(fmu.Description.Find("V5")!, 5);
            inst.Set(fmu.Description.Find("ambient")!, 40);
            inst.Initialise(0);
            for (int k = 0; k < 5; k++) inst.Step(1e-3);
            double told = inst.Get(fmu.Description.Find("TEMP")!) * 100;
            _out.WriteLine($"FMI {version}: a room at 40 °C, the LM35 tells {told:F2} °C");
            Assert.Equal(40, told, 0.05);
        }

        /// <summary>VIN over one's own 47 kΩ part, a module of one's own (100 kΩ to its GND) and 100 kΩ: 10 V give 10 · 50/97.</summary>
        internal static (Schematic Circuit, PartLibrary Library) OfOnesOwn()
        {
            var lib = PartLibrary.Default.Catalogue();
            new CustomPart { Id = "my-47k", Name = "My 47k", BasePartId = "resistor", Parameters = { ["resistance"] = "47k" }, Model3D = new PartModel3D() }.Register(lib);
            var inner = new Schematic { Title = "load" };
            Put(inner, lib, "resistor", 0, ("A", "IN"), ("B", "GND")).Parameters["resistance"] = "100k";
            CustomPart.FromDesign(inner, lib, "my-load", "My load", new[] { "IN", "GND" }).Register(lib);

            var sch = new Schematic { Title = "divider" };
            Put(sch, lib, "my-47k", 0, ("A", "VIN"), ("B", "VOUT"));
            Put(sch, lib, "my-load", 20, ("IN", "VOUT"), ("GND", "GND"));
            Put(sch, lib, "resistor", 40, ("A", "VOUT"), ("B", "GND")).Parameters["resistance"] = "100k";
            sch.Labels.First(l => l.Name == "VIN").Shape = LabelShape.Input;
            sch.Labels.First(l => l.Name == "VOUT").Shape = LabelShape.Output;
            return (sch, lib);
        }

        private static SchematicPart Put(Schematic sch, PartLibrary lib, string preset, int x, params (string Pin, string Net)[] pins)
        {
            var part = sch.AddPart(lib, preset, new GridPoint(x, 0));
            foreach (var (pin, net) in pins)
            {
                var pd = lib.Get(part.PartId).FindPin(pin)!;
                sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pd.X, pd.Y), Global = true });
            }

            return part;
        }

        private static CircuitFmuInterface Divider(Schematic sch) => CircuitFmuExporter.Interface("divider", CircuitFmuExporter.Ports(sch));

        private const double Divided = 10.0 * 50 / 97;

        /// <summary>
        /// [fmu-parca] The parts one made go along: the FMU knew the catalogue only, and one's own 47 kΩ was its resistor's default 1 kΩ
        /// in it without a word.
        /// </summary>
        [Fact]
        public void OnesOwnPartsGoAlong()
        {
            var (sch, lib) = OfOnesOwn();
            var bytes = CircuitFmuExporter.Export(sch, lib, Divider(sch), typeof(CircuitFmuTests).Assembly.Location);
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-fmu-parca-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes)))
                    foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("resources/", StringComparison.Ordinal)))
                    {
                        Directory.CreateDirectory(dir);
                        using var from = e.Open();
                        using var to = File.Create(Path.Combine(dir, e.Name));
                        from.CopyTo(to);
                    }

                string parts = File.ReadAllText(Path.Combine(dir, "parts.json"));
                Assert.Contains("my-47k", parts);
                Assert.Contains("my-load", parts);
                Assert.DoesNotContain("model3D", parts);   // what it looks like is not the FMU's business
                var model = CircuitFmuModel.Load(dir);
                model.Set(0, 10);
                model.Initialise(0);
                Assert.True(model.Get(1, out double v));
                Assert.Equal(Divided, v, 1e-3);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }

            // a part nobody knows is told of, not left out
            var told = Assert.Throws<InvalidOperationException>(() => CircuitFmuExporter.Export(sch, PartLibrary.Default, Divider(sch), RuntimeDll));
            Assert.Equal("not a known part: R1 (my-47k), M1 (my-load)", Told.Of(told).English);   // [kayip-parca] a ready part too: it ran as the bare part's default
        }

        /// <summary>[fmu-parca] And in the native binary, whose reading of them has no reflection.</summary>
        [FmuRuntimeTheory]
        [InlineData(2)]
        [InlineData(3)]
        public void OnesOwnPartsRunInTheNativeBinary(int version)
        {
            var (sch, lib) = OfOnesOwn();
            var fmu = FmuArchive.Open(CircuitFmuExporter.Export(sch, lib, Divider(sch), RuntimeDll, version));
            using var inst = FmuInstance.Open(fmu, "divider");
            inst.Set(fmu.Description.Find("VIN")!, 10);
            inst.Initialise(0);
            inst.Step(1e-3);
            Assert.Equal(Divided, inst.Get(fmu.Description.Find("VOUT")!), 1e-3);
        }

        private static JsonNode Call(ApiSession s, string method, string json, bool error = false)
        {
            bool shutdown = false;
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}", ref shutdown, null)!)!;
            Assert.True(error == (r["error"] != null), method + " " + json + ": " + r.ToJsonString());
            return (error ? r["error"] : r["result"])!;
        }

        /// <summary>[fmu-api] The same through the API: nets and pins named as the ports, or the first sheet's labels.</summary>
        [Fact]
        public void TheApiExportsTheDraft()
        {
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-fmu-api-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            string J(string path) => path.Replace("\\", "/");
            string runtime = ",\"runtime\":\"" + J(typeof(CircuitFmuTests).Assembly.Location) + "\"", path = "{\"path\":\"" + J(Path.Combine(dir, "c.fmu")) + "\"";
            try
            {
                var (sch, lib) = OfOnesOwn();
                new ProjectPackage { Schematic = sch, Firmware = { new FirmwareSource { BoardRefDes = "U9", FileName = "x.hex", Hex = "" } } }.Save(Path.Combine(dir, "own.rwproj"));
                using var s = new ApiSession(new ApiHostOptions { Library = lib });
                Call(s, "circuit.open", "{\"path\":\"" + J(Path.Combine(dir, "own.rwproj")) + "\"}");

                var labels = Call(s, "circuit.export_fmu", path + runtime + "}");
                Assert.Equal("VIN", (string)labels["inputs"]![0]!["name"]!);
                Assert.Equal("VOUT", (string)labels["outputs"]![0]!["name"]!);
                Assert.Empty(labels["left_out"]!.AsArray());
                Assert.Equal(2, (int)labels["fmi_version"]!);

                var named = Call(s, "circuit.export_fmu", path + runtime + ",\"inputs\":[\"vin\"],\"outputs\":[\"R2.A\",\"VOUT\"],\"fmi_version\":3,\"name\":\"by hand\",\"step_s\":0.001}");
                Assert.Equal(new[] { "R2.A", "VOUT" }, named["outputs"]!.AsArray().Select(o => (string)o!["name"]!));
                Assert.Equal("by_hand", (string)named["identifier"]!);
                using (var zip = System.IO.Compression.ZipFile.OpenRead((string)named["path"]!))
                {
                    using var r = new StreamReader(zip.GetEntry("modelDescription.xml")!.Open());
                    var d = FmuDescription.Parse(r.ReadToEnd());
                    Assert.Equal("3.0", d.FmiVersion);
                    Assert.Equal(d.Guid, (string)named["guid"]!);
                    Assert.Equal(new[] { "time", "VIN", "R2.A", "VOUT", "ambient" }, d.Variables.Select(v => v.Name));
                }

                foreach (var (ports, says) in new[]
                         {
                             ("\"inputs\":[\"VIN\"]", "at least one output"), ("\"inputs\":[\"GND\"],\"outputs\":[\"VOUT\"]", "ground"), ("\"outputs\":[\"VOTU\"]", "did you mean 'VOUT'"),
                             ("\"inputs\":[\"VIN\",\"R1.A\"],\"outputs\":[\"VOUT\"]", "another input"), ("\"inputs\":[\"VOUT\"],\"outputs\":[\"vout\"]", "named twice"), ("\"fmi_version\":1", "2 or 3")
                         })
                    Assert.Contains(says, (string)Call(s, "circuit.export_fmu", path + runtime + "," + ports + "}", error: true)["message"]!);

                Call(s, "circuit.new", "{\"name\":\"bare\"}");
                Call(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R1\"}]}");
                Assert.Contains("no global label shaped as an output", (string)Call(s, "circuit.export_fmu", path + runtime + "}", error: true)["message"]!);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// [fmu-uclari] The ports are what one chose: a plain label is none (saved without a shape, it read as an input: every net named
        /// was driven by a source, the ground too, and no export of a ready circuit had an output), nor is the ground.
        /// </summary>
        [Fact]
        public void OnlyWhatWasChosenIsAPort()
        {
            var lib = PartLibrary.Default;
            foreach (string name in CircuitExamples.Names) Assert.Empty(CircuitFmuExporter.Ports(CircuitExamples.Drawn(name, lib)));

            var (sch, own) = OfOnesOwn();
            foreach (var l in sch.Labels) l.Shape = LabelShape.Input;
            sch.Labels.First(l => l.Name == "VOUT").Shape = LabelShape.Output;   // one of its three
            Assert.Equal(new[] { ("VIN", true), ("VOUT", false) }, CircuitFmuExporter.Ports(sch).Select(p => (p.Name, p.Input)));
            foreach (var l in sch.Labels) l.Shape = LabelShape.Input;
            var none = Assert.Throws<InvalidOperationException>(() => CircuitFmuExporter.Export(sch, own, Divider(sch), RuntimeDll));
            Assert.Equal("The circuit has no output for the FMU.", Told.Of(none).English);
        }
    }
}
