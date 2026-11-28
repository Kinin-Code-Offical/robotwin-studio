using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace RobotWin.Studio
{
    public partial class App
    {
        /// <summary>
        /// [soak] --soak report.md [--soak-seconds 20] [--soak-filter id,id] [--soak-rounds 2]: every world template opened,
        /// run live, stopped and closed, round after round. After each close the memory is measured after a full
        /// collection, and a weak reference to the closed world's document says whether anything still holds it (an event
        /// handler, a static list, a timer): a world that stays after its tab is closed is a leak, and so is memory that
        /// grows from round to round with the same worlds.
        /// </summary>
        private void RunSoak(MainWindow window, string path, string? seconds)
        {
            double secs = seconds != null ? double.Parse(seconds, CultureInfo.InvariantCulture) : 20;
            int rounds = int.TryParse(Environment.GetCommandLineArgs().SkipWhile(a => a != "--soak-rounds").Skip(1).FirstOrDefault(), out int r) ? Math.Max(1, r) : 2;
            var only = Environment.GetCommandLineArgs().SkipWhile(a => a != "--soak-filter").Skip(1).FirstOrDefault()?.Split(',');
            var templates = Examples.WorldTemplates.All.Where(t => only == null || only.Any(o => t.Id.Contains(o, StringComparison.OrdinalIgnoreCase))).ToList();
            window.Width = 1280;
            window.Height = 800;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -1500;
            window.Top = 0;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();

            static (double Managed, double WorkingSet) Measure()
            {
                for (int i = 0; i < 3; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                return (GC.GetTotalMemory(true) / 1048576.0, Environment.WorkingSet / 1048576.0);
            }

            var log = new StringBuilder();
            var c = CultureInfo.InvariantCulture;
            var baseline = Measure();
            log.AppendLine($"# Dayanıklılık turu · {DateTime.Now:yyyy-MM-dd HH:mm} · {secs:0.#} s/şablon · {rounds} tur · {templates.Count} şablon");
            log.AppendLine();
            log.AppendLine(string.Format(c, "Başlangıç: yönetilen {0:0.0} MB, çalışma kümesi {1:0} MB.", baseline.Managed, baseline.WorkingSet));
            log.AppendLine();
            log.AppendLine("| Tur | Şablon | Çalışırken (MB) | Kapandıktan sonra (MB) | Çalışma kümesi (MB) | Dünya bırakıldı |");
            log.AppendLine("|---|---|---|---|---|---|");
            var kept = new List<(string Id, WeakReference Doc)>();
            var afterRound = new List<double>();
            int round = 0, index = -1, phase = 0;
            var phaseStart = DateTime.Now;
            double running = 0;
            OpenDocumentRef? current = null;
            var layoutLog = new StringBuilder();
            bool layoutStarted = false;

            void Write()
            {
                try
                {
                    File.WriteAllText(path, log.ToString());
                }
                catch (IOException)
                {
                }
            }

            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += (_, _) =>
            {
                double elapsed = (DateTime.Now - phaseStart).TotalSeconds;
                switch (phase)
                {
                    case 0:
                        index++;
                        if (index >= templates.Count)
                        {
                            afterRound.Add(Measure().Managed);
                            index = 0;
                            round++;
                            if (round >= rounds)
                            {
                                timer.Stop();
                                Finish();
                                window.ForceClose();
                                return;
                            }
                        }

                        window.NewWorld(templates[index].Build());
                        window.Navigate("world");
                        current = new OpenDocumentRef(Shell.Workspace.Current.ActiveDocument);
                        phase = 1;
                        phaseStart = DateTime.Now;
                        break;
                    case 1 when elapsed > 1.0:
                        window.RunWorldForBench();
                        phase = 2;
                        phaseStart = DateTime.Now;
                        break;
                    case 2 when !layoutStarted && elapsed > secs - 1.2 && elapsed <= secs:
                        StartLayoutCount();
                        layoutStarted = true;
                        break;
                    case 2 when elapsed > secs:
                        if (layoutStarted && layoutLog.Length == 0) ReportLayoutLoops(window, layoutLog);
                        running = GC.GetTotalMemory(false) / 1048576.0;
                        window.StopWorldForBench();
                        if (current?.Doc is { } doc) Shell.Workspace.Current.Close(doc);
                        phase = 3;
                        phaseStart = DateTime.Now;
                        break;
                    case 3 when elapsed > 1.0:
                    {
                        var m = Measure();
                        bool released = current?.Release() ?? true;
                        if (current != null) kept.Add((templates[index].Id, current.Weak));
                        log.AppendLine(string.Format(c, "| {0} | {1} | {2:0.0} | {3:0.0} | {4:0} | {5} |", round + 1, templates[index].Id, running, m.Managed, m.WorkingSet, released ? "evet" : "**hayır**"));
                        current = null;
                        Write();
                        phase = 0;
                        break;
                    }
                }
            };

            void Finish()
            {
                var final = Measure();
                int alive = kept.Count(k => k.Doc.IsAlive);
                log.AppendLine();
                log.AppendLine(string.Format(c, "Son: yönetilen {0:0.0} MB, çalışma kümesi {1:0} MB.", final.Managed, final.WorkingSet));
                log.AppendLine(string.Format(c, "Turların sonunda yönetilen bellek: {0}.", string.Join(" → ", afterRound.Select(v => v.ToString("0.0", c) + " MB"))));
                if (afterRound.Count >= 2)
                    log.AppendLine(string.Format(c, "Aynı dünyalarla bir turdan öbürüne büyüme: {0:+0.0;-0.0} MB.", afterRound[afterRound.Count - 1] - afterRound[afterRound.Count - 2]));
                log.AppendLine(alive == 0
                    ? "Kapanan dünyaların hepsi bellekten bırakıldı."
                            : $"Kapandığı halde bellekte kalan dünya: {alive} ({string.Join(", ", kept.Where(k => k.Doc.IsAlive).Select(k => k.Id).Distinct())}).");
                log.Append(layoutLog);
                Write();
            }

            timer.Start();
        }

        /// <summary>[soak] The document a template opened: held strongly until it is closed, then only weakly.</summary>
        private sealed class OpenDocumentRef
        {
            public OpenDocumentRef(Shell.OpenDocument doc)
            {
                Doc = doc;
                Weak = new WeakReference(doc);
            }

            public Shell.OpenDocument? Doc { get; private set; }

            public WeakReference Weak { get; }

            /// <summary>Lets go of the strong hold; true when nothing else holds the document after a full collection.</summary>
            public bool Release()
            {
                Doc = null;
                for (int i = 0; i < 3; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                return !Weak.IsAlive;
            }
        }
    }
}
