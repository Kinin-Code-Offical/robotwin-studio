using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-yazilim-dongusu] A board's sketch built and loaded through the API, for an agent that changes the code, builds it,
    /// tests it in the world (scenarios, an experiment's junit.xml) and changes it again: an AVR board's with arduino-cli, its
    /// messages by file, line and column; an ESP32's, a Pico's or an STM32's by the run's own builder when the world starts.
    /// A build that fails is an answer (ok false, the messages), not an error.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddFirmwareMethods()
        {
            Add("firmware.build", "{board?, source | path (.ino), fqbn?, apply=true, timeout_s=300} → {ok, board, fqbn, diagnostics:[{file, line, column, severity, message}], flash_bytes, ram_bytes, applied, took_s} — compiles the sketch and loads it (resets)", BuildFirmware);
        }

        private JsonNode BuildFirmware(JsonObject? p)
        {
            var r = R;
            var board = r.ResolveBoard(J.Str(p, "board"));
            string? source = J.Str(p, "source");
            if (J.Str(p, "path") is { } path)
            {
                path = SafePath(path, ".ino");
                if (!File.Exists(path)) throw ApiException.Missing("file", path);
                source = File.ReadAllText(path);
            }

            if (string.IsNullOrWhiteSpace(source)) throw ApiException.BadParam("source", "the sketch's text (source) or a .ino file (path)");
            bool apply = J.Bool(p, "apply", true);
            double timeout = J.Num(p, "timeout_s", 5, 3600) ?? 300;
            if (SimRunner.IsHalModelPart(board.PartId)) return BuildByTheRun(r, board, source!, apply);

            string fqbn = J.Str(p, "fqbn") ?? ArduinoCli.FqbnFor(board.PartId)
                ?? throw ApiException.BadParam("fqbn", board.PartId + " has no board name for arduino-cli: give fqbn (arduino:avr:uno …)");
            string cli = ArduinoCli.Find(_host.ArduinoCli, _host.ArduinoCliFromPath) ?? throw new ApiException(ApiException.Unsupported,
                "arduino-cli was not found: install it with its arduino:avr core, or give its path (the headless tool's --arduino-cli, ROBOTWIN_ARDUINO_CLI)", "no_toolchain", null);
            SketchBuild build;
            try
            {
                build = Cancellable(token => ArduinoCli.Compile(cli, source!, fqbn, TimeSpan.FromSeconds(timeout), token));
            }
            catch (OperationCanceledException)
            {
                return new JsonObject { ["ok"] = false, ["cancelled"] = true };
            }

            bool applied = false;
            if (build.Success && apply && build.Hex != null)
            {
                r.FirmwareOverrides[board.RefDes] = build.Hex;
                // a board of the world keeps its new code: a reset, a snapshot's restore and an experiment's copies run it too
                if (r is WorldRunner w && w.World.Find(board.ObjectId) is { } o && string.Equals(o.PartId, board.PartId, StringComparison.OrdinalIgnoreCase))
                    o.Firmware = new FirmwareSource { BoardRefDes = board.RefDes, Target = fqbn, FileName = "sketch.ino", Source = source!, Hex = build.Hex, BuiltAt = DateTime.UtcNow };
                r.Reset();
                applied = true;
            }

            var answer = Answer(board, build.Success, build.Diagnostics, applied);
            answer["fqbn"] = fqbn;
            answer["flash_bytes"] = build.FlashBytes >= 0 ? build.FlashBytes : null;
            answer["ram_bytes"] = build.RamBytes >= 0 ? build.RamBytes : null;
            answer["took_s"] = J.N(build.Took.TotalSeconds);
            if (!build.Success) answer["log"] = build.Log.Length > 4000 ? build.Log.Substring(build.Log.Length - 4000) : build.Log;
            return answer;
        }

        private static JsonObject Answer(BoardInfo board, bool ok, System.Collections.Generic.IEnumerable<BuildDiagnostic> diagnostics, bool applied) => new JsonObject
        {
            ["ok"] = ok,
            ["board"] = board.RefDes,
            ["diagnostics"] = new JsonArray(diagnostics.Select(d => (JsonNode)new JsonObject
            {
                ["file"] = d.File, ["line"] = d.Line, ["column"] = d.Column, ["severity"] = d.Severity, ["message"] = d.Message,
            }).ToArray()),
            ["applied"] = applied,
        };

        /// <summary>
        /// An ESP32's, a Pico's or an STM32's sketch: given to its board in the world, which the run builds as it starts (as the
        /// app does); whether it built comes from the run's own message.
        /// </summary>
        private JsonNode BuildByTheRun(SimRunner r, BoardInfo board, string source, bool apply)
        {
            if (!(r is WorldRunner w) || !(w.World.Find(board.ObjectId) is { } o) || !string.Equals(o.PartId, board.PartId, StringComparison.OrdinalIgnoreCase))
                throw new ApiException(ApiException.Unsupported, board.RefDes + " (" + board.PartId + ") builds as its world starts: a board placed in a world takes its sketch this way", "unsupported", "board");
            if (!apply) throw ApiException.BadParam("apply", board.PartId + "'s sketch is built by the run itself: it builds only when loaded (apply true)");
            var old = o.Firmware;
            o.Firmware = new FirmwareSource { BoardRefDes = board.RefDes, Target = old?.Target ?? "esp32:esp32:esp32", FileName = old?.FileName ?? "sketch.ino", Source = source };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            r.Reset();
            var failed = r.EventsSince(0).Where(e => e.Code == EventCodes.FirmwareBuildFailed && (e.Source == board.Name || e.Source == board.RefDes || e.Source.StartsWith(board.ObjectId, StringComparison.OrdinalIgnoreCase))).ToList();
            // [ai-yazilim-dongusu] the compiler's own messages by file, line and column when the build reached it; the run's sentence otherwise (no compiler, no builder)
            var messages = failed.Count > 0 && Firmware.Esp32.Esp32SketchCache.LastDiagnostics is { Count: > 0 } said
                ? said.Select(d => new BuildDiagnostic
                {
                    File = System.IO.Path.GetFileName(d.File), Line = d.Line, Column = d.Column,
                    Severity = d.Severity == Firmware.Esp32.CompilerSeverity.Error ? "error" : d.Severity == Firmware.Esp32.CompilerSeverity.Warning ? "warning" : "note",
                    Message = d.Code.Length > 0 ? d.Code + ": " + d.Message : d.Message,
                }).ToList()
                : failed.Select(e => new BuildDiagnostic { File = "sketch.ino", Message = e.English.Length > 0 ? e.English : e.Message }).ToList();
            var answer = Answer(board, failed.Count == 0, messages, true);
            answer["took_s"] = J.N(watch.Elapsed.TotalSeconds);
            return answer;
        }
    }
}
