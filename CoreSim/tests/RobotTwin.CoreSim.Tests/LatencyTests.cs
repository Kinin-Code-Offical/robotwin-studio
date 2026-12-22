using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [latency] Where a control loop's time goes, measured (YOL_HARITASI d6-5): a 0.5 Hz square wave stands for a sensor's
    /// output on a Uno's D2; a seven-word program copies D2 to D9 as fast as it loops; D9 drives a DRV8833 channel (the other
    /// input low: fast decay, coasting between) whose output turns a TT motor. Latency meters along the chain read each hop
    /// by itself: the code takes a few clock cycles (well under a sample), the driver's input filter (2 ms) brings the motor's
    /// current to half its stall value in about 2·ln 2 ms, and the motor reaches half its speed some ten milliseconds on,
    /// the same at every edge.
    /// </summary>
    public class LatencyTests
    {
        private readonly ITestOutputHelper _out;

        public LatencyTests(ITestOutputHelper output) => _out = output;

        /// <summary>Intel HEX of AVR program words (little-endian bytes, 16 to a record).</summary>
        private static string Hex(params ushort[] words)
        {
            var bytes = words.SelectMany(w => new[] { (byte)(w & 0xFF), (byte)(w >> 8) }).ToArray();
            var sb = new StringBuilder();
            for (int at = 0; at < bytes.Length; at += 16)
            {
                int n = Math.Min(16, bytes.Length - at);
                int sum = n + (at >> 8) + (at & 0xFF);
                sb.Append(':').Append(n.ToString("X2")).Append(at.ToString("X4")).Append("00");
                for (int k = 0; k < n; k++)
                {
                    sb.Append(bytes[at + k].ToString("X2"));
                    sum += bytes[at + k];
                }

                sb.Append(((-sum) & 0xFF).ToString("X2")).Append('\n');
            }

            return sb.Append(":00000001FF\n").ToString();
        }

        [Fact]
        public void ALoopsDelayIsMeasuredHopByHop()
        {
            // sbi DDRB,1 · loop: sbis PIND,2 · rjmp low · sbi PORTB,1 · rjmp loop · low: cbi PORTB,1 · rjmp loop
            string reflex = Hex(0x9A21, 0x9B4A, 0xC002, 0x9A29, 0xCFFC, 0x9829, 0xCFFA);
            var lib = PartLibrary.Default;
            var world = new WorldDocument();
            var gen = world.AddComponent(lib, "siggen-square", new WorldPose { X = -0.3 });
            gen.Parameters["frequency"] = "0.5";
            var uno = world.AddComponent(lib, "arduino-uno", new WorldPose { X = -0.15 });
            var drv = world.AddComponent(lib, "drv8833", new WorldPose());
            drv.Parameters["logic"] = "5";
            var cells = world.AddComponent(lib, "bat-4aa", new WorldPose { Y = -0.15 });
            var motor = world.AddComponent(lib, "motor-tt", new WorldPose { X = 0.2 });
            void Cable(WorldObject x, string px, WorldObject y, string py) => world.Connect(new CableEnd { ObjectId = x.Id, Pin = px }, new CableEnd { ObjectId = y.Id, Pin = py });
            Cable(gen, "+", uno, "D2");
            Cable(gen, "-", uno, "GND1");
            Cable(uno, "D9", drv, "AIN1");
            Cable(uno, "GND1", drv, "GND");
            Cable(drv, "AIN2", drv, "GND");
            Cable(drv, "BIN1", drv, "GND");
            Cable(drv, "BIN2", drv, "GND");
            Cable(cells, "+", drv, "VM");
            Cable(cells, "-", drv, "GND");
            Cable(drv, "AOUT1", motor, "A");
            Cable(drv, "AOUT2", motor, "B");

            using var runner = new WorldRunner(world, new RunnerOptions());
            runner.FirmwareOverrides[uno.Id] = reflex;
            runner.Reset();
            var m = runner.Compiled!.Circuit.Devices.OfType<DcMotor>().Single();
            double In() => runner.NodeVoltage(uno.Id + ":D2");
            double Out() => runner.NodeVoltage(uno.Id + ":D9");
            double stall = 1, top = 1;
            var code = new LatencyMeter(In, 2.5, Out, 2.5);
            var bridge = runner.Compiled.Circuit.Devices.OfType<AveragedPwmDriver>().First(d => d.Id.EndsWith("AOUT1", StringComparison.Ordinal));
            var driver = new LatencyMeter(Out, 2.5, () => bridge.Conduction, 0.5);
            var current = new LatencyMeter(Out, 2.5, () => m.Current / stall, 0.5);
            var shaft = new LatencyMeter(Out, 2.5, () => m.AngularVelocity / top, 0.5);
            const double dt = 5e-5;
            // the first pulse (1 s high, 1 s low): the motor's full speed and its stall current set the levels; then two edges
            double supply = 0;
            while (runner.Time < 1.9)
            {
                runner.Step(dt);
                top = Math.Max(top, m.AngularVelocity);
                supply = Math.Max(supply, runner.NodeVoltage(cells.Id + ":+") - runner.NodeVoltage(cells.Id + ":-"));
            }

            stall = supply / (m.Resistance + 0.36);   // the winding and the bridge's 0.36 Ω
            while (runner.Time < 4.6)
            {
                runner.Step(dt);
                code.Sample(runner.Time);
                driver.Sample(runner.Time);
                current.Sample(runner.Time);
                shaft.Sample(runner.Time);
            }

            string ms(IEnumerable<double> d) => string.Join(" / ", d.Select(x => (x * 1000).ToString("F3", CultureInfo.InvariantCulture)));
            _out.WriteLine($"full speed {top:F1} rad/s at {supply:F2} V; the code D2 → D9: {ms(code.Delays)} ms (one step: {dt * 1000:F3}); D9 → the bridge conducting half the time: {ms(driver.Delays)} ms (its 2 ms input filter: {2 * Math.Log(2):F3}); → the motor's current at half {stall:F2} A: {ms(current.Delays)} ms; → the motor at half speed: {ms(shaft.Delays)} ms");
            if (code.Delays.Count >= 2 && driver.Delays.Count >= 2 && current.Delays.Count >= 2 && shaft.Delays.Count >= 2)   // [d21-1b]
                ValidationRecord.Cells("el.latency", ValidationRecord.Text("≤ bir adım; {0} ms; köprüden sonra; akımdan sonra", "≤ one step; {0} ms; after the bridge; after the current", ValidationRecord.Num(2 * Math.Log(2), "0.000")),
                    ValidationRecord.Text("{0}; {1}; {2}; {3} ms", "{0}; {1}; {2}; {3} ms", ValidationRecord.Num(code.Delays.Max() * 1000, "0.000"), ValidationRecord.Num(driver.Delays.Average() * 1000, "0.000"),
                        ValidationRecord.Num(current.Delays.Average() * 1000, "0.0"), ValidationRecord.Num(shaft.Delays.Average() * 1000, "0.0")),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(code.Delays.Count >= 2 && driver.Delays.Count >= 2 && current.Delays.Count >= 2 && shaft.Delays.Count >= 2, "every hop measured at each edge");
            // a few cycles at 16 MHz: the chip sees its input change at the next step of the co-simulation
            Assert.All(code.Delays, d => Assert.InRange(d, 0, 1.01 * dt));
            Assert.All(driver.Delays, d => Assert.InRange(d, 2e-3 * Math.Log(2) - dt, 2e-3 * Math.Log(2) + 2 * dt));
            Assert.All(current.Delays, d => Assert.True(d > driver.Delays[0], "the current follows the bridge"));
            Assert.All(shaft.Delays, d => Assert.True(d > current.Delays[0] && d < 0.25, $"the motor follows within its time constant ({d * 1000:F1} ms)"));
            Assert.InRange(shaft.Delays[1] / shaft.Delays[0], 0.95, 1.05);                                 // the same each time
        }

        [Fact]
        public void TheExperimentsLatencyMetricReadsItsTwoEnds()
        {
            var (from, fl, to, tl) = LatencyMeter.Parse("latency:node:SENSE@2.5 -> Motor.speed@0,1");
            Assert.Equal("node:SENSE", from);
            Assert.Equal(2.5, fl);
            Assert.Equal("Motor.speed", to);
            Assert.Equal(0.1, tl);
            Assert.Contains("both ends", Assert.Throws<ToldException>(() => LatencyMeter.Parse("latency:node:A -> node:B")).English);
            // a step up at t = 1, its effect a ramp crossing 0.5 at t = 1.25: one delay of 0.25 s
            double t = 0;
            var meter = new LatencyMeter(() => t >= 1 ? 1 : 0, 0.5, () => Math.Max(0, Math.Min(1, (t - 1) * 2)), 0.5);
            for (int i = 0; i <= 200; i++)
            {
                t = i * 0.01;
                meter.Sample(t);
            }

            Assert.Single(meter.Delays);
            Assert.InRange(meter.Delays[0], 0.24, 0.26);
        }
    }
}
