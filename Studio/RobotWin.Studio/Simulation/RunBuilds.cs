using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotWin.Studio.Firmware;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [devre-kosucu] What every run of the app's pages takes from the app: the solver's settings, where the built-in programs lie, and the
    /// boards' sketches built by the app's compilers (a world's run and a circuit's alike).
    /// </summary>
    internal static class RunBuilds
    {
        /// <param name="log">Hears when a real-chip build that was started for the run has ended (on another thread).</param>
        /// <param name="time">The run's present, for that line.</param>
        public static RunnerOptions Options(PartLibrary library, Action<SimLogEntry> log, Func<double> time)
        {
            var settings = AppSettings.Current;
            return new RunnerOptions
            {
                Library = library,
                MaxStep = settings.MaxStep,
                RelTol = settings.RelTol,
                EnableDamage = settings.EnableDamage,
                FirmwareFile = SimulationSession.ResolveFirmwarePath,   // [lang] the built-in examples in the language shown
                Esp32Builder = source => FastBuild(source, false),
                Rp2040Builder = source => FastBuild(source, true),
                AvrBuilder = Automation.StudioApiHost.BuildAvr,
                Esp32HardwareBuilder = ChipBuild,
                Esp32HardwareMissing = (board, source, fastFailed) => ChipBuildMissing(board, source, fastFailed, log, time)
            };
        }

        /// <summary>A sketch's build for the fast mode, its reason known when it failed before (not built again for nothing).</summary>
        private static string? FastBuild(string source, bool rp2040)
        {
            if (ArduinoCompiler.FailedEsp32FastBuild(rp2040 ? ArduinoCompiler.PicoKey(source) : source) is not { } why)
                return rp2040 ? Automation.StudioApiHost.BuildRp2040(source) : Automation.StudioApiHost.BuildEsp32(source);
            Esp32SketchCache.ReportError(why);
            return null;
        }

        /// <summary>[esp32hw] A sketch's real-chip build, when there is one.</summary>
        private static (byte[] Elf, byte[]? Image)? ChipBuild(string source)
        {
            if (ArduinoCompiler.CachedEsp32Hardware(source) is not { } built) return null;
            try
            {
                return (System.IO.File.ReadAllBytes(built.Elf), built.Merged != null ? System.IO.File.ReadAllBytes(built.Merged) : null);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                return null;   // built anew
            }
        }

        /// <summary>
        /// [esp32hw] A sketch without its real-chip build: it is built in the background, and the log says when that ends (the
        /// next run uses it), or it failed and why. Null without Espressif's toolchain, and where neither way builds it.
        /// </summary>
        private static Told? ChipBuildMissing(BoardInfo board, string source, bool fastFailed, Action<SimLogEntry> log, Func<double> time)
        {
            var inv = CultureInfo.InvariantCulture;
            if (ArduinoCompiler.FailedEsp32HardwareBuild(source) is { } failed)
            {
                string why = ArduinoCompiler.FirstError(failed);
                return fastFailed ? null : new Told(string.Format(inv, Esp32Parts.HardwareModeBuildFailed, why),
                    "Hardware-compatible mode: the real chip's build failed: " + why + ". This board runs in fast mode; it is built again when the sketch changes.");
            }

            if (!ArduinoCompiler.Esp32ToolchainInstalled) return null;
            ArduinoCompiler.WhenEsp32HardwareBuilt(source, r => log(BuildEnded(board.Name, r, time())));
            string fast = Esp32SketchCache.LastError ?? "?";
            return fastFailed
                ? new Told(string.Format(inv, Esp32Parts.FastModeFallbackBuilding, fast),
                    "Fast mode cannot build this sketch (" + fast + "); it is being built for the real chip (the first build can take minutes). Start the run again when that ends: the board opens in hardware-compatible mode.")
                : new Told(Esp32Parts.HardwareModeBuilding,
                    "Hardware-compatible mode: the sketch is being built for the real chip (the first build can take minutes). This run is in fast mode; the log says when the build ends.");
        }

        /// <summary>[esp32hw] The log line for a background real-chip build that ended while the board ran in the fast mode.</summary>
        private static SimLogEntry BuildEnded(string where, BuildResult r, double time) =>
            new SimLogEntry(time, where, r.Success
                ? string.Format(CultureInfo.InvariantCulture, Esp32Parts.HardwareModeBuilt, r.Duration.TotalSeconds.ToString("0", CultureInfo.InvariantCulture))
                : string.Format(CultureInfo.InvariantCulture, Esp32Parts.HardwareModeBuildFailed, ArduinoCompiler.FirstError(r)),
                r.Success ? AnalogEventKind.StateChange : AnalogEventKind.Warning);

        /// <summary>
        /// [k17] [avr-basliksiz] A board's sketch that has no build yet: what builds it, on any thread, so the start finds it built; null when
        /// there is nothing to build. The source and the key are made as the runner makes them (SimRunner.AttachEsp32, BuildAvrSketch).
        /// </summary>
        /// <param name="firmware">The board's code as its project keeps it.</param>
        public static Action? Unbuilt(PartDefinition board, IReadOnlyDictionary<string, string> parameters, RobotTwin.CoreSim.Formats.FirmwareSource? firmware)
        {
            string? target = ArduinoCompiler.FqbnFor(board.Id);
            if (target == null) return null;
            string? source = firmware?.Bundle();
            if (!ArduinoCompiler.IsHalModel(target))
            {
                if (firmware == null || firmware.Hex != null || string.IsNullOrWhiteSpace(source)) return null;
                return () => Automation.StudioApiHost.BuildAvr(source!, target);
            }

            bool rp2040 = ArduinoCompiler.IsRp2040(target) || ArduinoCompiler.IsStm32(target);
            if (string.IsNullOrWhiteSpace(source) && parameters.TryGetValue("firmware", out var fw))
            {
                var path = SimulationSession.ResolveFirmwarePath(fw);
                if (path != null && System.IO.File.Exists(path)) source = System.IO.File.ReadAllText(path);
            }

            if (string.IsNullOrWhiteSpace(source) || (!rp2040 && Esp32Parts.IsHardwareMode(parameters))) return null;
            if (rp2040 && Rp2040Parts.IsPicoW(board.Id)) source = ArduinoCompiler.PicoWSource(source!);
            if (Stm32Parts.Board(board.Id) is { } stm) source = ArduinoCompiler.Stm32Source(source!, stm);
            string key = rp2040 ? ArduinoCompiler.PicoKey(source!) : source!;
            if (ArduinoCompiler.CachedEsp32Dll(key) != null || ArduinoCompiler.FailedEsp32FastBuild(key) != null) return null;
            return () => ArduinoCompiler.CompileEsp32(source!, rp2040);
        }
    }
}
