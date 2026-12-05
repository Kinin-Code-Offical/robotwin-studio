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
            foreach (string name in new[] { "sarkac", "esnek-govdeler", "motor-wheel" })
            {
                var w = WorldCatalog.Build(name, PartLibrary.Default)!;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                var events = Run(r, 1);
                var past = events.Where(e => e.Code == EventCodes.ModelLimit).ToList();
                _out.WriteLine($"{name}: {past.Count} past");
                Assert.Empty(past);
            }
        }
    }
}
