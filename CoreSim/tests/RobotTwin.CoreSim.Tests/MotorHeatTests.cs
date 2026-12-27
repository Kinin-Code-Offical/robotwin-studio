using System;
using System.Globalization;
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
    /// <summary>[motor-isi] A motor in a circuit is made of what it is in a world: it warms, and burns when it is held, as soon as there.</summary>
    public class MotorHeatTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public MotorHeatTests(ITestOutputHelper output) => _out = output;

        private static (string A, string B) Leads(string preset) => preset.EndsWith("-encoder") ? ("M1", "M2") : ("A", "B");

        private static double Rated(string preset)
        {
            var p = Lib.FindPreset(preset)!;
            return SiValue.Parse(Lib.ResolveParameters(Lib.Find(p.PartId)!, p, new System.Collections.Generic.Dictionary<string, string>())["voltage"], 6);
        }

        private static (DcMotor Motor, Action<double> Step, IDisposable? Owner) Bench(string preset, double volts, string more = "")
        {
            var (a, b) = Leads(preset);
            string nets = string.Join(" ", Lib.Find(Lib.FindPreset(preset)!.PartId)!.Pins.Select(p => p.Name == a ? "V" : p.Name == b ? "GND" : "-"));
            var compiled = CircuitCompiler.Compile(SpiceExportTests.Circuit("motor", ("dc-source", FormattableString.Invariant($"voltage={volts};rs=0.05"), "V GND"), ("gnd", "", "GND"), (preset, more, nets)), Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3, EnableDamage = true, AmbientTempC = 25 });
            sim.Initialize();
            return (compiled.Circuit.Devices.OfType<DcMotor>().Single(), dt => sim.Step(dt), null);
        }

        private static (DcMotor Motor, Action<double> Step, IDisposable? Owner) World(string preset, double volts, string more = "")
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var supply = w.AddComponent(Lib, "psu-5v", new WorldPose { X = 0.5, Z = 0.02 });
            supply.Parameters["voltage"] = volts.ToString(CultureInfo.InvariantCulture);
            supply.IsStatic = true;
            var motor = w.AddComponent(Lib, preset, new WorldPose { Z = 0.2 });
            motor.IsStatic = true;
            foreach (var one in more.Split(';', StringSplitOptions.RemoveEmptyEntries)) motor.Parameters[one.Split('=')[0]] = one.Split('=')[1];
            var (a, b) = Leads(preset);
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = a }, 8);   // thick: a thin cable's drop is the world's own
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = b }, 8);
            var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            return (r.Compiled!.DevicesOf(r.Circuit!.ComponentRef(motor.Id)!).OfType<DcMotor>().Single(), dt => r.Step(dt), r);
        }

        /// <summary>The winding's and the housing's rise over the room after so long (s), and when it burnt.</summary>
        private static (double Winding, double Housing, double Burnt) After((DcMotor Motor, Action<double> Step, IDisposable? Owner) rig, bool held, double seconds)
        {
            double burnt = double.NaN;
            for (double t = 0.05; t < seconds + 1e-9; t += 0.05)
            {
                if (held) rig.Motor.Jammed = true;
                rig.Step(0.05);
                if (rig.Motor.IsFailed && double.IsNaN(burnt)) burnt = t;
            }

            rig.Owner?.Dispose();
            return (rig.Motor.Thermal.TemperatureC - 25, rig.Motor.CaseTemperatureC - 25, burnt);
        }

        [Theory]
        [InlineData("motor-tt", true, 30)]
        [InlineData("motor-tt", false, 60)]
        [InlineData("motor-n20", true, 60)]
        [InlineData("motor-n20", false, 60)]
        [InlineData("motor-25ga370", true, 60)]
        [InlineData("motor-jga25-12v", true, 60)]
        [InlineData("motor-130", true, 60)]
        [InlineData("motor-n20-encoder", true, 60)]
        [InlineData("motor-jga25-encoder", true, 60)]
        [InlineData("motor-8520", false, 60)]
        [InlineData("motor-0720", false, 60)]
        [InlineData("bldc-2204", false, 60)]
        [InlineData("motor-2212-1000kv", false, 60)]
        public void AMotorWarmsOnTheBenchAsInAWorld(string preset, bool held, double seconds)
        {
            double volts = Rated(preset);
            var bench = After(Bench(preset, volts), held, seconds);
            var world = After(World(preset, volts), held, seconds);
            _out.WriteLine(FormattableString.Invariant($"{preset} at {volts} V, {(held ? "held" : "free")}, {seconds} s: bench {bench.Winding:0.0} / {bench.Housing:0.0} K, world {world.Winding:0.0} / {world.Housing:0.0} K"));
            Assert.InRange(bench.Winding, 0.92 * world.Winding - 0.5, 1.08 * world.Winding + 0.5);
            Assert.InRange(bench.Housing, 0.88 * world.Housing - 0.5, 1.12 * world.Housing + 0.5);
        }

        /// <summary>A yellow gear motor held at 6 V burns within two minutes; on the bench it never did, and a coreless one there in a third of its time.</summary>
        [Theory]
        [InlineData("motor-tt", 6.0, 120)]
        [InlineData("motor-8520", 3.7, 30)]
        [InlineData("motor-0720", 3.7, 60)]
        public void AHeldMotorBurnsOnTheBenchWhenItDoesInAWorld(string preset, double volts, double seconds)
        {
            double bench = After(Bench(preset, volts), true, seconds).Burnt, world = After(World(preset, volts), true, seconds).Burnt;
            _out.WriteLine(FormattableString.Invariant($"{preset}: bench {bench:0.0} s, world {world:0.0} s"));
            Assert.InRange(bench / world, 0.85, 1.15);
        }

        /// <summary>What a motor's data sheet says of it holds in both: its heat capacity was read on the bench alone.</summary>
        [Theory]
        [InlineData("motor-25ga370", "cth=20")]
        [InlineData("motor-tt", "cth=12")]
        [InlineData("motor-n20", "rth=25;cth=8")]
        public void ItsOwnFiguresHoldInBoth(string preset, string figures)
        {
            double volts = Rated(preset);
            var plain = After(World(preset, volts), true, 20);
            var bench = After(Bench(preset, volts, figures), true, 20);
            var world = After(World(preset, volts, figures), true, 20);
            _out.WriteLine(FormattableString.Invariant($"{preset} {figures}: bench {bench.Winding:0.0} / {bench.Housing:0.0} K, world {world.Winding:0.0} / {world.Housing:0.0} K; as it comes {plain.Winding:0.0} / {plain.Housing:0.0} K"));
            Assert.InRange(bench.Winding / world.Winding, 0.92, 1.08);
            Assert.True(Math.Abs(world.Winding - plain.Winding) > 0.05 * plain.Winding, "its own figures change nothing in a world");
        }

        /// <summary>Held long enough it settles where its resistances put it, whatever box its gears are in.</summary>
        [Fact]
        public void ItSettlesWhereItsResistancesPutIt()
        {
            var (motor, step, _) = Bench("motor-tt", 1.5);
            motor.Jammed = true;
            for (int i = 0; i < 9000; i++) step(1);
            double rise = motor.Thermal.TemperatureC - 25, by = motor.CopperLoss * motor.Thermal.ThermalResistance;
            _out.WriteLine(FormattableString.Invariant($"{motor.CopperLoss:0.000} W over {motor.Thermal.ThermalResistance:0.0} K/W: {rise:0.00} K, by hand {by:0.00}"));
            Assert.InRange(rise / by, 0.995, 1.005);
        }
    }
}
