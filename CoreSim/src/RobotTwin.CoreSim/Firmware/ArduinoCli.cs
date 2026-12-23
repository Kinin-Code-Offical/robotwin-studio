using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>[ai-yazilim-dongusu] One message of a build: where (the sketch's own file, line, column), how bad, what.</summary>
    public sealed class BuildDiagnostic
    {
        public string File { get; set; } = string.Empty;
        public int Line { get; set; }
        public int Column { get; set; }

        /// <summary>error, warning or note.</summary>
        public string Severity { get; set; } = "error";

        public string Message { get; set; } = string.Empty;
    }

    /// <summary>[ai-yazilim-dongusu] What a build gave: the code (Intel HEX), its size, and every message by place.</summary>
    public sealed class SketchBuild
    {
        public bool Success { get; set; }
        public string? Hex { get; set; }
        public List<BuildDiagnostic> Diagnostics { get; } = new List<BuildDiagnostic>();
        public long FlashBytes { get; set; } = -1;
        public long RamBytes { get; set; } = -1;
        public string Log { get; set; } = string.Empty;
        public TimeSpan Took { get; set; }
    }

    /// <summary>
    /// [ai-yazilim-dongusu] An AVR board's sketch built with arduino-cli without the app: found as the app finds it (the one
    /// given, ROBOTWIN_ARDUINO_CLI, the one beside the program in tools/arduino, then one on the PATH), the sketch written to
    /// a folder of its own, compiled for the board, the HEX read back and GCC's messages parsed to their file, line and column.
    /// </summary>
    public static class ArduinoCli
    {
        public static string? Find(string? given = null, bool fromPath = true)
        {
            string exe = Environment.OSVersion.Platform == PlatformID.Win32NT ? "arduino-cli.exe" : "arduino-cli";
            foreach (var c in new[] { given, Environment.GetEnvironmentVariable("ROBOTWIN_ARDUINO_CLI"), Path.Combine(AppContext.BaseDirectory, "tools", "arduino", exe) })
                if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return Path.GetFullPath(c!);
            if (!fromPath) return null;
            // [avr-basliksiz] the installed app's compiler (per user, then for all users), then installed ones as the app looks
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            foreach (var c in new[]
                     {
                         Path.Combine(local, "Programs", "RobotWin Studio", "tools", "arduino", exe),
                         Path.Combine(programs, "RobotWin Studio", "tools", "arduino", exe),
                         Path.Combine(programs, "Arduino CLI", exe),
                         Path.Combine(local, "Programs", "Arduino CLI", exe),
                     })
                if (local.Length > 0 && programs.Length > 0 && File.Exists(c)) return c;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim('"'), exe);
                    if (dir.Length > 0 && File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException)
                {
                }
            }

            return null;
        }

        /// <summary>The board's FQBN from its part (arduino-uno → arduino:avr:uno); null for one arduino-cli does not build here.</summary>
        public static string? FqbnFor(string partId) => partId switch
        {
            "arduino-uno" => "arduino:avr:uno",
            "arduino-nano" => "arduino:avr:nano",
            _ => null,
        };

        private static readonly Regex Gcc = new Regex(@"^(?<file>.+?):(?<line>\d+):(?<col>\d+): (?<sev>fatal error|error|warning|note): (?<msg>.*)$", RegexOptions.CultureInvariant);
        private static readonly Regex Flash = new Regex(@"Sketch uses (\d+) bytes", RegexOptions.CultureInvariant);
        private static readonly Regex Ram = new Regex(@"Global variables use (\d+) bytes", RegexOptions.CultureInvariant);

        /// <summary>GCC's messages in a build's log, each by its file's name within the sketch.</summary>
        public static List<BuildDiagnostic> Parse(string log, string? sketchDir = null)
        {
            var list = new List<BuildDiagnostic>();
            // without a folder, every file by its own name ("/" would make "/tmp/x/a.h" read "tmp/x/a.h")
            string? root = sketchDir == null ? null : sketchDir.Replace('\\', '/').TrimEnd('/') + "/";
            foreach (var raw in log.Replace("\r\n", "\n").Split('\n'))
            {
                var m = Gcc.Match(raw.Trim());
                if (!m.Success) continue;
                string file = m.Groups["file"].Value.Replace('\\', '/');
                if (root != null && file.StartsWith(root, StringComparison.OrdinalIgnoreCase)) file = file.Substring(root.Length);
                else file = file.Substring(file.LastIndexOf('/') + 1);
                list.Add(new BuildDiagnostic
                {
                    File = file,
                    Line = int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture),
                    Column = int.Parse(m.Groups["col"].Value, CultureInfo.InvariantCulture),
                    Severity = m.Groups["sev"].Value == "fatal error" ? "error" : m.Groups["sev"].Value,
                    Message = m.Groups["msg"].Value.Trim(),
                });
            }

            return list;
        }

        /// <summary>
        /// [avr-basliksiz] The data folder (cores, library list) of the app's bundled compiler: its writable copy the app keeps
        /// when it is installed for all users, otherwise the folder beside it; null for any other arduino-cli (it keeps its own).
        /// </summary>
        public static string? BundledData(string cli)
        {
            string? beside = Path.GetDirectoryName(Path.GetFullPath(cli));
            if (beside == null || !Directory.Exists(Path.Combine(beside, "data", "packages"))) return null;
            string copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobotWinStudio", "arduino-data");
            return Directory.Exists(Path.Combine(copy, "packages")) && !CanWrite(Path.Combine(beside, "data")) ? copy : Path.Combine(beside, "data");
        }

        private static bool CanWrite(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".rw-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// Builds a sketch for a board (its text: one .ino, or a <see cref="Formats.FirmwareSource.Bundle"/> of its files);
        /// a build that failed has its messages, not an exception. <paramref name="libraries"/>: folders of installed
        /// libraries the sketch may include, as the app gives its own.
        /// </summary>
        public static SketchBuild Compile(string cli, string source, string fqbn, TimeSpan timeout, CancellationToken cancel = default, IEnumerable<string>? libraries = null)
        {
            var result = new SketchBuild();
            var watch = Stopwatch.StartNew();
            string work = Path.Combine(Path.GetTempPath(), "robotwin-build-" + Guid.NewGuid().ToString("N"));
            string sketchDir = Path.Combine(work, "sketch"), outDir = Path.Combine(work, "out"), temp = Path.Combine(work, "tmp");
            try
            {
                Directory.CreateDirectory(sketchDir);
                Directory.CreateDirectory(outDir);
                Directory.CreateDirectory(temp);
                bool first = true;
                string root = Path.GetFullPath(sketchDir) + Path.DirectorySeparatorChar;
                foreach (var (path, content) in Formats.FirmwareSource.Unbundle(source))   // [avr-basliksiz] every file of the sketch
                {
                    string full = first ? Path.Combine(sketchDir, "sketch.ino") : Path.GetFullPath(Path.Combine(sketchDir, path.Replace('/', Path.DirectorySeparatorChar)));
                    first = false;
                    if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // a path climbing out is not written
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    File.WriteAllText(full, content, new UTF8Encoding(false));
                }

                var psi = new ProcessStartInfo(cli)
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                };
                foreach (var a in new[] { "compile", "--fqbn", fqbn, "--output-dir", outDir, "--warnings", "default", "--no-color", sketchDir }) psi.ArgumentList.Add(a);
                foreach (var lib in libraries ?? Enumerable.Empty<string>())
                {
                    if (!Directory.Exists(lib)) continue;
                    psi.ArgumentList.Add("--libraries");
                    psi.ArgumentList.Add(lib);
                }

                // [kosut-derleme] A temporary folder of its own: Arduino's ctags takes its scratch file's name from the clock, so of
                // several builds started together about one in three found the name taken and ended with "exit status 1".
                foreach (var name in new[] { "TMP", "TEMP", "TMPDIR" }) psi.Environment[name] = temp;
                if (BundledData(cli) is { } data)   // [avr-basliksiz] the bundled compiler runs on its own cores, as in the app
                {
                    psi.Environment["ARDUINO_DIRECTORIES_DATA"] = data;
                    psi.Environment["ARDUINO_DIRECTORIES_DOWNLOADS"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobotWinStudio", "arduino-downloads");
                }
                var log = new StringBuilder();
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (_, e) =>
                    {
                        if (e.Data != null) lock (log) log.AppendLine(e.Data);
                    };
                    p.ErrorDataReceived += (_, e) =>
                    {
                        if (e.Data != null) lock (log) log.AppendLine(e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    bool done = false;
                    while (!done && !cancel.IsCancellationRequested && watch.Elapsed < timeout) done = p.WaitForExit(100);
                    if (!done)
                    {
                        try
                        {
#if NETSTANDARD2_1
                            p.Kill();
#else
                            p.Kill(true);   // the compiler's own children (avr-gcc) with it
#endif
                        }
                        catch (InvalidOperationException)
                        {
                        }

                        p.WaitForExit(5000);
                        lock (log) log.AppendLine(cancel.IsCancellationRequested ? "cancelled" : "timed out after " + timeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
                    }
                    else p.WaitForExit();   // the output read to its end

                    result.Success = done && p.ExitCode == 0;
                }

                result.Log = log.ToString();
                result.Diagnostics.AddRange(Parse(result.Log, sketchDir));
                if (Flash.Match(result.Log) is { Success: true } f) result.FlashBytes = long.Parse(f.Groups[1].Value, CultureInfo.InvariantCulture);
                if (Ram.Match(result.Log) is { Success: true } r) result.RamBytes = long.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture);
                string hex = Path.Combine(outDir, "sketch.ino.hex");
                if (result.Success && File.Exists(hex)) result.Hex = File.ReadAllText(hex);
                else result.Success = false;
                if (!result.Success && result.Diagnostics.Count == 0)
                    result.Diagnostics.Add(new BuildDiagnostic { File = "sketch.ino", Message = result.Log.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "the build failed" });
            }
            finally
            {
                result.Took = watch.Elapsed;
                try
                {
                    Directory.Delete(work, true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return result;
        }
    }
}
