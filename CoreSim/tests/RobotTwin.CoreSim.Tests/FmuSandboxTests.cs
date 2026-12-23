using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Fmi;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>Runs where MSVC builds the test FMUs and the headless program (the FMUs' host) is built.</summary>
    public sealed class SandboxFactAttribute : FactAttribute
    {
        public SandboxFactAttribute()
        {
            if (RobotTwin.CoreSim.Firmware.Esp32.Esp32Toolchain.FindVcVars(null) == null) Skip = "MSVC kurulu değil.";
            else if (!File.Exists(FmuSandboxTests.Host)) Skip = "RobotWin.Headless derlenmemiş.";
        }
    }

    /// <summary>
    /// [kurulum-arm64] Runs on Windows on ARM where MSVC's x64 cross compiler and the x64 FMU host (ROBOTWIN_HEADLESS_X64,
    /// the ARM64 check publishes it) are there.
    /// </summary>
    public sealed class X64HostFactAttribute : FactAttribute
    {
        public X64HostFactAttribute()
        {
            if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64) Skip = "Yalnız ARM64'te.";
            else if (FmuSandboxTests.X64VcVars == null) Skip = "MSVC'nin x64 derleyicisi yok.";
            else if (SandboxedFmuInstance.FindHost(System.Runtime.InteropServices.Architecture.X64) == null) Skip = "x64 FMU sunucusu yok (ROBOTWIN_HEADLESS_X64).";
        }
    }

    /// <summary>
    /// [e-ayri-surec] An FMU in a process of its own: it gives what it gives in this process, and when its binary crashes
    /// that FMU stops — its outputs let go, the event fmu_crashed — while the circuit and this process go on.
    /// </summary>
    public sealed class FmuSandboxTests
    {
        private readonly ITestOutputHelper _out;

        public FmuSandboxTests(ITestOutputHelper output) => _out = output;

        /// <summary>[kurulum-arm64] MSVC's environment for x64 code beside this machine's own (the ARM64 host's cross compiler).</summary>
        internal static string? X64VcVars =>
            RobotTwin.CoreSim.Firmware.Esp32.Esp32Toolchain.FindVcVars(null) is { } own && Path.Combine(Path.GetDirectoryName(own)!, "vcvarsarm64_amd64.bat") is var x64 && File.Exists(x64) ? x64 : null;

        /// <summary>
        /// [kurulum-arm64] On Windows on ARM an FMU with only an x64 binary cannot be loaded here: it runs in the x64 FMU host,
        /// emulated, and gives what the same FMU built for ARM64 gives in this process.
        /// </summary>
        [X64HostFact]
        public void AnX64FmuRunsInTheX64HostOnArm64()
        {
            var native = FmuArchive.Open(FmuTests.Build("lowpass"));
            var emulated = FmuArchive.Open(FmuTests.Build("lowpass", vcvars: X64VcVars));
            Assert.Equal(System.Runtime.InteropServices.Architecture.Arm64, FmuArchive.MachineOf(native.BinaryPath!));
            Assert.Null(emulated.BinaryPath);
            Assert.Equal(System.Runtime.InteropServices.Architecture.X64, FmuArchive.MachineOf(emulated.BinaryFor(System.Runtime.InteropServices.Architecture.X64)!));
            Assert.True(FmuInstance.NeedsX64Host(emulated));
            var u = native.Description.Find("u")!;
            var y = native.Description.Find("y")!;
            using var here = FmuInstance.Open(native, "here");
            using var apart = FmuInstance.OpenForCircuit(emulated, "apart");
            var sandboxed = Assert.IsType<SandboxedFmuInstance>(apart);
            Assert.NotEqual(Process.GetCurrentProcess().Id, sandboxed.ProcessId);
            here.Initialise(0);
            apart.Initialise(0);
            for (int k = 0; k < 50; k++)
            {
                here.Set(u, 1.0);
                apart.Set(u, 1.0);
                here.Step(0.001);
                apart.Step(0.001);
                Assert.Equal(here.Get(y), apart.Get(y), 12);
            }

            _out.WriteLine($"x64 host {SandboxedFmuInstance.FindHost(System.Runtime.InteropServices.Architecture.X64)}: y = {apart.Get(y):R}");
        }

        internal static string Host => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "RobotWin.Headless", "Release", "net10.0",
            OperatingSystem.IsWindows() ? "RobotWin.Headless.exe" : "RobotWin.Headless"));

        [SandboxFact]
        public void AProfileWithoutALowFolderGetsOneLabelledLow()
        {
            // a CI runner's profile has no %LOCALAPPDATA%\Temp\Low: without one the sandboxes ran at the caller's level
            if (!SandboxSecurity.Supported) return;
            string dir = Path.Combine(Path.GetTempPath(), "rw-low-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.True(SandboxSecurity.MakeLowFolder(dir));
                Assert.Equal(0x1000, SandboxSecurity.LabelLevel(dir));
                Assert.True(SandboxSecurity.MakeLowFolder(dir));   // again on one that is there
                Assert.NotNull(SandboxSecurity.LowTemp);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [SandboxFact]
        public void AnFmuInItsOwnProcessGivesWhatItGivesHere()
        {
            SandboxedFmuInstance.HostPath = Host;
            var bytes = FmuTests.Build("lowpass");
            var fmu = FmuArchive.Open(bytes);
            var u = fmu.Description.Find("u")!;
            var y = fmu.Description.Find("y")!;
            using var here = new Fmu2Instance(fmu, "here");
            using var apart = new SandboxedFmuInstance(fmu, bytes, "apart");
            Assert.NotEqual(Process.GetCurrentProcess().Id, apart.ProcessId);
            // [e-ayri-surec] its process at low integrity and in a job holding its memory
            Assert.Equal(0x1000, apart.IntegrityLevel);
            Assert.Equal(SandboxedFmuInstance.MemoryLimitMb, apart.JobMemoryLimitMb, 6);
            Assert.True(SandboxSecurity.IntegrityLevel(Process.GetCurrentProcess()) >= 0x2000);   // this one stays as it was (medium, high when elevated)
            here.Initialise(0);
            apart.Initialise(0);
            for (int k = 0; k < 50; k++)
            {
                here.Set(u, 1.0);
                apart.Set(u, 1.0);
                here.Step(0.001);
                apart.Step(0.001);
                Assert.Equal(here.Get(y), apart.Get(y));
            }

            Assert.Equal(here.Time, apart.Time, 12);
        }

        [SandboxFact]
        public void ACrashingFmuStopsAloneAndTheCircuitGoesOn()
        {
            SandboxedFmuInstance.HostPath = Host;
            var bytes = FmuTests.Build("crash");
            var fmu = FmuArchive.Open(bytes);
            var d = fmu.Description;
            var c = new AnalogCircuit();
            int input = c.Node("in"), output = c.Node("out");
            c.Add(new VoltageSource("V1", input, AnalogCircuit.Ground, 1.0));
            c.Add(new Resistor("RL", output, AnalogCircuit.Ground, 1000));
            var block = c.Add(new FmuBlock("U1", new SandboxedFmuInstance(fmu, bytes, "U1"), AnalogCircuit.Ground,
                new[] { (d.Find("u")!, input) }, new[] { (d.Find("y")!, output) }, new Dictionary<string, double>()));
            using (block)
            {
                var sim = new AnalogSimulator(c);
                sim.Initialize(InitialState.OperatingPoint);
                double before = 0;
                for (int i = 0; i < 100; i++)
                {
                    sim.Step(0.001);
                    if (i == 40) before = sim.NodeVoltage(output);
                }

                _out.WriteLine($"out {before:0.000} V at 40 ms, {sim.NodeVoltage(output):0.000} V at 100 ms; {string.Join(" | ", block.Instance.Messages)}");
                Assert.True(before > 0.1, "it ran before it crashed");
                Assert.True(block.IsFailed);
                Assert.Equal(EventCodes.FmuCrashed, block.FailureCode);
                Assert.Equal(0, sim.NodeVoltage(output), 3);   // its output let go
                Assert.InRange(sim.Time, 0.0999, 0.1001);       // the circuit went on to the end
                var crash = Assert.Single(sim.DrainEvents(), e => e.Code == EventCodes.FmuCrashed);
                _out.WriteLine(crash.Message + "\n" + crash.English);
                Assert.Contains("FMU'nun süreci 'step' sırasında kapandı (çıkış kodu 0x", crash.Message);   // each text in one language
                Assert.Contains("the FMU's process ended during 'step' (exit code 0x", crash.English);
            }
        }
    }
}
