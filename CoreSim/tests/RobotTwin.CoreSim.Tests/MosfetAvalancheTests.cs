using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[mosfet-cig] A MOSFET thrown past its voltage by a coil: it holds the drain at its breakdown, takes the coil's energy into its die, and burns past what it bears.</summary>
    public class MosfetAvalancheTests
    {
        private readonly ITestOutputHelper _out;

        public MosfetAvalancheTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => SpiceExportTests.Library;

        /// <summary>A transistor that is off, taking over a coil's current (the makers' unclamped inductive test, its supply gone).</summary>
        private static (Mosfet Q, AnalogSimulator Sim, double Most, double Load, double Energy) Pulse(string preset, double henry, double amps)
        {
            var sheet = SpiceExportTests.Circuit("t", ("gnd", "", "GND"));
            var part = sheet.AddPart(Lib, preset, new GridPoint(400, 200));
            foreach (var (pin, net) in new[] { ("G", "GND"), ("D", "D"), ("S", "GND") }) ToleranceAndSourceTests.Tie(sheet, part, pin, net);
            var compiled = CircuitCompiler.Compile(sheet, Lib);
            var q = compiled.Circuit.Devices.OfType<Mosfet>().Single();
            int drain = compiled.PinNode(part.RefDes, "D");
            bool n = q.Polarity == Polarity.N;
            compiled.Circuit.Add(new Inductor("L1", n ? 0 : drain, n ? drain : 0, henry) { InitialCurrent = amps });
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 2e-6 });
            sim.Initialize();
            double most = 0, load = 0, energy = 0, last = 0;
            sim.Observe(new[] { drain }, t =>
            {
                most = Math.Max(most, Math.Abs(sim.NodeVoltage(drain)));
                load = Math.Max(load, q.AvalancheLoad);
                energy += q.Power * (t - last);
                last = t;
            });
            sim.Step(4 * henry * amps / q.MaxDrainSourceVoltage);
            return (q, sim, most, load, energy);
        }

        /// <summary>The data sheets' own tests: it lives, its die within what it is rated for, its drain at 1.15–1.35 times its rated voltage.</summary>
        [Theory]
        [InlineData("irlz44n", 470e-6, 25.0)]
        [InlineData("irfz44n", 0.48e-3, 25.0)]
        [InlineData("irf540n", 1.5e-3, 16.0)]
        [InlineData("irf9540n", 7.1e-3, 11.0)]
        public void ItBearsItsDataSheetsPulse(string preset, double henry, double amps)
        {
            var (q, _, most, load, energy) = Pulse(preset, henry, amps);
            double stored = 0.5 * henry * amps * amps;
            _out.WriteLine($"{preset}: {stored * 1000:0} mJ stored, {energy * 1000:0} mJ taken, die {load * 1000:0} of {q.AvalancheEnergy * 1000:0} mJ, {most:0.0} V");
            Assert.False(q.IsFailed);
            Assert.InRange(energy / stored, 0.98, 1.02);
            Assert.InRange(load / stored, 0.7, 1.0);
            Assert.True(load <= 1.05 * q.AvalancheEnergy);
            Assert.InRange(most / q.MaxDrainSourceVoltage, 1.15, 1.35);
        }

        /// <summary>At twice the current the coil holds four times the energy: past what such parts were destroyed by.</summary>
        [Theory]
        [InlineData("irfz44n", 0.48e-3, 50.0)]
        [InlineData("irf540n", 1.5e-3, 34.0)]
        public void ItBurnsPastWhatItBears(string preset, double henry, double amps)
        {
            var (q, sim, _, _, _) = Pulse(preset, henry, amps);
            Assert.Equal(FailureMode.Short, q.Failure);
            var told = sim.Events.First(e => e.Code == EventCodes.MosfetAvalanche);
            _out.WriteLine(told.English);
            Assert.Contains("avalanche energy", told.English);
        }

        /// <summary>A 12 V 3 W valve without a diode holds 9 mJ: a rated transistor takes them every time, one its maker gives no figure for does not.</summary>
        [Theory]
        [InlineData("irlz44n", true)]
        [InlineData("irfz44n", true)]
        [InlineData("2n7000", false)]
        public void AValveWithoutADiode(string preset, bool lives)
        {
            var sheet = SpiceExportTests.Circuit("t", ("dc-source", "voltage=12;rs=0.05", "V GND"), ("siggen-square", "frequency=10;amplitude=10", "G GND"), ("gnd", "", "GND"),
                ("solenoid-valve-12v", "", "V D"));
            var part = sheet.AddPart(Lib, preset, new GridPoint(400, 200));
            foreach (var (pin, net) in new[] { ("G", "G"), ("D", "D"), ("S", "GND") }) ToleranceAndSourceTests.Tie(sheet, part, pin, net);
            var compiled = CircuitCompiler.Compile(sheet, Lib);
            var q = compiled.Circuit.Devices.OfType<Mosfet>().Single();
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
            var stress = new StressTracker();
            sim.Initialize();
            sim.Observe(q, t => stress.Sample(compiled.Circuit, t));
            for (int i = 0; i < 200; i++) sim.Step(0.01);
            _out.WriteLine($"{preset}: {q.Thermal!.TemperatureC:0.0} °C, {q.Failure}");
            Assert.Equal(!lives, q.IsFailed);
            if (lives) Assert.InRange(q.Thermal.TemperatureC, 25.1, 25.4);   // 9 mJ and more ten times a second, two seconds long, into a tab of 1.3 J/K
            var found = CircuitDiagnostics.Analyze(sheet, Lib, compiled, sim, stress);
            Assert.Contains(found, d => d.Code == "NO_FLYBACK");
            Assert.Equal(!lives, found.Any(d => d.Code == "FAILED"));
        }

        /// <summary>SPICE gets the same breakdown.</summary>
        [Fact]
        public void ItsBreakdownIsExported()
        {
            var body = new Mosfet("Q1", 1, 2, 0) { MaxDrainSourceVoltage = 55, AvalancheEnergy = 0.21 }.NewBodyDiode();
            Assert.Equal(63.25, body.BreakdownVoltage, 1e-9);
            Assert.Equal(0, new Mosfet("Q2", 1, 2, 0) { MaxDrainSourceVoltage = 60 }.NewBodyDiode().BreakdownVoltage);
        }
    }
}
