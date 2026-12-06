using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gecerlilik-uyari] Each model's range, said once going past and once coming back: a body past Mach 0.3, a part
    /// hotter than its material's tables, a mode shorter than ten steps; inside them, nothing.
    /// </summary>
    public class ValidityWarningTests
    {
        private readonly ITestOutputHelper _out;

        public ValidityWarningTests(ITestOutputHelper output) => _out = output;

        private List<RunnerEvent> Run(WorldRunner r, double seconds)
        {
            var all = new List<RunnerEvent>();
            for (int i = 0; i < (int)Math.Round(seconds / 1e-3); i++)
            {
                r.Step(1e-3);
                all.AddRange(r.DrainEvents());
            }

            foreach (var e in all.Where(e => e.Code is EventCodes.ModelLimit or EventCodes.ModelLimitBack)) _out.WriteLine($"{e.Time:F3} s {e.Code}: {e.English}");
            return all;
        }

        private static int Count(List<RunnerEvent> events, string code, string about) => events.Count(e => e.Code == code && (e.English ?? "").Contains(about));

        [Fact]
        public void ABodyPastMachPointThreeIsSaidOnceAndOnceBack()
        {
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 300 }, "ÇELİK");
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Physics!.Scene.Bodies.First(b => b.Id == box.Id).Velocity = new Vec3(150, 0, 0);   // the air slows it under 103 m/s
            var events = Run(r, 4);
            Assert.Equal(1, Count(events, EventCodes.ModelLimit, "Mach"));
            Assert.Equal(1, Count(events, EventCodes.ModelLimitBack, "Mach"));
        }

        [Fact]
        public void APartHotterThanItsMaterialsTablesIsSaidOnce()
        {
            // a 2 cm aluminium cube heated by 2 kW: its tables reach 327 °C (specific heat) and 371 °C (strength)
            var w = new WorldDocument();
            var cube = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose(), "ALÜMİNYUM");
            cube.Parameters["heat.w"] = "2000";
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var events = Run(r, 4.5);
            Assert.Equal(1, Count(events, EventCodes.ModelLimit, "temperature tables"));
        }

        [Fact]
        public void AModeFasterThanTheStepCanFollowIsSaid()
        {
            // a 2.7 g arm on a 50 N·m/rad torsion spring: about 375 Hz, under 3 steps of 1 ms
            var w = new WorldDocument();
            var post = w.AddBody("box", 0.02, 0.02, 0.1, new WorldPose(), "ÇELİK");
            post.IsStatic = true;
            var arm = w.AddBody("box", 0.1, 0.01, 0.01, new WorldPose { X = 0.01, Z = 0.1 }, "ALÜMİNYUM");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = arm.Id, ObjectB = post.Id, AnchorX = 0.01, AnchorZ = 0.105, AxisY = 1, SpringStiffness = 50 });
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var modes = r.Physics!.NaturalFrequencies;
            _out.WriteLine($"modes {string.Join(", ", modes.Select(m => $"{m.Frequency:F0} Hz"))}");
            var events = Run(r, 0.05);
            Assert.Equal(1, Count(events, EventCodes.ModelLimit, "fastest mode"));
        }

        /// <summary>
        /// [gecerlilik-uyari] A 200 mm square steel plate under its own weight. Clamped along one edge only, 0.5 mm thick, it
        /// sags 3.4 mm, seven times its thickness, as a cylinder (no stretching): nothing said. Held at both ends, 1 mm thick
        /// it sags q·a⁴/(384D) ≈ 0.02 mm; 0.2 mm thick, ≈ 0.44 mm, twice its thickness (its middle surface would stretch):
        /// said.
        /// </summary>
        [Fact]
        public void APlateHeldAtBothEndsSaggingPastItsThicknessIsSaid()
        {
            foreach (var (thick, held, said) in new[] { (0.0005, false, false), (0.001, true, false), (0.0002, true, true) })
            {
                var w = new WorldDocument();
                var plate = w.AddBody("box", 0.2, 0.2, thick, new WorldPose { Z = 0.5 }, "steel");
                plate.IsStatic = true;
                plate.Parameters[WorldPhysics.FlexKey] = "true";
                plate.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
                if (held)
                {
                    var block = w.AddBody("box", 0.02, 0.2, 0.02, new WorldPose { X = 0.11, Z = 0.5 - thick / 2 - 0.01 }, "steel");
                    block.IsStatic = true;
                    w.Joints.Add(new WorldJoint { Id = "clamp", Kind = WorldJointKind.Fixed, ObjectA = plate.Id, ObjectB = block.Id, AnchorX = 0.1, AnchorZ = 0.5 });
                }

                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                var events = Run(r, 1);
                _out.WriteLine($"{thick * 1000} mm, held at both ends {held}: tip {r.Physics!.FlexStateOf(plate.Id)!.Value.TipDeflection * 1000:F2} mm");
                Assert.Equal(said ? 1 : 0, Count(events, EventCodes.ModelLimit, "its thickness"));
            }
        }

        /// <summary>
        /// [gecerlilik-uyari] Water drawn by a pump through a hose 8 mm across at a particle spacing of 2.5 mm, 3.2 particles
        /// across: the flow there is the particles', said; through a 12 mm hose (4.8 across) nothing.
        /// </summary>
        [Fact]
        public void APumpsHoseUnderFourParticlesAcrossIsSaid()
        {
            foreach (var (bore, said) in new[] { ("12", false), ("8", true) })
            {
                var lib = PartLibrary.Default;
                var w = new WorldDocument();
                void Wall(double x, double y, double sx, double sy)
                {
                    var b = w.AddBody("box", sx, sy, 0.15, new WorldPose { X = x, Y = y }, "AHŞAP");
                    b.IsStatic = true;
                }

                Wall(-0.005, 0.04, 0.01, 0.1);
                Wall(0.125, 0.04, 0.01, 0.1);
                Wall(0.06, -0.005, 0.12, 0.01);
                Wall(0.06, 0.085, 0.12, 0.01);
                var pump = w.AddComponent(lib, "pump-12v-240lh", new WorldPose { X = 0.022, Y = 0.04 });
                pump.IsStatic = true;
                pump.Parameters["hose.d"] = bore;
                pump.Parameters["hose.x"] = "0.3";
                pump.Parameters["hose.y"] = "0.04";
                pump.Parameters["hose.z"] = "0.1";
                var water = w.AddBody("box", 0.074, 0.079, 0.06, new WorldPose { X = 0.082, Y = 0.04, Z = 0.0005 }, "PLA");
                water.Parameters["liquid"] = "water";
                water.Parameters["liquid.spacing"] = "0.0025";
                water.MassKg = 998.2 * 0.074 * 0.079 * 0.06;
                var psu = w.AddComponent(lib, "psu-12v", new WorldPose { X = -0.3 });
                w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = pump.Id, Pin = "+" }, 20);
                w.Connect(new CableEnd { ObjectId = pump.Id, Pin = "-" }, new CableEnd { ObjectId = psu.Id, Pin = "-" }, 20);
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                var events = Run(r, 0.5);
                Assert.Equal(said ? 1 : 0, Count(events, EventCodes.ModelLimit, "particles across"));
            }
        }

        /// <summary>
        /// [gecerlilik-uyari] A wire's own field is not taken: laid straight it would push itself by nothing; folded back on
        /// itself 1 mm apart over 10 cm at 3 A it would push itself apart by about μ0·I²·L/(2π·d) = 0.18 mN, and the bound
        /// said past its floor is at least that.
        /// </summary>
        [Fact]
        public void ACableFoldedOnItselfIsSeen()
        {
            var straight = Enumerable.Range(0, 21).Select(i => new Vec3(i * 0.01, 0, 0)).ToList();
            Assert.Equal(0, WorldPhysics.SelfPush(straight, 3, 0.0003));
            var hairpin = Enumerable.Range(0, 11).Select(i => new Vec3(i * 0.01, 0, 0))
                .Concat(Enumerable.Range(0, 11).Select(i => new Vec3(0.1 - i * 0.01, 0.001, 0))).ToList();
            double self = WorldPhysics.SelfPush(hairpin, 3, 0.0003), ampere = 2e-7 * 3 * 3 * 0.1 / 0.001;
            _out.WriteLine($"folded: at most {self * 1000:F2} mN (Ampère {ampere * 1000:F2} mN)");
            Assert.InRange(self, ampere, 2.5 * ampere);
        }

        [Fact]
        public void TemplatesStayWithinTheirModels()
        {
            foreach (string name in new[] { "sarkac", "esnek-govdeler", "motor-wheel", "glider", "su-bardagi" })
            {
                var w = WorldCatalog.Build(name, PartLibrary.Default)!;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                var events = Run(r, 1);
                var past = events.Where(e => e.Code == EventCodes.ModelLimit).ToList();
                _out.WriteLine($"{name}: {past.Count} past");
                Assert.Empty(past);
            }
        }

        [Fact]
        public void AWingUnderItsSectionsReynoldsRangeIsSaid()
        {
            // a 20 mm chord wing at 8 m/s: Re ≈ 11 000, under the section data's 20 000
            var w = new WorldDocument();
            var wing = w.AddBody("wing", 0.02, 0.2, 0.002, new WorldPose { Z = 80 }, "BALSA");
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Physics!.Scene.Bodies.First(b => b.Id == wing.Id).Velocity = new Vec3(8, 0, 0);
            var events = Run(r, 0.5);
            Assert.Equal(1, Count(events, EventCodes.ModelLimit, "Reynolds"));
        }

        [Fact]
        public void AMosfetPastItsRatingIsSaidOnceAndOnceBack()
        {
            var c = new RobotTwin.CoreSim.Analog.AnalogCircuit();
            int vcc = c.Node("vcc"), d = c.Node("d"), g = c.Node("g");
            var supply = c.Add(new RobotTwin.CoreSim.Analog.Devices.VoltageSource("V1", vcc, 0, 60));
            c.Add(new RobotTwin.CoreSim.Analog.Devices.VoltageSource("VG", g, 0, 0));
            c.Add(new RobotTwin.CoreSim.Analog.Devices.Resistor("RL", vcc, d, 100));
            c.Add(new RobotTwin.CoreSim.Analog.Devices.Mosfet("Q1", d, g, 0) { Threshold = 2, MaxDrainSourceVoltage = 55, MaxDrainCurrent = 10 });
            var sim = new RobotTwin.CoreSim.Analog.AnalogSimulator(c);
            sim.Initialize();
            var events = new System.Collections.Generic.List<RobotTwin.CoreSim.Analog.AnalogEvent>();
            for (int i = 0; i < 10; i++) { sim.Step(1e-4); events.AddRange(sim.DrainEvents()); }
            supply.Waveform = 40;   // back under its 55 V
            for (int i = 0; i < 10; i++) { sim.Step(1e-4); events.AddRange(sim.DrainEvents()); }
            foreach (var e in events) _out.WriteLine($"{e.Time:F4} s {e.Code}: {e.English}");
            Assert.Equal(1, events.Count(e => e.Code == EventCodes.ModelLimit));
            Assert.Equal(1, events.Count(e => e.Code == EventCodes.ModelLimitBack));
            Assert.DoesNotContain(events, e => e.Code == EventCodes.MosfetAvalanche);
        }

        [Fact]
        public void ALiquidSqueezedPastThreePercentIsSaid()
        {
            // the glass of water poured with one pressure pass a substep: its particles crowd past 3 %
            var w = WorldCatalog.Build("su-bardagi", PartLibrary.Default)!;
            foreach (var o in w.Objects.Where(WorldPhysics.IsLiquid)) o.Parameters["liquid.iterations"] = "1";
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var events = Run(r, 0.3);
            foreach (var l in r.Physics!.Liquids) _out.WriteLine($"{l.Object.Name}: compression {l.Body.MaxCompression * 100:F2} %");
            Assert.True(Count(events, EventCodes.ModelLimit, "compressed") >= 1);
        }
    }
}
