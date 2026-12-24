using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fbd-tur] Random diagrams against the same thing written as one expression: a link is a value on its way, so a network of
    /// blocks gives exactly what the blocks nested in each other give in Structured Text.
    /// </summary>
    public class RandomDiagramsTests
    {
        private const string Declarations = "VAR\n Flag, Other, Third : BOOL;\n Small, Level : INT; Count : DINT; Word1 : WORD;\n Big, Bigger : UDINT;\n Speed, Gain : REAL; Fine : LREAL;\n" +
                                            " Span, Wait : TIME;\n Points : ARRAY[0..3] OF REAL;\n Spot : Place;\n T1, T2 : TON;\n B1, B2, B0 : BOOL; N1, N2, N0 : LREAL; I1 : DINT; H1, H0 : TIME;\nEND_VAR";

        private const string Types = "TYPE\n Place : STRUCT\n  X, Y : LREAL;\n  There : BOOL;\n END_STRUCT;\nEND_TYPE\n";

        private static readonly string[] Bools = { "Flag", "Other", "Third", "T1.Q", "Spot.There" };
        private static readonly string[] Numbers = { "Small", "Level", "Count", "Word1", "Big", "Bigger", "Speed", "Gain", "Fine", "Points[2]", "Spot.Y" };
        private static readonly string[] Times = { "Span", "Wait", "T2.ET" };

        private static string? Differs(int seed)
        {
            var r = new Random(seed);
            T Pick<T>(params T[] of) => of[r.Next(of.Length)];
            var fbd = new FbdProgram { Declarations = Types + Declarations };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var made = new List<(string Block, FbdType Type, string Text, bool Literal)>();

            (string Block, FbdType Type, string Text, bool Literal) Source(FbdType type, bool literal = true)
            {
                var had = made.Where(m => m.Type == type).ToArray();
                if (had.Length > 0 && r.Next(3) > 0) return had[r.Next(had.Length)];
                if (literal && r.Next(4) == 0)
                {
                    string c = type switch
                    {
                        FbdType.Bool => Pick("TRUE", "FALSE"),
                        FbdType.Time => Pick("T#20ms", "T#3s"),
                        _ => Pick("0", "1", "7", "-3", "40000", "3000000000", "0.1", "2.5", "-1.75")
                    };
                    return (fbd.Add(net, "const", 0, 0, "", c).Id, type, c.StartsWith("-", StringComparison.Ordinal) ? "(" + c + ")" : c, true);
                }

                string name = type switch { FbdType.Bool => Pick(Bools), FbdType.Time => Pick(Times), _ => Pick(Numbers) };
                return (fbd.Add(net, "in", 0, 0, name).Id, type, name, false);
            }

            int blocks = r.Next(1, 8);
            for (int i = 0; i < blocks; i++)
            {
                string kind = Pick("AND", "OR", "XOR", "NOT", "GT", "GE", "LT", "LE", "EQ", "NE", "ADD", "SUB", "MUL", "DIV", "MAX", "MIN", "LIMIT", "SEL", "MUX", "MOD",
                    "ABS", "SQRT", "EXPT", "SIN", "ATAN", "TRUNC", "SHL", "SHR", "ROL", "ROR");
                if (FbdProgram.KindOf(kind) is not { } k) continue;   // (a diagram without that block)
                var any = Pick(FbdType.Bool, FbdType.Num, FbdType.Num, FbdType.Time);
                var pins = k.Inputs.Where(p => p.Default != "OPTIONAL").ToList();
                if (kind == "MUX" && r.Next(2) == 0) pins.Add(k.Inputs[3]);
                var ins = new List<(string Pin, string Block, FbdType Type, string Text)>();
                foreach (var (pin, type, _) in pins)
                {
                    if (kind is "SHR" or "MUX" && ins.Count == 0 && r.Next(3) == 0 && made.Any(m => m.Text.StartsWith("TRUNC", StringComparison.Ordinal)))
                    {
                        var whole = made.First(m => m.Text.StartsWith("TRUNC", StringComparison.Ordinal));
                        ins.Add((pin, whole.Block, whole.Type, whole.Text));
                        continue;
                    }

                    if (kind is "SHL" or "SHR" or "ROL" or "ROR" or "MUX" && ins.Count == 0)
                    {
                        string moved = Pick("Small", "Level", "Count", "Word1", "Big", "Bigger");
                        ins.Add((pin, fbd.Add(net, "in", 0, 0, moved).Id, type, moved));
                        continue;
                    }

                    // one of the numbers is always a variable's: what literals alone make has no register to agree on
                    var s = Source(type == FbdType.Any ? any : type, literal: ins.Count > 0 && kind is not ("MUX" or "SEL") && !(kind == "LIMIT" && ins.Count == 1));
                    ins.Add((pin, s.Block, s.Type, s.Text));
                }

                if (kind is "SHL" or "SHR" or "ROL" or "ROR")
                {
                    int by = r.Next(0, 20);
                    ins[1] = ("N", fbd.Add(net, "const", 0, 0, "", by.ToString(CultureInfo.InvariantCulture)).Id, FbdType.Num, by.ToString(CultureInfo.InvariantCulture));
                }

                var block = fbd.Add(net, kind);
                foreach (var (pin, from, _, _) in ins) fbd.Connect(net, from, "OUT", block.Id, pin);
                string A(int n) => ins[n].Text;
                string text = kind switch
                {
                    "AND" or "OR" or "XOR" or "MOD" => $"({A(0)} {kind} {A(1)})",
                    "NOT" => $"(NOT {A(0)})",
                    "GT" => $"({A(0)} > {A(1)})",
                    "GE" => $"({A(0)} >= {A(1)})",
                    "LT" => $"({A(0)} < {A(1)})",
                    "LE" => $"({A(0)} <= {A(1)})",
                    "EQ" => $"({A(0)} = {A(1)})",
                    "NE" => $"({A(0)} <> {A(1)})",
                    "ADD" => $"({A(0)} + {A(1)})",
                    "SUB" => $"({A(0)} - {A(1)})",
                    "MUL" => $"({A(0)} * {A(1)})",
                    "DIV" => $"({A(0)} / {A(1)})",
                    _ => $"{kind}({string.Join(", ", ins.Select(x => x.Text))})"
                };
                if (text.Length > 3000) continue;
                made.Add((block.Id, k.Outputs[0].Type == FbdType.Any ? any : k.Outputs[0].Type, text, false));
            }

            string body = string.Empty;
            var results = new List<string>();
            foreach (string name in new[] { "B1", "B2", "N1", "N2", "I1", "H1" })
            {
                var type = name[0] switch { 'B' => FbdType.Bool, 'H' => FbdType.Time, _ => FbdType.Num };
                if (made.Where(m => m.Type == type).ToArray() is not { Length: > 0 } of) continue;
                var s = of[r.Next(of.Length)];
                fbd.Connect(net, s.Block, "OUT", fbd.Add(net, "out", 0, 0, name).Id, "IN");
                body += name + " := " + s.Text + ";\n";
                results.Add(name);
            }

            // a block that something is linked to runs, whatever becomes of its value
            body = string.Concat(made.Where(m => net.Links.Any(l => l.From == m.Block)).Select(m => $"{(m.Type == FbdType.Bool ? "B0" : m.Type == FbdType.Time ? "H0" : "N0")} := {m.Text};\n")) + body;
            var nested = StProgram.Compile(Types + Declarations + "\n" + body, out var stErrors);
            var drawn = fbd.Compile(out var errors);
            string both = body + "\n" + fbd.ToStructuredText(out _);
            if (nested == null) return drawn == null ? null : $"seed {seed}: only the text does not build: {stErrors[0].InEnglish()}\n{both}";
            if (drawn == null) return $"seed {seed}: does not build: {errors[0].InEnglish()}\n{both}";
            for (int scan = 1; scan <= 6; scan++)
            {
                void Write(string name, double v)
                {
                    nested.Write(name, v);
                    drawn.Write(name, v);
                }

                foreach (string b in new[] { "Flag", "Other", "Third", "Spot.There" }) Write(b, r.Next(2));
                foreach (string n in Numbers) Write(n, r.Next(3) == 0 ? r.Next(-5, 6) : n is "Speed" or "Gain" or "Fine" or "Points[2]" or "Spot.Y" ? (r.NextDouble() - 0.5) * Math.Pow(10, r.Next(0, 7)) : r.Next(-70000, 70000));
                foreach (string t in new[] { "Span", "Wait" }) Write(t, r.Next(0, 5000));
                bool ran = nested.Scan(10), too = drawn.Scan(10);
                if (ran != too) return $"seed {seed}, scan {scan}: {nested.FaultEnglish} | {drawn.FaultEnglish}\n{both}";
                if (!ran) break;
                foreach (string name in results)
                    if (!nested.Read(name).Equals(drawn.Read(name))) return FormattableString.Invariant($"seed {seed}, scan {scan}: {name} is {drawn.Read(name):R}, not {nested.Read(name):R}\n{both}");
            }

            return null;
        }

        [Fact]
        public void ADiagramGivesWhatItsBlocksNestedInEachOtherGive()
        {
            int n = int.TryParse(Environment.GetEnvironmentVariable("RW_FB_COUNT"), out int asked) ? asked : 3000;
            var wrong = Enumerable.Range(1, n).AsParallel().AsOrdered().Select(Differs).Where(x => x != null).ToList();
            string? file = Environment.GetEnvironmentVariable("RW_FB_FILE");
            if (file != null) System.IO.File.WriteAllText(file, wrong.Count + " of " + n + "\n\n" + string.Join("\n----\n", wrong.OrderBy(w => w!.Length).Take(12)));
            Assert.True(wrong.Count == 0, wrong.Count + " of " + n + " diagrams differ; the shortest:\n" + wrong.OrderBy(w => w!.Length).FirstOrDefault());
        }
    }
}
