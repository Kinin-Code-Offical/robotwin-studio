using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[plc-ariza] Where a drawn program's error or fault is told to be, and what a restart and a download leave behind.</summary>
    public class PlcFaultPlaceTests
    {
        private static LdCell Cell(LdKind kind, int col, string operand, string param = "") => new LdCell { Kind = kind, Row = 0, Col = col, Operand = operand, Param = param };

        private static LdProgram Ladder(string declarations, params LdCell[][] rungs)
        {
            var ld = new LdProgram { Declarations = declarations };
            foreach (var cells in rungs)
            {
                var rung = new LdRung();
                rung.Cells.AddRange(cells);
                ld.Rungs.Add(rung);
            }

            return ld;
        }

        [Fact]
        public void ALaddersFaultSaysItsRung()
        {
            var ld = Ladder("VAR\n N : INT := 5; Z : INT;\n A, B : BOOL;\nEND_VAR",
                new[] { Cell(LdKind.Contact, 0, "A"), Cell(LdKind.Coil, 1, "B") },
                new[] { Cell(LdKind.Compare, 0, "N", "> N / Z"), Cell(LdKind.Coil, 1, "A") });
            var p = ld.Compile(out var errors);
            Assert.True(p != null, string.Join("\n", errors));
            Assert.False(p!.Scan(10));
            Assert.Equal(("Rung 2: division by zero.", "2. basamak: sıfıra bölme."), (p.FaultEnglish, p.Fault));
        }

        [Fact]
        public void ALaddersCompileErrorSaysItsRung()
        {
            var ld = Ladder("VAR\n A, B : BOOL;\nEND_VAR",
                new[] { Cell(LdKind.Contact, 0, "A"), Cell(LdKind.Coil, 1, "B") },
                new[] { Cell(LdKind.Contact, 0, "Missing"), Cell(LdKind.Coil, 1, "A") });
            Assert.Null(ld.Compile(out var errors));
            var e = errors.Single();
            Assert.Equal(2, e.Line);
            Assert.StartsWith("Rung 2: ", e.InEnglish());
            Assert.StartsWith("2. basamak: ", e.ToString());
        }

        [Fact]
        public void ADiagramsFaultSaysItsNetworkAndBlock()
        {
            var fbd = new FbdProgram { Declarations = "\n\nVAR\n N : INT := 5; Z, Out : INT;\nEND_VAR" };
            fbd.Networks.Clear();
            fbd.Networks.Add(new FbdNetwork());
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var div = fbd.Add(net, "DIV");
            fbd.Connect(net, fbd.Add(net, "in", 0, 0, "N").Id, "OUT", div.Id, "IN1");
            fbd.Connect(net, fbd.Add(net, "in", 0, 0, "Z").Id, "OUT", div.Id, "IN2");
            fbd.Connect(net, div.Id, "OUT", fbd.Add(net, "out", 0, 0, "Out").Id, "IN");
            var p = fbd.Compile(out var errors);
            Assert.True(p != null, string.Join("\n", errors));
            Assert.False(p!.Scan(10));
            Assert.Equal($"Network 2, '{div.Id}': division by zero.", p.FaultEnglish);
        }

        /// <summary>The declarations are the user's own lines: an error in them says its line, blank ones before it counted.</summary>
        [Fact]
        public void AnErrorInTheDeclarationsSaysItsLine()
        {
            Assert.Null(Ladder("\n\nVAR\n A : BOOL;\n B : BOOLE;\nEND_VAR", new[] { Cell(LdKind.Contact, 0, "A"), Cell(LdKind.Coil, 1, "A") }).Compile(out var errors));
            Assert.StartsWith("line 5: ", errors.Single().InEnglish());
        }

        [Fact]
        public void ALoopThatDoesNotEndSaysItsLine()
        {
            var p = StProgram.Compile("VAR\n N : INT;\nEND_VAR\nN := 1;\nWHILE TRUE DO N := 2; END_WHILE;", out _)!;
            Assert.False(p.Scan(10));
            Assert.StartsWith("Line 5: a loop does not end", p.FaultEnglish);
        }

        [Fact]
        public void ALaddersTimerDeclaredBesideAnotherVariableIsDeclaredOnce()
        {
            var ld = Ladder("VAR Go : BOOL; Wait : TON; Done : BOOL; END_VAR",
                new[] { Cell(LdKind.Contact, 0, "Go"), Cell(LdKind.Ton, 1, "Wait", "T#20ms"), Cell(LdKind.Coil, 2, "Done") });
            var p = ld.Compile(out var errors);
            Assert.True(p != null, string.Join("\n", errors));
            p!.Write("Go", 1);
            for (int i = 0; i < 4; i++) Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal(1, p.Read("Done"));
        }

        /// <summary>A station of two steps, 50 ms and 150 ms: a restart in the middle of one counts neither it nor its cycle.</summary>
        [Fact]
        public void ARestartBreaksTheCycleOffAndADownloadStartsTheTimesAfresh()
        {
            const string station = "VAR\n Adim : INT; Left AT %MW2 : INT := 4; T : INT;\nEND_VAR\nT := T + 1;\nCASE Adim OF\n0: IF T >= 5 THEN Adim := 1; T := 0; END_IF;\n1: IF T >= 15 THEN Adim := 0; T := 0; Left := Left - 1; END_IF;\nEND_CASE;";
            var w = new WorldDocument();
            var plc = w.AddComponent(PartLibrary.Default, "plc-st-8di8do", new WorldPose());
            plc.Parameters["program"] = station;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var m = r.Physics!.PlcOf(plc.Id)!;
            r.Step(0.55);   // two whole cycles, and into the third's second step
            Assert.Equal(2, m.Cycles.Count);
            Assert.Equal(2, (int)m.Program!.Memory[2]);
            r.Physics.RestartPlc(plc.Id);
            Assert.Equal(4, (int)m.Program.Memory[2]);
            r.Step(0.5);
            Assert.Equal(4, m.Cycles.Count);
            Assert.All(m.Cycles, c => Assert.InRange(c, 0.189, 0.211));   // the first after a start is timed from its first scan's end
            Assert.All(m.Steps.Values, s => Assert.InRange(s.Seconds / s.Visits, 0.04, 0.151));

            Assert.Empty(r.Physics.LoadPlcProgram(plc.Id, "VAR\n Adim : INT := 7;\nEND_VAR\n;"));
            r.Step(0.05);
            Assert.Equal((0, 0, 7.0), (m.Cycles.Count, m.Steps.Count, m.CurrentStep));
        }
    }
}
