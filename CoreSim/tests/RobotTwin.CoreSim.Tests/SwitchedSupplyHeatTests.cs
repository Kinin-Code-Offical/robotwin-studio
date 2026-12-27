using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [is-isi] A part that does work turns the rest of what it draws into heat, whenever inside a step of the bodies its supply
    /// is switched: what the energy ledger has for the circuit closes, and the part warms alike.
    /// </summary>
    public class SwitchedSupplyHeatTests
    {
        private static (double Warm, double Given, double Air, double Open) Run(string part, string plus, string minus, double volts, double phase, double seconds)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var o = w.AddComponent(PartLibrary.Default, part, new WorldPose { Z = 0.3 });
            var psu = w.AddComponent(PartLibrary.Default, "psu-12v", new WorldPose { X = -0.3, Z = 0.3 });
            o.IsStatic = psu.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = o.Id, Pin = plus }, 16);
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "-" }, new CableEnd { ObjectId = o.Id, Pin = minus }, 16);
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            foreach (var v in r.Compiled!.DevicesOf(r.Circuit!.ComponentRef(psu.Id)!).OfType<VoltageSource>())
                v.Waveform = new PulseWaveform(0, volts, 1e-3, 0.4e-3, phase * 1e-3, 1e-6, 1e-6);
            r.RestartEnergy();
            r.Physics!.Energy.Reset();
            r.Physics.EnergyBalance();
            for (int i = 0; i < 100; i++) r.Step(seconds / 100);
            var fan = r.Compiled.DevicesOf(r.Circuit.ComponentRef(o.Id)!).OfType<Fan>().SingleOrDefault();
            return (r.Physics.TemperatureOf(o.Id) - 25, r.CircuitEnergy().Sum(e => e.Given), fan?.AirWork ?? 0,
                r.Physics.EnergyBalance().Single(e => e.Account == EnergyAccount.Electrical).Unaccounted);
        }

        /// <summary>
        /// At a kilohertz a step of the bodies is a whole period, and ends in the pulse or between two by the pulse's place alone.
        /// The servo's heat was all of what its supply gives in the pulse or nothing; the fan's was too much by what its blades
        /// gave the air between the pulses.
        /// </summary>
        [Theory]
        [InlineData("servo-sg90", "V+", "GND", 5.0)]
        [InlineData("fan-8025-12v", "+", "-", 12.0)]
        public void WhereItsPulseLiesDoesNotChangeItsHeat(string part, string plus, string minus, double volts)
        {
            var runs = new[] { 0.02, 0.3, 0.55, 0.8 }.Select(phase => Run(part, plus, minus, volts, phase, 3)).ToArray();
            double mean = runs.Average(r => r.Warm);
            Assert.True(mean > 1e-3, $"{mean} K");
            Assert.All(runs, r =>
            {
                Assert.InRange(r.Warm / mean, 0.97, 1.03);
                Assert.InRange(Math.Abs(r.Open), 0, 1e-4 * r.Given);
            });
            if (part.StartsWith("fan", StringComparison.Ordinal)) Assert.All(runs, r => Assert.InRange(r.Air / r.Given, 0.02, 0.5));
        }
    }
}
