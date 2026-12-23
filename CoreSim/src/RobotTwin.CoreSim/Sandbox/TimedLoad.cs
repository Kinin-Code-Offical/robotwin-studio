using System;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[yuk-cizelgesi] What a timed load does to its part.</summary>
    public enum TimedLoadKind
    {
        /// <summary>A push (N).</summary>
        Force,

        /// <summary>A twist (N·m).</summary>
        Torque,

        /// <summary>A blow (N·s): the whole of it however short it is.</summary>
        Impulse,

        /// <summary>A blow that turns (N·m·s).</summary>
        Twist,

        /// <summary>A speed (m/s): given at once, or held along its direction as long as it lasts.</summary>
        Velocity,

        /// <summary>A turning speed (rad/s) about its direction: given at once, or held as long as it lasts.</summary>
        Spin,

        /// <summary>An acceleration (m/s²) of the whole part, as a field gives it.</summary>
        Acceleration,

        /// <summary>[yuk-ortam] A wind (m/s) over the whole world, added to its own.</summary>
        Wind,

        /// <summary>[yuk-ortam] A gravity (m/s²) over the whole world, added to its own: 9.81 up leaves a world of Earth's weightless.</summary>
        Gravity,

        /// <summary>[yuk-eklem] A twist about a hinge's axis (N·m) or a push along a slide's (N): one way on one of its parts, the other way on the other.</summary>
        JointForce,

        /// <summary>[yuk-eklem] A joint's speed, held (rad/s, m/s).</summary>
        JointSpeed,

        /// <summary>[yuk-eklem] A joint's place, followed (rad, m).</summary>
        JointPosition
    }

    /// <summary>[yuk-cizelgesi] How a load goes over its time.</summary>
    public enum TimedLoadShape
    {
        Constant,

        /// <summary>Half a sine wave: nought, its full value in the middle, nought (a blow's usual shape).</summary>
        HalfSine,

        /// <summary>A sine wave of <see cref="TimedLoad.Frequency"/>, both ways.</summary>
        Sine,

        /// <summary>Full one way, full the other way.</summary>
        Square,

        /// <summary>Straight up and down between full one way and full the other.</summary>
        Triangle
    }

    /// <summary>
    /// [yuk-cizelgesi] A force, torque, blow, speed or acceleration put on a part of the world at a time, for a time: a clip on
    /// the world's timeline. The world file, the API and the editor hold the same one; every value is in SI units. The physics
    /// is in Sandbox/WorldPhysics.TimedLoads.cs.
    /// </summary>
    public sealed partial class TimedLoad
    {
        public string Id { get; set; } = string.Empty;

        /// <summary>Its own name; empty: named after its kind and value.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public string? Name { get; set; }

        /// <summary>The object it is put on.</summary>
        public string Target { get; set; } = string.Empty;

        /// <summary>[b41-montaj-eksiksiz] The assembly that brought it (WorldDocument.Robots); null: the world's own.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Robot { get; set; }

        public TimedLoadKind Kind { get; set; }

        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }

        /// <summary>The vector is in the part's own axes and turns with it; else in the world's.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Local { get; set; }

        /// <summary>Where a force or a blow meets the part (m, the part's own frame, three numbers); null: its centre of mass.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? At { get; set; }

        /// <summary>[yuk-tetik] What it waits for; null: it goes by the run's clock.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public LoadTrigger? When { get; set; }

        /// <summary>When it starts (s from the run's start, or from what it waits for).</summary>
        public double Start { get; set; }

        /// <summary>How long it lasts (s); 0: at once (a blow, a speed given).</summary>
        public double Duration { get; set; }

        /// <summary>How long it takes to come to its full value, and to go from it (s, within <see cref="Duration"/>).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Rise { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Fall { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public TimedLoadShape Shape { get; set; }

        /// <summary>Of a sine, square or triangle wave (Hz).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Frequency { get; set; }

        /// <summary>How many times it comes (0 and 1: once), from start to start in <see cref="Every"/> seconds.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Repeat { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Every { get; set; }

        /// <summary>
        /// [elle-cekme] A force recorded as it was given, each way: its three parts (N) in each <see cref="TrackEvery"/> seconds after another, in
        /// the load's axes; null for a load with a shape. Its size goes with the vector's: the track's largest force is as large as the vector.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Track { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TrackEvery { get; set; }

        /// <summary>The most a held speed pushes (N) or a held turning twists (N·m); null: what it takes.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Limit { get; set; }

        /// <summary>On everything joined to the part, not on the part alone (a whole car thrown, not its chassis pushed).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Whole { get; set; }

        /// <summary>Switched off: kept on the timeline, does nothing.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Off { get; set; }

        [JsonIgnore]
        public Vec3 Vector
        {
            get => new Vec3(X, Y, Z);
            set => (X, Y, Z) = (value.X, value.Y, value.Z);
        }

        [JsonIgnore]
        public Vec3? Point
        {
            get => At is { Length: 3 } a ? new Vec3(a[0], a[1], a[2]) : (Vec3?)null;
            set => At = value is { } p ? new[] { p.X, p.Y, p.Z } : null;
        }

        /// <summary>It is given in one step: a blow or a speed without a length.</summary>
        [JsonIgnore]
        public bool AtOnce => !(Duration > 0);

        /// <summary>[yuk-ortam] The target of what acts on the whole world.</summary>
        public const string World = InteractionGraph.World;

        /// <summary>[yuk-ortam] It acts on the whole world rather than on a part.</summary>
        [JsonIgnore]
        public bool OfWorld => Kind is TimedLoadKind.Wind or TimedLoadKind.Gravity;

        /// <summary>[yuk-eklem] It acts on a hinge or a slide, its target; its value is <see cref="X"/> or <see cref="XOf"/>, along the joint's axis.</summary>
        [JsonIgnore]
        public bool OfJoint => Kind is TimedLoadKind.JointForce or TimedLoadKind.JointSpeed or TimedLoadKind.JointPosition;

        /// <summary>A speed, given or held, rather than a push.</summary>
        [JsonIgnore]
        public bool IsSpeed => Kind is TimedLoadKind.Velocity or TimedLoadKind.Spin;

        /// <summary>It turns the part.</summary>
        [JsonIgnore]
        public bool Turns => Kind is TimedLoadKind.Torque or TimedLoadKind.Twist or TimedLoadKind.Spin;

        /// <summary>The times it comes.</summary>
        [JsonIgnore]
        public int Times => Repeat > 1 && Every > 0 ? Repeat : 1;

        /// <summary>When its last one is over (s; counted as <see cref="Start"/> is).</summary>
        [JsonIgnore]
        public double End => Start + (Times - 1) * Every + Math.Max(0, Duration);

        /// <summary>A kind that can be given at once (a force or an acceleration without a length does nothing).</summary>
        public static bool CanBeAtOnce(TimedLoadKind kind) =>
            kind is TimedLoadKind.Impulse or TimedLoadKind.Twist or TimedLoadKind.Velocity or TimedLoadKind.Spin;

        public static bool IsWave(TimedLoadShape s) => s is TimedLoadShape.Sine or TimedLoadShape.Square or TimedLoadShape.Triangle;

        public static string UnitOf(TimedLoadKind kind) => kind switch
        {
            TimedLoadKind.Force => "N",
            TimedLoadKind.Torque => "N·m",
            TimedLoadKind.Impulse => "N·s",
            TimedLoadKind.Twist => "N·m·s",
            TimedLoadKind.Velocity => "m/s",
            TimedLoadKind.Spin => "rad/s",
            TimedLoadKind.Wind => "m/s",
            TimedLoadKind.JointForce => "N·m",
            TimedLoadKind.JointSpeed => "rad/s",
            TimedLoadKind.JointPosition => "rad",
            _ => "m/s²"
        };

        /// <summary>[yuk-eklem] A joint load's unit on a slide, the others' as they are.</summary>
        public static string UnitOf(TimedLoadKind kind, bool slide) => !slide ? UnitOf(kind) : kind switch
        {
            TimedLoadKind.JointForce => "N",
            TimedLoadKind.JointSpeed => "m/s",
            TimedLoadKind.JointPosition => "m",
            _ => UnitOf(kind)
        };

        public TimedLoad Clone()
        {
            var c = (TimedLoad)MemberwiseClone();
            c.At = At == null ? null : (double[])At.Clone();
            c.When = When?.Clone();
            c._compiled = null;   // [yuk-formul] read on another thread: its functions are its own
            return c;
        }

        /// <summary>The same load in every value that acts.</summary>
        public bool Same(TimedLoad o) =>
            Id == o.Id && Target == o.Target && Kind == o.Kind && X == o.X && Y == o.Y && Z == o.Z && Local == o.Local && Start == o.Start && Duration == o.Duration &&
            Rise == o.Rise && Fall == o.Fall && Shape == o.Shape && Frequency == o.Frequency && Repeat == o.Repeat && Every == o.Every && Limit == o.Limit &&
            Whole == o.Whole && Off == o.Off && TrackEvery == o.TrackEvery && SameTrack(Track, o.Track) && Nullable.Equals(Point, o.Point) &&
            LoadTrigger.Same(When, o.When) && Size == o.Size && XOf == o.XOf && YOf == o.YOf && ZOf == o.ZOf &&
            LoadSeries.Same(Series, o.Series);

        private static bool SameTrack(double[]? a, double[]? b) => ReferenceEquals(a, b) || a != null && b != null && a.AsSpan().SequenceEqual(b);

        /// <summary>What is wrong with it, in Turkish and English; null when it can run.</summary>
        public (string Turkish, string English)? Problem()
        {
            foreach (double v in new[] { X, Y, Z, Start, Duration, Rise, Fall, Frequency, Every, Limit ?? 0, At is { Length: 3 } a ? a[0] + a[1] + a[2] : 0 })
                if (double.IsNaN(v) || double.IsInfinity(v)) return ("bir değeri sayı değil", "one of its values is not a number");
            bool wave = IsWave(Shape);
            if (At != null && At.Length != 3) return ("etki noktası üç sayı olmalı", "its point takes three numbers");
            if (Start < 0) return ("başlangıcı 0'dan önce", "it starts before 0");
            if (Duration < 0 || Rise < 0 || Fall < 0) return ("süresi eksi", "its duration is negative");
            if (Duration == 0 && !CanBeAtOnce(Kind)) return ("bir süresi olmalı", "it needs a duration");
            if (Repeat > 1 && (Every <= 0 || Every < Duration)) return ("tekrar aralığı süresinden kısa", "it comes again before it is over");
            if (wave && Kind is TimedLoadKind.Impulse or TimedLoadKind.Twist && wave) return ("darbe dalga olamaz", "a blow cannot be a wave");
            if (wave && !(Frequency > 0)) return ("dalganın bir sıklığı olmalı", "its wave needs a frequency");
            if (wave && Frequency > 10_000) return ("sıklığı 10 kHz'in üstünde", "its frequency is above 10 kHz");
            if (Limit is <= 0) return ("sınırı 0'dan büyük olmalı", "its limit must be above 0");
            if (When?.Problem() is { } waits) return waits;
            if ((OfWorld || OfJoint && When?.Event == LoadEvent.Contact) && When is { Event: LoadEvent.Contact or LoadEvent.Break } w && string.IsNullOrEmpty(w.Of)) return ("beklediği parça seçilmemiş", "the part it waits for is not given");
            if (OfWorld != string.Equals(Target, World, StringComparison.OrdinalIgnoreCase))
                return OfWorld ? ("rüzgâr ve yerçekimi bütün dünyaya etkir", "a wind and a gravity act on the whole world: their target is \"world\"") : ("bir parçaya etkir, dünyaya değil", "it acts on a part, not on the world");
            if (FunctionsProblem() is { } function) return function;   // [yuk-formul] Sandbox/TimedLoad.Formulas.cs
            if (Track != null)
            {
                if (Kind != TimedLoadKind.Force) return ("kayıtlı itiş yalnız kuvvet olur", "a recorded push is a force");
                if (Track.Length == 0 || Track.Length % 3 != 0 || Track.Length > 300_000 || !(TrackEvery > 0)) return ("kaydı üçerli değil", "its record takes three numbers a sample");
                foreach (double v in Track)
                    if (double.IsNaN(v) || double.IsInfinity(v)) return ("bir değeri sayı değil", "one of its values is not a number");
            }

            return null;
        }

        // ------------------------------------------------------------------ its value over time

        /// <summary>How much of its full value it has <paramref name="t"/> seconds into it (−1 … 1; 0 outside).</summary>
        public double ShapeAt(double t)
        {
            if (!(t >= 0) || t > Duration || Duration <= 0) return 0;
            if (Track != null) return TrackPeak().Length is var most && most > 0 ? TrackAt((int)(t / TrackEvery)).Length / most : 0;
            double w = Shape switch
            {
                TimedLoadShape.HalfSine => Math.Sin(Math.PI * t / Duration),
                TimedLoadShape.Sine => Math.Sin(2 * Math.PI * Frequency * t),
                TimedLoadShape.Square => Phase(t) < 0.5 ? 1 : -1,
                TimedLoadShape.Triangle => Phase(t) is var p && p < 0.25 ? 4 * p : p < 0.75 ? 2 - 4 * p : 4 * p - 4,
                _ => 1
            };
            var (rise, fall) = Ramps();
            if (rise > 0 && t < rise) w *= t / rise;
            if (fall > 0 && t > Duration - fall) w *= (Duration - t) / fall;
            return w;
        }

        private double Phase(double t)
        {
            double p = Frequency * t;
            return p - Math.Floor(p);
        }

        /// <summary>Its rise and fall, shortened together where they are longer than it is.</summary>
        public (double Rise, double Fall) Ramps()
        {
            double r = Math.Max(0, Rise), f = Math.Max(0, Fall), both = r + f;
            return both > Duration && both > 0 ? (r * Duration / both, f * Duration / both) : (r, f);
        }

        /// <summary>The sum of <see cref="ShapeAt"/> over time from <paramref name="a"/> to <paramref name="b"/> seconds into it (s): piece by smooth piece.</summary>
        public double ShapeSum(double a, double b)
        {
            a = Math.Max(0, a);
            b = Math.Min(Duration, b);
            if (!(b > a)) return 0;
            if (Track != null)
            {
                double most = TrackPeak().Length, over = 0;
                if (!(most > 0)) return 0;
                for (int i = (int)(a / TrackEvery); i * TrackEvery < b && i < Track.Length / 3; i++) over += TrackAt(i).Length * Math.Max(0, Math.Min(b, (i + 1) * TrackEvery) - Math.Max(a, i * TrackEvery));
                return over / most;
            }

            var (rise, fall) = Ramps();
            double sum = 0, from = a, late = Duration - fall;
            // smooth between the ramps' corners, and over each quarter of a wave
            double quarter = IsWave(Shape) && Frequency > 0 ? 0.25 / Frequency : Shape == TimedLoadShape.HalfSine ? 0.25 * Duration : double.PositiveInfinity;
            while (from < b)
            {
                double to = b;
                if (rise > from && rise < to) to = rise;
                if (late > from && late < to) to = late;
                if (!double.IsInfinity(quarter))
                {
                    double next = (Math.Floor(from / quarter + 1e-9) + 1) * quarter;
                    if (next < to) to = next;
                }

                if (!(to > from)) break;
                sum += Smooth(from, to);
                from = to;
            }

            return sum;
        }

        private Vec3 TrackAt(int i) => Track != null && i >= 0 && 3 * i + 2 < Track.Length ? new Vec3(Track[3 * i], Track[3 * i + 1], Track[3 * i + 2]) : Vec3.Zero;

        private double[]? _peakOf;
        private Vec3 _peak;

        /// <summary>[elle-cekme] The recorded force at its largest (N).</summary>
        public Vec3 TrackPeak()
        {
            if (ReferenceEquals(_peakOf, Track)) return _peak;
            _peak = Vec3.Zero;
            for (int i = 0; 3 * i + 2 < (Track?.Length ?? 0); i++)
                if (TrackAt(i) is var f && f.LengthSquared > _peak.LengthSquared) _peak = f;
            _peakOf = Track;
            return _peak;
        }

        /// <summary>[elle-cekme] The recorded force over time from <paramref name="a"/> to <paramref name="b"/> seconds into it (N·s), at the size the vector gives it.</summary>
        public Vec3 TrackSum(double a, double b)
        {
            double most = TrackPeak().Length;
            a = Math.Max(0, a);
            b = Math.Min(Duration, b);
            if (Track == null || !(most > 0) || !(b > a)) return Vec3.Zero;
            var sum = Vec3.Zero;
            for (int i = (int)(a / TrackEvery); i * TrackEvery < b && i < Track.Length / 3; i++) sum += TrackAt(i) * Math.Max(0, Math.Min(b, (i + 1) * TrackEvery) - Math.Max(a, i * TrackEvery));
            return sum * (Vector.Length / most);
        }

        /// <summary>Gauss's five points: exact for the ramps and the triangles, a sine's quarter to 10⁻¹⁰.</summary>
        private double Smooth(double a, double b)
        {
            const double x1 = 0.538469310105683, x2 = 0.906179845938664, w0 = 0.568888888888889, w1 = 0.478628670499366, w2 = 0.236926885056189;
            double m = (a + b) / 2, r = (b - a) / 2;
            return r * (w0 * ShapeAt(m) + w1 * (ShapeAt(m - r * x1) + ShapeAt(m + r * x1)) + w2 * (ShapeAt(m - r * x2) + ShapeAt(m + r * x2)));
        }

        /// <summary>The start of the one of its times that is on between two moments of the run; null when none is.</summary>
        public double? On(double from, double to)
        {
            const double eps = 1e-9;
            if (Off) return null;
            int times = Times, first = times > 1 ? (int)Math.Max(0, Math.Min(times - 1, Math.Floor((from + eps - Start) / Every))) : 0;
            for (int i = first; i < times && i <= first + 1; i++)
            {
                double s = Start + i * Every;
                if (AtOnce ? s >= from - eps && s < to - eps : s < to - eps && s + Duration > from + eps) return s;
            }

            return null;
        }

        /// <summary>Its value now (in its unit, with its sign): what the timeline and the graphs draw. A load given at once reads 0.</summary>
        public double ValueAt(double time) => !AtOnce && On(time, time + 1e-6) is { } s ? SignedAt(time - s) : 0;
    }
}
