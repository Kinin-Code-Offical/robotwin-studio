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
    /// [hucre-yangini] A lithium cell that caught fire only cooled from there on. An 18650 gives off 1.28 to 1.63 times the
    /// electrical energy it held, and a fifth to a third of it stays in its body (NASA's fractional calorimeter, 49.7–75.2 kJ).
    /// </summary>
    public class CellFireTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public CellFireTests(ITestOutputHelper output) => _out = output;

        /// <summary>A cell alone in a room of this temperature until it fails, then for a while on.</summary>
        private static (Battery Cell, double Held, double Peak, AnalogSimulator Sim) Heated(BatteryChemistry chemistry, double ah, double soc, double roomC, double seconds)
        {
            var c = new AnalogCircuit();
            int p = c.Node("p");
            var cell = c.Add(new Battery("B1", p, 0, chemistry, 1, ah) { InitialStateOfCharge = soc });
            c.Add(new Resistor("R1", p, 0, 1e6));
            var sim = new AnalogSimulator(c, new AnalogOptions { AmbientTempC = roomC, MaxStep = 1.0, QuietMaxStep = 1.0 });
            sim.Initialize();
            double held = 0, peak = 0;
            for (double t = 0; t < seconds; t += 0.5)
            {
                if (!cell.IsFailed) held = cell.EnergyLeft;
                sim.Step(0.5);
                peak = Math.Max(peak, cell.Thermal.TemperatureC);
            }

            return (cell, held, peak, sim);
        }

        /// <summary>A quarter of 1.45 times what it held goes into its body: a full 3 Ah cell passes 400 °C, a half-charged one stays well below it.</summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(0.5)]
        [InlineData(0.1)]
        public void ABurningCellHeatsItself(double soc)
        {
            var (cell, held, peak, sim) = Heated(BatteryChemistry.LithiumIon, 3, soc, 131, 7200);
            Assert.Equal(EventCodes.BatteryRunaway, cell.FailureCode);
            double rise = 0.25 * 1.45 * held / cell.Thermal.ThermalCapacitance;
            _out.WriteLine($"{soc:P0}: {held / 1000:F1} kJ, {cell.Thermal.ThermalCapacitance:F1} J/K, {peak:F0} °C");
            Assert.InRange((peak - 130.5) / rise, 0.97, 1.03);   // it is over before the room takes much of it
            Assert.InRange(sim.Events.Count(e => e.Code == EventCodes.BatteryRunaway), 1, 1);
        }

        /// <summary>A lithium iron phosphate cell holds at 170 °C, fails at 195 °C and does not catch fire: it stays under the 259 °C a calorimeter saw.</summary>
        [Fact]
        public void AnIronPhosphateCellDoesNotCatchFire()
        {
            Assert.False(Heated(BatteryChemistry.LiFePO4, 1.5, 1, 170, 3600).Cell.IsFailed);
            var (cell, _, peak, _) = Heated(BatteryChemistry.LiFePO4, 1.5, 1, 200, 7200);
            _out.WriteLine($"{peak:F0} °C");
            Assert.Equal(EventCodes.BatteryOverheated, cell.FailureCode);
            Assert.InRange(peak, 205, 259);
        }

        /// <summary>A cell on the bench warms as the same cell in a world does: they held 81 and 47 J/K.</summary>
        [Theory]
        [InlineData("bat-18650", 0.3)]
        [InlineData("bat-aa", 0.5)]
        [InlineData("bat-3s-lipo", 0.3)]
        [InlineData("bat-4nimh", 0.4)]
        public void TheBenchWarmsACellAsTheWorldDoes(string preset, double ohm)
        {
            var sch = SpiceExportTests.Circuit("pil", (preset, "", "P GND"), ("resistor", FormattableString.Invariant($"power=1e6;resistance={ohm}"), "P GND"));
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-2 });
            sim.Initialize();
            sim.Step(10);
            var bench = compiled.Circuit.Devices.OfType<Battery>().Single();

            var w = new WorldDocument();
            var o = w.AddComponent(Lib, preset, new WorldPose { Z = 0.3 });
            var r = w.AddComponent(Lib, "resistor", new WorldPose { X = 0.3, Z = 0.3 });
            (r.Parameters["resistance"], r.Parameters["power"]) = (FormattableString.Invariant($"{ohm}"), "1e6");
            o.IsStatic = r.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = o.Id, Pin = "+" }, new CableEnd { ObjectId = r.Id, Pin = "A" }, 10);
            w.Connect(new CableEnd { ObjectId = o.Id, Pin = "-" }, new CableEnd { ObjectId = r.Id, Pin = "B" }, 10);
            using var run = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            for (int i = 0; i < 100; i++) run.Step(0.1);
            var cell = run.Compiled!.DevicesOf(run.Circuit!.ComponentRef(o.Id)!).OfType<Battery>().Single();
            // for the same heat: the world's wires take a little of the voltage
            double a = (bench.Thermal.TemperatureC - 25) / (bench.Current * bench.Current), b = (cell.Thermal.TemperatureC - 25) / (cell.Current * cell.Current);
            _out.WriteLine($"{preset}: {bench.Thermal.TemperatureC:F2} °C at {bench.Current:F2} A, {cell.Thermal.TemperatureC:F2} °C at {cell.Current:F2} A");
            Assert.InRange(bench.Thermal.TemperatureC - 25, 0.2, 60);
            Assert.InRange(a / b, 0.93, 1.07);
        }

        /// <summary>In a world a shorted cell burns, warms the one glued to it, and the ledger closes over all of it.</summary>
        [Fact]
        public void ABurningCellWarmsItsNeighbour()
        {
            var w = new WorldDocument();
            var bad = w.AddComponent(Lib, "bat-18650", new WorldPose { Z = 0.3 });
            var next = w.AddComponent(Lib, "bat-18650", new WorldPose { Y = 0.0185, Z = 0.3 });
            var far = w.AddComponent(Lib, "bat-18650", new WorldPose { Y = 0.5, Z = 0.3 });
            bad.IsStatic = next.IsStatic = far.IsStatic = true;
            w.Joints.Add(new WorldJoint { Id = "tut", Kind = WorldJointKind.Fixed, ObjectA = bad.Id, ObjectB = next.Id, Fastening = "epoksi" });
            w.Connect(new CableEnd { ObjectId = bad.Id, Pin = "+" }, new CableEnd { ObjectId = bad.Id, Pin = "-" }, 8);
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            r.Physics!.Energy.Reset();
            r.Physics.EnergyBalance();
            var cell = r.Compiled!.DevicesOf(r.Circuit!.ComponentRef(bad.Id)!).OfType<Battery>().Single();
            double peak = 0;
            for (int i = 0; i < 900 && (!cell.IsFailed || i < 600); i++)
            {
                r.Step(0.1);
                peak = Math.Max(peak, r.Physics.TemperatureOf(bad.Id));
            }

            for (int i = 0; i < 300; i++)
            {
                r.Step(0.1);
                peak = Math.Max(peak, r.Physics.TemperatureOf(bad.Id));
            }

            Assert.True(cell.IsFailed, $"{cell.Thermal.TemperatureC:F1} °C, {cell.Current:F1} A");
            double beside = r.Physics.TemperatureOf(next.Id), away = r.Physics.TemperatureOf(far.Id);
            _out.WriteLine($"{peak:F0} °C, beside {beside:F1}, away {away:F2}");
            Assert.InRange(peak, 350, 480);
            Assert.True(beside > away + 5);
            var rows = r.Physics.EnergyBalance();
            foreach (var row in rows.Where(e => e.Account is EnergyAccount.Chemical or EnergyAccount.Thermal or EnergyAccount.Electrical))
                Assert.True(Math.Abs(row.Unaccounted) < 5, $"{row.Account}: {row.Unaccounted} J");   // of the 41 kJ it held
        }
    }
}
