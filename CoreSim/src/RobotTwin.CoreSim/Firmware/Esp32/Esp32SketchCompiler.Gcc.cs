using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [esp32-linux] The fast mode's build on Linux: the sketch, the HAL and the sketch host linked by g++ (or clang++) into one
    /// 32-bit static program. 32 bits as the chip: long, size_t and pointers are 4 bytes there, so overflow, sizeof, %ld and
    /// int / long overloads behave as on the board; static, so nothing 32-bit is looked up on the computer that runs it.
    /// </summary>
    internal static class Esp32Gcc
    {
        /// <summary>This host builds with g++ rather than MSVC.</summary>
        public static bool Host => Path.DirectorySeparatorChar == '/';

        /// <summary>What a build here needs and does not have, in Turkish and English; null when a sketch can be built.</summary>
        public static (string Turkish, string English)? Missing => Probe().Missing;

        public static string? Compiler => Probe().Compiler;

        public static string Version => Probe().Version;

        public static bool Clang => Version.IndexOf("clang", StringComparison.OrdinalIgnoreCase) >= 0;

        private sealed class Found
        {
            public string? Compiler;
            public string Version = string.Empty;
            public (string, string)? Missing;
        }

        private static readonly object Gate = new object();
        private static Found? _found;

        private static Found Probe()
        {
            lock (Gate) return _found ??= Search();
        }

        private static Found Search()
        {
            if (!Host) return new Found { Missing = ("hızlı mod burada MSVC ile derlenir", "the fast mode builds with MSVC here") };
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || RuntimeInformation.ProcessArchitecture != Architecture.X64)
                return new Found { Missing = ("hızlı mod yalnızca x64 Windows, ARM64 Windows ve x64 Linux'ta çalışır", "the fast mode runs on x64 Windows, ARM64 Windows and x64 Linux only") };

            var names = new List<string>();
            if (Environment.GetEnvironmentVariable("ROBOTWIN_CXX") is { Length: > 0 } own) names.Add(own);
            names.Add("g++");
            names.Add("clang++");
            bool any = false;
            foreach (string name in names)
            {
                if (Locate(name) is not { } path) continue;
                if (Run(path, "--version", Path.GetTempPath(), out string version) != 0) continue;
                any = true;
                if (!Builds32(path)) continue;
                return new Found { Compiler = path, Version = version.Split('\n')[0].Trim() };
            }

            return new Found
            {
                Missing = any
                    ? ("32 bit C++ kitaplıkları yok: g++-multilib paketini kurun (Debian, Ubuntu: sudo apt install g++-multilib)",
                        "no 32-bit C++ libraries: install the g++-multilib package (Debian, Ubuntu: sudo apt install g++-multilib)")
                    : ("g++ yok: g++-multilib paketini kurun (Debian, Ubuntu: sudo apt install g++-multilib)",
                        "no g++: install the g++-multilib package (Debian, Ubuntu: sudo apt install g++-multilib)")
            };
        }

        private static string? Locate(string name)
        {
            if (name.IndexOf('/') >= 0) return File.Exists(name) ? name : null;
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(':'))
            {
                if (dir.Length == 0) continue;
                string path = Path.Combine(dir, name);
                if (File.Exists(path)) return path;
            }

            return null;
        }

        /// <summary>A small program with the standard library and a thread, built as a sketch is.</summary>
        private static bool Builds32(string compiler)
        {
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-cxx-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(dir);
                string source = Path.Combine(dir, "probe.cpp");
                File.WriteAllText(source, "#include <pthread.h>\n#include <string>\n#include <vector>\nstatic void* run(void* p) { return p; }\n" +
                                          "int main() { pthread_t t; pthread_create(&t, nullptr, run, nullptr); std::vector<std::string> v(3, \"a\"); return sizeof(long) == 4 && v.size() == 3 ? 0 : 1; }\n");
                return Run(compiler, "-m32 -static -pthread -std=gnu++17 \"" + source + "\" -o \"" + Path.Combine(dir, "probe") + "\"", dir, out _) == 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        public static int Run(string exe, string arguments, string workingDirectory, out string output)
        {
            var psi = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = workingDirectory,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            psi.Environment["LC_ALL"] = "C";   // the messages read below
            try
            {
                using (var p = Process.Start(psi) ?? throw new InvalidOperationException(exe + " başlatılamadı"))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    string stdout = p.StandardOutput.ReadToEnd();
                    p.WaitForExit();
                    output = stdout + err.Result;
                    return p.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }
    }

    public sealed partial class Esp32SketchCompiler
    {
        /// <summary>The sketch host's object file, kept beside the HAL's archive and linked into every sketch's program.</summary>
        private const string GccHostObject = "rw_sketch_host.o";

        /// <summary>
        /// SSE2 arithmetic (the x87's 80-bit intermediates would round differently from the Windows build), 8-byte alignment of
        /// double and 64-bit integers in a struct (the chip's and Windows'), signed overflow and type punning as MSVC takes them,
        /// char unsigned as the chips' compilers have it (MSVC's /J).
        /// </summary>
        private const string GccBaseFlags = "-m32 -march=pentium4 -mtune=generic -mfpmath=sse -malign-double -O2 -funsigned-char" +
            " -fno-pie -pthread -ffp-contract=off -fno-strict-aliasing -fwrapv -fno-delete-null-pointer-checks" +
            " -D_GNU_SOURCE -D_FILE_OFFSET_BITS=64 -D_TIME_BITS=64 -Wno-psabi";

        /// <summary>[cizim-saati] The C library's calls that reach the HAL's own clock and calendar instead (rw_clock.cpp), by the names glibc's headers give them with a 64-bit time_t and without.</summary>
        private const string GccWraps = "time __time64 localtime __localtime64 localtime_r __localtime64_r gmtime __gmtime64 gmtime_r __gmtime64_r mktime __mktime64" +
            " timegm __timegm64 ctime __ctime64 ctime_r __ctime64_r gettimeofday __gettimeofday64 settimeofday __settimeofday64 asctime asctime_r strftime" +
            " getenv setenv unsetenv tzset rand srand";

        private static string GccFlags(bool c) => GccBaseFlags + (c ? " -std=gnu11" : " -std=gnu++17") +
            (Esp32Gcc.Clang ? string.Empty : " -fno-isolate-erroneous-paths-dereference");

        private string GccShimFlags => GccFlags(false) + ShimDefines.Replace(" /D", " -D");

        /// <summary>Compiles sources to objects, several at once; null when one failed (its messages are in the result).</summary>
        private static List<string>? GccObjects(IReadOnlyList<string> sources, string includeArgs, string objRoot, StringBuilder log, Esp32BuildResult result, IReadOnlyList<SketchSourceFile> files)
        {
            Directory.CreateDirectory(objRoot);
            var objects = new string[sources.Count];
            var outputs = new string[sources.Count];
            var exits = new int[sources.Count];
            Parallel.For(0, sources.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) }, i =>
            {
                string source = sources[i];
                bool c = string.Equals(Path.GetExtension(source), ".c", StringComparison.Ordinal);
                objects[i] = Path.Combine(objRoot, i.ToString(CultureInfo.InvariantCulture) + "-" + SafeName(Path.GetFileNameWithoutExtension(source)) + ".o");
                string args = GccFlags(c) + includeArgs + " -c " + (c ? "-x c " : string.Empty) + "\"" + source + "\" -o \"" + objects[i] + "\"";
                exits[i] = Esp32Gcc.Run(Esp32Gcc.Compiler!, args, objRoot, out string output);
                outputs[i] = "g++ " + args + "\n" + output;
            });
            foreach (string text in outputs)
            {
                log.AppendLine(text);
                ParseGcc(text, null, files, result.Diagnostics);
            }

            return exits.All(e => e == 0) ? objects.ToList() : null;
        }

        /// <summary>The sketch's own unit compiled and everything linked into its program.</summary>
        private static int GccLink(string cppPath, string includeArgs, IReadOnlyList<string> objects, string shimLibrary, string program, string buildDir, StringBuilder log,
            Esp32BuildResult result, IReadOnlyList<SketchSourceFile> files)
        {
            string sketch = Path.Combine(buildDir, "sketch.ino.o");
            string args = GccFlags(false) + includeArgs + " -c \"" + cppPath + "\" -o \"" + sketch + "\"";
            int exit = Esp32Gcc.Run(Esp32Gcc.Compiler!, args, buildDir, out string output);
            log.AppendLine("g++ " + args).Append(output);
            ParseGcc(output, cppPath, files, result.Diagnostics);
            if (exit != 0) return exit;

            var link = new StringBuilder("-m32 -static -no-pie -pthread -s -o \"").Append(program).Append("\" \"").Append(sketch).Append('"');
            foreach (string o in objects) link.Append(" \"").Append(o).Append('"');
            link.Append(" \"").Append(Path.Combine(Path.GetDirectoryName(shimLibrary)!, GccHostObject)).Append('"');
            foreach (string name in GccWraps.Split(' ')) link.Append(" -Wl,--wrap=").Append(name);
            link.Append(" -Wl,--whole-archive \"").Append(shimLibrary).Append("\" -Wl,--no-whole-archive");
            exit = Esp32Gcc.Run(Esp32Gcc.Compiler!, link.ToString(), buildDir, out output);
            log.AppendLine("g++ " + link).Append(output);
            ParseGcc(output, cppPath, files, result.Diagnostics);
            return exit;
        }

        /// <summary>The HAL's archive and the sketch host's object under <paramref name="temp"/>; false when the build failed.</summary>
        private bool GccShim(IEnumerable<string> names, string include, string temp, string library, StringBuilder log, Esp32BuildResult result)
        {
            var sources = names.Select(n => Path.Combine(include, n)).ToList();
            string extra = ShimDefines.Replace(" /D", " -D") + " -I\"" + include + "\"";
            var objects = GccObjects(sources, extra, Path.Combine(temp, "obj"), log, result, Array.Empty<SketchSourceFile>());
            var host = objects == null ? null
                : GccObjects(new[] { Path.Combine(include, "host", "rw_sketch_host.cpp") }, extra, Path.Combine(temp, "hostobj"), log, result, Array.Empty<SketchSourceFile>());
            if (objects == null || host == null)
            {
                result.Diagnostics.Add(new CompilerDiagnostic { Severity = CompilerSeverity.Error, Code = "RW0005", Message = "ESP32 HAL katmanı derlenemedi." });
                return false;
            }

            File.Move(host[0], Path.Combine(temp, GccHostObject));
            Directory.Delete(Path.Combine(temp, "hostobj"), true);
            string args = "rcs \"" + Path.Combine(temp, library) + "\" " + string.Join(" ", objects.Select(o => "\"" + o + "\""));
            string beside = Path.Combine(Path.GetDirectoryName(Esp32Gcc.Compiler!)!, "ar");
            if (Esp32Gcc.Run(File.Exists(beside) ? beside : "ar", args, temp, out string output) != 0)
            {
                log.AppendLine("ar " + args).Append(output);
                result.Diagnostics.Add(new CompilerDiagnostic { Severity = CompilerSeverity.Error, Code = "RW0005", Message = "ESP32 HAL katmanı arşivlenemedi." });
                return false;
            }

            return true;
        }

        private static readonly Regex GccLine = new Regex(
            @"^(?<file>[^:\s][^:]*):(?<line>\d+):(?:(?<col>\d+):)?\s*(?<kind>fatal error|error|warning|note):\s*(?<msg>.*?)(?:\s*\[(?<code>-W[^\]]+)\])?$",
            RegexOptions.Compiled);

        private static readonly Regex GccUndefined = new Regex(@"(?:(?<file>[^:\s][^:]*\.(?:ino|cpp|c|h)):(?<line>\d+):\s*)?undefined reference to [`'](?<name>[^']+)'", RegexOptions.Compiled);

        internal static void ParseGcc(string output, string? generatedCpp, IReadOnlyList<SketchSourceFile> files, List<CompilerDiagnostic> into)
        {
            var missing = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                var m = GccLine.Match(line);
                if (m.Success)
                {
                    into.Add(new CompilerDiagnostic
                    {
                        File = MapFile(m.Groups["file"].Value, generatedCpp, files),
                        Line = int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture),
                        Column = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value, CultureInfo.InvariantCulture) : 0,
                        Severity = Severity(m.Groups["kind"].Value),
                        Code = m.Groups["code"].Success ? m.Groups["code"].Value : "GCC",
                        Message = m.Groups["msg"].Value.Trim()
                    });
                    continue;
                }

                m = GccUndefined.Match(line);
                if (!m.Success || !missing.Add(m.Groups["name"].Value)) continue;
                string name = m.Groups["name"].Value;
                into.Add(new CompilerDiagnostic
                {
                    File = m.Groups["file"].Success ? MapFile(m.Groups["file"].Value, generatedCpp, files) : files.Count > 0 ? files[0].Path : string.Empty,
                    Line = m.Groups["line"].Success ? int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture) : 0,
                    Severity = CompilerSeverity.Error,
                    Code = "LD",
                    Message = name == "setup()" ? "'setup()' tanımlı değil: kodda void setup() işlevi olmalı"
                        : name == "loop()" ? "'loop()' tanımlı değil: kodda void loop() işlevi olmalı"
                        : "undefined reference to '" + name + "'"
                });
            }
        }
    }
}
