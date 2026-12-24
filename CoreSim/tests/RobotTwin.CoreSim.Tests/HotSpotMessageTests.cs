using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[uc-isisi] What a hot part's event says of its joints is what happens to them.</summary>
    public class HotSpotMessageTests
    {
        private readonly ITestOutputHelper _out;

        public HotSpotMessageTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A 100 mm PLA bar held at its far end, its near end resting on a steel block kept hot. PLA carries little heat, so that
        /// end softens and the joint 9 cm away stays at the room's temperature with all of its strength; held at the hot end
        /// instead, the joint weakens.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AHotEndSpeaksOfTheJointsOnlyWhenTheyAreHot(bool far)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var block = w.AddBody("box", 0.02, 0.03, 0.03, new WorldPose { X = -0.04, Z = 0.47 }, "ÇELİK");   // under the bar's near end
            block.IsStatic = true;
            var post = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { X = 0.065, Z = 0.49 }, "ÇELİK");
            post.IsStatic = true;
            var bar = w.AddBody("box", 0.1, 0.01, 0.01, new WorldPose { Z = 0.5 }, "PLA");
            w.Joints.Add(new WorldJoint { Id = "held", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = far ? post.Id : block.Id, AnchorX = far ? 0.05 : -0.04, AnchorZ = far ? 0.505 : 0.5, BreakForce = 500 });

            var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" }, null);
            var joint = p.Scene.Joints.Single(j => j.Id == "held");
            double strength = joint.BreakForce;
            for (int i = 0; i < 3000 && p.MaterialStateOf(bar.Id) != "yumuşadı"; i++)
            {
                p.SetTemperature(block.Id, 150);
                p.Advance(0.02, null);
            }

            var said = p.Scene.DrainEvents().Single(e => e.Code == EventCodes.MaterialSoftened);
            _out.WriteLine($"{said.Message} / {said.English}; joint {joint.BreakForce:F0} N of {strength:F0}");
            if (far)
            {
                Assert.InRange(joint.BreakForce, 0.99 * strength, 1.01 * strength);
                Assert.Contains("its joints are cooler", said.English);
                Assert.Contains("bağlantıları daha soğuk", said.Message);
            }
            else
            {
                Assert.True(joint.BreakForce < 0.5 * strength, "the joint in the hot end keeps its strength");
                Assert.Contains("joints weakened", said.English);
            }
        }
    }
}
