using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [surucu-koruma] A driver chip looks after itself: the DRV8833 turns an H-bridge off for 1.35 ms at 3.3 A and the chip at 160 °C
    /// (TI, SLVSAR1E), the TB6612FNG its outputs at 175 °C. A bridge of bare MOSFETs has none of it and burns.
    /// </summary>
    public class DriverProtectionTests
    {
        private const double Vm = 7.4, Trip = 3.3, Retry = 1.35e-3, Rds = 0.36, Diode = 0.7;
        private readonly ITestOutputHelper _out;

        public DriverProtectionTests(ITestOutputHelper output) => _out = output;

        /// <summary>A DRV8833 on 7.4 V with its first bridge driven forward and what hangs on its two bridges.</summary>
        private static (AnalogSimulator Sim, AveragedPwmDriver[] Halves) Chip(Action<AnalogCircuit, int, int, int, int> loads, string pwm2 = "0", double ambient = 25)
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            void Source(string volts, string net, double x)
            {
                var s = sch.AddPart(lib, "psu-5v", new GridPoint(x, 40));
                s.Parameters["voltage"] = volts;
                ToleranceAndSourceTests.Tie(sch, s, "+", net);
                ToleranceAndSourceTests.Tie(sch, s, "-", "GND");
            }

            Source("7.4", "VM", 0);
            Source("3.3", "IN1", 20);
            Source(pwm2, "IN2", 40);
            var drv = sch.AddPart(lib, "drv8833", new GridPoint(60, 0));
            foreach (var (pin, net) in new[] { ("VM", "VM"), ("GND", "GND"), ("AIN1", "IN1"), ("AIN2", "GND"), ("BIN1", "IN2"), ("BIN2", "GND"), ("AOUT1", "A1"), ("AOUT2", "A2"), ("BOUT1", "B1"), ("BOUT2", "B2") })
                ToleranceAndSourceTests.Tie(sch, drv, pin, net);
            var compiled = CircuitCompiler.Compile(sch, lib);
            var c = compiled.Circuit;
            loads(c, c.Node("A1"), c.Node("A2"), c.Node("B1"), c.Node("B2"));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, AmbientTempC = ambient });
            sim.Initialize();
            return (sim, compiled.DevicesOf(drv.RefDes).OfType<AveragedPwmDriver>().ToArray());
        }

        [Fact]
        public void AStalledMotorPumpsAtTheTripAsItsWindingSays()
        {
            // a locked rotor: 1 Ω and 1 mH. The current climbs to the trip, runs back into the supply through two body diodes,
            // and climbs again after the retry time.
            const double r = 1.0, l = 1e-3;
            Resistor? winding = null;
            var (sim, halves) = Chip((c, a1, a2, b1, b2) =>
            {
                int mid = c.Node("mid");
                winding = c.Add(new Resistor("RW", a1, mid, r));
                c.Add(new Inductor("LW", mid, a2, l));
            });
            for (int k = 0; k < 20; k++) sim.Step(1e-3);
            double charge = 0, seconds = 0, most = 0, heat = 0, last = winding!.Current;
            int trips = halves[0].CurrentTrips + halves[1].CurrentTrips;
            sim.StepTaken = (_, h) =>
            {
                double i = winding.Current;
                charge += (i + last) / 2 * h;
                last = i;
                seconds += h;
                most = Math.Max(most, Math.Abs(i));
                heat += halves.Sum(d => d.Power) * h;
            };
            for (int k = 0; k < 200; k++) sim.Step(1e-3);
            trips = halves[0].CurrentTrips + halves[1].CurrentTrips - trips;

            double sum = r + Rds + 1e-3, tau = l / sum, back = Vm + 2 * Diode;
            double up = -tau * Math.Log(1 - Trip * sum / Vm), down = tau * Math.Log(1 + Trip * sum / back), period = up + Retry;
            double mean = (Vm / sum * up - back / sum * down + Trip * 4e-6) / (period + 4e-6);   // and 4 µs at the limit
            _out.WriteLine($"mean {charge / seconds:F4} A (closed form {mean:F4}), most {most:F3} A, {trips} trips in 0.2 s (closed form {0.2 / period:F1}), chip {heat / seconds:F3} W, {halves[0].Thermal.TemperatureC:F1} °C");
            Assert.InRange(charge / seconds, 0.98 * mean, 1.02 * mean);
            Assert.InRange(trips, 0.2 / period - 2, 0.2 / period + 2);
            Assert.InRange(most, 0.98 * Trip, Trip * 1.001);
            Assert.All(halves, d => Assert.False(d.IsFailed));
            Assert.Single(sim.Events, e => e.Code == EventCodes.DriverCurrentShutdown);   // told once, not at each of its tries
        }

        [Fact]
        public void AShortStopsItsOwnBridgeAndTheOtherDrivesOn()
        {
            Resistor? load = null;
            var (sim, halves) = Chip((c, a1, a2, b1, b2) =>
            {
                c.Add(new Resistor("SHORT", a1, a2, 0.01));
                load = c.Add(new Resistor("LOAD", b1, b2, 10));
            }, "3.3");
            double other = 0, shorted = 0, seconds = 0, most = 0;
            for (int k = 0; k < 20; k++) sim.Step(1e-3);
            sim.StepTaken = (_, h) =>
            {
                other += load!.Current * h;
                shorted += Math.Abs(halves[0].OutputCurrent) * h;
                most = Math.Max(most, Math.Abs(halves[0].OutputCurrent));
                seconds += h;
            };
            for (int k = 0; k < 500; k++) sim.Step(1e-3);
            _out.WriteLine($"shorted bridge {shorted / seconds * 1e3:F2} mA on average, at most {most:F2} A, {halves[0].Thermal.TemperatureC:F1} °C; the other gives {other / seconds:F4} A");
            Assert.All(halves, d => Assert.False(d.IsFailed));
            Assert.InRange(most, 3.2, Trip * 1.001);
            double on = Trip * 4e-6 / (Retry + 4e-6);   // at the limit for 4 µs of every 1.354 ms
            Assert.InRange(shorted / seconds, 0.98 * on, 1.1 * on);
            Assert.InRange(other / seconds, 0.995 * Vm / (10 + Rds), Vm / (10 + Rds));
            Assert.Equal(0, halves[2].CurrentTrips + halves[3].CurrentTrips);
        }

        [Fact]
        public void BelowTheTripNothingIsDifferent()
        {
            var currents = new double[2];
            foreach (double trip in new[] { 0.0, Trip })
            {
                var (sim, halves) = Chip((c, a1, a2, b1, b2) => c.Add(new Resistor("R", a1, a2, Vm / 3.2 - Rds)));
                foreach (var d in halves) d.OverCurrentTrip = trip;
                for (int k = 0; k < 40; k++) sim.Step(1e-3);
                _out.WriteLine($"trip {trip}: {halves[0].OutputCurrent:F6} A");
                Assert.Equal(0, halves[0].CurrentTrips);
                currents[trip > 0 ? 1 : 0] = halves[0].OutputCurrent;
            }

            Assert.InRange(currents[0], 3.1, 3.2);
            Assert.Equal(currents[0], currents[1], 12);
        }

        [Fact]
        public void AHotChipStopsAndGoesOnOnceItHasCooled()
        {
            var c = new AnalogCircuit();
            int vm = c.Node("vm"), output = c.Node("out");
            c.Add(new VoltageSource("V", vm, 0, 12));
            // 2.2 A through 0.5 Ω: 2.4 W at 80 K/W would settle at 218 °C
            var d = c.Add(new AveragedPwmDriver("U1", vm, output, 0) { Resistance = 0.5, CurrentRating = 1.2, ShutdownTempC = 175 });
            var load = c.Add(new Resistor("L", output, 0, 12 / 2.2 - 0.5) { PowerRating = 1000 });
            d.Duty = 1;
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            double hottest = 0, coolest = 1000;
            int stops = 0;
            bool was = false;
            for (int k = 0; k < 60000; k++)
            {
                sim.Step(1e-3);
                if (d.InThermalShutdown && !was) stops++;
                if (d.InThermalShutdown == was) Assert.Equal(was ? 0 : 2.2, load.Current, 3);
                was = d.InThermalShutdown;
                hottest = Math.Max(hottest, d.Thermal.TemperatureC);
                if (stops > 0) coolest = Math.Min(coolest, d.Thermal.TemperatureC);
            }

            _out.WriteLine($"{stops} stops in 60 s, between {coolest:F1} and {hottest:F1} °C");
            Assert.False(d.IsFailed);
            Assert.True(stops >= 2);
            Assert.InRange(hottest, 175, 175.5);
            Assert.InRange(coolest, 154.5, 155);
            Assert.Equal(stops, sim.Events.Count(e => e.Code == EventCodes.DriverThermalShutdown));

            // bare MOSFETs under the same load burn
            var bare = new AnalogCircuit();
            vm = bare.Node("vm");
            output = bare.Node("out");
            bare.Add(new VoltageSource("V", vm, 0, 12));
            var q = bare.Add(new AveragedPwmDriver("U1", vm, output, 0) { Resistance = 0.5, CurrentRating = 1.2 });
            bare.Add(new Resistor("L", output, 0, 12 / 2.2 - 0.5) { PowerRating = 1000 });
            q.Duty = 1;
            sim = new AnalogSimulator(bare, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int k = 0; k < 30000 && !q.IsFailed; k++) sim.Step(1e-3);
            Assert.True(q.IsFailed);
        }

        [Fact]
        public void TheCheckSaysWhyTheMotorStands()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            void Source(string volts, string net, double x)
            {
                var s = sch.AddPart(lib, "psu-5v", new GridPoint(x, 40));
                s.Parameters["voltage"] = volts;
                ToleranceAndSourceTests.Tie(sch, s, "+", net);
                ToleranceAndSourceTests.Tie(sch, s, "-", "GND");
            }

            Source("7.4", "VM", 0);
            Source("3.3", "IN1", 20);
            var drv = sch.AddPart(lib, "drv8833", new GridPoint(60, 0));
            foreach (var (pin, net) in new[] { ("VM", "VM"), ("GND", "GND"), ("AIN1", "IN1"), ("AIN2", "GND"), ("BIN1", "GND"), ("BIN2", "GND"), ("AOUT1", "A1"), ("AOUT2", "A2") })
                ToleranceAndSourceTests.Tie(sch, drv, pin, net);
            var coil = sch.AddPart(lib, "resistor", new GridPoint(100, 0));
            foreach (var (ohms, told) in new[] { ("1", true), ("10", false) })
            {
                coil.Parameters["resistance"] = ohms;
                if (told)
                {
                    ToleranceAndSourceTests.Tie(sch, coil, "A", "A1");
                    ToleranceAndSourceTests.Tie(sch, coil, "B", "A2");
                }

                var compiled = CircuitCompiler.Compile(sch, lib);
                var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
                sim.Initialize();
                for (int i = 0; i < 40; i++) sim.Step(1e-3);
                var said = CircuitDiagnostics.Analyze(sch, lib, compiled, sim, new StressTracker()).Where(x => x.Code == "DRIVER_TRIP").ToList();
                foreach (var d in said) _out.WriteLine($"{ohms} Ω: {d.Title} | {d.Detail}");
                Assert.Equal(told, said.Count == 1);
            }
        }
    }
}
