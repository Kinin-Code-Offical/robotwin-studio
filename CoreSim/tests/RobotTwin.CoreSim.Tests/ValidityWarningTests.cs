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
