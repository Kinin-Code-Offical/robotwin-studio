using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fmi;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>As <see cref="SandboxFactAttribute"/>, with cases.</summary>
    public sealed class SandboxTheoryAttribute : TheoryAttribute
    {
        public SandboxTheoryAttribute() => Skip = new SandboxFactAttribute().Skip;
    }

    /// <summary>[fmu-saglam] What an FMU may get wrong (its numbers, its step, its names) stops that FMU, with its reason, not the simulation or the program.</summary>
    public class FmuFaultTests
    {
        private const string Xml = "<fmiModelDescription fmiVersion='2.0' modelName='Fault' guid='{1}'><CoSimulation modelIdentifier='fault'/><DefaultExperiment stepSize='0.001'/><ModelVariables>"
            + "<ScalarVariable name='u' valueReference='0' causality='input'><Real start='0'/></ScalarVariable><ScalarVariable name='y' valueReference='1' causality='output'><Real/></ScalarVariable></ModelVariables></fmiModelDescription>";

        /// <summary>An FMU played by a function of the time: what its output is, or what it throws.</summary>
        private sealed class Played : IFmuInstance
        {
            private readonly Func<double, double> _y;

            public Played(Func<double, double> y, string xml = Xml)
            {
                _y = y;
                Description = FmuDescription.Parse(xml);
            }

            public FmuDescription Description { get; }

            public double Time { get; private set; }

            public List<string> Messages { get; } = new List<string>();

            public void Initialise(double startTime, IReadOnlyDictionary<string, double>? values = null) => Time = startTime;

            public void Set(FmuVariable v, double value)
            {
            }

            public double Get(FmuVariable v) => _y(Time);

            public void Step(double h) => Time += h;

            public void Dispose()
            {
            }
        }

        private static (AnalogSimulator Sim, FmuBlock Block, int Out) Circuit(IFmuInstance fmu)
        {
            var c = new AnalogCircuit();
            int input = c.Node("in"), output = c.Node("out");
            c.Add(new VoltageSource("V1", input, AnalogCircuit.Ground, 1.0));
            c.Add(new Resistor("RL", input, output, 1000));   // let go, the output follows the input
            var d = fmu.Description;
            var block = c.Add(new FmuBlock("U1", fmu, AnalogCircuit.Ground, new[] { (d.Find("u")!, input) }, new[] { (d.Find("y")!, output) }));
            return (new AnalogSimulator(c), block, output);
        }

        private static T Within<T>(double seconds, Func<T> work)
        {
            T result = default!;
            Exception? failed = null;
            var t = new Thread(() =>
            {
                try
                {
                    result = work();
                }
                catch (Exception ex)
                {
                    failed = ex;
                }
            }) { IsBackground = true };
            t.Start();
            Assert.True(t.Join(TimeSpan.FromSeconds(seconds)), "it did not end in " + seconds + " s");
            if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
            return result;
        }

        /// <summary>An output that is no number, or a step the FMU refuses, stops the FMU: it went into the circuit's equations, or ended the run.</summary>
        [Theory]
        [InlineData(double.NaN, "not a number")]
        [InlineData(double.PositiveInfinity, "not a number")]
        [InlineData(0, "refused")]
        public void AnFmuThatFailsStopsAloneAndTheCircuitGoesOn(double given, string says)
        {
            using var fmu = new Played(t => t < 0.0205 ? 2 : given == 0 ? throw new InvalidOperationException("fmi2DoStep: refused") : given);
            var (sim, block, output) = Circuit(fmu);
            sim.Initialize(InitialState.OperatingPoint);
            for (int i = 0; i < 50; i++) sim.Step(0.001);
            Assert.True(block.IsFailed);
            Assert.InRange(sim.Time, 0.0499, 0.0501);
            Assert.Equal(1, sim.NodeVoltage(output), 3);   // its output let go
            var told = Assert.Single(sim.DrainEvents(), e => e.Code == EventCodes.FmuFailed);
            Assert.Contains(says, told.English);
        }

        /// <summary>A step size too small to move the clock is not taken from the description: the block stepped for ever at one instant.</summary>
        [Theory]
        [InlineData("1e-300")]
        [InlineData("1e-14")]
        [InlineData("NaN")]
        [InlineData("INF")]
        [InlineData("-1")]
        public void AStepSizeThatCannotBeIsNotTaken(string step)
        {
            using var fmu = new Played(t => 1 + t, Xml.Replace("0.001", step));
            Assert.Null(fmu.Description.DefaultStep);
            var (sim, block, output) = Circuit(fmu);
            Assert.Equal(1e-3, block.CommunicationStep);
            Within(20, () =>
            {
                sim.Initialize(InitialState.OperatingPoint);
                for (int i = 0; i < 5; i++) sim.Step(0.001);
                return 0;
            });
            Assert.InRange(sim.NodeVoltage(output), 1.003, 1.006);
            Assert.ThrowsAny<ArgumentException>(() => block.CommunicationStep = 1e-14);   // nor from the part's own setting
        }

        private sealed class Model : IModelExchangeModel
        {
            private readonly Func<double, double, double> _dx;
            private double _t, _x = 1;

            public Model(Func<double, double, double> dx) => _dx = dx;

            public string Name => "M";

            public bool NeedsCompletedIntegratorStep => false;

            public void SetTime(double time) => _t = time;

            public void SetStates(double[] x) => _x = x[0];

            public void GetStates(double[] x) => x[0] = _x;

            public void GetDerivatives(double[] dx) => dx[0] = _dx(_t, _x);

            public void GetIndicators(double[] z)
            {
            }

            public bool GetNominals(double[] nominal) => false;

            public void EnterEventMode()
            {
            }

            public void EnterContinuousTimeMode()
            {
            }

            public (bool NeedsMore, bool Terminate, bool NextEventDefined, double NextEvent) UpdateDiscreteStates() => (false, false, false, 0);

            public (bool EnterEventMode, bool Terminate) CompletedIntegratorStep() => (false, false);
        }

        /// <summary>A derivative that is no number ends the integration with its reason: the step size became one too, and the search for one never ended.</summary>
        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public void ADerivativeThatIsNoNumberEndsTheIntegration(double given)
        {
            var good = new ModelExchangeSolver(new Model((t, x) => -x));
            good.Start(1, 0);
            good.IntegrateTo(0, 1);
            Assert.Equal(Math.Exp(-1), good.States[0], 5);

            var bad = new ModelExchangeSolver(new Model((t, x) => t < 0.5 ? -x : given));
            bad.Start(1, 0);
            var ex = Assert.Throws<InvalidOperationException>(() => Within(20, () =>
            {
                bad.IntegrateTo(0, 1);
                return 0;
            }));
            Assert.Contains("not a number", Told.Of(ex).English);
        }

        /// <summary>A model identifier is a name, not a way out of the FMU's folder (or to another computer).</summary>
        [Theory]
        [InlineData("..\\..\\..\\other")]
        [InlineData("../../other")]
        [InlineData("\\\\host\\share\\other")]
        [InlineData("C:\\other")]
        [InlineData("/lib/other")]
        public void AModelIdentifierThatIsAPathIsRefused(string id)
        {
            foreach (string version in new[] { "2.0", "3.0" })
                Assert.Contains("modelIdentifier", Told.Of(Assert.Throws<InvalidDataException>(() => FmuDescription.Parse(Xml.Replace("'fault'", "'" + id + "'").Replace("'2.0'", "'" + version + "'")))).English);
        }

        /// <summary>A count the file only states (states, event indicators) does not set memory aside for two billion of them.</summary>
        [Fact]
        public void ACountOfStatesThatCannotBeIsRefused()
        {
            foreach (string count in new[] { "numberOfEventIndicators", "numberOfContinuousStates" })
                Assert.Contains(count, Told.Of(Assert.Throws<InvalidDataException>(() => FmuDescription.Parse(Xml.Replace("guid=", count + "='2000000000' guid=")))).English);
        }

        /// <summary>An FMU of a few megabytes that unpacks to a disk's worth is refused before it is written.</summary>
        [Fact]
        public void AnFmuThatSwellsIsRefused()
        {
            string before = FmuArchive.CacheRoot;
            FmuArchive.CacheRoot = Path.Combine(TestTempFolder.Run, "fmu-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                using var ms = new MemoryStream();
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    using (var x = zip.CreateEntry("modelDescription.xml").Open()) x.Write(Encoding.UTF8.GetBytes(Xml));
                    var zeros = new byte[1 << 20];
                    for (int k = 0; k < 12; k++)
                    {
                        using var s = zip.CreateEntry("resources/" + k + ".bin", CompressionLevel.Fastest).Open();
                        for (int i = 0; i < 100; i++) s.Write(zeros);
                    }
                }

                byte[] fmu = ms.ToArray();
                Assert.Throws<InvalidDataException>(() => FmuArchive.Open(fmu));
                // of this FMU: the tests that run beside this one unpack theirs into the same place
                string mine = string.Concat(System.Security.Cryptography.SHA256.HashData(fmu).Take(10).Select(b => b.ToString("x2")));
                Assert.True(!Directory.Exists(FmuArchive.CacheRoot) || Directory.GetDirectories(FmuArchive.CacheRoot, mine + "*").Length == 0);
            }
            finally
            {
                FmuArchive.CacheRoot = before;
            }
        }

        /// <summary>What sweeps the temporary files may leave the marker and take the rest: the FMU is unpacked again, not refused for ever.</summary>
        [Fact]
        public void AnFmuWhoseUnpackedFilesWereSweptIsUnpackedAgain()
        {
            string before = FmuArchive.CacheRoot;
            FmuArchive.CacheRoot = Path.Combine(TestTempFolder.Run, "fmu-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                using var ms = new MemoryStream();
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    using (var x = zip.CreateEntry("modelDescription.xml").Open()) x.Write(Encoding.UTF8.GetBytes(Xml));
                    using (var x = zip.CreateEntry("resources/table.csv").Open()) x.Write(Encoding.UTF8.GetBytes("1,2"));
                }

                string folder = FmuArchive.Open(ms.ToArray()).Folder;
                foreach (string gone in new[] { "modelDescription.xml", "resources/table.csv" })
                {
                    File.Delete(Path.Combine(folder, gone));
                    var again = FmuArchive.Open(ms.ToArray());
                    Assert.Equal(folder, again.Folder);
                    Assert.True(File.Exists(Path.Combine(again.Folder, gone)));
                }

                // one that cannot be replaced (its library is loaded) is left alone, and the FMU opens beside it
                File.Delete(Path.Combine(folder, "resources/table.csv"));
                using (File.Open(Path.Combine(folder, "modelDescription.xml"), FileMode.Open, FileAccess.Read, FileShare.Read))
                    Assert.True(File.Exists(Path.Combine(FmuArchive.Open(ms.ToArray()).Folder, "resources", "table.csv")));
            }
            finally
            {
                FmuArchive.CacheRoot = before;
            }
        }

        private static readonly Lazy<byte[]> Fault = new Lazy<byte[]>(() => FmuTests.Build("fault"));

        /// <summary>The part of the misbehaving FMU in a circuit of its own: 1 V on its input, its output through 1 kΩ to that.</summary>
        private static (AnalogSimulator Sim, FmuBlock Block, double Output) Run(int mode, int steps, params (string Key, string Value)[] set)
        {
            var part = FmuImport.ToCustomPart(Fault.Value);
            var lib = new PartLibrary();
            StandardParts.Register(lib);
            Assert.True(part.Register(lib));
            var sch = new Schematic();
            var u1 = sch.AddPart(lib, part.Id, new GridPoint(0, 0));
            u1.Parameters["mode"] = mode.ToString();
            foreach (var (key, value) in set) u1.Parameters[key] = value;
            var v1 = sch.AddPart(lib, "dc-source", new GridPoint(-30, 0));
            v1.Parameters["voltage"] = "1";
            var rl = sch.AddPart(lib, "resistor", new GridPoint(30, 0));
            void Net(SchematicPart p, string pin, string net)
            {
                var pd = lib.Get(p.PartId).FindPin(pin)!;
                sch.Labels.Add(new NetLabel { Name = net, Position = p.Transform(pd.X, pd.Y) });
            }

            var pins = part.Definition!.Pins.Select(p => p.Name).ToList();
            Net(v1, "+", "IN");
            Net(v1, "-", "GND");
            Net(u1, pins[0], "IN");
            Net(u1, pins[1], "OUT");
            Net(u1, pins[2], "GND");
            Net(rl, "A", "OUT");
            Net(rl, "B", "IN");
            var compiled = CircuitCompiler.Compile(sch, lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            for (int i = 0; i < steps; i++) sim.Step(0.001);
            return (sim, compiled.Circuit.Devices.OfType<FmuBlock>().Single(), compiled.PinVoltage(sim, rl.RefDes, "A"));
        }

        /// <summary>[fmu-pin] An input called "ref" beside the reference pin REF, a parameter "k" beside "K": each is its own.</summary>
        [MsvcFact]
        public void SignalsThatDifferByCaseAreTheirOwn()
        {
            var part = FmuImport.ToCustomPart(Fault.Value);
            Assert.Equal(new[] { "ref", "y", "REF_2" }, part.Definition!.Pins.Select(p => p.Name));
            Assert.Equal(new[] { "mode", "k", "K_2", "fmu.step" }, part.Definition.Parameters.Select(p => p.Key));
            Assert.Equal("K", part.Definition.Parameters[2].Label);
            var (_, block, output) = Run(0, 10, ("k", "2"), ("K_2", "0.5"));
            using (block) Assert.Equal(2.5, output, 2);   // 2 × 1 V + 0.5, through 1 Ω against 1 kΩ
        }

        /// <summary>
        /// What an FMU prints does not end the run: with its printf between the host's answers the simulation stopped; what it logs keeps
        /// coming past its 200th message.
        /// </summary>
        [SandboxFact]
        public void AnFmuMayPrintAndLogWhatItWants()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            foreach (int mode in new[] { 1, 2, 3 })
            {
                var (sim, block, output) = Run(mode, 100);
                using (block)
                {
                    Assert.IsType<SandboxedFmuInstance>(block.Instance);
                    Assert.False(block.IsFailed, block.FailureReasonEnglish);
                    Assert.Equal(1, output, 3);
                    Assert.InRange(sim.Time, 0.0999, 0.1001);
                    var said = block.Instance.Messages;
                    // what it prints comes through a pipe read beside the run: on a busy computer it is there a while after the step
                    string? last = mode == 1 ? "at 0.05 s" : mode == 3 ? "the last step" : null;
                    bool Came() { lock (said) return last == null || said.Any(m => m.Contains(last)); }
                    System.Threading.SpinWait.SpinUntil(Came, TimeSpan.FromSeconds(30));
                    lock (said)
                    {
                        Assert.InRange(said.Count, 0, 200);
                        if (mode == 1) Assert.Contains(said, m => m.Contains("at 0.05 s"));   // a line not ended yet (2) comes when it is
                        if (mode == 3) Assert.Contains("the last step", said[^1]);
                    }
                }
            }
        }

        /// <summary>From 20 ms on it gives no number, an error, a fatal error; or it refuses its start: it stops, with why, and its process ends as it should.</summary>
        [SandboxTheory]
        [InlineData(4, "its output 'y' is not a number")]
        [InlineData(5, "fmi2DoStep error")]
        [InlineData(6, "fmi2DoStep fatal error")]
        [InlineData(7, "fmi2ExitInitializationMode error")]
        public void AnFmuThatSaysItCannotGoOnStopsAlone(int mode, string says)
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var (sim, block, output) = Run(mode, 50);
            Assert.True(block.IsFailed);
            Assert.Equal(1, output, 3);
            Assert.InRange(sim.Time, 0.0499, 0.0501);
            var told = Assert.Single(sim.DrainEvents(), e => e.Code == EventCodes.FmuFailed);
            Assert.Contains(says, told.English);
            using var process = System.Diagnostics.Process.GetProcessById(((SandboxedFmuInstance)block.Instance).ProcessId);
            _ = process.Handle;
            block.Dispose();
            Assert.True(process.WaitForExit(5000));
            Assert.Equal(0, process.ExitCode);   // nothing was called that the standard forbids after an error
        }
    }
}
