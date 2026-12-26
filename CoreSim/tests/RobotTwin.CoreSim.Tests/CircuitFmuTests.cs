using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fmi;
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
    }
}
