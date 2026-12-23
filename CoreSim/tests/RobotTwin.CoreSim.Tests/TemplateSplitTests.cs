using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [montaj-ortami] A ready-made world taken apart into its device's assembly and the world it stands in: the pendulum
    /// (bearing, arm, ball) becomes the assembly, its stand stays the world's, every part keeps its id, name and place,
    /// and the world with the assembly put in swings exactly as the template did.
    /// </summary>
    public class TemplateSplitTests
    {
        [Fact]
        public void ThePendulumBecomesAnAssemblyInItsStandAndSwingsTheSame()
        {
            var template = WorldExamples.Pendulum(PartLibrary.Default);
            var devices = TemplateSplit.Devices(template, "Sarkaç");
            var device = Assert.Single(devices);
            Assert.Equal("Sarkaç", device.Name);
            Assert.Equal(3, device.Ids.Count);   // the bearing, the arm and the ball; the stand is the world's

            var montaj = TemplateSplit.AssemblyOf(template, device);
            Assert.True(montaj.IsAssembly);
            Assert.Equal(3, montaj.Objects.Count);
            var world = TemplateSplit.WorldOf(template, devices, new[] { montaj }, new[] { Path.Combine(Path.GetTempPath(), "Sarkaç.rwworld") });

            Assert.Equal(template.Objects.Count, world.Objects.Count);
            Assert.Single(WorldRobots.Of(world));
            foreach (var o in template.Objects)
            {
                var n = world.Find(o.Id);
                Assert.NotNull(n);
                Assert.Equal(o.Name, n!.Name);
                Assert.Equal(o.Pose.X, n.Pose.X, 9);
                Assert.Equal(o.Pose.Y, n.Pose.Y, 9);
                Assert.Equal(o.Pose.Z, n.Pose.Z, 9);
                Assert.Equal(device.Ids.Contains(o.Id), n.Robot != null);
            }

            string ball = template.Objects.First(o => o.Shape == "sphere").Id;
            using var a = new WorldRunner(template, new RunnerOptions { Firmware = false });
            using var b = new WorldRunner(world, new RunnerOptions { Firmware = false });
            a.Step(1.5);
            b.Step(1.5);
            var pa = a.Physics!.Scene.FindBody(ball)!.Position;
            var pb = b.Physics!.Scene.FindBody(ball)!.Position;
            Assert.True((pa - pb).Length < 1e-6, $"the ball stands {(pa - pb).Length * 1000:0.###} mm apart");
        }

        /// <summary>
        /// [b42-dik-aci] The fins that stand upright, the igniter that lights a motor of another assembly, a cell's arm, four wheels
        /// whose rollers show the last bit: each runs taken apart as it does whole.
        /// </summary>
        [Theory]
        [InlineData("water-rocket", 1.0)]
        [InlineData("solid-rocket", 1.5)]
        [InlineData("factory-cell", 4.0)]
        [InlineData("mecanum", 1.0)]
        public void AWorldTakenApartRunsAsItDoesWhole(string name, double seconds)
        {
            var template = WorldCatalog.Build(name, PartLibrary.Default)!;
            var devices = TemplateSplit.Devices(template, name);
            Assert.NotEmpty(devices);
            var world = TemplateSplit.WorldOf(template, devices, devices.Select(d => TemplateSplit.AssemblyOf(template, d)).ToList(),
                devices.Select(d => Path.Combine(Path.GetTempPath(), d.Name + ".rwworld")).ToList());
            using var a = new WorldRunner(WorldCatalog.Build(name, PartLibrary.Default)!, new RunnerOptions { Firmware = false });
            using var b = new WorldRunner(world, new RunnerOptions { Firmware = false });
            a.Step(seconds);
            b.Step(seconds);
            double moved = 0;
            foreach (var o in template.Objects)
            {
                if (a.Physics!.Scene.FindBody(o.Id) is not { } whole) continue;
                var apart = b.Physics!.Scene.FindBody(o.Id);
                Assert.True(apart != null && (whole.Position - apart.Position).Length < 1e-6, o.Name + " is not where it is in the whole world");
                moved = System.Math.Max(moved, (whole.Position - o.Pose.Position).Length);
            }

            Assert.True(moved > 0.01, "nothing moved");
        }

        [Fact]
        public void AWorldOfLooseThingsHasNoDevice()
        {
            var w = new WorldDocument();
            var floor = w.AddBody("box", 1, 1, 0.01, new WorldPose());
            floor.IsStatic = true;
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.2 });   // a free box dropped on it
            Assert.Empty(TemplateSplit.Devices(w, "Deney"));
        }
    }
}
