using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [esp32-headless] The fast mode's build for a host without the app: an ESP32's (or a Pico's) sketch compiled with
    /// MSVC (g++ on Linux) against the simulation's Arduino HAL into a DLL (a program), kept by the sketch's text, the HAL, the ABI and the libraries
    /// it uses, and a sketch that failed remembered with its first error so it is not compiled again for nothing. Only the
    /// app built them before: the headless tool, so Python and MCP, ran every ESP32 board without its code even where the
    /// compiler is installed.
    /// </summary>
    public static class Esp32SketchCache
    {
        /// <summary>Where builds are kept: %LOCALAPPDATA%/RobotWin/build.</summary>
        public static string DefaultRoot =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobotWin", "build");

        /// <summary>Installed Arduino libraries a sketch may include: the app's library folder and arduino-cli's sketchbook.</summary>
        public static IReadOnlyList<string> DefaultLibraryRoots => new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RobotWinStudio", "Arduino", "libraries"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Arduino", "libraries"),
        };

        [ThreadStatic]
        private static string? _lastError;

        /// <summary>Why the last build on this thread gave no DLL (no compiler, the sketch's first error); null after one that did.</summary>
        public static string? LastError => _lastError;

        /// <summary>
        /// [derleme-nedeni] A host that builds with a builder of its own (<see cref="Automation.ApiHostOptions.Esp32Builder"/>)
        /// says here why it gave no DLL, on the thread it was asked on, and null when it gave one: the board's event then
        /// carries the reason instead of "did not build" alone.
        /// </summary>
        public static void ReportError(string? why)
        {
            _lastError = string.IsNullOrWhiteSpace(why) ? null : why;
            _lastDiagnostics = null;
        }

        [ThreadStatic]
        private static List<CompilerDiagnostic>? _lastDiagnostics;

        /// <summary>
        /// [ai-yazilim-dongusu] Every message of the last failed build on this thread (errors, warnings, notes), each by the
        /// sketch's file, line and column (the preprocessor's #line points them at the .ino); kept beside the failed build so a
        /// cached failure gives them again. Empty when the build did not reach the compiler.
        /// </summary>
        public static IReadOnlyList<CompilerDiagnostic> LastDiagnostics => (IReadOnlyList<CompilerDiagnostic>?)_lastDiagnostics ?? Array.Empty<CompilerDiagnostic>();

        private static void WriteDiagnostics(string path, IEnumerable<CompilerDiagnostic> list) =>
            File.WriteAllLines(path, list.Select(d => string.Join("\t", Path.GetFileName(d.File), d.Line.ToString(CultureInfo.InvariantCulture),
                d.Column.ToString(CultureInfo.InvariantCulture), d.Severity.ToString(), d.Code, d.Message.Replace('\t', ' ').Replace('\n', ' '))), new UTF8Encoding(false));

        private static List<CompilerDiagnostic> ReadDiagnostics(string path)
        {
            var list = new List<CompilerDiagnostic>();
            if (!File.Exists(path)) return list;
            foreach (var line in File.ReadAllLines(path))
            {
                var f = line.Split('\t');
                if (f.Length < 6) continue;
                list.Add(new CompilerDiagnostic
                {
                    File = f[0], Line = int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int l) ? l : 0,
                    Column = int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) ? c : 0,
                    Severity = Enum.TryParse<CompilerSeverity>(f[3], out var sev) ? sev : CompilerSeverity.Error, Code = f[4], Message = f[5],
                });
            }

            return list;
        }

        /// <summary>A builder for <see cref="Automation.RunnerOptions.Esp32Builder"/> (or the Pico's): the DLL's path, or null.</summary>
        public static Func<string, string?> Builder(string? root = null, IReadOnlyList<string>? libraryRoots = null, string target = "esp32") =>
            source => Build(source, root ?? DefaultRoot, libraryRoots ?? DefaultLibraryRoots, target);

        public static string? Build(string source, string root, IReadOnlyList<string> libraryRoots, string target = "esp32")
        {
            _lastError = null;
            _lastDiagnostics = null;
            string libs = Esp32SketchCompiler.LibraryStamp(source, libraryRoots);
            string dir = Path.Combine(root, target, "abi" + Esp32CoSimulation.AbiVersion + "-" + FirmwareSource.HashOf(target + "\n" + source)
                + "-h" + Esp32SketchCompiler.ShimStamp + Esp32SketchCompiler.BoardStamp(source) + (libs.Length > 0 ? "-l" + libs : string.Empty));
            string marker = Path.Combine(dir, "build.path"), failed = Path.Combine(dir, "fast.failed");
            bool Known(out string? dll)
            {
                dll = BuildLock.ReadMark(marker)?.Trim();
                if (dll != null && File.Exists(dll)) return true;
                dll = null;
                if (BuildLock.ReadMark(failed) is not { } why) return false;
                _lastError = why;
                _lastDiagnostics = ReadDiagnostics(failed + ".tsv");
                return true;
            }

            if (Known(out var cached)) return cached;
            if (!Esp32SketchCompiler.IsToolchainAvailable)
            {
                _lastError = Esp32SketchCompiler.MissingToolchain.English;
                return null;
            }

            try
            {
                using var alone = BuildLock.Take(dir);
                if (Known(out cached)) return cached;   // [ayni-derleme] another window or run built it meanwhile
                string sketchDir = Path.Combine(dir, "sketch");
                if (Directory.Exists(sketchDir)) Directory.Delete(sketchDir, true);
                Directory.CreateDirectory(sketchDir);
                string main = Path.Combine(sketchDir, "sketch.ino");
                var compiler = new Esp32SketchCompiler(null, Path.Combine(root, "shim")) { Target = target };
                bool first = true;
                foreach (var (path, content) in FirmwareSource.Unbundle(compiler.ForBoard(source)))
                {
                    string full = first ? main : Path.GetFullPath(Path.Combine(sketchDir, path.Replace('/', Path.DirectorySeparatorChar)));
                    first = false;
                    if (!full.StartsWith(Path.GetFullPath(sketchDir), StringComparison.OrdinalIgnoreCase)) continue;   // a path climbing out is not written
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    File.WriteAllText(full, content, new UTF8Encoding(false));
                }

                compiler.LibraryRoots.AddRange(libraryRoots);
                var build = compiler.Compile(main, Path.Combine(dir, "out"));
                if (build.Success && build.DllPath != null && File.Exists(build.DllPath))
                {
                    BuildLock.WriteWhole(marker, build.DllPath);
                    return build.DllPath;
                }

                var error = build.Diagnostics.FirstOrDefault(d => d.Severity == CompilerSeverity.Error);
                _lastError = error != null ? Path.GetFileName(error.File) + ":" + error.Line + ": " + error.Message : "the build failed";
                _lastDiagnostics = build.Diagnostics.ToList();
                WriteDiagnostics(failed + ".tsv", _lastDiagnostics);
                BuildLock.WriteWhole(failed, _lastError);
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                _lastError = ex.Message;
                return null;
            }
        }
    }
}
