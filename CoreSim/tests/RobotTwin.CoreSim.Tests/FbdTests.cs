using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [plc-fbd] The function block diagram: a seal-in through an SR block, a timer's delay and its elapsed time read off
    /// its link while it runs, a comparison and arithmetic on a memory word, typed links that refuse a wrong one, and a
    /// world's PLC that runs its FBD.
    /// </summary>
    public class FbdTests
    {
        private readonly ITestOutputHelper _out;

        public FbdTests(ITestOutputHelper output) => _out = output;

        private StProgram Compile(FbdProgram fbd)
        {
            _out.WriteLine(fbd.ToStructuredText(out _));
            var p = fbd.Compile(out var errors);
            Assert.True(p != null, string.Join("\n", errors.Select(e => e.ToString())));
            return p!;
        }

        /// <summary>Start / stop through SR, and a 200 ms TON from the motor to a lamp.</summary>
        private static FbdProgram StartStop()
        {
            var fbd = new FbdProgram { Declarations = "VAR\n Start AT %IX0.0 : BOOL;\n Stop AT %IX0.1 : BOOL;\n Motor AT %QX0.0 : BOOL;\n Lamba AT %QX0.1 : BOOL;\nEND_VAR" };
            var seal = new FbdNetwork { Comment = "Mühürlü start / stop" };
            fbd.Networks.Add(seal);
            var start = fbd.Add(seal, "in", 0, 0, "Start");
            var stop = fbd.Add(seal, "in", 0, 80, "Stop");
            var sr = fbd.Add(seal, "SR", 240, 20, "M1");
            var motor = fbd.Add(seal, "out", 480, 20, "Motor");
            fbd.Connect(seal, start.Id, "OUT", sr.Id, "S1");
            fbd.Connect(seal, stop.Id, "OUT", sr.Id, "R");
            fbd.Connect(seal, sr.Id, "Q1", motor.Id, "IN");
            var timer = new FbdNetwork { Comment = "Motor 200 ms çalışınca lamba" };
            fbd.Networks.Add(timer);
            var m = fbd.Add(timer, "in", 0, 0, "Motor");
            var ton = fbd.Add(timer, "TON", 240, 0, "T1", "T#200ms");
            var lamp = fbd.Add(timer, "out", 480, 0, "Lamba");
            fbd.Connect(timer, m.Id, "OUT", ton.Id, "IN");
            fbd.Connect(timer, ton.Id, "Q", lamp.Id, "IN");
            return fbd;
        }

        [Fact]
        public void ASealInThroughSrAndATimerRunAsTheyDraw()
        {
            var p = Compile(StartStop());
            p.Scan(10);
            Assert.False(p.Outputs[0]);
            p.Inputs[0] = true;   // Start
            p.Scan(10);
            Assert.True(p.Outputs[0]);
            p.Inputs[0] = false;   // let go: SR holds it
            for (int i = 0; i < 18; i++) p.Scan(10);
            Assert.False(p.Outputs[1]);   // 190 ms after the scan that saw Start
            p.Scan(10);
            p.Scan(10);
            Assert.True(p.Outputs[1]);
            p.Inputs[1] = true;   // Stop
            p.Scan(10);
            Assert.False(p.Outputs[0]);
            p.Inputs[1] = false;
            p.Scan(10);
            Assert.False(p.Outputs[0]);
            Assert.False(p.Outputs[1]);
        }

        [Fact]
        public void ALinksValueIsReadWhileItRuns()
        {
            // the timer's ET goes on to a written TIME variable, so its link has a hidden variable to read
            var fbd = StartStop();
            fbd.Declarations = fbd.Declarations.Replace("END_VAR", " Gecen : TIME;\nEND_VAR");
            var timer = fbd.Networks[1];
            var et = fbd.Add(timer, "out", 480, 100, "Gecen");
            var ton = timer.Blocks.First(b => b.Kind == "TON");
            fbd.Connect(timer, ton.Id, "ET", et.Id, "IN");
            var p = Compile(fbd);
            p.Inputs[0] = true;
            p.Scan(10);
            for (int i = 0; i < 10; i++) p.Scan(10);
            double hidden = p.Read(FbdProgram.Hidden(1, ton.Id, "ET"));
            Assert.Equal(100, hidden, 0);   // ms, as TIME is kept
            Assert.Equal(hidden, p.Read("Gecen"));
            Assert.Equal(1, p.Read(FbdProgram.Hidden(0, timer.Blocks.Count > 0 ? fbd.Networks[0].Blocks.First(b => b.Kind == "SR").Id : "", "Q1")));
        }

        [Fact]
        public void ComparisonsAndArithmeticWorkOnAMemoryWord()
        {
            var fbd = new FbdProgram { Declarations = "VAR\n Seviye AT %MW0 : INT;\n Hedef AT %MW1 : INT;\n Alarm AT %QX0.2 : BOOL;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var level = fbd.Add(net, "in", 0, 0, "Seviye");
            var fifty = fbd.Add(net, "const", 0, 80, value: "50");
            var ge = fbd.Add(net, "GE", 240, 0);
            var alarm = fbd.Add(net, "out", 480, 0, "Alarm");
            var five = fbd.Add(net, "const", 0, 160, value: "5");
            var add = fbd.Add(net, "ADD", 240, 120);
            var lim = fbd.Add(net, "LIMIT", 360, 120);
            var lo = fbd.Add(net, "const", 240, 220, value: "0");
            var hi = fbd.Add(net, "const", 240, 280, value: "60");
            var target = fbd.Add(net, "out", 480, 120, "Hedef");
            fbd.Connect(net, level.Id, "OUT", ge.Id, "IN1");
            fbd.Connect(net, fifty.Id, "OUT", ge.Id, "IN2");
            fbd.Connect(net, ge.Id, "OUT", alarm.Id, "IN");
            fbd.Connect(net, level.Id, "OUT", add.Id, "IN1");
            fbd.Connect(net, five.Id, "OUT", add.Id, "IN2");
            fbd.Connect(net, lo.Id, "OUT", lim.Id, "MN");
            fbd.Connect(net, add.Id, "OUT", lim.Id, "IN");
            fbd.Connect(net, hi.Id, "OUT", lim.Id, "MX");
            fbd.Connect(net, lim.Id, "OUT", target.Id, "IN");
            var p = Compile(fbd);
            p.Memory[0] = 30;
            p.Scan(10);
            Assert.False(p.Outputs[2]);
            Assert.Equal(35, p.Memory[1]);
            p.Memory[0] = 58;
            p.Scan(10);
            Assert.True(p.Outputs[2]);
            Assert.Equal(60, p.Memory[1]);   // 63 limited to 60
        }

        [Fact]
        public void WrongLinksAreRefusedAndGapsAreNamed()
        {
            var fbd = StartStop();
            var net = fbd.Networks[1];
            var ton = net.Blocks.First(b => b.Kind == "TON");
            var and = fbd.Add(net, "AND", 400, 200);
            Assert.Contains("bağlanmaz", Assert.Throws<ToldException>(() => fbd.Connect(net, ton.Id, "ET", and.Id, "IN1")).Message);   // a TIME is not a BOOL
            Assert.Contains("geri besleme", Assert.Throws<ToldException>(() => fbd.Connect(net, ton.Id, "Q", ton.Id, "IN")).Message);
            Assert.Contains("bağlanmaz", Assert.Throws<ToldException>(() => fbd.Connect(net, net.Blocks.First(b => b.Kind == "in").Id, "OUT", ton.Id, "PT")).Message);   // Motor is a BOOL
            fbd.Connect(net, ton.Id, "Q", and.Id, "IN1");
            Assert.Null(fbd.Compile(out var errors));
            Assert.Contains(errors, e => e.Message.Contains(and.Id) && e.Message.Contains("IN2"));
            Assert.All(errors, e => StructuredTextTests.InBothLanguages(e, "Network "));
            // a PT left unlinked without a value
            ton.Value = "";
            fbd.ToStructuredText(out var problems);
            Assert.Contains(problems, e => e.Message.Contains("PT"));
            // saved and read back as the PLC keeps it
            var again = FbdProgram.Load(fbd.Save());
            Assert.Equal(2, again.Networks.Count);
            Assert.Equal(fbd.Networks[1].Links.Count, again.Networks[1].Links.Count);
        }

        [Fact]
        public void AWorldsPlcRunsItsFbd()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument { Title = "FBD" };
            var plc = w.AddComponent(lib, CellParts.PlcId, new WorldPose());
            plc.Name = "PLC";
            plc.Parameters["language"] = CellParts.PlcFbd;
            var fbd = StartStop();
            fbd.Declarations = fbd.Declarations.Replace("Start AT %IX0.0 : BOOL;", "Start : BOOL := TRUE;");   // started from the panel
            plc.Parameters["fbd"] = fbd.Save();
            Assert.NotNull(HmiCheck.Compile(plc, out var errors));
            Assert.Empty(errors);
            using var runner = new Automation.WorldRunner(w, new Automation.RunnerOptions { Firmware = false });
            runner.Step(0.5);
            var program = runner.Physics!.PlcOf(plc.Id)!.Program!;
            Assert.Equal(1, program.Read("Motor"));
            Assert.Equal(1, program.Read("Lamba"));   // 200 ms after it started
        }
    }
}
