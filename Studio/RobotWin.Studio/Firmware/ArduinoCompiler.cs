using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using RobotWin.Studio.Editor;

namespace RobotWin.Studio.Firmware
{
    public sealed class BuildResult
    {
        public bool Success { get; set; }
        public string? Hex { get; set; }

        /// <summary>[debug] The ELF avr-gcc wrote beside the HEX (line tables and variables for the debugger).</summary>
        public byte[]? Elf { get; set; }
        public List<CodeDiagnostic> Diagnostics { get; } = new List<CodeDiagnostic>();
        public string Log { get; set; } = string.Empty;
        public TimeSpan Duration { get; set; }
        public int FlashBytes { get; set; } = -1;
        public int FlashMax { get; set; } = -1;
        public int RamBytes { get; set; } = -1;
        public int RamMax { get; set; } = -1;

        /// <summary>[esp32hw] Where a hardware build's images are (sketch.ino.bin, .merged.bin, .elf …).</summary>
        public string? OutputFolder { get; set; }
    }

    /// <summary>
    /// Builds Arduino sketches with the official toolchain through arduino-cli
    /// (avr-gcc for Uno/Nano). The emulator then runs the produced Intel HEX.
    /// </summary>
    public static partial class ArduinoCompiler
    {
        public static string BuildRoot { get; } =
            Path.Combine(RobotWin.Studio.Shell.UserDirs.Local, "RobotWinStudio", "Build");

        private static string LocalAppData => RobotWin.Studio.Shell.UserDirs.Local;

        /// <summary>[setup] The Arduino compiler that comes with the app: arduino-cli with the AVR core and the library list.</summary>
        public static string BundledCli => Path.Combine(AppContext.BaseDirectory, "tools", "arduino", "arduino-cli.exe");

        private static string BundledDataSource => Path.Combine(AppContext.BaseDirectory, "tools", "arduino", "data");

        public static bool IsBundled(string? cli) =>
            cli != null && string.Equals(Path.GetFullPath(cli), Path.GetFullPath(BundledCli), StringComparison.OrdinalIgnoreCase);

        /// <summary>Where the arduino-cli in use keeps its cores and library list (headers for completion, the library index).</summary>
        public static string DataFolder => IsBundled(FindCli()) && Directory.Exists(BundledDataSource)
            ? _bundledData ?? BundledDataSource
            : Path.Combine(LocalAppData, "Arduino15");

        private static string? _bundledData;
        private static readonly object BundledGate = new object();

        /// <summary>
        /// The bundled compiler's data folder, writable (installing a library or updating the list writes there): in place
        /// when the app's folder is writable (the per-user install, the portable app), otherwise copied once per app
        /// version to %LOCALAPPDATA%\RobotWinStudio\arduino-data.
        /// </summary>
        private static string BundledData()
        {
            lock (BundledGate)
            {
                if (_bundledData != null) return _bundledData;
                string src = BundledDataSource;
                if (CanWrite(src)) return _bundledData = src;
                string copy = Path.Combine(LocalAppData, "RobotWinStudio", "arduino-data");
                string stamp = Path.Combine(copy, ".robotwin-version");
                string version = typeof(ArduinoCompiler).Assembly.GetName().Version?.ToString() ?? "?";
                if (!File.Exists(stamp) || File.ReadAllText(stamp) != version)
                {
                    if (Directory.Exists(copy)) Directory.Delete(copy, true);
                    CopyDirectory(src, copy);
                    File.WriteAllText(stamp, version);
                }

                return _bundledData = copy;
            }
        }

