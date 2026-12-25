using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [per-surec] Every world template run twice for the same simulated time, once by the world page's session and once by
    /// the runner the API, Python and MCP use, with the bodies' shapes the page draws (<c>--run-parity report.txt
    /// [--parity-only id,id] [--parity-seconds 5] [--parity-share folder]</c>): the bodies, the circuit's signals, the boards' chips and what they
    /// printed must be the same to the last bit. Several of these at once with one empty folder to share do each world once
    /// between them: whoever is free takes the next one. Then what stops the page's run (<see cref="RunStops"/>). Exit code 1 when a world differs
    /// or a stop does not hold.
    /// </summary>
    internal static partial class RunParity
    {
        public static int Run(string reportPath, IReadOnlyCollection<string>? only, double seconds, string? share = null)
        {
            var report = new StringBuilder();
            int differ = 0, ran = 0;
            void Compare(string id, Func<(SortedDictionary<string, long> Page, List<string> Said, SortedDictionary<string, long> Runner, List<string> Told)> both)
            {
                if (only != null && !only.Contains(id)) return;
                if (!Take(share, id)) return;
                ran++;
                var clock = Stopwatch.StartNew();
                string line;
                try
                {
                    var (page, said, runner, told) = both();
                    var found = Differences(page, runner);
                    if (found.Count > 0) differ++;
                    line = $"{id,-20} {(found.Count == 0 ? "AYNI" : "FARKLI")}  {page.Count} değer · {clock.Elapsed.TotalSeconds:0.0} s";
                    foreach (var f in found.Take(8)) line += "\n    " + f;
                    foreach (var s in said.Except(told).Take(12)) line += "\n    yalnız sayfa: " + s;
                    foreach (var s in told.Except(said).Take(12)) line += "\n    yalnız koşucu: " + s;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is ApiException || ex is NotSupportedException)
                {
                    differ++;
                    line = $"{id,-20} HATA  {ex.GetType().Name}: {ex.Message}";
                }

                report.AppendLine(line);
                File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
            }

            foreach (var t in Examples.WorldTemplates.All)
                Compare(t.Id, () =>
                {
                    var page = Page(t.Build(), seconds, out var said, out double? started);
                    return (page, said, Runner(t.Build(), seconds, started, out var told), told);
                });
            foreach (var p in Examples.ExampleProjects.All)   // [devre-kosucu]
                foreach (bool fast in new[] { false, true })   // [devre-hizli]
                    Compare("proje-" + p.Id + (fast ? "-hizli" : string.Empty), () =>
                    {
                        double length = Math.Min(seconds, ProjectSeconds);
                        var page = ProjectPage(p.Build(), length, fast, out var said);
                        return (page, said, ProjectRunner(p.Build(), length, fast, out var told), told);
                    });

            bool stops = true;
            if ((only == null || only.Contains(RunStops.Id)) && Take(share, RunStops.Id))
            {
                var lines = new List<string>();
                stops = RunStops.Run(lines);
                foreach (var l in lines) report.AppendLine(l);
            }

            report.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} dünya ve proje, {1} farklı ({2} s)", ran, differ, seconds));
            File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
            return differ == 0 && stops ? 0 : 1;
        }

        /// <summary>True when this process is the one to do <paramref name="id"/>: the first to make its file in the shared folder.</summary>
        private static bool Take(string? share, string id)
        {
            if (share == null) return true;
            Directory.CreateDirectory(share);
            try
            {
                new FileStream(Path.Combine(share, id), FileMode.CreateNew).Dispose();
                return true;
            }
            catch (IOException) when (File.Exists(Path.Combine(share, id)))
            {
                return false;
            }
        }

        /// <summary>The run in pieces of a frame, as the page asks for them.</summary>
        private const double Piece = 0.02;

        private static SortedDictionary<string, long> Page(WorldDocument world, double seconds, out List<string> said, out double? clock)
        {
            DriveAssembly.Assemble(world);   // as the page does before a run
            var geometry = Automation.StudioApiHost.SceneGeometry.For(world);
            var session = new World.WorldSession(PartLibrary.Default) { Windowless = true, KeepsSerial = true };
            if (!session.Start(world, geometry, out string why, beside: true)) throw new InvalidOperationException(why);   // [baslat-arkada] built as the page has it built
            if (session.ShapesAskedLate > 0) throw new InvalidOperationException($"the build asked {session.ShapesAskedLate} shapes that had not been taken for it");
            clock = session.Clock;
            int n = (int)Math.Round(seconds / Piece);
            for (int i = 0; i < n; i++) session.StepOnce(Piece);
            var state = (session.Engine ?? throw new InvalidOperationException("the page runs no world")).Telemetry.Digest();
            Printed(state, ((RobotTwin.CoreSim.Analysis.Recording.IProbeSource)session).TakeSerial());
            said = session.Log.Select(e => e.Message).Distinct().ToList();
            session.Stop();
            return state;
        }

        private static SortedDictionary<string, long> Runner(WorldDocument world, double seconds, double? clock, out List<string> told)
        {
            world = world.ForRun();
            DriveAssembly.Assemble(world);
            var settings = Shell.AppSettings.Current;
            using var run = new WorldRunner(world, new RunnerOptions
            {
                Library = PartLibrary.Default, Esp32Builder = Automation.StudioApiHost.BuildEsp32, Rp2040Builder = Automation.StudioApiHost.BuildRp2040, AvrBuilder = Automation.StudioApiHost.BuildAvr,
                MaxStep = settings.MaxStep, RelTol = settings.RelTol, EnableDamage = settings.EnableDamage, SideBySide = true, RopesBeside = true, Clock = clock
            }, Automation.StudioApiHost.SceneGeometry.For(world));
            int n = (int)Math.Round(seconds / Piece);
            for (int i = 0; i < n; i++) run.Step(Piece);
            var state = new RunnerEngine(run).Telemetry.Digest();
            told = run.DrainEvents().Select(World.WorldSession.TextOf).Distinct().ToList();
            Printed(state, ((RobotTwin.CoreSim.Analysis.Recording.IProbeSource)run).TakeSerial());
            return state;
        }

        /// <summary>What each board wrote to its serial port: how much, and a check of the text itself.</summary>
        private static void Printed(SortedDictionary<string, long> state, IReadOnlyDictionary<string, string> serial)
        {
            foreach (var kv in serial)
            {
                if (kv.Value.Length == 0) continue;
                long sum = 0;
                foreach (char c in kv.Value) sum = unchecked(sum * 31 + c);
                state["çıktı " + kv.Key] = kv.Value.Length;
                state["metin " + kv.Key] = sum;
            }
        }

        private static List<string> Differences(SortedDictionary<string, long> a, SortedDictionary<string, long> b)
        {
            var list = new List<string>();
            foreach (var kv in a)
            {
                if (!b.TryGetValue(kv.Key, out long other)) list.Add(kv.Key + ": yalnız sayfada");
                else if (other != kv.Value)
                {
                    bool count = kv.Key.StartsWith("çıktı ", StringComparison.Ordinal) || kv.Key.StartsWith("metin ", StringComparison.Ordinal) || kv.Key.StartsWith("kart ", StringComparison.Ordinal);
                    list.Add(count ? $"{kv.Key}: {kv.Value} / {other}"
                        : string.Format(CultureInfo.InvariantCulture, "{0}: {1:R} / {2:R}", kv.Key, BitConverter.Int64BitsToDouble(kv.Value), BitConverter.Int64BitsToDouble(other)));
                }
            }

            foreach (var k in b.Keys.Where(k => !a.ContainsKey(k))) list.Add(k + ": yalnız koşucuda");
            return list;
        }
    }
}
