using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [xacro-python] One Python expression, evaluated as Python does: the arithmetic of a robot description
    /// (<c>${-pi/2 + i*step}</c>), its conditions (<c>'left' if side == 1 else 'right'</c>), its lists, texts and comprehensions.
    /// Values are <c>long</c>, <c>double</c>, <c>bool</c>, <c>string</c>, <c>null</c> (None), <c>List&lt;object&gt;</c>
    /// (<see cref="Fixed"/> for a tuple, <see cref="Unique"/> for a set), <c>Dictionary&lt;string, object&gt;</c>, <see cref="Function"/> and <see cref="INames"/>.
    /// An expression reads nothing but the names it is given: no files, no imports, no statements.
    /// </summary>
    internal static class PythonExpression
    {
        internal delegate object? Function(IReadOnlyList<object?> args, IReadOnlyDictionary<string, object?> named);

        /// <summary>Where names are looked up; as a value it is a namespace ("math.pi").</summary>
        internal interface INames
        {
            bool TryGet(string name, out object? value);
        }

        internal sealed class Names : INames
        {
            public readonly Dictionary<string, object?> Own = new Dictionary<string, object?>(StringComparer.Ordinal);

            public bool TryGet(string name, out object? value) => Own.TryGetValue(name, out value);
        }

        /// <summary>A tuple: a list that prints in round brackets and is no list's equal.</summary>
        internal sealed class Fixed : List<object>
        {
            public Fixed(IEnumerable<object?> items) : base(items!) { }
        }

        /// <summary>A set: each of its items once, in the order they came.</summary>
        internal sealed class Unique : List<object>
        {
            public Unique(IEnumerable<object?> items)
            {
                var texts = new HashSet<string>(StringComparer.Ordinal);
                foreach (var x in items)
                    if (x is string s ? texts.Add(s) : !this.Any(y => Same(x, y))) Add(x!);
            }
        }

        private static bool Alike(List<object> a, List<object> b) => a is Fixed == b is Fixed && a is Unique == b is Unique;

        private const int Most = 1000000;   // items of one list, characters of one text

        private static readonly IReadOnlyDictionary<string, object?> NoNames = new Dictionary<string, object?>();

        /// <summary>The value of <paramref name="text"/>; what cannot be read or computed is refused.</summary>
        public static object? Evaluate(string text, INames names)
        {
            try
            {
                return new Reader(text).Whole()(new Frame(names));
            }
            catch (InsufficientExecutionStackException)
            {
                throw TooMuch(text);
            }
        }

        private static InvalidDataException TooMuch(string text) =>
            new InvalidDataException($"xacro: ifade çok büyük: {(text.Length > 60 ? text.Substring(0, 60) + "…" : text)}");

        // ---------------------------------------------------------------- texts of values

        /// <summary>str(value)</summary>
        public static string Text(object? v) => v switch
        {
            string s => s,
            null => "None",
            bool b => b ? "True" : "False",
            long n => n.ToString(CultureInfo.InvariantCulture),
            double d => Text(d),
            Fixed t => "(" + string.Join(", ", t.Select(Quoted)) + (t.Count == 1 ? ",)" : ")"),
            Unique u => u.Count == 0 ? "set()" : "{" + string.Join(", ", u.Select(Quoted)) + "}",
            List<object> l => "[" + string.Join(", ", l.Select(Quoted)) + "]",
            Dictionary<string, object> m => "{" + string.Join(", ", m.Select(kv => Quoted(kv.Key) + ": " + Quoted(kv.Value))) + "}",
            Function => "<function>",
            _ => "<namespace>"
        };

        /// <summary>repr(value)</summary>
        private static string Quoted(object? v)
        {
            if (!(v is string s)) return Text(v);
            char q = s.IndexOf('\'') >= 0 && s.IndexOf('"') < 0 ? '"' : '\'';
            var sb = new StringBuilder().Append(q);
            foreach (char c in s)
            {
                if (c == q || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else if (c == '\r') sb.Append("\\r");
                else sb.Append(c);
            }

            return sb.Append(q).ToString();
        }

        /// <summary>The shortest digits that read back as the same number, always with a point or an exponent (2.0, 1e-07).</summary>
        private static string Text(double d)
        {
            if (double.IsNaN(d)) return "nan";
            if (double.IsInfinity(d)) return d > 0 ? "inf" : "-inf";
            string sign = d < 0 || d == 0 && double.IsNegativeInfinity(1 / d) ? "-" : string.Empty;
            if (d == 0) return sign + "0.0";
            string r = Math.Abs(d).ToString("R", CultureInfo.InvariantCulture);
            int e = r.IndexOf('E');
            int ten = e < 0 ? 0 : int.Parse(r.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            string mantissa = e < 0 ? r : r.Substring(0, e);
            int dot = mantissa.IndexOf('.');
            int whole = (dot < 0 ? mantissa.Length : dot) + ten;   // digits before the point
            string digits = mantissa.Replace(".", string.Empty);
            int zeros = digits.Length - digits.TrimStart('0').Length;
            digits = digits.Trim('0');
            whole -= zeros;
            if (whole > 16 || whole < -3) return sign + digits.Substring(0, 1) + (digits.Length > 1 ? "." + digits.Substring(1) : string.Empty) + Power(whole - 1);
            if (whole <= 0) return sign + "0." + new string('0', -whole) + digits;
            return sign + (digits.Length <= whole ? digits.PadRight(whole, '0') + ".0" : digits.Substring(0, whole) + "." + digits.Substring(whole));
        }

        private static string Power(int ten) => "e" + (ten < 0 ? "-" : "+") + Math.Abs(ten).ToString("00", CultureInfo.InvariantCulture);

        /// <summary>int(text), or null.</summary>
        public static object? Whole(string text, int radix = 10)
        {
            string t = text.Trim();
            bool minus = t.StartsWith("-", StringComparison.Ordinal);
            if (minus || t.StartsWith("+", StringComparison.Ordinal)) t = t.Substring(1);
            if (t.Length > 2 && t[0] == '0' && (radix == 16 && (t[1] | 32) == 'x' || radix == 2 && (t[1] | 32) == 'b' || radix == 8 && (t[1] | 32) == 'o')) t = t.Substring(2);
            if (t.Length == 0 || t[0] == '_' || t[t.Length - 1] == '_' || t.Contains("__")) return null;
            long n = 0;
            double big = 0;
            bool over = false;
            foreach (char c in t)
            {
                if (c == '_') continue;
                int v = c >= '0' && c <= '9' ? c - '0' : (c | 32) >= 'a' && (c | 32) <= 'z' ? (c | 32) - 'a' + 10 : 99;
                if (v >= radix) return null;
                over |= n > (long.MaxValue - v) / radix;
                if (!over) n = n * radix + v;
                big = big * radix + v;
            }

            return over ? (object)(minus ? -big : big) : minus ? -n : n;
        }

        /// <summary>float(text), or null.</summary>
        public static double? Real(string text)
        {
            string t = text.Trim(), bare = t.TrimStart('-', '+').ToLowerInvariant();
            if (t.Length - bare.Length > 1 || bare.Length == 0) return null;
            double sign = t[0] == '-' ? -1 : 1;
            if (bare == "inf" || bare == "infinity") return sign * double.PositiveInfinity;
            if (bare == "nan") return double.NaN;
            if (!(bare[0] >= '0' && bare[0] <= '9' || bare[0] == '.')) return null;
            if (bare.IndexOf('_') >= 0)
            {
                for (int i = 0; i < bare.Length; i++)
                    if (bare[i] == '_' && (i == 0 || i == bare.Length - 1 || !char.IsDigit(bare[i - 1]) || !char.IsDigit(bare[i + 1]))) return null;
                bare = bare.Replace("_", string.Empty);
            }

            return double.TryParse(bare, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out double d) ? sign * d : (double?)null;
        }

        /// <summary>A number with so many decimals; one that lies exactly halfway goes to the even digit.</summary>
        private static string Decimals(double x, int n)
        {
            if (Endless(x)) return Text(x);
            double size = Math.Abs(x);
            string s = size.ToString("F" + n.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            double halves = size * Math.Pow(2, n + 1);
            if (halves < 9e15 && halves == Math.Floor(halves) && halves % 2 == 1 && (s[s.Length - 1] - '0') % 2 == 1) s = s.Substring(0, s.Length - 1) + (char)(s[s.Length - 1] - 1);
            return (x < 0 || x == 0 && double.IsNegativeInfinity(1 / x) ? "-" : string.Empty) + s;
        }

        // ---------------------------------------------------------------- operations

        public static bool Truthy(object? v) => v switch
        {
            null => false,
            bool b => b,
            long n => n != 0,
            double d => d != 0,
            string s => s.Length > 0,
            List<object> l => l.Count > 0,
            Dictionary<string, object> m => m.Count > 0,
            _ => true
        };

        private static bool Integral(object? v) => v is long || v is bool;

        private static bool Numeric(object? v) => v is long || v is double || v is bool;

        private static long N(object? v) => v is bool b ? (b ? 1 : 0) : (long)v!;

        private static double D(object? v) => v switch
        {
            double d => d,
            long n => n,
            bool b => b ? 1 : 0,
            _ => throw new InvalidDataException($"xacro: '{Short(v)}' bir sayı değil.")
        };

        private static long Index(object? v) => Integral(v) ? N(v) : throw new InvalidDataException($"xacro: '{Short(v)}' bir tam sayı değil.");

        private static string Short(object? v)
        {
            string s = Text(v);
            return s.Length > 40 ? s.Substring(0, 40) + "…" : s;
        }

        private static bool Same(object? a, object? b)
        {
            if (Numeric(a) && Numeric(b)) return Integral(a) && Integral(b) ? N(a) == N(b) : D(a) == D(b);
            if (a is string s && b is string t) return string.Equals(s, t, StringComparison.Ordinal);
            if (a is List<object> l && b is List<object> m) return Alike(l, m) && l.Count == m.Count && (l is Unique ? l.All(x => Within(x, m)) : !l.Where((x, i) => !Same(x, m[i])).Any());
            if (a is Dictionary<string, object> p && b is Dictionary<string, object> q) return p.Count == q.Count && p.All(kv => q.TryGetValue(kv.Key, out var v) && Same(kv.Value, v));
            return ReferenceEquals(a, b);
        }

        /// <summary>Below 0, 0 or above it; not-a-number compares as nothing (null).</summary>
        private static int? Order(object? a, object? b)
        {
            if (Integral(a) && Integral(b)) return N(a).CompareTo(N(b));
            if (Numeric(a) && Numeric(b)) return double.IsNaN(D(a)) || double.IsNaN(D(b)) ? (int?)null : D(a).CompareTo(D(b));
            if (a is string s && b is string t) return string.CompareOrdinal(s, t);
            if (a is List<object> l && b is List<object> m && Alike(l, m) && !(l is Unique))
            {
                for (int i = 0; i < l.Count && i < m.Count; i++)
                    if (!Same(l[i], m[i])) return Order(l[i], m[i]);
                return l.Count.CompareTo(m.Count);
            }

            throw Unfit("<", a, b);
        }

        private static InvalidDataException Unfit(string op, object? a, object? b) =>
            new InvalidDataException($"xacro: '{op}' bu değerlerle yapılamaz: {Short(a)}, {Short(b)}");

        private static bool Within(object? item, object? holder) => holder switch
        {
            string s when item is string part => s.Contains(part),
            Dictionary<string, object> m => m.ContainsKey(Text(item)),
            List<object> l => l.Any(x => Same(x, item)),
            _ => throw Unfit("in", item, holder)
        };

        private static bool Holds(string op, object? a, object? b)
        {
            switch (op)
            {
                case "==": return Same(a, b);
                case "!=": return !Same(a, b);
                case "in": return Within(a, b);
                case "not in": return !Within(a, b);
                case "<=" when a is Unique u && b is Unique v: return u.All(x => Within(x, v));
                case ">=" when a is Unique u && b is Unique v: return v.All(x => Within(x, u));
                case "is": return a?.GetType() == b?.GetType() && Same(a, b);
                case "is not": return !(a?.GetType() == b?.GetType() && Same(a, b));
                case "<": return Order(a, b) < 0;
                case "<=": return Order(a, b) <= 0;
                case ">": return Order(a, b) > 0;
                default: return Order(a, b) >= 0;
            }
        }

        private static object Operate(string op, object? a, object? b)
        {
            if (op == "%" && a is string pattern) return Percent(pattern, b);
            if (op == "+" && a is string s && b is string t) return Kept(s.Length + (long)t.Length) ? s + t : throw TooMuch(s);
            if (a is Unique one && b is Unique two)
            {
                switch (op)
                {
                    case "-": return new Unique(one.Where(x => !Within(x, two)));
                    case "&": return new Unique(one.Where(x => Within(x, two)));
                    case "|": return new Unique(one.Concat(two));
                    case "^": return new Unique(one.Where(x => !Within(x, two)).Concat(two.Where(x => !Within(x, one))));
                    default: throw Unfit(op, a, b);
                }
            }

            if (op == "+" && a is List<object> l && b is List<object> m && Alike(l, m))
            {
                if (!Kept(l.Count + (long)m.Count)) throw TooMuch(Short(a));
                return l is Fixed ? new Fixed(l.Concat(m)) : l.Concat(m).ToList();
            }

            if (op == "*" && (a is string || a is List<object>) && Integral(b)) return Repeated(a, N(b));
            if (op == "*" && (b is string || b is List<object>) && Integral(a)) return Repeated(b, N(a));
            if (!Numeric(a) || !Numeric(b)) throw Unfit(op, a, b);
            if (Integral(a) && Integral(b) && op != "/") return Whole(op, N(a), N(b), a is bool && b is bool);
            double x = D(a), y = D(b);
            switch (op)
            {
                case "+": return x + y;
                case "-": return x - y;
                case "*": return x * y;
                case "/": return y != 0 ? x / y : throw Zero(op, a);
                case "//": return y != 0 ? Divided(x, y).Quotient : throw Zero(op, a);
                case "%": return y != 0 ? Divided(x, y).Left : throw Zero(op, a);
                case "**":
                {
                    if (x == 0 && y < 0) throw Zero(op, a);
                    double p = Math.Pow(x, y);
                    return Endless(p) && !Endless(x) && !Endless(y) ? throw Unfit(op, a, b) : p;
                }

                default: throw Unfit(op, a, b);
            }
        }

        private static bool Kept(long count) => count <= Most;

        private static object Repeated(object what, long times)
        {
            times = Math.Max(0, times);
            long size = what is string s ? s.Length : ((List<object>)what).Count;
            if (size > 0 && times > Most / size) throw TooMuch(Short(what));
            if (size == 0) times = 0;
            if (what is string t) return new StringBuilder().Insert(0, t, (int)times).ToString();
            var items = Enumerable.Repeat((List<object>)what, (int)times).SelectMany(x => x);
            return what is Fixed ? new Fixed(items) : items.ToList();
        }

        private static InvalidDataException Zero(string op, object? a) => new InvalidDataException($"xacro: sıfıra bölünüyor: {Short(a)} {op} 0");

        private static object Whole(string op, long a, long b, bool flags)
        {
            try
            {
                switch (op)
                {
                    case "+": return checked(a + b);
                    case "-": return checked(a - b);
                    case "*": return checked(a * b);
                    case "//":
                        if (b == 0) throw Zero(op, a);
                        return b == -1 ? checked(-a) : a / b - (a % b != 0 && a < 0 != b < 0 ? 1 : 0);
                    case "%":
                        if (b == 0) throw Zero(op, a);
                        return b == -1 ? 0 : a % b != 0 && a < 0 != b < 0 ? a % b + b : a % b;
                    case "**":
                    {
                        if (b < 0) return a != 0 ? Math.Pow(a, b) : throw Zero(op, a);
                        if (a == 0 || a == 1 || b == 0) return b == 0 ? 1L : a;
                        long p = 1;
                        if (a == -1) return b % 2 == 0 ? 1L : -1L;
                        for (long i = 0; i < b; i++) p = checked(p * a);
                        return p;
                    }

                    case "&": return flags ? a != 0 && b != 0 : (object)(a & b);
                    case "|": return flags ? a != 0 || b != 0 : (object)(a | b);
                    case "^": return flags ? a != b : (object)(a ^ b);
                    case "<<": return b >= 0 && b < 63 && Math.Abs((double)a) < 1L << (int)(62 - b) ? a << (int)b : throw Unfit(op, a, b);
                    default: return b >= 0 ? a >> (int)Math.Min(b, 63) : throw Unfit(op, a, b);
                }
            }
            catch (OverflowException)
            {
                // (Python's whole numbers have no end; these go on as real ones)
                double x = a, y = b, v = op == "+" ? x + y : op == "-" ? x - y : op == "*" ? x * y : op == "//" ? x / y : Math.Pow(x, y);
                return double.IsInfinity(v) ? throw Unfit(op, a, b) : v;
            }
        }

        /// <summary>Division as Python has it: the rest takes the divisor's sign.</summary>
        private static (double Quotient, double Left) Divided(double a, double b)
        {
            double rest = a % b, whole = (a - rest) / b;
            if (rest != 0)
            {
                if (b < 0 != rest < 0)
                {
                    rest += b;
                    whole -= 1;
                }
            }
            else
            {
                rest = b < 0 ? -0.0 : 0.0;
            }

            double floor = Math.Floor(whole);
            if (whole - floor > 0.5) floor += 1;
            return (whole == 0 ? a / b < 0 ? -0.0 : 0.0 : floor, rest);
        }

        // ---------------------------------------------------------------- "%.3f" % x

        private static string Percent(string pattern, object? value)
        {
            var sb = new StringBuilder();
            var list = value as Fixed;
            int next = 0;
            for (int i = 0; i < pattern.Length; i++)
            {
                if (pattern[i] != '%')
                {
                    sb.Append(pattern[i]);
                    continue;
                }

                i++;
                if (i < pattern.Length && pattern[i] == '%')
                {
                    sb.Append('%');
                    continue;
                }

                object? item = null;
                bool taken = false;
                int close = i < pattern.Length && pattern[i] == '(' ? pattern.IndexOf(')', i) : -1;
                if (close > 0)
                {
                    item = Entry(value, pattern.Substring(i + 1, close - i - 1));
                    taken = true;
                    i = close + 1;
                }

                int from = i;
                while (i < pattern.Length && "-+ 0#".IndexOf(pattern[i]) >= 0) i++;
                string flags = pattern.Substring(from, i - from);
                int width = Digits(pattern, ref i) ?? 0, places = -1;
                if (i < pattern.Length && pattern[i] == '.')
                {
                    i++;
                    places = Digits(pattern, ref i) ?? 0;
                }

                if (i >= pattern.Length || width > 1000 || places > 1000 || "diufFeEgGsrxXoc".IndexOf(pattern[i]) < 0) throw Unfit("%", pattern, value);
                if (!taken)
                {
                    if (list == null ? next > 0 : next >= list.Count) throw Unfit("%", pattern, value);
                    item = list == null ? value : list[next];
                    next++;
                }

                string s = Written(pattern[i], item, places, flags, pattern);
                if (s.Length < width)
                {
                    bool number = Numeric(item) && pattern[i] != 's' && pattern[i] != 'r';
                    int sign = number && (s[0] == '-' || s[0] == '+' || s[0] == ' ') ? 1 : 0;
                    s = flags.Contains("-") ? s.PadRight(width) : number && flags.Contains("0") ? s.Substring(0, sign) + s.Substring(sign).PadLeft(width - sign, '0') : s.PadLeft(width);
                }

                sb.Append(s);
            }

            if (list != null && next < list.Count) throw Unfit("%", pattern, value);
            return sb.ToString();
        }

        private static int? Digits(string s, ref int i)
        {
            int from = i, n = 0;
            for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) n = Math.Min(100000, n * 10 + s[i] - '0');
            return i > from ? n : (int?)null;
        }

        private static string Written(char kind, object? v, int places, string flags, string pattern)
        {
            if (kind == 's' || kind == 'r')
            {
                string t = kind == 's' ? Text(v) : Quoted(v);
                return places >= 0 && t.Length > places ? t.Substring(0, places) : t;
            }

            if (kind == 'c' && v is string one && one.Length == 1) return one;
            if (!Numeric(v)) throw Unfit("%", pattern, v);
            string s;
            switch (kind)
            {
                case 'c': return ((char)N(v is double ? throw Unfit("%", pattern, v) : v)).ToString();
                case 'd':
                case 'i':
                case 'u':
                    s = v is double real ? (Truncated(real) + 0.0).ToString("F0", CultureInfo.InvariantCulture) : N(v).ToString(CultureInfo.InvariantCulture);
                    break;
                case 'x':
                case 'X':
                case 'o':
                {
                    if (!Integral(v)) throw Unfit("%", pattern, v);
                    long n = N(v), size = Math.Abs(n);
                    s = (n < 0 ? "-" : string.Empty) + (kind == 'o' ? Convert.ToString(size, 8) : size.ToString(kind == 'x' ? "x" : "X", CultureInfo.InvariantCulture));
                    break;
                }

                case 'f':
                case 'F':
                    s = Decimals(D(v), places < 0 ? 6 : places);
                    break;
                default:
                    s = Scaled(kind, D(v), places < 0 ? 6 : places);
                    break;
            }

            if (places >= 0 && "diuxXo".IndexOf(kind) >= 0) s = s[0] == '-' ? "-" + s.Substring(1).PadLeft(places, '0') : s.PadLeft(places, '0');
            return Signed(s, flags);
        }

        private static string Signed(string s, string flags) => s[0] == '-' ? s : flags.Contains("+") ? "+" + s : flags.Contains(" ") ? " " + s : s;

        /// <summary>%e and %g.</summary>
        private static string Scaled(char kind, double x, int places)
        {
            if (Endless(x)) return Text(x);
            bool shortest = kind == 'g' || kind == 'G';
            int digits = shortest ? Math.Max(1, places) - 1 : places;
            string e = x.ToString("E" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            int at = e.IndexOf('E'), ten = int.Parse(e.Substring(at + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            string s = shortest && ten >= -4 && ten <= digits ? Tidy(Decimals(x, digits - ten)) : (shortest ? Tidy(e.Substring(0, at)) : e.Substring(0, at)) + Power(ten);
            return kind == 'E' || kind == 'G' ? s.ToUpperInvariant() : s;
        }

        private static string Tidy(string s) => s.IndexOf('.') < 0 ? s : s.TrimEnd('0').TrimEnd('.');

        // ---------------------------------------------------------------- "{:.3f}".format(x)

        private static string Filled(string pattern, IReadOnlyList<object?> args, IReadOnlyDictionary<string, object?> named)
        {
            var sb = new StringBuilder();
            int next = 0;
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c != '{' && c != '}')
                {
                    sb.Append(c);
                    continue;
                }

                if (i + 1 < pattern.Length && pattern[i + 1] == c)
                {
                    sb.Append(c);
                    i++;
                    continue;
                }

                int end = c == '{' ? pattern.IndexOf('}', i) : -1;
                if (end < 0) throw Unfit("format", pattern, null);
                string field = pattern.Substring(i + 1, end - i - 1), spec = string.Empty;
                i = end;
                int colon = field.IndexOf(':');
                if (colon >= 0) (field, spec) = (field.Substring(0, colon), field.Substring(colon + 1));
                bool quoted = field.EndsWith("!r", StringComparison.Ordinal);
                if (quoted || field.EndsWith("!s", StringComparison.Ordinal)) field = field.Substring(0, field.Length - 2);
                int to = field.IndexOfAny(new[] { '.', '[' });
                string of = to < 0 ? field : field.Substring(0, to);
                object? v = of.Length == 0 ? At(args, next++, pattern) : Digits(of, 0) is { } place ? At(args, place, pattern) : named.TryGetValue(of, out var given) ? given : throw new InvalidDataException($"xacro: '{of}' anahtarı yok.");
                foreach (string part in to < 0 ? Array.Empty<string>() : field.Substring(to).Split(new[] { '.', '[', ']' }, StringSplitOptions.RemoveEmptyEntries))
                    v = Entry(v, v is List<object> || v is string ? Whole(part) ?? part : part);
                sb.Append(Formatted(quoted ? Quoted(v) : v, spec, pattern));
            }

            return sb.ToString();
        }

        private static object? At(IReadOnlyList<object?> args, int i, string pattern) => i < args.Count ? args[i] : throw Unfit("format", pattern, (long)i);

        private static int? Digits(string s, int from) => Digits(s, ref from) is { } n && from == s.Length ? n : (int?)null;

        /// <summary>A value by its format: [fill][&lt; &gt; ^ =][sign][0][width][,][.places][type].</summary>
        private static string Formatted(object? v, string spec, string pattern)
        {
            if (spec.Length == 0) return Text(v);
            int i = 0;
            char fill = '\0', align = '\0';
            if (spec.Length > 1 && "<>^=".IndexOf(spec[1]) >= 0) (fill, align, i) = (spec[0], spec[1], 2);
            else if ("<>^=".IndexOf(spec[0]) >= 0) (align, i) = (spec[0], 1);
            string flags = string.Empty;
            if (i < spec.Length && "+- ".IndexOf(spec[i]) >= 0) flags = spec[i++].ToString();
            if (i < spec.Length && spec[i] == '0')
            {
                if (fill == '\0') fill = '0';
                if (align == '\0') align = '=';
                i++;
            }

            int width = Digits(spec, ref i) ?? 0, places = -1;
            char groups = i < spec.Length && (spec[i] == ',' || spec[i] == '_') ? spec[i++] : '\0';
            if (i < spec.Length && spec[i] == '.')
            {
                i++;
                places = Digits(spec, ref i) ?? throw Unfit("format", pattern, v);
            }

            char kind = i < spec.Length ? spec[i++] : '\0';
            if (i < spec.Length || width > 1000 || places > 1000) throw Unfit("format", pattern, v);
            string s;
            bool number = Numeric(v);
            if (!number || kind == 's')
            {
                if (kind != '\0' && (kind != 's' || Numeric(v))) throw Unfit("format", pattern, v);
                s = Written('s', v, places, flags, pattern);
            }
            else if (kind == '%') s = Written('f', D(v) * 100, places, flags, pattern) + "%";
            else if (kind == '\0' || kind == 'n') s = v is double d && places < 0 ? Signed(Text(d), flags) : Written(v is double ? 'g' : 'd', v, places, flags, pattern);
            else if (kind == 'b' && Integral(v)) s = Signed((N(v) < 0 ? "-" : string.Empty) + Convert.ToString(Math.Abs(N(v)), 2), flags);
            else if ("feEgGF".IndexOf(kind) >= 0 || "dxXoc".IndexOf(kind) >= 0 && Integral(v)) s = Written(kind, v, places, flags, pattern);
            else throw Unfit("format", pattern, v);

            int sign = number && s.Length > 0 && (s[0] == '-' || s[0] == '+' || s[0] == ' ') ? 1 : 0;
            if (groups != '\0' && number)
            {
                int whole = s.IndexOfAny(new[] { '.', 'e', '%' });
                for (int at = (whole < 0 ? s.Length : whole) - 3; at > sign; at -= 3) s = s.Insert(at, groups.ToString());
            }

            int missing = width - s.Length;
            if (missing <= 0) return s;
            if (fill == '\0') fill = ' ';
            return (align == '\0' ? number ? '>' : '<' : align) switch
            {
                '<' => s + new string(fill, missing),
                '^' => new string(fill, missing / 2) + s + new string(fill, missing - missing / 2),
                '=' => s.Substring(0, sign) + new string(fill, missing) + s.Substring(sign),
                _ => new string(fill, missing) + s
            };
        }

        // ---------------------------------------------------------------- entries, methods

        private static IEnumerable<object?> Items(object? v) => v switch
        {
            List<object> l => l,
            string s => s.Select(c => (object?)c.ToString()),
            Dictionary<string, object> m => m.Keys,
            _ => throw new InvalidDataException($"xacro: '{Short(v)}' bir dizi değil.")
        };

        private static object? Entry(object? holder, object? key)
        {
            switch (holder)
            {
                case Dictionary<string, object> m:
                    return m.TryGetValue(Text(key), out var v) ? v : throw new InvalidDataException($"xacro: '{Short(key)}' anahtarı yok.");
                case List<object> l:
                    return l[Place(Index(key), l.Count)];
                case string s:
                    return s[Place(Index(key), s.Length)].ToString();
                default:
                    throw new InvalidDataException("xacro: yalnız sözlük ve liste dizinlenir.");
            }
        }

        private static int Place(long i, int count)
        {
            long at = i < 0 ? i + count : i;
            return at >= 0 && at < count ? (int)at : throw new InvalidDataException($"xacro: {i} dizinin dışında.");
        }

        private static object Slice(object? holder, object? from, object? to, object? step)
        {
            int count = holder is string s ? s.Length : holder is List<object> l ? l.Count : throw new InvalidDataException("xacro: yalnız sözlük ve liste dizinlenir.");
            long by = step == null ? 1 : Index(step);
            if (by == 0) throw Unfit("[::]", holder, step);
            long Bound(object? v, long none)
            {
                if (v == null) return none;
                long i = Index(v);
                if (i < 0) i += count;
                return by > 0 ? Math.Max(0, Math.Min(count, i)) : Math.Max(-1, Math.Min(count - 1, i));
            }

            long a = Bound(from, by > 0 ? 0 : count - 1), b = Bound(to, by > 0 ? count : -1);
            var at = new List<int>();
            for (long i = a; by > 0 ? i < b : i > b; i += by) at.Add((int)i);
            if (holder is string t) return string.Concat(at.Select(i => t[i]));
            var items = at.Select(i => ((List<object>)holder!)[i]);
            return holder is Fixed ? new Fixed(items) : items.ToList();
        }

        /// <summary>value.name: a namespace's entry, a mapping's key ("limits.upper"), or a method of a text, a list or a mapping.</summary>
        private static object? Member(object? holder, string name, bool called)
        {
            if (holder is INames names) return names.TryGet(name, out var v) ? v : throw new InvalidDataException($"xacro: '{name}' tanımlı değil.");
            if (holder is Dictionary<string, object> m && (!called || Method(m, name) == null)) return Entry(m, name);
            return (holder is string s ? Method(s, name) : holder is List<object> l ? Method(l, name) : holder is Dictionary<string, object> d ? Method(d, name) : null)
                ?? throw new InvalidDataException($"xacro: '{name}()' işlevi desteklenmiyor.");
        }

        private static string Word(IReadOnlyList<object?> a, int i) => a[i] as string ?? throw Unfit("str", a[i], null);

        private static Function? Method(string s, string name)
        {
            switch (name)
            {
                case "format": return (a, n) => Filled(s, a, n);
                case "upper": return (a, _) => s.ToUpperInvariant();
                case "lower": return (a, _) => s.ToLowerInvariant();
                case "capitalize": return (a, _) => s.Length == 0 ? s : s.Substring(0, 1).ToUpperInvariant() + s.Substring(1).ToLowerInvariant();
                case "title": return (a, _) => string.Concat(s.Select((c, i) => i > 0 && char.IsLetter(s[i - 1]) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c)));
                case "strip": return (a, _) => a.Count == 0 || a[0] == null ? s.Trim() : s.Trim(Word(a, 0).ToCharArray());
                case "lstrip": return (a, _) => a.Count == 0 || a[0] == null ? s.TrimStart() : s.TrimStart(Word(a, 0).ToCharArray());
                case "rstrip": return (a, _) => a.Count == 0 || a[0] == null ? s.TrimEnd() : s.TrimEnd(Word(a, 0).ToCharArray());
                case "startswith": return (a, _) => a[0] is Fixed any ? any.Any(x => x is string p && s.StartsWith(p, StringComparison.Ordinal)) : s.StartsWith(Word(a, 0), StringComparison.Ordinal);
                case "endswith": return (a, _) => a[0] is Fixed any ? any.Any(x => x is string p && s.EndsWith(p, StringComparison.Ordinal)) : s.EndsWith(Word(a, 0), StringComparison.Ordinal);
                case "find": return (a, _) => (long)s.IndexOf(Word(a, 0), StringComparison.Ordinal);
                case "rfind": return (a, _) => (long)s.LastIndexOf(Word(a, 0), StringComparison.Ordinal);
                case "index": return (a, _) => s.IndexOf(Word(a, 0), StringComparison.Ordinal) is var at && at >= 0 ? (long)at : throw Unfit("index", s, a[0]);
                case "count": return (a, _) => Word(a, 0).Length == 0 ? s.Length + 1L : (long)(s.Split(new[] { Word(a, 0) }, StringSplitOptions.None).Length - 1);
                case "isdigit": return (a, _) => s.Length > 0 && s.All(char.IsDigit);
                case "isalpha": return (a, _) => s.Length > 0 && s.All(char.IsLetter);
                case "isalnum": return (a, _) => s.Length > 0 && s.All(char.IsLetterOrDigit);
                case "replace": return (a, _) => Word(a, 0).Length > 0 ? s.Replace(Word(a, 0), Word(a, 1)) : throw Unfit("replace", s, a[0]);
                case "zfill": return (a, _) => Index(a[0]) > Most ? throw TooMuch(s) : (s.StartsWith("-", StringComparison.Ordinal) ? "-" + s.Substring(1).PadLeft((int)Math.Max(0, Index(a[0]) - 1), '0') : s.PadLeft((int)Math.Max(0, Index(a[0])), '0'));
                case "join": return (a, _) => string.Join(s, Items(a[0]).Select(x => x as string ?? throw Unfit("join", s, x)));
                case "split": return (a, n) =>
                {
                    object? by = a.Count > 0 ? a[0] : n.TryGetValue("sep", out var sep) ? sep : null;
                    int most = a.Count > 1 ? (int)Math.Min(Most, Index(a[1])) : n.TryGetValue("maxsplit", out var ms) ? (int)Math.Min(Most, Index(ms)) : -1;
                    if (by is string mark && mark.Length == 0) throw Unfit("split", s, by);
                    if (by != null) return (most < 0 ? s.Split(new[] { (string)by }, StringSplitOptions.None) : s.Split(new[] { (string)by }, most + 1, StringSplitOptions.None)).Cast<object?>().ToList();
                    var words = s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    return most < 0 || words.Length <= most + 1 ? words.Cast<object?>().ToList() : throw Unfit("split", s, (long)most);
                };
                default: return null;
            }
        }

        private static Function? Method(List<object> l, string name)
        {
            switch (name)
            {
                case "index": return (a, _) => l.FindIndex(x => Same(x, a[0])) is var at && at >= 0 ? (long)at : throw Unfit("index", l, a[0]);
                case "count": return (a, _) => (long)l.Count(x => Same(x, a[0]));
            }

            if (l is Unique u)
            {
                switch (name)
                {
                    case "union": return (a, _) => new Unique(u.Concat(a.SelectMany(Items)));
                    case "intersection": return (a, _) => new Unique(u.Where(x => a.All(other => Items(other).Any(y => Same(x, y)))));
                    case "difference": return (a, _) => new Unique(u.Where(x => !a.SelectMany(Items).Any(y => Same(x, y))));
                    case "issubset": return (a, _) => u.All(x => Items(a[0]).Any(y => Same(x, y)));
                    case "issuperset": return (a, _) => Items(a[0]).All(x => Within(x, u));
                    default: return null;
                }
            }

            if (l is Fixed) return null;
            Function Changed(Action<IReadOnlyList<object?>> change) => (a, _) =>
            {
                change(a);
                return l.Count <= Most ? (object?)null : throw TooMuch("[…]");
            };
            switch (name)
            {
                case "append": return Changed(a => l.Add(a[0]!));
                case "extend": return Changed(a => l.AddRange(Items(a[0]).ToList()!));
                case "insert": return Changed(a => l.Insert((int)Math.Max(0, Math.Min(l.Count, Index(a[0]) < 0 ? Index(a[0]) + l.Count : Index(a[0]))), a[1]!));
                case "remove": return Changed(a => l.RemoveAt(l.FindIndex(x => Same(x, a[0])) is var at && at >= 0 ? at : throw Unfit("remove", l, a[0])));
                case "reverse": return Changed(_ => l.Reverse());
                case "copy": return (a, _) => l.ToList();
                case "pop":
                    return (a, _) =>
                    {
                        int at = Place(a.Count > 0 ? Index(a[0]) : -1, l.Count);
                        var item = l[at];
                        l.RemoveAt(at);
                        return item;
                    };
                default: return null;
            }
        }

        private static Function? Method(Dictionary<string, object> m, string name)
        {
            switch (name)
            {
                case "get": return (a, _) => m.TryGetValue(Text(a[0]), out var v) ? v : a.Count > 1 ? a[1] : null;
                case "keys": return (a, _) => m.Keys.Cast<object?>().ToList();
                case "values": return (a, _) => m.Values.Cast<object?>().ToList();
                case "items": return (a, _) => m.Select(kv => (object?)new Fixed(new object?[] { kv.Key, kv.Value })).ToList();
                case "copy": return (a, _) => new Dictionary<string, object>(m, StringComparer.Ordinal);
                case "update":
                    return (a, n) =>
                    {
                        foreach (var kv in (a.Count > 0 ? (Dictionary<string, object>)Mapping(a[0]) : new Dictionary<string, object>()).Concat(n!)) m[kv.Key] = kv.Value!;
                        return null;
                    };
                default: return null;
            }
        }

        private static object Mapping(object? v)
        {
            var made = new Dictionary<string, object>(StringComparer.Ordinal);
            if (v is Dictionary<string, object> m) foreach (var kv in m) made[kv.Key] = kv.Value;
            else
            {
                foreach (var pair in Items(v))
                    made[pair is List<object> p && p.Count == 2 ? Text(p[0]) : throw Unfit("dict", v, pair)] = ((List<object>)pair)[1];
            }

            return made;
        }

        // ---------------------------------------------------------------- names every expression knows

        /// <summary>The functions and constants xacro gives its expressions, with <c>math</c> and <c>python</c> as namespaces.</summary>
        public static readonly Names Known = Everything();

        private static bool Endless(double d) => double.IsNaN(d) || double.IsInfinity(d);

        private static double Truncated(double d) => Endless(d) ? throw new InvalidDataException($"xacro: '{Text(d)}' bir tam sayı değil.") : Math.Truncate(d);

        private static object Whole(double d)
        {
            d = Truncated(d);
            return Math.Abs(d) < 9.2e18 ? (long)d : (object)d;
        }

        private static Names Everything()
        {
            var math = new Names();
            var python = new Names();
            var all = new Names();

            void Real(string name, Func<double, double> f) => math.Own[name] = (Function)((a, _) =>
            {
                double x = D(One(name, a)), v = f(x);
                return Endless(v) && !Endless(x) ? throw Uncountable(name, a) : v;
            });
            void Pair(string name, Func<double, double, double> f) => math.Own[name] = (Function)((a, _) =>
            {
                if (a.Count != 2) throw Uncountable(name, a);
                double x = D(a[0]), y = D(a[1]), v = f(x, y);
                return Endless(v) && !Endless(x) && !Endless(y) ? throw Uncountable(name, a) : v;
            });
            Real("sin", Math.Sin);
            Real("cos", Math.Cos);
            Real("tan", Math.Tan);
            Real("asin", Math.Asin);
            Real("acos", Math.Acos);
            Real("atan", Math.Atan);
            Real("sinh", Math.Sinh);
            Real("cosh", Math.Cosh);
            Real("tanh", Math.Tanh);
            Real("asinh", Math.Asinh);
            Real("acosh", Math.Acosh);
            Real("atanh", Math.Atanh);
            Real("sqrt", Math.Sqrt);
            Real("cbrt", Math.Cbrt);
            Real("exp", Math.Exp);
            Real("exp2", x => Math.Pow(2, x));
            Real("expm1", x => Math.Abs(x) < 1e-5 ? x + x * x / 2 + x * x * x / 6 : Math.Exp(x) - 1);
            Real("log1p", x => Math.Abs(x) < 1e-5 ? x - x * x / 2 + x * x * x / 3 : Math.Log(1 + x));
            Real("log2", x => x > 0 && Math.Log(x, 2) is var l && Math.Pow(2, Math.Round(l)) == x ? Math.Round(l) : Math.Log(x, 2));
            Real("log10", Math.Log10);
            Real("fabs", Math.Abs);
            Real("radians", x => x * (Math.PI / 180));
            Real("degrees", x => x * (180 / Math.PI));
            Pair("atan2", Math.Atan2);
            Pair("pow", Math.Pow);
            Pair("fmod", (x, y) => x % y);
            Pair("copysign", (x, y) => y < 0 || y == 0 && double.IsNegativeInfinity(1 / y) ? -Math.Abs(x) : Math.Abs(x));
            Pair("remainder", Math.IEEERemainder);
            math.Own["hypot"] = (Function)((a, _) => Math.Sqrt(a.Sum(x => D(x) * D(x))));
            math.Own["log"] = (Function)((a, _) =>
                a.Count > 0 && D(a[0]) > 0 && (a.Count == 1 || D(a[1]) > 0 && D(a[1]) != 1) ? a.Count == 1 ? Math.Log(D(a[0])) : Math.Log(D(a[0])) / Math.Log(D(a[1])) : throw Uncountable("log", a));
            math.Own["floor"] = (Function)((a, _) => Integral(One("floor", a)) ? N(a[0]) : Whole(Math.Floor(D(a[0]))));
            math.Own["ceil"] = (Function)((a, _) => Integral(One("ceil", a)) ? N(a[0]) : Whole(Math.Ceiling(D(a[0]))));
            math.Own["trunc"] = (Function)((a, _) => Integral(One("trunc", a)) ? N(a[0]) : Whole(D(a[0])));
            math.Own["isnan"] = (Function)((a, _) => double.IsNaN(D(One("isnan", a))));
            math.Own["isinf"] = (Function)((a, _) => double.IsInfinity(D(One("isinf", a))));
            math.Own["isfinite"] = (Function)((a, _) => !Endless(D(One("isfinite", a))));
            math.Own["isclose"] = (Function)((a, n) =>
            {
                if (a.Count != 2) throw Uncountable("isclose", a);
                double x = D(a[0]), y = D(a[1]), part = n.TryGetValue("rel_tol", out var r) ? D(r) : 1e-9, least = n.TryGetValue("abs_tol", out var t) ? D(t) : 0;
                return x == y || Math.Abs(x - y) <= Math.Max(part * Math.Max(Math.Abs(x), Math.Abs(y)), least);
            });
            math.Own["factorial"] = (Function)((a, _) =>
            {
                long n = Index(One("factorial", a));
                if (n < 0 || n > 170) throw Uncountable("factorial", a);
                object v = 1L;
                for (long i = 2; i <= n; i++) v = Operate("*", v, i);
                return v;
            });
            math.Own["gcd"] = (Function)((a, _) => a.Select(Index).Aggregate(0L, (x, y) =>
            {
                while (y != 0) (x, y) = (y, x % y);
                return Math.Abs(x);
            }));
            math.Own["fsum"] = (Function)((a, _) => Items(One("fsum", a)).Sum(D));
            math.Own["prod"] = (Function)((a, _) => Items(One("prod", a)).Aggregate((object)1L, (x, y) => Operate("*", x, y)));
            math.Own["pi"] = Math.PI;
            math.Own["tau"] = 2 * Math.PI;
            math.Own["e"] = Math.E;
            math.Own["inf"] = double.PositiveInfinity;
            math.Own["nan"] = double.NaN;

            void Any(string name, Function f) => python.Own[name] = f;
            Any("abs", (a, _) => Integral(One("abs", a)) ? N(a[0]) >= 0 ? N(a[0]) : Operate("-", 0L, a[0]) : Math.Abs(D(a[0])));
            Any("round", (a, n) =>
            {
                object? places = a.Count > 1 ? a[1] : n.TryGetValue("ndigits", out var d) ? d : null;
                if (a.Count == 0) throw Uncountable("round", a);
                if (places == null) return Integral(a[0]) ? N(a[0]) : Whole(Math.Round(D(a[0]), MidpointRounding.ToEven));
                long at = Index(places);
                if (at >= 0 && Integral(a[0])) return N(a[0]);
                if (at >= 0) return at > 300 || Endless(D(a[0])) ? D(a[0]) : double.Parse(Decimals(D(a[0]), (int)at), NumberStyles.Float, CultureInfo.InvariantCulture);
                double unit = Math.Pow(10, -at), v = Math.Round(D(a[0]) / unit, MidpointRounding.ToEven) * unit;
                return Integral(a[0]) ? Whole(v) : v;
            });
            Any("len", (a, _) => One("len", a) is string s ? s.Length : (long)Items(a[0]).Count());
            Any("str", (a, _) => a.Count == 0 ? string.Empty : Text(a[0]));
            Any("repr", (a, _) => Quoted(One("repr", a)));
            Any("bool", (a, _) => a.Count > 0 && Truthy(a[0]));
            Any("float", (a, _) => a.Count == 0 ? 0.0 : a[0] is string s ? PythonExpression.Real(s) ?? throw new InvalidDataException($"xacro: '{Short(s)}' bir sayı değil.") : D(a[0]));
            Any("int", (a, _) => a.Count == 0 ? 0L : a[0] is string s ? Whole(s, a.Count > 1 ? (int)Math.Max(2, Math.Min(36, Index(a[1]))) : 10) ?? throw new InvalidDataException($"xacro: '{Short(s)}' bir tam sayı değil.")
                : Integral(a[0]) ? N(a[0]) : Whole(D(a[0])));
            Any("list", (a, _) => a.Count == 0 ? new List<object?>() : Items(a[0]).ToList());
            Any("tuple", (a, _) => new Fixed(a.Count == 0 ? Array.Empty<object?>() : Items(a[0])));
            Any("set", (a, _) => new Unique(a.Count == 0 ? Array.Empty<object?>() : Items(a[0])));
            python.Own["frozenset"] = python.Own["set"];
            Any("dict", (a, n) =>
            {
                var made = (Dictionary<string, object>)Mapping(a.Count > 0 ? a[0] : new List<object?>());
                foreach (var kv in n) made[kv.Key] = kv.Value!;
                return made;
            });
            Any("range", (a, _) =>
            {
                if (a.Count < 1 || a.Count > 3) throw Uncountable("range", a);
                long from = a.Count > 1 ? Index(a[0]) : 0, to = Index(a[a.Count > 1 ? 1 : 0]), by = a.Count > 2 ? Index(a[2]) : 1;
                if (by == 0) throw Uncountable("range", a);
                if (((double)to - from) / by > Most) throw TooMuch("range(" + string.Join(", ", a.Select(Text)) + ")");
                var made = new List<object?>();
                for (long i = from; by > 0 ? i < to : i > to; i += by) made.Add(i);
                return made;
            });
            Any("sum", (a, _) => Items(a.Count > 0 ? a[0] : null).Aggregate(a.Count > 1 ? a[1]! : 0L, (x, y) => Operate("+", x, y)));
            Any("any", (a, _) => Items(One("any", a)).Any(Truthy));
            Any("all", (a, _) => Items(One("all", a)).All(Truthy));
            Any("min", (a, n) => Best("min", a, n, -1));
            Any("max", (a, n) => Best("max", a, n, 1));
            Any("sorted", (a, n) =>
            {
                var key = n.TryGetValue("key", out var k) ? k as Function : null;
                var keyed = Items(a.Count > 0 ? a[0] : null).Select(x => (Value: x, Key: key != null ? key(new[] { x }, NoNames) : x)).ToList();
                var order = Comparer<object?>.Create((x, y) => Order(x, y) ?? 0);
                bool down = n.TryGetValue("reverse", out var r) && Truthy(r);
                try
                {
                    return (down ? keyed.OrderByDescending(x => x.Key, order) : keyed.OrderBy(x => x.Key, order)).Select(x => x.Value).ToList();
                }
                catch (InvalidOperationException ex) when (ex.InnerException is InvalidDataException why)
                {
                    throw new InvalidDataException(why.Message);   // (sorting wraps what its comparison refused)
                }
            });
            Any("reversed", (a, _) => Items(One("reversed", a)).Reverse().ToList());
            Any("enumerate", (a, n) => Items(a.Count > 0 ? a[0] : null).Select((x, i) => (object?)new Fixed(new[] { i + (a.Count > 1 ? Index(a[1]) : n.TryGetValue("start", out var s) ? Index(s) : 0L), x })).ToList());
            Any("zip", (a, _) =>
            {
                var lists = a.Select(x => Items(x).ToList()).ToList();
                return Enumerable.Range(0, lists.Count == 0 ? 0 : lists.Min(l => l.Count)).Select(i => (object?)new Fixed(lists.Select(l => l[i]))).ToList();
            });
            Any("map", (a, _) => a.Count == 2 && a[0] is Function f ? Items(a[1]).Select(x => f(new[] { x }, NoNames)).ToList() : throw Uncountable("map", a));
            Any("filter", (a, _) => a.Count == 2 && (a[0] == null || a[0] is Function) ? Items(a[1]).Where(x => Truthy(a[0] is Function f ? f(new[] { x }, NoNames) : x)).ToList() : throw Uncountable("filter", a));
            Any("divmod", (a, _) => a.Count == 2 ? new Fixed(new object?[] { Operate("//", a[0], a[1]), Operate("%", a[0], a[1]) }) : throw Uncountable("divmod", a));
            Any("isinstance", (a, _) =>
            {
                if (a.Count != 2) throw Uncountable("isinstance", a);
                string kind = a[0] switch { null => "None", bool => "bool", long => "int", double => "float", string => "str", Fixed => "tuple", Unique => "set", List<object> => "list", _ => "dict" };
                return (a[1] is Fixed several ? several : new Fixed(new[] { a[1] })).Any(t => t is Function g && (ReferenceEquals(g, python.Own[kind == "None" ? "len" : kind]) || kind == "bool" && ReferenceEquals(g, python.Own["int"])));
            });
            python.Own["True"] = true;
            python.Own["False"] = false;

            foreach (var kv in python.Own) all.Own[kv.Key] = kv.Value;
            foreach (var kv in math.Own) all.Own[kv.Key] = kv.Value;
            all.Own["math"] = math;
            all.Own["python"] = python;
            all.Own["true"] = true;   // (xacro knows only the capitals; files written for others have these)
            all.Own["false"] = false;
            return all;
        }

        private static object? One(string name, IReadOnlyList<object?> a) => a.Count == 1 ? a[0] : throw Uncountable(name, a);

        private static InvalidDataException Uncountable(string name, IReadOnlyList<object?> a) =>
            new InvalidDataException($"xacro: {name}({string.Join(", ", a.Select(Short))}) hesaplanamaz.");

        private static object? Best(string name, IReadOnlyList<object?> a, IReadOnlyDictionary<string, object?> n, int sign)
        {
            var key = n.TryGetValue("key", out var k) ? k as Function : null;
            var items = (a.Count == 1 ? Items(a[0]) : a).ToList();
            if (items.Count == 0) return n.TryGetValue("default", out var none) ? none : throw Uncountable(name, a);
            object? best = items[0], held = key != null ? key(new[] { best }, NoNames) : best;
            foreach (var x in items.Skip(1))
            {
                var now = key != null ? key(new[] { x }, NoNames) : x;
                if (Order(now, held) * sign > 0) (best, held) = (x, now);
            }

            return best;
        }

        // ---------------------------------------------------------------- reading an expression

        /// <summary>The names an expression sees: those of its comprehensions and lambdas, then the ones it is given.</summary>
        private sealed class Frame
        {
            private readonly Frame? _up;
            private readonly INames _names;
            private readonly int[] _left;

            public Frame(INames names)
            {
                _names = names;
                _left = new[] { 5 * Most };
            }

            public Frame(Frame up)
            {
                _up = up;
                _names = up._names;
                _left = up._left;
            }

            public readonly Dictionary<string, object?> Own = new Dictionary<string, object?>(StringComparer.Ordinal);

            public object? Get(string name)
            {
                for (var f = this; f != null; f = f._up)
                    if (f.Own.TryGetValue(name, out var v)) return v;
                return _names.TryGet(name, out var given) || Known.TryGet(name, out given) ? given : throw new InvalidDataException($"xacro: '{name}' tanımlı değil.");
            }

            /// <summary>One turn of a loop; an expression that never ends is refused.</summary>
            public void Turn(string text)
            {
                if (--_left[0] < 0) throw TooMuch(text);
            }
        }

        private delegate object? Code(Frame f);

        private sealed class Reader
        {
            private static readonly string[] Marks = { "**", "//", "<<", ">>", "<=", ">=", "==", "!=" };
            private static readonly HashSet<string> Words = new HashSet<string>(StringComparer.Ordinal) { "and", "or", "not", "if", "else", "for", "in", "is", "lambda", "None" };

            private readonly string _s;
            private readonly List<(char Kind, string Text, object? Value)> _tokens = new List<(char, string, object?)>();   // n(umber), t(ext), w(ord), a (name), m(ark), e(nd)
            private int _i;

            public Reader(string s)
            {
                _s = s;
                Split();
            }

            private InvalidDataException Unexpected() => _tokens[_i].Kind == 'e'
                ? new InvalidDataException($"xacro: ifade eksik: {_s}")
                : new InvalidDataException($"xacro: beklenmeyen '{_tokens[_i].Text}': {_s}");

            private void Split()
            {
                int i = 0;
                while (true)
                {
                    while (i < _s.Length && char.IsWhiteSpace(_s[i])) i++;
                    if (i >= _s.Length) break;
                    char c = _s[i];
                    int from = i;
                    if (c >= '0' && c <= '9' || c == '.' && i + 1 < _s.Length && _s[i + 1] >= '0' && _s[i + 1] <= '9')
                    {
                        i = NumberEnd(i);
                        string word = _s.Substring(from, i - from);
                        object? n = word.Length > 1 && word[0] == '0' && char.IsLetter(word[1]) && (word[1] | 32) != 'e'
                            ? PythonExpression.Whole(word, (word[1] | 32) == 'x' ? 16 : (word[1] | 32) == 'o' ? 8 : 2)
                            : PythonExpression.Whole(word) ?? Real(word);
                        _tokens.Add(('n', word, n ?? throw new InvalidDataException($"xacro: '{word}' bir sayı değil.")));
                    }
                    else if (char.IsLetter(c) || c == '_')
                    {
                        while (i < _s.Length && (char.IsLetterOrDigit(_s[i]) || _s[i] == '_')) i++;
                        string word = _s.Substring(from, i - from);
                        if (i < _s.Length && (_s[i] == '\'' || _s[i] == '"') && word.ToLowerInvariant() is "r" or "u") _tokens.Add(('t', word, Quoted(ref i, (word[0] | 32) == 'r')));
                        else _tokens.Add((Words.Contains(word) ? 'w' : 'a', word, null));
                    }
                    else if (c == '\'' || c == '"')
                    {
                        string t = Quoted(ref i, false);
                        _tokens.Add(('t', _s.Substring(from, i - from), t));
                    }
                    else
                    {
                        string mark = i + 1 < _s.Length && Array.IndexOf(Marks, _s.Substring(i, 2)) >= 0 ? _s.Substring(i, 2) : c.ToString();
                        i += mark.Length;
                        _tokens.Add(('m', mark, null));
                    }
                }

                _tokens.Add(('e', string.Empty, null));
            }

            private int NumberEnd(int i)
            {
                int from = i;
                bool radix = _s[i] == '0' && i + 1 < _s.Length && "xXoObB".IndexOf(_s[i + 1]) >= 0;
                for (; i < _s.Length; i++)
                {
                    char c = _s[i];
                    if (char.IsLetterOrDigit(c) || c == '_' || c == '.' && !radix) continue;
                    if ((c == '-' || c == '+') && !radix && i > from && (_s[i - 1] | 32) == 'e') continue;
                    break;
                }

                return i;
            }

            private string Quoted(ref int i, bool raw)
            {
                int from = i;
                char q = _s[i];
                bool three = i + 2 < _s.Length && _s[i + 1] == q && _s[i + 2] == q;
                i += three ? 3 : 1;
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= _s.Length) throw new InvalidDataException($"xacro: kapanmayan dize: {_s.Substring(from)}");
                    char c = _s[i];
                    if (c == q && (!three || i + 2 < _s.Length && _s[i + 1] == q && _s[i + 2] == q))
                    {
                        i += three ? 3 : 1;
                        return sb.ToString();
                    }

                    i++;
                    if (c != '\\' || i >= _s.Length)
                    {
                        sb.Append(c);
                        continue;
                    }

                    char n = _s[i++];
                    int at = "ntr0\\'\"\n".IndexOf(n);
                    if (raw || at < 0) sb.Append('\\').Append(n);
                    else if (n != '\n') sb.Append("\n\t\r\0\\'\""[at]);
                }
            }

            private bool Is(string mark) => _tokens[_i].Text == mark && (_tokens[_i].Kind == 'm' || _tokens[_i].Kind == 'w');

            private bool Take(string mark)
            {
                if (!Is(mark)) return false;
                _i++;
                return true;
            }

            private void Expect(string mark)
            {
                if (Take(mark)) return;
                if (mark == ")" && _tokens[_i].Kind == 'e') throw new InvalidDataException($"xacro: ')' eksik: {_s}");
                throw Unexpected();
            }

            public Code Whole()
            {
                var v = Several();
                return _tokens[_i].Kind == 'e' ? v : throw Unexpected();
            }

            /// <summary>One value, or a tuple without its brackets.</summary>
            private Code Several()
            {
                var first = Value();
                if (!Is(",")) return first;
                var all = new List<Code> { first };
                while (Take(","))
                    if (_tokens[_i].Kind != 'e' && !Is("]") && !Is(")")) all.Add(Value());
                return f => new Fixed(all.Select(c => c(f)));
            }

            private Code Value()
            {
                RuntimeHelpers.EnsureSufficientExecutionStack();
                if (Take("lambda"))
                {
                    var names = new List<string>();
                    if (!Is(":"))
                        do names.Add(Name());
                        while (Take(","));
                    Expect(":");
                    var body = Value();
                    return f => (Function)((a, _) =>
                    {
                        RuntimeHelpers.EnsureSufficientExecutionStack();
                        f.Turn(_s);
                        if (a.Count != names.Count) throw Uncountable("lambda", a);
                        var own = new Frame(f);
                        for (int i = 0; i < a.Count; i++) own.Own[names[i]] = a[i];
                        return body(own);
                    });
                }

                var yes = Or();
                if (!Take("if")) return yes;
                var when = Or();
                Expect("else");
                var no = Value();
                return f => Truthy(when(f)) ? yes(f) : no(f);
            }

            private string Name() => _tokens[_i].Kind == 'a' ? _tokens[_i++].Text : throw Unexpected();

            private Code Or()
            {
                var a = And();
                while (Take("or"))
                {
                    var l = a;
                    var r = And();
                    a = f => l(f) is var v && Truthy(v) ? v : r(f);
                }

                return a;
            }

            private Code And()
            {
                var a = Not();
                while (Take("and"))
                {
                    var l = a;
                    var r = Not();
                    a = f => l(f) is var v && Truthy(v) ? r(f) : v;
                }

                return a;
            }

            private Code Not()
            {
                RuntimeHelpers.EnsureSufficientExecutionStack();
                if (!Take("not")) return Compared();
                var a = Not();
                return f => !Truthy(a(f));
            }

            private Code Compared()
            {
                var first = Bits();
                List<(string Op, Code Right)>? rest = null;
                while (true)
                {
                    string? op = null;
                    if (_tokens[_i].Kind == 'm' && _tokens[_i].Text is "<" or ">" or "<=" or ">=" or "==" or "!=") op = _tokens[_i++].Text;
                    else if (Take("in")) op = "in";
                    else if (Take("is")) op = Take("not") ? "is not" : "is";
                    else if (Take("not"))
                    {
                        Expect("in");
                        op = "not in";
                    }

                    if (op == null) break;
                    (rest ??= new List<(string, Code)>()).Add((op, Bits()));
                }

                if (rest == null) return first;
                return f =>
                {
                    var left = first(f);
                    foreach (var (op, right) in rest)
                    {
                        var v = right(f);
                        if (!Holds(op, left, v)) return false;   // a < b < c: each against the one before it
                        left = v;
                    }

                    return true;
                };
            }

            private Code Chain(Func<Code> part, params string[] ops)
            {
                var a = part();
                while (_tokens[_i].Kind == 'm' && Array.IndexOf(ops, _tokens[_i].Text) >= 0)
                {
                    string op = _tokens[_i++].Text;
                    var l = a;
                    var r = part();
                    a = f =>
                    {
                        RuntimeHelpers.EnsureSufficientExecutionStack();
                        return Operate(op, l(f), r(f));
                    };
                }

                return a;
            }

            private Code Bits() => Chain(() => Chain(() => Chain(() => Chain(() => Chain(() => Chain(Signed, "*", "/", "//", "%"), "+", "-"), "<<", ">>"), "&"), "^"), "|");

            private Code Signed()
            {
                RuntimeHelpers.EnsureSufficientExecutionStack();
                if (Take("-"))
                {
                    var a = Signed();
                    return f => a(f) is var v && v is double d ? -d : Operate("*", -1L, Numeric(v) ? v : throw new InvalidDataException($"xacro: '{Short(v)}' bir sayı değil."));
                }

                if (Take("+"))
                {
                    var a = Signed();
                    return f => a(f) is var v && v is double d ? d : (object)Index(v);
                }

                if (Take("~"))
                {
                    var a = Signed();
                    return f => ~Index(a(f));
                }

                var b = After();
                if (!Take("**")) return b;
                var p = Signed();   // -2**2 is -(2**2); 2**-1 and 2**3**2 go to the right
                return f => Operate("**", b(f), p(f));
            }

            /// <summary>A value and what follows it: calls, entries, members.</summary>
            private Code After()
            {
                var v = Atom();
                while (true)
                {
                    var of = v;
                    if (Take("."))
                    {
                        string name = Name();
                        bool called = Is("(");
                        v = f => Member(of(f), name, called);
                    }
                    else if (Take("("))
                    {
                        v = Call(of, _i > 1 && _tokens[_i - 2].Kind == 'a' ? _tokens[_i - 2].Text : "()");
                    }
                    else if (Take("["))
                    {
                        v = Entry(of);
                    }
                    else
                    {
                        return v;
                    }
                }
            }

            private Code Call(Code of, string name)
            {
                var args = new List<Code>();
                var named = new List<(string Name, Code Value)>();
                while (!Take(")"))
                {
                    if (_tokens[_i].Kind == 'a' && _tokens[_i + 1].Kind == 'm' && _tokens[_i + 1].Text == "=")
                    {
                        string key = Name();
                        _i++;
                        named.Add((key, Value()));
                    }
                    else
                    {
                        var v = Value();
                        args.Add(Is("for") ? Listed(v) : v);
                    }

                    if (!Take(",") && !Is(")")) Expect(")");
                }

                return f =>
                {
                    RuntimeHelpers.EnsureSufficientExecutionStack();
                    if (!(of(f) is Function g)) throw new InvalidDataException($"xacro: '{name}()' işlevi desteklenmiyor.");
                    var given = args.Select(a => a(f)).ToList();
                    var keys = named.Count == 0 ? NoNames : named.ToDictionary(n => n.Name, n => n.Value(f), StringComparer.Ordinal);
                    try
                    {
                        return g(given, keys);
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                        throw Uncountable(name, given);   // (an argument it needs was not given)
                    }
                };
            }

            private Code Entry(Code of)
            {
                Code? from = null;
                if (!Is(":")) from = Several();
                if (Take("]"))
                {
                    var key = from!;
                    return f => PythonExpression.Entry(of(f), key(f));
                }

                Expect(":");
                Code? to = !Is(":") && !Is("]") ? Value() : null, step = null;
                if (Take(":") && !Is("]")) step = Value();
                Expect("]");
                return f => Slice(of(f), from?.Invoke(f), to?.Invoke(f), step?.Invoke(f));
            }

            private Code Atom()
            {
                var t = _tokens[_i];
                if (t.Kind == 'n')
                {
                    _i++;
                    return _ => t.Value;
                }

                if (t.Kind == 't')
                {
                    var sb = new StringBuilder();
                    for (; _tokens[_i].Kind == 't'; _i++) sb.Append((string)_tokens[_i].Value!);
                    string text = sb.ToString();
                    return _ => text;
                }

                if (t.Kind == 'a')
                {
                    _i++;
                    return f => f.Get(t.Text);
                }

                if (Take("None")) return _ => null;
                if (Take("("))
                {
                    if (Take(")")) return _ => new Fixed(Array.Empty<object?>());
                    var v = Several();
                    if (Is("for")) v = Listed(v);
                    Expect(")");
                    return v;
                }

                if (Take("["))
                {
                    if (Take("]")) return _ => new List<object?>();
                    var first = Value();
                    if (Is("for"))
                    {
                        var made = Listed(first);
                        Expect("]");
                        return made;
                    }

                    var all = new List<Code> { first };
                    while (Take(","))
                        if (!Is("]")) all.Add(Value());
                    Expect("]");
                    return f => all.Select(c => c(f)).ToList();
                }

                throw Unexpected();
            }

            /// <summary>x*2 <c>for x in items if x</c>, one after another.</summary>
            private Code Listed(Code item)
            {
                var loops = new List<(List<string> Names, Code Items, List<Code> When)>();
                while (Take("for"))
                {
                    var names = new List<string>();
                    bool open = Take("(");
                    do names.Add(Name());
                    while (Take(","));
                    if (open) Expect(")");
                    Expect("in");
                    var items = Or();
                    var when = new List<Code>();
                    while (Take("if")) when.Add(Or());
                    loops.Add((names, items, when));
                }

                return f =>
                {
                    var made = new List<object?>();
                    Loop(f, 0);
                    return made;

                    void Loop(Frame at, int depth)
                    {
                        if (depth == loops.Count)
                        {
                            made.Add(item(at));
                            if (made.Count > Most) throw TooMuch(_s);
                            return;
                        }

                        var (names, items, when) = loops[depth];
                        foreach (var x in Items(items(at)).ToList())
                        {
                            at.Turn(_s);
                            var own = new Frame(at);
                            if (names.Count == 1) own.Own[names[0]] = x;
                            else
                            {
                                var parts = Items(x).ToList();
                                if (parts.Count != names.Count) throw Unfit("for", x, (long)names.Count);
                                for (int i = 0; i < parts.Count; i++) own.Own[names[i]] = parts[i];
                            }

                            if (when.All(c => Truthy(c(own)))) Loop(own, depth + 1);
                        }
                    }
                };
            }
        }
    }
}
