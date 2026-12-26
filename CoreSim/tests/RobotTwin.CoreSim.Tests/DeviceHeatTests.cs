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

        /// <summary>A 2 W axial resistor's own body, 15 × 5 mm (AXIAL-800), 2 g: not the stand-in box of a part whose shape is unknown.</summary>
        private static readonly WorldBodyGeometry Axial2W = new WorldBodyGeometry
        {
            Min = new Vec3(-0.0075, -0.0025, 0), Max = new Vec3(0.0075, 0.0025, 0.005), MassKg = 0.002, Shape = "cylinder-x"
        };

        private static (WorldPhysics Physics, AnalogSimulator Sim, Resistor Device) Run(WorldDocument w, WorldObject res, double seconds, bool ownBody = true)
        {
            // held in the free air a datasheet measures its resistance in: lying on the floor it has that too, and loose it goes with a draught
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = res.Id, AnchorX = res.Pose.X, AnchorY = res.Pose.Y, AnchorZ = res.Pose.Z });
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var approx = new Automation.ApproximateGeometry(w, Lib);
            var p = WorldPhysics.Build(w, o => ownBody && o == res ? Axial2W : approx.GeometryOf(o), wc);
            var device = wc.Compiled.DevicesOf(wc.ComponentRef(res.Id)!).OfType<Resistor>().Single();
            for (int i = 0; i < (int)(seconds * 1000); i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            return (p, sim, device);
        }

        /// <summary>
        /// A 10 Ω 2 W resistor across 4×AA in still air: after ten minutes it sits at the room's 25 °C plus P·R_th (its datasheet
        /// 42.5 K/W, 85 K at its rated power), its world body with it (its own 15 × 5 mm body: its surface and its leads shed
        /// what the datasheet says, and its couple of grams warm with the element, R_th·C about two minutes). It used to take the room as its
        /// ambient whatever its body did, and its body, losing heat by its box's surface alone, could run far hotter than the
        /// part said.
        /// </summary>
        [Fact]
        public void APowerResistorRunsAsItsDatasheetSaysAndItsBodyAgrees()
        {
            var (w, res) = Circuit(powered: true);
            var (p, _, device) = Run(w, res, 600);
            double expected = 25 + device.Power * device.Thermal!.ThermalResistance;
            double part = device.Thermal.TemperatureC, body = p.TemperatureOf(res.Id);
            _out.WriteLine($"P {device.Power:F3} W: part {part:F1} °C (25 + P·R {expected:F1}), its world body {body:F1} °C");
            Assert.True(device.Power > 1, "the resistor dissipates watts");
            ValidationRecord.Cells("heat.resistor", new ValidationRecord.Cell(expected, "0.0", "°C"), new ValidationRecord.Cell(part, "0.0", "°C"),   // [d21-1b]
                new ValidationRecord.Cell(part - expected, "+0.0", "K"),
                ValidationRecord.Text("{0} % (artışın)", "{0} % (of the rise)", ValidationRecord.Num(((part - 25) / (expected - 25) - 1) * 100, "+0.0")));
            Assert.InRange(part, 25 + (expected - 25) * 0.95, 25 + (expected - 25) * 1.03);
            Assert.InRange(body, 25 + 0.3 * (part - 25), part + 0.5);
        }

        /// <summary>
        /// The same resistor in a 4 m/s draught runs clearly cooler than its still-air rating: its leads conduct to the board
        /// whatever the air does, and the draught cools its body's surface on top of them. The rated path used to make up only
        /// what the surface fell short of, so in a draught it ran exactly as hot as in still air. Its 15 × 5 mm body sheds a
        /// third of its 1/R_th in still air (Churchill and Chu's 14 W/m²K and radiation over 350 mm²), its leads the rest; at
        /// 4 m/s across it (Churchill and Bernstein's h ≈ 94 W/m²K) its surface sheds 4.6 times more: 0.46 of the rise.
        /// </summary>
        [Fact]
        public void ADraughtCoolsAPowerResistorBelowItsStillAirRating()
        {
            var (w, res) = Circuit(powered: true);
            w.Environment.WindX = 4;
            var (_, _, device) = Run(w, res, 240);
            double still = device.Power * device.Thermal!.ThermalResistance, rise = device.Thermal.TemperatureC - 25;
            _out.WriteLine($"P {device.Power:F3} W in a 4 m/s draught: {rise:F1} K over the room, still air's rating {still:F1} K");
            ValidationRecord.Cells("heat.resistor-draught", ValidationRecord.Cell.Of("0,46", "0.46"), new ValidationRecord.Cell(rise / still, "0.00"),   // [d21-1b] Churchill and Bernstein's surface over the leads (above)
                new ValidationRecord.Cell(rise / still - 0.46, "+0.00"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(rise, 0.35 * still, 0.8 * still);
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
            _out.WriteLine($"unpowered: part {part:F2} °C, its world body {body:F2} °C, the block {p.TemperatureOf(block.Id):F2} °C, by {p.HeatLinksOf(res.Id).Single().ConductanceWK * 1000:F2} mW/K");
            Assert.True(body > 26.3, "the joint carries the block's heat into the resistor's body (its 15 × 5 mm face takes it slowly)");
            ValidationRecord.Cells("heat.resistor-block", new ValidationRecord.Cell(body, "0.00", "°C"), new ValidationRecord.Cell(part, "0.00", "°C"),   // [d21-1b]
                new ValidationRecord.Cell(part - body, "+0.00", "K"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(part, body - 0.5, body + 0.5);
        }

        /// <summary>
        /// A quarter-watt 470 Ω resistor across a 9 V battery, its body the stand-in box (nothing known of its shape, as in a
        /// world built from the API): its element and its world body read within a few kelvin of each other, as an axial
        /// resistor's do. The box's surface, 2400 mm² in still air, shed twelve times the part's datasheet 1/R_th and its
        /// 10 g held fifty times its heat: the element read 87 °C and the body 27 °C (the test session).
        /// </summary>
        [Fact]
        public void AQuarterWattResistorOnAStandInBodyReadsAsItsBody()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var res = w.AddComponent(Lib, "res-220", new WorldPose { Z = 0.05 });
            res.Parameters["resistance"] = "470";
            res.Parameters["footprint"] = "UNLISTED-PKG";   // [cf-parca-boyutu] a package the body table does not know: the stand-in
            var bat = w.AddComponent(Lib, "bat-9v", new WorldPose { X = -0.2 });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 30);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = res.Id, Pin = "B" }, 30);
            var (p, _, device) = Run(w, res, 180, ownBody: false);
            double part = device.Thermal!.TemperatureC, body = p.TemperatureOf(res.Id);
            double expected = 25 + device.Power * device.Thermal.ThermalResistance;
            _out.WriteLine($"P {device.Power:F3} W, R_th {device.Thermal.ThermalResistance:F0} K/W: part {part:F1} °C (25 + P·R {expected:F1}), its world body {body:F1} °C");
            Assert.True(device.Power > 0.1, "the resistor dissipates a good part of its rating");
            ValidationRecord.Cells("heat.resistor-standin", ValidationRecord.Text("{0} °C; gövdeyle aynı", "{0} °C; the body's", ValidationRecord.Num(expected, "0.0")),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} °C", "{0} / {1} °C", ValidationRecord.Num(part, "0.0"), ValidationRecord.Num(body, "0.0")),
                new ValidationRecord.Cell(part - expected, "+0.0", "K"), new ValidationRecord.Cell((part - 25) / (expected - 25) * 100 - 100, "+0.0", "", true));
            Assert.InRange(part, 25 + (expected - 25) * 0.9, 25 + (expected - 25) * 1.03);
            Assert.InRange(body, part - 3, part + 0.5);
        }

        /// <summary>
        /// [cf-parca-boyutu] A quarter-watt 470 Ω resistor on its own AXIAL-400 body (6.3 × 2.4 mm, 0.25 g) heats as its package
        /// holds heat: ceramic under epoxy, 850 J/kgK, R_th·C ≈ 340 × 0.21 ≈ 72 s, so after 180 s it is at 1 − e^(−2.5) ≈ 92 % of
        /// its rise. It took the placed part's ABS (1400 J/kgK, 119 s) and was at 78 % (the test session).
        /// </summary>
        [Fact]
        public void AQuarterWattResistorOnItsOwnBodyHeatsAsItsPackageHoldsHeat()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var res = w.AddComponent(Lib, "res-220", new WorldPose { Z = 0.05 });
            res.Parameters["resistance"] = "470";
            var bat = w.AddComponent(Lib, "bat-9v", new WorldPose { X = -0.2 });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 30);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = res.Id, Pin = "B" }, 30);
            var (p, _, device) = Run(w, res, 180, ownBody: false);   // the library's package body, not the test's 2 W one
            double rise = device.Power * device.Thermal!.ThermalResistance, part = device.Thermal.TemperatureC - 25, body = p.TemperatureOf(res.Id) - 25;
            _out.WriteLine($"after 180 s: {part:F1} K of its {rise:F1} K rise ({part / rise:P0}; 1 − e^(−180/72) = 92 %), its world body {body:F1} K");
            double share = 1 - Math.Exp(-180.0 / 72);   // [d21-1b]
            ValidationRecord.Cells("heat.resistor-axial", ValidationRecord.Text("%{0}; eşit", "{0} %; equal", ValidationRecord.Num(share * 100, "0")),
                ValidationRecord.Text("%{0} ({1} / {2} K); {3} K", "{0} % ({1} / {2} K); {3} K", ValidationRecord.Num(part / rise * 100, "0"), ValidationRecord.Num(part, "0.0"), ValidationRecord.Num(rise, "0.0"), ValidationRecord.Num(body, "0.0")),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell((part / rise / share - 1) * 100, "+0.0", "", percentFirst: true));
            Assert.InRange(part / rise, 0.88, 0.96);
            Assert.InRange(body, part - 1, part + 0.5);
        }
    }
}
