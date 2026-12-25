using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [fuzyon-modul] The LiDAR a SLAM run looks through: an added one, which measures all its beams at the moment it is read, or a
    /// robot's own module, whose last turn took a fifth of a second while the robot drove on. Each point of a module's turn is
    /// brought from where the odometry had the robot when it was measured to where it has it now, as a robot's driver does it.
    /// </summary>
    internal sealed class SlamLidar
    {
        private readonly SimRunner _runner;
        private readonly MountedSensor? _added;
        private readonly ModuleSensor? _module;
        private readonly int _beams;
        private readonly List<Leg> _legs = new List<Leg>();
        private Pose2 _at;
        private double _since, _used = double.NegativeInfinity;

        /// <summary>A place on the floor and a heading, by the odometry.</summary>
        private readonly struct Pose2
        {
            public Pose2(double x, double y, double th)
            {
                X = x;
                Y = y;
                Th = th;
            }

            public readonly double X, Y, Th;
        }

        /// <summary>The odometry's way over one step: from a place to a place, or set down at the second before it.</summary>
        private readonly struct Leg
        {
            public Leg(double from, double to, Pose2 a, Pose2 b, bool setDown)
            {
                From = from;
                To = to;
                A = a;
                B = b;
                SetDown = setDown;
            }

            public readonly double From, To;
            public readonly Pose2 A, B;
            public readonly bool SetDown;
        }

        private SlamLidar(SimRunner runner, MountedSensor? added, ModuleSensor? module, string carrier, int beams)
        {
            _runner = runner;
            _added = added;
            _module = module;
            _beams = beams;
            Carrier = carrier;
        }

        /// <summary>The object it is on (a module: itself), which a run along a path moves.</summary>
        public string Carrier { get; }

        public static SlamLidar Of(SimRunner runner, string name, int beams)
        {
            var s = runner.Sensors.Get(name);
            if (s.Type != "lidar") throw ApiException.BadParam("lidar", "a LiDAR sensor (this one is " + s.Type + ")");
            if (s is MountedSensor added) return new SlamLidar(runner, added, null, added.Spec.Object ?? throw ApiException.BadParam("lidar", "a LiDAR on an object (sensor.add {object})"), beams);
            if (s is ModuleSensor { Object: { } on } module) return new SlamLidar(runner, null, module, on, beams);
            throw ApiException.BadParam("lidar", "a LiDAR sensor");
        }

        /// <summary>Its own place now, where its beams start.</summary>
        public (Vec3 Position, Quat Orientation) Place()
        {
            if (_module != null) return _module.Place ?? (Vec3.Zero, Quat.Identity);
            // [slam-montaj] the LiDAR's own pose, where its beams start: taken for its carrier's, a LiDAR mounted ahead of the
            // robot's middle drew every wall off by its lever arm, another way at each heading
            _runner.TryGetBody(Carrier, out var b);
            return (b.Position + b.Orientation.Rotate(_added!.Spec.Offset), b.Orientation * _added.Spec.Rotation);
        }

        /// <summary>The run begins at <paramref name="time"/>: a turn begun before it is not used.</summary>
        public void Begin(double time) => _since = time;

        /// <summary>What the odometry says of the step from <paramref name="from"/> to <paramref name="to"/>: forward, sideways and turn, in the old place's frame.</summary>
        /// <param name="setDown">The robot was put at the new place as the step began (a run along a path).</param>
        public void Moved(double from, double to, double forward, double side, double turn, bool setDown)
        {
            double c = Math.Cos(_at.Th), s = Math.Sin(_at.Th);
            var next = new Pose2(_at.X + c * forward - s * side, _at.Y + s * forward + c * side, _at.Th + turn);
            _legs.Add(new Leg(from, to, _at, next, setDown));
            _at = next;
            if (_legs.Count > 4096) _legs.RemoveRange(0, 2048);
        }

        /// <summary>Where the odometry alone has it now, having begun at <paramref name="start"/> with a heading.</summary>
        public (double X, double Y) ByOdometry(Vec3 start, double heading)
        {
            double c = Math.Cos(heading), s = Math.Sin(heading);
            return (start.X + c * _at.X - s * _at.Y, start.Y + s * _at.X + c * _at.Y);
        }

        private Pose2 Then(double time)
        {
            for (int i = _legs.Count - 1; i >= 0; i--)
            {
                var l = _legs[i];
                if (time < l.From && i > 0) continue;
                if (l.SetDown || time >= l.To) return l.B;
                double f = l.To > l.From ? Math.Max(0, (time - l.From) / (l.To - l.From)) : 1;
                return new Pose2(l.A.X + f * (l.B.X - l.A.X), l.A.Y + f * (l.B.Y - l.A.Y), l.A.Th + f * (l.B.Th - l.A.Th));
            }

            return _at;
        }

        /// <summary>Its beams from where it is now (bearing in its own frame, range; infinite: nothing within its range); null: nothing new.</summary>
        public List<(double Angle, double Range)>? Look(out double farthest)
        {
            farthest = 0;
            return _module != null ? Turn(out farthest) : Snapshot(out farthest);
        }

        private List<(double, double)>? Snapshot(out double farthest)
        {
            farthest = 0;
            var scan = _added!.Read();
            if (!(bool)(scan["valid"] ?? false)) return null;
            double first = (double)scan["angle_min"]!, inc = (double)scan["angle_increment"]!;
            farthest = (double)scan["range_max"]!;
            var ranges = (JsonArray)scan["ranges"]!;
            int layers = Math.Max(1, (int?)scan["layers"] ?? 1), each = ranges.Count / layers, layer = 0;
            double level = 1;
            if (layers > 1)
            {
                // [fuzyon-modul] the plane nearest the horizon: taken all as one, the beams that look down drew walls on the bare floor
                double low = (double)scan["elevation_min"]!, step = (double)scan["vfov"]! / (layers - 1);
                layer = Enumerable.Range(0, layers).OrderBy(i => Math.Round(Math.Abs(low + i * step), 9)).ThenByDescending(i => i).First();
                level = Math.Cos(low + layer * step);
            }

            int stride = Math.Max(1, each / _beams);
            var beams = new List<(double, double)>();
            for (int i = 0; i < each; i += stride)
                beams.Add((first + i * inc, ranges[layer * each + i] is JsonValue v && v.TryGetValue(out double r) && double.IsFinite(r) ? r * level : double.PositiveInfinity));
            return beams;
        }

        private List<(double, double)>? Turn(out double farthest)
        {
            farthest = _module!.Farthest;
            if (_module.Turn is not { } turn || turn.Time <= _used || turn.Ranges.Length == 0 || turn.ScanRate <= 0) return null;
            _used = turn.Time;
            double period = 1 / turn.ScanRate;
            if (turn.Time - period < _since - 1e-9) return null;
            var planes = turn.ElevationsDeg.Length == turn.Ranges.Length ? turn.ElevationsDeg.Distinct().ToList() : new List<float> { 0 };
            int channels = planes.Count, n = turn.Ranges.Length / channels, stride = Math.Max(1, n / _beams);
            int plane = Enumerable.Range(0, channels).OrderBy(i => Math.Abs(planes[i])).ThenByDescending(i => planes[i]).First();
            double level = Math.Cos(planes[plane] * Math.PI / 180);
            var beams = new List<(double, double)>();
            for (int i = 0; i < n; i += stride)
            {
                double r = turn.Ranges[i * channels + plane] * level;
                if (double.IsNaN(r)) continue;   // a dark wall, a thing too near and an empty room look the same to it: nothing is said of the way there
                var then = Then(turn.Time - period * (n - 1 - i) / n);
                double a = then.Th - turn.AnglesDeg[i * channels + plane] * Math.PI / 180;   // its bearings run clockwise
                double x = then.X + r * Math.Cos(a) - _at.X, y = then.Y + r * Math.Sin(a) - _at.Y;
                beams.Add((Math.Atan2(y, x) - _at.Th, Math.Sqrt(x * x + y * y)));
            }

            return beams;
        }
    }
}
