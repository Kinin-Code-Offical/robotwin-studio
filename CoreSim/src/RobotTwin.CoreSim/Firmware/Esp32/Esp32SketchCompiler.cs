using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    public enum CompilerSeverity
    {
        Note,
        Warning,
        Error
    }

    /// <summary>A compiler or linker message. Line/column refer to the user's .ino when the message is about sketch code.</summary>
    public sealed class CompilerDiagnostic
    {
        public string File { get; set; } = string.Empty;
        public int Line { get; set; }
        public int Column { get; set; }
        public CompilerSeverity Severity { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "{0}({1},{2}): {3} {4}: {5}", File, Line, Column,
                Severity.ToString().ToLowerInvariant(), Code, Message);
    }

    public sealed class Esp32BuildResult
    {
        public bool Success { get; set; }

        /// <summary>The sketch DLL (unique name per build, so an older one can stay loaded).</summary>
        public string? DllPath { get; set; }

        /// <summary>
        /// [isolation] The sketch host the DLL runs in, in a process of its own (built with the ESP32 layer and cached with
        /// it); also named in <c>&lt;dll&gt;.host</c> beside the DLL. Null when it could not be built: the sketch then runs in
        /// the app's process.
        /// </summary>
        public string? HostPath { get; set; }

        public List<CompilerDiagnostic> Diagnostics { get; } = new List<CompilerDiagnostic>();
        public string Log { get; set; } = string.Empty;

        /// <summary>Whole build (preprocessing + compile + link), excluding a first-time shim library build.</summary>
        public TimeSpan BuildTime { get; set; }

        /// <summary>Time spent building the cached shim library (zero when it came from the cache).</summary>
        public TimeSpan ShimBuildTime { get; set; }

        /// <summary>Time spent capturing the MSVC environment (vcvars64.bat; once per process).</summary>
        public TimeSpan ToolchainSetupTime { get; set; }

        public bool ShimFromCache { get; set; }

        /// <summary>The preprocessed translation unit that was compiled (for inspection).</summary>
        public string GeneratedSource { get; set; } = string.Empty;

        /// <summary>[libs] Installed Arduino libraries compiled into this build.</summary>
        public List<ResolvedLibrary> Libraries { get; } = new List<ResolvedLibrary>();

        public IEnumerable<CompilerDiagnostic> Errors => Diagnostics.Where(d => d.Severity == CompilerSeverity.Error);
    }

    /// <summary>
    /// Builds an Arduino-ESP32 sketch against the RoboTwin HAL shim (native/esp32hal): into a Windows DLL with MSVC, or on
    /// Linux into a program of its own with g++ (Esp32SketchCompiler.Gcc.cs). The shim is compiled once into a static library cached
    /// under <see cref="CacheDirectory"/> (keyed by a hash of its sources and the compiler).
    /// </summary>
    public sealed partial class Esp32SketchCompiler
    {
        private const string ResourcePrefix = "esp32hal/";
        /// <summary>[isolation] The sketch host: a plain console program on the static runtime, nothing else to load.</summary>
        private const string HostFlags = "/nologo /O2 /EHsc /std:c++17 /utf-8 /MT /W3 /volatile:ms";

        // [libs] what the Arduino builder puts on every file's command line, ahead of any header: a library's own .cpp
        // tests ARDUINO >= 100 before it includes Arduino.h (Adafruit's, AccelStepper, OneWire ...), else it reaches for the
        // pre-1.0 WProgram.h. The same values as Arduino.h's, so its own definitions repeat them.
        private const string BoardDefines = " /DARDUINO=10819 /DARDUINO_ARCH_ESP32=1 /DESP32=1 /DARDUINO_ESP32_DEV=1";

        /// <summary>[rp2040] A Raspberry Pi Pico's: Arduino-Pico's names, and the HAL built as an RP2040's.</summary>
        private const string Rp2040Defines = " /DARDUINO=10819 /DARDUINO_ARCH_RP2040=1 /DARDUINO_RASPBERRY_PI_PICO=1 /DPICO_RP2040=1 /DROBOTWIN_RP2040=1";

        /// <summary>[stm32] An STM32 Blue Pill's: STM32duino's names, and the HAL built as an STM32's.</summary>
        private const string Stm32Defines = " /DARDUINO=10819 /DARDUINO_ARCH_STM32=1 /DARDUINO_BLUEPILL_F103C8=1 /DSTM32F1xx=1 /DSTM32F103xB=1 /DROBOTWIN_STM32=1";

        /// <summary>[stm32] A NUCLEO-F401RE's: its variant's names, and the HAL built as that board's.</summary>
        private const string NucleoF401Defines = " /DARDUINO=10819 /DARDUINO_ARCH_STM32=1 /DARDUINO_NUCLEO_F401RE=1 /DSTM32F4xx=1 /DSTM32F401xE=1 /DROBOTWIN_STM32=1 /DROBOTWIN_NUCLEO_F401RE=1";

        /// <summary>[stm32] The STM32 board a "stm32" target is built for: "bluepill" (the default) or "nucleo-f401re" (its marker sets it).</summary>
        public string Stm32Board { get; set; } = "bluepill";

        private bool IsNucleoF401 => IsStm32 && string.Equals(Stm32Board, "nucleo-f401re", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// [rp2040] The chip the sketch is built for: "esp32" (the default), "rp2040" (a Raspberry Pi Pico) or [stm32] "stm32"
        /// (a Blue Pill; a sketch that starts with <see cref="Design.Stm32Parts.Marker"/> is built as one whatever this says).
        /// </summary>
        public string Target { get; set; } = "esp32";

        public bool IsRp2040 => string.Equals(Target, "rp2040", StringComparison.OrdinalIgnoreCase);

        public bool IsStm32 => string.Equals(Target, "stm32", StringComparison.OrdinalIgnoreCase);

        /// <summary>The flags the HAL itself is built with (its chip's).</summary>
        private string ShimFlags => Esp32Gcc.Host ? GccShimFlags : CommonFlags + ShimDefines;

        private string ShimDefines => IsRp2040 ? " /DROBOTWIN_RP2040=1"
            : IsNucleoF401 ? " /DROBOTWIN_STM32=1 /DROBOTWIN_NUCLEO_F401RE=1"   // [stm32] each board's HAL its own build
            : IsStm32 ? " /DROBOTWIN_STM32=1" : string.Empty;

        // [esp32-linux] a definition, an include folder and a header every unit starts with, as each compiler takes them
        private static readonly string D = Esp32Gcc.Host ? " -D" : " /D", I = Esp32Gcc.Host ? " -I" : " /I", FI = Esp32Gcc.Host ? " -include " : " /FI";

        // [kurulum-arm64] /volatile:ms (here and in HostFlags): volatile reads and writes ordered as on x64, where it is the
        // default (ARM64's is /volatile:iso): a sketch's variables shared with its interrupts, volatile as on the chip, are
        // seen across the emulator's threads. /J: char is unsigned, as Xtensa's, RISC-V's and ARM's GCC have it (a char of
        // 200 is 200 on the chip, -56 on x86 by default)
        private const string CommonFlags = "/nologo /O2 /EHsc /std:c++17 /Zc:__cplusplus /utf-8 /MT /W3 /volatile:ms /J /wd4996 /wd4244 /wd4267 /wd4305 /wd4018 /wd4838 /wd4309 /wd4068 /diagnostics:column" + ClockNames;

        /// <summary>
        /// [cizim-saati] The C library's clock, calendar and environment under names of the HAL's own (rw_clock.cpp): what
        /// &lt;time.h&gt;'s time(), localtime() and mktime() call reads the simulated chip's clock, not the computer's.
        /// </summary>
        private const string ClockNames = " /D_time64=rw_time64 /D_localtime64=rw_localtime64 /D_localtime64_s=rw_localtime64_s /D_gmtime64=rw_gmtime64" +
            " /D_gmtime64_s=rw_gmtime64_s /D_mktime64=rw_mktime64 /D_mkgmtime64=rw_mkgmtime64 /D_ctime64=rw_ctime64 /Dasctime=rw_asctime /Dstrftime=rw_strftime /Dgetenv=rw_getenv";

        private static readonly object ShimGate = new object();

        public Esp32SketchCompiler(string? shimSourceDirectory = null, string? cacheDirectory = null)
        {
            ShimSourceDirectory = shimSourceDirectory;
            CacheDirectory = cacheDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobotWin", "esp32hal-cache");
        }

        /// <summary>Folder with the shim sources (Arduino.h, rw_runtime.cpp...). Null: embedded copy, else searched next to the binaries.</summary>
        public string? ShimSourceDirectory { get; set; }

        public string CacheDirectory { get; set; }

        /// <summary>Overrides MSVC discovery (full path of vcvars64.bat).</summary>
        public string? VcVarsPath { get; set; }

        /// <summary>Keep the generated .cpp and object files next to the DLL (build-* folder).</summary>
        public bool KeepIntermediateFiles { get; set; }

        /// <summary>Extra preprocessor definitions ("NAME" or "NAME=VALUE").</summary>
        public List<string> Defines { get; } = new List<string>();

        /// <summary>
        /// [libs] Folders of installed Arduino libraries (each holds one folder per library). A header the HAL and the
        /// sketch do not provide is looked up here and its library is compiled with the sketch, like the Arduino IDE.
        /// </summary>
        public List<string> LibraryRoots { get; } = new List<string>();

        private static HashSet<string>? _halHeaders;

        /// <summary>[libs] The simulation's HAL has this header (Arduino.h, Wire.h, Servo.h, freertos/task.h …).</summary>
        public static bool HalProvides(string header)
        {
            var set = _halHeaders ??= new HashSet<string>(typeof(Esp32SketchCompiler).GetTypeInfo().Assembly.GetManifestResourceNames()
                .Select(n => n.Replace('\\', '/')).Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
                .Select(n => n.Substring(ResourcePrefix.Length)), StringComparer.OrdinalIgnoreCase);
            return set.Contains(header.Replace('\\', '/'));
        }

        /// <summary>
        /// [libs] A short stamp of the installed libraries a sketch (one source or a bundle) would be built with; empty when
        /// it uses none. A cached build made before a library was installed, updated or edited is then not reused.
        /// </summary>
        public static string LibraryStamp(string source, IEnumerable<string> libraryRoots)
        {
            var files = Formats.FirmwareSource.Unbundle(source);
            var paths = new HashSet<string>(files.Select(f => f.Path.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
            bool Provided(string h) => HalProvides(h) || paths.Contains(h) || paths.Contains("src/" + h);
            return ArduinoLibraryResolver.Stamp(ArduinoLibraryResolver.Resolve(files.Select(f => f.Content), libraryRoots, Provided));
        }

        /// <summary>True when this machine can build a sketch: MSVC (vcvars64.bat), on Linux g++ or clang++ with its 32-bit libraries.</summary>
        public static bool IsToolchainAvailable => Esp32Gcc.Host ? Esp32Gcc.Compiler != null : Esp32Toolchain.FindVcVars(null) != null;

        /// <summary>As <see cref="IsToolchainAvailable"/>, with MSVC at <paramref name="vcvarsPath"/> if given.</summary>
        public static bool ToolchainAvailable(string? vcvarsPath) => Esp32Gcc.Host ? IsToolchainAvailable : Esp32Toolchain.FindVcVars(vcvarsPath) != null;

        /// <summary>[esp32-linux] What to install so this machine can build a sketch, in Turkish and English (used when it cannot).</summary>
        public static (string Turkish, string English) MissingToolchain => Esp32Gcc.Host && Esp32Gcc.Missing is { } missing ? missing
            : ("MSVC yok: Visual Studio Build Tools, C++ ile masaüstü geliştirme iş yükü", "no MSVC: Visual Studio Build Tools, the Desktop development with C++ workload");

        /// <summary>
        /// Compiles a sketch. <paramref name="sketchSourceOrPath"/> is either the path of an
        /// .ino/.cpp file (other .ino tabs and .cpp/.c files in its folder are included, like
        /// the Arduino IDE) or the sketch source text itself.
        /// </summary>
        /// <summary>[pico-w] This build is a Pico W's (its sketch came with <see cref="Design.Rp2040Parts.PicoWMarker"/>).</summary>
        private bool _picoW;

        /// <summary>
        /// [kart-isareti] The board a sketch is marked for on its first line (an STM32's or a Pico W's marker): this build is that board's, and
        /// the sketch comes back without the mark, its lines numbered as they were written. Whoever lays a sketch out in files for
        /// <see cref="Compile"/> asks this first: a file's path says nothing of the board, and an STM32's sketch was built as a Pico's.
        /// </summary>
        public string ForBoard(string source)
        {
            if (Design.Stm32Parts.BoardOfSource(source) is { } stm32Board)
            {
                Target = "stm32";   // [stm32] a Blue Pill's or a Nucleo's sketch, whichever builder it came through
                Stm32Board = stm32Board.Key;
                return source.Substring(stm32Board.Marker.Length);
            }

            if (!source.StartsWith(Design.Rp2040Parts.PicoWMarker, StringComparison.Ordinal)) return source;
            _picoW = true;
            return source.Substring(Design.Rp2040Parts.PicoWMarker.Length);
        }

        /// <summary>[kart-isareti] What a marked sketch's build is kept under besides its text: the ones made as another board's are not taken for it.</summary>
        public static string BoardStamp(string source)
        {
            const string pico = "rp2040\n";   // (the app's key of a Pico's sketch)
            if (source.StartsWith(pico, StringComparison.Ordinal)) source = source.Substring(pico.Length);
            return Design.Stm32Parts.BoardOfSource(source) != null || source.StartsWith(Design.Rp2040Parts.PicoWMarker, StringComparison.Ordinal) ? "-b1" : string.Empty;
        }

        public Esp32BuildResult Compile(string sketchSourceOrPath, string outputDir)
        {
            if (sketchSourceOrPath == null) throw new ArgumentNullException(nameof(sketchSourceOrPath));
            if (string.IsNullOrWhiteSpace(outputDir)) throw new ArgumentException("Output directory required.", nameof(outputDir));
            sketchSourceOrPath = ForBoard(sketchSourceOrPath);

            // [profil-yol] The name of a sketch file that is not there: said so. Taken for the sketch's text, the name was compiled as
            // C++ and the build failed on its first line with an error about a missing type.
            if (NamesMissingFile(sketchSourceOrPath))
            {
                var missing = new Esp32BuildResult { Log = "The sketch file was not found: " + sketchSourceOrPath };
                missing.Diagnostics.Add(new CompilerDiagnostic { File = sketchSourceOrPath, Line = 0, Severity = CompilerSeverity.Error, Message = "the sketch file was not found" });
                return missing;
            }

            if (sketchSourceOrPath.StartsWith("//@robotwin-sketch", StringComparison.Ordinal))
            {
                // [code] A sketch of several files (Formats.FirmwareSource.Bundle): laid out in a folder, compiled from its main file.
                string dir = Path.Combine(Path.GetFullPath(outputDir), "sketch");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                string? first = null;
                foreach (var (path, content) in Formats.FirmwareSource.Unbundle(sketchSourceOrPath))
                {
                    string full = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar));
                    if (!Path.GetFullPath(full).StartsWith(dir, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    // [pio] a pioasm header's program struct as MSVC's C++17 takes it (the folder is this build's copy)
                    File.WriteAllText(full, Target == "rp2040" ? PioProgramRewrite.Apply(content) : content, new UTF8Encoding(false));
                    first ??= full;
                }

                if (first != null) return Compile(first, outputDir);
            }

            var result = CompileOnce(sketchSourceOrPath, outputDir, null);
            // [libs] GCC's variable-length arrays, which MSVC refuses (C2131): the reported declarations rewritten, built again
            Esp32VlaRewrite? vla = null;
            for (int attempt = 0; attempt < 3 && !result.Success; attempt++)
            {
                vla ??= new Esp32VlaRewrite();
                string source = sketchSourceOrPath;
                bool inMemory = !(LooksLikePath(source) && File.Exists(source));
                if (!vla.Learn(result.Log, path => inMemory && path == "sketch.ino" ? source : File.Exists(path) ? File.ReadAllText(path) : null)) break;
                result = CompileOnce(sketchSourceOrPath, outputDir, vla);
            }

            return result;
        }

        private Esp32BuildResult CompileOnce(string sketchSourceOrPath, string outputDir, Esp32VlaRewrite? vla)
        {
            var result = new Esp32BuildResult();
            var log = new StringBuilder();
            var total = Stopwatch.StartNew();
            string? buildDir = null;
            try
            {
                Directory.CreateDirectory(outputDir);
                outputDir = Path.GetFullPath(outputDir);

                // ---- sources
                var files = new List<SketchSourceFile>();
                var extraSources = new List<string>();
                string? sketchDir = null;
                string sketchName;
                if (LooksLikePath(sketchSourceOrPath) && File.Exists(sketchSourceOrPath))
                {
                    string main = Path.GetFullPath(sketchSourceOrPath);
                    sketchDir = Path.GetDirectoryName(main);
                    sketchName = Path.GetFileNameWithoutExtension(main);
                    files.Add(new SketchSourceFile(main, File.ReadAllText(main)));
                    if (string.Equals(Path.GetExtension(main), ".ino", StringComparison.OrdinalIgnoreCase) && sketchDir != null)
                    {
                        foreach (var tab in Directory.GetFiles(sketchDir, "*.ino").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                        {
                            if (!string.Equals(Path.GetFullPath(tab), main, StringComparison.OrdinalIgnoreCase))
                                files.Add(new SketchSourceFile(Path.GetFullPath(tab), File.ReadAllText(tab)));
                        }

                        extraSources.AddRange(Directory.GetFiles(sketchDir, "*.cpp").Concat(Directory.GetFiles(sketchDir, "*.c"))
                            .Select(Path.GetFullPath).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                        // [code] The Arduino layout: sources under src/ (any depth) belong to the sketch too.
                        string src = Path.Combine(sketchDir, "src");
                        if (Directory.Exists(src))
                            extraSources.AddRange(Directory.GetFiles(src, "*.cpp", SearchOption.AllDirectories).Concat(Directory.GetFiles(src, "*.c", SearchOption.AllDirectories))
                                .Select(Path.GetFullPath).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                    }
                }
                else
                {
                    sketchName = "sketch";
                    files.Add(new SketchSourceFile("sketch.ino", sketchSourceOrPath));
                }

                if (vla != null)
                    for (int i = 0; i < files.Count; i++)
                        files[i] = new SketchSourceFile(files[i].Path, vla.Rewrite(files[i].Path, files[i].Text));
                if (Target == "rp2040")
                    for (int i = 0; i < files.Count; i++)
                        files[i] = new SketchSourceFile(files[i].Path, PioProgramRewrite.Apply(files[i].Text));   // [pio]

                // ---- toolchain
                var setup = Stopwatch.StartNew();
                string? vcvars = Esp32Gcc.Host ? null : Esp32Toolchain.FindVcVars(VcVarsPath);
                if (Esp32Gcc.Host && Esp32Gcc.Missing is { } missing)
                {
                    result.Diagnostics.Add(new CompilerDiagnostic { Severity = CompilerSeverity.Error, Code = "RW0001", Message = missing.Turkish });
                    return result;
                }

                if (vcvars == null && !Esp32Gcc.Host)
                {
                    result.Diagnostics.Add(new CompilerDiagnostic
                    {
                        Severity = CompilerSeverity.Error,
                        Code = "RW0001",
                        Message = "MSVC (Visual Studio Build Tools, C++ x64) bulunamadı. Visual Studio Installer'da 'Desktop development with C++' iş yükünü kurun ya da Ayarlar → Derleyiciler → vcvars64.bat yolunu girin."
                    });
                    return result;
                }

                IReadOnlyDictionary<string, string> env = vcvars != null ? Esp32Toolchain.GetEnvironment(vcvars, log)
                    : new Dictionary<string, string> { ["VCToolsVersion"] = Esp32Gcc.Version, ["VCINSTALLDIR"] = Esp32Gcc.Compiler! };
                result.ToolchainSetupTime = setup.Elapsed;
                log.AppendLine(vcvars != null ? "MSVC: " + vcvars : "g++: " + Esp32Gcc.Compiler + " (" + Esp32Gcc.Version + ")");

                // ---- shim library (cached)
                var shim = EnsureShim(env, log, result);
                if (shim == null) return result;

                // ---- preprocess
                buildDir = Path.Combine(outputDir, "build-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(buildDir);
                if (Target == "rp2040")
                {
                    // [pio] a pioasm header in the sketch's folder: its rewritten copy next to the build's .ino.cpp, which its
                    // #include "x.pio.h" finds first (the sketch's own folder is left as it is)
                    foreach (string h in SketchHeaders(sketchDir))
                    {
                        string text = ReadOrEmpty(h);
                        if (!PioProgramRewrite.Applies(text)) continue;
                        File.WriteAllText(Path.Combine(buildDir, Path.GetFileName(h)), PioProgramRewrite.Apply(text), new UTF8Encoding(false));
                    }
                }
                var pre = ArduinoSketchPreprocessor.Process(files);
                result.GeneratedSource = pre.Code;
                string cppPath = Path.Combine(buildDir, SafeName(sketchName) + ".ino.cpp");
                File.WriteAllText(cppPath, pre.Code, new UTF8Encoding(false));

                string dllName = SafeName(sketchName) + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
                                 Guid.NewGuid().ToString("N").Substring(0, 6) + (Esp32Gcc.Host ? ".elf" : ".dll");
                string dllPath = Path.Combine(outputDir, dllName);

                // ---- [libs] installed Arduino libraries the sketch includes
                string shimInclude = shim.Value.IncludeDir;
                if (LibraryRoots.Count > 0)
                {
                    var texts = files.Select(f => f.Text).Concat(extraSources.Concat(SketchHeaders(sketchDir)).Select(ReadOrEmpty));
                    bool Provided(string h) => File.Exists(Path.Combine(shimInclude, h)) ||
                                               (sketchDir != null && (File.Exists(Path.Combine(sketchDir, h)) || File.Exists(Path.Combine(sketchDir, "src", h))));
                    result.Libraries.AddRange(ArduinoLibraryResolver.Resolve(texts, LibraryRoots, Provided));
                    foreach (var lib in result.Libraries) log.AppendLine("kütüphane: " + lib.Name + " (" + lib.Folder + ", " + lib.Sources.Count.ToString(CultureInfo.InvariantCulture) + " kaynak)");
                }

                if (vla != null) vla.Overlay(result.Libraries, Path.Combine(buildDir, "vla"), log);
                string? fastLed = Esp32FastLedOverlay.Apply(result.Libraries, Path.Combine(buildDir, "fastled"), log, vla);   // [esp32fast]
                var libIncludes = new StringBuilder();
                foreach (var dir in result.Libraries.SelectMany(l => l.IncludeDirs)) libIncludes.Append(I).Append('"').Append(dir).Append('"');
                // [pico-w] a Pico W's sketch (its marker on the first line) sees Arduino-Pico's Pico W names
                var defines = new StringBuilder(IsNucleoF401 ? NucleoF401Defines : IsStm32 ? Stm32Defines : !IsRp2040 ? BoardDefines
                    : _picoW ? Rp2040Defines.Replace("/DARDUINO_RASPBERRY_PI_PICO=1", "/DARDUINO_RASPBERRY_PI_PICO_W=1 /DPICO_CYW43_SUPPORTED=1")
                    : Rp2040Defines);
                if (Esp32Gcc.Host) defines.Replace(" /D", " -D");   // the names above only: no path is in them yet
                if (vla != null && vla.Any) defines.Append(FI).Append("\"rw_vla.h\"");   // the rewritten declarations' type
                foreach (var d in Defines) defines.Append(D).Append('"').Append(d).Append('"');
                // [esp32fast] FastLED on its PC platform, every unit starting with its prelude
                if (fastLed != null) defines.Append(D).Append('"').Append(Esp32FastLedOverlay.Define).Append('"').Append(FI).Append('"').Append(fastLed).Append('"');

                var objects = new List<string>();
                for (int i = 0; i < result.Libraries.Count; i++)
                {
                    var lib = result.Libraries[i];
                    if (lib.Sources.Count == 0) continue;   // header-only (ArduinoJson …)
                    var built = CompileObjects(env, lib.Sources, I + "\"" + shimInclude + "\"" + libIncludes + defines, Path.Combine(buildDir, "lib" + i.ToString(CultureInfo.InvariantCulture)), log, result, files);
                    if (built == null)
                    {
                        result.Diagnostics.Add(new CompilerDiagnostic
                        {
                            Severity = CompilerSeverity.Error,
                            Code = "RW0006",
                            Message = "'" + lib.Name + "' kütüphanesi ESP32 simülasyonu için derlenemedi. ESP32'nin yazmaçlarına doğrudan erişen kütüphaneler simülasyon katmanında bulunmayabilir; hatalar derleme günlüğünde."
                        });
                        return result;
                    }

                    objects.AddRange(built);
                }

                // The sketch's own .c / .cpp files: compiled apart so src/a/motor.cpp and src/b/motor.cpp do not overwrite each other's object.
                if (extraSources.Count > 0)
                {
                    string sketchIncludes = I + "\"" + shimInclude + "\"" + (sketchDir != null ? I + "\"" + sketchDir + "\"" : string.Empty) + libIncludes + defines;
                    var built = CompileObjects(env, extraSources, sketchIncludes, Path.Combine(buildDir, "src"), log, result, files);
                    if (built == null)
                    {
                        if (!result.Errors.Any())
                            result.Diagnostics.Add(new CompilerDiagnostic { Severity = CompilerSeverity.Error, Code = "RW0002", Message = "Çizimin .cpp dosyaları derlenemedi; ayrıntı derleme günlüğünde." });
                        return result;
                    }

                    objects.AddRange(built);
                }

                if (Esp32Gcc.Host)
                {
                    string includes = I + "\"" + shimInclude + "\"" + (sketchDir != null ? I + "\"" + sketchDir + "\"" : string.Empty) + libIncludes + defines;
                    int code = GccLink(cppPath, includes, objects, shim.Value.Library, dllPath, buildDir, log, result, files);
                    Finish(result, code, dllPath, code == 0 ? dllPath : null);   // the sketch's program is its own host
                    return result;
                }

                var args = new StringBuilder();
                args.Append(CommonFlags).Append(" /LD");
                args.Append(" /I\"").Append(shimInclude).Append('"');
                if (sketchDir != null) args.Append(" /I\"").Append(sketchDir).Append('"');
                args.Append(libIncludes).Append(defines);
                args.Append(" /Fo\"").Append(buildDir).Append("\\\\\"");
                args.Append(" \"").Append(cppPath).Append('"');
                foreach (var obj in objects) args.Append(" \"").Append(obj).Append('"');
                args.Append(" /Fe\"").Append(dllPath).Append('"');
                args.Append(" /link /NOLOGO /INCREMENTAL:NO /WHOLEARCHIVE:\"").Append(shim.Value.Library).Append('"');
                args.Append(" /IMPLIB:\"").Append(Path.Combine(buildDir, "sketch.lib")).Append('"');
                args.Append(" /PDB:\"").Append(Path.Combine(buildDir, "sketch.pdb")).Append('"');
                bool perThread = objects.Any(HasThreadVariables);
                if (perThread) args.Append(PerThreadExport);

                var compile = Stopwatch.StartNew();
                int exit = Esp32Toolchain.Run(env, "cl.exe", args.ToString(), buildDir, out string output);
                log.AppendLine("cl " + args);
                log.Append(output);
                if (exit == 0 && !perThread && Directory.GetFiles(buildDir, "*.obj").Any(HasThreadVariables))
                {
                    args.Append(PerThreadExport);
                    exit = Esp32Toolchain.Run(env, "cl.exe", args.ToString(), buildDir, out output);
                    log.AppendLine("cl" + PerThreadExport);
                    log.Append(output);
                }

                log.AppendLine(string.Format(CultureInfo.InvariantCulture, "derleme + bağlama: {0:F2} s (çıkış kodu {1})", compile.Elapsed.TotalSeconds, exit));

                ParseDiagnostics(output, cppPath, files, result.Diagnostics);
                Finish(result, exit, dllPath, shim.Value.Host);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException ||
                                       ex is System.ComponentModel.Win32Exception)
            {
                result.Success = false;
                result.Diagnostics.Add(new CompilerDiagnostic { Severity = CompilerSeverity.Error, Code = "RW0003", Message = ex.Message });
                log.AppendLine(ex.ToString());
            }
            finally
            {
                result.BuildTime = total.Elapsed - result.ShimBuildTime;
                log.AppendLine(string.Format(CultureInfo.InvariantCulture, "toplam: {0:F2} s (ESP32 katmanı {1}: {2:F2} s, derleyici hazırlığı {3:F2} s)",
                    total.Elapsed.TotalSeconds, result.ShimFromCache ? "önbellekten" : "derlendi", result.ShimBuildTime.TotalSeconds,
                    result.ToolchainSetupTime.TotalSeconds));
                result.Log = log.ToString();
                if (buildDir != null && !KeepIntermediateFiles)
                {
                    try { Directory.Delete(buildDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }

            return result;
        }

        private static void Finish(Esp32BuildResult result, int exit, string dllPath, string? host)
        {
            result.Success = exit == 0 && File.Exists(dllPath);
            if (result.Success)
            {
                result.DllPath = dllPath;
                if (host != null)
                {
                    result.HostPath = host;
                    File.WriteAllText(dllPath + Esp32SketchHost.SidecarExtension, host, new UTF8Encoding(false));
                }
            }
            else if (!result.Errors.Any())
            {
                result.Diagnostics.Add(new CompilerDiagnostic
                {
                    Severity = CompilerSeverity.Error,
                    Code = "RW0002",
                    Message = "Derleme başarısız (çıkış kodu " + exit.ToString(CultureInfo.InvariantCulture) + "). Ayrıntı derleme günlüğünde."
                });
            }
        }

        /// <summary>[profil-yol] A line that names an .ino, .cpp or .c file, has none of a program's signs, and no such file is there.</summary>
        internal static bool NamesMissingFile(string s) =>
            s.Length < 1024 && s.IndexOfAny(new[] { '\n', '{', '}', ';', '(', ')', '#' }) < 0 &&
            (s.EndsWith(".ino", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".c", StringComparison.OrdinalIgnoreCase)) &&
            !File.Exists(s);

        private static bool LooksLikePath(string s) =>
            s.Length < 1024 && s.IndexOf('\n') < 0 && (s.EndsWith(".ino", StringComparison.OrdinalIgnoreCase) ||
                                                         s.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase) ||
                                                         s.IndexOf(Path.DirectorySeparatorChar) >= 0 || s.IndexOf('/') >= 0);

        /// <summary>The sketch's own headers (its folder and src/), whose includes count too.</summary>
        private static IEnumerable<string> SketchHeaders(string? sketchDir)
        {
            if (sketchDir == null || !Directory.Exists(sketchDir)) return Array.Empty<string>();
            var list = Directory.GetFiles(sketchDir, "*.h").ToList();
            string src = Path.Combine(sketchDir, "src");
            if (Directory.Exists(src)) list.AddRange(Directory.GetFiles(src, "*.h", SearchOption.AllDirectories));
            return list;
        }

        private static string ReadOrEmpty(string path)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException)
            {
                return string.Empty;
            }
            catch (UnauthorizedAccessException)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Compiles sources to objects under <paramref name="objRoot"/> (/c, in parallel). Files of the same name go to
        /// separate folders so their objects do not overwrite each other. Null when the compiler failed.
        /// </summary>
        private static List<string>? CompileObjects(IReadOnlyDictionary<string, string> env, IReadOnlyList<string> sources, string includeArgs, string objRoot,
            StringBuilder log, Esp32BuildResult result, IReadOnlyList<SketchSourceFile> files)
        {
            if (Esp32Gcc.Host) return GccObjects(sources, includeArgs, objRoot, log, result, files);
            var buckets = new List<List<string>>();
            foreach (var source in sources)
            {
                string stem = Path.GetFileNameWithoutExtension(source);
                var bucket = buckets.FirstOrDefault(b => !b.Any(x => string.Equals(Path.GetFileNameWithoutExtension(x), stem, StringComparison.OrdinalIgnoreCase)));
                if (bucket == null) buckets.Add(bucket = new List<string>());
                bucket.Add(source);
            }

            var objects = new List<string>();
            for (int i = 0; i < buckets.Count; i++)
            {
                string dir = Path.Combine(objRoot, i.ToString(CultureInfo.InvariantCulture));
                Directory.CreateDirectory(dir);
                string args = CommonFlags + " /c /MP" + includeArgs + " /Fo\"" + dir + "\\\\\" " + string.Join(" ", buckets[i].Select(s => "\"" + s + "\""));
                int exit = Esp32Toolchain.Run(env, "cl.exe", args, dir, out string output);
                log.AppendLine("cl " + args);
                log.Append(output);
                ParseDiagnostics(output, null, files, result.Diagnostics);
                if (exit != 0) return null;
                objects.AddRange(Directory.GetFiles(dir, "*.obj"));
            }

            return objects;
        }

        /// <summary>
        /// [cizim-lif] The mark of a sketch with variables per thread (thread_local): each of its tasks needs a thread of its own, where
        /// the sketch host runs any other's tasks on one.
        /// </summary>
        private const string PerThreadExport = " /EXPORT:rw_per_thread=rw_abi_version";

        /// <summary>Whether an object file defines a thread_local variable: the section they are laid out in.</summary>
        private static bool HasThreadVariables(string obj)
        {
            var bytes = File.ReadAllBytes(obj);
            var name = new byte[] { (byte)'.', (byte)'t', (byte)'l', (byte)'s', (byte)'$' };
            return bytes.AsSpan().IndexOf(name) >= 0;
        }

        private static string SafeName(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name) sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            return sb.Length == 0 ? "sketch" : sb.ToString();
        }

        // ------------------------------------------------------------------ shim library

        private (string IncludeDir, string Library, string? Host)? EnsureShim(IReadOnlyDictionary<string, string> env, StringBuilder log, Esp32BuildResult result)
        {
            var sources = LoadShimSources(out string origin);
            if (sources.Count == 0)
            {
                result.Diagnostics.Add(new CompilerDiagnostic
                {
                    Severity = CompilerSeverity.Error,
                    Code = "RW0004",
                    Message = "ESP32 donanım katmanının kaynakları (native/esp32hal) bulunamadı; uygulamayı yeniden kurun."
                });
                return null;
            }

            string hash = HashShim(sources, env, ShimFlags);
            string dir = Path.Combine(CacheDirectory, hash);
            string include = Path.Combine(dir, "include");
            string libName = Esp32Gcc.Host ? "librw_esp32hal.a" : "rw_esp32hal.lib";
            string lib = Path.Combine(dir, libName);
            string host = Path.Combine(dir, Esp32SketchHost.FileName);
            log.AppendLine("ESP32 katmanı: " + origin + " -> " + dir);
            if (File.Exists(lib))
            {
                result.ShimFromCache = true;
                return (include, lib, File.Exists(host) ? host : null);
            }

            var sw = Stopwatch.StartNew();
            lock (ShimGate)
            {
                using (var mutex = new Mutex(false, "Local\\RobotWin.Esp32Hal." + hash))
                {
                    bool owned = false;
                    try
                    {
                        try { owned = mutex.WaitOne(TimeSpan.FromMinutes(5)); } catch (AbandonedMutexException) { owned = true; }
                        if (File.Exists(lib))
                        {
                            result.ShimFromCache = true;
                            return (include, lib, File.Exists(host) ? host : null);
                        }

                        string temp = dir + ".tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                        string tempInclude = Path.Combine(temp, "include");
                        string objDir = Path.Combine(temp, "obj");
                        Directory.CreateDirectory(tempInclude);
                        Directory.CreateDirectory(objDir);
                        foreach (var kv in sources)
                        {
                            string target = Path.Combine(tempInclude, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            File.WriteAllBytes(target, kv.Value);
                        }

                        var names = sources.Keys.Where(k => k.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase) && k.IndexOf('/') < 0);
                        if (!(Esp32Gcc.Host ? GccShim(names, tempInclude, temp, libName, log, result) : MsvcShim(env, names, tempInclude, temp, objDir, log, result))) return null;

                        try { Directory.Delete(objDir, true); } catch (IOException) { }
                        Directory.CreateDirectory(CacheDirectory);
                        try
                        {
                            Directory.Move(temp, dir);
                        }
                        catch (IOException)
                        {
                            // Someone else finished first: use theirs.
                            try { Directory.Delete(temp, true); } catch (IOException) { }
                        }
                    }
                    finally
                    {
                        if (owned) mutex.ReleaseMutex();
                    }
                }
            }

            result.ShimBuildTime = sw.Elapsed;
            log.AppendLine(string.Format(CultureInfo.InvariantCulture, "ESP32 katmanı {0:F2} s'de derlendi", sw.Elapsed.TotalSeconds));
            return File.Exists(lib) ? (include, lib, File.Exists(host) ? host : null) : ((string, string, string?)?)null;
        }

        private bool MsvcShim(IReadOnlyDictionary<string, string> env, IEnumerable<string> names, string tempInclude, string temp, string objDir,
            StringBuilder log, Esp32BuildResult result)
        {
            string cppList = string.Join(" ", names.Select(k => "\"" + Path.Combine(tempInclude, k) + "\""));
            string args = ShimFlags + " /c /MP /I\"" + tempInclude + "\" /Fo\"" + objDir + "\\\\\" " + cppList;
            int exit = Esp32Toolchain.Run(env, "cl.exe", args, temp, out string output);
            log.AppendLine("ESP32 katmanı derlemesi: çıkış kodu " + exit.ToString(CultureInfo.InvariantCulture));
            if (exit != 0)
            {
                log.Append(output);
                ParseDiagnostics(output, null, Array.Empty<SketchSourceFile>(), result.Diagnostics);
                result.Diagnostics.Add(new CompilerDiagnostic { Severity = CompilerSeverity.Error, Code = "RW0005", Message = "ESP32 HAL katmanı derlenemedi." });
                return false;
            }

            string objs = string.Join(" ", Directory.GetFiles(objDir, "*.obj").Select(o => "\"" + o + "\""));
            exit = Esp32Toolchain.Run(env, "lib.exe", "/nologo /OUT:\"" + Path.Combine(temp, "rw_esp32hal.lib") + "\" " + objs, temp, out output);
            if (exit != 0)
            {
                log.Append(output);
                result.Diagnostics.Add(new CompilerDiagnostic { Severity = CompilerSeverity.Error, Code = "RW0005", Message = "ESP32 HAL katmanı arşivlenemedi." });
                return false;
            }

            // [isolation] the sketch host, built with the layer it runs; without it sketches run in the app's process
            string hostSource = Path.Combine(tempInclude, "host", "rw_sketch_host.cpp");
            if (File.Exists(hostSource))
            {
                string hostObj = Path.Combine(temp, "hostobj");
                Directory.CreateDirectory(hostObj);
                exit = Esp32Toolchain.Run(env, "cl.exe", HostFlags + " /I\"" + tempInclude + "\" /Fo\"" + hostObj + "\\\\\" \"" + hostSource +
                    "\" /Fe\"" + Path.Combine(temp, Esp32SketchHost.FileName) + "\" /link /NOLOGO /INCREMENTAL:NO", temp, out output);
                log.AppendLine("çizim süreci (yalıtım) derlemesi: çıkış kodu " + exit.ToString(CultureInfo.InvariantCulture));
                if (exit != 0) log.Append(output);
                try { Directory.Delete(hostObj, true); } catch (IOException) { }
            }

            return true;
        }

        /// <summary>Shim files keyed by relative path ("Arduino.h", "freertos/task.h").</summary>
        private SortedDictionary<string, byte[]> LoadShimSources(out string origin)
        {
            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            string? dir = ShimSourceDirectory;
            if (dir == null)
            {
                var asm = typeof(Esp32SketchCompiler).GetTypeInfo().Assembly;
                foreach (string name in asm.GetManifestResourceNames())
                {
                    string normalized = name.Replace('\\', '/');
                    if (!normalized.StartsWith(ResourcePrefix, StringComparison.Ordinal)) continue;
                    using (var s = asm.GetManifestResourceStream(name))
                    using (var ms = new MemoryStream())
                    {
                        if (s == null) continue;
                        s.CopyTo(ms);
                        files[normalized.Substring(ResourcePrefix.Length)] = ms.ToArray();
                    }
                }

                if (files.Count > 0)
                {
                    origin = "embedded";
                    return files;
                }

                dir = FindShimDirectory();
            }

            origin = dir ?? "(bulunamadı)";
            if (dir == null || !Directory.Exists(dir)) return files;
            foreach (var path in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext != ".h" && ext != ".cpp" && ext != ".hpp") continue;
                string rel = path.Substring(dir.Length).TrimStart('\\', '/').Replace('\\', '/');
                files[rel] = File.ReadAllBytes(path);
            }

            return files;
        }

        private static string? FindShimDirectory()
        {
            var starts = new List<string> { AppContext.BaseDirectory };
            string? asmDir = Path.GetDirectoryName(typeof(Esp32SketchCompiler).GetTypeInfo().Assembly.Location);
            if (!string.IsNullOrEmpty(asmDir)) starts.Add(asmDir!);
            foreach (var start in starts)
            {
                var d = new DirectoryInfo(start);
                while (d != null)
                {
                    foreach (var candidate in new[] { Path.Combine(d.FullName, "native", "esp32hal"), Path.Combine(d.FullName, "CoreSim", "native", "esp32hal") })
                    {
                        if (File.Exists(Path.Combine(candidate, "rw_runtime.cpp"))) return candidate;
                    }

                    d = d.Parent;
                }
            }

            return null;
        }

        private static string? _shimStamp;

        /// <summary>
        /// A short stamp of the HAL shim's sources (the embedded copy): part of a sketch build's cache key, since the sketch's
        /// DLL links the shim in. Without it a changed HAL kept running every sketch built before it.
        /// </summary>
        public static string ShimStamp => _shimStamp ??= ComputeShimStamp();

        private static string ComputeShimStamp()
        {
            var asm = typeof(Esp32SketchCompiler).Assembly;
            using var sha = SHA256.Create();
            var ms = new MemoryStream();
            foreach (string name in asm.GetManifestResourceNames().Where(n => n.Replace('\\', '/').StartsWith(ResourcePrefix, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
            {
                byte[] key = Encoding.UTF8.GetBytes(name + "\0");
                ms.Write(key, 0, key.Length);
                using var stream = asm.GetManifestResourceStream(name);
                stream?.CopyTo(ms);
            }

            byte[] cost = Encoding.UTF8.GetBytes("sketch-cost\0" + SketchCost.Stamp);   // [h-esp32-hesap-zamani] its calibration builds afresh
            ms.Write(cost, 0, cost.Length);
            cost = Encoding.UTF8.GetBytes("flags\0" + CommonFlags + "\0" + GccBaseFlags + "\0" + GccWraps);   // a changed compiler flag builds afresh too
            ms.Write(cost, 0, cost.Length);
            byte[] hash = sha.ComputeHash(ms.ToArray());
            return BitConverter.ToString(hash, 0, 4).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static string HashShim(SortedDictionary<string, byte[]> sources, IReadOnlyDictionary<string, string> env, string flags)
        {
            using (var sha = SHA256.Create())
            {
                var ms = new MemoryStream();
                void Add(string s)
                {
                    var b = Encoding.UTF8.GetBytes(s + "\0");
                    ms.Write(b, 0, b.Length);
                }

                Add(flags);
                Add(env.TryGetValue("VCToolsVersion", out var tools) ? tools : "?");
                Add(env.TryGetValue("VCINSTALLDIR", out var vc) ? vc : "?");
                foreach (var kv in sources)
                {
                    Add(kv.Key);
                    ms.Write(kv.Value, 0, kv.Value.Length);
                }

                byte[] hash = sha.ComputeHash(ms.ToArray());
                return BitConverter.ToString(hash, 0, 8).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        // ------------------------------------------------------------------ diagnostics

        private static readonly Regex DiagnosticLine = new Regex(
            @"^\s*(?<file>.+?)\((?<line>\d+)(?:,(?<col>\d+))?\)\s*:\s*(?<kind>fatal error|error|warning|note)\s+(?<code>[A-Z]+\d+)\s*:\s*(?<msg>.*)$",
            RegexOptions.Compiled);

        private static readonly Regex ToolLine = new Regex(
            @"^\s*(?<file>[^:]*?|.:[^:]*?)\s*:\s*(?<kind>fatal error|error|warning)\s+(?<code>LNK\d+|C\d+|D\d+)\s*:\s*(?<msg>.*)$",
            RegexOptions.Compiled);

        internal static void ParseDiagnostics(string output, string? generatedCpp, IReadOnlyList<SketchSourceFile> files, List<CompilerDiagnostic> into)
        {
            foreach (var raw in output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                var m = DiagnosticLine.Match(line);
                if (m.Success)
                {
                    string file = m.Groups["file"].Value.Trim();
                    var d = new CompilerDiagnostic
                    {
                        File = MapFile(file, generatedCpp, files),
                        Line = int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture),
                        Column = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value, CultureInfo.InvariantCulture) : 0,
                        Severity = Severity(m.Groups["kind"].Value),
                        Code = m.Groups["code"].Value,
                        Message = m.Groups["msg"].Value.Trim()
                    };
                    into.Add(d);
                    continue;
                }

                m = ToolLine.Match(line);
                if (m.Success)
                {
                    string message = m.Groups["msg"].Value.Trim();
                    string code = m.Groups["code"].Value;
                    if (code == "LNK2019" || code == "LNK2001")
                    {
                        if (message.Contains("void __cdecl setup(void)")) message = "'setup()' tanımlı değil: kodda void setup() işlevi olmalı (" + message + ")";
                        else if (message.Contains("void __cdecl loop(void)")) message = "'loop()' tanımlı değil: kodda void loop() işlevi olmalı (" + message + ")";
                    }

                    into.Add(new CompilerDiagnostic
                    {
                        File = m.Groups["file"].Value.Trim(),
                        Severity = Severity(m.Groups["kind"].Value),
                        Code = code,
                        Message = message
                    });
                }
            }
        }

        private static CompilerSeverity Severity(string kind) =>
            kind == "warning" ? CompilerSeverity.Warning : kind == "note" ? CompilerSeverity.Note : CompilerSeverity.Error;

        private static string MapFile(string file, string? generatedCpp, IReadOnlyList<SketchSourceFile> files)
        {
            string norm = file.Replace("\\\\", "\\");
            foreach (var f in files)
            {
                if (string.Equals(norm, f.Path, StringComparison.OrdinalIgnoreCase)) return f.Path;
                if (norm.EndsWith(f.Path, StringComparison.OrdinalIgnoreCase)) return f.Path;
            }

            if (generatedCpp != null && string.Equals(Path.GetFileName(norm), Path.GetFileName(generatedCpp), StringComparison.OrdinalIgnoreCase))
            {
                return files.Count > 0 ? files[0].Path : norm;
            }

            return norm;
        }
    }

    /// <summary>MSVC discovery (vswhere, then known install folders) and environment capture.</summary>
    internal static class Esp32Toolchain
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Dictionary<string, string>> Environments =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// [kurulum-arm64] The sketch is built for the process that loads it: ARM64 on Windows on ARM (an x64 DLL does not
        /// load into an ARM64 process), x64 otherwise.
        /// </summary>
        internal static bool Arm64 => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;

        // MSVC's environment script and compiler folder for this process: ARM64's own tools, else the x64-hosted ones that
        // build for ARM64; x64's
        private static readonly (string Script, string Bin)[] Kits = Arm64
            ? new[] { ("vcvarsarm64.bat", Path.Combine("bin", "Hostarm64", "arm64")), ("vcvarsamd64_arm64.bat", Path.Combine("bin", "Hostx64", "arm64")) }
            : new[] { ("vcvars64.bat", Path.Combine("bin", "Hostx64", "x64")) };

        public static string? FindVcVars(string? explicitPath)
        {
            if (!string.IsNullOrEmpty(explicitPath)) return File.Exists(explicitPath) ? explicitPath : null;
            string? fromEnv = Environment.GetEnvironmentVariable("ROBOTWIN_VCVARS64");
            if (!string.IsNullOrEmpty(fromEnv) && File.Exists(fromEnv)) return fromEnv;
            if (Path.DirectorySeparatorChar != '\\') return null;

            foreach (var install in VsWhereInstallations())
            {
                foreach (var (script, bin) in Kits)
                {
                    string candidate = Path.Combine(install, "VC", "Auxiliary", "Build", script);
                    if (File.Exists(candidate) && HasCompiler(install, bin)) return candidate;
                }
            }

            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                if (string.IsNullOrEmpty(root)) continue;
                foreach (var version in new[] { "18", "2022", "2019" })
                {
                    foreach (var edition in new[] { "BuildTools", "Community", "Professional", "Enterprise" })
                    {
                        string install = Path.Combine(root, "Microsoft Visual Studio", version, edition);
                        foreach (var (script, bin) in Kits)
                        {
                            string candidate = Path.Combine(install, "VC", "Auxiliary", "Build", script);
                            if (File.Exists(candidate) && HasCompiler(install, bin)) return candidate;
                        }
                    }
                }
            }

            return null;
        }

        private static bool HasCompiler(string install, string bin)
        {
            string tools = Path.Combine(install, "VC", "Tools", "MSVC");
            if (!Directory.Exists(tools)) return false;
            return Directory.GetDirectories(tools).Any(v => File.Exists(Path.Combine(v, bin, "cl.exe")));
        }

        private static readonly object VsWhereGate = new object();
        private static (string Stamp, IReadOnlyList<string> Found)? _vsWhere;

        /// <summary>[derleyici-arama] How many times vswhere was run: once for each state of what is installed.</summary>
        internal static int Searches { get; private set; }

        /// <summary>
        /// [derleyici-arama] Where Visual Studio is, looked up again only when an installation was added, changed or removed (the installer
        /// writes its state.json each time): vswhere takes a tenth of a second, seconds on a busy computer, and was run at every question.
        /// </summary>
        private static IReadOnlyList<string> VsWhereInstallations()
        {
            lock (VsWhereGate)
            {
                string stamp = InstalledStamp();
                if (_vsWhere is { } known && known.Stamp == stamp) return known.Found;
                Searches++;
                var found = RunVsWhere();
                if (found == null) return Array.Empty<string>();   // no answer: asked again next time
                _vsWhere = (stamp, found);
                return found;
            }
        }

        private static string InstalledStamp()
        {
            try
            {
                string instances = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "VisualStudio", "Packages", "_Instances");
                if (!Directory.Exists(instances)) return string.Empty;
                return string.Join("|", Directory.GetDirectories(instances).OrderBy(d => d, StringComparer.Ordinal)
                    .Select(d => Path.GetFileName(d) + ":" + File.GetLastWriteTimeUtc(Path.Combine(d, "state.json")).Ticks.ToString(CultureInfo.InvariantCulture)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return string.Empty;
            }
        }

        /// <summary>What vswhere says; null where it does not answer within ten seconds.</summary>
        private static IReadOnlyList<string>? RunVsWhere()
        {
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string vswhere = Path.Combine(string.IsNullOrEmpty(pf86) ? @"C:\Program Files (x86)" : pf86, "Microsoft Visual Studio", "Installer", "vswhere.exe");
            if (!File.Exists(vswhere)) return Array.Empty<string>();
            try
            {
                var psi = new ProcessStartInfo(vswhere,
                    "-products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -sort -property installationPath -format value -utf8")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return Array.Empty<string>();
                    var reading = p.StandardOutput.ReadToEndAsync();
                    _ = p.StandardError.ReadToEndAsync();
                    if (!reading.Wait(10000))
                    {
                        try
                        {
                            p.Kill();
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                        {
                            // it has just ended
                        }

                        return null;
                    }

                    return reading.Result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(Directory.Exists).ToList();
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>Runs vcvars64.bat once per process and captures the resulting environment.</summary>
        public static IReadOnlyDictionary<string, string> GetEnvironment(string vcvars, StringBuilder log)
        {
            lock (Gate)
            {
                if (Environments.TryGetValue(vcvars, out var cached)) return cached;
                // /u: cmd writes "set" in UTF-16, so paths with ı, ş, ğ … (a Turkish user name in TEMP) come through intact.
                var psi = new ProcessStartInfo("cmd.exe", "/d /u /s /c \"\"" + vcvars + "\" >nul 2>&1 && set\"")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.Unicode,
                    StandardErrorEncoding = ToolEncoding()
                };
                using (var p = Process.Start(psi) ?? throw new InvalidOperationException("cmd.exe başlatılamadı"))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    string text = p.StandardOutput.ReadToEnd();
                    p.WaitForExit();
                    var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        env[line.Substring(0, eq)] = line.Substring(eq + 1);
                    }

                    if (!env.ContainsKey("VCToolsInstallDir"))
                    {
                        throw new InvalidOperationException("vcvars64.bat MSVC ortamını kuramadı: " + err.Result);
                    }

                    log.AppendLine("MSVC araçları " + (env.TryGetValue("VCToolsVersion", out var v) ? v : "?"));
                    Environments[vcvars] = env;
                    return env;
                }
            }
        }

        public static string ResolveTool(IReadOnlyDictionary<string, string> env, string exe)
        {
            if (env.TryGetValue("VCToolsInstallDir", out var tools))
            {
                // [kurulum-arm64] the environment's own host and target first (vcvarsarm64_amd64: the ARM64-hosted tools that
                // build x64); then this process's kits
                if (env.TryGetValue("VSCMD_ARG_HOST_ARCH", out var hostArch) && env.TryGetValue("VSCMD_ARG_TGT_ARCH", out var targetArch))
                {
                    string own = Path.Combine(tools, "bin", "Host" + hostArch, targetArch, exe);
                    if (File.Exists(own)) return own;
                }

                foreach (var (_, bin) in Kits)
                {
                    string direct = Path.Combine(tools, bin, exe);
                    if (File.Exists(direct)) return direct;
                }
            }

            if (env.TryGetValue("PATH", out var path))
            {
                foreach (var dir in path.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    try
                    {
                        string candidate = Path.Combine(dir.Trim(), exe);
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch (ArgumentException)
                    {
                    }
                }
            }

            return exe;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint GetOEMCP();

        private static Encoding? _toolEncoding;

        /// <summary>
        /// cl.exe and lib.exe write their messages in the console (OEM) code page, not UTF-8: a Turkish MSVC's
        /// "içerme dosyası açılamıyor" came out as "i�erme dosyas�". Read them in that code page.
        /// </summary>
        internal static Encoding ToolEncoding()
        {
            if (_toolEncoding != null) return _toolEncoding;
            Encoding enc = new UTF8Encoding(false);
#if NET5_0_OR_GREATER
            if (Path.DirectorySeparatorChar == '\\')
            {
                try
                {
                    int cp = (int)GetOEMCP();
                    if (cp > 0 && cp != 65001)
                    {
                        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                        enc = Encoding.GetEncoding(cp);
                    }
                }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is DllNotFoundException || ex is EntryPointNotFoundException)
                {
                }
            }
#endif
            return _toolEncoding = enc;
        }

        /// <summary>
        /// Longer than this, the arguments go in a response file (Windows takes 32 767 characters on a command line; a library
        /// of a few hundred files with its include folders is longer: NimBLE-Arduino's never started).
        /// </summary>
        private const int MaxCommandLine = 30000;

        public static int Run(IReadOnlyDictionary<string, string> env, string exe, string arguments, string workingDirectory, out string output)
        {
            string? responseFile = null;
            if (arguments.Length > MaxCommandLine)
            {
                // cl, link and lib read @file as if it were typed there (UTF-16 with its mark: any path's characters)
                responseFile = Path.Combine(workingDirectory, "rw-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".rsp");
                File.WriteAllText(responseFile, arguments, Encoding.Unicode);
                arguments = "@\"" + responseFile + "\"";
            }

            try
            {
                return RunTool(env, exe, arguments, workingDirectory, out output);
            }
            finally
            {
                if (responseFile != null)
                {
                    try
                    {
                        File.Delete(responseFile);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }

        private static int RunTool(IReadOnlyDictionary<string, string> env, string exe, string arguments, string workingDirectory, out string output)
        {
            var psi = new ProcessStartInfo(ResolveTool(env, exe), arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = workingDirectory,
                StandardOutputEncoding = ToolEncoding(),
                StandardErrorEncoding = ToolEncoding()
            };
            psi.Environment.Clear();
            foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
            using (var p = Process.Start(psi) ?? throw new InvalidOperationException(exe + " başlatılamadı"))
            {
                var err = p.StandardError.ReadToEndAsync();
                string stdout = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                output = stdout + err.Result;
                return p.ExitCode;
            }
        }
    }
}
