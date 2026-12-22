using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Firmware.Esp32;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d8-7] Breakpoints in the sketches that run built for this computer (the ESP32's fast mode, the Pico, the STM32
    /// boards): each line of the sketch tells the runtime where it is, a task reaching a breakpoint's line stops there, and
    /// the whole run (circuit, mechanics, the other boards) stops at that very instant with it.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddDebugMethods()
        {
            Add("debug.breakpoints", "{board?, lines: [line | {file?: name | integer, line}]} → {board, breakpoints[{file, line}], supported} — file: a tab's name or index (the main .ino is 0); kept over reboots; [] clears", p =>
            {
                var (b, esp) = FastBoard(J.Str(p, "board"), "debug.breakpoints");
                var codes = new System.Collections.Generic.List<int>();
                if (p?["lines"] is JsonArray lines)
                {
                    foreach (var item in lines)
                    {
                        int file = 0, line;
                        if (item is JsonObject o)
                        {
                            line = (int)J.Num(o, "line", 0);
                            var f = o["file"];
                            if (f is JsonValue v && v.TryGetValue(out double index)) file = (int)index;
                            else if (f is JsonValue s && s.TryGetValue(out string? name) && name != null) file = TabIndex(b, name);
                        }
                        else line = item is JsonValue n && n.TryGetValue(out double d) ? (int)d : 0;

                        if (line < 1 || line >= 100000) throw ApiException.BadParam("lines", "line numbers from 1");
                        if (file < 0 || file > 20000) throw ApiException.BadParam("file", "a tab of the sketch");
                        codes.Add(Esp32CoSimulation.BreakCode(file, line));
                    }
                }
                else throw ApiException.BadParam("lines", "an array of lines");

                esp.SetBreakpoints(codes);
                return DebugState(b, esp);
            });
            Add("debug.state", "{board?} → {board, halted, file, line, time, breakpoints[], supported} — where the sketch stands", p =>
            {
                var (b, esp) = FastBoard(J.Str(p, "board"), "debug.state");
                return DebugState(b, esp);
            });
            Add("debug.continue", "{board?, run_s=0} → state — the stopped sketch goes on; with run_s the run goes on until it stops again or that much time passed", p =>
            {
                var (b, esp) = FastBoard(J.Str(p, "board"), "debug.continue");
                esp.Continue();
                RunUntilBreak(J.Num(p, "run_s", 0));
                return DebugState(b, esp);
            });
            Add("debug.step", "{board?, max_s=1} → state — goes on to the next line any task of the sketch reaches (the run steps until then)", p =>
            {
                var (b, esp) = FastBoard(J.Str(p, "board"), "debug.step");
                if (!esp.StepLine())
                    throw new ApiException(ApiException.Unsupported, "debug.step: the sketch was built before breakpoints; build it again");
                RunUntilBreak(J.Num(p, "max_s", 1));
                return DebugState(b, esp);
            });
        }

        /// <summary>Steps the run until a sketch stops or <paramref name="seconds"/> of simulated time passed.</summary>
        private void RunUntilBreak(double seconds)
        {
            if (seconds <= 0) return;
            if (seconds > 600) throw ApiException.BadParam("run_s", "0 … 600 s");
            var r = R;
            double done = 0;
            while (done < seconds - 1e-12 && r.BreakBoard == null && !r.Halted)
            {
                double ran = r.Step(Math.Min(0.01, seconds - done));
                if (ran <= 0 && r.BreakBoard == null) break;
                done += ran;
            }
        }

        private static JsonObject DebugState(BoardInfo b, Esp32CoSimulation esp)
        {
            var o = new JsonObject
            {
                ["board"] = b.RefDes,
                ["halted"] = esp.BreakHalted,
                ["supported"] = esp.BreaksSupported,
                ["breakpoints"] = new JsonArray(esp.Breakpoints.Select(c => (JsonNode)new JsonObject { ["file"] = c / 100000, ["line"] = c % 100000 }).ToArray()),
            };
            if (esp.BreakHalted)
            {
                o["file"] = esp.BreakPlace.File;
                o["line"] = esp.BreakPlace.Line;
                o["time"] = esp.BreakTime;
            }

            return o;
        }

        /// <summary>The board's sketch built for this computer (the fast mode): an ESP32, a Pico or an STM32 board.</summary>
        private (BoardInfo Board, Esp32CoSimulation Esp) FastBoard(string? board, string method)
        {
            var r = R;
            var b = board != null ? r.ResolveBoard(board) : r.Boards.FirstOrDefault(x => x.Esp32 is Esp32CoSimulation)
                ?? throw new ApiException(ApiException.Unsupported, method + ": no board runs a sketch built for this computer (an ESP32 in the fast mode, a Pico, an STM32 board)");
            if (b.Esp32 is not Esp32CoSimulation esp)
                throw new ApiException(ApiException.Unsupported, method + $": {b.RefDes} does not run a sketch built for this computer (an Uno's or a Nano's code is debugged on the Code page)");
            return (b, esp);
        }

        /// <summary>A tab's index in the build: the main .ino is 0, the other .ino files of its folder follow by name.</summary>
        private static int TabIndex(BoardInfo b, string name)
        {
            string main = b.Firmware;
            if (string.Equals(name, "sketch.ino", StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileName(main), name, StringComparison.OrdinalIgnoreCase)) return 0;
            string? dir = string.IsNullOrEmpty(main) ? null : Path.GetDirectoryName(Path.GetFullPath(main));
            if (dir == null || !Directory.Exists(dir)) throw ApiException.BadParam("file", "a tab of the sketch (or its index)");
            var tabs = Directory.GetFiles(dir, "*.ino").OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(main), StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName).ToList();
            int i = tabs.FindIndex(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase));
            if (i < 0) throw ApiException.Missing("tab", name, b.RefDes);
            return i + 1;
        }
    }
}
