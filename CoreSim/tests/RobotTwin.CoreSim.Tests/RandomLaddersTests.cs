using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ld-guc] Random ladders against a second reckoning that walks the drawing itself: power goes from the left rail through
    /// what conducts, vertical links join their rows, blocks run where they stand, and every coil of a rung takes the power
    /// that reached it before any of them wrote.
    /// </summary>
    public class RandomLaddersTests
    {
        private static LdCell C(int row, int col, LdKind kind, string operand = "", string param = "", bool down = false, string reset = "") =>
            new LdCell { Row = row, Col = col, Kind = kind, Operand = operand, Param = param, LinkDown = down, Reset = reset };

        private static readonly string[] Bits = { "A", "B", "D", "E", "AVeryLongNameOfAnInput", "AnotherVeryLongNameOfAnOutput", "TheThirdOfTheLongNames" };

        /// <summary>A block as its timing diagram says it, written apart from the program's own.</summary>
        private sealed class Block
        {
            public LdKind Kind;
            public double Preset;
            public bool Q;
            private bool _was, _counted;
            private double _since = double.NaN;
            private int _count;

            public void Run(bool input, bool reset, double clock)
            {
                bool rise = input && !_was;
                switch (Kind)
                {
                    case LdKind.Ton:
                        if (rise) _since = clock;
                        Q = input && clock - _since >= Preset;
                        break;
                    case LdKind.Tof:
                        if (!input && _was) _since = clock;
                        Q = input || (!double.IsNaN(_since) && clock - _since < Preset && (_was || Q));
                        break;
                    case LdKind.Tp:
                        // a rise while the pulse runs (or in the scan that ends it) starts none
                        if (double.IsNaN(_since) && rise) _since = clock;
                        Q = !double.IsNaN(_since) && clock - _since < Preset;
                        if (!double.IsNaN(_since) && !Q && !input) _since = double.NaN;
                        break;
                    default:
                        if (reset) _count = 0;
                        else if (input && !_counted) _count++;
                        _counted = input;
                        Q = _count >= Preset;
                        break;
                }

                _was = input;
            }
        }

        private sealed class Judge
        {
            public readonly Dictionary<string, bool> Bit = new Dictionary<string, bool>();
            public readonly Dictionary<string, Block> Blocks = new Dictionary<string, Block>();
            private readonly Dictionary<LdCell, bool> _edges = new Dictionary<LdCell, bool>();
            public int Level;
            private double _clock;

            private bool Value(string operand) => operand.EndsWith(".Q", StringComparison.Ordinal) ? Blocks[operand.Substring(0, operand.Length - 2)].Q : Bit[operand];

            public void Scan(LdProgram ladder, double ms)
            {
                _clock += ms;
                foreach (var rung in ladder.Rungs)
                {
                    int rows = rung.Rows, cols = rung.Columns;
                    var power = Enumerable.Repeat(true, rows).ToArray();
                    var taken = new List<(LdCell Coil, bool Power)>();
                    for (int c = 0; c < cols; c++)
                    {
                        var on = new bool[rows];
                        var here = Enumerable.Range(0, rows).Select(r => rung.At(r, c)).ToArray();
                        // what conducts is looked at as the column is reached, then its blocks run
                        for (int r = 0; r < rows; r++)
                        {
                            if (here[r] is not { } cell) continue;
                            switch (cell.Kind)
                            {
                                case LdKind.Wire: on[r] = power[r]; break;
                                case LdKind.Contact: on[r] = power[r] && Value(cell.Operand); break;
                                case LdKind.ContactNot: on[r] = power[r] && !Value(cell.Operand); break;
                                case LdKind.ContactRise:
                                case LdKind.ContactFall:
                                {
                                    bool now = Value(cell.Operand), was = _edges.TryGetValue(cell, out bool w) && w;
                                    _edges[cell] = now;
                                    on[r] = power[r] && (cell.Kind == LdKind.ContactRise ? now && !was : !now && was);
                                    break;
                                }

                                case LdKind.Compare: on[r] = power[r] && Level >= 3; break;
                                case LdKind.Coil or LdKind.CoilNot or LdKind.Set or LdKind.Reset:
                                    taken.Add((cell, power[r]));
                                    on[r] = power[r];
                                    break;
                            }
                        }

                        for (int r = 0; r < rows; r++)
                            if (here[r] is { Kind: LdKind.Ton or LdKind.Tof or LdKind.Tp or LdKind.Ctu } cell)
                            {
                                var b = Blocks[cell.Operand];
                                b.Run(power[r], cell.Reset.Length > 0 && Value(cell.Reset), _clock);
                                on[r] = b.Q;
                            }

                        for (int r = 0; r < rows;)
                        {
                            int end = r;
                            while (end + 1 < rows && here[end]?.LinkDown == true) end++;
                            bool any = Enumerable.Range(r, end - r + 1).Any(i => on[i]);
                            for (int i = r; i <= end; i++) on[i] = any;
                            r = end + 1;
                        }

                        power = on;
                    }

                    foreach (var (coil, p) in taken.OrderBy(t => t.Coil.Row).ThenBy(t => t.Coil.Col))
                        switch (coil.Kind)
                        {
                            case LdKind.Coil: Bit[coil.Operand] = p; break;
                            case LdKind.CoilNot: Bit[coil.Operand] = !p; break;
                            case LdKind.Set: Bit[coil.Operand] |= p; break;
                            default: Bit[coil.Operand] &= !p; break;
                        }
                }
            }
        }

        private static string Draw(LdProgram ladder)
        {
            var text = new StringBuilder();
            foreach (var rung in ladder.Rungs)
            {
                text.AppendLine("rung");
                foreach (var c in rung.Cells.Where(c => c.Kind != LdKind.Empty).OrderBy(c => c.Row).ThenBy(c => c.Col))
                    text.AppendLine($"  {c.Row},{c.Col} {c.Kind} {c.Operand} {c.Param} {c.Reset}{(c.LinkDown ? " |down" : string.Empty)}");
            }

            return text.ToString();
        }

        private static string? Differs(int seed)
        {
            var r = new Random(seed);
            T Pick<T>(params T[] of) => of[r.Next(of.Length)];
            var judge = new Judge();
            var ladder = new LdProgram { Declarations = "VAR\n " + string.Join(", ", Bits) + " : BOOL;\n Level : INT;\nEND_VAR" };
            int rungs = r.Next(1, 4), made = 0;
            var blockAt = new Dictionary<string, (int Rung, int Col)>();
            for (int k = 0; k < rungs; k++)
            {
                var rung = new LdRung();
                ladder.Rungs.Add(rung);
                int rows = r.Next(1, 4), cols = r.Next(2, 5);
                for (int row = 0; row < rows; row++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        var cell = r.Next(16) switch
                        {
                            0 or 1 or 2 => C(row, c, LdKind.Wire),
                            3 => C(row, c, LdKind.Empty),
                            4 or 5 or 6 or 7 => C(row, c, LdKind.Contact, Pick(Bits)),
                            8 or 9 => C(row, c, LdKind.ContactNot, Pick(Bits)),
                            10 => C(row, c, LdKind.ContactRise, Pick(Bits)),
                            11 => C(row, c, LdKind.ContactFall, Pick(Bits)),
                            12 => C(row, c, LdKind.Compare, "Level", ">= 3"),
                            13 when blockAt.Count > 0 && blockAt.Where(b => b.Value != (k, c)).Select(b => b.Key).ToArray() is { Length: > 0 } others =>
                                C(row, c, Pick(LdKind.Contact, LdKind.ContactNot), Pick(others) + ".Q"),
                            _ => null,
                        };
                        if (cell == null)
                        {
                            string name = "T" + made++;
                            var kind = Pick(LdKind.Ton, LdKind.Tof, LdKind.Tp, LdKind.Ctu);
                            int preset = kind == LdKind.Ctu ? r.Next(1, 4) : 10 * r.Next(0, 5);
                            cell = C(row, c, kind, name, kind == LdKind.Ctu ? preset.ToString() : $"T#{preset}ms", reset: kind == LdKind.Ctu && r.Next(2) == 0 ? Pick(Bits) : string.Empty);
                            judge.Blocks[name] = new Block { Kind = kind, Preset = preset };
                            blockAt[name] = (k, c);
                        }

                        cell.LinkDown = row + 1 < rows && r.Next(3) == 0;
                        rung.Cells.Add(cell);
                    }

                    // most rungs end at the coils' column; some coils stand before the others
                    int at = r.Next(8) == 0 && cols > 2 ? cols - 1 : cols;
                    if (at < cols) rung.Cells.RemoveAll(x => x.Row == row && x.Col == at);
                    if (row == 0 || r.Next(3) > 0) rung.Cells.Add(C(row, at, Pick(LdKind.Coil, LdKind.Coil, LdKind.CoilNot, LdKind.Set, LdKind.Reset), Pick(Bits)));
                }

                foreach (string gone in judge.Blocks.Keys.Where(b => blockAt[b].Rung == k && rung.Cells.All(x => x.Operand != b)).ToList())
                {
                    judge.Blocks.Remove(gone);
                    blockAt.Remove(gone);
                    foreach (var c in ladder.Rungs.SelectMany(x => x.Cells).Where(x => x.Operand == gone + ".Q")) (c.Kind, c.Operand) = (LdKind.Wire, string.Empty);
                }
            }

            foreach (string b in Bits) judge.Bit[b] = false;
            var program = ladder.Compile(out var errors);
            if (program == null) return "seed " + seed + ": did not build: " + errors[0].InEnglish() + "\n" + Draw(ladder);
            for (int scan = 1; scan <= 25; scan++)
            {
                // the plant sets some of them from outside
                foreach (string b in Bits.Take(5))
                    if (r.Next(4) == 0)
                    {
                        bool v = r.Next(2) == 0;
                        judge.Bit[b] = v;
                        program.Write(b, v ? 1 : 0);
                    }

                judge.Level = r.Next(6);
                program.Write("Level", judge.Level);
                double ms = 10 * r.Next(1, 4);
                judge.Scan(ladder, ms);
                if (!program.Scan(ms)) return "seed " + seed + ": " + program.FaultEnglish + "\n" + Draw(ladder);
                foreach (string b in Bits)
                    if (program.Read(b) != 0 != judge.Bit[b]) return $"seed {seed}, scan {scan}: {b} is {program.Read(b)}, not {judge.Bit[b]}\n" + Draw(ladder) + ladder.ToStructuredText(out _);
                foreach (var b in judge.Blocks)
                    if (program.Read(b.Key + ".Q") is var q && (double.IsNaN(q) ? 0 : q) != 0 != b.Value.Q) return $"seed {seed}, scan {scan}: {b.Key}.Q is {q}, not {b.Value.Q}\n" + Draw(ladder) + ladder.ToStructuredText(out _);
            }

            return null;
        }

        [Fact]
        public void RandomLaddersCarryPowerAsTheyAreDrawn()
        {
            int n = int.TryParse(Environment.GetEnvironmentVariable("RW_LD_COUNT"), out int asked) ? asked : 3000;
            var wrong = Enumerable.Range(1, n).AsParallel().AsOrdered().Select(Differs).Where(x => x != null).ToList();
            string? file = Environment.GetEnvironmentVariable("RW_LD_FILE");
            if (file != null) System.IO.File.WriteAllText(file, wrong.Count + " of " + n + "\n\n" + string.Join("\n----\n", wrong.OrderBy(w => w!.Length).Take(12)));
            Assert.True(wrong.Count == 0, wrong.Count + " of " + n + " ladders differ; the shortest:\n" + wrong.OrderBy(w => w!.Length).FirstOrDefault());
        }

        /// <summary>
        /// The step chain every sequence is made of: the condition that ends one step starts the next.
        /// <code>
        /// |--[Step1]--[There]--+--(R Step1)--|
        /// |                    +--(S Step2)--|
        /// </code>
        /// </summary>
        [Fact]
        public void TheCoilsOfARungTakeOnePower()
        {
            var ladder = new LdProgram
            {
                Declarations = "VAR\n Step1 : BOOL := TRUE;\n Step2, There : BOOL;\nEND_VAR",
                Rungs =
                {
                    new LdRung
                    {
                        Cells =
                        {
                            C(0, 0, LdKind.Contact, "Step1"), C(0, 1, LdKind.Contact, "There", down: true), C(0, 2, LdKind.Reset, "Step1"),
                            C(1, 1, LdKind.Empty), C(1, 2, LdKind.Set, "Step2")
                        }
                    }
                }
            };
            var p = ladder.Compile(out var errors);
            Assert.True(p != null, string.Join("\n", errors.Select(e => e.InEnglish())));
            p!.Scan(10);
            Assert.Equal((1.0, 0.0), (p.Read("Step1"), p.Read("Step2")));
            p.Write("There", 1);
            p.Scan(10);
            Assert.Equal((0.0, 1.0), (p.Read("Step1"), p.Read("Step2")));
        }

        /// <summary>A contact to the right of another row's coil still stands in its own row.</summary>
        [Fact]
        public void AContactPastAnotherRowsCoilCounts()
        {
            var ladder = new LdProgram
            {
                Declarations = "VAR\n A : BOOL := TRUE;\n B, X, Y : BOOL;\nEND_VAR",
                Rungs = { new LdRung { Cells = { C(0, 0, LdKind.Contact, "A"), C(0, 1, LdKind.Coil, "X"), C(1, 0, LdKind.Contact, "A"), C(1, 1, LdKind.Contact, "B"), C(1, 2, LdKind.Coil, "Y") } } }
            };
            var p = ladder.Compile(out var errors);
            Assert.True(p != null, string.Join("\n", errors.Select(e => e.InEnglish())));
            p!.Scan(10);
            Assert.Equal((1.0, 0.0), (p.Read("X"), p.Read("Y")));
            p.Write("B", 1);
            p.Scan(10);
            Assert.Equal(1, p.Read("Y"));
        }
    }
}
