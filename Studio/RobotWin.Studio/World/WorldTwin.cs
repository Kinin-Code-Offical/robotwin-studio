using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Ros;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [ikiz-golge] The real twin in the studio (docs/gelistirici/tasarim/ikiz-golge.md): a real robot's joint states and base
    /// pose, from rosbridge or a recording, pose a see-through copy of the world's robot. It reads the robot from the running
    /// session's engine, or — the world stopped — from a still copy of the document's (the simulated robot at its start, the
    /// real one over it). Its rosbridge link is its own and lives across runs; twin_diverged and twin_back go to the run's
    /// events.
    /// </summary>
    internal sealed class WorldTwin : ITwinHost, IDisposable
    {
        private readonly WorldSession _session;
        private readonly Func<WorldDocument?> _document;
        private readonly Func<WorldObject, WorldBodyGeometry> _geometry;
        private WorldPhysics? _rest;
        private RosBridgeClient? _ros;
        private TwinRecording? _recording;
        private readonly Stopwatch _played = new Stopwatch();

        public WorldTwin(WorldSession session, Func<WorldDocument?> document, Func<WorldObject, WorldBodyGeometry> geometry)
        {
            _session = session;
            _document = document;
            _geometry = geometry;
        }

        public TwinShadow? Shadow { get; private set; }

        public WorldTwinSettings Settings { get; private set; } = new WorldTwinSettings();

        /// <summary>The robot's name as the strip shows it.</summary>
        public string RobotName { get; private set; } = string.Empty;

        /// <summary>[ros-sorun] Lines of the recording that hold no message.</summary>
        public int Skipped { get; private set; }

        private bool Running => _session.State != SimState.Stopped && _session.Engine != null && _session.World != null;

        WorldDocument ITwinHost.World => Running ? _session.World! : _document() ?? new WorldDocument();

        IWorldState? ITwinHost.State => Running ? _session.Engine : Rest();

        void ITwinHost.AddEvent(RunnerEvent e) => _session.AddRunnerEvent(e);

        /// <summary>The world stopped: its physics built from the document as it is, not stepped (rebuilt after an edit).</summary>
        private WorldPhysics? Rest()
        {
            if (_rest != null) return _rest;
            var doc = _document();
            if (doc == null) return null;
            try
            {
                _rest = WorldPhysics.Build(doc, _geometry, null);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                _rest = null;
            }

            return _rest;
        }

        /// <summary>The document changed or a run ended: the still copy is built again when next needed.</summary>
        public void Invalidate() => _rest = null;

        /// <summary>Where the messages come from now, as the strip says it: bağlı, bekliyor, koptu, kayıt.</summary>
        public string Link => _recording != null ? (_recording.Done ? "kayıt bitti" : "kayıt") : _ros == null ? "bekliyor" : _ros.Connected ? (Shadow?.Messages > 0 ? "bağlı" : "bekliyor") : "koptu";

        public bool LinkLost => _ros != null && !_ros.Connected;

        /// <summary>Starts the shadow with these settings: null when it runs, else why not.</summary>
        public async Task<string?> Start(WorldTwinSettings settings)
        {
            Stop();
            Settings = settings;
            Skipped = 0;
            RosBridgeClient? ros = null;
            TwinRecording? recording = null;
            string source = settings.Source.Trim();
            if (Uri.TryCreate(source, UriKind.Absolute, out var address) && (address.Scheme == "ws" || address.Scheme == "wss"))
            {
                ros = new RosBridgeClient(address);
                try
                {
                    await ros.ConnectAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is System.Net.WebSockets.WebSocketException || ex is OperationCanceledException || ex is System.Net.Http.HttpRequestException || ex is ArgumentException || ex is InvalidOperationException)
                {
                    ros.Dispose();
                    return ex is OperationCanceledException ? "rosbridge 5 saniyede yanıt vermedi." : Shell.Lang.Of(ex);
                }
            }
            else
            {
                try
                {
                    recording = TwinRecording.Load(source, out int skipped);
                    Skipped = skipped;
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
                {
                    return "Kayıt açılamadı: " + Shell.Lang.Of(ex);
                }

                if (recording.Count == 0) return Skipped > 0 ? $"Kayıtta mesaj yok ({Skipped} satır okunamadı)." : "Kayıtta mesaj yok.";
            }

            try
            {
                using (SimThread.Hold())
                {
                    if (((ITwinHost)this).State == null) throw new ArgumentException("dünyanın fiziği kurulamadı");
                    Shadow = new TwinShadow(this, settings.Robot, ros, settings.JointsTopic, string.IsNullOrWhiteSpace(settings.PoseTopic) ? null : settings.PoseTopic,
                        settings.ThresholdDeg * Math.PI / 180, settings.ThresholdMm / 1000, ownsRos: false);
                }
            }
            catch (ArgumentException ex)
            {
                ros?.Dispose();
                return Shell.Lang.Of(ex);
            }

            _ros = ros;
            _recording = recording;
            _played.Restart();
            var doc = _document();
            RobotName = doc?.Find(Shadow.Root)?.Name ?? settings.Robot;
            if (doc?.Robots?.FirstOrDefault(r => doc.Find(Shadow.Root)?.Robot == r.Id) is { } robot) RobotName = robot.Name;
            return null;
        }

        public void Stop()
        {
            Shadow?.Dispose();
            Shadow = null;
            _ros?.Dispose();
            _ros = null;
            _recording = null;
        }

        /// <summary>
        /// One frame: the messages that came (or are due in the recording) fed and the difference checked, then each part's
        /// move from where the simulation has it to where the real robot has it, and the parts past their threshold.
        /// Taken under the run's lock; the drawing is built after it.
        /// </summary>
        public (Dictionary<string, Matrix3D> Moves, HashSet<string> Apart)? Frame()
        {
            if (Shadow is not { } twin) return null;
            using (SimThread.Hold())
            {
                if (((ITwinHost)this).State == null) return null;
                _recording?.Play(twin, _played.Elapsed.TotalSeconds);
                twin.Pump(Running ? _session.Time : 0);
                if (twin.Messages == 0) return (new Dictionary<string, Matrix3D>(), new HashSet<string>());
                var moves = new Dictionary<string, Matrix3D>(StringComparer.Ordinal);
                foreach (var (b, position, orientation) in twin.Poses())
                {
                    if (!b.Main) continue;
                    // the move that takes the part from the simulated pose to the real one
                    var r = (orientation * b.Orientation.Conjugate).Normalized();
                    var t = position - r.Rotate(b.Position);
                    var m = Matrix3D.Identity;
                    m.Rotate(new Quaternion(r.X, r.Y, r.Z, r.W));
                    m.Translate(new Vector3D(t.X, t.Y, t.Z));
                    moves[b.ObjectId] = m;
                }

                var apart = new HashSet<string>(StringComparer.Ordinal);
                foreach (var name in twin.Apart())
                    foreach (var j in twin.Joints.Where(j => j.RosName == name)) apart.Add(j.ObjectA);
                return (moves, apart);
            }
        }

        public void Dispose() => Stop();
    }
}
