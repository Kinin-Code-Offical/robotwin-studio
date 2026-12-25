using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[bos-uc] A pin nothing is wired to costs the circuit no steps, and tells its levels as a wired one does.</summary>
    public class FreePinTests
    {
        private const string Line = "ax=0.012 ay=-0.034 az=9.807 v=1.234 steer=-12.5\r\n";
        private const double Baud = 115200, Call = 1e-3;
        private readonly ITestOutputHelper _out;

        public FreePinTests(ITestOutputHelper output) => _out = output;

        private sealed record Sent(string Heard, int Steps, List<(double Time, bool Level)> Edges, bool Alone, double Supply);

        private static GridPoint At(SchematicPart part, string pin)
        {
            var def = PartLibrary.Default.Get(part.PartId).FindPin(pin)!;
            return part.Transform(def.X, def.Y);
        }

        /// <summary>A line of text sent from a board's pin through a circuit stepped a millisecond at a time.</summary>
        private static Sent Send(string pin, bool wired, bool split, bool probed = false)
        {
            var sch = new Schematic();
            var esp = sch.AddPart(PartLibrary.Default, "esp32-devkit-v1", new GridPoint(0, 0));
            sch.Labels.Add(new NetLabel { Name = "GND", Position = At(esp, "GND1") });
            if (wired)
            {
                var r = sch.AddPart(PartLibrary.Default, "res-220", new GridPoint(40, 0));
                r.Parameters["resistance"] = "1M";
                sch.Labels.Add(new NetLabel { Name = "TXD", Position = At(esp, pin) });
                sch.Labels.Add(new NetLabel { Name = "TXD", Position = At(r, "A") });
                sch.Labels.Add(new NetLabel { Name = "GND", Position = At(r, "B") });
            }

            var compiled = CircuitCompiler.Compile(sch, PartLibrary.Default);
            var tx = compiled.Device<DigitalPin>(esp.RefDes + "." + pin)!;
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { SplitIndependentParts = split });
            sim.Initialize(InitialState.OperatingPoint);
            if (probed) sim.LookAt(new[] { compiled.PinNode(esp.RefDes, pin) });
            var line = new UartLine(null, tx, Baud, SerialFormat.Parse("8N1"));
            var ear = new UartLine(null, null, Baud, SerialFormat.Parse("8N1"));
            tx.RecordEdges = true;
            for (int i = 0; i < 40; i++) sim.Step(Call);
            tx.TakeEdges();
            double start = sim.Time + 0.37 * Call;
            line.Send(Encoding.ASCII.GetBytes(Line), start);
            int steps = 0;
            var edges = new List<(double, bool)>();
            var heard = new StringBuilder();
            while (sim.Time < start + (Line.Length * 10 + 5) / Baud)
            {
                steps += sim.Step(Call).Substeps;
                foreach (var e in tx.TakeEdges())
                {
                    edges.Add((e.Time - start, e.Level));
                    ear.Feed(e.Time, e.Level);
                }

                Assert.Equal(edges.Count == 0 || edges[^1].Item2, tx.DigitalValue);
                foreach (var c in ear.Receive(sim.Time)) heard.Append((char)c.Value);
            }

            return new Sent(heard.ToString(), steps, edges, tx.Alone, compiled.PinVoltage(sim, esp.RefDes, "3V3"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASerialLineOnAFreePinIsHeardAndCostsNoSteps(bool split)
        {
            var free = Send("IO17", wired: false, split);
            var wired = Send("IO17", wired: true, split);
            _out.WriteLine($"{Line.Length} characters: {free.Edges.Count} edges; free {free.Steps} steps, wired {wired.Steps}");
            Assert.True(free.Alone);
            Assert.False(wired.Alone);
            Assert.Equal(Line, free.Heard);
            Assert.Equal(Line, wired.Heard);
            Assert.Equal(wired.Edges.Count, free.Edges.Count);
            for (int i = 0; i < free.Edges.Count; i++)
            {
                Assert.Equal(wired.Edges[i].Level, free.Edges[i].Level);
                Assert.InRange(free.Edges[i].Time - wired.Edges[i].Time, -2e-9, 2e-9);
            }

            Assert.True(wired.Steps > wired.Edges.Count, $"a wired line is solved edge by edge: {wired.Steps}");
            Assert.True(free.Steps < 40, $"a free pin's edges are no work: {free.Steps} steps");
            Assert.Equal(wired.Supply, free.Supply, 4);
        }

        [Fact]
        public void APinWithSomethingOfTheBoardsOwnOnItIsNotFree()
        {
            var led = Send("IO2", wired: false, split: false);   // the board's blue LED
            Assert.False(led.Alone);
            Assert.True(led.Steps > led.Edges.Count);
        }

        [Fact]
        public void AProbeOnAFreePinSeesEveryEdge()
        {
            var probed = Send("IO17", wired: false, split: false, probed: true);
            Assert.False(probed.Alone);
            Assert.True(probed.Steps > probed.Edges.Count);
        }

        [Fact]
        public void APinACableGoesToIsNotFree()
        {
            var world = new WorldDocument();
            var esp = world.AddComponent(PartLibrary.Default, "esp32-devkit-v1", new WorldPose());
            var other = world.AddComponent(PartLibrary.Default, "esp32-devkit-v1", new WorldPose { X = 0.2 });
            world.Cables.Add(new WorldCable
            {
                Id = "c1", Name = "c1", Length = 0.2,
                A = new CableEnd { ObjectId = esp.Id, Pin = "IO17" }, B = new CableEnd { ObjectId = other.Id, Pin = "IO16" }
            });
            var circuit = WorldCompiler.Compile(world, PartLibrary.Default);
            var pins = circuit.Compiled.Circuit.Devices.OfType<DigitalPin>().ToList();
            Assert.Equal(new[] { circuit.Programmables[0].RefDes + ".IO17", circuit.Programmables[1].RefDes + ".IO16" }.OrderBy(s => s),
                pins.Where(p => !p.OnNoNet).Select(p => p.Id).OrderBy(s => s));
        }
    }
}
