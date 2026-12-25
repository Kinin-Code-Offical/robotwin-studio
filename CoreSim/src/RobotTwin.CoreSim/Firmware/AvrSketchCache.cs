using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// [avr-basliksiz] An Uno's or a Nano's sketch built for a host without the app: compiled with arduino-cli as the app
    /// compiles it (the app's bundled one and its AVR core when installed, see <see cref="ArduinoCli.Find"/>), the HEX kept
    /// by the board and the sketch's text, and a sketch that failed remembered with its first error so it is not compiled
    /// again for nothing. A board whose code came as source only sat idle in the headless runs and the experiments, with
    /// nothing saying why.
    /// </summary>
    public static class AvrSketchCache
    {
        /// <summary>Where builds are kept: %LOCALAPPDATA%/RobotWin/build/avr.</summary>
        public static string DefaultRoot => Esp32.Esp32SketchCache.DefaultRoot;

        /// <summary>How long one build may take (the first on a computer also unpacks the core's tools).</summary>
        public static TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(5);

        [ThreadStatic]
        private static string? _lastError;

        /// <summary>Why the last build on this thread gave no HEX (no compiler, the sketch's first error); null after one that did.</summary>
        public static string? LastError => _lastError;

        /// <summary>
        /// A builder for <see cref="Automation.RunnerOptions.AvrBuilder"/>: (sketch, FQBN) → its Intel HEX, or null.
        /// <paramref name="cli"/>: the arduino-cli to use (null: found as the app finds it); <paramref name="fromPath"/>:
        /// whether installed ones and the PATH's may be used.
        /// </summary>
        public static Func<string, string, string?> Builder(string? root = null, string? cli = null, bool fromPath = true, IReadOnlyList<string>? libraryRoots = null) =>
            (source, fqbn) => Build(source, fqbn, root ?? DefaultRoot, ArduinoCli.Find(cli, fromPath), libraryRoots ?? Esp32.Esp32SketchCache.DefaultLibraryRoots);

        public static string? Build(string source, string fqbn, string root, string? cli, IReadOnlyList<string> libraryRoots)
        {
            _lastError = null;
            if (cli == null)
            {
                _lastError = "arduino-cli was not found: install RobotWin Studio with its Arduino compiler, or give one (ROBOTWIN_ARDUINO_CLI, --arduino-cli)";
                return null;
            }

            var libs = libraryRoots.Where(Directory.Exists).ToList();
            string stamp = string.Join("|", libs.Select(l => l + ":" + LibraryStamp(l)));
            string dir = Path.Combine(root, "avr", FirmwareSource.HashOf(fqbn + "\n" + cli + "\n" + stamp + "\n" + source));
            string hexPath = Path.Combine(dir, "sketch.hex"), failed = Path.Combine(dir, "build.failed");
            try
            {
                bool Known(out string? hex)
                {
                    hex = BuildLock.ReadMark(hexPath);
                    if (hex == null) _lastError = BuildLock.ReadMark(failed);
                    return hex != null || _lastError != null;
                }

                if (Known(out var cached)) return cached;
                using var alone = BuildLock.Take(dir);
                if (Known(out cached)) return cached;   // [ayni-derleme] another window or run built it meanwhile
                var build = ArduinoCli.Compile(cli, source, fqbn, Timeout, libraries: libs);
                if (build.Success && build.Hex != null)
                {
                    BuildLock.WriteWhole(hexPath, build.Hex);
                    return build.Hex;
                }

                var error = build.Diagnostics.FirstOrDefault(d => d.Severity == "error") ?? build.Diagnostics.FirstOrDefault();
                _lastError = error == null ? "the build failed"
                    : error.Line > 0 ? error.File + ":" + error.Line + ": " + error.Message : error.Message;
                if (!build.Log.Contains("timed out")) BuildLock.WriteWhole(failed, _lastError);   // a slow first build is tried again
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                _lastError = ex.Message;
                return null;
            }
        }

        /// <summary>A library folder's state: its libraries and their newest change (one installed or updated builds afresh).</summary>
        private static string LibraryStamp(string folder)
        {
            try
            {
                var dirs = Directory.GetDirectories(folder);
                long newest = dirs.Length == 0 ? 0 : dirs.Max(d => Directory.GetLastWriteTimeUtc(d).Ticks);
                return dirs.Length + "-" + newest;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return "?";
            }
        }
    }
}
