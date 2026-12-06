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
    /// [tel-isinma] An incandescent lamp's filament is the heated-wire model: a tungsten wire in vacuum sized from the
    /// lamp's rating. At its rated voltage it settles at its rated power and filament temperature; switched on cold it
    /// draws the inrush tungsten's resistance gives; overdriven it melts through where its radiation can no longer carry
    /// the power.
    /// </summary>
    [Trait("Category", "Analog")]
    public class LampFilamentTests
    {
        private readonly ITestOutputHelper _out;

        public LampFilamentTests(ITestOutputHelper output) => _out = output;

        private static (Lamp Lamp, AnalogSimulator Sim) Circuit(double volts, double ratedV = 12, double ratedP = 5)
        {
            var c = new AnalogCircuit();
            int top = c.Node("top");
            c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, volts));
            var lamp = new Lamp("LA1", top, AnalogCircuit.Ground, ratedV, ratedP);
            c.Add(lamp);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize();
            return (lamp, sim);
        }

        [Fact]
        public void AtItsRatedVoltageItTakesItsRatedPowerHot()
        {
            var (lamp, sim) = Circuit(12);
            sim.Step(1e-4);
            double inrush = lamp.Current;
            double t90 = double.NaN;
            for (int i = 1; i < 5000; i++)
            {
                sim.Step(1e-4);
                if (double.IsNaN(t90) && lamp.Current < 1.1 * 5.0 / 12) t90 = (i + 1) * 1e-4;
            }

            var (d, l) = Lamp.Filament(12, 5);
            double cold = Math.Pow(298.15 / (Lamp.RatedFilamentC + 273.15), 1.2);   // ρ ∝ T^1.2
            _out.WriteLine($"12 V 5 W: filament {d * 1e6:F1} µm × {l * 1000:F1} mm; inrush {inrush:F2} A ({inrush / (5.0 / 12):F1}× rated), " +
                           $"within 10 % of rated after {t90 * 1000:F0} ms; hot {lamp.Power:F3} W at {lamp.TemperatureC:F0} °C, brightness {lamp.Brightness:F3}");
            Assert.InRange(lamp.Power, 4.95, 5.05);
            Assert.InRange(lamp.TemperatureC, Lamp.RatedFilamentC - 15, Lamp.RatedFilamentC + 15);
            Assert.InRange(lamp.Brightness, 0.95, 1.05);
            Assert.InRange(inrush / (5.0 / 12), 0.9 / cold, 1.1 / cold);   // the cold filament's resistance
            Assert.InRange(t90, 0.005, 0.3);
            Assert.False(lamp.IsFailed);
        }

        [Fact]
        public void OverdrivenTheFilamentMeltsThrough()
        {
            var (held, sim) = Circuit(18);   // 1.5 × its voltage: brighter, whole
            for (int i = 0; i < 300; i++) sim.Step(1e-3);
            Assert.False(held.IsFailed);
            Assert.True(held.Brightness > 2);

            var (lamp, sim2) = Circuit(36);   // 3 × its voltage: it melts through
            for (int i = 0; i < 1000 && !lamp.IsFailed; i++) sim2.Step(1e-4);
            var broke = sim2.DrainEvents().Where(x => x.Code == EventCodes.LampFilamentBroken).ToList();
            _out.WriteLine($"18 V: brightness {held.Brightness:F2}, {held.TemperatureC:F0} °C; 36 V: {(broke.Count == 0 ? "held" : $"broke at {broke[0].Time * 1000:F1} ms")}");
            Assert.True(lamp.IsFailed);
            Assert.Single(broke);
            Assert.Equal(0, lamp.Brightness);
        }

        /// <summary>The bare wire part is the same model, of its metal and size, with no insulation: nichrome heats and glows where copper does not.</summary>
        [Fact]
        public void BareWirePartIsAHeatedWireOfItsMetal()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            sch.AddPart(lib, "bare-wire-nichrome", new GridPoint(0, 0));
            var wire = CircuitCompiler.Compile(sch, lib).Circuit.Devices.OfType<HeatedWire>().Single();
            Assert.Equal("nichrome", wire.Material.Name);
            Assert.Equal(0.3e-3, wire.Diameter, 9);
            Assert.Equal(0.1, wire.Length, 9);
            Assert.Equal(3, wire.InsulationState);   // bare

            double Hot(WireMaterial m)
            {
                var c = new AnalogCircuit();
                int top = c.Node("top");
                c.Add(new CurrentSource("I1", AnalogCircuit.Ground, top, new DcWaveform(3)));
                var w = new HeatedWire("W1", top, AnalogCircuit.Ground, m, 0.3e-3, 0.1);
                c.Add(w);
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
                sim.Initialize();
                for (int i = 0; i < 300; i++) sim.Step(0.01);
                return w.TemperatureC;
            }

            double ni = Hot(WireMaterial.Nichrome), cu = Hot(WireMaterial.Copper);
            _out.WriteLine($"0.3 mm × 100 mm at 3 A for 3 s: nichrome {ni:F0} °C, copper {cu:F0} °C");
            Assert.True(ni > 500);
            Assert.True(cu < 100);
        }
    }
}
