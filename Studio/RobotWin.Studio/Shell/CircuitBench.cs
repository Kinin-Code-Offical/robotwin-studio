using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [skop-hiz] --bench-circuit file [--bench-filter rc-filter,…]: a ready circuit runs with its oscilloscope open, in a real window off the
    /// screen; what a frame costs the UI's thread, and what it costs the thread WPF draws on, which no frame time shows.
    /// </summary>
    internal static class CircuitBench
    {
        [DllImport("kernel32.dll")] private static extern IntPtr OpenThread(uint access, bool inherit, uint id);

        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        [DllImport("ntdll.dll")] private static extern int NtQueryInformationThread(IntPtr thread, int what, out IntPtr start, int length, IntPtr returned);

        public static void Run(MainWindow window, string path, double seconds, string[] ids)
        {
            window.Width = 1600;
            window.Height = 960;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -1800;
            window.Top = 0;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            Simulation.RunPriority.InFront = true;
            Perf.Start();
            var log = new StringBuilder();
            int index = -1, phase = 0, frames = 0;
            var since = Stopwatch.StartNew();
            (double Ui, double Draw, double All) before = default;
            double simBefore = 0, moves = double.NaN;
            System.Windows.Media.CompositionTarget.Rendering += (_, _) => frames++;
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                var sim = Workspace.Current.Simulation;
                switch (phase)
                {
                    case 0:
                        sim.Stop();
                        if (++index >= ids.Length)
                        {
                            timer.Stop();
                            File.WriteAllText(path, log.ToString());
                            window.ForceClose();
                            return;
                        }

                        Workspace.Current.Load(Examples.ExampleProjects.All.First(x => x.Id == ids[index]).Build(), null);
                        window.Navigate("schematic");
                        window.PrepareSnapshot("schematic", "0.05", "scope");
                        sim.Stop();
                        sim.Start();
                        phase = 1;
                        since.Restart();
                        moves = double.NaN;
                        break;
                    case 1:
                        if (double.IsNaN(moves) && sim.Time > 0) moves = since.Elapsed.TotalSeconds;
                        if (since.Elapsed.TotalSeconds < 4) break;   // the compiler's own work is over
                        phase = 2;
                        frames = 0;
                        before = Spent();
                        simBefore = sim.Time;
                        since.Restart();
                        Perf.BeginRecording();
                        break;
                    case 2 when since.Elapsed.TotalSeconds > seconds:
                        var now = Spent();
                        double s = since.Elapsed.TotalSeconds, n = Math.Max(1, frames);
                        log.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,-16} {1,5:0} kare/s  kare başına: arayüz {2:0.00} ms · çizim ipliği {3:0.00} ms · hepsi {4:0.00} ms  | devre ×{5:0.00} · {6}", ids[index],
                            frames / s, (now.Ui - before.Ui) / n, (now.Draw - before.Draw) / n, (now.All - before.All) / n, (sim.Time - simBefore) / s, (double.IsNaN(moves) ? "durdu" : moves.ToString("0.0", CultureInfo.InvariantCulture) + " s sonra yürüdü") + " · " + sim.State + " · " + Perf.EndRecording()));
                        phase = 0;
                        break;
                }
            };
            timer.Start();
        }

        /// <summary>Processor time spent so far (ms): by the UI's thread, by WPF's drawing thread, by all of them.</summary>
        private static (double Ui, double Draw, double All) Spent()
        {
            using var me = Process.GetCurrentProcess();
            var wpf = me.Modules.Cast<ProcessModule>().First(m => m.ModuleName.StartsWith("wpfgfx", StringComparison.OrdinalIgnoreCase));
            long from = wpf.BaseAddress.ToInt64(), to = from + wpf.ModuleMemorySize;
            int ui = (int)GetCurrentThreadId();
            double own = 0, draw = 0;
            foreach (ProcessThread t in me.Threads)
            {
                double ms;
                try
                {
                    ms = t.TotalProcessorTime.TotalMilliseconds;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    continue;   // it ended meanwhile
                }

                if (t.Id == ui) own += ms;
                else if (Start(t.Id) is var a && a >= from && a < to) draw += ms;
            }

            return (own, draw, me.TotalProcessorTime.TotalMilliseconds);
        }

        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        private static long Start(int id)
        {
            var h = OpenThread(0x0040, false, (uint)id);
            if (h == IntPtr.Zero) return 0;
            NtQueryInformationThread(h, 9, out var at, IntPtr.Size, IntPtr.Zero);
            CloseHandle(h);
            return at.ToInt64();
        }
    }
}
