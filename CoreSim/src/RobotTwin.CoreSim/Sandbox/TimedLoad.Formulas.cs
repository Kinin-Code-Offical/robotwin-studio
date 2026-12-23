using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sdk.Expressions;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[yuk-formul] What a load's functions can read besides the time: where the part is at the load's place, and how fast that place goes (world axes).</summary>
    public readonly struct LoadState
    {
        public LoadState(double run, Vec3 at, Vec3 speed)
        {
            Run = run;
            At = at;
            Speed = speed;
        }

        /// <summary>The run's clock (s).</summary>
        public double Run { get; }
        public Vec3 At { get; }
        public Vec3 Speed { get; }
    }

    /// <summary>
    /// [yuk-formul] A load that follows functions of the time: its size, and each part of its vector, so its direction too. They are
    /// written in the world's expression language (Sdk/Expressions) with t (s since the load started), T (how long it lasts), time
    /// (the run's clock), x y z (its place, m) and vx vy vz (that place's speed, m/s), and may call the load's series by their names
    /// (Sandbox/LoadSeries.cs). A size takes the vector's direction; the shape and the rise and fall multiply what the functions give.
    /// </summary>
    public sealed partial class TimedLoad
    {
        /// <summary>Its size over time (in its unit, a minus turning it round); null: the vector's own.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Size { get; set; }

        /// <summary>The parts of its vector over time; null: the number beside it.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? XOf { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? YOf { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ZOf { get; set; }

        /// <summary>[yuk-dizi] The curves its functions may call by name; null: none. A list and its series are replaced, never changed.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<LoadSeries>? Series { get; set; }

        /// <summary>It follows a function rather than a number.</summary>
        [JsonIgnore]
        public bool HasFunctions => Size != null || XOf != null || YOf != null || ZOf != null;

        /// <summary>A function of its vector: its direction changes.</summary>
        [JsonIgnore]
        public bool Turning => XOf != null || YOf != null || ZOf != null;

        /// <summary>
        /// [b41-montaj-eksiksiz] Turns its vector with what it is put on (an assembly placed turned in a world); the functions of
        /// its parts are mixed as the numbers are.
        /// </summary>
        public void Turn(Quat q)
        {
            Vec3 a = q.Rotate(Vec3.UnitX), b = q.Rotate(Vec3.UnitY), c = q.Rotate(Vec3.UnitZ);
            if (Turning)
            {
                string[] of = { Of(XOf, X), Of(YOf, Y), Of(ZOf, Z) };
                (XOf, YOf, ZOf) = (Mix(a.X, b.X, c.X), Mix(a.Y, b.Y, c.Y), Mix(a.Z, b.Z, c.Z));

                string Mix(double x, double y, double z)
                {
                    var sum = new List<string>();
                    foreach (var (share, part) in new[] { (x, of[0]), (y, of[1]), (z, of[2]) })
                    {
                        if (Math.Abs(share) < 1e-12 || part == "0") continue;
                        sum.Add(share == 1 ? "(" + part + ")" : "(" + share.ToString("R", CultureInfo.InvariantCulture) + ")*(" + part + ")");
                    }

                    return sum.Count == 0 ? "0" : string.Join(" + ", sum);
                }
            }

            var v = q.Rotate(new Vec3(X, Y, Z));
            (X, Y, Z) = (v.X, v.Y, v.Z);

            static string Of(string? function, double number) => function ?? number.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>The kinds that can follow functions: a blow has its own shape, what is given at once has no time.</summary>
        public static bool CanFollow(TimedLoadKind kind) => kind is not (TimedLoadKind.Impulse or TimedLoadKind.Twist);

        private static readonly string[] Variables = { "t", "T", "time", "x", "y", "z", "vx", "vy", "vz" };

        private static readonly ExpressionScope FunctionScope = MakeScope(null);

        private static ExpressionScope MakeScope(IReadOnlyList<LoadSeries>? series)
        {
            if (series == null && FunctionScope != null) return FunctionScope;
            var s = new ExpressionScope();
            foreach (string v in Variables) s.Declare(v);
            foreach (var one in series ?? Array.Empty<LoadSeries>()) s.Function(one.Name, one.At);
            return s;
        }

        internal static bool IsVariable(string name) => Array.IndexOf(Variables, name) >= 0;

        private sealed class Compiled
        {
            public string? Size, X, Y, Z;
            public List<LoadSeries>? Series;
            public LoadSeries[] Called = Array.Empty<LoadSeries>();   // those its functions call
            public Func<double[], double>? SizeOf, XOf, YOf, ZOf;
            public double[] Slots = Array.Empty<double>();
            public bool OfState;
            public bool Jumps;   // it may jump from one value to another within a step
            public double Peak = double.NaN;
            public bool BothWays;
            public double PeakFor;
        }

        private Compiled? _compiled;

        private Compiled Functions()
        {
            var c = _compiled;
            if (c != null && c.Size == Size && c.X == XOf && c.Y == YOf && c.Z == ZOf && ReferenceEquals(c.Series, Series)) return c;
            var scope = MakeScope(Series);
            c = new Compiled { Size = Size, X = XOf, Y = YOf, Z = ZOf, Series = Series, Slots = scope.NewSlots(), Called = Series?.Where(Calls).ToArray() ?? Array.Empty<LoadSeries>() };
            Func<double[], double>? Of(string? source)
            {
                if (source == null) return null;
                c.OfState |= Reads(source, scope);
                c.Jumps |= System.Text.RegularExpressions.Regex.IsMatch(source, @"[<>=?%!]|\b(if|square|saw|pulse|step|floor|ceil|round|frac|sign|hash)\b");
                return ExpressionProgram.CompileExpression(source, scope);
            }

            c.SizeOf = Of(Size);
            c.XOf = Of(XOf);
            c.YOf = Of(YOf);
            c.ZOf = Of(ZOf);
            return _compiled = c;
        }

        /// <summary>It reads where the part is or how fast it goes, or the run's clock: not known before the run.</summary>
        private static bool Reads(string source, ExpressionScope scope)
        {
            foreach (string name in ExpressionProgram.Compile("f = " + source, scope).Read)
                if (name != "t" && name != "T" && name != "f") return true;
            return false;
        }

        /// <summary>One of its functions calls the series.</summary>
        public bool Calls(LoadSeries series)
        {
            string call = @"(?<![\w.])" + System.Text.RegularExpressions.Regex.Escape(series.Name) + @"\s*\(";
            foreach (string? f in new[] { Size, XOf, YOf, ZOf })
                if (f != null && System.Text.RegularExpressions.Regex.IsMatch(f, call)) return true;
            return false;
        }

        /// <summary>What it does depends on the run: no curve of it can be drawn before.</summary>
        [JsonIgnore]
        public bool FollowsThePart => HasFunctions && Problem() == null && Functions().OfState;

        /// <summary>A function with the signs people write in the language's own: "2·π·t²" is 2*pi*t^2, "−" a minus.</summary>
        public static string CleanFunction(string text)
        {
            var s = new System.Text.StringBuilder(text.Trim());
            foreach (var (sign, plain) in new[] { ("·", "*"), ("×", "*"), ("−", "-"), ("–", "-"), ("÷", "/"), ("²", "^2"), ("³", "^3"), ("π", "pi"), ("√", "sqrt") }) s.Replace(sign, plain);
            return s.ToString();
        }

        /// <summary>
        /// Its functions as they go on <paramref name="by"/> seconds into it: what a clip cut in two gives its second half, t counted
        /// from there and T the whole's as before.
        /// </summary>
        public void GoOnFrom(double by, double whole)
        {
            string? On(string? f)
            {
                if (f == null) return null;
                static string Number(double v) => v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
                f = System.Text.RegularExpressions.Regex.Replace(f, @"(?<![\w.])T(?![\w.(])", Number(whole));
                return by == 0 ? f : System.Text.RegularExpressions.Regex.Replace(f, @"(?<![\w.])t(?![\w.(])", "(t + " + Number(by) + ")");
            }

            (Size, XOf, YOf, ZOf) = (On(Size), On(XOf), On(YOf), On(ZOf));
        }

        /// <summary>Its vector where it is largest, in its own axes: the way it is shown before it acts.</summary>
        public Vec3 LargestVector()
        {
            if (!HasFunctions || Problem() != null) return Vector;
            var best = Vec3.Zero;
            foreach (double t in Looks(200))
                if (VectorAt(t) is var v && v.LengthSquared > best.LengthSquared * (1 + 1e-9)) best = v;
            return best;
        }

        /// <summary>What cannot be read of a function, in Turkish and English; null when it can be.</summary>
        public static (string Turkish, string English)? FunctionProblem(string source, IReadOnlyList<LoadSeries>? series = null)
        {
            if (string.IsNullOrWhiteSpace(source)) return ("fonksiyonu boş", "its function is empty");
            try
            {
                ExpressionProgram.CompileExpression(source, MakeScope(series));
                return null;
            }
            catch (ExpressionException ex)
            {
                return (ex.Detail, $"its function '{source}' cannot be read at character {ex.Position + 1} (variables: {string.Join(", ", Variables)}" +
                    (series?.Count > 0 ? "; series: " + string.Join(", ", series.Select(s => s.Name)) : string.Empty) + ")");
            }
        }

        private (string Turkish, string English)? FunctionsProblem()
        {
            foreach (var s in Series ?? Enumerable.Empty<LoadSeries>())
            {
                if (s.Problem() is { } no) return no;
                if (Series!.Count(o => o.Name == s.Name) > 1) return ($"'{s.Name}' adında iki dizi var", $"it has two series named '{s.Name}'");
            }

            if (!HasFunctions) return null;
            if (!CanFollow(Kind)) return ("darbe fonksiyon izlemez", "a blow follows no function: use a force or a torque");
            if (Track != null) return ("kayıtlı itiş fonksiyon izlemez", "a recorded push follows no function");
            if (AtOnce) return ("fonksiyon için bir süresi olmalı", "it needs a duration to follow a function");
            foreach (string? f in new[] { Size, XOf, YOf, ZOf })
                if (f != null && FunctionProblem(f, Series) is { } wrong) return wrong;
            return null;
        }

        /// <summary>The moments its curve is looked at for its largest: evenly over its time, and at each sample of the series it calls.</summary>
        private IEnumerable<double> Looks(int n)
        {
            for (int i = 0; i <= n; i++) yield return Duration * Math.Min(i + 1e-6, n - 1e-6) / n;
            foreach (var s in Functions().Called)
                foreach (double t in s.Times)
                    if (t <= Duration) yield return t;
        }

        /// <summary>The vector the numbers and the functions give <paramref name="t"/> seconds into it, in its own axes, before its shape; nothing where a function has no value.</summary>
        private Vec3 Written(double t, in LoadState now)
        {
            var c = Functions();
            var s = c.Slots;
            s[0] = t;
            s[1] = Duration;
            s[2] = now.Run;
            (s[3], s[4], s[5]) = (now.At.X, now.At.Y, now.At.Z);
            (s[6], s[7], s[8]) = (now.Speed.X, now.Speed.Y, now.Speed.Z);
            var v = new Vec3(c.XOf?.Invoke(s) ?? X, c.YOf?.Invoke(s) ?? Y, c.ZOf?.Invoke(s) ?? Z);
            if (c.SizeOf != null)
            {
                double n = v.Length;
                v = n > 1e-300 ? v * (c.SizeOf(s) / n) : Vec3.Zero;
            }

            return Finite(v.X) && Finite(v.Y) && Finite(v.Z) ? v : Vec3.Zero;
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Its vector <paramref name="t"/> seconds into it, in its own axes: what is written, its shape, its rise and its fall.</summary>
        public Vec3 VectorAt(double t, in LoadState now = default) => HasFunctions ? Written(t, now) * ShapeAt(t) : Vector * ShapeAt(t);

        /// <summary>
        /// The sum of <see cref="VectorAt"/> over time from <paramref name="a"/> to <paramref name="b"/> seconds into it, the part as it is
        /// now: by Gauss's five points over the run's step, over each eighth of it when a function may jump, so what a pulse gives is
        /// within an eighth of a step of it; from sample to sample of a series, so what a record gives is the record's own sum.
        /// </summary>
        public Vec3 VectorSum(double a, double b, in LoadState now = default)
        {
            a = Math.Max(0, a);
            b = Math.Min(Duration, b);
            if (!(b > a)) return Vec3.Zero;
            if (!HasFunctions) return Vector * ShapeSum(a, b);
            var called = Functions().Called;
            if (called.Length == 0) return Gauss(a, b, now);
            var all = Vec3.Zero;
            for (double at = a; at < b;)
            {
                double next = b;
                foreach (var s in called)
                    if (s.After(at) is var k && k < s.Times.Length && s.Times[k] < next) next = s.Times[k];
                all += Gauss(at, next, now);
                at = next;
            }

            return all;
        }

        private Vec3 Gauss(double a, double b, in LoadState now)
        {
            int pieces = Functions().Jumps ? 8 : 1;
            const double x1 = 0.538469310105683, x2 = 0.906179845938664, w0 = 0.568888888888889, w1 = 0.478628670499366, w2 = 0.236926885056189;
            var sum = Vec3.Zero;
            double r = (b - a) / (2 * pieces);
            for (int i = 0; i < pieces; i++)
            {
                double m = a + (2 * i + 1) * r;
                sum += VectorAt(m, now) * w0 + (VectorAt(m - r * x1, now) + VectorAt(m + r * x1, now)) * w1 + (VectorAt(m - r * x2, now) + VectorAt(m + r * x2, now)) * w2;
            }

            return sum * r;
        }

        /// <summary>Its value (with its size's sign when only the size is a function), in its unit, <paramref name="t"/> seconds into it.</summary>
        public double SignedAt(double t)
        {
            if (OfJoint) return VectorAt(t).X;   // [yuk-eklem] along its axis or against it
            if (!HasFunctions) return ShapeAt(t) * Vector.Length;
            var v = VectorAt(t);
            return Turning ? v.Length : v.Dot(Vector) < 0 ? -v.Length : v.Length;
        }

        /// <summary>Its largest value over its time and whether it goes both ways: what its curve is drawn to.</summary>
        public (double Most, bool BothWays) Peak()
        {
            if (!HasFunctions) return (Vector.Length, IsWave(Shape) || OfJoint && X < 0);
            var c = Functions();
            double key = Duration + 1e3 * Rise + 1e6 * Fall + 1e9 * Frequency + X + 7 * Y + 13 * Z + (int)Shape;
            if (!double.IsNaN(c.Peak) && c.PeakFor == key) return (c.Peak, c.BothWays);
            double most = 0, least = 0;
            foreach (double t in Looks(1000))
            {
                double v = SignedAt(t);
                most = Math.Max(most, v);
                least = Math.Min(least, v);
            }

            c.PeakFor = key;
            c.BothWays = least < -1e-9 * Math.Max(1e-300, most) && least < 0;
            c.Peak = Math.Max(most, -least);
            return (c.Peak, c.BothWays);
        }

        /// <summary>The parts of its vector that are held when it is a speed: those with a function, and those that are not nought.</summary>
        public (bool X, bool Y, bool Z) Parts() => (XOf != null || X != 0, YOf != null || Y != 0, ZOf != null || Z != 0);
    }
}
