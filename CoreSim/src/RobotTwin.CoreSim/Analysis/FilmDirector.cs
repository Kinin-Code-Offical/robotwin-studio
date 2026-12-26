using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>What happened at a moment worth a close look: when, what, where, how large it is and how fast it went.</summary>
    public sealed class FilmMoment
    {
        public double Time;        // the recording's own (s)
        public string Kind = string.Empty, Code = string.Empty, Source = string.Empty, Message = string.Empty;
        public Vec3 Point;
        public double Radius;      // of what is looked at (m)
        public double Speed;       // of what struck (m/s); 0: not known
        public double Energy;      // of a blow (J)
        public double Start;
        public double Rate;        // how fast the film goes there, 1 real time; 0 until a film is made
    }

    /// <summary>
    /// [video-olay] Where a film of a recording looks and how fast it goes at each of its times: in to the breaks and blows, and slow
    /// there. The API's films and the render window's are made by it.
    /// </summary>
    public sealed class FilmDirector
    {
        private static readonly string[] BreakCodes = { EventCodes.PartBroken, EventCodes.BodyBroken, EventCodes.PartCameOff };
        private static readonly string[] PartingCodes = { EventCodes.JointBroken, EventCodes.BondParted, EventCodes.CableBroken, EventCodes.CableUnplugged, EventCodes.LivingHingeTorn };

        /// <summary>
        /// The moments between two times, the hardest first: a part that broke, then a joint or a cable that let go, then blows by the
        /// energy they struck with, those under a fiftieth of the hardest left out. Two closer than <paramref name="apart"/> are one.
        /// </summary>
        public static List<FilmMoment> MomentsOf(AnalysisResult r, WorldDocument world, double from, double to, int most, List<string>? codes, double apart)
        {
            double start = r.Channels.Count > 0 ? r.Channels.Time(0) : 0;
            var found = new List<(int Rank, FilmMoment Moment)>();
            foreach (var e in r.Events)
            {
                if (e.Time < from - 1e-9 || e.Time > to + 1e-9) continue;
                int rank = codes != null ? codes.Contains(e.Code, StringComparer.OrdinalIgnoreCase) ? 0 : -1
                    : BreakCodes.Contains(e.Code) ? 0 : PartingCodes.Contains(e.Code) ? 1 : e.Code == EventCodes.Impact ? 2 : -1;
                if (rank < 0) continue;
                double Number(string key) => e.Data != null && e.Data.TryGetValue(key, out double v) && double.IsFinite(v) ? v : 0;
                double speed = Number("relative_speed_m_s"), energy = Number("impulse_ns") * speed / 2;
                string kind = BreakCodes.Contains(e.Code) ? "break" : PartingCodes.Contains(e.Code) ? "parting" : e.Code == EventCodes.Impact ? "impact" : "event";
                // a blow is looked at as near as what struck is large, a break as near as the part that broke
                var at = BodyAt(r, e.Source, e.Time);
                double size = RadiusOf(world, e.Source);
                if (at == null && e.Data?.ContainsKey("x_m") != true) continue;   // nowhere to look
                found.Add((rank, new FilmMoment
                {
                    Time = e.Time, Start = start, Kind = kind, Code = e.Code, Source = e.Source, Message = e.English.Length > 0 ? e.English : e.Message,
                    Point = e.Data != null && e.Data.ContainsKey("x_m") ? new Vec3(Number("x_m"), Number("y_m"), Number("z_m")) : at!.Value,
                    Radius = Math.Max(0.004, kind == "impact" ? 3 * size : 1.3 * size), Speed = speed, Energy = energy,
                }));
            }

            double hardest = found.Where(f => f.Moment.Kind == "impact").Select(f => f.Moment.Energy).DefaultIfEmpty(0).Max();
            var list = new List<FilmMoment>();
            foreach (var (_, m) in found.OrderBy(f => f.Rank).ThenByDescending(f => f.Moment.Energy).ThenBy(f => f.Moment.Time))
            {
                if (list.Count >= Math.Max(1, most)) break;
                if (m.Kind == "impact" && codes == null && m.Energy < 0.02 * hardest) continue;
                if (list.Any(x => Math.Abs(x.Time - m.Time) < apart)) continue;
                list.Add(m);
            }

            return list;
        }

        /// <summary>The object a body is a piece of (a flexible one's are id:piece).</summary>
        private static string Object(string id) => id.IndexOf(':') is var cut && cut > 0 ? id.Substring(0, cut) : id;

        /// <summary>Where the recording has a body at a time; null for one it does not follow.</summary>
        internal static Vec3? BodyAt(AnalysisResult r, string id, double time) =>
            r.Channels.Count > 0 && AnalysisRun.RecordedPose(r.Channels, Object(id), AnalysisRun.SampleAt(r.Channels, time - r.Channels.Time(0))) is { } pose ? pose.Position : (Vec3?)null;

        /// <summary>Half of an object's largest extent (m).</summary>
        internal static double RadiusOf(WorldDocument? world, string id)
        {
            if (world?.Find(Object(id)) is not { } o) return 0.05;
            var g = new Automation.ApproximateGeometry(world, Design.PartLibrary.Default).GeometryOf(o);
            return Math.Max(0.002, (g.Max - g.Min).Length / 2);
        }

        /// <summary>Where a film looks and how fast it goes at each of its times.</summary>
        private readonly Func<int, Automation.WorldRunner> _replay;
        private readonly AnalysisResult _result;
        private readonly double _speed, _zoom;
        private readonly List<(FilmMoment Moment, double Centre, double Half, double[] Way)> _windows = new List<(FilmMoment, double, double, double[])>();
        private Vec3 _eye, _target;
        private double _tan;   // of the narrower half angle
        private string? _follow;
        private List<(Vec3 Target, Vec3 Way, double Distance)> _near = new List<(Vec3, Vec3, double)>();

        public List<FilmMoment> Moments { get; }
        public List<double> Times { get; } = new List<double>();

        public FilmDirector(AnalysisResult r, Func<int, Automation.WorldRunner> replay, List<FilmMoment> moments, double from, double to, double speed, double fps, double? slow = null, double zoom = 1)
        {
            (_replay, _result, _speed, _zoom) = (replay, r, speed, zoom);
            Moments = moments.OrderBy(m => m.Time).ToList();
            double sample = r.Channels.Count > 1 ? (r.Channels.Time(r.Channels.Count - 1) - r.Channels.Time(0)) / (r.Channels.Count - 1) : 1e-3;
            foreach (var m in Moments)
            {
                // what struck crosses the picture in 0.8 s of film; a break with no speed of its own in a twentieth of real time
                double rate = slow ?? (m.Speed > 0.01 ? m.Radius / Math.Max(1, zoom) / m.Speed / 0.8 : 0.05);
                m.Rate = Math.Min(speed, Math.Max(slow ?? 0, Math.Max(0.002, rate)));
                if (slow == null) m.Rate = Math.Min(speed, Math.Max(m.Rate, sample * fps / 6));   // no more than six pictures between two samples
                double held = 1.2 * m.Rate;   // a second and a fifth of film, more of it after than before
                _windows.Add((m, m.Time + 0.15 * held, held / 2, WayDown(speed, m.Rate)));
            }

            for (double t = from; Times.Count < 200000;)
            {
                Times.Add(Math.Min(to, t));
                if (t >= to - 1e-12) break;
                double step = Rate(t) / fps;
                step = Math.Min(step, Math.Max(Rate(t + step), 1e-9) / fps);   // (into a slow stretch as slowly as out of it)
                t = t + step > to - 1e-9 ? to : t + step;
            }
        }

        /// <summary>How long (s of film) it takes to slow down and go near.</summary>
        private const double Ramp = 0.7;

        /// <summary>How far apart (s of the run) two moments are looked at each on its own: what the two ramps between them take, about.</summary>
        public static double Apart(double speed) => 0.35 * speed;

        /// <summary>
        /// How far the run goes on over the ramp, at 65 even times of film from its slow end: even film to the eye, where an even
        /// stretch of the run would spend most of the film on the last of the waiting.
        /// </summary>
        private static double[] WayDown(double speed, double slow)
        {
            var way = new double[65];
            double Gone(double u) => Math.Exp(Math.Log(slow) + u * u * (3 - 2 * u) * Math.Log(speed / slow));
            for (int i = 1; i < way.Length; i++) way[i] = way[i - 1] + Gone((i - 0.5) / (way.Length - 1)) * Ramp / (way.Length - 1);
            return way;
        }

        /// <summary>1 in a moment's slow stretch, 0 past the ramps on either side.</summary>
        private double Nearness(int k, double t)
        {
            var (_, centre, half, way) = _windows[k];
            double past = Math.Abs(t - centre) - half;
            if (past <= 0) return 1;
            if (past >= way[^1]) return 0;
            int i = Array.BinarySearch(way, past);
            if (i < 0) i = ~i - 1;
            double u = (i + (past - way[i]) / (way[i + 1] - way[i])) / (way.Length - 1);
            return 1 - u * u * (3 - 2 * u);
        }

        /// <summary>The film's speed at a time of the run, 1 real time.</summary>
        public double Rate(double t)
        {
            double log = Math.Log(_speed);
            for (int k = 0; k < _windows.Count; k++)
                log = Math.Min(log, Math.Log(_speed) + Nearness(k, t) * (Math.Log(_windows[k].Moment.Rate) - Math.Log(_speed)));
            return Math.Exp(log);
        }

        /// <summary>The view the film starts from, what it follows, and from it each moment's own; <paramref name="tan"/> is of half the narrower of its two angles.</summary>
        public void Frame(Vec3 eye, Vec3 target, double tan, string? follow = null)
        {
            (_eye, _target, _tan, _follow) = (eye, target, tan, follow);
            _near = _windows.Select(x => Near(x.Moment)).ToList();
        }

        private (Vec3 Target, Vec3 Way, double Distance) Near(FilmMoment m)
        {
            var way = _eye - (_follow != null ? Followed(m.Time) : _target);
            double far = way.Length, distance = m.Radius / _zoom / Math.Sin(Math.Atan(_tan)) * 1.15;
            way = way.Normalized();
            if (distance >= 0.9 * far) return (m.Point, way, Math.Min(distance, far));   // (seen as near already)
            // from the main view's side, or the first way round it that nothing stands in
            int i = AnalysisRun.SampleAt(_result.Channels, m.Time - _result.Channels.Time(0));
            var replay = _replay(i);
            double level = Math.Max(0.2, Math.Min(0.75, way.Z)), flat = Math.Sqrt(1 - level * level), yaw = Math.Atan2(way.Y, way.X);
            foreach (double lift in new[] { level, 0.75 })
                foreach (int turn in new[] { 0, 30, -30, 60, -60, 90, -90, 120, -120, 150, -150, 180 })
                {
                    double a = yaw + turn * Math.PI / 180, up = lift, across = lift == level ? flat : Math.Sqrt(1 - up * up);
                    var dir = new Vec3(across * Math.Cos(a), across * Math.Sin(a), up);
                    double clear = 0.35 * m.Radius;   // what is looked at is not in its own way
                    if (!replay.Raycast(m.Point + dir * clear, dir, distance - clear, m.Source, out _)) return (m.Point, dir, distance);
                }

            return (m.Point, way, distance);
        }

        private Vec3 Followed(double t) => BodyAt(_result, _follow!, t) ?? _target;

        /// <summary>Where the film looks from and at, at a time of the run.</summary>
        public (Vec3 Eye, Vec3 Target) Look(double t)
        {
            var from = _follow != null ? Followed(t) : _target;
            var way = _eye - _target;
            double distance = way.Length, most = 0, sum = 0, log = 0;
            way = way.Normalized();
            Vec3 target = Vec3.Zero, dir = Vec3.Zero;
            for (int k = 0; k < _windows.Count; k++)
            {
                double near = Nearness(k, t);
                if (!(near > 0)) continue;
                most = Math.Max(most, near);
                sum += near;
                target += _near[k].Target * near;
                dir += _near[k].Way * near;
                log += Math.Log(_near[k].Distance) * near;
            }

            if (sum > 0)
            {
                from += (target / sum - from) * most;
                var turned = way * (1 - most) + (dir / sum) * most;
                if (turned.Length > 1e-6) way = turned.Normalized();
                distance = Math.Exp(Math.Log(distance) * (1 - most) + log / sum * most);
            }

            return (from + way * distance, from);
        }
    }

    /// <summary>[video-olay] The recorded world with its bodies where a sample had them: what stands between a camera and what it films.</summary>
    public sealed class RecordedWorld : IDisposable
    {
        private readonly AnalysisResult _result;
        private readonly Automation.WorldRunner _runner;

        public RecordedWorld(WorldDocument world, AnalysisResult result)
        {
            _result = result;
            _runner = new Automation.WorldRunner(world.Clone(), new Automation.RunnerOptions { Firmware = false });
        }

        public Automation.WorldRunner At(int sample)
        {
            foreach (var o in _runner.World.Objects)
                if (AnalysisRun.RecordedPose(_result.Channels, o.Id, sample) is { } pose && _runner.TryGetBody(o.Id, out _)) _runner.SetPose(o.Id, pose.Position, pose.Orientation, true);
            return _runner;
        }

        public void Dispose() => _runner.Dispose();
    }
}
