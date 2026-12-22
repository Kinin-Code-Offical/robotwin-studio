using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Analysis;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.Pages
{
    /// <summary>[render] Record the live world and render it offline (full physics, stress, flow, heat) for replay.</summary>
    public partial class WorldPage
    {
        /// <summary>Geometry captured on the UI thread so the render can run on a worker thread.</summary>
        private sealed class CapturedGeometry : IWorldGeometry
        {
            private readonly Dictionary<string, WorldBodyGeometry> _bodies = new Dictionary<string, WorldBodyGeometry>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, double> _cables = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, RobotTwin.CoreSim.Sandbox.CablePins> _pins = new Dictionary<string, RobotTwin.CoreSim.Sandbox.CablePins>(StringComparer.OrdinalIgnoreCase);

            public CapturedGeometry(WorldDocument world, Func<WorldObject, WorldBodyGeometry> body, Func<WorldCable, double> cable, Func<WorldCable, RobotTwin.CoreSim.Sandbox.CablePins?>? pins = null)
            {
                foreach (var o in world.Objects) _bodies[o.Id] = body(o);
                foreach (var c in world.Cables)
                {
                    _cables[c.Id] = cable(c);
                    if (pins?.Invoke(c) is { } p) _pins[c.Id] = p;   // [route] so a headless run lays the same ropes
                }
            }

            public RobotTwin.CoreSim.Sandbox.CablePins? PinsOf(WorldCable cable) => _pins.TryGetValue(cable.Id, out var p) ? p : null;

            public WorldBodyGeometry GeometryOf(WorldObject o) => _bodies.TryGetValue(o.Id, out var g) ? g : new WorldBodyGeometry { Min = new RobotTwin.CoreSim.Mechanics.Vec3(-0.01, -0.01, 0), Max = new RobotTwin.CoreSim.Mechanics.Vec3(0.01, 0.01, 0.02), MassKg = 0.01 };

            public double CableLength(WorldCable cable) => _cables.TryGetValue(cable.Id, out var l) ? l : 0.2;
        }

        private bool _recording;
        private double _recordStart;
        private RobotTwin.CoreSim.Analysis.Recording.LiveRecorder? _liveRecording;   // [unified-timeline] the timeline, recorded as the world runs

        private void OnRecord(object sender, RoutedEventArgs e)
        {
            if (!_recording)
            {
                // [kayit-buradan] a running world is recorded from where it is: it goes on, and the render later steps from its
                // start to here unrecorded, with the inputs journalled since the run began; a stopped world starts now
                if (_session.State == SimState.Stopped) Run();
                else if (_session.State == SimState.Paused) _session.Resume();
                _recording = _session.State != SimState.Stopped;
                _recordStart = _session.Time;
                if (_recording && _session.Journal == null) _session.BeginJournal();   // [replay] controller reports and interventions, time-stamped
                if (_recording) _liveRecording = new RobotTwin.CoreSim.Analysis.Recording.LiveRecorder(_session);   // [unified-timeline] no render needed for it
                if (_recording) Shell.Workspace.Current.Status = "Kayıt alınıyor";
            }
            else
            {
                double end = _session.Time;
                _recording = false;
                var inputs = _session.EndJournal();
                _session.Pause();   // the world stops stepping: the recording ends where it is
                var live = _liveRecording?.Finish();
                _liveRecording = null;
                StopSimulation();
                OpenRender(Math.Max(0.05, end - _recordStart), autoStart: true, inputs, live, _recordStart);
            }

            RecordButton.IsChecked = _recording;
            RecordText.Text = _recording ? "Kaydı bitir" : "Kayıt";
            RecordButton.ToolTip = RobotWin.Studio.Shell.Lang.T(_recording ? "Kaydı bitir (Ctrl+R)" : "Kayıt al (Ctrl+R)");
        }

        /// <summary>Opens the render window on a private copy of the world (later edits do not affect it).</summary>
        /// <param name="duration">How long it renders (s); none: two seconds, or until the timeline's last clip is over.</param>
        /// <param name="live">[unified-timeline] The run's own recording: shown at once, while the render recomputes it.</param>
        public RenderWindow? OpenRender(double? duration = null, bool autoStart = false, RobotTwin.CoreSim.Automation.InputJournal? inputs = null,
            RobotTwin.CoreSim.Analysis.AnalysisResult? live = null, double startAt = 0)
        {
            var world = World;
            if (world == null)
            {
                Shell.Workspace.Current.Status = "Dünya açık değil";
                return null;
            }

            double length = duration ?? Math.Ceiling(2 * (world.Loads?.Where(l => !l.Off && l.When == null).Select(RenderWindow.LastOf).Append(2).Max() ?? 2)) / 2;
            string temp = Path.Combine(Path.GetTempPath(), "robotwin-render-" + Guid.NewGuid().ToString("N") + ".rwworld");
            WorldDocument copy;
            try
            {
                world.Save(temp);
                copy = WorldDocument.Load(temp);
            }
            finally
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                }
            }

            // The cables' pin positions go along too: the render lays, settles and pulls the same physical ropes as the live world.
            var geometry = new CapturedGeometry(copy, o => Scene.GeometryOf(world.Find(o.Id) ?? o), c => Scene.CableLength(world.Cables.FirstOrDefault(x => x.Id == c.Id) ?? c),
                c => Scene.CablePinsOf(world.Cables.FirstOrDefault(x => x.Id == c.Id) ?? c));
            var w = new RenderWindow(copy, geometry, length, Scene.Library, Scene.MassOf) { Owner = Window.GetWindow(this), Inputs = inputs, StartAt = startAt, WorldPath = Shell.Workspace.Current.FilePath };
            w.Show();
            if (live != null) w.ShowLive(live);
            if (autoStart) w.ShowChoice();   // [r-yukleme] what to render is asked first, the recorded run playing behind
            return w;
        }

        /// <summary>Simülasyon › Analiz / render: opens the render window for a 2 s run.</summary>
        public RenderWindow? OpenAnalysis() => OpenRender();

        /// <summary>[experiment] Simülasyon › Deney: the experiment designer on the open world (World/ExperimentWindow.cs).</summary>
        public Window? OpenExperiment()
        {
            if (World is not { } world || W.ActiveDocument is not { } doc || Window.GetWindow(this) is not { } owner) return null;
            var w = new RobotWin.Studio.World.ExperimentWindow(owner, () => doc.World ?? world);
            w.Show();
            return w;
        }

        /// <summary>--analysis in a world snapshot: opens the render window, renders and captures that window.</summary>
        private void AnalysisSnapshot()
        {
            var args = Environment.GetCommandLineArgs();
            if (!args.Contains("--analysis")) return;
            int k = Array.IndexOf(args, "--render-seconds");
            double secs = k >= 0 && k + 1 < args.Length && double.TryParse(args[k + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : 1.0;
            var owner = Window.GetWindow(this);
            var w = OpenRender(secs);
            if (w == null) return;
            if (_snapshotModes.Contains("fly") && PlanePilotJournal(secs) is { } pilot) w.Inputs = pilot;   // [r-ucak] the scripted pilot flies the render too
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = owner?.Left ?? -3000;
            w.Top = 0;
            w.Width = owner?.Width ?? 1600;
            w.Height = owner?.Height ?? 960;
            App.SnapshotTarget = w.Content as FrameworkElement;
            int rp = Array.IndexOf(args, "--render-preset");   // [r-cesit] --render-preset quick|structure|heat|electric|all
            if (rp >= 0 && rp + 1 < args.Length) w.ApplyPreset(args[rp + 1]);
            if (args.Contains("--render-air")) w.SetAirFlow(true);   // after the preset: a flag of its own adds to it
            if (args.Contains("--render-checks")) w.SetChecks(true, true);   // [d3-3] the time-step and mesh checks
            int rr = Array.IndexOf(args, "--render-reports");   // [r-cesit] --render-reports Motion,Energy,…
            if (rr >= 0 && rr + 1 < args.Length) w.SetReports(args[rr + 1].Split(','));
            int rt = Array.IndexOf(args, "--render-tab");   // [r-cesit] --render-tab Hareket: that result tab shown
            int rh = Array.IndexOf(args, "--render-report");   // [api-rapor] --render-report out.html: the render's HTML report written too
            void Tab()
            {
                if (rt >= 0 && rt + 1 < args.Length) w.ShowTab(args[rt + 1]);
                if (rh >= 0 && rh + 1 < args.Length) w.WriteReport(args[rh + 1]);
            }

            int fl = Array.IndexOf(args, "--render-flow");   // [r-akiskan] --render-flow lines,cut
            if (fl >= 0 && fl + 1 < args.Length) w.SetFlowView(args[fl + 1].Contains("lines"), args[fl + 1].Contains("cut"));
            int sc = Array.IndexOf(args, "--render-section");   // [r-kesit] --render-section <0 along | 1 across | 2 level | 3 all>[:place 0…1[:0 speed | 1 pressure | 2 vorticity]]
            if (sc >= 0 && sc + 1 < args.Length)
            {
                var part = args[sc + 1].Split(':');
                w.SetSection(int.TryParse(part[0], out int pl) ? pl : 0,
                    part.Length > 1 && double.TryParse(part[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pv) ? pv : 0.5,
                    part.Length > 2 && int.TryParse(part[2], out int wv) ? wv : 0);
            }

            int hb = Array.IndexOf(args, "--render-heat-box");   // [r-isi-2] --render-heat-box fx0:fy0:fx1:fy1, the heat map's region box
            void HeatBox()
            {
                if (hb < 0 || hb + 1 >= args.Length) return;
                var q = args[hb + 1].Split(':').Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : 0).ToArray();
                if (q.Length == 4) w.SetHeatBox(q[0], q[1], q[2], q[3]);
            }

            if (args.Contains("--render-mesh")) w.SetMeshEdges(true);
            if (args.Contains("--render-contacts")) w.SetContacts(true);   // [r-cesit-2] where the bodies touch
            if (args.Contains("--render-loadpath")) w.SetLoadPath(true);   // [r-cesit-2] the force flow through the joints
            if (args.Contains("--render-radio")) w.SetRadioLinks(true);   // [r-cesit-2] the radio links
            if (args.Contains("--render-workspace")) w.SetWorkspace(true);   // [r-cesit-2] the arms' workspaces   // [r-isi-2] the meshes under the fields
            int iso = Array.IndexOf(args, "--render-iso");   // [r-esdeger] --render-iso <0…1 of the scale>: the field's iso-surface
            if (iso >= 0 && iso + 1 < args.Length && double.TryParse(args[iso + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double isoAt))
                w.SetIso(true, isoAt);   // [e-render-hiz] the air flow on where it would start off
            int far = Array.IndexOf(args, "--render-distance");   // [buhar-hacim] --render-distance <m>:<height looked at, m>
            void StandBack()
            {
                if (far < 0 || far + 1 >= args.Length || args[far + 1].Split(':') is not { Length: 2 } back) return;
                if (double.TryParse(back[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double away)
                    && double.TryParse(back[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double height)) w.StandBack(away, height);
            }

            int at = Array.IndexOf(args, "--render-at");
            double seek = at >= 0 && at + 1 < args.Length && double.TryParse(args[at + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sv) ? sv : secs / 2;
            int sf = Array.IndexOf(args, "--render-field");   // [r-cesit-2] --render-field 1: the fatigue damage (0 stress, 2… a mode)
            if (sf >= 0 && sf + 1 < args.Length && int.TryParse(args[sf + 1], out int fv)) w.SetStressField(fv);
            int mi = Array.IndexOf(args, "--render-mode");
            int mode = mi >= 0 && mi + 1 < args.Length && int.TryParse(args[mi + 1], out int mv) ? mv : 0;
            // [colour-scale] --render-scale <0|1|2>[:low:high[:unit]], e.g. 2:0:50:MPa (a fixed range)
            int sci = Array.IndexOf(args, "--render-scale");
            void Scale()
            {
                // [r-alanlar] --render-log, --render-threshold <value in the field's unit>
                int ti = Array.IndexOf(args, "--render-threshold");
                if (args.Contains("--render-log") || ti >= 0)
                    w.SetFieldScale(args.Contains("--render-log"), ti >= 0 && ti + 1 < args.Length && double.TryParse(args[ti + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double tv) ? tv : double.NaN);
                if (sci < 0 || sci + 1 >= args.Length) return;
                var p = args[sci + 1].Split(':');
                double N(int k) => k < p.Length && double.TryParse(p[k], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x) ? x : 0;
                w.SetColourScale((int)N(0), N(1), N(2), p.Length > 3 ? p[3] : null);
            }

            // [r-deger] --render-pin fx:fy[,fx:fy…]: sample pins at those fractions of the view (a picture with pins)
            int pi = Array.IndexOf(args, "--render-pin");
            void Pins()
            {
                if (pi < 0 || pi + 1 >= args.Length) return;
                foreach (var spot in args[pi + 1].Split(','))
                {
                    var xy = spot.Split(':');
                    if (xy.Length == 2 && double.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double fx)
                        && double.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double fy))
                        w.PinAt(fx, fy);
                }
            }

            // [r-grafikler] --render-charts [fft][:a:b]: the charts tab (the spectra), the A/B cursors at a and b
            int gi = Array.IndexOf(args, "--render-charts");
            void Charts()
            {
                if (gi < 0) return;
                var p = gi + 1 < args.Length && !args[gi + 1].StartsWith("--", StringComparison.Ordinal) ? args[gi + 1].Split(':') : Array.Empty<string>();
                double? N(int k) => k < p.Length && double.TryParse(p[k], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x) ? x : (double?)null;
                w.ShowChartsForSnapshot(p.Length > 0 && p[0] == "fft", N(1), N(2), p.Length > 0 && p[0] == "twin");
            }

            // [r-disari] --render-export file.gif|file.mp4|file.png: the recording as a GIF or a PNG sequence, as the menu makes them
            int ei = Array.IndexOf(args, "--render-export");
            int hf = Array.IndexOf(args, "--render-heat-film");   // [r-isi-2] --render-heat-film file.gif|file.mp4: the heat map's film
            void Export()
            {
                if (ei >= 0 && ei + 1 < args.Length) _ = w.ExportForSnapshot(args[ei + 1], args.Contains("--render-closeups"));
                if (hf >= 0 && hf + 1 < args.Length) _ = w.HeatFilmForSnapshot(args[hf + 1]);
            }

            if (args.Contains("--render-choice"))   // [r-yukleme] the first render's choice card, nothing rendered
            {
                w.ShowChoice();
                return;
            }

            if (args.Contains("--render-log")) w.OpenLoadingLog();   // [r-yukleme] the loading screen with its log open

            int fi = Array.IndexOf(args, "--analysis-file");
            if (fi >= 0 && fi + 1 < args.Length)
            {
                // A saved render, replayed without computing it again ([r-yuvalar] several, comma-separated: one slot each).
                foreach (var file in args[fi + 1].Split(','))
                    w.ShowSaved(RobotTwin.CoreSim.Analysis.AnalysisResult.Load(file));
                w.SetColourMode(mode);
                if (_snapshotModes.Contains("vapour")) w.ShowVapourDensity(true);   // [vapour]
                Scale();
                w.SeekTo(seek);
                StandBack();
                if (args.Contains("--render-close")) w.FrameMoving();   // [r-ucak] close on what moves
                Pins();
                Charts();
                Tab();
                Export();
                return;
            }

            int si = Array.IndexOf(args, "--render-save");
            App.SnapshotHold = w.RenderNow().ContinueWith(_ =>
            {
                w.SetColourMode(mode);
                if (_snapshotModes.Contains("vapour")) w.ShowVapourDensity(true);   // [vapour] "…:vapour": the render's density view
                Scale();
                w.SeekTo(seek);
                StandBack();
                if (args.Contains("--render-close")) w.FrameMoving();   // [r-ucak] close on what moves
                Pins();
                Charts();
                Tab();
                HeatBox();
                Export();
                if (si >= 0 && si + 1 < args.Length) w.SaveResult(args[si + 1]);   // keep the result to replay or inspect
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
