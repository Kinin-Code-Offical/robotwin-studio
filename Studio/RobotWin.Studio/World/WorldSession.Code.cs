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
        /// [k17] [avr-basliksiz] The world's sketches that have no build yet: built before the start, off the window's thread, so pressing
        /// Run no longer freezes the app while a compiler works. A board in the hardware mode builds its own way and is left out.
        /// </summary>
        public List<(string Where, Action Build)> UnbuiltSketches(WorldDocument world, Func<WorldCable, double> cableLength)
        {
            var list = new List<(string, Action)>();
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
                if (RunBuilds.Unbuilt(prog.Definition, prog.Parameters, prog.Firmware) is { } build)
                    list.Add(((world.Find(prog.ObjectId)?.Name ?? prog.ObjectId) + " " + prog.InnerRefDes, build));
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
