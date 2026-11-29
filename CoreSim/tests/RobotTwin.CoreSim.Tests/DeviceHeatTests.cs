using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [shared] A circuit part's own temperature lives in the world's heat network: its node (its body, or the board it is on)
    /// is its ambient, and its datasheet resistance is split between the part and that node, so the two agree.
    /// </summary>
    public class DeviceHeatTests
    {
        private readonly ITestOutputHelper _out;

        public DeviceHeatTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private static (WorldDocument World, WorldObject Resistor) Circuit(bool powered)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var res = w.AddComponent(Lib, "res-10R-2W", new WorldPose { Z = 0.05 });
            res.MassKg = 0.002;   // a 2 W resistor's couple of grams (its body's heat capacity)
            if (powered)
            {
                var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.2 });
                w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
                w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = res.Id, Pin = "B" }, 22);
            }

            return (w, res);
        }

        private static (WorldPhysics Physics, AnalogSimulator Sim, Resistor Device) Run(WorldDocument w, WorldObject res, double seconds)
        {
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, wc);
            var device = wc.Compiled.DevicesOf(wc.ComponentRef(res.Id)!).OfType<Resistor>().Single();
            for (int i = 0; i < (int)(seconds * 1000); i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            return (p, sim, device);
        }

        /// <summary>
        /// A 10 Ω 2 W resistor across 4×AA in still air: after four minutes it sits at the room's 25 °C plus P·R_th (its datasheet
        /// 42.5 K/W, 85 K at its rated power), its world body between the room and it (the body's surface is cooler than the
        /// resistive element; the part keeps the share of R_th its body's air and leads do not model). It used to take the
        /// room as its ambient whatever its body did, and its body, losing heat by its box's surface alone, could run far hotter
        /// than the part said.
        /// </summary>
        [Fact]
        public void APowerResistorRunsAsItsDatasheetSaysAndItsBodyAgrees()
        {
            var (w, res) = Circuit(powered: true);
            var (p, _, device) = Run(w, res, 240);
            double expected = 25 + device.Power * device.Thermal!.ThermalResistance;
            double part = device.Thermal.TemperatureC, body = p.TemperatureOf(res.Id);
            _out.WriteLine($"P {device.Power:F3} W: part {part:F1} °C (25 + P·R {expected:F1}), its world body {body:F1} °C");
            Assert.True(device.Power > 1, "the resistor dissipates watts");
            Assert.InRange(part, 25 + (expected - 25) * 0.95, 25 + (expected - 25) * 1.03);
            Assert.InRange(body, 25 + 0.3 * (part - 25), part + 0.5);
        }

        /// <summary>
        /// The same resistor in a 4 m/s draught runs clearly cooler than its still-air rating: its leads conduct to the board
        /// whatever the air does, and the draught cools its body's surface on top of them. The rated path used to make up only
        /// what the surface fell short of, so in a draught it ran exactly as hot as in still air.
        /// </summary>
        [Fact]
        public void ADraughtCoolsAPowerResistorBelowItsStillAirRating()
        {
            var (w, res) = Circuit(powered: true);
            w.Environment.WindX = 4;
            var (_, _, device) = Run(w, res, 240);
            double still = device.Power * device.Thermal!.ThermalResistance, rise = device.Thermal.TemperatureC - 25;
            _out.WriteLine($"P {device.Power:F3} W in a 4 m/s draught: {rise:F1} K over the room, still air's rating {still:F1} K");
            Assert.InRange(rise, 0.5 * still, 0.93 * still);
        }

        /// <summary>
        /// The same resistor, unpowered, screwed to an 80 °C steel block: it warms with the block through the joint, as its world
        /// body does (it used to stay at the room's temperature, whatever the world did around it).
        /// </summary>
        [Fact]
        public void AnUnpoweredResistorWarmsWithTheHotBlockItIsScrewedTo()
        {
            var (w, res) = Circuit(powered: false);
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.0 }, "steel");
            block.IsStatic = true;
            block.MassKg = 7850 * 0.05 * 0.05 * 0.05;
            block.Parameters["temperature"] = "80";
            w.Joints.Add(new WorldJoint { Id = "j", Kind = WorldJointKind.Fixed, ObjectA = res.Id, ObjectB = block.Id });
            var (p, _, device) = Run(w, res, 60);
            double part = device.Thermal!.TemperatureC, body = p.TemperatureOf(res.Id);
            _out.WriteLine($"unpowered: part {part:F2} °C, its world body {body:F2} °C, the block {p.TemperatureOf(block.Id):F2} °C");
            Assert.True(body > 30, "the joint carries the block's heat into the resistor's body");
            Assert.InRange(part, body - 0.5, body + 0.5);
        }
    }
}
