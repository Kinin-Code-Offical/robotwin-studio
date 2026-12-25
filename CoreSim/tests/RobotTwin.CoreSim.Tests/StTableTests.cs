using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tablo-blok] A program's variable table against its text: what nobody touched is not written again, and a change in one
    /// row is that change alone, in a program with function blocks, constants, several blocks and lines the table cannot hold.
    /// </summary>
    public class StTableTests
    {
        private const string WithBlock =
            "FUNCTION_BLOCK Say\nVAR_INPUT\n    Artir : BOOL;\nEND_VAR\nVAR_OUTPUT\n    N : INT;\nEND_VAR\nVAR\n    Once : BOOL;\nEND_VAR\nIF Artir AND NOT Once THEN N := N + 1; END_IF\nOnce := Artir;\nEND_FUNCTION_BLOCK\n\n" +
            "VAR\n    S : Say;\n    Start AT %IX0.0 : BOOL;   // the operator's\n    Adet : INT := 3;\nEND_VAR\nVAR CONSTANT\n    Ust : INT := 5;\nEND_VAR\nS(Artir := Start);\nIF S.N < Ust THEN Adet := S.N; END_IF\n";

        /// <summary>Its own variables went into the function block, and the program did not build any more.</summary>
        [Fact]
        public void ABlocksVariablesAreItsOwn()
        {
            var rows = StDeclarations.Read(WithBlock);
            Assert.Equal(new[] { "S", "Start", "Adet", "Ust" }, rows.Select(r => r.Name));
            Assert.Equal(WithBlock, StDeclarations.Write(WithBlock, rows));
            rows[2].Comment = "kutu";
            string said = StDeclarations.Write(WithBlock, rows);
            Assert.Equal(WithBlock.Replace("Adet : INT := 3;", "Adet : INT := 3; (* kutu *)"), said);
            Assert.NotNull(StProgram.Compile(said, out var errors));
            Assert.Empty(errors);
        }

        /// <summary>A constant became a variable like any other: the program could write to it.</summary>
        [Fact]
        public void AConstantStaysOne()
        {
            const string text = "VAR\n    A : INT;\nEND_VAR\nVAR CONSTANT\n    Ust : INT := 5;\nEND_VAR\nIF A < Ust THEN A := A + 1; END_IF\n";
            var rows = StDeclarations.Read(text);
            Assert.Equal("CONSTANT", rows[1].Qualifier);
            rows[1].Initial = "7";
            rows.Add(new StVariable { Name = "B", Type = "BOOL" });
            Assert.Equal("VAR\n    A : INT;\n    B : BOOL;\nEND_VAR\nVAR CONSTANT\n    Ust : INT := 7;\nEND_VAR\nIF A < Ust THEN A := A + 1; END_IF\n", StDeclarations.Write(text, rows));
        }

        [Theory]
        [InlineData("VAR A : INT; END_VAR\nVAR\n    B : INT;\nEND_VAR\nB := A;\n", "A,B")]
        [InlineData("(* VAR\n    X : INT;\nEND_VAR *)\nVAR\n    B : INT; // count\n    C : INT; (* a *) (* b *)\nEND_VAR\nB := C;\n", "B,C")]
        [InlineData("VAR\n    S : STRING := 'VAR X : INT; END_VAR';\n    T : TIME := T#1s;\nEND_VAR\nT := T#2s;\n", "T")]
        [InlineData("VAR\n    A,\n    B : INT;\n    C : INT;\nEND_VAR\nB := C;\n", "C")]
        [InlineData("PROGRAM Ana\nVAR\n    A : INT;\nEND_VAR\nA := 1;\nEND_PROGRAM\n", "A")]
        [InlineData("VAR\nEND_VAR\nVAR\n\n    (* only words *)\nEND_VAR\n", "")]
        public void WhatNobodyTouchedIsNotWrittenAgain(string text, string names)
        {
            var rows = StDeclarations.Read(text);
            Assert.Equal(names, string.Join(",", rows.Select(r => r.Name)));
            Assert.Equal(text, StDeclarations.Write(text, rows));
        }

        [Fact]
        public void AProgramWithoutABlockGetsOneBeforeItsCode()
        {
            var one = new[] { new StVariable { Name = "A", Type = "INT" } };
            Assert.Equal("VAR\n    A : INT;\nEND_VAR\nA := 1;\n", StDeclarations.Write("A := 1;\n", one));
            Assert.Equal("(* words *)\nVAR\n    A : INT;\nEND_VAR\nA := 1;\n", StDeclarations.Write("(* words *)\nA := 1;\n", one));
            string block = WithBlock.Substring(0, WithBlock.IndexOf("END_FUNCTION_BLOCK", StringComparison.Ordinal) + "END_FUNCTION_BLOCK".Length);
            string made = StDeclarations.Write(block + "\n\nA := 1;\n", one);
            Assert.Equal(block + "\nVAR\n    A : INT;\nEND_VAR\n\nA := 1;\n", made);
            Assert.NotNull(StProgram.Compile(made, out _));
            Assert.Equal("VAR\n    A : INT;\nEND_VAR", StDeclarations.Write("", one));
        }

        private static readonly (string Section, string Qualifier)[] Sections = { ("VAR", ""), ("VAR_GLOBAL", ""), ("VAR", "CONSTANT"), ("VAR", "RETAIN") };

        /// <summary>Random programs and random changes, as the app's table makes them one by one: the program keeps every other variable, its words, its blocks and its code, and builds.</summary>
        [Fact]
        public void OneRowChangedIsThatChangeAlone()
        {
            int trials = 300 * (int.TryParse(Environment.GetEnvironmentVariable("HUNT"), out int hunt) ? hunt : 1);
            for (int seed = 0; seed < trials; seed++)
            {
                var r = new Random(seed);
                int n = 0;
                var model = new List<(string Name, string Heading, string Type, string Initial)>();
                var kept = new List<string>();
                var sb = new StringBuilder();
                if (r.Next(3) == 0) sb.Append("(* VAR\n  not one : INT;\nEND_VAR *)\n");
                for (int u = r.Next(3); u > 0; u--)
                {
                    string unit = "FUNCTION_BLOCK Blok" + u + "\nVAR_INPUT\n    X : BOOL;\nEND_VAR\nVAR\n    V0 : INT;\n    Icte : INT; (* own *)\nEND_VAR\nIF X THEN Icte := Icte + 1; END_IF\nEND_FUNCTION_BLOCK\n";
                    kept.Add(unit);
                    sb.Append(unit);
                }

                string[] types = { "BOOL", "INT", "REAL", "TIME", "DINT" };
                string Start(string type) => type switch { "BOOL" => "TRUE", "TIME" => "T#2s", "REAL" => "1.5", _ => r.Next(1, 50).ToString() };
                for (int b = r.Next(1, 4); b > 0; b--)
                {
                    var (section, qualifier) = Sections[r.Next(Sections.Length)];
                    string heading = section + (qualifier.Length > 0 ? " " + qualifier : "");
                    bool oneLine = r.Next(5) == 0;
                    sb.Append(heading).Append(oneLine ? " " : "\n");
                    for (int l = oneLine ? 1 : r.Next(0, 5); l > 0; l--)
                    {
                        string name = "V" + ++n, type = types[r.Next(types.Length)], start = r.Next(2) == 0 || qualifier == "CONSTANT" ? Start(type) : "";
                        string end = r.Next(4) switch { 0 when !oneLine => " // words " + n, 1 => " (* words " + n + " *)", _ => "" };
                        string line = name + " : " + type + (start.Length > 0 ? " := " + start : "") + ";" + end;
                        if (!oneLine && r.Next(5) == 0)
                        {
                            string held = "    W" + n + ", Z" + n + " : INT; (* two *)\n";
                            kept.Add(held);
                            sb.Append(held);
                        }

                        sb.Append(oneLine ? line + " " : new string(' ', r.Next(1, 6)) + line + "\n");
                        model.Add((name, heading, type, start));
                    }

                    sb.Append("END_VAR\n");
                }

                const string code = "IF FALSE THEN ; END_IF (* the code *)\n";
                kept.Add(code);
                string text = sb.Append('\n').Append(code).ToString();
                Assert.True(StProgram.Compile(text, out var bad) != null, "seed " + seed + ": " + string.Join("; ", bad) + "\n" + text);
                Assert.Equal(text, StDeclarations.Write(text, StDeclarations.Read(text)));
                for (int step = 0; step < 8; step++)
                {
                    var rows = StDeclarations.Read(text);
                    Assert.Equal(model.OrderBy(v => v.Name), rows.Select(v => (v.Name, (v.Section + " " + v.Qualifier).Trim(), v.Type, v.Initial)).OrderBy(v => v.Name));
                    int k = rows.Count > 0 ? r.Next(rows.Count) : 0;
                    string what;
                    int at = rows.Count > 0 ? model.FindIndex(v => v.Name == rows[k].Name) : -1;
                    var was = rows.Select(v => v.ToLine()).ToList();
                    switch (rows.Count == 0 ? 0 : r.Next(6))
                    {
                        case 0:
                        {
                            var (section, qualifier) = Sections[r.Next(Sections.Length)];
                            var made = new StVariable { Section = section, Qualifier = qualifier, Name = "V" + ++n, Type = "INT", Initial = "4" };
                            k = r.Next(rows.Count + 1);
                            rows.Insert(k, made);
                            model.Add((made.Name, (section + " " + qualifier).Trim(), "INT", "4"));
                            what = "added " + made.Name + " at " + k;
                            break;
                        }

                        case 1:
                            what = "removed " + rows[k].Name;
                            rows.RemoveAt(k);
                            model.RemoveAt(at);
                            break;
                        case 2:
                            what = "renamed " + rows[k].Name;
                            rows[k].Name = "V" + ++n;
                            model[at] = (rows[k].Name, model[at].Heading, model[at].Type, model[at].Initial);
                            break;
                        case 3:
                            what = "started " + rows[k].Name;
                            rows[k].Initial = Start(rows[k].Type);
                            model[at] = (model[at].Name, model[at].Heading, model[at].Type, rows[k].Initial);
                            break;
                        case 4:
                            what = "moved " + rows[k].Name;
                            (rows[k].Section, rows[k].Qualifier) = Sections[r.Next(Sections.Length)];
                            model[at] = (model[at].Name, (rows[k].Section + " " + rows[k].Qualifier).Trim(), model[at].Type, model[at].Initial);
                            break;
                        default:
                            what = "told " + rows[k].Name;
                            rows[k].Comment = "said *) " + step;
                            break;
                    }

                    string now = StDeclarations.Write(text, rows);
                    string where = "seed " + seed + ", step " + step + ", " + what + "\n--- was\n" + text + "\n--- is\n" + now;
                    foreach (string part in kept) Assert.True(now.Contains(part), where + "\n--- lost\n" + part);
                    Assert.True(StProgram.Compile(now, out var errors) != null, where + "\n" + string.Join("; ", errors));
                    var lines = StDeclarations.Read(now).Select(v => v.ToLine()).ToList();
                    Assert.True(was.Except(lines).Count() <= 1 && lines.Except(was).Count() <= 1, where);
                    text = now;
                }
            }
        }
    }
}
