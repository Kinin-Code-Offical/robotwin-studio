using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kutu-kirpma] Two boxes whose faces cross like a plus sign overlap in the middle of both faces: no corner of either is
    /// inside the other. Two boxes met only by their corners (and edges), so these met not at all: an outside tester's sliding
    /// door went 77.5 mm into its stop and off its rail, and Jenga blocks sank 3.1 mm into the ones they cross. The face of
    /// one is now clipped by the other's side planes where the corners find nothing.
    /// </summary>
    public class BoxCrossingTests
    {
        private readonly ITestOutputHelper _out;

        public BoxCrossingTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ATallNarrowDoorStopsAtAWideShortStop()
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero };
            // the door's front face is tall and thin, the stop's back face wide and short: they cross
            var door = s.AddBody(SceneBody.Box("door", new Vec3(0.333, 0.1, 0.666), 10.83, new Vec3(0, 0, 0.6), "wood"));
            var stopBody = SceneBody.Box("stop", new Vec3(0.06, 0.3, 0.3), 1, new Vec3(0.317, 0, 0.6), "steel");
            stopBody.IsStatic = true;
            s.AddBody(stopBody);
            double back = 0.317 - 0.03, deepest = 0;
            for (int i = 0; i < 1500; i++)
            {
                door.AddForce(new Vec3(2.9, 0, 0));
                s.Step(1e-3);
                deepest = Math.Max(deepest, door.Position.X + 0.1665 - back);
            }

            _out.WriteLine($"the door's front went {deepest * 1000:F2} mm past the stop's face (it reaches it at 120 mm of travel); it ends at {door.Position.X * 1000:F1} mm");
            Assert.InRange(deepest, -1, 0.002);
        }

        [Fact]
        public void AJengaBlockRestsAcrossTheOneBelow()
        {
            var s = new PhysicsScene { AirDensity = 0 };
            // a 75 × 25 × 15 mm block on the floor and one across it, 90° turned: its ends overhang, its corners touch nothing
            var below = s.AddBody(SceneBody.Box("below", new Vec3(0.075, 0.025, 0.015), 0.012, new Vec3(0, 0, 0.0075), "wood"));
            var above = s.AddBody(SceneBody.Box("above", new Vec3(0.075, 0.025, 0.015), 0.012, new Vec3(0, 0, 0.0225), "wood"));
            above.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, Math.PI / 2);
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            double sunk = 0.0225 - above.Position.Z - (0.0075 - below.Position.Z);
            _out.WriteLine($"the upper block rests {sunk * 1000:F3} mm into the lower one; it moved {above.Velocity.Length * 1000:F3} mm/s at the end");
            Assert.InRange(sunk, -0.0005, 0.0005);
        }
    }
}