        private static bool CanWrite(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".rw-write-test");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void CopyDirectory(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), true);
        }

        /// <summary>The bundled compiler runs on its own data (cores, library list); a compiler of the user's keeps theirs.</summary>
        private static void UseBundledData(ProcessStartInfo psi, string cli)
        {
            if (!IsBundled(cli)) return;
            psi.Environment["ARDUINO_DIRECTORIES_DATA"] = BundledData();
            psi.Environment["ARDUINO_DIRECTORIES_DOWNLOADS"] = Path.Combine(LocalAppData, "RobotWinStudio", "arduino-downloads");
        }

        /// <summary>
        /// Locates arduino-cli.exe: the one chosen in Settings, the one that comes with the app, then an installed one
        /// (Arduino CLI folders, winget, PATH).
        /// </summary>
        public static string? FindCli()
        {
            string custom = Shell.AppSettings.Current.ArduinoCliPath;
            if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom)) return custom;
            if (File.Exists(BundledCli)) return BundledCli;
            var candidates = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Arduino CLI", "arduino-cli.exe"),
                Path.Combine(RobotWin.Studio.Shell.UserDirs.Local, "Programs", "Arduino CLI", "arduino-cli.exe"),
                Path.Combine(RobotWin.Studio.Shell.UserDirs.Local, "Microsoft", "WinGet", "Links", "arduino-cli.exe")
            };
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
            {
                if (!string.IsNullOrWhiteSpace(dir)) candidates.Add(Path.Combine(dir.Trim(), "arduino-cli.exe"));
            }

            return candidates.FirstOrDefault(File.Exists);
        }

        /// <summary>Fully qualified board name for a board part, or null when it is not an AVR Arduino.</summary>
        public static string? FqbnFor(string partId) => partId switch
        {
            "arduino-uno" => "arduino:avr:uno",
            "arduino-nano" => "arduino:avr:nano",
            "esp32-devkitc" or "esp32-devkit-v1" => Esp32Target,
            "rpi-pico" => Rp2040Target,   // [rp2040]
            "rpi-pico-w" => Rp2040WTarget,   // [pico-w]
            "stm32-bluepill" => Stm32Target,   // [stm32]
            "stm32-nucleo-f401re" => Stm32NucleoF401Target,   // [stm32]
            _ => null
        };

        /// <summary>[stm32] Target name of the STM32 Blue Pill: the same HAL model, built as an STM32's (STM32duino's names).</summary>
        public const string Stm32Target = "stm32-hal";

        /// <summary>[stm32] Target name of the NUCLEO-F401RE: the same HAL model, built as that board's (its variant's names).</summary>
        public const string Stm32NucleoF401Target = "stm32-nucleo-f401re-hal";

        public static bool IsStm32(string? target) => target == Stm32Target || target == Stm32NucleoF401Target;

        /// <summary>[stm32] The STM32 board of a target (a Blue Pill for any other).</summary>
        public static RobotTwin.CoreSim.Design.Stm32Board Stm32BoardOf(string? target) =>
            target == Stm32NucleoF401Target ? RobotTwin.CoreSim.Design.Stm32Parts.NucleoF401RE : RobotTwin.CoreSim.Design.Stm32Parts.BluePill;

        /// <summary>[stm32] An STM32 sketch as it is built: its board's marker first (its own cache), unless it has one.</summary>
        public static string Stm32Source(string source, RobotTwin.CoreSim.Design.Stm32Board? board = null) =>
            RobotTwin.CoreSim.Design.Stm32Parts.BoardOfSource(source) != null ? source : (board ?? RobotTwin.CoreSim.Design.Stm32Parts.BluePill).Marker + source;

        /// <summary>[rp2040] Target name of the Raspberry Pi Pico: its sketch runs against the same HAL model, built as an RP2040's.</summary>
        public const string Rp2040Target = "rp2040-hal";

        /// <summary>[pico-w] The Pico W: the same model and HAL, its sketch with Arduino-Pico's Pico W names (LED_BUILTIN 64, Wi-Fi).</summary>
        public const string Rp2040WTarget = "rp2040w-hal";

        public static bool IsRp2040(string? target) => target == Rp2040Target || target == Rp2040WTarget;

        /// <summary>[pico-w] A Pico W's sketch as it is built: <see cref="RobotTwin.CoreSim.Design.Rp2040Parts.PicoWMarker"/> first.</summary>
        public static string PicoWSource(string source) =>
            source.StartsWith(RobotTwin.CoreSim.Design.Rp2040Parts.PicoWMarker, StringComparison.Ordinal) ? source : RobotTwin.CoreSim.Design.Rp2040Parts.PicoWMarker + source;

        /// <summary>[rp2040] A board whose sketch runs natively on the HAL model (an ESP32's fast mode, a Pico).</summary>
        public static bool IsHalModel(string? target) => IsEsp32(target) || IsRp2040(target) || IsStm32(target);

        /// <summary>[rp2040] The build cache's key of a Pico's sketch (apart from the same text built for an ESP32).</summary>
        public static string PicoKey(string source) => "rp2040\n" + source;

        /// <summary>Target name of ESP32 boards: the sketch runs natively against the Arduino-ESP32 HAL model.</summary>
        public const string Esp32Target = "esp32-hal";

        public static bool IsEsp32(string? target) => target == Esp32Target;

        /// <summary>
        /// [libs] Where installed Arduino libraries are: the ones installed from the Kütüphane page and arduino-cli's
        /// sketchbook (Belgeler\Arduino\libraries, where "Kur ve ekle" puts them). Uno / Nano builds get them from
        /// arduino-cli, ESP32 builds compile the ones a sketch includes with it.
        /// </summary>
        public static IReadOnlyList<string> LibraryRoots => new[]
        {
            RobotWin.Studio.Libraries.LibraryManager.ArduinoFolder,
            Path.Combine(RobotWin.Studio.Shell.UserDirs.Documents, "Arduino", "libraries")
        }.Concat(SessionLibraryRoots).ToList();

        /// <summary>Library folders for this run only (snapshots use a temporary one, never the user's).</summary>
        internal static readonly List<string> SessionLibraryRoots = new List<string>();

        // [radio] The HAL ABI version is part of the cache key: DLLs built for an older ABI are rebuilt, not loaded.
        // [libs] So are the libraries it uses: installing or updating one rebuilds the sketch.
        private static string Esp32Dir(string source)
        {
            string libs = RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler.LibraryStamp(source, LibraryRoots);
            // The HAL's own stamp too: the DLL links the HAL in, so a changed HAL rebuilds the sketch.
            return Path.Combine(BuildRoot, "esp32", "abi" + RobotTwin.CoreSim.Firmware.Esp32.Esp32CoSimulation.AbiVersion + "-" + FirmwareHash(source)
                + "-h" + RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler.ShimStamp + RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler.BoardStamp(source) + (libs.Length > 0 ? "-l" + libs : string.Empty));
        }

        private static string FirmwareHash(string source) => RobotTwin.CoreSim.Formats.FirmwareSource.HashOf(source);

        /// <summary>The cached native build of an ESP32 sketch, or null when it has not been built yet.</summary>
        public static string? CachedEsp32Dll(string source)
        {
            string? dll = RobotTwin.CoreSim.Firmware.BuildLock.ReadMark(Path.Combine(Esp32Dir(source), "build.path"))?.Trim();
            return File.Exists(dll) ? dll : null;
        }

        /// <summary>
        /// [esp32hw] Why the fast mode could not build this source (its first error), when it tried with the same HAL and
        /// libraries before: the board then runs the real-chip build instead, without compiling again for nothing.
        /// </summary>
        public static string? FailedEsp32FastBuild(string source)
        {
            return RobotTwin.CoreSim.Firmware.BuildLock.ReadMark(Path.Combine(Esp32Dir(source), "fast.failed"));
        }

        /// <summary>Builds an ESP32 sketch with MSVC (Visual Studio C++ tools) into a DLL; reuses an earlier build of the same source.</summary>
        public static BuildResult CompileEsp32(string source, bool rp2040 = false)
        {
            var result = new BuildResult();
            var watch = Stopwatch.StartNew();
            string key = rp2040 ? PicoKey(source) : source;   // [rp2040] built apart from the same text for an ESP32
            bool Cached()
            {
                if (CachedEsp32Dll(key) is not { } cached) return false;
                result.Success = true;
                result.Hex = "esp32:" + cached;
                result.Log = "Önbellekteki derleme kullanıldı: " + cached;
                result.Duration = watch.Elapsed;
                RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.ReportError(null);
                return true;
            }

            if (Cached()) return result;

            string? vcvars = string.IsNullOrWhiteSpace(Shell.AppSettings.Current.VcVarsPath) ? null : Shell.AppSettings.Current.VcVarsPath;
            if (!RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler.ToolchainAvailable(vcvars))
            {
                RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.ReportError(RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler.MissingToolchain.English);
                result.Log = "ESP32 çizimleri yerel olarak MSVC ile derlenir: Visual Studio Build Tools içindeki 'C++ ile masaüstü geliştirme' iş yükünü kurun.";
                result.Diagnostics.Add(new CodeDiagnostic(1, 0, true, "MSVC (vcvars64.bat) bulunamadı"));
                return result;
            }

            string dir = Esp32Dir(key);
            using var alone = RobotTwin.CoreSim.Firmware.BuildLock.Take(dir);
            if (Cached()) return result;   // [ayni-derleme] another window built it meanwhile
            string sketchDir = Path.Combine(dir, "sketch");
            if (Directory.Exists(sketchDir)) Directory.Delete(sketchDir, true);
            Directory.CreateDirectory(sketchDir);
            var compiler = new RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler(null, Path.Combine(BuildRoot, "esp32", "shim"))
            {
                VcVarsPath = vcvars,
                Target = rp2040 ? "rp2040" : "esp32"
            };
            string sketch = WriteSketch(compiler.ForBoard(source), sketchDir);   // [code] every file of the sketch, in its folders
            compiler.LibraryRoots.AddRange(LibraryRoots);
            var build = compiler.Compile(sketch, Path.Combine(dir, "out"));
            result.Log = build.Log;
            foreach (var d in build.Diagnostics)
            {
                if (d.Severity == RobotTwin.CoreSim.Firmware.Esp32.CompilerSeverity.Note) continue;
                bool ours = string.IsNullOrEmpty(d.File) || Path.GetFullPath(d.File).StartsWith(sketchDir, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(d.File).Equals("sketch.ino", StringComparison.OrdinalIgnoreCase);
                if (!ours && d.Severity != RobotTwin.CoreSim.Firmware.Esp32.CompilerSeverity.Error) continue;
                string msg = ours ? Translate(d.Message) : $"{Path.GetFileName(d.File)}:{d.Line}: {d.Message}";
                result.Diagnostics.Add(new CodeDiagnostic(ours ? Math.Max(1, d.Line) : 1, ours ? d.Column : 0, d.Severity == RobotTwin.CoreSim.Firmware.Esp32.CompilerSeverity.Error, msg,
                    ours && !string.IsNullOrEmpty(d.File) ? SketchFileOf(d.File) : null));
            }

            if (build.Success && build.DllPath != null && File.Exists(build.DllPath))
            {
                RobotTwin.CoreSim.Firmware.BuildLock.WriteWhole(Path.Combine(dir, "build.path"), build.DllPath);
                File.Delete(Path.Combine(dir, "fast.failed"));
                result.Success = true;
                result.Hex = "esp32:" + build.DllPath;
                RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.ReportError(null);
            }
            else
            {
                // [derleme-nedeni] the first error as the compiler gave it, for whoever asked through the API (the board's event
                // said "did not build" and no more: the API host's builder dropped this build's log)
                var first = build.Diagnostics.FirstOrDefault(d => d.Severity == RobotTwin.CoreSim.Firmware.Esp32.CompilerSeverity.Error);
                RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.ReportError(first != null
                    ? (string.IsNullOrEmpty(first.File) ? string.Empty : Path.GetFileName(first.File) + ":" + first.Line + ": ") + first.Message
                    : "the build failed");
                if (result.Diagnostics.Count == 0) result.Diagnostics.Add(new CodeDiagnostic(1, 0, true, "Derleme başarısız (günlüğe bakın)."));
                RobotTwin.CoreSim.Firmware.BuildLock.WriteWhole(Path.Combine(dir, "fast.failed"), (result.Diagnostics.FirstOrDefault(d => d.IsError) ?? result.Diagnostics[0]).Message);   // remembered: not built again for nothing
            }

            result.Duration = watch.Elapsed;
            return result;
        }

        /// <summary>
        /// [code] Writes a sketch (one source or a <see cref="RobotTwin.CoreSim.Formats.FirmwareSource.Bundle"/> of several
        /// files) into a folder: the main file as sketch.ino (arduino-cli wants it named after its folder), the others at
        /// their paths. Returns the main file.
        /// </summary>
        public static string WriteSketch(string source, string sketchDir)
        {
            // [profil-yol] The folder as the system writes it: a profile given with forward slashes ("C:/…") left the main file's
            // path with them and every file's full path with back slashes, so the main file was never "inside" the folder and
            // never written; the ESP32 compiler then took the missing file's name for the sketch's text. And inside means under
            // the folder, not beside it with a longer name ("sketch2").
            string root = Path.GetFullPath(sketchDir);
            string inside = root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? root : root + Path.DirectorySeparatorChar;
            string main = Path.Combine(root, "sketch.ino");
            bool first = true;
            foreach (var (path, content) in RobotTwin.CoreSim.Formats.FirmwareSource.Unbundle(source))
            {
                string full = first ? main : Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
                first = false;
                if (!full.StartsWith(inside, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, content, new UTF8Encoding(false));
            }

            return main;
        }

        /// <summary>Which file of the sketch a compiler message is about ("sketch.ino", "src/motor.cpp").</summary>
        public static string SketchFileOf(string path)
        {
            string p = path.Replace('\\', '/');
            int i = p.IndexOf("/sketch/", StringComparison.OrdinalIgnoreCase);
            return i >= 0 ? p.Substring(i + 8) : Path.GetFileName(p);
        }

        private static readonly Regex DiagnosticLine = new Regex(@"^(?<file>.*?\.(ino|cpp|c|h)):(?<line>\d+):(?:(?<col>\d+):)?\s*(?<kind>fatal error|error|warning|note):\s*(?<msg>.*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex FlashLine = new Regex(@"uses (?<used>\d+) bytes .*?Maximum is (?<max>\d+) bytes", RegexOptions.Compiled);
        private static readonly Regex RamLine = new Regex(@"Global variables use (?<used>\d+) bytes .*?Maximum is (?<max>\d+) bytes", RegexOptions.Compiled);

        public static async Task<BuildResult> CompileAsync(string source, string fqbn, string workKey, CancellationToken cancel = default)
        {
            if (IsEsp32(fqbn)) return await Task.Run(() => CompileEsp32(source), cancel).ConfigureAwait(false);
            if (IsRp2040(fqbn)) return await Task.Run(() => CompileEsp32(fqbn == Rp2040WTarget ? PicoWSource(source) : source, rp2040: true), cancel).ConfigureAwait(false);   // [rp2040] [pico-w]
            if (IsStm32(fqbn)) return await Task.Run(() => CompileEsp32(Stm32Source(source, Stm32BoardOf(fqbn)), rp2040: true), cancel).ConfigureAwait(false);   // [stm32] its marker picks the chip
            var result = new BuildResult();
            var watch = Stopwatch.StartNew();
            string? cli = FindCli();
            if (cli == null)
            {
                result.Log = "arduino-cli bulunamadı. Arduino derleyicisi bu kurulumda yok: Ayarlar → Güncellemeler → Bileşenleri değiştir ile ekleyin ya da Ayarlar → Derleyiciler'den kendi arduino-cli'nizi seçin.";
                result.Diagnostics.Add(new CodeDiagnostic(1, 0, true, "Derleyici (arduino-cli) bulunamadı"));
                return result;
            }

            string safeKey = new string(workKey.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
            using var alone = await RobotTwin.CoreSim.Firmware.BuildLock.TakeAsync(Path.Combine(BuildRoot, safeKey), cancel).ConfigureAwait(false);   // [ayni-derleme]
            string sketchDir = Path.Combine(BuildRoot, safeKey, "sketch");
            string outDir = Path.Combine(BuildRoot, safeKey, "out");
            if (Directory.Exists(sketchDir)) Directory.Delete(sketchDir, true);
            Directory.CreateDirectory(sketchDir);
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);
            WriteSketch(source, sketchDir);   // [code] every file of the sketch (other tabs, headers, src/…)
            string temp = Path.Combine(BuildRoot, safeKey, "tmp");
            Directory.CreateDirectory(temp);

            var psi = new ProcessStartInfo(cli)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var name in new[] { "TMP", "TEMP", "TMPDIR" }) psi.Environment[name] = temp;   // [kosut-derleme] builds started together: see ArduinoCli.Compile
            foreach (var a in new[] { "compile", "--fqbn", fqbn, "--output-dir", outDir, "--warnings", "default", "--no-color", sketchDir }) psi.ArgumentList.Add(a);
            await Task.Run(() => UseBundledData(psi, cli), cancel).ConfigureAwait(false);
            if (Directory.Exists(RobotWin.Studio.Libraries.LibraryManager.ArduinoFolder)) // [libs] libraries installed from the Kütüphane page
            {
                psi.ArgumentList.Add("--libraries");
                psi.ArgumentList.Add(RobotWin.Studio.Libraries.LibraryManager.ArduinoFolder);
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
                using (cancel.Register(() =>
                       {
                           try
                           {
                               if (!p.HasExited) p.Kill(true);
                           }
                           catch (InvalidOperationException)
                           {
                           }
                       }))
                {
                    await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }

                result.Success = p.ExitCode == 0 && !cancel.IsCancellationRequested;
            }

            result.Log = log.ToString();
            ReadLog(result);

            string hex = Path.Combine(outDir, "sketch.ino.hex");
            if (result.Success && File.Exists(hex)) result.Hex = File.ReadAllText(hex);
            else result.Success = false;
            string elf = Path.Combine(outDir, "sketch.ino.elf");
            if (result.Success && File.Exists(elf)) result.Elf = File.ReadAllBytes(elf);
            if (!result.Success && result.Diagnostics.Count == 0 && !cancel.IsCancellationRequested)
            {
                string first = result.Log.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "bilinmeyen hata";
                result.Diagnostics.Add(new CodeDiagnostic(1, 0, true, first));
            }

            // [uzun-yol] A toolchain in a folder too deep says "No such file" about its own headers: the cause comes first.
            if (!result.Success && !cancel.IsCancellationRequested && ToolchainDepth.TooDeep(IsBundled(cli) ? BundledData() : DataFolder) is { } deep)
                result.Diagnostics.Insert(0, new CodeDiagnostic(1, 0, true, $"Arduino derleyicisinin klasör yolu çok uzun: {deep.Length} karakter, en çok {deep.Max}"));

            result.Duration = watch.Elapsed;
            return result;
        }

        /// <summary>The compiler's messages about the sketch (to its own lines and files) and its flash and RAM use, from the log.</summary>
        private static void ReadLog(BuildResult result)
        {
            foreach (var raw in result.Log.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                var m = DiagnosticLine.Match(line);
                string where = m.Success ? m.Groups["file"].Value.Replace('\\', '/') : string.Empty;
                if (m.Success && (where.IndexOf("/sketch/", StringComparison.OrdinalIgnoreCase) >= 0 || Path.GetFileName(where).StartsWith("sketch", StringComparison.OrdinalIgnoreCase)))
                {
                    string kind = m.Groups["kind"].Value.ToLowerInvariant();
                    if (kind == "note") continue;
                    int col = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value) : 0;
                    result.Diagnostics.Add(new CodeDiagnostic(int.Parse(m.Groups["line"].Value), col, kind != "warning", Translate(m.Groups["msg"].Value), SketchFileOf(where)));
                    continue;
                }

                var f = FlashLine.Match(line);
                if (f.Success)
                {
                    result.FlashBytes = int.Parse(f.Groups["used"].Value);
                    result.FlashMax = int.Parse(f.Groups["max"].Value);
                }

                var r = RamLine.Match(line);
                if (r.Success)
                {
                    result.RamBytes = int.Parse(r.Groups["used"].Value);
                    result.RamMax = int.Parse(r.Groups["max"].Value);
                }
            }
        }

        /// <summary>Common gcc messages in Turkish (the original stays in the log).</summary>
        private static string Translate(string msg)
        {
            var m = Regex.Match(msg, "^'(.+)' was not declared in this scope");
            if (m.Success) return $"'{m.Groups[1].Value}' bu kapsamda tanımlı değil";
            m = Regex.Match(msg, "^expected '(.+)' before (.+)$");
            if (m.Success) return $"'{m.Groups[1].Value}' bekleniyordu ({m.Groups[2].Value} öncesinde)";
            m = Regex.Match(msg, "^expected (.+) at end of input");
            if (m.Success) return $"dosya sonunda {m.Groups[1].Value} bekleniyordu (kapanmamış parantez?)";
            if (msg.StartsWith("unused variable", StringComparison.Ordinal)) return "kullanılmayan değişken: " + msg.Substring(15).Trim();
            m = Regex.Match(msg, "'([^']+)': No such file or directory$");   // MSVC (ESP32), in any language: "Cannot open include file: 'x.h': …"
            if (m.Success) return $"{m.Groups[1].Value} bulunamadı (kütüphane kurulu değil)";
            m = Regex.Match(msg, "^(.+): No such file or directory");
            if (m.Success) return $"{m.Groups[1].Value} bulunamadı (kütüphane kurulu değil)";
            return msg;
        }

        /// <summary>[integrity] Arduino libraries were installed outside the code page (the project check): headers are looked up again.</summary>
        public static event Action? LibrariesChanged;

        public static void RaiseLibrariesChanged() => LibrariesChanged?.Invoke();

        /// <summary>Runs arduino-cli with these arguments (library install / uninstall / update-index, run when the user asks).</summary>
        public static async Task<(bool Ok, string Log)> RunCliAsync(params string[] args)
        {
            string? cli = FindCli();
            if (cli == null) return (false, "arduino-cli bulunamadı");
            var psi = new ProcessStartInfo(cli)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("--no-color");
            await Task.Run(() => UseBundledData(psi, cli)).ConfigureAwait(false);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync().ConfigureAwait(false);
            return (p.ExitCode == 0, await output.ConfigureAwait(false) + await error.ConfigureAwait(false));
        }

        /// <summary>Installs a library from the Arduino library index (run only when the user asks).</summary>
        public static async Task<(bool Ok, string Log)> InstallLibraryAsync(string name)
        {
            string? cli = FindCli();
            if (cli == null) return (false, "arduino-cli bulunamadı");
            var psi = new ProcessStartInfo(cli)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("lib");
            psi.ArgumentList.Add("install");
            psi.ArgumentList.Add(name);
            await Task.Run(() => UseBundledData(psi, cli)).ConfigureAwait(false);
            using var p = Process.Start(psi)!;
            string output = await p.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            string error = await p.StandardError.ReadToEndAsync().ConfigureAwait(false);
            await p.WaitForExitAsync().ConfigureAwait(false);
            return (p.ExitCode == 0, output + error);
        }
    }
}
