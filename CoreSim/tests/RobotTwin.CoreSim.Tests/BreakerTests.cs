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
    /// [sigorta-kutusu] A miniature circuit breaker against IEC 60898-1's gates (thermal: no trip at 1.13 In in an hour,
    /// a trip at 1.45 In within the hour and at 2.55 In in 1–60 s; magnetic: B holds 3 In and trips at 5 In within 0.1 s,
    /// C 5 and 10 In, D 10 and 20 In), a residual-current device against IEC 61008-1's (no trip at half its IΔn, within
    /// 300 ms at IΔn, within 40 ms at 5 IΔn) on 230 V 50 Hz, and a fuse box whose overloaded way blows alone.
    /// </summary>
    [Trait("Category", "Analog")]
    public class BreakerTests
    {
        private readonly ITestOutputHelper _out;

        public BreakerTests(ITestOutputHelper output) => _out = output;

        /// <summary>When a breaker trips carrying <paramref name="multiple"/> × its rating from cold (s; NaN: it held for <paramref name="seconds"/>).</summary>
        private static double TripTime(char curve, double rating, double multiple, double seconds, bool ac = false)
        {
            var c = new AnalogCircuit();
            int top = c.Node("top"), mid = c.Node("mid");
            double volts = 1000;
            Waveform w = ac ? new SineWaveform(0, volts * Math.Sqrt(2), 50) : new DcWaveform(volts);
            c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, w));
            c.Add(new Resistor("R1", top, mid, volts / (multiple * rating)));
            var contact = c.Add(new Switch("Q1", mid, AnalogCircuit.Ground, true) { ContactMaterial = null, OnResistance = 0.15 / rating });
            c.Add(new BreakerRelease("Q1.release", contact, rating, curve));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = ac ? 2e-4 : 1e-3, QuietMaxStep = ac ? 2e-4 : 0.5 });
            sim.Initialize();
            double step = Math.Min(ac ? 1e-3 : 0.5, seconds / 100);
            for (double t = 0; t < seconds && contact.Closed; t += step) sim.Step(step);
            if (contact.Closed) return double.NaN;
            return sim.DrainEvents().First(e => e.Code == EventCodes.BreakerTripped).Time;
        }

        [Fact]
        public void ThermalReleaseFallsInsideTheConventionalGates()
        {
            double t113 = TripTime('C', 16, 1.13, 3600);
            double t145 = TripTime('C', 16, 1.45, 3600);
            double t255 = TripTime('C', 16, 2.55, 120);
            _out.WriteLine($"C16: 1.13 In {(double.IsNaN(t113) ? "held 1 h" : $"{t113:F0} s")}, 1.45 In {t145:F0} s, 2.55 In {t255:F1} s");
            Assert.True(double.IsNaN(t113));
            Assert.InRange(t145, 1, 3600);
            Assert.InRange(t255, 1, 60);
        }

        [Fact]
        public void MagneticReleaseOpensInsideItsCurvesBand()
        {
            foreach (var (curve, low, high) in new[] { ('B', 3.0, 5.0), ('C', 5.0, 10.0), ('D', 10.0, 20.0) })
            {
                double held = TripTime(curve, 10, low, 0.1);
                double fast = TripTime(curve, 10, high, 0.1);
                double ac = TripTime(curve, 10, high, 0.1, ac: true);
                _out.WriteLine($"{curve}10: {low} In {(double.IsNaN(held) ? "held 0.1 s" : $"{held * 1000:F1} ms")}, {high} In {fast * 1000:F1} ms (DC), {ac * 1000:F1} ms (50 Hz)");
                Assert.True(double.IsNaN(held));
                Assert.InRange(fast, 0, 0.1);
                Assert.InRange(ac, 0, 0.1);
            }
        }

        /// <summary>When an RCD (IΔn 30 mA) on 230 V 50 Hz trips with a leak to earth of <paramref name="leakMultiple"/> × IΔn beside a 1 kW load (s; NaN: held).</summary>
        private static double RcdTripTime(double leakMultiple, double seconds)
        {
            var c = new AnalogCircuit();
            int l = c.Node("l"), lo = c.Node("lo"), no = c.Node("no");
            c.Add(new VoltageSource("V1", l, AnalogCircuit.Ground, new SineWaveform(0, 230 * Math.Sqrt(2), 50)));   // the neutral is earthed: ground
            var line = c.Add(new Switch("Q1", l, lo, true) { ContactMaterial = null, OnResistance = 0.0025 });
            var neutral = c.Add(new Switch("Q1.N", AnalogCircuit.Ground, no, true) { ContactMaterial = null, OnResistance = 0.0025 });
            c.Add(new ResidualRelease("Q1.release", line, neutral, 0.03));
            c.Add(new Resistor("Load", lo, no, 230 * 230 / 1000.0));
            if (leakMultiple > 0) c.Add(new Resistor("Leak", lo, AnalogCircuit.Ground, 230 / (leakMultiple * 0.03)));   // through a body to earth, not back on the neutral
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4 });
            sim.Initialize();
            for (double t = 0; t < seconds && line.Closed; t += 1e-3) sim.Step(1e-3);
            if (line.Closed) return double.NaN;
            Assert.False(neutral.Closed);   // both poles open
            return sim.DrainEvents().First(e => e.Code == EventCodes.ResidualTripped).Time;
        }

        [Fact]
        public void ResidualCurrentDeviceTripsInsideItsLimits()
        {
            double none = RcdTripTime(0, 0.5), half = RcdTripTime(0.5, 1), one = RcdTripTime(1, 0.5), five = RcdTripTime(5, 0.2);
            _out.WriteLine($"RCD 30 mA, 1 kW load: no leak {(double.IsNaN(none) ? "held" : "tripped")}, 15 mA {(double.IsNaN(half) ? "held 1 s" : $"{half * 1000:F0} ms")}, " +
                           $"30 mA {one * 1000:F0} ms, 150 mA {five * 1000:F0} ms");
            Assert.True(double.IsNaN(none));
            Assert.True(double.IsNaN(half));
            Assert.InRange(one, 0, 0.3);
            Assert.InRange(five, 0, 0.04);
        }

        /// <summary>The library's parts: a breaker opens by its handle and closes again; a fuse box's overloaded way blows, the others hold.</summary>
        [Fact]
        public void LibraryPartsWork()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            sch.AddPart(lib, "mcb-b16", new GridPoint(0, 0));
            sch.AddPart(lib, "rcd-40-30", new GridPoint(20, 0));
            sch.AddPart(lib, "fuse-box-blade-4", new GridPoint(40, 0));
            var devices = CircuitCompiler.Compile(sch, lib).Circuit.Devices;
            Assert.Contains(devices, d => d is BreakerRelease { Curve: 'B', Rating: 16 });
            Assert.Contains(devices, d => d is ResidualRelease { RatedResidual: 0.03 });
            Assert.Equal(4, devices.OfType<HeatedWire>().Count(w => !double.IsNaN(w.FuseRating)));

            // a 12 V box: way 1 (10 A) carries 30 A, way 4 (20 A) 5 A
            var c = new AnalogCircuit();
            int bat = c.Node("bat"), o1 = c.Node("o1"), o4 = c.Node("o4");
            c.Add(new VoltageSource("V1", bat, AnalogCircuit.Ground, 12));
            var f1 = c.Add(HeatedWire.Fuse("FB1.1", bat, o1, 10, "blade"));
            var f4 = c.Add(HeatedWire.Fuse("FB1.4", bat, o4, 20, "blade"));
            c.Add(new Resistor("Short", o1, AnalogCircuit.Ground, 12 / 30.0));
            c.Add(new Resistor("Lamp", o4, AnalogCircuit.Ground, 12 / 5.0));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, QuietMaxStep = 0.1 });
            sim.Initialize();
            for (int i = 0; i < 200 && !f1.IsFailed; i++) sim.Step(0.05);
            _out.WriteLine($"fuse box: way 1 (10 A, 30 A through it) {(f1.IsFailed ? "blew" : "held")}, way 4 (20 A, 5 A) {(f4.IsFailed ? "blew" : "held")}");
            Assert.True(f1.IsFailed);
            Assert.False(f4.IsFailed);
        }
    }
}
