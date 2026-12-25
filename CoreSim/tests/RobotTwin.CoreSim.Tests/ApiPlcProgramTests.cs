using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[plc-api] A PLC programmed through the API: its program read, loaded while the world runs, refused when it does not build.</summary>
    public class ApiPlcProgramTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonObject Refused(ApiSession s, string method, string paramsJson)
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] != null, method + " was taken: " + r["result"]?.ToJsonString());
            return r["error"]!.AsObject();
        }

        private static (ApiSession Session, string Id) WithPlc(Action<WorldObject>? set = null)
        {
            var s = new ApiSession();
            var w = new WorldDocument();
            var plc = w.AddComponent(Design.PartLibrary.Default, "plc-st-8di8do", new WorldPose());
            set?.Invoke(plc);
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() }.ToJsonString());
            return (s, plc.Id);
        }

        private static JsonNode Load(ApiSession s, string id, string fields) => Ok(s, "plc.load", "{\"id\":\"" + id + "\"," + fields + "}");

        private static JsonNode Program(ApiSession s, string id) => Ok(s, "plc.program", "{\"id\":\"" + id + "\"}");

        private static JsonNode State(ApiSession s, string id) => Ok(s, "plc.get", "{\"id\":\"" + id + "\"}");

        private const string Table = "\"variables\":[{\"name\":\"Start\",\"location\":\"%MX1.0\"},{\"name\":\"Stop\",\"location\":\"%MX1.1\"},{\"name\":\"Motor\",\"location\":\"%QX0.0\",\"comment\":\"the pump\"},"
            + "{\"name\":\"Gec\",\"type\":\"TON\"},{\"name\":\"Hazir\",\"location\":\"%QX0.1\"}]";

        /// <summary>A start-stop circuit with a delayed lamp, in the three languages.</summary>
        private static readonly Dictionary<string, string> Same = new Dictionary<string, string>
        {
            ["st"] = "\"text\":\"Motor := (Start OR Motor) AND NOT Stop;\\nGec(IN := Motor, PT := T#50ms);\\nHazir := Gec.Q;\\n\"",
            ["ladder"] = "\"rungs\":[{\"comment\":\"start, stop\",\"cells\":[{\"kind\":\"contact\",\"operand\":\"Start\",\"link_down\":true},{\"kind\":\"contact\",\"operand\":\"Motor\",\"row\":1},{\"kind\":\"contact_not\",\"operand\":\"Stop\"},{\"kind\":\"coil\",\"operand\":\"Motor\"}]},"
                + "{\"cells\":[{\"kind\":\"contact\",\"operand\":\"Motor\"},{\"kind\":\"ton\",\"operand\":\"Gec\",\"param\":\"T#50ms\"},{\"kind\":\"coil\",\"operand\":\"Hazir\"}]}]",
            ["fbd"] = "\"networks\":[{\"blocks\":[{\"id\":\"s\",\"kind\":\"in\",\"name\":\"Start\"},{\"id\":\"m\",\"kind\":\"in\",\"name\":\"Motor\"},{\"id\":\"p\",\"kind\":\"in\",\"name\":\"Stop\"},{\"id\":\"or\",\"kind\":\"or\"},{\"id\":\"n\",\"kind\":\"NOT\"},{\"id\":\"a\",\"kind\":\"AND\"},{\"id\":\"o\",\"kind\":\"out\",\"name\":\"Motor\"}],"
                + "\"links\":[{\"from\":\"s\",\"to\":\"or\",\"input\":\"IN1\"},{\"from\":\"m\",\"to\":\"or\",\"input\":\"IN2\"},{\"from\":\"p\",\"to\":\"n\"},{\"from\":\"or\",\"to\":\"a\",\"input\":\"IN1\"},{\"from\":\"n\",\"to\":\"a\",\"input\":\"IN2\"},{\"from\":\"a\",\"to\":\"o\"}]},"
                + "{\"blocks\":[{\"id\":\"m\",\"kind\":\"in\",\"name\":\"Motor\"},{\"id\":\"t\",\"kind\":\"TON\",\"name\":\"Gec\",\"value\":\"T#50ms\"},{\"id\":\"h\",\"kind\":\"out\",\"name\":\"Hazir\"}],\"links\":[{\"from\":\"m\",\"to\":\"t\"},{\"from\":\"t\",\"to\":\"h\"}]}]",
        };

        [Theory]
        [InlineData("st")]
        [InlineData("ladder")]
        [InlineData("fbd")]
        public void OneLogicRunsTheSameInEveryLanguage(string language)
        {
            var (s, id) = WithPlc();
            using (s)
            {
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
                double time = (double)Ok(s, "sim.status")["time"]!;
                var loaded = Load(s, id, Table + "," + Same[language]);
                Assert.Equal((language, true, true, true), ((string)loaded["language"]!, (bool)loaded["builds"]!, (bool)loaded["loaded"]!, (bool)loaded["running"]!));
                Assert.Equal(time, (double)Ok(s, "sim.status")["time"]!);   // the world went on

                var seen = new List<(bool, bool)>();
                void Step(int n)
                {
                    Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":" + n + "}");
                    var v = State(s, id)["variables"]!;
                    seen.Add(((bool)v["MOTOR"]!, (bool)v["HAZIR"]!));
                }

                void Put(string name, bool on) => Ok(s, "plc.set", "{\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"value\":" + (on ? "true" : "false") + "}");
                Step(2);
                Put("Start", true);
                Step(2);
                Put("Start", false);
                Step(10);
                Put("Stop", true);
                Step(2);
                Assert.Equal(new[] { (false, false), (true, false), (true, true), (false, false) }, seen);

                // what is read can be written back, and is then the same
                var read = Program(s, id);
                Assert.Empty((JsonArray)read["problems"]!);
                Assert.Equal(new[] { "Start", "Stop", "Motor", "Gec", "Hazir" }, ((JsonArray)read["variables"]!).Select(v => (string)v!["name"]!));
                Assert.Equal("the pump", (string)read["variables"]![2]!["comment"]!);
                var again = (JsonObject)read.DeepClone();
                foreach (var key in new[] { "name", "builds", "problems" }) again.Remove(key);
                Ok(s, "plc.load", again.ToJsonString());
                Assert.Equal(read.ToJsonString(), Program(s, id).ToJsonString());
            }
        }

        [Fact]
        public void AProgramThatDoesNotBuildChangesNothing()
        {
            var (s, id) = WithPlc();
            using (s)
            {
                Load(s, id, Table + "," + Same["st"]);
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
                string before = Program(s, id).ToJsonString();
                long scans = (long)State(s, id)["scans"]!;
                var error = Refused(s, "plc.load", "{\"id\":\"" + id + "\",\"text\":\"VAR A : BOOL; END_VAR\\nA := B;\\nC := A;\"}");
                Assert.Equal("plc_build_failed", (string)error["data"]!["reason"]!);
                Assert.Contains("line 2: 'B' is not declared", (string)error["message"]!);
                var dry = Load(s, id, "\"text\":\"VAR A : BOOL; END_VAR\\nA := B;\",\"dry_run\":true");
                Assert.Equal((false, false, 2), ((bool)dry["builds"]!, (bool)dry["loaded"]!, (int)dry["problems"]![0]!["line"]!));
                var rung = Load(s, id, "\"rungs\":[{\"cells\":[{\"kind\":\"contact\"},{\"kind\":\"coil\",\"operand\":\"Motor\"}]}],\"dry_run\":true");
                Assert.Equal(1, (int)rung["problems"]![0]!["rung"]!);
                Assert.False((bool)rung["loaded"]!);
                Assert.Equal(before, Program(s, id).ToJsonString());
                Assert.Equal(scans, (long)State(s, id)["scans"]!);
                Assert.Null(State(s, id)["fault"]);
            }
        }

        [Fact]
        public void WhatIsNotGivenStays()
        {
            var (s, id) = WithPlc();
            using (s)
            {
                Load(s, id, Table + "," + Same["ladder"]);
                var before = Program(s, id);
                var table = (JsonArray)before["variables"]!.DeepClone();
                table.Add(new JsonObject { ["name"] = "Sayi", ["type"] = "INT", ["initial"] = 5, ["location"] = "%MW9" });
                Load(s, id, "\"variables\":" + table.ToJsonString());
                var after = Program(s, id);
                Assert.Equal(before["rungs"]!.ToJsonString(), after["rungs"]!.ToJsonString());
                Assert.Equal(((string)before["declarations"]!).Replace("END_VAR", "    Sayi AT %MW9 : INT := 5;\nEND_VAR"), (string)after["declarations"]!);
                Assert.Equal(5, (double)State(s, id)["variables"]!["SAYI"]!);

                // the coil went to its column, the places before it are wire
                Assert.Equal(new[] { "contact", "contact_not", "wire", "wire", "wire", "wire", "wire", "coil", "contact" }, ((JsonArray)after["rungs"]![0]!["cells"]!).Select(c => (string)c!["kind"]!));
            }
        }

        /// <summary>The world the program was loaded into: saved, reset, taken back and brought back with it.</summary>
        [Fact]
        public void TheProgramIsTheWorldsFromThenOn()
        {
            var (s, id) = WithPlc();
            using (s)
            {
                string first = Program(s, id).ToJsonString();
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":3}");
                Load(s, id, "\"text\":\"VAR N AT %MW0 : INT; END_VAR\\nN := N + 1;\"");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
                string mine = Program(s, id).ToJsonString(), now = State(s, id)["variables"]!.ToJsonString();
                string shot = (string)Ok(s, "sim.snapshot")["id"]!, point = (string)Ok(s, "sim.checkpoint")["id"]!;

                Load(s, id, "\"text\":\"VAR M : INT; END_VAR\\nM := 7;\"");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
                Ok(s, "sim.checkpoint_restore", "{\"id\":\"" + point + "\"}");
                Assert.Equal((mine, now), (Program(s, id).ToJsonString(), State(s, id)["variables"]!.ToJsonString()));
                Load(s, id, "\"text\":\"VAR M : INT; END_VAR\\nM := 7;\"");
                Ok(s, "sim.restore", "{\"id\":\"" + shot + "\"}");
                Assert.Equal((mine, now), (Program(s, id).ToJsonString(), State(s, id)["variables"]!.ToJsonString()));

                Ok(s, "world.reset");
                Assert.Equal(mine, Program(s, id).ToJsonString());
                Ok(s, "edit.undo");
                Assert.Equal(first, Program(s, id).ToJsonString());
                Ok(s, "edit.redo");
                Assert.Equal(mine, Program(s, id).ToJsonString());
            }
        }

        [Fact]
        public void AStoppedPlcIsStartedAgain()
        {
            var (s, id) = WithPlc();
            using (s)
            {
                Load(s, id, "\"text\":\"VAR D AT %MW0 : INT := 1; N : INT; END_VAR\\nN := 10 / D;\"");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":3}");
                Ok(s, "plc.set", "{\"id\":\"" + id + "\",\"name\":\"D\",\"value\":0}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":3}");
                Assert.False((bool)State(s, id)["running"]!);
                var again = Ok(s, "plc.restart", "{\"id\":\"" + id + "\"}");
                Assert.True((bool)again["running"]!);
                Assert.Null(again["fault"]);
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":3}");
                Assert.Equal(10, (double)State(s, id)["variables"]!["N"]!);
            }

            (s, id) = WithPlc(o => o.Parameters["program"] = "A := ;");
            using (s)
            {
                Assert.Equal("no_program", (string)Refused(s, "plc.restart", "{\"id\":\"" + id + "\"}")["data"]!["reason"]!);
                Assert.False((bool)Program(s, id)["builds"]!);
                Assert.True((bool)Load(s, id, "\"text\":\"VAR A : INT; END_VAR\\nA := 1;\"")["running"]!);
            }
        }

        [Theory]
        [InlineData("\"language\":\"il\"", "language")]
        [InlineData("\"language\":\"fbd\",\"text\":\"\"", "text")]
        [InlineData("\"text\":\" \"", "text")]
        [InlineData("\"text\":\"\",\"rungs\":[]", "rungs")]
        [InlineData("\"language\":\"st\",\"declarations\":\"VAR END_VAR\"", "declarations")]
        [InlineData("\"rungs\":[{\"cells\":[{\"kind\":\"kontak\"}]}]", "kind")]
        [InlineData("\"rungs\":[{\"cells\":[{\"kind\":\"contact\",\"operand\":\"A\",\"colum\":3}]}]", "rungs[0].cells[0].colum")]
        [InlineData("\"rungs\":[{\"cells\":[{\"kind\":\"wire\",\"col\":1},{\"kind\":\"wire\",\"col\":1}]}]", "col")]
        [InlineData("\"rungs\":[{\"cells\":[{\"kind\":\"wire\",\"col\":6},{\"kind\":\"wire\"}]}]", "col")]
        [InlineData("\"rungs\":[{\"cells\":[{\"kind\":\"wire\",\"row\":5000}]}]", "row")]
        [InlineData("\"networks\":[{\"blocks\":[{\"id\":\"a\",\"kind\":\"TOON\"}]}]", "kind")]
        [InlineData("\"networks\":[{\"blocks\":[{\"id\":\"a\",\"kind\":\"in\"},{\"id\":\"a\",\"kind\":\"in\"}]}]", "id")]
        [InlineData("\"networks\":[{\"blocks\":[{\"id\":\"a\",\"kind\":\"const\",\"value\":\"T#1s\"},{\"id\":\"b\",\"kind\":\"NOT\"}],\"links\":[{\"from\":\"a\",\"to\":\"b\"}]}]", "input")]
        [InlineData("\"networks\":[{\"blocks\":[{\"id\":\"a\",\"kind\":\"NOT\"},{\"id\":\"b\",\"kind\":\"NOT\"}],\"links\":[{\"from\":\"a\",\"to\":\"b\"},{\"from\":\"b\",\"to\":\"a\"}]}]", "input")]
        [InlineData("\"networks\":[{\"blocks\":[{\"id\":\"a\",\"kind\":\"NOT\"},{\"id\":\"b\",\"kind\":\"AND\"}],\"links\":[{\"from\":\"a\",\"to\":\"b\"}]}]", "input")]
        [InlineData("\"variables\":[{\"name\":\"2x\"}]", "name")]
        [InlineData("\"variables\":[{\"name\":\"x\",\"type\":\"INT; y : INT\"}]", "name")]
        [InlineData("\"variables\":[{\"name\":\"x\",\"section\":\"VAR_CONSTANT\"}]", "section")]
        [InlineData("\"variables\":[{\"name\":\"x\"},{\"name\":\"X\"}]", "variables")]
        public void AWrongFieldIsNamed(string fields, string param)
        {
            var (s, id) = WithPlc();
            using (s)
            {
                string before = Program(s, id).ToJsonString();
                Assert.Equal(param, (string?)Refused(s, "plc.load", "{\"id\":\"" + id + "\"," + fields + "}")["data"]!["param"]);
                Assert.Equal(before, Program(s, id).ToJsonString());
            }
        }

        [Fact]
        public void ADrawingThatCannotBeReadIsNotWrittenOver()
        {
            var (s, id) = WithPlc(o => (o.Parameters["language"], o.Parameters["ladder"]) = ("Merdiven", "{\"Rungs\":7}"));
            using (s)
            {
                Assert.Contains("could not be read", (string)Program(s, id)["problems"]![0]!["message"]!);
                Assert.Contains("give its rungs", (string)Refused(s, "plc.load", "{\"id\":\"" + id + "\"," + Table + "}")["message"]!);
                Assert.True((bool)Load(s, id, Table + "," + Same["ladder"])["running"]!);
            }
        }

        [Fact]
        public void APanelElementLeftWithoutItsVariableIsSaid()
        {
            var (s, id) = WithPlc();
            using (s)
            {
                Load(s, id, Table + "," + Same["st"]);
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"widget\",\"kind\":\"lamp\",\"label\":\"Pump\",\"plc\":\"" + id + "\",\"variable\":\"Motor\"}]}");
                Assert.Equal("Motor", (string)Program(s, id)["variables"]![2]!["name"]!);   // the edit built the world again with the program loaded
                Assert.Null(Load(s, id, "\"dry_run\":true")["warnings"]);
                Assert.Contains("Motor", (string)Load(s, id, "\"text\":\"VAR Pompa AT %QX0.0 : BOOL; END_VAR\\nPompa := TRUE;\"")["warnings"]![0]!);
            }
        }

        [Fact]
        public void TheBlocksOfADiagramAreListed()
        {
            using var s = new ApiSession();
            var all = Ok(s, "plc.blocks");
            Assert.Equal(FbdProgram.Kinds.Select(k => k.Key), ((JsonArray)all["blocks"]!).Select(b => (string)b!["kind"]!));
            var ton = ((JsonArray)all["blocks"]!).Single(b => (string?)b!["kind"] == "TON")!;
            Assert.Equal(("IN", true, "PT", "value"), ((string)ton["inputs"]![0]!["name"]!, (bool)ton["inputs"]![0]!["needed"]!, (string)ton["inputs"]![1]!["name"]!, (string)ton["inputs"]![1]!["default"]!));
            Assert.Equal(Enum.GetValues(typeof(LdKind)).Length, ((JsonArray)all["cells"]!).Count);
        }

        /// <summary>Random ladders and diagrams, as the editors save them: read and loaded back they are the same program, and new blocks lie on no other.</summary>
        [Fact]
        public void WhatIsReadIsWrittenBackTheSame()
        {
            int trials = 60 * (int.TryParse(Environment.GetEnvironmentVariable("HUNT"), out int hunt) ? hunt : 1);
            const string vars = "VAR\n    A AT %MX1.0 : BOOL;\n    B AT %MX1.1 : BOOL; (* iki *)\n    N AT %MW2 : INT := 3;\n    Q1 AT %QX0.0 : BOOL;\n    Q2 AT %QX0.1 : BOOL;\nEND_VAR";
            string[] bools = { "A", "B", "Q1", "NOT A" };
            for (int seed = 0; seed < trials; seed++)
            {
                var r = new Random(seed);
                string key, saved;
                if (seed % 2 == 0)
                {
                    var ld = new LdProgram { Declarations = vars };
                    for (int k = r.Next(1, 5); k > 0; k--)
                    {
                        var rung = new LdRung { Comment = r.Next(3) == 0 ? "basamak *) \"x\"" : "" };
                        int rows = r.Next(1, 4);
                        for (int row = 0; row < rows; row++)
                        {
                            for (int col = 0; col < LdProgram.CoilColumn; col++)
                            {
                                var kind = r.Next(6) switch { 0 => LdKind.Contact, 1 => LdKind.ContactNot, 2 => LdKind.Ton, 3 => LdKind.Compare, 4 => LdKind.ContactRise, _ => LdKind.Wire };
                                rung.Cells.Add(new LdCell
                                {
                                    Row = row, Col = col, Kind = kind, Operand = kind == LdKind.Wire ? "" : kind == LdKind.Ton ? "T" + k + row + col : kind == LdKind.Compare ? "N" : bools[r.Next(3)],
                                    Param = kind == LdKind.Ton ? "T#" + r.Next(1, 9) + "0ms" : kind == LdKind.Compare ? "> " + r.Next(5) : "", LinkDown = row + 1 < rows && r.Next(5) == 0,
                                });
                            }

                            if (row == 0 || r.Next(2) == 0) rung.Cells.Add(new LdCell { Row = row, Col = LdProgram.CoilColumn, Kind = r.Next(2) == 0 ? LdKind.Coil : LdKind.Set, Operand = r.Next(2) == 0 ? "Q1" : "Q2" });
                        }

                        ld.Rungs.Add(rung);
                    }

                    (key, saved) = ("ladder", ld.Save());
                }
                else
                {
                    var fbd = new FbdProgram { Declarations = vars };
                    for (int k = r.Next(1, 4); k > 0; k--)
                    {
                        var net = new FbdNetwork { Comment = r.Next(2) == 0 ? "ağ" : "" };
                        fbd.Networks.Add(net);
                        var outs = new List<FbdBlock> { fbd.Add(net, "in", 0, 0, "A"), fbd.Add(net, "in", 0, 80.5, "B") };
                        for (int b = r.Next(1, 6); b > 0; b--)
                        {
                            var made = fbd.Add(net, new[] { "AND", "OR", "XOR", "SR", "TON", "R_TRIG" }[r.Next(6)], r.Next(900), r.Next(600));
                            foreach (var pin in FbdProgram.KindOf(made.Kind)!.Inputs.Where(i => i.Default == null).ToList())
                            {
                                var from = outs[r.Next(outs.Count)];
                                fbd.Connect(net, from.Id, FbdProgram.KindOf(from.Kind)!.Outputs[0].Key, made.Id, pin.Key);
                            }

                            outs.Add(made);
                        }

                        var last = fbd.Add(net, "out", 1200, 40, "Q1");
                        fbd.Connect(net, outs[outs.Count - 1].Id, FbdProgram.KindOf(outs[outs.Count - 1].Kind)!.Outputs[0].Key, last.Id, "IN");
                    }

                    (key, saved) = ("fbd", fbd.Save());
                }

                var (s, id) = WithPlc(o => (o.Parameters["language"], o.Parameters[key]) = (key == "fbd" ? "FBD" : "Merdiven", saved));
                using (s)
                {
                    var read = (JsonObject)Program(s, id);
                    Assert.True((bool)read["builds"]!, "seed " + seed + ": " + read["problems"]!.ToJsonString());
                    foreach (var k in new[] { "name", "builds", "problems" }) read.Remove(k);
                    Ok(s, "plc.load", read.ToJsonString());
                    string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-plc-" + Guid.NewGuid().ToString("N") + ".rwworld");
                    WorldDocument doc;
                    try
                    {
                        Ok(s, "world.save", new JsonObject { ["path"] = path }.ToJsonString());
                        doc = WorldDocument.FromBytes(System.IO.File.ReadAllBytes(path));
                    }
                    finally
                    {
                        System.IO.File.Delete(path);
                    }

                    Assert.Equal(key == "fbd" ? saved : Sorted(saved), doc.Find(id)!.Parameters[key]);

                    // the same without places: every block has one, on no other
                    if (key != "fbd") continue;
                    foreach (var b in ((JsonArray)read["networks"]!).SelectMany(n => (JsonArray)n!["blocks"]!))
                        if (r.Next(3) > 0) ((JsonObject)b!).Remove("x");
                    var placed = ((JsonArray)read["networks"]!).SelectMany((n, i) => ((JsonArray)n!["blocks"]!).Where(b => b!["x"] != null).Select(b => (i + (string)b!["id"]!, (double)b["x"]!, (double)b["y"]!))).ToList();
                    Ok(s, "plc.load", read.ToJsonString());
                    var nets = (JsonArray)Program(s, id)["networks"]!;
                    var now = nets.SelectMany((n, i) => ((JsonArray)n!["blocks"]!).Select(b => (Id: i + (string)b!["id"]!, X: (double)b["x"]!, Y: (double)b["y"]!, Net: i))).ToList();
                    foreach (var (name, x, y) in placed) Assert.Contains(now, n => (n.Id, n.X, n.Y) == (name, x, y));
                    foreach (var a in now.Where(n => placed.All(q => q.Item1 != n.Id)))
                        Assert.DoesNotContain(now, b => b.Id != a.Id && b.Net == a.Net && Math.Abs(b.X - a.X) < 150 && Math.Abs(b.Y - a.Y) < 54);
                }
            }
        }

        private static string Sorted(string ladder)
        {
            var ld = LdProgram.Load(ladder);
            foreach (var rung in ld.Rungs) rung.Cells = rung.Cells.OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            return ld.Save();
        }
    }
}
