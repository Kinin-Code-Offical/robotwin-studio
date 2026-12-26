using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [em-induksiyon] Sparks and arcs at opening contacts (Analog/Devices/ArcColumn.cs, Switch): the air's breakdown against
    /// Paschen's law and the measured uniform-field value; a coil's current cut without a flyback diode breaks the
    /// opening gap down (its spike held to the gap's breakdown), and with one does not;
    /// a 12 V load's contacts cannot keep an arc, 48 V DC through a small relay's gap keeps one burning and wears the
    /// contacts away (why such relays are rated to about 30 V DC). [ark-gerilimi] Its voltage is the measured one, and a relay
    /// breaks the loads such relays are sold for.
    /// </summary>
    public class ArcTests
    {
        private readonly ITestOutputHelper _out;

        public ArcTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void AirBreaksDownOnPaschensCurve()
        {
            double mm = ArcColumn.Breakdown(1e-3);
            // a uniform 1 mm gap in air at 1 atm: Schumann's measured fit V = 24.36·pd + 6.72·√pd kV (pd in bar·cm) gives 4.61 kV
            double pd = 1.01325 * 0.1, measured = (24.36 * pd + 6.72 * Math.Sqrt(pd)) * 1000;
            double least = double.MaxValue, at = 0;
            for (double d = 1e-6; d < 1e-4; d *= 1.01)
            {
                double v = ArcColumn.Paschen(d);
                if (v < least)
                {
                    least = v;
                    at = d;
                }
            }

            _out.WriteLine($"1 mm of air: {mm:F0} V (measured {measured:F0} V); its least {least:F0} V at {at * 1e6:F1} µm");
            ValidationRecord.Row("em.paschen", measured, mm, "V", 0, 1);
            Assert.InRange(mm, 0.9 * measured, 1.1 * measured);
            Assert.InRange(least, 290, 340);   // Paschen's minimum in air, about 327 V measured
            Assert.InRange(at, 3e-6, 12e-6);
            // below it a micro-gap's electrodes emit: 2 µm breaks down at 150 V, not on Paschen's climbing branch
            Assert.InRange(ArcColumn.Breakdown(2e-6), 149, 151);
        }

        private static (AnalogSimulator Sim, Switch S, Coil L, AnalogCircuit C) Inductive(bool flyback)
        {
            // 12 V through a switch into a 100 mH, 120 Ω coil (0.1 A); opened at 20 ms
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), mid = c.Node("mid");
            c.Add(new VoltageSource("V1", vcc, AnalogCircuit.Ground, new DcWaveform(12)));
            var s = c.Add(new Switch("S1", vcc, mid, true));
            var l = c.Add(new Coil("L1", mid, AnalogCircuit.Ground, 120, 0.1));
            if (flyback) c.Add(new Diode("D1", AnalogCircuit.Ground, mid));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            return (sim, s, l, c);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ASwitchOpenBeforeTheRunHasItsWholeGap(bool builtOpen)
        {
            // [acik-kontak] 9 V across a switch that was never closed, an empty capacitor behind it: nothing crosses
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), mid = c.Node("mid");
            c.Add(new VoltageSource("V1", vcc, AnalogCircuit.Ground, new DcWaveform(9)));
            var s = c.Add(new Switch("S1", vcc, mid, !builtOpen));
            if (!builtOpen) s.Closed = false;   // set open before the run began: as if built so
            var cap = c.Add(new Capacitor("C1", mid, AnalogCircuit.Ground, 100e-6));
            c.Add(new Resistor("RL", mid, AnalogCircuit.Ground, 1000));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize(InitialState.Zero);
            sim.Step(0.02);
            _out.WriteLine($"open from the start: breakdown at {s.BreakdownVoltage:F0} V, capacitor {cap.Voltage * 1000:F3} mV, arc energy {s.ArcEnergy:E2} J, " +
                $"events {string.Join(", ", sim.Events.Select(e => e.Code))}");
            Assert.DoesNotContain(sim.Events, e => e.Code == EventCodes.GapBreakdown);
            Assert.True(Math.Abs(cap.Voltage) < 1e-3, $"nothing reaches the capacitor ({cap.Voltage:F3} V)");
            Assert.True(s.BreakdownVoltage > 300, "its contacts stand their whole travel apart");
            // closed and opened in the run, the gap opens from nothing as before
            s.Closed = true;
            sim.Step(0.02);
            s.Closed = false;
            sim.Step(1e-6);
            Assert.True(s.BreakdownVoltage < 300, "contacts that have just parted are close");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CuttingACoilsCurrentSparksAcrossTheContactsUnlessADiodeTakesIt(bool flyback)
        {
            var (sim, s, l, _) = Inductive(flyback);
            sim.Step(0.02);
            double i0 = l.Current, stored = 0.5 * 0.1 * i0 * i0;
            s.Closed = false;
            double peak = 0;
            while (sim.Time < 0.04)
            {
                sim.Step(1e-5);
                peak = Math.Max(peak, Math.Abs(sim.NodeVoltage("vcc") - sim.NodeVoltage("mid")));
            }

            int sparks = sim.Events.Count(e => e.Code == EventCodes.GapBreakdown);
            _out.WriteLine($"flyback {flyback}: {i0 * 1000:F1} mA cut, {stored * 1000:F3} mJ stored; {sparks} sparks, the contacts' peak {peak:F0} V, arcs' energy {s.ArcEnergy * 1000:F3} mJ, coil left {l.Current * 1000:F3} mA");
            Assert.InRange(l.Current, -1e-3, 1e-3);   // its current is gone either way
            if (flyback)
            {
                Assert.Equal(0, sparks);
                Assert.True(peak < 20, "the diode holds the coil's end at a diode drop below ground");
            }
            else
            {
                Assert.True(sparks > 0, "the spike broke the opening gap down");
                Assert.True(peak <= ArcColumn.Breakdown(s.Travel) * 1.05 + 12, "held to the gap's breakdown");
                Assert.True(s.ArcEnergy < stored, "0.1 A cannot keep a silver arc: each spark lasts a step, the coil's copper takes the rest");
            }
        }

        /// <summary>J. Paukert's fits to seven laboratories' arcs (1993): 36.32·I^−0.124 V across 1 mm, 71.39·I^−0.186 across 5, 105.25·I^−0.239 across 10.</summary>
        [Fact]
        public void AnArcTakesTheVoltageMeasured()
        {
            foreach (var (mm, amps, volts) in new[] { (1.0, 1.0, 36.32), (1.0, 10.0, 27.30), (5.0, 1.0, 71.39), (5.0, 10.0, 46.52), (10.0, 5.0, 71.64), (20.0, 20.0, 66.80) })
                Assert.InRange(ArcColumn.VoltageAt(13, mm * 1e-3, amps), volts * 0.999, volts * 1.001);
            Assert.Equal(12, ArcColumn.VoltageAt(12, 0, 5));
            double last = 0;
            for (double gap = 0; gap < 0.1; gap += 1e-4)
            {
                double v = ArcColumn.VoltageAt(13, gap, 2);
                Assert.True(v > last, "a longer arc takes more");
                if (gap > 0) Assert.True(ArcColumn.VoltageAt(13, gap, 4) < v, "a stronger one less");
                last = v;
            }
        }

        /// <summary>A relay opens a resistive load, a DC one or a mains one at a phase (0–1): the contact, and how long its arc burned (s; NaN: still, or until the contacts were gone).</summary>
        private static (Switch Contact, double Burned) Open(double volts, double amps, double phase = double.NaN)
        {
            var c = new AnalogCircuit();
            int coil = c.Node("coil"), v = c.Node("v"), no = c.Node("no"), nc = c.Node("nc");
            var drive = c.Add(new VoltageSource("VC", coil, 0, 5));
            c.Add(new VoltageSource("V1", v, 0, double.IsNaN(phase) ? new DcWaveform(volts) : new SineWaveform(0, volts * Math.Sqrt(2), 50, phaseDegrees: 360 * phase)));
            c.Add(new Relay("K1", coil, 0, v, no, nc));
            c.Add(new Resistor("RL", no, 0, volts / amps));
            var sim = new AnalogSimulator(c);
            sim.Initialize();
            sim.Step(0.05);
            var contact = sim.Circuit.Devices.OfType<Switch>().Single(s => s.Id == "K1#no");
            Assert.True(contact.Closed);
            drive.Waveform = new DcWaveform(0);
            double opened = double.NaN, last = double.NaN;
            for (int i = 0; i < 800; i++)
            {
                sim.Step(5e-5);
                if (!contact.Closed && double.IsNaN(opened)) opened = last = sim.Time;
                if (contact.Arcing) last = sim.Time;
            }

            Assert.False(contact.Closed);
            return (contact, contact.Arcing || contact.IsFailed ? double.NaN : last - opened);
        }

        /// <summary>
        /// The strongest load a relay breaks against a 10 A relay's datasheet curve (Finder 36.11, "breaking capacity in DC1
        /// load"): 10 A at 25 V, 2 A at 40, 1 A at 56, 0.35 A at 100 and 0.13 A at 220. It never let go of 24 V and 2 A.
        /// </summary>
        [Theory]
        [InlineData(25, 10.0)]
        [InlineData(40, 2.0)]
        [InlineData(56, 1.0)]
        [InlineData(100, 0.35)]
        [InlineData(220, 0.13)]
        public void ARelayBreaksWhatItsDatasheetSaysAndLittleMore(double volts, double curve)
        {
            Assert.False(double.IsNaN(Open(volts, 0.8 * curve).Burned), "a load under the curve is broken");
            if (volts < 30)
            {
                // across the open contacts any arc takes more than that: the curve ends at what the contacts carry, 10 A
                Assert.False(double.IsNaN(Open(volts, 40).Burned));
                return;
            }

            double low = 0.8 * curve, high = 40;
            Assert.True(double.IsNaN(Open(volts, high).Burned), "a far stronger one is not");
            while (high / low > 1.02)
            {
                double mid = Math.Sqrt(low * high);
                if (double.IsNaN(Open(volts, mid).Burned)) high = mid;
                else low = mid;
            }

            _out.WriteLine(FormattableString.Invariant($"{volts} V DC: breaks up to {low:F2} A (the datasheet's curve {curve} A)"));
            // over some 60 V the least current that keeps a silver arc, 0.4 A, bounds it; the datasheet's curve goes on down for the contacts' life
            Assert.InRange(low, 0.8 * curve, volts < 60 ? 1.8 * curve : 0.75);
        }

        /// <summary>Mains it opens at any phase: the arc goes out as the current passes nought, and its contacts last as the datasheet says (100 000 times at 10 A, 400 000 at 4 A).</summary>
        [Theory]
        [InlineData(10, 100e3)]
        [InlineData(4, 400e3)]
        public void ARelaysContactsLastAsLongAsSold(double amps, double sold)
        {
            double wear = 0, longest = 0;
            for (int k = 0; k < 12; k++)
            {
                var (contact, burned) = Open(230, amps, (k + 0.5) / 12);
                Assert.True(burned < 0.0101, $"out within half a period ({burned * 1e3:F1} ms)");
                longest = Math.Max(longest, burned);
                wear += contact.Wear / 12;
            }

            _out.WriteLine(FormattableString.Invariant($"230 V AC {amps} A: arcs of up to {longest * 1e3:F1} ms, {1 / wear:F0} openings (sold for {sold:F0})"));
            Assert.InRange(1 / wear, 0.5 * sold, 2 * sold);
        }

        [Theory]
        [InlineData(12, 1.0)]
        [InlineData(48, 5.0)]
        public void ADcArcAcrossARelaysGapIsKeptOnlyByEnoughVoltage(double volts, double amps)
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), mid = c.Node("mid");
            c.Add(new VoltageSource("V1", vcc, AnalogCircuit.Ground, new DcWaveform(volts)));
            var s = c.Add(new Switch("S1", vcc, mid, true));
            c.Add(new Resistor("RL", mid, AnalogCircuit.Ground, volts / amps));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            sim.Step(0.01);
            s.Closed = false;
            sim.Step(0.5);
            bool worn = sim.Events.Any(e => e.Code == EventCodes.ContactsWorn);
            _out.WriteLine($"{volts} V, {amps} A opened: arcing {s.Arcing}, arc energy {s.ArcEnergy:F3} J, contacts worn {s.Wear * 100:F1} %{(worn ? " (worn through)" : "")}");
            if (volts < 20)
            {
                Assert.False(s.Arcing);
                Assert.True(s.ArcEnergy < 1e-3, "12 V cannot keep a silver arc");
            }
            else
            {
                Assert.True(s.ArcEnergy > 1, "48 V keeps the arc across the 0.4 mm gap");
                Assert.True(worn, "a lasting DC arc wears the contacts through");
            }
        }
    }
}
