using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using RobotTwin.CoreSim.Industrial;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [st-tur] Random Structured Text programs against a second reckoning that shares nothing with the compiler: whole numbers
    /// of any size cut to their declared width, REALs in single precision. Every variable must hold the same value after the run.
    /// </summary>
    public class RandomStProgramsTests
    {
        private readonly ITestOutputHelper _out;

        public RandomStProgramsTests(ITestOutputHelper output) => _out = output;

        // ---------------------------------------------------------------- the second reckoning

        private static readonly (string Name, int Bits, bool Signed)[] Ints =
        {
            ("SINT", 8, true), ("INT", 16, true), ("DINT", 32, true), ("USINT", 8, false), ("UINT", 16, false), ("UDINT", 32, false),
            ("BYTE", 8, false), ("WORD", 16, false), ("DWORD", 32, false),
        };

        private static BigInteger Cut(BigInteger v, int bits, bool signed)
        {
            var size = BigInteger.One << bits;
            var m = ((v % size) + size) % size;
            return signed && m >= size / 2 ? m - size : m;
        }

        private static BigInteger CutTo(string type, BigInteger v)
        {
            var (_, bits, signed) = Ints.First(t => t.Name == type);
            return Cut(v, bits, signed);
        }

        /// <summary>A value: a whole number, a truth value or a REAL.</summary>
        private readonly struct Val
        {
            public Val(BigInteger i) : this() => I = i;
            public Val(double r) : this() => R = r;
            public readonly BigInteger I;
            public readonly double R;
        }

        private sealed class Env
        {
            public readonly Dictionary<string, Val> Vars = new Dictionary<string, Val>();
            public readonly BigInteger[] A = new BigInteger[8];
            public int Steps;
        }

        /// <summary>An expression: its text, its type (the register it is worked out in) and its value.</summary>
        private sealed class E
        {
            public string Text = string.Empty;
            public string Type = string.Empty;
            public Func<Env, Val> Of = null!;
        }

        private sealed class S
        {
            public string Text = string.Empty;
            public Func<Env, bool> Run = null!;   // true: EXIT
        }

        private sealed class Maker
        {
            private readonly Random _r;
            public readonly List<(string Name, string Type)> Vars = new List<(string, string)>();
            private int _loops;

            public Maker(Random r) => _r = r;

            private T Pick<T>(params T[] of) => of[_r.Next(of.Length)];

            /// <summary>What two whole numbers are worked out in: 32 bits, unsigned when one of them is an unsigned 32-bit number.</summary>
            private static bool Unsigned32(string t) => t is "UDINT" or "DWORD";

            private static BigInteger Register(string a, string b, BigInteger v) => Cut(v, 32, !(Unsigned32(a) || Unsigned32(b)));

            private static string Wider(string a, string b)
            {
                int Bits(string t) => Ints.First(x => x.Name == t).Bits;
                return Bits(a) >= Bits(b) ? a : b;
            }

            private string Literal(BigInteger v) => v < 0 || _r.Next(3) > 0 ? v.ToString(CultureInfo.InvariantCulture) : "16#" + ((long)v).ToString("X", CultureInfo.InvariantCulture);

            private E Var(string type)
            {
                var name = Pick(Vars.Where(v => v.Type == type).ToArray()).Name;
                return new E { Text = name, Type = type, Of = e => e.Vars[name] };
            }

            /// <summary>A whole number of one family: signed ones, or unsigned ones, so that no operand is converted on the way.</summary>
            public E Int(bool signed, int depth)
            {
                var types = Ints.Where(t => t.Signed == signed).Select(t => t.Name).ToArray();
                if (depth <= 0 || _r.Next(5) == 0)
                {
                    if (_r.Next(6) == 0)
                    {
                        var at = Int(false, depth - 1);
                        if (signed) return new E { Text = $"A[{at.Text} AND 7]", Type = "DINT", Of = e => new Val(e.A[(int)(at.Of(e).I & 7)]) };
                    }

                    return Var(Pick(types));
                }

                var a = Int(signed, depth - 1);
                switch (_r.Next(signed ? 8 : 9))
                {
                    case 0:
                    case 1:
                    {
                        var b = Int(signed, depth - 1);
                        string op = Pick("+", "-", "*");
                        return new E
                        {
                            Text = $"({a.Text} {op} {b.Text})", Type = Wider(Wider(a.Type, b.Type), signed ? "DINT" : a.Type),
                            Of = e => new Val(Register(a.Type, b.Type, op == "+" ? a.Of(e).I + b.Of(e).I : op == "-" ? a.Of(e).I - b.Of(e).I : a.Of(e).I * b.Of(e).I)),
                        };
                    }

                    case 2:
                    {
                        var k = new BigInteger(Pick(1, 2, 3, 7, 10, 100, 1103515245, 25173));
                        string op = Pick("+", "-", "*", "/", "MOD");
                        return new E
                        {
                            Text = $"({a.Text} {op} {Literal(k)})", Type = a.Type,
                            Of = e =>
                            {
                                var x = a.Of(e).I;
                                return new Val(Register(a.Type, a.Type, op == "+" ? x + k : op == "-" ? x - k : op == "*" ? x * k : op == "/" ? BigInteger.Divide(x, k) : BigInteger.Remainder(x, k)));
                            },
                        };
                    }

                    case 3:
                    {
                        var b = Int(signed, depth - 1);
                        string op = Pick("AND", "OR", "XOR");
                        return new E
                        {
                            Text = $"({a.Text} {op} {b.Text})", Type = Wider(a.Type, b.Type),
                            Of = e => new Val(Register(a.Type, b.Type, op == "AND" ? a.Of(e).I & b.Of(e).I : op == "OR" ? a.Of(e).I | b.Of(e).I : a.Of(e).I ^ b.Of(e).I)),
                        };
                    }

                    case 4:
                    {
                        var b = Int(signed, depth - 1);
                        bool max = _r.Next(2) == 0;
                        return new E
                        {
                            Text = $"{(max ? "MAX" : "MIN")}({a.Text}, {b.Text})", Type = Wider(a.Type, b.Type),
                            Of = e => new Val(Register(a.Type, b.Type, max ? BigInteger.Max(a.Of(e).I, b.Of(e).I) : BigInteger.Min(a.Of(e).I, b.Of(e).I))),
                        };
                    }

                    case 5:
                    {
                        var g = Bool(depth - 1);
                        var b = Int(signed, depth - 1);
                        return new E { Text = $"SEL({g.Text}, {a.Text}, {b.Text})", Type = Wider(a.Type, b.Type), Of = e => new Val(Register(a.Type, b.Type, g.Of(e).I.IsZero ? a.Of(e).I : b.Of(e).I)) };
                    }

                    case 6:
                    {
                        string to = Pick(types);
                        // from a declared variable: the conversion's own name says what it takes
                        var from = Var(Pick(Ints).Name);
                        return new E { Text = $"{from.Type}_TO_{to}({from.Text})", Type = to, Of = e => new Val(CutTo(to, from.Of(e).I)) };
                    }

                    case 7:
                        return new E { Text = $"(-{a.Text})", Type = a.Type, Of = e => new Val(Register(a.Type, a.Type, -a.Of(e).I)) };
                    default:
                    {
                        // NOT and the shifts keep the operand's width
                        var x = Var(Pick(types));
                        int bits = Ints.First(t => t.Name == x.Type).Bits, n = _r.Next(bits + 3);
                        string f = Pick(Kinds);
                        if (f == "NOT") return new E { Text = $"(NOT {x.Text})", Type = x.Type, Of = e => new Val(CutTo(x.Type, -x.Of(e).I - 1)) };
                        return new E
                        {
                            Text = $"{f}({x.Text}, {n})", Type = x.Type,
                            Of = e =>
                            {
                                var v = x.Of(e).I;
                                int k = n % bits;
                                return new Val(CutTo(x.Type, f == "SHL" ? v << n : f == "SHR" ? v >> n : f == "ROL" ? (v << k) | (v >> (bits - k)) : (v >> k) | (v << (bits - k))));
                            },
                        };
                    }
                }
            }

            public string[] Kinds = { "NOT" };

            public E Real(int depth)
            {
                if (depth <= 0 || _r.Next(5) == 0)
                {
                    if (_r.Next(4) > 0) return Var("REAL");
                    double k = Pick(0.1, 0.5, 3.0, 1e-3, 1234.5678, 16777216.0);
                    return new E { Text = k.ToString("0.0###", CultureInfo.InvariantCulture), Type = "REAL", Of = _ => new Val((double)(float)k) };
                }

                var a = Var("REAL");
                var b = Real(depth - 1);
                switch (_r.Next(5))
                {
                    case 0:
                    {
                        var i = Var(Pick("INT", "DINT", "UINT"));
                        return new E { Text = $"({b.Text} + {i.Type}_TO_REAL({i.Text}))", Type = "REAL", Of = e => new Val((double)((float)b.Of(e).R + (float)(double)i.Of(e).I)) };
                    }

                    case 1:
                        return new E { Text = $"ABS({b.Text} - {a.Text})", Type = "REAL", Of = e => new Val((double)Math.Abs((float)b.Of(e).R - (float)a.Of(e).R)) };
                    default:
                    {
                        string op = Pick("+", "-", "*");
                        return new E
                        {
                            Text = $"({a.Text} {op} {b.Text})", Type = "REAL",
                            Of = e =>
                            {
                                float x = (float)a.Of(e).R, y = (float)b.Of(e).R;
                                return new Val((double)(op == "+" ? x + y : op == "-" ? x - y : x * y));
                            },
                        };
                    }
                }
            }

            public E Bool(int depth)
            {
                if (depth <= 0 || _r.Next(4) == 0) return Var("BOOL");
                switch (_r.Next(6))
                {
                    case 0:
                    {
                        var a = Bool(depth - 1);
                        return new E { Text = $"(NOT {a.Text})", Type = "BOOL", Of = e => new Val(a.Of(e).I.IsZero ? BigInteger.One : BigInteger.Zero) };
                    }

                    case 1:
                    {
                        E a = Bool(depth - 1), b = Bool(depth - 1);
                        string op = Pick("AND", "OR", "XOR");
                        return new E { Text = $"({a.Text} {op} {b.Text})", Type = "BOOL", Of = e => new Val(op == "AND" ? a.Of(e).I & b.Of(e).I : op == "OR" ? a.Of(e).I | b.Of(e).I : a.Of(e).I ^ b.Of(e).I) };
                    }

                    case 2:
                    {
                        E a = Real(depth - 1), b = Real(depth - 1);
                        string op = Pick("<", ">=", "=");
                        if (!a.Text.Contains('R') && !b.Text.Contains('R')) a = Var("REAL");   // two literals have no width of their own
                        return new E { Text = $"({a.Text} {op} {b.Text})", Type = "BOOL", Of = e => Truth(((float)a.Of(e).R).CompareTo((float)b.Of(e).R), op) };
                    }

                    default:
                    {
                        bool signed = _r.Next(2) == 0;
                        E a = Int(signed, depth - 1), b = Int(signed, depth - 1);
                        string op = Pick("<", "<=", ">", ">=", "=", "<>");
                        return new E { Text = $"({a.Text} {op} {b.Text})", Type = "BOOL", Of = e => Truth(a.Of(e).I.CompareTo(b.Of(e).I), op) };
                    }
                }
            }

            private static Val Truth(int c, string op) =>
                new Val(op switch { "<" => c < 0, "<=" => c <= 0, ">" => c > 0, ">=" => c >= 0, "=" => c == 0, _ => c != 0 } ? BigInteger.One : BigInteger.Zero);

            public S Statement(int depth, bool inLoop)
            {
                int kind = _r.Next(depth <= 0 ? 5 : 10);
                switch (kind)
                {
                    case 0:
                    {
                        var v = Var("BOOL").Text;
                        var x = Bool(2);
                        return new S { Text = $"{v} := {x.Text};", Run = e => { e.Vars[v] = x.Of(e); return false; } };
                    }

                    case 1:
                    {
                        var v = Var("REAL").Text;
                        var x = Real(3);
                        // kept in range: a value that ran away would be compared as infinity on both sides
                        return new S { Text = $"{v} := {x.Text};\nIF ABS({v}) > 1.0E9 THEN {v} := 1.5; END_IF", Run = e => { double r = (float)x.Of(e).R; e.Vars[v] = new Val(Math.Abs(r) > 1e9 ? 1.5 : r); return false; } };
                    }

                    case 2:
                    {
                        var at = Int(false, 1);
                        var x = Int(true, 2);
                        return new S { Text = $"A[{at.Text} AND 7] := {x.Text};", Run = e => { int i = (int)(at.Of(e).I & 7); e.A[i] = Cut(x.Of(e).I, 32, true); return false; } };
                    }

                    case 3:
                    case 4:
                    {
                        bool signed = _r.Next(2) == 0;
                        var target = Var(Pick(Ints.Where(t => t.Signed == signed).Select(t => t.Name).ToArray()));
                        var x = Int(signed, 3);
                        return new S { Text = $"{target.Text} := {x.Text};", Run = e => { e.Vars[target.Text] = new Val(CutTo(target.Type, x.Of(e).I)); return false; } };
                    }

                    case 5:
                    case 6:
                    {
                        E c = Bool(2), c2 = Bool(1);
                        S a = Block(depth - 1, inLoop), b = Block(depth - 1, inLoop), d = Block(depth - 1, inLoop);
                        return new S
                        {
                            Text = $"IF {c.Text} THEN\n{a.Text}\nELSIF {c2.Text} THEN\n{b.Text}\nELSE\n{d.Text}\nEND_IF",
                            Run = e => !c.Of(e).I.IsZero ? a.Run(e) : !c2.Of(e).I.IsZero ? b.Run(e) : d.Run(e),
                        };
                    }

                    case 7:
                    {
                        var x = Int(true, 1);
                        S a = Block(depth - 1, inLoop), b = Block(depth - 1, inLoop), d = Block(depth - 1, inLoop);
                        return new S
                        {
                            Text = $"CASE ({x.Text}) MOD 6 OF\n-5..-1: {a.Text}\n0, 2: {b.Text}\nELSE\n{d.Text}\nEND_CASE",
                            Run = e =>
                            {
                                var v = BigInteger.Remainder(x.Of(e).I, 6);
                                return v < 0 ? a.Run(e) : v == 0 || v == 2 ? b.Run(e) : d.Run(e);
                            },
                        };
                    }

                    case 8:
                    {
                        string i = "L" + _loops++;
                        int from = _r.Next(-5, 6), to = _r.Next(-5, 6), by = Pick(1, 2, -1, -3);
                        var leave = Bool(1);
                        var body = Block(depth - 1, true);
                        return new S
                        {
                            Text = $"FOR {i} := {from} TO {to} BY {by} DO\n{body.Text}\nIF {leave.Text} THEN EXIT; END_IF\nEND_FOR",
                            Run = e =>
                            {
                                int k = from;
                                for (; by > 0 ? k <= to : k >= to; k += by)
                                {
                                    e.Vars[i] = new Val(new BigInteger(k));
                                    if (body.Run(e)) return false;
                                    if (!leave.Of(e).I.IsZero) return false;
                                }

                                e.Vars[i] = new Val(new BigInteger(k));
                                return false;
                            },
                        };
                    }

                    default:
                    {
                        string i = "L" + _loops++;
                        int n = _r.Next(1, 5);
                        bool repeat = _r.Next(2) == 0;
                        var body = Block(depth - 1, true);
                        return new S
                        {
                            Text = repeat ? $"{i} := 0;\nREPEAT\n{i} := {i} + 1;\n{body.Text}\nUNTIL {i} >= {n} END_REPEAT" : $"{i} := 0;\nWHILE {i} < {n} DO\n{i} := {i} + 1;\n{body.Text}\nEND_WHILE",
                            Run = e =>
                            {
                                for (int k = 1; k <= n; k++)
                                {
                                    e.Vars[i] = new Val(new BigInteger(k));
                                    if (body.Run(e)) return false;
                                }

                                return false;
                            },
                        };
                    }
                }
            }

            private S Block(int depth, bool inLoop)
            {
                var all = Enumerable.Range(0, _r.Next(1, 3)).Select(_ => Statement(depth, inLoop)).ToList();
                if (inLoop && _r.Next(6) == 0) all.Add(new S { Text = "EXIT;", Run = _ => true });
                return new S { Text = string.Join("\n", all.Select(s => s.Text)), Run = e => all.Any(s => s.Run(e)) };
            }

            public int Loops => _loops;
        }

        /// <summary>One random program run for three scans on both sides; what differs first, or null.</summary>
        private static string? Differs(int seed, string[] kinds)
        {
            var r = new Random(seed);
            var m = new Maker(r) { Kinds = kinds };
            var env = new Env();
            var declare = new StringBuilder("VAR\n");
            foreach (var (type, bits, signed) in Ints)
                for (int k = 0; k < 2; k++)
                {
                    string name = type[0] + "V" + type + k;
                    // the ends of the range as often as the middle
                    BigInteger top = (BigInteger.One << (signed ? bits - 1 : bits)) - 1, low = signed ? -top - 1 : 0;
                    var v = r.Next(4) switch { 0 => top, 1 => low, 2 => new BigInteger(r.Next(0, 100)), _ => low + (top - low) * r.Next(1000) / 1000 };
                    m.Vars.Add((name, type));
                    env.Vars[name] = new Val(v);
                    declare.Append($" {name} : {type} := {v};\n");
                }

            for (int k = 0; k < 3; k++)
            {
                double v = (float)Math.Round(r.NextDouble() * 200 - 100, 2);
                m.Vars.Add(("R" + k, "REAL"));
                env.Vars["R" + k] = new Val(v);
                declare.Append($" R{k} : REAL := {((float)v).ToString("0.0#", CultureInfo.InvariantCulture)};\n");
                m.Vars.Add(("B" + k, "BOOL"));
                env.Vars["B" + k] = new Val(new BigInteger(k & 1));
                declare.Append($" B{k} : BOOL := {(k == 1 ? "TRUE" : "FALSE")};\n");
            }

            var body = Enumerable.Range(0, 6).Select(_ => m.Statement(2, false)).ToList();
            declare.Append(" A : ARRAY[0..7] OF DINT;\n");
            for (int k = 0; k < m.Loops; k++)
            {
                declare.Append($" L{k} : INT;\n");
                env.Vars["L" + k] = new Val(BigInteger.Zero);
            }

            string text = declare + "END_VAR\n" + string.Join("\n", body.Select(s => s.Text)) + "\n";
            var program = StProgram.Compile(text, out var errors);
            if (program == null) return "seed " + seed + ": did not build: " + errors[0].InEnglish() + "\n" + text;
            for (int scan = 1; scan <= 3; scan++)
            {
                foreach (var s in body) s.Run(env);
                if (!program.Scan(10)) return "seed " + seed + ": " + program.FaultEnglish + "\n" + text;
                foreach (var (name, v) in env.Vars)
                {
                    double want = name[0] == 'R' ? v.R : (double)v.I, got = program.Read(name);
                    bool same = name[0] == 'R' ? (float)want == (float)got : want == got;
                    if (!same) return $"seed {seed}, scan {scan}: {name} is {got.ToString("R", CultureInfo.InvariantCulture)}, not {want.ToString("R", CultureInfo.InvariantCulture)}\n" + text;
                }

                for (int k = 0; k < 8; k++)
                    if (program.Read($"A[{k}]") != (double)env.A[k]) return $"seed {seed}, scan {scan}: A[{k}] is {program.Read($"A[{k}]")}, not {env.A[k]}\n" + text;
            }

            return null;
        }

        [Fact]
        public void RandomProgramsReckonAsTheirTypesDo()
        {
            var kinds = (Environment.GetEnvironmentVariable("RW_ST_KINDS") ?? "NOT,SHL,SHR,ROL,ROR").Split(',');
            int n = int.TryParse(Environment.GetEnvironmentVariable("RW_ST_COUNT"), out int asked) ? asked : 3000;
            var wrong = Enumerable.Range(1, n).AsParallel().AsOrdered().Select(seed => Differs(seed, kinds)).Where(x => x != null).ToList();
            string? file = Environment.GetEnvironmentVariable("RW_ST_FILE");
            if (file != null) System.IO.File.WriteAllText(file, wrong.Count + " of " + n + "\n\n" + string.Join("\n----\n", wrong.OrderBy(w => w!.Length).Take(12)));
            _out.WriteLine(wrong.Count + " of " + n);
            Assert.True(wrong.Count == 0, wrong.Count + " of " + n + " programs differ; the shortest:\n" + wrong.OrderBy(w => w!.Length).FirstOrDefault());
        }
    }
}
