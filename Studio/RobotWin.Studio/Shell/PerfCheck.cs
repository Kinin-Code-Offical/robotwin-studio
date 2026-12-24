using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [perf] The automatic performance regression check (<c>--perf-check</c>): every world template runs headless, with the
    /// bodies' shapes the world page uses, for the same simulated time, and what one simulated second costs (best of three,
    /// after a warm-up, each world in a process of its own) is set against a baseline.
    /// Each cost is also divided by a fixed CPU workload timed in the same run, so a baseline from another computer still
    /// means something; on the same computer the raw times are compared. [d19-10] That workload is a plain floating-point
    /// kernel, not the engine: it was 64 boxes' physics, which got slower with the physics itself and made a slower engine
    /// look faster by its scores. A baseline timed with the old workload ("calibration" missing) is compared by raw times
    /// on the same computer only. Slower than the tolerance is a regression: the
    /// report says which and the exit code is 1. <c>--perf-update</c> makes the run the new baseline.
    /// </summary>
    internal static class PerfCheck
    {
        public const string DefaultBaseline = "tools/perf/baseline.json";

        private sealed class Entry
        {
            public string Id = string.Empty;
            public double MsPerSecond = double.NaN;   // wall time per simulated second (ms)
            public double Score = double.NaN;         // the same over the calibration (dimensionless)
            public string? Error;
            public string Parts = string.Empty;       // where the time went, for the report
        }

        /// <summary>
        /// The check runs the code as the app does, tiered and with dynamic PGO, but in a process where methods start to be
        /// counted for the optimising tier at once (no 100 ms delay), and each world is warmed up long enough to be measured
        /// on its optimised code. With .NET's default delay a world measured early in a run still ran partly unoptimised
        /// code (the car cost 277 ms per simulated second measured alone, 103 after four other worlds). The check once ran
        /// with tiered compilation off instead; that is not how the app runs: without PGO .NET 10 ran our physics 26 % slower
        /// than .NET 9, with it 32 % faster (the SCARA cell: 108, 87 and 59 ms per simulated second). Unless this already is
        /// that process, the app starts itself again so and returns its exit code.
        /// </summary>
        public static int? RunFullyOptimised(string[] args)
        {
            if (Environment.GetEnvironmentVariable(ChildMarker) == "1" || Environment.ProcessPath is not { } exe) return null;
            var start = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in args) start.ArgumentList.Add(a);
            start.Environment[ChildMarker] = "1";
            start.Environment["DOTNET_TieredPGO"] = "1";
            start.Environment["DOTNET_TC_CallCountingDelayMs"] = "0";
            start.Environment.Remove("DOTNET_TieredCompilation");
            using var child = Process.Start(start);
            if (child == null) return null;
            child.WaitForExit();
            return child.ExitCode;
        }

        private const string ChildMarker = "ROBOTWIN_PERF_CHECK";

        /// <summary>Simulated time each world runs before it is timed: its methods reach the optimising tier.</summary>
        private const double WarmUp = 0.5;

        public static int Run(string reportPath, string? baselinePath, bool update, double seconds, double tolerance, IReadOnlyCollection<string>? only, string? jsonPath = null)
        {
            baselinePath ??= Path.Combine(RepoRoot() ?? AppContext.BaseDirectory, DefaultBaseline);
            var report = new StringBuilder();
            report.AppendLine($"RobotWin Studio performans denetimi · {DateTime.Now:yyyy-MM-dd HH:mm} · {seconds.ToString("0.##", CultureInfo.InvariantCulture)} s/şablon · tolerans %{tolerance * 100:0}");
            double calibration = Environment.GetEnvironmentVariable(OneMarker) != null ? 1 : Calibrate();   // a child's time is scored by its parent
            report.AppendLine($"Kalibrasyon (sabit işlemci yükü, {CalibrationKind}): {calibration.ToString("0.0", CultureInfo.InvariantCulture)} ms");
            Write(reportPath, report);

            var chosen = Examples.WorldTemplates.All.Where(t => only == null || only.Contains(t.Id)).ToList();
            var entries = new List<Entry>();
            // [e-sira-etkisi] each world measured in a process of its own: what one leaves (its methods' profile, the heap,
            // the thread pool) is not in the next one's time; in one process a light world measured after a heavy one came
            // out up to 15 % slower
            bool isolated = chosen.Count > 1 && Environment.GetEnvironmentVariable(OneMarker) == null && Environment.ProcessPath != null;
            if (isolated)
            {
                foreach (var template in chosen)
                {
                    var e = MeasureInItsOwnProcess(template.Id, seconds);
                    e.Score = e.MsPerSecond / calibration;
                    entries.Add(e);
                    report.AppendLine(Line(e));
                    Write(reportPath, report);
                }
            }
            else
                MeasureHere(chosen, seconds, calibration, entries, report, reportPath);

            if (Environment.GetEnvironmentVariable(OneMarker) is { Length: > 0 } onePath)
            {
                // [e-sira-etkisi] the child: its world's time for the parent, which compares and saves
                var one = entries.FirstOrDefault();
                var node = new JsonObject { ["ms_per_s"] = one?.MsPerSecond, ["parts"] = one?.Parts, ["error"] = one == null ? "no template" : one.Error };
                File.WriteAllText(onePath, node.ToJsonString(), new UTF8Encoding(false));
                return 0;
            }

            return Compare(report, reportPath, baselinePath, update, tolerance, only, jsonPath, calibration, seconds, entries);
        }

        /// <summary>[e-sira-etkisi] Where the child writes its world's time; set, the process measures only its one world.</summary>
        private const string OneMarker = "ROBOTWIN_PERF_ONE";

        private static string Line(Entry e) => e.Error == null
            ? $"{e.Id,-16} {e.MsPerSecond.ToString("0.0", CultureInfo.InvariantCulture),9} ms/s   puan {e.Score.ToString("0.00", CultureInfo.InvariantCulture),7}   {e.Parts}"
            : $"{e.Id,-16} HATA: {e.Error}";

        /// <summary>[e-sira-etkisi] One world measured by a fresh copy of the app, run as the check's own process is (tiered, PGO, no call-counting delay).</summary>
        private static Entry MeasureInItsOwnProcess(string id, double seconds)
        {
            var e = new Entry { Id = id };
            string result = Path.Combine(Path.GetTempPath(), "robotwin-perf-" + Guid.NewGuid().ToString("N") + ".json");
            string log = Path.ChangeExtension(result, ".txt");
            try
            {
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                foreach (var a in new[] { "--perf-check", log, "--perf-filter", id, "--perf-seconds", seconds.ToString("R", CultureInfo.InvariantCulture) }) start.ArgumentList.Add(a);
                start.Environment[ChildMarker] = "1";
                start.Environment[OneMarker] = result;
                start.Environment["DOTNET_TieredPGO"] = "1";
                start.Environment["DOTNET_TC_CallCountingDelayMs"] = "0";
                start.Environment.Remove("DOTNET_TieredCompilation");
                using var child = Process.Start(start);
                if (child == null)
                {
                    e.Error = "ölçüm süreci başlamadı";
                    return e;
                }

                child.WaitForExit();
                if (!File.Exists(result) || JsonNode.Parse(File.ReadAllText(result)) is not JsonObject o)
                {
                    e.Error = "ölçüm süreci sonuç yazmadı (çıkış kodu " + child.ExitCode.ToString(CultureInfo.InvariantCulture) + ")";
                    return e;
                }

                e.Error = (string?)o["error"];
                e.MsPerSecond = (double?)o["ms_per_s"] ?? double.NaN;
                e.Parts = (string?)o["parts"] ?? string.Empty;
                return e;
            }
            catch (Exception ex) when (ex is IOException || ex is System.ComponentModel.Win32Exception || ex is JsonException || ex is InvalidOperationException)
            {
                e.Error = ex.Message;
                return e;
            }
            finally
            {
                foreach (var f in new[] { result, log })
                    try
                    {
                        File.Delete(f);
                    }
                    catch (IOException)
                    {
                    }
            }
        }

        /// <summary>The worlds measured one after another in this process (one world: the child of an isolated check).</summary>
        private static void MeasureHere(List<Examples.WorldTemplate> chosen, double seconds, double calibration, List<Entry> entries, StringBuilder report, string reportPath)
        {
            // Every world once, untimed, first: the code they share reaches the optimising tier before any is timed (that
            // takes wall time, and a light world's warm-up is a few milliseconds of it).
            foreach (var template in chosen)
            {
                try
                {
                    // a light world's half second is a few milliseconds: again until its code has had time to be optimised
                    // (this pass is not timed, so how long it runs changes nothing that is)
                    var warm = Stopwatch.StartNew();
                    for (int rep = 0; rep < 40 && (rep == 0 || warm.ElapsedMilliseconds < 1500); rep++) Measure(template, WarmUp);   // [e-sira-etkisi] alone in its process, no other world warms the code it shares
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is KeyNotFoundException || ex is NotSupportedException || ex is ApiException)
                {
                }
            }

            System.Threading.Thread.Sleep(500);   // the optimising compiler works in the background
            foreach (var template in chosen)
            {
                var e = new Entry { Id = template.Id };
                entries.Add(e);
                try
                {
                    double best = double.PositiveInfinity;
                    for (int rep = 0; rep < 3; rep++)   // [e-sira-etkisi] best of three: a run's spread was ±10 %
                    {
                        // the worlds before leave garbage that the collector would otherwise sweep while this one is timed
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        var (ms, parts) = Measure(template, seconds);
                        if (ms >= best) continue;
                        best = ms;
                        e.Parts = parts;
                    }

                    e.MsPerSecond = best / seconds;
                    e.Score = e.MsPerSecond / calibration;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is KeyNotFoundException || ex is NotSupportedException || ex is ApiException)
                {
                    e.Error = ex.Message;
                }

                report.AppendLine(Line(e));
                Write(reportPath, report);
            }
        }

        private static int Compare(StringBuilder report, string reportPath, string baselinePath, bool update, double tolerance, IReadOnlyCollection<string>? only, string? jsonPath, double calibration, double seconds, List<Entry> entries)
        {
            var baseline = Load(baselinePath);
            int regressions = 0;
            if (baseline == null)
            {
                report.AppendLine($"Karşılaştırılacak ölçüm yok ({baselinePath}): bu koşu ölçüm olarak kaydedildi.");
                update = true;
            }
            else
            {
                // The same computer (calibration within 15 %): the raw times; another one: the scores. [d19-10] A baseline timed
                // with the old, engine-made workload has no score to compare: its raw times, on a computer of as many cores.
                bool sameMachine = baseline.Value.SameKind
                    ? Math.Abs(calibration / baseline.Value.Calibration - 1) < 0.15
                    : baseline.Value.Machine == Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture) + " çekirdek";
                if (!baseline.Value.SameKind)
                    report.AppendLine(sameMachine
                        ? "Ölçüm eski kalibrasyonla (motorun kendi fiziği): yalnız ham süreler karşılaştırılıyor."
                        : "Ölçüm eski kalibrasyonla ve başka bir bilgisayarda: karşılaştırılamaz; --perf-update ile yeniden ölçün.");
                report.AppendLine();
                report.AppendLine($"Karşılaştırma ({baseline.Value.Created}, {(sameMachine ? "aynı bilgisayar: süreler" : "başka bilgisayar: kalibrasyona göre puanlar")}):");
                foreach (var e in entries.Where(x => x.Error == null && (baseline.Value.SameKind || sameMachine)))
                {
                    if (!baseline.Value.Entries.TryGetValue(e.Id, out var b)) continue;
                    double before = sameMachine ? b.MsPerSecond : b.Score, now = sameMachine ? e.MsPerSecond : e.Score;
                    if (!(before > 0)) continue;
                    double change = now / before - 1;
                    bool slower = change > tolerance;
                    if (slower) regressions++;
                    report.AppendLine($"{e.Id,-16} {Signed(change),8}   {(slower ? "YAVAŞLADI" : change < -tolerance ? "hızlandı" : "aynı")}");
                }

                foreach (var gone in baseline.Value.Entries.Keys.Where(k => entries.All(e => e.Id != k) && only == null))
                    report.AppendLine($"{gone,-16} (artık şablon değil)");
                report.AppendLine(regressions == 0 ? "Gerileme yok." : $"{regressions} şablonda gerileme var.");
            }

            if (update)
            {
                Save(baselinePath, calibration, seconds, entries);
                report.AppendLine("Ölçüm kaydedildi: " + baselinePath);
            }

            if (jsonPath != null)
            {
                // [d19-10] this run as the baseline's format, with the build it measured: tools/scripts/perf_history.py adds it to the history
                Save(jsonPath, calibration, seconds, entries);
                report.AppendLine("Koşu kaydedildi: " + jsonPath);
            }

            Write(reportPath, report);
            return regressions > 0 ? 1 : 0;
        }

        /// <summary>
        /// One run of a template: built and warmed up (firmware built, caches filled), then timed (ms), with where the time
        /// went: the boards' code, the circuit (with its solver's substeps per simulated second), and the mechanics' parts as
        /// the physics times them.
        /// </summary>
        private static (double Ms, string Parts) Measure(Examples.WorldTemplate template, double seconds)
        {
            var options = new RunnerOptions { Esp32Builder = Automation.StudioApiHost.BuildEsp32, Rp2040Builder = Automation.StudioApiHost.BuildRp2040, AvrBuilder = Automation.StudioApiHost.BuildAvr };
            options.FirmwareSearchPath.Add(Path.Combine(AppContext.BaseDirectory, "Firmware"));
            // The bodies' shapes the world page gives the physics (the parts' 3D hulls, the cables' real pins), not the
            // headless tool's boxes: what a world costs in the app.
            var world = template.Build();
            using var runner = new WorldRunner(world, options, Automation.StudioApiHost.SceneGeometry.For(world));
            runner.Step(WarmUp);
            var run = new RunnerEngine(runner).Telemetry;
            double[] Physics()
            {
                var t = run.Times;
                return new[] { t.Bodies, t.Cables, t.Liquids, t.Thermal, t.Drives, t.Air, t.Scripts, t.Sensors };
            }

            var before = Physics();
            double fw0 = runner.FirmwareSeconds, ck0 = runner.CircuitSeconds;
            long steps0 = runner.CircuitSubsteps;
            var watch = Stopwatch.StartNew();
            runner.Step(seconds);
            double ms = watch.Elapsed.TotalMilliseconds;
            var after = Physics();
            string[] names = { "gövdeler", "kablolar", "sıvılar", "ısı", "sürücüler", "hava", "betikler", "sensörler" };
            var parts = new List<(string Name, double Ms)>
            {
                ("yazılım", (runner.FirmwareSeconds - fw0) * 1000),
                ($"devre ({((runner.CircuitSubsteps - steps0) / seconds).ToString("0", CultureInfo.InvariantCulture)} adım/s)", (runner.CircuitSeconds - ck0) * 1000)
            };
            for (int i = 0; i < names.Length; i++) parts.Add((names[i], (after[i] - before[i]) * 1000));
            return (ms, string.Join(" · ", parts.Where(p => p.Ms / ms >= 0.05).OrderByDescending(p => p.Ms)
                .Select(p => p.Name + " %" + (p.Ms / ms * 100).ToString("0", CultureInfo.InvariantCulture))));
        }

        /// <summary>
        /// A fixed piece of our own work, timed the same way: 64 boxes falling into a pile for 1 s at the solver's step,
        /// best of three (ms). What the templates cost is set against it.
        /// </summary>
        /// <summary>[d19-10] The workload the costs are divided by, and its name in a saved run.</summary>
        public const string CalibrationKind = "cpu-1";

        private static double _sink;

        /// <summary>
        /// [d19-10] A fixed CPU workload of the solvers' kind, none of the engine's code in it: a 384 × 384 matrix product
        /// (dense floating point over a little more memory than the caches hold close) and a square-root and sine sum, one
        /// thread, the best of five.
        /// </summary>
        private static double Calibrate()
        {
            const int n = 384;
            var a = new double[n * n];
            var b = new double[n * n];
            var c = new double[n * n];
            for (int i = 0; i < a.Length; i++)
            {
                a[i] = Math.Sin(i * 0.001);
                b[i] = Math.Cos(i * 0.002);
            }

            double best = double.PositiveInfinity;
            for (int rep = 0; rep < 5; rep++)   // the first ones also bring its code to the optimising tier
            {
                Array.Clear(c, 0, c.Length);
                var watch = Stopwatch.StartNew();
                for (int i = 0; i < n; i++)
                for (int k = 0; k < n; k++)
                {
                    double aik = a[i * n + k];
                    int bk = k * n, ci = i * n;
                    for (int j = 0; j < n; j++) c[ci + j] += aik * b[bk + j];
                }

                double sum = 0;
                for (int i = 1; i < 6_000_000; i++) sum += Math.Sqrt(i) * Math.Sin(i * 1e-3);
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                _sink += sum + c[n * n / 2];   // kept, so the work is not left out
            }

            return best;
        }

        private static string Signed(double change) =>
            (change >= 0 ? "+" : "−") + Math.Abs(change * 100).ToString("0.0", CultureInfo.InvariantCulture) + " %";

        private static void Write(string path, StringBuilder report)
        {
            try
            {
                File.WriteAllText(path, report.ToString(), new UTF8Encoding(false));
            }
            catch (IOException)
            {
            }
        }

        private readonly record struct Baseline(string Created, double Calibration, Dictionary<string, Entry> Entries, bool SameKind = true, string Machine = "");

        private static Baseline? Load(string path)
        {
            try
            {
                if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject root) return null;
                var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
                if (root["templates"] is JsonObject list)
                    foreach (var (id, node) in list)
                        if (node is JsonObject o)
                            entries[id] = new Entry { Id = id, MsPerSecond = (double?)o["ms_per_s"] ?? double.NaN, Score = (double?)o["score"] ?? double.NaN };
                return new Baseline((string?)root["created"] ?? "?", (double?)root["calibration_ms"] ?? double.NaN, entries,
                    (string?)root["calibration"] == CalibrationKind, (string?)root["machine"] ?? string.Empty);
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is InvalidOperationException || ex is FormatException)
            {
                return null;
            }
        }

        private static void Save(string path, double calibration, double seconds, List<Entry> entries)
        {
            var list = new JsonObject();
            foreach (var e in entries.Where(x => x.Error == null))
                list[e.Id] = new JsonObject { ["ms_per_s"] = Math.Round(e.MsPerSecond, 2), ["score"] = Math.Round(e.Score, 4) };
            var root = new JsonObject
            {
                ["created"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                ["version"] = RobotTwin.CoreSim.Automation.BuildInfo.Version,
                ["commit"] = RobotTwin.CoreSim.Automation.BuildInfo.Commit,
                ["machine"] = Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture) + " çekirdek",
                ["calibration"] = CalibrationKind,
                ["calibration_ms"] = Math.Round(calibration, 2),
                ["seconds"] = seconds,
                ["templates"] = list
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n", new UTF8Encoding(false));
        }

        /// <summary>The repository the app runs from (its tools/ next to Studio/), for the default baseline; null when installed.</summary>
        private static string? RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "tools")) && Directory.Exists(Path.Combine(dir.FullName, "Studio"))) return dir.FullName;
                dir = dir.Parent;
            }

            return null;
        }
    }
}
