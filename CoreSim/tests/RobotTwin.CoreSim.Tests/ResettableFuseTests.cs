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
    /// [ptc-sigorta] A resettable fuse against its maker's sheets (Bourns MF-R and MF-MSMF): what it holds and trips at over the
    /// whole series, in the cold and the heat, how fast, what it takes while tripped, and that it conducts again.
    /// </summary>
    [Trait("Category", "Analog")]
    public class ResettableFuseTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public ResettableFuseTests(ITestOutputHelper output) => _out = output;

        /// <summary>A fuse behind a source of its highest voltage and what makes <paramref name="amps"/> flow through it while cold.</summary>
        private static (AnalogSimulator Sim, ResettableFuse Fuse, VoltageSource Source) Driven(Func<string, int, int, ResettableFuse> make, double amps, double roomC = 23)
        {
            var c = new AnalogCircuit();
            int top = c.Node("top"), mid = c.Node("mid");
            var f = make("F1", mid, AnalogCircuit.Ground);
            var v = c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, f.MaxVoltage));
            c.Add(new Resistor("R1", top, mid, f.MaxVoltage / amps - f.Resistance));
            c.Add(f);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, QuietMaxStep = 0.5, AmbientTempC = roomC });
            sim.Initialize();
            return (sim, f, v);
        }

        /// <summary>When it has brought the current down to a half (s), as time to trip is measured; NaN: it still conducts after <paramref name="seconds"/>.</summary>
        private static double TripTime(Func<string, int, int, ResettableFuse> make, double amps, double seconds, double roomC = 23)
        {
            var (sim, f, _) = Driven(make, amps, roomC);
            double step = Math.Min(0.5, seconds / 200);
            while (sim.Time < seconds)
            {
                sim.Step(step);
                if (f.Current < amps / 2) return sim.Time - step / 2;
            }

            return double.NaN;
        }

        /// <summary>
        /// The MF-R series' table: hold, trip (twice it), and the longest time at a third current. Eleven of these rows are in the
        /// model as a resistance, a power and three fitted heats, none as a current; the others are read between them.
        /// </summary>
        [Theory]
        [InlineData(0.10, 0.5, 4.0)]
        [InlineData(0.17, 0.85, 3.0)]
        [InlineData(0.25, 1.25, 2.5)]
        [InlineData(0.30, 1.5, 3.0)]
        [InlineData(0.40, 2.0, 3.8)]
        [InlineData(0.50, 2.5, 4.0)]
        [InlineData(0.65, 3.25, 5.3)]
        [InlineData(0.75, 3.75, 6.3)]
        [InlineData(0.90, 4.5, 7.2)]
        [InlineData(1.10, 5.5, 6.6)]
        [InlineData(1.35, 6.75, 7.3)]
        [InlineData(1.60, 8.0, 8.0)]
        [InlineData(1.85, 9.25, 8.7)]
        [InlineData(2.50, 12.5, 10.3)]
        [InlineData(3.00, 15.0, 10.8)]
        [InlineData(4.00, 20.0, 12.7)]
        [InlineData(5.00, 25.0, 14.5)]
        [InlineData(6.00, 30.0, 16.0)]
        [InlineData(7.00, 35.0, 17.5)]
        [InlineData(8.00, 40.0, 18.8)]
        [InlineData(9.00, 40.0, 20.0)]
        public void ARadialOneHoldsAndTripsAsItsSheetSays(double hold, double amps, double longest)
        {
            ResettableFuse Make(string id, int a, int b) => ResettableFuse.Radial(id, a, b, hold);
            double t = TripTime(Make, amps, longest * 1.5), slow = TripTime(Make, 2 * hold, 3600);
            _out.WriteLine($"{hold} A: at {amps} A in {t:F2} s (sheet: at most {longest}), at {2 * hold} A in {slow:F0} s");
            Assert.True(double.IsNaN(TripTime(Make, hold, 3600)), "it holds its hold current for an hour");
            Assert.False(double.IsNaN(slow), "it trips at its trip current");
            // the sheet's own typical curve passes its longest time at a quarter of an ampere: a tenth is left over it
            Assert.InRange(t, longest / 10, longest * 1.1);
        }

        /// <summary>The surface-mount one's hold current at the sheet's room temperatures, and the radial one's hold and trip currents.</summary>
        [Theory]
        [InlineData(-40, 0.77, 0.78)]
        [InlineData(-20, 0.68, 0.68)]
        [InlineData(0, 0.59, 0.60)]
        [InlineData(23, 0.50, 0.50)]
        [InlineData(40, 0.44, 0.41)]
        [InlineData(50, 0.40, 0.36)]
        [InlineData(60, 0.37, 0.32)]
        [InlineData(70, 0.33, 0.27)]
        [InlineData(85, 0.29, 0.20)]
        public void InTheHeatItHoldsLess(double roomC, double surface, double radial)
        {
            ResettableFuse Radial(string id, int a, int b) => ResettableFuse.Radial(id, a, b, 0.5);
            Assert.True(double.IsNaN(TripTime(ResettableFuse.Msmf050, surface, 3600, roomC)));
            Assert.False(double.IsNaN(TripTime(ResettableFuse.Msmf050, 2 * surface, 3600, roomC)));
            Assert.True(double.IsNaN(TripTime(Radial, radial, 3600, roomC)));
            Assert.False(double.IsNaN(TripTime(Radial, 2 * radial, 3600, roomC)));
        }

        /// <summary>The surface-mount one's typical time to trip, read off the sheet's curve: over five thousand times in time, within a factor 1.7.</summary>
        [Theory]
        [InlineData(1.43, 15)]
        [InlineData(1.66, 7)]
        [InlineData(1.96, 3)]
        [InlineData(2.61, 0.7)]
        [InlineData(3.68, 0.15)]
        [InlineData(4.66, 0.07)]
        [InlineData(7.84, 0.015)]
        [InlineData(15.0, 0.003)]
        public void ItTripsAsFastAsItsCurve(double amps, double seconds)
        {
            double t = TripTime(ResettableFuse.Msmf050, amps, seconds * 5);
            _out.WriteLine($"{amps} A: {t * 1000:F1} ms (curve {seconds * 1000:F1})");
            Assert.InRange(t, seconds / 1.7, seconds * 1.7);
        }

        [Fact]
        public void TrippedItTakesItsSheetsPowerAndConductsAgainOnceItIsCold()
        {
            var (sim, f, v) = Driven(ResettableFuse.Msmf050, 8);
            for (int i = 0; i < 600; i++) sim.Step(0.1);
            _out.WriteLine($"tripped: {f.Power:F3} W at {f.CoreC:F1} °C, {f.EffectiveResistance:F0} Ω, rest {f.Thermal!.TemperatureC:F1} °C");
            Assert.True(f.Tripped);
            Assert.InRange(f.Power, 0.72, 0.88);          // the sheet: 0.8 W, typical
            Assert.InRange(f.Current, 0.045, 0.06);
            Assert.False(f.IsFailed);

            v.Waveform = new DcWaveform(0);
            for (int i = 0; i < 3000; i++) sim.Step(0.1);
            Assert.False(f.Tripped);
            Assert.Equal(f.Resistance, f.EffectiveResistance, 2);
            Assert.Equal(new[] { EventCodes.FuseTripped, EventCodes.FuseReset }, sim.DrainEvents().Select(e => e.Code));
        }

        /// <summary>Steps ten times shorter give the same time: the step follows the core's own pace.</summary>
        [Fact]
        public void TheStepDoesNotSetTheTripTime()
        {
            foreach (double amps in new[] { 1.5, 4.0, 20.0 })
            {
                double At(double most)
                {
                    var (_, f, _) = Driven(ResettableFuse.Msmf050, amps);
                    var c = new AnalogCircuit();
                    int top = c.Node("top"), mid = c.Node("mid");
                    c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, 15));
                    c.Add(new Resistor("R1", top, mid, 15 / amps - f.Resistance));
                    var fuse = c.Add(ResettableFuse.Msmf050("F1", mid, AnalogCircuit.Ground));
                    var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = most, AmbientTempC = 23 });
                    sim.Initialize();
                    while (!fuse.Tripped && sim.Time < 60) sim.Step(0.01);
                    return sim.DrainEvents().First(e => e.Code == EventCodes.FuseTripped).Time;
                }

                double coarse = At(0.01), fine = At(amps > 10 ? 1e-5 : 1e-4);
                _out.WriteLine($"{amps} A: {coarse * 1000:F3} ms, {fine * 1000:F3} ms");
                Assert.InRange(coarse / fine, 0.93, 1.07);
            }
        }

        /// <summary>A board on USB with its 5V pin shorted, freed again, then given too much.</summary>
        [Theory]
        [InlineData("arduino-uno")]
        [InlineData("arduino-nano")]
        public void ABoardsUsbFuseTripsAndComesBack(string board)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, board, new GridPoint(0, 0));
            var s = sch.AddPart(Lib, "switch", new GridPoint(30, 0));
            ToleranceAndSourceTests.Tie(sch, u, "5V", "RAIL");
            ToleranceAndSourceTests.Tie(sch, u, "GND1", "GND");
            ToleranceAndSourceTests.Tie(sch, s, "A", "RAIL");
            ToleranceAndSourceTests.Tie(sch, s, "B", "GND");
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            compiled.Circuit.Devices.OfType<UsbPort>().Single().CurrentLimit = 50;   // [usb-portu] a computer without a switch before its port: that would act first
            var fuse = compiled.Circuit.Devices.OfType<ResettableFuse>().Single();
            var short_ = compiled.DevicesOf(s.RefDes).OfType<Switch>().Single();
            double Rail() => compiled.PinVoltage(sim, u.RefDes, "5V");

            for (int i = 0; i < 100; i++) sim.Step(1e-3);
            double before = Rail();
            Assert.InRange(before, 4.5, 5.0);

            short_.Closed = true;
            for (int i = 0; i < 200; i++) sim.Step(1e-3);
            Assert.True(fuse.Tripped);
            for (int i = 0; i < 500; i++) sim.Step(1e-2);   // its core trips at once, the rest of it has to warm up first
            Assert.InRange(Math.Abs(fuse.Current), 0.1, 0.25);   // 0.8 W at five volts
            var told = CircuitDiagnostics.Analyze(sch, Lib, compiled, sim).Single(d => d.Code == "FUSE_TRIPPED");
            Assert.Contains("USB sigortası", told.Title);
            Assert.Contains("USB fuse", told.InEnglish().Title);

            short_.Closed = false;
            for (int i = 0; i < 6000; i++) sim.Step(1e-2);
            Assert.False(fuse.Tripped);
            Assert.False(fuse.IsFailed);
            Assert.Equal(before, Rail(), 2);
        }

        [Theory]
        [InlineData(48, false)]
        [InlineData(100, true)]   // it bears sixty
        public void TooMuchVoltageAcrossATrippedOneBurnsIt(double volts, bool burnt)
        {
            var c = new AnalogCircuit();
            int supply = c.Node("supply"), load = c.Node("load");
            c.Add(new VoltageSource("V1", supply, 0, volts));
            var fuse = c.Add(ResettableFuse.Radial("F1", supply, load, 0.5));
            c.Add(new Resistor("R1", load, 0, 10));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int i = 0; i < 5000; i++) sim.Step(1e-3);
            Assert.True(fuse.Tripped);
            Assert.Equal(burnt, fuse.IsFailed);
            Assert.Equal(burnt, sim.DrainEvents().Any(e => e.Code == EventCodes.FuseBlown));
        }

        [Fact]
        public void TheLibrarysPolyfuseIsOne()
        {
            var sch = new Schematic();
            sch.AddPart(Lib, "polyfuse-500mA", new GridPoint(0, 0));
            var fuse = CircuitCompiler.Compile(sch, Lib).Circuit.Devices.OfType<ResettableFuse>().Single();
            Assert.Equal((0.5, 60.0), (fuse.Hold, fuse.MaxVoltage));
            Assert.Equal(0.562, fuse.Resistance, 6);
        }
    }
}
