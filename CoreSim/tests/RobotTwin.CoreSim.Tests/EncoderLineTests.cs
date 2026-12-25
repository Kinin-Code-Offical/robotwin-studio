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
            Assert.InRange(Math.Abs(counted) - Math.Abs(ahead), -1.01, 1.01);

            var steady = edges.Where(t => t > 0.25).ToList();
            double every = 2 * Math.PI / (lines * motor.AngularVelocity);
            for (int i = 1; i < steady.Count; i++) Assert.InRange(steady[i] - steady[i - 1], 0.98 * every, 1.02 * every);

            supply.Waveform = new DcWaveform(-volts);
            Run(0.3);
            _out.WriteLine($"{preset}, calls of {call * 1e6:F0} us: {ahead:F1} quarter lines on, back to {Quarters():F1}; the pins count {counted}, the encoder {encoder.Count}; an edge every {every * 1e6:F1} us");
            Assert.True(motor.AngularVelocity < 0);
            Assert.InRange(Math.Abs(counted) - Math.Abs(Quarters()), -1.01, 1.01);
            Assert.InRange(encoder.Count - Quarters(), -1.01, 0.01);
            Assert.Equal(0, skipped);
        }
    }
}
