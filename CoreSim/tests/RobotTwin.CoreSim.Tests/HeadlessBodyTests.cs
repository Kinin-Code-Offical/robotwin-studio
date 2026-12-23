using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ekransiz-govde] A run without the app's window gives its parts the bodies the app gives them: their size, where they
    /// stand about their first pin and where a sonar looks. And the assembly check measures whole parts, so the ready
    /// worlds are neither inside each other nor apart where they are not.
    /// </summary>
    public sealed class HeadlessBodyTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public HeadlessBodyTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static WorldBodyGeometry Of(string part, string? preset = null) =>
            new ApproximateGeometry(new WorldDocument(), Lib).GeometryOf(new WorldObject { Kind = WorldObjectKind.Component, PartId = part, PresetId = preset });

        /// <summary>The module stood turned a quarter headless: it saw the wall in the app and nothing here.</summary>
        [Fact]
        public void TheSonarLooksWhereTheAppsDoes()
        {
            using var runner = new WorldRunner(WorldCatalog.Build("sonar", Lib)!, new RunnerOptions { Firmware = false });
            runner.Step(0.3);
            var sensor = runner.Sensors.All.Single(s => s.Name.EndsWith(".range", StringComparison.Ordinal));
            var read = sensor.Read();
            _out.WriteLine(read.ToJsonString());
            Assert.InRange(read["range"]!.GetValue<double>(), 0.28, 0.31);   // the app reads 0.295 m
        }

        /// <summary>93 parts were one 30 × 20 × 12 mm box about their origin.</summary>
        [Fact]
        public void APartOfUnknownMassStillHasItsModelsSize()
        {
            int checkedParts = 0;
            foreach (var o in ModelBodyTests.Parts())
            {
                var g = new ApproximateGeometry(new WorldDocument(), Lib).GeometryOf(o);
                if (!g.Assumed || ModelBody.Of(o) is not { } app) continue;
                checkedParts++;
                Assert.True((g.Min - app.Min).Length < 1e-9 && (g.Max - app.Max).Length < 1e-9, ModelBodyTests.KeyOf(o));
            }

            _out.WriteLine(checkedParts + " parts");
            Assert.True(checkedParts > 60);
            var lcd = Of("lcd-i2c");
            Assert.InRange(lcd.Max.X - lcd.Min.X, 0.070, 0.073);
        }

        /// <summary>A leaded part lies over its pads: its first pin is its origin, a chip's long side runs along its pins.</summary>
        [Theory]
        [InlineData("resistor", null)]
        [InlineData("resistor", "res-10R-2W")]
        [InlineData("opamp", null)]
        [InlineData("nmos", null)]
        [InlineData("electrolytic", "ecap-1000u")]
        public void ALeadedPartLiesOverItsPads(string part, string? preset)
        {
            var g = Of(part, preset);
            var app = ModelBody.Of(new WorldObject { Kind = WorldObjectKind.Component, PartId = part, PresetId = preset })!;
            Assert.False(g.Assumed);
            Assert.InRange((g.Min.X + g.Max.X - app.Min.X - app.Max.X) / 2, -1e-6, 1e-6);
            Assert.InRange((g.Min.Y + g.Max.Y - app.Min.Y - app.Max.Y) / 2, -1e-6, 1e-6);
            Assert.True((g.Max.X - g.Min.X - g.Max.Y + g.Min.Y) * (app.Max.X - app.Min.X - app.Max.Y + app.Min.Y) >= 0, "turned the way its model lies");
        }

        /// <summary>Six kinds of battery weighed 50 g each, and so did a BAT54 diode.</summary>
        [Theory]
        [InlineData("battery", "bat-12v-sla", 2.0, 2.8)]
        [InlineData("battery", "bat-lifepo4-4s", 0.5, 0.8)]
        [InlineData("battery", "bat-4nimh", 0.10, 0.14)]
        [InlineData("battery", "bat-cr2032", 0.0025, 0.0035)]
        [InlineData("battery", "bat-aa", 0.020, 0.027)]
        [InlineData("battery", "bat-4aa", 0.09, 0.13)]
        [InlineData("schottky", "bat54", 0, 0.011)]
        public void ABatteryWeighsWhatItsKindWeighs(string part, string preset, double least, double most) =>
            Assert.InRange(Of(part, preset).MassKg, least, most);

        /// <summary>A box's joint holds its floor: a plate fixed on its rim was measured to the floor, 48 mm down.</summary>
        [Fact]
        public void AGapIsMeasuredToTheWholeBoxAndPastWhatStandsBetween()
        {
            WorldPhysics Build(double lift, bool spacer = false)
            {
                var w = new WorldDocument();
                var pod = w.AddBody("box", 0.20, 0.08, 0.05, new WorldPose(), "PLA");
                pod.Parameters["shell"] = "true";
                pod.Parameters["wall"] = "0.002";
                var plate = w.AddBody("box", 0.10, 0.12, 0.004, new WorldPose { Z = 0.05 + lift }, "PLA");
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = plate.Id, ObjectB = pod.Id });
                if (spacer)
                {
                    var block = w.AddBody("box", 0.05, 0.08, lift, new WorldPose { Z = 0.05 }, "PLA");
                    w.Joints.Add(new WorldJoint { Id = "J2", Kind = WorldJointKind.Fixed, ObjectA = block.Id, ObjectB = pod.Id });
                }

                return WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
            }

            Assert.Empty(Build(0).FixedGaps());
            Assert.InRange(Assert.Single(Build(0.006).FixedGaps()).Gap, 0.0059, 0.0061);
            Assert.Empty(Build(0.006, spacer: true).FixedGaps());
        }

        /// <summary>
        /// The ready worlds' parts stand beside each other, not in each other: a flight board ran 6 mm into its ESC, four ESCs
        /// into the quad's top plate, the water rocket's nose was a ball half inside the bottle.
        /// </summary>
        [Fact]
        public void TheReadyWorldsStartClear()
        {
            var wrong = new List<string>();
            foreach (var name in WorldCatalog.Names)
            {
                if (WorldCatalog.Build(name, Lib) is not { } world) continue;
                using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
                wrong.AddRange(runner.DrainEvents().Where(e => e.Code == EventCodes.PartsOverlap).Select(e => name + ": " + e.English));
                foreach (var g in runner.Physics!.FixedGaps(0.007)) wrong.Add(FormattableString.Invariant($"{name}: {g.A} and {g.B} {g.Gap * 1000:0.0} mm apart"));
            }

            foreach (var line in wrong) _out.WriteLine(line);
            Assert.Empty(wrong);
        }
    }
}
