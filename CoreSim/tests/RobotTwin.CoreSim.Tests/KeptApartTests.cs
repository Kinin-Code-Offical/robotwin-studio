using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [carpismaz-onbellek] [baglanti-onbellek] The pairs that never meet and the closed linkages are worked out when they change, not
    /// every step: a change made while the scene runs is still seen at once.
    /// </summary>
    public class KeptApartTests
    {
        private readonly ITestOutputHelper _out;

        public KeptApartTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void APairToldApartWhileTheSceneRunsStopsMeetingAndThePairsAreKeyedOnlyThen()
        {
            var scene = new PhysicsScene { AirDensity = 0 };
            var shelf = SceneBody.StaticBox("shelf", new Vec3(0.2, 0.2, 0.02), new Vec3(0, 0, 0.1), Quat.Identity);
            var box = SceneBody.Box("box", new Vec3(0.04, 0.04, 0.04), 0.1, new Vec3(0, 0, 0.131));
            scene.AddBody(shelf);
            scene.AddBody(box);
            for (int i = 0; i < 300; i++) scene.Step(1e-3);
            double onShelf = box.Position.Z;
            int keyed = scene.ApartKeyings;
            scene.NoCollide.Add((box, shelf));
            for (int i = 0; i < 500; i++) scene.Step(1e-3);
            _out.WriteLine($"on the shelf at {onShelf * 1000:F2} mm, keyed {keyed} time(s); told apart, at {box.Position.Z * 1000:F2} mm, keyed {scene.ApartKeyings} times");
            Assert.InRange(onShelf, 0.129, 0.131);
            Assert.Equal(1, keyed);
            Assert.InRange(box.Position.Z, 0.019, 0.021);   // through the shelf, on the floor
            Assert.Equal(2, scene.ApartKeyings);
        }

        [Fact]
        public void AJointSwitchedOffLetsItsTwoPartsMeetAgain()
        {
            // two boxes drawn 10 mm into each other on a hinge: its joint keeps them from meeting
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
            var a = SceneBody.Box("a", new Vec3(0.04, 0.04, 0.04), 0.1, new Vec3(0, 0, 0.5));
            var b = SceneBody.Box("b", new Vec3(0.04, 0.04, 0.04), 0.1, new Vec3(0.03, 0, 0.5));
            scene.AddBody(a);
            scene.AddBody(b);
            var hinge = scene.AddJoint(JointKind.Hinge, a, b, new Vec3(0.015, 0, 0.5), Vec3.UnitZ, "hinge");
            for (int i = 0; i < 100; i++) scene.Step(1e-3);
            double joined = (b.Position - a.Position).Length;
            int keyed = scene.ApartKeyings;
            hinge.Enabled = false;
            for (int i = 0; i < 300; i++) scene.Step(1e-3);
            double free = (b.Position - a.Position).Length;
            _out.WriteLine($"joined {joined * 1000:F3} mm apart, keyed {keyed} time(s); the joint off, {free * 1000:F3} mm, keyed {scene.ApartKeyings} times");
            Assert.InRange(joined, 0.0299, 0.0301);
            Assert.Equal(1, keyed);
            Assert.True(free > 0.039, $"{free * 1000:F2} mm");   // pushed out of each other
            Assert.Equal(2, scene.ApartKeyings);
        }

        [Fact]
        public void TheClosedLinkagesAreLookedForOnlyWhenAJointChanges()
        {
            // a parallelogram of three bars on two fixed pivots, let go leaning: one closed linkage
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false, MultiRate = true };
            var crank = SceneBody.Box("crank", new Vec3(0.01, 0.01, 0.05), 0.02, new Vec3(0, 0, 1.025));
            var rocker = SceneBody.Box("rocker", new Vec3(0.01, 0.01, 0.05), 0.02, new Vec3(0.1, 0, 1.025));
            var bar = SceneBody.Box("bar", new Vec3(0.1, 0.01, 0.01), 0.05, new Vec3(0.05, 0, 1.05));
            foreach (var body in new[] { crank, rocker, bar }) scene.AddBody(body);
            scene.AddJoint(JointKind.Hinge, crank, null, new Vec3(0, 0, 1), Vec3.UnitY, "p0");
            scene.AddJoint(JointKind.Hinge, crank, bar, new Vec3(0, 0, 1.05), Vec3.UnitY, "p1");
            var last = scene.AddJoint(JointKind.Hinge, bar, rocker, new Vec3(0.1, 0, 1.05), Vec3.UnitY, "p2");
            scene.AddJoint(JointKind.Hinge, rocker, null, new Vec3(0.1, 0, 1), Vec3.UnitY, "p3");
            crank.AngularVelocity = new Vec3(0, 3, 0);
            rocker.AngularVelocity = new Vec3(0, 3, 0);
            bar.Velocity = new Vec3(0.15, 0, 0);
            for (int i = 0; i < 200; i++) scene.Step(1e-3);
            int searched = scene.LinkageSearches;
            double level = Math.Abs(bar.Orientation.Rotate(Vec3.UnitX).Z);
            last.Enabled = false;
            for (int i = 0; i < 50; i++) scene.Step(1e-3);
            _out.WriteLine($"200 steps: looked for {searched} time(s), the bar off level by {level:E1}; a pin out: {scene.LinkageSearches} times");
            Assert.Equal(1, searched);
            Assert.True(level < 1e-3, $"{level:E2}");   // a parallelogram: its bar stays level
            Assert.Equal(2, scene.LinkageSearches);
        }

        /// <summary>
        /// [ccd-obek] A body of thin parts fixed together, moving fast: each thin part is set against what is not fixed to it alone (it
        /// rode with the rest and looked at every one of them at every step), and still takes the finer substeps that stop it at a thin wall.
        /// </summary>
        [Fact]
        public void AFastBodyOfThinPartsLooksOnlyAtWhatItDoesNotRideWith()
        {
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
            var sled = SceneBody.Box("sled", new Vec3(0.2, 0.1, 0.02), 1.0, new Vec3(0, 0, 0.5));
            scene.AddBody(sled);
            const int fins = 40;
            for (int i = 0; i < fins; i++)
            {
                // 2 mm fins standing across the sled: thin along the way it goes
                var fin = SceneBody.Box($"fin{i}", new Vec3(0.002, 0.08, 0.03), 0.01, new Vec3(-0.095 + 0.19 * i / (fins - 1), 0, 0.525));
                scene.AddBody(fin);
                scene.AddJoint(JointKind.Fixed, sled, fin, fin.Position - new Vec3(0, 0, 0.015), Vec3.UnitZ, $"weld{i}").Weld = true;
            }

            var wall = SceneBody.StaticBox("wall", new Vec3(0.001, 0.3, 0.3), new Vec3(0.5, 0, 0.5), Quat.Identity);
            scene.AddBody(wall);
            foreach (var b in scene.Bodies)
                if (!b.IsStatic) b.Velocity = new Vec3(3, 0, 0);
            for (int i = 0; i < 50; i++) scene.Step(1e-3);   // on its way: 150 mm gone, the wall 250 mm ahead of its nose
            long looks = scene.ClosingLooks, coarse = scene.PhaseTimes.Substeps;
            double furthest = 0;
            for (int i = 0; i < 250; i++)
            {
                scene.Step(1e-3);
                furthest = Math.Max(furthest, sled.Position.X + 0.1);
            }

            _out.WriteLine($"{fins} fins: {looks} looks in 50 steps ({(double)looks / 50:F0} a step; every part at every other would be {fins * (fins + 1)}), " +
                           $"{coarse} substeps in them and {scene.PhaseTimes.Substeps - coarse} in the next 250; its nose got to {furthest * 1000:F2} mm (the wall's face at 499.5)");
            Assert.True(looks <= 50L * (fins + 1) * 2, $"{looks} looks");   // each part at the wall, at most
            Assert.True(scene.PhaseTimes.Substeps - coarse > 2 * 250, "nearing the wall it takes finer substeps");
            Assert.True(furthest < 0.5005, $"it stops at the wall: {furthest * 1000:F2} mm");
        }
    }
}
