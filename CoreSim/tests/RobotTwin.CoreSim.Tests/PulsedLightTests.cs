using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [darbe-isik] An LED dimmed by a pulse gives the light of its share of the time, wherever in the pulse a step ends. A light sensor saw its light at
    /// the end of each step alone: at 1 kHz all of it or none, by the pulse's phase.
    /// </summary>
    public class PulsedLightTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public PulsedLightTests(ITestOutputHelper output) => _out = output;

        private sealed class Bench : IDisposable
        {
            private readonly WorldRunner _run;
            private readonly Photoresistor _cell;
            private readonly Led _led;

            /// <summary>An LED 8 cm above a light sensor in a dark room, on a supply through 220 Ω.</summary>
            public Bench(Waveform wave)
            {
                var w = new WorldDocument { RoomLight = 0 };
                var led = w.AddComponent(Lib, "led5-white", new WorldPose { Z = 0.3, Roll = 180 });
                var ldr = w.AddComponent(Lib, "ldr", new WorldPose { Z = 0.2 });
                var psu = w.AddComponent(Lib, "psu-5v", new WorldPose { X = -0.3, Z = 0.3 });
                var ohms = w.AddComponent(Lib, "res-220", new WorldPose { X = -0.2, Z = 0.3 });
                foreach (var o in new[] { led, ldr, psu, ohms }) o.IsStatic = true;
                w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = ohms.Id, Pin = "A" });
                w.Connect(new CableEnd { ObjectId = ohms.Id, Pin = "B" }, new CableEnd { ObjectId = led.Id, Pin = "A" });
                w.Connect(new CableEnd { ObjectId = led.Id, Pin = "K" }, new CableEnd { ObjectId = psu.Id, Pin = "-" });
                _run = new WorldRunner(w, new RunnerOptions { Firmware = false, Clock = 0 });
                T Device<T>(WorldObject o) => _run.Compiled!.DevicesOf(_run.Circuit!.ComponentRef(o.Id)!).OfType<T>().First();
                Device<VoltageSource>(psu).Waveform = wave;
                _cell = Device<Photoresistor>(ldr);
                _led = Device<Led>(led);
            }

            /// <summary>What the sensor stands at after so long, and what the LED looks like, over the 0.2 s after it.</summary>
            public (double Lux, double Seen, double Least, double Most) Look(double after)
            {
                for (double t = 0; t < after - 1e-9; t += 0.01) _run.Step(0.01);
                double lux = 0, seen = 0, least = double.MaxValue, most = 0;
                for (int i = 0; i < 20; i++)
                {
                    _run.Step(0.01);
                    lux += _cell.Lux / 20;
                    seen += _led.Brightness / 20;
                    least = Math.Min(least, _led.Brightness);
                    most = Math.Max(most, _led.Brightness);
                }

                return (lux, seen, least, most);
            }

            public double LuxAfter(double seconds, Waveform wave)
            {
                _run.Compiled!.Circuit.Devices.OfType<VoltageSource>().First(v => v.Id.IndexOf('#') < 0).Waveform = wave;
                for (double t = 0; t < seconds - 1e-9; t += 1e-3) _run.Step(1e-3);
                return _cell.Lux;
            }

            public void Dispose() => _run.Dispose();
        }

        private static PulseWaveform Pulse(double hz, double duty, double phase) => new(0, 5, 1 / hz, duty / hz - 2e-7, phase / hz, 1e-7, 1e-7);

        [Theory]
        [InlineData(490.0)]
        [InlineData(1000.0)]
        [InlineData(5000.0)]
        public void ALightSensorSeesTheShareOfTheTimeTheLedIsOn(double hz)
        {
            double full, bright;
            using (var on = new Bench(new DcWaveform(5))) (full, bright, _, _) = on.Look(0.4);
            Assert.True(full > 100, $"{full} lx");
            foreach (double duty in new[] { 0.2, 0.5, 0.8 })
                foreach (double phase in new[] { 0.1, 0.6 })
                {
                    using var bench = new Bench(Pulse(hz, duty, phase));
                    var (lux, seen, least, most) = bench.Look(0.4);
                    _out.WriteLine(FormattableString.Invariant($"{hz:0} Hz, {duty:0.0} on, phase {phase}: {lux / full:0.000} of the light, seen {seen / bright:0.000} ({least / bright:0.000} … {most / bright:0.000})"));
                    Assert.InRange(lux / full, 0.96 * duty, 1.04 * duty);
                    Assert.InRange(seen / bright, 0.95 * duty, 1.05 * duty);
                    if (hz >= 1000) Assert.InRange(most - least, 0, 0.15 * bright);   // no flicker in a picture
                }
        }

        /// <summary>The cell's own pace is kept: its conductance is 63 % up 20 ms after the light comes on and 63 % down 30 ms after it goes.</summary>
        [Fact]
        public void TheSensorKeepsItsPace()
        {
            double full;
            using (var on = new Bench(new DcWaveform(5))) full = on.Look(0.4).Lux;
            using var bench = new Bench(new DcWaveform(0));
            bench.Look(0.2);
            double up = Math.Pow(bench.LuxAfter(0.02, new DcWaveform(5)) / full, 0.7);
            bench.LuxAfter(0.5, new DcWaveform(5));
            double down = Math.Pow(bench.LuxAfter(0.03, new DcWaveform(0)) / full, 0.7);
            _out.WriteLine(FormattableString.Invariant($"conductance {up:0.000} after 20 ms of light, {down:0.000} after 30 ms of dark"));
            Assert.InRange(up, 0.55, 0.68);
            Assert.InRange(down, 0.33, 0.42);
        }

        /// <summary>The light it gives is its current's, whatever the steps it was solved in.</summary>
        [Fact]
        public void AnLedsLightAddsUp()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a"), b = c.Node("b");
            c.Add(new VoltageSource("V1", a, 0, 5) { Waveform = Pulse(1000, 0.3, 0.4) });
            c.Add(new Resistor("R1", a, b, 150));
            var led = c.Add(new Led("D1", b, 0, 2.0));
            var sim = new AnalogSimulator(c);
            sim.Initialize();
            for (int i = 0; i < 100; i++) sim.Step(1e-3);
            double pulsed = led.LightDose, seen = led.Brightness;
            sim.Initialize();
            Assert.Equal(0, led.LightDose);
            Assert.InRange(pulsed, 0.27 * 0.1, 0.33 * 0.1);   // 20 mA is its rated current: 0.3 of a tenth of a second
            Assert.InRange(seen, 0.25, 0.35);
        }
    }
}
