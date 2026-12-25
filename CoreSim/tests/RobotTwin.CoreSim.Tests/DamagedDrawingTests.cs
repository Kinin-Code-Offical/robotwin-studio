using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[cizim-okunmadi] A ladder or a block diagram that is not one says so: it ran as an empty program, its outputs off, and the PLC stood in RUN.</summary>
    public class DamagedDrawingTests
    {
        [Theory]
        [InlineData("{\"Rungs\":[{\"Cells\":[{\"Row\":0,\"Col\":0,\"Kind\":\"Contakt\",\"Operand\":\"Start\"}]}]}")]
        [InlineData("{broken")]
        [InlineData("[]")]
        [InlineData("{\"Rungs\":[{\"Cells\":[{\"Row\":2000000000,\"Col\":0,\"Kind\":\"Wire\"}]}]}")]
        [InlineData("{\"Rungs\":[{\"Cells\":[{\"Row\":0,\"Col\":-1,\"Kind\":\"Wire\"}]}]}")]
        [InlineData("{\"Rungs\":[{\"Cells\":[{\"Row\":0,\"Col\":0,\"Kind\":99}]}]}")]
        public void ALadderThatCannotBeReadDoesNotRun(string text)
        {
            var ladder = LdProgram.Load(text);
            Assert.Null(ladder.Compile(out var errors));
            Assert.Contains("the ladder could not be read", Assert.Single(errors).InEnglish());
            Assert.Contains("okunamadı", errors[0].ToString());
            ladder.Rungs.Add(new LdRung());   // drawn anew in its place
            Assert.NotNull(ladder.Compile(out errors));
        }

        [Fact]
        public void ABlockDiagramThatCannotBeReadDoesNotRun()
        {
            Assert.Null(FbdProgram.Load("{\"Networks\":7}").Compile(out var errors));
            Assert.Contains("the block diagram could not be read", Assert.Single(errors).InEnglish());
            const string text = "{\"Declarations\":\"VAR A : BOOL; B : BOOL; END_VAR\",\"Networks\":[{\"Blocks\":[{\"Id\":\"a\",\"Kind\":\"in\",\"Name\":\"A\"},{\"Id\":\"b\",\"Kind\":\"out\",\"Name\":\"B\"}],\"Links\":[{\"From\":\"a\",\"Output\":\"OUT\",\"To\":\"b\",\"Input\":\"IN\"}]}]}";
            Assert.NotNull(FbdProgram.Load(text).Compile(out errors));
            Assert.Null(FbdProgram.Load(text.Replace("\"From\":\"a\"", "\"From\":\"c\"")).Compile(out errors));
            Assert.Contains("no output 'c.OUT'", Assert.Single(errors).InEnglish());
            Assert.Null(FbdProgram.Load(text.Replace("\"Id\":\"b\"", "\"Id\":\"a\"")).Compile(out errors));
            Assert.Contains("2 blocks of the id 'a'", Assert.Single(errors).InEnglish());
        }

        [Fact]
        public void AnEmptyDrawingIsAnEmptyProgram()
        {
            Assert.NotNull(LdProgram.Load("").Compile(out _));
            Assert.NotNull(FbdProgram.Load("{}").Compile(out _));
        }

        /// <summary>Any value of a drawing's file changed for another: read or refused with a reason, never an exception.</summary>
        [Fact]
        public void ADamagedDrawingIsReadOrRefused()
        {
            var ladder = new LdProgram { Declarations = "VAR\n    Start AT %IX0.0 : BOOL;\n    Motor AT %QX0.0 : BOOL;\n    Sayi : INT;\nEND_VAR" };
            ladder.Rungs.Add(new LdRung
            {
                Comment = "start", Cells =
                {
                    new LdCell { Row = 0, Col = 0, Kind = LdKind.Contact, Operand = "Start" }, new LdCell { Row = 1, Col = 0, Kind = LdKind.Contact, Operand = "Motor", LinkDown = false },
                    new LdCell { Row = 0, Col = 1, Kind = LdKind.Ton, Operand = "T1", Param = "T#1s" }, new LdCell { Row = 0, Col = 2, Kind = LdKind.Compare, Operand = "Sayi", Param = ">= 0" },
                    new LdCell { Row = 0, Col = 7, Kind = LdKind.Coil, Operand = "Motor" }
                }
            });
            var fbd = new FbdProgram { Declarations = ladder.Declarations };
            var net = new FbdNetwork { Comment = "one" };
            fbd.Networks.Add(net);
            var a = fbd.Add(net, "in", name: "Start");
            var t = fbd.Add(net, "TON", name: "T1", value: "T#1s");
            var o = fbd.Add(net, "out", name: "Motor");
            fbd.Connect(net, a.Id, "OUT", t.Id, "IN");
            fbd.Connect(net, t.Id, "Q", o.Id, "IN");
            Assert.NotNull(ladder.Compile(out _));
            Assert.NotNull(fbd.Compile(out _));

            string[] others = { "null", "true", "-3", "2147483647", "1e300", "\"\"", "\"Wire\"", "\"a.b\"", "\"*) END_VAR\"", "[]", "{}", "[null]", "\"'\"" };
            int trials = 3000 * (int.TryParse(Environment.GetEnvironmentVariable("HUNT"), out int hunt) ? hunt : 1);
            for (int seed = 0; seed < trials; seed++)
            {
                var r = new Random(seed);
                bool drawn = seed % 2 == 0;
                var json = JsonNode.Parse(drawn ? ladder.Save() : fbd.Save())!;
                for (int n = r.Next(1, 4); n > 0; n--)
                {
                    var places = new List<(JsonNode Of, string? Key, int At)>();
                    void Walk(JsonNode? at)
                    {
                        if (at is JsonObject ob)
                            foreach (var kv in ob) { places.Add((ob, kv.Key, 0)); Walk(kv.Value); }
                        else if (at is JsonArray ar)
                            for (int i = 0; i < ar.Count; i++) { places.Add((ar, null, i)); Walk(ar[i]); }
                    }

                    Walk(json);
                    if (places.Count == 0) break;
                    var (of, key, index) = places[r.Next(places.Count)];
                    var value = JsonNode.Parse(others[r.Next(others.Length)]);
                    if (key != null) ((JsonObject)of)[key] = value;
                    else if (r.Next(2) == 0) ((JsonArray)of)[index] = value;
                    else ((JsonArray)of).Add(((JsonArray)of)[index]?.DeepClone());
                }

                string text = json.ToJsonString();
                var why = Record.Exception(() =>
                {
                    StProgram? program = drawn ? LdProgram.Load(text).Compile(out var errors) : FbdProgram.Load(text).Compile(out errors);
                    Assert.True(program != null || errors.Count > 0, "neither built nor refused");
                    if (drawn) PlcPlot.Ladder(LdProgram.Load(text));
                    else PlcPlot.Fbd(FbdProgram.Load(text));
                });
                Assert.True(why == null, "seed " + seed + ": " + why + "\n" + text);
            }
        }
    }
}
