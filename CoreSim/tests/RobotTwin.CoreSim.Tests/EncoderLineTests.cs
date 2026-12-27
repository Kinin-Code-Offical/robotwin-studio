using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kodlayici-kenar] An encoder motor's two outputs show every line its rotor passes, when it passes: judged by the angle of
    /// the shaft, however long the circuit's calls are. A 1:100 motor at full speed passes one in 71 µs, and its pins had left
    /// out up to a fifth of them.
    /// </summary>
    public sealed class EncoderLineTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public EncoderLineTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("motor-n20-encoder", 6, 1e-3)]
        [InlineData("motor-n20-encoder", 6, 1e-2)]
        [InlineData("motor-n20-encoder", 6, 5e-5)]
        [InlineData("motor-jga25-encoder", 12, 1e-3)]
        [InlineData("motor-jga25-encoder", 12, 1e-2)]
        [InlineData("motor-jga25-encoder", 12, 5e-5)]
        public void ThePinsShowEveryLineTheShaftPasses(string preset, double volts, double call)
        {
            var sch = new Schematic();
            var m = sch.AddPart(Lib, preset, new GridPoint(0, 0));
            foreach (var (pin, net) in new[] { ("M1", "VM"), ("M2", "GND"), ("GND", "GND"), ("VCC", "5V"), ("C1", "CA"), ("C2", "CB") }) VehicleTemplates.Tie(sch, Lib, m, pin, net);
            var g = sch.AddPart(Lib, "gnd", new GridPoint(40, 40));
            foreach (var pin in Lib.Find("ground")!.Pins) VehicleTemplates.Tie(sch, Lib, g, pin.Name, "GND");
            string feed = "";
            foreach (var (net, v, x) in new[] { ("VM", volts, 60), ("5V", 5.0, 90) })
            {
                var s = sch.AddPart(Lib, "psu-5v", new GridPoint(x, 0));
                if (feed == "") feed = s.RefDes;
                s.Parameters["voltage"] = v.ToString(CultureInfo.InvariantCulture);
                VehicleTemplates.Tie(sch, Lib, s, "+", net);
                VehicleTemplates.Tie(sch, Lib, s, "-", "GND");
            }

            using var runner = new CircuitRunner(sch);
            var sim = runner.Simulator!;
            var circuit = runner.Compiled!;
            var motor = circuit.Circuit.Devices.OfType<DcMotor>().Single();
            var encoder = circuit.Circuit.Devices.OfType<QuadratureEncoder>().Single();
            var supply = circuit.Circuit.Devices.OfType<VoltageSource>().Single(d => d.Id == feed);
            int lines = 4 * (int)encoder.PulsesPerRevolution;
            double Quarters() => motor.OutputAngle * motor.GearRatio / (2 * Math.PI) * lines;

            // counted as a board counts them: from the two levels, a step the way they turn
            int Level() => (circuit.PinVoltage(sim, m.RefDes, "C1") > 2.5 ? 1 : 0) + (circuit.PinVoltage(sim, m.RefDes, "C2") > 2.5 ? 2 : 0);
            int[] turn = { 0, 1, 3, 2 };   // the levels one after the other
            int at = Array.IndexOf(turn, Level());
            long counted = 0, skipped = 0;
            var edges = new List<double>();
            sim.Observe(Array.Empty<int>(), t =>
            {
                int now = Array.IndexOf(turn, Level()), by = (now - at + 4) % 4;
                at = now;
                if (by == 0) return;
                if (by == 2) skipped++;
                counted += by == 3 ? -1 : by;
                edges.Add(t);
            });
            void Run(double seconds)
            {
                for (int k = (int)Math.Round(seconds / call); k > 0; k--) sim.Step(call);
            }

            // from a standstill to full speed, then the other way
            Run(0.3);
            double ahead = Quarters();
            Assert.InRange(ahead, 500, 1e5);
            Assert.InRange(Math.Abs(counted) - Math.Abs(ahead), -1.11, 1.11);   // [kodlayici-titreme] a line and its latch

            var steady = edges.Where(t => t > 0.25).ToList();
            double every = 2 * Math.PI / (lines * motor.AngularVelocity);
            for (int i = 1; i < steady.Count; i++) Assert.InRange(steady[i] - steady[i - 1], 0.98 * every, 1.02 * every);

            supply.Waveform = new DcWaveform(-volts);
            Run(0.3);
            _out.WriteLine($"{preset}, calls of {call * 1e6:F0} us: {ahead:F1} quarter lines on, back to {Quarters():F1}; the pins count {counted}, the encoder {encoder.Count}; an edge every {every * 1e6:F1} us");
            Assert.True(motor.AngularVelocity < 0);
            Assert.InRange(Math.Abs(counted) - Math.Abs(Quarters()), -1.11, 1.11);
            Assert.InRange(encoder.Count - Quarters(), -1.11, 0.11);
            Assert.Equal(0, skipped);
        }

        /// <summary>[kodlayici-titreme] A shaft that rests on a line, however it trembles there, gives no edges; turned on and back again it counts back to where it was.</summary>
        [Fact]
        public void AShaftAtRestOnALineIsSilent()
        {
            var c = new AnalogCircuit();
            int five = c.Node("5V"), a = c.Node("A"), b = c.Node("B");
            c.Add(new VoltageSource("V", five, 0, new DcWaveform(5)));
            c.Add(new Resistor("RA", a, 0, 1e4));
            c.Add(new Resistor("RB", b, 0, 1e4));
            double quarters = 100, speed = 0;
            const double turn = 2 * Math.PI / (4 * 11);
            var encoder = c.Add(new QuadratureEncoder("E", a, b, five, 0, () => quarters * turn, () => speed * turn));
            var sim = new AnalogSimulator(c);
            sim.Initialize();
            sim.Step(1e-5);
            long at = encoder.Count, edges = 0, last = at;
            void Step(double seconds)
            {
                sim.Step(seconds);
                edges += Math.Abs(encoder.Count - last);
                last = encoder.Count;
            }

            for (int i = 0; i < 1000; i++)
            {
                quarters = 100 + (i % 2 == 0 ? 0.05 : -0.05);
                speed = i % 2 == 0 ? 1 : -1;
                Step(1e-5);
            }

            Assert.Equal(0, edges);
            for (speed = 1000; quarters < 220; quarters += speed * 1e-5) Step(1e-5);
            Assert.InRange(encoder.Count, 218, 220);
            for (speed = -1000; quarters > 100.5; quarters += speed * 1e-5) Step(1e-5);
            Assert.Equal(at, encoder.Count);
            Assert.InRange(edges, 238, 240);
        }

        /// <summary>
        /// [kodlayici-titreme] A gear motor with its encoder's outputs on the same weak nets, at rest: its rotor stood on a line where one level pushed it on and the
        /// other back, and the count went to and fro at every step.
        /// </summary>
        [Theory]
        [InlineData(7)]
        [InlineData(46)]
        [InlineData(687)]
        public void AMotorAtRestGivesNoEdges(int seed)
        {
            const string preset = "motor-n20-encoder";
            var sim = ToldPowerTests.Network(preset, SpiceExportTests.Library.Get(SpiceExportTests.Library.FindPreset(preset)!.PartId), seed);
            Assert.True(ToldPowerTests.Settle(sim, out _, out _));
            var encoder = sim.Circuit.Devices.OfType<QuadratureEncoder>().Single();
            long last = encoder.Count, edges = 0;
            for (int i = 0; i < 2000; i++)
            {
                sim.Step(2e-7);
                edges += Math.Abs(encoder.Count - last);
                last = encoder.Count;
            }

            Assert.InRange(edges, 0, 2);
        }
    }
}
