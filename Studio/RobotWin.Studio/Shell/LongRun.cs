using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Automation;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [longrun] The long-run check (<c>--longrun report.md [--longrun-seconds 120] [--longrun-filter id,id]</c>): every world
    /// template runs headless, with the bodies' shapes the world page uses, for minutes of simulated time in one-second
    /// chunks, watched for what only shows up late: the solver halting, an exception, a body's pose turning NaN or flying
    /// off, and memory that keeps growing while it runs (a list never trimmed) or stays after the run is disposed. Failures
    /// and warnings the run reports are counted (a template may mean them: a fuse that blows). Exit code 1 when a template
    /// has a problem.
    /// </summary>
    internal static class LongRun
    {
        /// <summary>Growth while running (from the 10th simulated second to the end) or kept after disposal that is a problem (MB).</summary>
        public const double MemoryLimitMb = 16;

        public static int Run(string reportPath, double seconds, string[]? only)
        {
            var c = CultureInfo.InvariantCulture;
            var templates = Examples.WorldTemplates.All.Where(t => only == null || only.Any(o => t.Id.Contains(o, StringComparison.OrdinalIgnoreCase))).ToList();
            var report = new StringBuilder();
            report.AppendLine(string.Format(c, "# Uzun koşu · {0:yyyy-MM-dd HH:mm} · {1:0} s/şablon · {2} şablon", DateTime.Now, seconds, templates.Count));
            report.AppendLine();
            report.AppendLine("| Şablon | Koşulan (s) | Süre (s) | Arıza / uyarı | Çalışırken büyüme (MB) | Sonra kalan (MB) | Durum |");
            report.AppendLine("|---|---|---|---|---|---|---|");
            var notes = new List<string>();
            int problems = 0;
            foreach (var t in templates)
            {
                double before = Managed(), covered = 0, growth = double.NaN;
                int failures = 0, warnings = 0;
                string status = "tamam";
                var first = new List<string>();
                var watch = Stopwatch.StartNew();
                try
                {
                    var options = new RunnerOptions { Esp32Builder = Automation.StudioApiHost.BuildEsp32, Rp2040Builder = Automation.StudioApiHost.BuildRp2040, AvrBuilder = Automation.StudioApiHost.BuildAvr };
                    options.FirmwareSearchPath.Add(Path.Combine(AppContext.BaseDirectory, "Firmware"));
                    var world = t.Build();
                    using (var runner = new WorldRunner(world, options, Automation.StudioApiHost.SceneGeometry.For(world)))
                    {
                        double mark = double.NaN;
                        for (int s = 0; covered < seconds - 1e-9; s++)
                        {
                            double got = runner.Step(Math.Min(1, seconds - covered));
                            covered += got;
                            foreach (var e in runner.DrainEvents())
                            {
                                if (e.Kind == RunnerEventKind.Failure) failures++;
                                else if (e.Kind == RunnerEventKind.Warning) warnings++;
                                else continue;
                                if (first.Count < 3) first.Add(string.Format(c, "{0:0.00} s {1}: {2}", e.Time, e.Source, e.Message));
                            }

                            if (runner.Halted || got <= 0)
                            {
                                status = "durdu: " + runner.HaltReason;
                                break;
                            }

                            if (Broken(runner) is { } broken)
                            {
                                status = broken;
                                break;
                            }

                            if (s == 9) mark = Managed();   // caches, firmware and the cables' state are built by then
                        }

                        if (!double.IsNaN(mark)) growth = Managed() - mark;
                    }
                }
                catch (Exception ex)
                {
                    status = "istisna: " + ex.GetType().Name + ": " + ex.Message;
                }

                double kept = Managed() - before;
                if (status == "tamam" && growth > MemoryLimitMb) status = "bellek çalışırken büyüyor";
                if (status == "tamam" && kept > MemoryLimitMb) status = "bellek koşudan sonra kalıyor";
                if (status != "tamam") problems++;
                report.AppendLine(string.Format(c, "| {0} | {1:0.#} | {2:0.0} | {3} / {4} | {5} | {6:0.0} | {7} |", t.Id, covered, watch.Elapsed.TotalSeconds,
                    failures, warnings, double.IsNaN(growth) ? "–" : growth.ToString("0.0", c), kept, status.Replace("|", "/")));
                if (first.Count > 0) notes.Add("- " + t.Id + ": " + string.Join("; ", first).Replace("\n", " "));
                Console.WriteLine($"{t.Id}: {status}");
            }

            report.AppendLine();
            report.AppendLine(problems == 0 ? "Sorun yok." : problems.ToString(c) + " şablonda sorun var.");
            if (notes.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("İlk arıza ve uyarılar:");
                report.AppendLine();
                foreach (var n in notes) report.AppendLine(n);
            }

            try
            {
                File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
            }
            catch (IOException)
            {
            }

            return problems > 0 ? 1 : 0;
        }

        /// <summary>A body whose pose turned NaN or flew 100 km off, or null when all are well.</summary>
        private static string? Broken(WorldRunner runner)
        {
            foreach (var id in runner.ObjectIds())
            {
                if (!runner.TryGetBody(id, out var b)) continue;
                var p = b.Position;
                if (double.IsNaN(p.X + p.Y + p.Z) || double.IsInfinity(p.X + p.Y + p.Z)) return "konum NaN: " + id;
                if (p.Length > 1e5) return "uçup gitti: " + id;
            }

            return null;
        }

        private static double Managed()
        {
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            return GC.GetTotalMemory(true) / 1048576.0;
        }
    }
}
