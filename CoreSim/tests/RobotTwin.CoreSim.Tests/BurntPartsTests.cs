using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yanan-acilir] What burns out as a short does not carry its supply's current for ever: its wires melt and it is open.</summary>
    public class BurntPartsTests
    {
        private readonly ITestOutputHelper _out;

        public BurntPartsTests(ITestOutputHelper output) => _out = output;

        private static void Until(AnalogSimulator sim, double seconds, Func<bool> done)
        {
            double end = sim.Time + seconds;
            while (sim.Time < end - 1e-9 && !done()) sim.Step(1e-3);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]   // turned round: its body diode carries the current, and goes with the die it lies in
        public void AMosfetAcrossASupplyBurnsShortAndThenOpen(bool turned)
        {
            var c = new AnalogCircuit();
            int v = c.Node("v");
            var supply = c.Add(new VoltageSource("V1", v, 0, 48) { SeriesResistance = 0.05 });
            var q = c.Add(new Mosfet("Q1", turned ? 0 : v, v, turned ? v : 0) { ThermalResistance = 300, ThermalCapacitance = 0.05, MaxDrainSourceVoltage = 30 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize();
            double hottest = 0;
            bool wasShort = false;
            Until(sim, 1, () =>
            {
                hottest = Math.Max(hottest, q.Thermal!.TemperatureC);
                wasShort |= q.Failure == FailureMode.Short;
                return q.Failure == FailureMode.Open;
            });
            _out.WriteLine($"{hottest:F0} °C, {string.Join(" / ", sim.Events.Select(e => $"{e.Time * 1000:F2} ms {e.Code}"))}; {q.FailureReasonEnglish}");
            Assert.True(wasShort);
            Assert.Equal(FailureMode.Open, q.Failure);
            Assert.Equal(EventCodes.ShortedPartOpened, sim.Events.Last(e => e.DeviceId == "Q1").Code);
            Assert.NotEqual(EventCodes.ShortedPartOpened, q.FailureCode);   // why it failed first
            Until(sim, 0.01, () => false);
            Assert.InRange(Math.Abs(supply.Current), 0, 1e-3);
            Assert.InRange(hottest, 150, 661);
            q.Repair();
            Until(sim, 1e-3, () => false);
            Assert.InRange(Math.Abs(supply.Current), 1, 1000);   // a new one carries again
        }

        [Fact]
        public void ABurstCapacitorBoilsDryAndLetsGo()
        {
            var c = new AnalogCircuit();
            int v = c.Node("v");
            var supply = c.Add(new VoltageSource("V1", v, 0, 12) { SeriesResistance = 0.05 });
            var cap = c.Add(new Capacitor("C1", 0, v, 1000e-6) { SeriesResistance = 0.02, VoltageRating = 16, Polarized = true });   // the wrong way round
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            Until(sim, 0.05, () => cap.IsFailed);
            Assert.Equal(FailureMode.Short, cap.Failure);
            Until(sim, 0.02, () => false);
            double watts = cap.HeatNow, needs = 1e4 * 0.5 * 1000e-6 * 16 * 16;
            Assert.InRange(watts, 0.07 * 100 * 100 * 0.98, 0.07 * 100 * 100 * 1.02);   // 12 V over 0.12 Ω: 100 A in its 70 mΩ
            double start = sim.Time - 0.02;
            Until(sim, 30, () => cap.Failure == FailureMode.Open);
            _out.WriteLine($"{watts:F0} W for {sim.Time - start:F2} s ({needs / watts:F2} s)");
            Assert.InRange((sim.Time - start) * watts / needs, 0.97, 1.03);
            Until(sim, 0.01, () => false);
            Assert.InRange(Math.Abs(supply.Current), 0, 1e-6);
            cap.Repair();
            Assert.False(cap.IsFailed);
        }

        [Fact]
        public void ABurntBatteryTakesNoMoreCharge()
        {
            var c = new AnalogCircuit();
            int v = c.Node("v");
            var supply = c.Add(new VoltageSource("V1", v, 0, 24) { SeriesResistance = 0.02 });
            var cell = c.Add(new Battery("B1", v, 0, BatteryChemistry.LithiumIon, 1, 0.3));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            Until(sim, 5, () => cell.IsFailed);
            Assert.Equal(EventCodes.BatteryRunaway, cell.FailureCode);
            double burnt = cell.Thermal.TemperatureC;
            Until(sim, 5, () => false);   // [hucre-yangini] its own fire is over by then
            double spent = cell.Thermal.TemperatureC;
            Until(sim, 5, () => false);
            _out.WriteLine($"{burnt:F0} °C burnt, {cell.Thermal.TemperatureC:F0} °C 5 s later, {supply.Current:G3} A, charge {cell.StateOfCharge:G3}");
            Assert.InRange(burnt, 130, 135);
            Assert.InRange(spent, 350, 480);
            Assert.InRange(cell.Thermal.TemperatureC, 25, spent);
            Assert.InRange(Math.Abs(supply.Current), 0, 1e-3);
            Assert.Equal(0, cell.StateOfCharge);
        }

        [Fact]
        public void AStepperDriverFedByItsOutputsBurnsOpen()
        {
            var c = new AnalogCircuit();
            int v = c.Node("v"), vdd = c.Node("vdd");
            var supply = c.Add(new VoltageSource("V1", v, 0, 24) { SeriesResistance = 1 });
            c.Add(new VoltageSource("V2", vdd, 0, 5));
            // both outputs of each phase tied to the supply, its own supply pin to ground: the current goes through the bridges' body diodes, on or off
            var chip = c.Add(new StepperDriver("U1", StepperChip.A4988, 0, 0, v, v, v, v, vdd, 0, 0, vdd, 0, 0, 0, 0, 0));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            Until(sim, 60, () => chip.IsFailed);
            _out.WriteLine($"{chip.Thermal.TemperatureC:F0} °C after {sim.Time:F2} s, {chip.FailureReasonEnglish}");
            Assert.Equal(FailureMode.Open, chip.Failure);
            Assert.InRange(chip.Thermal.TemperatureC, 250, 260);
            Until(sim, 0.05, () => false);
            Assert.InRange(Math.Abs(supply.Current), 0, 1e-2);
        }

        /// <summary>[yanan-acilir] A module's ground copper: IPC-2221's 20 K at 17 A, and by its heat alone when a supply is shorted through it.</summary>
        [Fact]
        public void AModulesGroundCopperWarmsAsATrackAndMeltsAcrossASupply()
        {
            GroundCopper Tie(double volts, double inside, double seconds, out double opened, out string code)
            {
                var c = new AnalogCircuit();
                int a = c.Node("a");
                c.Add(new VoltageSource("V1", a, 0, volts) { SeriesResistance = inside });
                var tie = c.Add(new GroundCopper("U1.GNDTIE", a, 0, 0.001));
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
                sim.Initialize();
                Until(sim, seconds, () => tie.IsFailed);
                (opened, code) = (sim.Time, tie.FailureCode);
                return tie;
            }

            var warm = Tie(17.2 * 1.001, 1.0, 15, out _, out string none);   // 17.2 A
            Assert.Equal(string.Empty, none);
            Assert.InRange(warm.Thermal!.TemperatureC - 25, 19, 23);

            var burnt = Tie(12, 0.02, 1, out double at, out string melted);
            // ∫I²·dt to the melting point by its heat alone: C/R0 · ln(1 + α·ΔT)/α, a little more for the last step
            double joules = 8960.0 * 385 * 10e-3 * 35e-6 * (0.001 * 10e-3 * 35e-6 / 1.72e-8), action = joules / 0.001 * Math.Log(1 + 3.93e-3 * 1060) / 3.93e-3;
            double amperes = 12 / 0.0225;   // over its resistance's middle
            _out.WriteLine($"17.2 A: {warm.Thermal.TemperatureC:F1} °C; 12 V: open after {at * 1000:F1} ms ({action / amperes / amperes * 1000:F1} ms), {burnt.FailureReasonEnglish}");
            Assert.Equal(EventCodes.GroundCopperMelted, melted);
            Assert.InRange(at / (action / amperes / amperes), 0.85, 1.2);
            Assert.InRange(burnt.Thermal!.TemperatureC, 1000, 1086);
        }

        /// <summary>Every part of the library, wired at random across a stiff supply: what has burnt out is not red hot seconds later.</summary>
        [Fact]
        public void NoPartOfTheLibraryRunsOnRedHot()
        {
            var lib = PartLibrary.Default;
            int hunt = int.TryParse(Environment.GetEnvironmentVariable("HUNT"), out int h) ? Math.Max(1, h) : 1;
            var ids = lib.Parts.Select(p => p.Id).Concat(lib.Presets.Select(p => p.Id)).Distinct()
                .Where(id => !(id.Contains("lamp") || id.Contains("wire") || id.Contains("fuse"))).ToList();   // (these are meant to glow)
            var hot = new System.Collections.Concurrent.ConcurrentBag<string>();
            int circuits = 0;
            System.Threading.Tasks.Parallel.ForEach(ids.SelectMany(id => Enumerable.Range(0, 3 * hunt).Select(s => (Id: id, Seed: s))), x =>
            {
                var rng = new Random(x.Seed * 7919 + x.Id.Aggregate(17, (a, ch) => a * 31 + ch));
                var sch = new Schematic();
                var psu = sch.AddPart(lib, "psu-12v", new GridPoint(0, 0));
                psu.Parameters["voltage"] = new[] { "5", "12", "24", "48" }[rng.Next(4)];
                ToleranceAndSourceTests.Tie(sch, psu, "+", "V");
                ToleranceAndSourceTests.Tie(sch, psu, "-", "GND");
                var part = sch.AddPart(lib, x.Id, new GridPoint(40, 0));
                foreach (var pin in lib.Get(part.PartId).Pins)
                    if (rng.Next(5) is var n && n < 4) ToleranceAndSourceTests.Tie(sch, part, pin.Name, n < 2 ? "V" : "GND");
                try
                {
                    var compiled = CircuitCompiler.Compile(sch, lib);
                    var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
                    sim.Initialize();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (sim.Time < 3 && clock.Elapsed.TotalSeconds < 1) sim.Step(5e-3);
                    if (sim.Time < 3) return;   // (a gate that feeds itself)
                    System.Threading.Interlocked.Increment(ref circuits);
                    foreach (var d in compiled.DevicesOf(part.RefDes))
                        if (d.IsFailed && ThermalState.Of(d) is { TemperatureC: > 700 } a) hot.Add($"{x.Id} {x.Seed}: {d.Id} burnt out ({d.Failure}) and at {a.TemperatureC:F0} °C");
                        else if (!d.IsFailed && ThermalState.Of(d) is { TemperatureC: > 300 } b) hot.Add($"{x.Id} {x.Seed}: {d.Id} works on at {b.TemperatureC:F0} °C");
                }
                catch (AnalogSimulationException)
                {
                    // an ammeter straight across the supply: no circuit
                }
            });
            _out.WriteLine($"{circuits} circuits");
            Assert.True(hot.IsEmpty, string.Join("\n", hot.OrderBy(t => t).Take(12)));
            Assert.True(circuits > ids.Count);
        }
    }
}
