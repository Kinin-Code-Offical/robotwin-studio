using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tel-isinma] A wire heated by its current: it melts at the currents Preece measured for long copper wires in air, a
    /// thick cable carries what a thin wire cannot, a melted wire strikes an arc that burns its ends back until the circuit
    /// can no longer keep it, its insulation softens, smokes and burns off on the way, and it glows from dull red to white.
    /// </summary>
    [Trait("Category", "Analog")]
    public class HeatedWireTests
    {
        private readonly ITestOutputHelper _out;

        public HeatedWireTests(ITestOutputHelper output) => _out = output;

        /// <summary>A wire fed from a stiff source through a series resistor (so its current is nearly set by them).</summary>
        private static (AnalogSimulator Sim, HeatedWire Wire) Rig(HeatedWire wire, double volts, double series)
        {
            var c = new AnalogCircuit();
            int top = c.Node("top"), mid = c.Node("mid");
            c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, volts));
            c.Add(new Resistor("R1", top, mid, series));
            var w = new HeatedWire(wire.Id, mid, AnalogCircuit.Ground, wire.Material, wire.Diameter, wire.Length)
            {
                Insulation = wire.Insulation, CanArc = wire.CanArc, InVacuum = wire.InVacuum
            };
            c.Add(w);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            return (sim, w);
        }

        private static double RunUntil(AnalogSimulator sim, Func<bool> done, double seconds, double step = 0.01)
        {
            for (double t = 0; t < seconds; t += step)
            {
                sim.Step(step);
                if (done()) return sim.Time;
            }

            return double.NaN;
        }

        [Theory]
        [InlineData(0.2)]
        [InlineData(0.5)]
        [InlineData(1.0)]
        public void ALongCopperWireInAirMeltsAtPreecesCurrent(double dmm)
        {
            // Preece (1884): a long bare copper wire in still air fuses at I = 80·d^1.5 (d in mm), measured on wires of a few
            // tenths of a millimetre and up. Thinner, the air takes more by conduction (h ∝ 1/d) and they fuse above it.
            double preece = 80 * Math.Pow(dmm, 1.5);
            var proto = new HeatedWire("W1", 0, 0, WireMaterial.Copper, dmm * 1e-3, 0.3);
            var (low, wl) = Rig(proto, 1000, 1000 / (0.8 * preece));
            double tLow = RunUntil(low, () => wl.IsFailed, 30, 0.05);
            var (high, wh) = Rig(proto, 1000, 1000 / (1.25 * preece));
            double tHigh = RunUntil(high, () => wh.IsFailed, 30, 0.05);
            _out.WriteLine($"d {dmm} mm: Preece {preece:F2} A; at 0.8× {(double.IsNaN(tLow) ? $"holds at {wl.TemperatureC:F0} °C" : $"melts at {tLow:F2} s")}; at 1.25× melts at {tHigh:F2} s");
            Assert.True(double.IsNaN(tLow), "below Preece's current it holds");
            Assert.False(double.IsNaN(tHigh), "above it, it melts");
            Assert.Contains(high.DrainEvents(), e => e.Code == EventCodes.WireMelted);
        }

        [Fact]
        public void AMeltedWireArcsUntilItsEndsBurnBackFarEnoughThenTheCircuitOpens()
        {
            // 48 V through 4 Ω (12 A) bridged by 20 mm of 0.1 mm copper: it melts at once and an arc takes the current on;
            // the arc's 13 V falls melt the ends back until no current is left at which 48 V less what 4 Ω take covers the arc's
            // own voltage: at 1.5 A 42 V, and Paukert's measured arc of 1.5 A takes 34.5 V across 1 mm and 66.2 V across 5: 1.9 mm
            var proto = new HeatedWire("W1", 0, 0, WireMaterial.Copper, 0.1e-3, 0.02);
            var (sim, w) = Rig(proto, 48, 4);
            double struck = double.NaN, outAt = double.NaN, peak = 0;
            for (int i = 0; i < 2000 && double.IsNaN(outAt); i++)
            {
                sim.Step(1e-4);
                if (w.Arcing)
                {
                    // the step it parted in still carried the whole wire's current: the arc's own from the next
                    if (double.IsNaN(struck)) struck = sim.Time;
                    else peak = Math.Max(peak, Math.Abs(w.Current));
                }
                else if (!double.IsNaN(struck)) outAt = sim.Time;
            }

            var events = sim.DrainEvents();
            _out.WriteLine($"struck at {struck * 1000:F2} ms, out at {outAt * 1000:F2} ms after {(outAt - struck) * 1000:F2} ms; gap {w.Gap * 1000:F1} mm; peak {peak:F2} A; events {string.Join(", ", events.Select(e => e.Code))}");
            Assert.False(double.IsNaN(struck), "an arc struck");
            Assert.False(double.IsNaN(outAt), "and went out");
            Assert.InRange(w.Gap * 1000, 1.8, 2.2);
            Assert.InRange(peak, 7, 9.5);   // (48 − 13) / 4.02 at the start
            Assert.Contains(events, e => e.Code == EventCodes.ArcStruck);
            Assert.Contains(events, e => e.Code == EventCodes.ArcOut);
            Assert.True(w.IsFailed);
            sim.Step(0.01);
            Assert.Equal(0, w.Current, 6);
        }

        [Fact]
        public void TwelveVoltsCannotKeepACopperArcBurning()
        {
            // the arc's falls alone take 13 V: a 12 V supply melts the wire and the circuit simply opens
            var proto = new HeatedWire("W1", 0, 0, WireMaterial.Copper, 0.1e-3, 0.02);
            var (sim, w) = Rig(proto, 12, 0.5);
            RunUntil(sim, () => w.IsFailed, 1, 1e-4);
            sim.Step(1e-3);
            Assert.True(w.IsFailed);
            Assert.False(w.Arcing);
            Assert.Equal(0, w.Current, 6);
        }

        [Fact]
        public void AThickCableCarriesTwentyAmpsWhileAThinOneSmokesAndBurnsItsInsulationOff()
        {
            var thick = HeatedWire.Cable("C1", 0, 0, 12, 1.0, 0);
            var (s1, w1) = Rig(thick, 1000, 1000 / 20.0);
            RunUntil(s1, () => false, 120, 0.1);
            var thin = HeatedWire.Cable("C2", 0, 0, 26, 1.0, 0);
            var (s2, w2) = Rig(thin, 1000, 1000 / 20.0);
            RunUntil(s2, () => w2.IsFailed, 120, 0.05);
            var events = s2.DrainEvents().Select(e => e.Code).ToList();
            _out.WriteLine($"AWG 12 at 20 A: {w1.TemperatureC:F0} °C; AWG 26 at 20 A: {string.Join(", ", events)}");
            Assert.InRange(w1.TemperatureC, 30, 105);
            Assert.Equal(0, w1.InsulationState);
            Assert.Equal(new[] { EventCodes.InsulationSoftened, EventCodes.InsulationSmoking, EventCodes.InsulationBurnt }, events.Where(e => e.StartsWith("insulation")).ToArray());
            Assert.Contains(EventCodes.WireMelted, events);
        }

        [Fact]
        public void ItsSteadyTemperatureIsWhereTheJouleHeatMeetsWhatTheAirTakes()
        {
            var proto = new HeatedWire("W1", 0, 0, WireMaterial.Nichrome, 0.3e-3, 0.2);
            var (sim, w) = Rig(proto, 1000, 1000 / 2.0);
            RunUntil(sim, () => false, 60, 0.1);
            double joule = w.Power, loss = w.HeatLoss(w.TemperatureC, 25);
            _out.WriteLine($"nichrome 0.3 mm at 2 A: {w.TemperatureC:F0} °C, {joule:F2} W in, {loss:F2} W out; glow {w.VisibleLight * 1000:F2} mW");
            Assert.InRange(loss / joule, 0.99, 1.01);
            Assert.InRange(w.TemperatureC, 300, 1100);
        }

        [Fact]
        public void ItGlowsDullRedAtTheDraperPointAndWhiteWhenHot()
        {
            var cold = Incandescence.Glow(400);
            var red = Incandescence.Glow(650);
            var orange = Incandescence.Glow(1000);
            var white = Incandescence.Glow(2600);
            _out.WriteLine($"650 °C {red}; 1000 °C {orange}; 2600 °C {white}");
            Assert.Equal(0, cold.Strength);
            Assert.True(red.Strength > 0 && red.Strength < 0.3, "faint at first");
            Assert.True(red.R > 0.999 && red.G < 0.35 && red.B < 0.1, "and red");
            Assert.True(orange.G > red.G && orange.Strength > red.Strength, "orange as it heats");
            // a black body at ≈ 2900 K is (255, 180, 107) in sRGB (Charity's black-body colour table): a lamp's warm white
            Assert.InRange(white.G, 0.66, 0.76);
            Assert.InRange(white.B, 0.36, 0.47);
            Assert.True(white.Strength > 0.9, "full brightness");
        }
    }
}
