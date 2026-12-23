using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>The programs of a world's boards as the app needs them: built before the start and in the background, their states on the boards, the debugger.</summary>
    public sealed partial class WorldSession
    {
        /// <summary>A sketch's build for the fast mode, its reason known when it failed before (not built again for nothing).</summary>
        private static string? FastBuild(string source, bool rp2040)
        {
            if (Firmware.ArduinoCompiler.FailedEsp32FastBuild(rp2040 ? Firmware.ArduinoCompiler.PicoKey(source) : source) is not { } why)
                return rp2040 ? Automation.StudioApiHost.BuildRp2040(source) : Automation.StudioApiHost.BuildEsp32(source);
            Esp32SketchCache.ReportError(why);
            return null;
        }

        /// <summary>[esp32hw] A sketch's real-chip build, when there is one.</summary>
        private static (byte[] Elf, byte[]? Image)? ChipBuild(string source)
        {
            if (Firmware.ArduinoCompiler.CachedEsp32Hardware(source) is not { } built) return null;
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
        private Told? ChipBuildMissing(BoardInfo board, string source, bool fastFailed)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (Firmware.ArduinoCompiler.FailedEsp32HardwareBuild(source) is { } failed)
            {
                string why = Firmware.ArduinoCompiler.FirstError(failed);
                return fastFailed ? null : new Told(string.Format(inv, Esp32Parts.HardwareModeBuildFailed, why),
                    "Hardware-compatible mode: the real chip's build failed: " + why + ". This board runs in fast mode; it is built again when the sketch changes.");
            }

            if (!Firmware.ArduinoCompiler.Esp32ToolchainInstalled) return null;
            Firmware.ArduinoCompiler.WhenEsp32HardwareBuilt(source, r => AddLog(SimulationSession.BuildEnded(board.Name, r, Time)));
            string fast = Esp32SketchCache.LastError ?? "?";
            return fastFailed
                ? new Told(string.Format(inv, Esp32Parts.FastModeFallbackBuilding, fast),
                    "Fast mode cannot build this sketch (" + fast + "); it is being built for the real chip (the first build can take minutes). Start the run again when that ends: the board opens in hardware-compatible mode.")
                : new Told(Esp32Parts.HardwareModeBuilding,
                    "Hardware-compatible mode: the sketch is being built for the real chip (the first build can take minutes). This run is in fast mode; the log says when the build ends.");
        }

        /// <summary>The run's boards at its start: how each one's program fared, and those that run in the debugger's hands.</summary>
        private void FollowBoards()
        {
            _boardStates.Clear();   // [u9]
            foreach (var board in _run!.Boards)
            {
                bool avr = board.Mcu == "atmega328p";
                switch (board.State)
                {
                    case BoardInfo.Runs: SetBoardState(board.ObjectId, "çalışıyor", "run"); break;
                    case BoardInfo.NoCode: SetBoardState(board.ObjectId, "kod yok", "idle"); break;
                    case BoardInfo.BuildFailed: SetBoardState(board.ObjectId, avr ? "derlenmedi" : "derleme hatası", avr ? "idle" : "fault"); break;
                    case BoardInfo.LoadFailed: SetBoardState(board.ObjectId, "yazılım yüklenemedi", "fault"); break;
                    case BoardInfo.StartFailed: SetBoardState(board.ObjectId, "başlatılamadı", "fault"); break;
                }

                if (board.Avr != null) Firmware.FirmwareDebugger.Register(this, DebugKeyOf(board), board.Name, board.Avr, board.Program!, () => Time, Resume);   // [debug]
                else if (board.Esp32 is Esp32CoSimulation fast) Firmware.FirmwareDebugger.RegisterFast(this, DebugKeyOf(board), board.Name, fast, board.Program!, () => Time, Resume);   // [d8-7]
                else if (board.Esp32 is Esp32EmulatedBoard chip)
                {
                    Firmware.FirmwareDebugger.RegisterChip(this, DebugKeyOf(board), board.Name, chip, () => Time, Resume);   // [d8-9]
                    AddLog(new SimLogEntry(0, board.Name, Esp32Parts.HardwareModeRunning, RobotTwin.CoreSim.Analog.AnalogEventKind.StateChange));
                }
            }
        }

        /// <summary>
        /// [k25] Where each running sketch on a world object runs: "sandbox" (its own process in an AppContainer: no network,
        /// none of the user's files), "process" (its own process, the sandbox could not be made), "app" (in the app's own
        /// process, with its rights) or "emulator" (the chip's own instructions on the emulator, not native code). Empty
        /// while the world is not running.
        /// </summary>
        public List<(string RefDes, string Where)> SketchPlaces(string objectId)
        {
            var list = new List<(string, string)>();
            if (_run == null) return list;
            foreach (var board in _run.Boards)
            {
                if (board.ObjectId != objectId) continue;
                string refDes = board.InnerRefDes.Length > 0 ? board.InnerRefDes : objectId;
                if (board.Esp32 is Esp32CoSimulation esp) list.Add((refDes, esp.Isolation switch { Esp32Isolation.Sandbox => "sandbox", Esp32Isolation.Process => "process", _ => "app" }));
                else if (board.Esp32 is Esp32EmulatedBoard) list.Add((refDes, "emulator"));
            }

            return list;
        }

        /// <summary>[debug] The code page's key for a board of this world (its breakpoints are kept under it).</summary>
        private string DebugKeyOf(BoardInfo prog)
        {
            var world = World!;
            var o = world.Find(prog.ObjectId);
            if (o == null) return "w:" + prog.ObjectId;
            if (world.IsAssembly && o.ProjectRef is { } pr) return "p:" + pr.Substring(pr.IndexOf('/') + 1);   // [assembly] a Montaj runs its project's boards
            if (o.Kind == WorldObjectKind.Board && world.FindDesign(o.DesignId) is { } design)
            {
                if (world.IsAssembly && design.Package.Schematic.ProjectId is { Length: > 0 } pid && world.SourceOf(pid) != null) return "p:" + prog.InnerRefDes;
                var first = world.Objects.FirstOrDefault(x => x.DesignId == o.DesignId) ?? o;
                return "d:" + first.Id + ":" + prog.InnerRefDes;
            }

            return "w:" + o.Id;
        }

        /// <summary>
        /// [avr-basliksiz] The world's Uno and Nano sketches that came as source only and are not in the build cache: built
        /// before the start, off the window's thread, as the HAL-model sketches are.
        /// </summary>
        public List<(string Where, string Source, string Fqbn)> UnbuiltAvrSketches(WorldDocument world, Func<WorldCable, double> cableLength)
        {
            var list = new List<(string, string, string)>();
            WorldCircuit circuit;
            try
            {
                circuit = WorldCompiler.Compile(world.ForRun(), _library, cableLength);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                return list;   // the start says why
            }

            foreach (var prog in circuit.Programmables)
            {
                string? target = Firmware.ArduinoCompiler.FqbnFor(prog.Definition.Id);
                if (target == null || Firmware.ArduinoCompiler.IsHalModel(target) || prog.Firmware == null || prog.Firmware.Hex != null || string.IsNullOrWhiteSpace(prog.Firmware.Source)) continue;
                var o = world.Find(prog.ObjectId);
                list.Add(((o?.Name ?? prog.ObjectId) + " " + prog.InnerRefDes, prog.Firmware.Bundle(), target));
            }

            return list;
        }

        /// <summary>
        /// [k17] The fast-mode sketches of a world not built yet (ESP32, Pico, STM32), as (where, source, rp2040): built before
        /// the start, off the window's thread, so pressing Run no longer freezes the app while a compiler works. The source and
        /// key are made as the runner makes them (SimRunner.AttachEsp32); a board in the hardware mode builds its own way and is left out.
        /// </summary>
        public List<(string Where, string Source, bool Rp2040)> UnbuiltSketches(WorldDocument world, Func<WorldCable, double> cableLength)
        {
            var list = new List<(string, string, bool)>();
            WorldCircuit circuit;
            try
            {
                circuit = WorldCompiler.Compile(world.ForRun(), _library, cableLength);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                return list;   // the start says why
            }

            foreach (var prog in circuit.Programmables)
            {
                string? target = Firmware.ArduinoCompiler.FqbnFor(prog.Definition.Id);
                if (!Firmware.ArduinoCompiler.IsHalModel(target)) continue;
                bool rp2040 = Firmware.ArduinoCompiler.IsRp2040(target) || Firmware.ArduinoCompiler.IsStm32(target);
                string? source = prog.Firmware?.Bundle();
                if (string.IsNullOrWhiteSpace(source) && prog.Parameters.TryGetValue("firmware", out var fw))
                {
                    var path = SimulationSession.ResolveFirmwarePath(fw);
                    if (path != null && System.IO.File.Exists(path)) source = System.IO.File.ReadAllText(path);
                }

                if (string.IsNullOrWhiteSpace(source) || (!rp2040 && Esp32Parts.IsHardwareMode(prog.Parameters))) continue;
                var stmBoard = Stm32Parts.Board(prog.Definition.Id);
                if (rp2040 && Rp2040Parts.IsPicoW(prog.Definition.Id)) source = Firmware.ArduinoCompiler.PicoWSource(source!);
                if (stmBoard != null) source = Firmware.ArduinoCompiler.Stm32Source(source!, stmBoard);
                string key = rp2040 ? Firmware.ArduinoCompiler.PicoKey(source!) : source!;
                if (Firmware.ArduinoCompiler.CachedEsp32Dll(key) != null || Firmware.ArduinoCompiler.FailedEsp32FastBuild(key) != null) continue;
                var o = world.Find(prog.ObjectId);
                list.Add(((o?.Name ?? prog.ObjectId) + " " + prog.InnerRefDes, source!, rp2040));
            }

            return list;
        }

        private readonly Dictionary<string, (string Text, string Kind)> _boardStates = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// [u9] How a board object's code fared at the start, while the world runs: çalışıyor (run), kod yok (idle), derleme
        /// hatası / yazılım yüklenemedi / başlatılamadı (fault). A board of several chips shows its worst. A board without code
        /// no longer looks as if it ran: only the event log said so.
        /// </summary>
        public (string Text, string Kind)? BoardState(string objectId) =>
            State != SimState.Stopped && _boardStates.TryGetValue(objectId, out var s) ? s : ((string, string)?)null;

        private void SetBoardState(string objectId, string text, string kind)
        {
            static int Rank(string k) => k == "fault" ? 3 : k == "idle" ? 2 : 1;
            if (_boardStates.TryGetValue(objectId, out var old) && Rank(old.Kind) >= Rank(kind)) return;
            _boardStates[objectId] = (text, kind);
        }
    }
}
