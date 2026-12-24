using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>
    /// [st-tur] The numbers of Structured Text: each expression knows the register it is worked out in, as a PLC's code does.
    /// Whole numbers meet in 32 bits (in 64 when one of them has 64; unsigned when the wider one is), a REAL is kept in single
    /// precision and an LREAL in double. A literal takes the type of what it stands beside.
    /// </summary>
    public sealed partial class StProgram
    {
        /// <summary>An expression's register, the narrower first and the unsigned after the signed of its width.</summary>
        private enum Num : byte
        {
            /// <summary>A literal, a time, a truth value or a text: no register of its own.</summary>
            None,
            I8,
            U8,
            I16,
            U16,
            I32,
            U32,
            I64,
            U64,
            R32,
            R64,

            /// <summary>A number whose type only its source knows (an OPC UA node's): worked out as it is, whole or not.</summary>
            Any
        }

        private static Num NumOf(string type) => type switch
        {
            "SINT" => Num.I8,
            "USINT" or "BYTE" => Num.U8,
            "INT" => Num.I16,
            "UINT" or "WORD" => Num.U16,
            "DINT" => Num.I32,
            "UDINT" or "DWORD" => Num.U32,
            "LINT" => Num.I64,
            "ULINT" or "LWORD" => Num.U64,
            "REAL" => Num.R32,
            "LREAL" => Num.R64,
            _ => Num.None
        };

        /// <summary>[fbd-tur] The type that keeps an expression's value as it is.</summary>
        private static string TypeNameOf(Expr e) => e.Type switch
        {
            StType.Bool => "BOOL",
            StType.Time => "TIME",
            StType.String => "STRING",
            _ => e.Num switch
            {
                Num.I8 => "SINT",
                Num.U8 => "USINT",
                Num.I16 => "INT",
                Num.U16 => "UINT",
                Num.I32 => "DINT",
                Num.U32 => "UDINT",
                Num.I64 => "LINT",
                Num.U64 => "ULINT",
                Num.R32 => "REAL",
                Num.None when e.Type == StType.Int => "LINT",
                _ => "LREAL"
            }
        };

        /// <summary>[fbd-tur] A variable's type as declared (BOOL, INT …), or null when there is none of that name.</summary>
        internal string? TypeNameOf(string variable) => _vars.TryGetValue(variable.ToUpperInvariant(), out var v) ? v.TypeName : null;

        /// <summary>
        /// [fbd-tur] What reading <paramref name="expression"/> (Speed, Points[2], T1.Q, %MW4) gives after these declarations; null
        /// when it cannot be read there.
        /// </summary>
        internal static string? TypeOf(string declarations, string expression)
        {
            const string asked = "_TYPE_ASKED";
            return Compile(declarations + "\n" + asked + " := " + expression + ";", new[] { asked }, out _)?.TypeNameOf(asked);
        }

        private static bool IsWhole(Num n) => n >= Num.I8 && n <= Num.U64;

        private static int BitsOf(Num n) => n switch { Num.I8 or Num.U8 => 8, Num.I16 or Num.U16 => 16, Num.I32 or Num.U32 => 32, _ => 64 };

        /// <summary>A whole number as its register keeps it: its low bits.</summary>
        private static double Fit(Num n, long x) => unchecked(n switch
        {
            Num.I8 => (sbyte)x,
            Num.U8 => (byte)x,
            Num.I16 => (short)x,
            Num.U16 => (ushort)x,
            Num.I32 => (int)x,
            Num.U32 => (uint)x,
            Num.U64 => (double)(ulong)x,
            _ => x
        });

        /// <summary>A value's whole part as 64 bits; the upper half of an unsigned 64-bit number comes as its own bits.</summary>
        private static long Whole(double v) => unchecked(v >= 9223372036854775808.0 ? (long)(ulong)v : (long)v);

        /// <summary>A value rounded to its register: a REAL's to single precision.</summary>
        private static double Round(Num n, double v) => n == Num.R32 ? (double)(float)v : v;

        /// <summary>The register two operands are worked out in; <see cref="Num.None"/> when neither has one.</summary>
        private static Num Meet(Expr a, Expr b)
        {
            if (a.Num == Num.Any || b.Num == Num.Any) return Num.Any;
            if (a.Type == StType.Time || b.Type == StType.Time) return Num.None;
            if (a.Type == StType.Real || b.Type == StType.Real)
            {
                Num x = a.Type == StType.Real ? a.Num : Num.None, y = b.Type == StType.Real ? b.Num : Num.None;
                return x > y ? x : y;
            }

            var n = a.Num > b.Num ? a.Num : b.Num;
            return n != Num.None && n < Num.I32 ? Num.I32 : n;
        }

        /// <summary>The width an operand of AND, OR, XOR, MAX … brings: its type's; a literal's the least that holds it.</summary>
        private static Num Width(Expr e) =>
            e.Num != Num.None || !(e is Const k) || k.Type != StType.Int || k.Value < 0 ? e.Num : k.Value <= 255 ? Num.U8 : k.Value <= 65535 ? Num.U16 : Num.U32;

        /// <summary>The wider of the operands' own registers; none when all of them are literals.</summary>
        private static Num Widest(IEnumerable<Expr> all)
        {
            var list = all as IReadOnlyCollection<Expr> ?? all.ToList();
            if (list.Any(e => e.Num == Num.Any)) return Num.Any;
            if (list.Any(e => e.Type == StType.Real)) return list.Where(e => e.Type == StType.Real).Max(e => e.Num);
            return list.All(e => e.Num == Num.None) ? Num.None : list.Max(Width);
        }

        /// <summary>
        /// The register that holds whichever of the values is chosen (MAX, SEL …): the widest of theirs, and 32 bits when a signed
        /// one stands beside an unsigned one that is no narrower (an INT's −5 beside a WORD).
        /// </summary>
        private static Num Choice(IReadOnlyCollection<Expr> all)
        {
            var widest = Widest(all);
            if (!IsWhole(widest) || widest >= Num.I32) return widest;
            bool Signed(Expr e) => e.Num is Num.I8 or Num.I16 || (e.Num == Num.None && !(e is Const { Value: >= 0 }));
            int unsigned = all.Where(e => !Signed(e)).Select(e => BitsOf(Width(e))).DefaultIfEmpty(0).Max();
            return unsigned > 0 && all.Any(e => Signed(e) && (e.Num == Num.None || BitsOf(e.Num) <= unsigned)) ? Num.I32 : widest;
        }

        /// <summary>The register of a literal that names no type: none while 32 bits hold it.</summary>
        private static Num NumOfLiteral(StType type, double v) =>
            type != StType.Int || (v >= int.MinValue && v <= int.MaxValue) ? Num.None : v > 0 && v <= uint.MaxValue ? Num.U32 : Num.I64;

        /// <summary>A quotient or a remainder in a register; the lowest number divided by −1 wraps, as the register does.</summary>
        private static double Divide(Num n, double a, double b, bool remainder)
        {
            long x = Whole(Fit(n, Whole(a))), y = Whole(Fit(n, Whole(b)));
            if (n == Num.U64) return Fit(n, unchecked((long)(remainder ? (ulong)x % (ulong)y : (ulong)x / (ulong)y)));
            if (y == -1) return remainder ? 0 : Fit(n, unchecked(-x));
            return Fit(n, remainder ? x % y : x / y);
        }

        /// <summary>SHL, SHR, ROL, ROR in a register's own width; SHR of a signed number brings its sign in.</summary>
        private static double Shift(string name, Num n, double value, double by)
        {
            int bits = BitsOf(n);
            bool signed = n is Num.I8 or Num.I16 or Num.I32 or Num.I64;
            ulong mask = bits == 64 ? ulong.MaxValue : (1UL << bits) - 1;
            long v = Whole(Fit(n, Whole(value)));
            ulong u = unchecked((ulong)v) & mask;
            if (!(by >= 1)) return Fit(n, v);
            if (name is "SHL" or "SHR")
            {
                if (by >= bits) return name == "SHR" && signed && v < 0 ? -1 : 0;
                int k = (int)by;
                return Fit(n, name == "SHL" ? unchecked((long)(u << k)) : signed ? v >> k : unchecked((long)(u >> k)));
            }

            int r = (int)(by % bits);
            if (r == 0) return Fit(n, v);
            return Fit(n, unchecked((long)((name == "ROL" ? (u << r) | (u >> (bits - r)) : (u >> r) | (u << (bits - r))) & mask)));
        }

        /// <summary>A number as its type says it: a REAL in its own seven digits (0.1, not 0.10000000149011612).</summary>
        public static double Shown(string typeName, double value)
        {
            if (typeName != "REAL" || double.IsNaN(value) || double.IsInfinity(value)) return value;
            return double.TryParse(((float)value).ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double said) ? said : value;
        }

        /// <summary><see cref="Read"/>, a REAL said in its own digits (<see cref="Shown"/>).</summary>
        public double ReadShown(string name)
        {
            string key = name.Trim().ToUpperInvariant();
            double value = Read(key);
            if (Element(key) is var (array, _)) return Shown(array.TypeName, value);
            if (_vars.TryGetValue(key, out var v)) return Shown(v.TypeName, value);
            int dot = key.IndexOf('.');
            return dot > 0 && _vars.TryGetValue(key.Substring(0, dot), out var b) && b.Block is { } block && block.NumberOf(key.Substring(dot + 1)) == Num.R32
                ? Shown("REAL", value) : value;
        }

        /// <summary>[st-islev] A standard function's inputs: the named ones in order, then any number of the last kind (IN1, IN2 …).</summary>
        private sealed class Signature
        {
            public Signature(string[] named, string? more = null, int first = 1, int least = 0)
            {
                Named = named;
                More = more;
                First = first;
                Least = least > 0 ? least : named.Length;
            }

            public string[] Named { get; }

            public string? More { get; }

            public int First { get; }

            public int Least { get; }

            public string NameOf(int k) => k < Named.Length ? Named[k] : More + (k - Named.Length + First).ToString(CultureInfo.InvariantCulture);

            /// <summary>An input's place by its name; −1 when there is none of that name.</summary>
            public int PlaceOf(string name)
            {
                int at = Array.IndexOf(Named, name);
                if (at >= 0 || More == null || !name.StartsWith(More, StringComparison.Ordinal)) return at;
                return int.TryParse(name.Substring(More.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int k) && k >= First && k < First + 64
                    ? Named.Length + k - First : -1;
            }

            /// <summary>The inputs as a message lists them.</summary>
            public string List => string.Join(", ", Enumerable.Range(0, More == null ? Named.Length : Named.Length + 2).Select(NameOf)) + (More == null ? string.Empty : ", …");
        }

        private static readonly Signature One = new Signature(new[] { "IN" }), Two = new Signature(new[] { "IN1", "IN2" }),
            Many = new Signature(Array.Empty<string>(), "IN", 1, 2), Moved = new Signature(new[] { "IN", "N" });

        /// <summary>[st-islev] IEC 61131-3's functions of numbers.</summary>
        private static readonly Dictionary<string, Signature> NumberFunctions = new Dictionary<string, Signature>(StringComparer.Ordinal)
        {
            ["ABS"] = One, ["SQRT"] = One, ["LN"] = One, ["LOG"] = One, ["EXP"] = One, ["TRUNC"] = One, ["MOVE"] = One,
            ["SIN"] = One, ["COS"] = One, ["TAN"] = One, ["ASIN"] = One, ["ACOS"] = One, ["ATAN"] = One,
            ["ATAN2"] = new Signature(new[] { "Y", "X" }),
            ["EXPT"] = Two, ["SUB"] = Two, ["DIV"] = Two, ["NE"] = Two,
            ["ADD"] = Many, ["MUL"] = Many, ["MIN"] = Many, ["MAX"] = Many,
            ["GT"] = Many, ["GE"] = Many, ["EQ"] = Many, ["LE"] = Many, ["LT"] = Many,
            ["LIMIT"] = new Signature(new[] { "MN", "IN", "MX" }),
            ["SEL"] = new Signature(new[] { "G", "IN0", "IN1" }),
            ["MUX"] = new Signature(new[] { "K" }, "IN", 0, 3),
            ["SHL"] = Moved, ["SHR"] = Moved, ["ROL"] = Moved, ["ROR"] = Moved
        };
    }
}
