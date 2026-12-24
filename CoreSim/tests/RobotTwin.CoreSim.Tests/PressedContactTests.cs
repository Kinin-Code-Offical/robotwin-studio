using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [agir-yuk] A light part under a load far over its weight: a clamp, a press, a gripper, a magnet. Once it had met the floor
    /// on an edge the contact's softness held it, a spring on its own 3 g: it sank 1 mm under 100 N, and a block went
    /// through the floor under 1000 N (Mechanics/PhysicsScene.HeavyLoads.cs).
    /// </summary>
    public class PressedContactTests
    {
        private readonly ITestOutputHelper _out;

        public PressedContactTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("box", 10)]
        [InlineData("box", 100)]
        [InlineData("box", 1000)]
        [InlineData("cylinder", 10)]
        [InlineData("cylinder", 100)]
        [InlineData("cylinder", 1000)]
        [InlineData("ball", 1000)]
        public void APressedPartStaysOnTheFloor(string shape, double load)
        {
            var s = new PhysicsScene { MultiRate = true };
            s.Bodies.Add(SceneBody.StaticBox("floor", new Vec3(0.2, 0.2, 0.02), new Vec3(0, 0, -0.01), Quat.Identity, "steel"));
            var at = new Vec3(0, 0, 0.0055);
            var b = shape == "box" ? SceneBody.Box("b", new Vec3(0.01, 0.01, 0.005), 0.003, at, "steel")
                : shape == "ball" ? SceneBody.Sphere("b", 0.0025, 0.003, at, "steel") : SceneBody.Cylinder("b", 0.005, 0.005, 0.003, at, "steel");
            if (shape != "ball") b.Orientation = Quat.FromAxisAngle(new Vec3(1, 0.3, 0).Normalized(), 0.02);   // it comes down on an edge
            s.Bodies.Add(b);
            double most = 0;
            for (int i = 0; i < 600; i++)
            {
                b.AddForce(new Vec3(0, 0, -load));
                s.Step(1e-3);
                most = Math.Max(most, 0.0025 - b.Position.Z);
            }

            double depth = 0.0025 - b.Position.Z;
            _out.WriteLine($"{shape}, {load} N on 3 g: {depth * 1e6:F1} µm deep at rest, {most * 1e6:F1} µm at most, {b.Velocity.Length * 1000:F3} mm/s");
            Assert.InRange(depth, -1e-6, 1e-6);
            Assert.True(most < 1e-4, $"{most * 1e6:F0} µm deep as it came down");
            Assert.True(b.Velocity.Length < 1e-3, "it lies still");
        }

        /// <summary>
        /// [tutucu-yuk] What pushes a part down and goes after it at a fall's speed (<see cref="SceneHold"/>, half of a broken board under the press that broke it): it is no force
        /// on the part but a limit on its speed, and the contacts that met it were not taken for loaded. Each substep left them going in at half a metre a second, the next
        /// took that for a blow and began again from nothing: one half in thirty went 15 to 35 mm into the floor, and the others 0.7.
        /// [itilen-sekme] And it comes to rest there: pushed on while a corner was thrown back, seven in ten rattled from one corner to the other at 300 rad/s for good.
        /// </summary>
        [Fact]
        public void WhatIsPushedDownAtASpeedStaysOnTheFloor()
        {
            const double half = 0.02, wide = 0.015, thin = 0.0008, step = 1e-3;
            double worst = 0, fastest = 0, turning = 0;
            int sank = 0, left = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var random = new Random(seed);
                var s = new PhysicsScene { MultiRate = true };
                var b = SceneBody.Box("half", new Vec3(2 * half, 2 * wide, 2 * thin), 0.0044, new Vec3(0, 0, 0.03), "FR4");
                b.Orientation = (Quat.FromAxisAngle(new Vec3(0, 1, 0), (random.NextDouble() < 0.5 ? -1 : 1) * (0.6 + 0.9 * random.NextDouble())) * Quat.FromAxisAngle(new Vec3(1, 0, 0), 0.2 * (random.NextDouble() - 0.5))).Normalized();
                s.Bodies.Add(b);
                double press = 200 + 400 * random.NextDouble(), goes = 0;
                var push = new SceneHold(b, new Vec3(0, 0, -1), false) { Local = new Vec3(half * (2 * random.NextDouble() - 1), wide * (random.NextDouble() - 0.5), thin), Pushes = true, Limit = press };
                s.Holds.Add(push);
                double deep = 0;
                for (int i = 0; i < 400; i++)
                {
                    // as a broken part's is moved on: it gathers speed as it would fall, and no more than what it leans on lets it
                    double now = -(b.Velocity + b.AngularVelocity.Cross(b.Orientation.Rotate(push.Local))).Z;
                    if (i > 0) goes = Math.Max(0, goes - Math.Max(0, goes - now));
                    push.SpeedFrom = goes;
                    push.SpeedTo = goes += 9.80665 * step;
                    push.Enabled = now <= push.SpeedTo;
                    s.Step(step);
                    deep = Math.Max(deep, -b.EffectiveShape!.WorldBounds(b.Position, b.Orientation).Min.Z);
                    fastest = Math.Max(fastest, b.Velocity.Length);
                    if (i >= 300) turning = Math.Max(turning, b.AngularVelocity.Length);
                }

                if (deep > 2e-4) sank++;
                if (!(b.Position.Z < 2 * thin)) left++;
                worst = Math.Max(worst, deep);
            }

            _out.WriteLine($"{worst * 1000:F3} mm into the floor at most, {sank} of 60 more than 0.2 mm; {fastest:F2} m/s at most; {left} did not come to lie on it; {turning:F3} rad/s at most in the last tenth of a second");
            Assert.True(worst < 1e-3, $"{worst * 1000:F1} mm into the floor, {sank} of 60 more than 0.2 mm");
            Assert.InRange(fastest, 0.1, 7);   // (one pressed just beside the corner it stands on is flicked up by it: 5.6 m/s at most from 400 starts)
            Assert.InRange(turning, 0, 0.1);
        }

        /// <summary>
        /// [degmeden-sekme] A ball thrown at a light plate by what brings it to its speed at once: until it is there the plate stays where it is. The push that threw it made the
        /// contact it was coming to a loaded one, and those were solved in the relaxation as if they had met: the plate went off 3 mm before the ball came.
        /// </summary>
        [Fact]
        public void APlateStaysWhereItIsUntilWhatIsThrownAtItComes()
        {
            var s = new PhysicsScene { MultiRate = true, Gravity = Vec3.Zero, AirDensity = 0 };
            var ball = SceneBody.Sphere("ball", 0.02, 0.26, new Vec3(-0.05, 0, 10), "steel");
            var plate = SceneBody.Box("plate", new Vec3(0.004, 0.06, 0.06), 0.005, new Vec3(0, 0, 10), "steel");
            s.Bodies.Add(ball);
            s.Bodies.Add(plate);
            var hold = new SceneHold(ball, new Vec3(1, 0, 0), false) { SpeedFrom = 25, SpeedTo = 25 };
            s.Holds.Add(hold);
            s.Step(1e-3);
            _out.WriteLine($"after the step: the ball {ball.Velocity.X:F3} m/s at {ball.Position.X * 1000:F3} mm, the plate {plate.Velocity.X:F3} m/s at {plate.Position.X * 1000:F3} mm");
            Assert.InRange(ball.Velocity.X, 25 - 1e-6, 25 + 1e-6);
            Assert.InRange(plate.Velocity.Length, 0, 1e-9);
            hold.Enabled = false;
            s.Step(1e-3);
            _out.WriteLine($"after the next: the ball {ball.Velocity.X:F3} m/s, the plate {plate.Velocity.X:F3} m/s");
            Assert.True(plate.Velocity.X > ball.Velocity.X && ball.Velocity.X > 20, "it is struck");
            Assert.InRange(0.26 * ball.Velocity.X + 0.005 * plate.Velocity.X, 0.26 * 25 * (1 - 1e-6), 0.26 * 25 * (1 + 1e-6));
        }

        [Fact]
        public void AThinPartHeldInAClampKeepsItsPlace()
        {
            // a 2 g plate between a fixed wall and a 200 g jaw pushed by 500 N, in the air: the grip carries it (μ·N·2 ≫ m·g)
            var s = new PhysicsScene { MultiRate = true };
            s.Bodies.Add(SceneBody.StaticBox("wall", new Vec3(0.02, 0.04, 0.04), new Vec3(-0.01, 0, 0.1), Quat.Identity, "steel"));
            var plate = SceneBody.Box("plate", new Vec3(0.002, 0.02, 0.02), 0.002, new Vec3(0.0012, 0, 0.1), "steel");
            var jaw = SceneBody.Box("jaw", new Vec3(0.02, 0.03, 0.03), 0.2, new Vec3(0.013, 0, 0.1), "steel");
            jaw.LockPosition = 6;
            jaw.LockRotation = 7;
            s.Bodies.Add(plate);
            s.Bodies.Add(jaw);
            for (int i = 0; i < 1000; i++)
            {
                jaw.AddForce(new Vec3(-500, 0, 0));
                s.Step(1e-3);
            }

            _out.WriteLine($"the plate's middle {plate.Position.X * 1000:F4} mm from the wall, {(plate.Position.Z - 0.1) * 1000:F4} mm from where it was taken; the jaw's face at {(jaw.Position.X - 0.01) * 1000:F4} mm");
            Assert.InRange(plate.Position.X, 0.001 - 2e-6, 0.001 + 2e-6);
            Assert.InRange(jaw.Position.X - 0.01, 0.002 - 4e-6, 0.002 + 4e-6);
            Assert.InRange(plate.Position.Z - 0.1, -1e-4, 1e-5);
        }

        [Theory]
        [InlineData(5)]
        [InlineData(500)]
        public void AColumnCarriesTheLoadDown(double load)
        {
            // four 5 g cubes on one another, the top one pressed: each hands the load on to the next
            var s = new PhysicsScene { MultiRate = true };
            var cubes = new SceneBody[4];
            for (int i = 0; i < 4; i++) s.Bodies.Add(cubes[i] = SceneBody.Box("c" + i, new Vec3(0.01, 0.01, 0.01), 0.005, new Vec3(0, 0, 0.005 + 0.01 * i), "steel"));
            for (int i = 0; i < 1000; i++)
            {
                cubes[3].AddForce(new Vec3(0, 0, -load));
                s.Step(1e-3);
            }

            double sunk = 0.035 - cubes[3].Position.Z, aside = Math.Sqrt(cubes[3].Position.X * cubes[3].Position.X + cubes[3].Position.Y * cubes[3].Position.Y);
            _out.WriteLine($"{load} N: the top {sunk * 1e6:F2} µm down, {aside * 1e6:F2} µm aside, {cubes[3].Velocity.Length * 1000:F4} mm/s");
            Assert.InRange(sunk, -2e-6, 5e-5);
            Assert.True(aside < 2e-5 && cubes[3].Velocity.Length < 1e-3);
        }

        [Fact]
        public void APressDrivenThroughItsJointDoesNotSinkIn()
        {
            // a 20 g ram on a slide, driven down by 200 N, on a 3 g puck: no force from outside, only what the faces carry
            var s = new PhysicsScene { MultiRate = true };
            var puck = SceneBody.Cylinder("puck", 0.005, 0.005, 0.003, new Vec3(0, 0, 0.0025), "steel");
            var ram = SceneBody.Box("ram", new Vec3(0.02, 0.02, 0.02), 0.02, new Vec3(0, 0, 0.0155), "steel");
            s.Bodies.Add(puck);
            s.Bodies.Add(ram);
            s.Joints.Add(new SceneJoint("slide", JointKind.Slider, ram, null, ram.Position, Vec3.UnitZ) { MotorTorque = -200 });
            double most = 0;
            for (int i = 0; i < 600; i++)
            {
                s.Step(1e-3);
                most = Math.Max(most, 0.015 - ram.Position.Z);
            }

            double gap = ram.Position.Z - 0.01 - 0.005;
            _out.WriteLine($"the ram's face {gap * 1e6:F1} µm over the puck's height, at most {most * 1e6:F0} µm into it; the puck {(0.0025 - puck.Position.Z) * 1e6:F1} µm down");
            Assert.InRange(gap, -3e-5, 1e-6);
            Assert.True(most < 1e-4, "nor as it comes down");
            Assert.InRange(0.0025 - puck.Position.Z, -1e-6, 2e-5);
        }

        [Fact]
        public void APartCaughtBetweenTwoThatDoNotGiveIsNotThrown()
        {
            // a plate that goes where it is told comes down 0.2 mm into a part on the floor, stays and goes up again
            var s = new PhysicsScene { MultiRate = true };
            var plate = SceneBody.StaticBox("plate", new Vec3(0.05, 0.05, 0.01), new Vec3(0, 0, 0.0151), Quat.Identity, "steel");
            plate.IsKinematic = true;
            var part = SceneBody.Box("part", new Vec3(0.01, 0.01, 0.01), 0.008, new Vec3(0, 0, 0.005), "steel");
            s.Bodies.Add(plate);
            s.Bodies.Add(part);
            double fast = 0;
            for (int i = 0; i < 1200; i++)
            {
                plate.Velocity = new Vec3(0, 0, i < 300 ? -1e-3 : i < 600 ? 0 : 1e-3);
                s.Step(1e-3);
                fast = Math.Max(fast, part.Velocity.Length);
            }

            _out.WriteLine($"the part at most {fast * 1000:F2} mm/s, {(part.Position.Z - 0.005) * 1e6:F1} µm off the floor at the end, {new Vec3(part.Position.X, part.Position.Y, 0).Length * 1e6:F1} µm aside");
            Assert.True(fast < 0.05, $"{fast} m/s");
            Assert.True(Math.Abs(part.Position.Z - 0.005) < 2e-5);
        }

        /// <summary>
        /// The ready Z axis: a motor's shaft and a screw drawn 1.4 mm into their coupling's bore, bushes on their rods. Taken for a heavy load
        /// they were held without softness, and pushed each other with 2.7 MN for a step. [gomulu-cift] From four starts a nanometre apart: one of
        /// 160 came to it still, with 12 kN, as the points the two were drawn together by gave way to others or one side alone pushed.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(36)]
        [InlineData(65)]
        [InlineData(71)]
        public void PartsDrawnIntoEachOtherAreNoHeavyLoad(int start)
        {
            var w = WorldCatalog.Build("z-axis", PartLibrary.Default)!;
            var rng = new Random(start);
            if (start > 0)
                foreach (var o in w.Objects)
                {
                    o.Pose.X += (rng.NextDouble() - 0.5) * 2e-9;
                    o.Pose.Y += (rng.NextDouble() - 0.5) * 2e-9;
                    o.Pose.Z += (rng.NextDouble() - 0.5) * 2e-9;
                }

            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.KeepStepContacts = true;
            var list = new List<ContactSample>();
            double most = 0;
            for (int i = 0; i < 400; i++)
            {
                p.Advance(p.Step, null);
                list.Clear();
                p.Scene.CopyStepContacts(list);
                foreach (var c in list) most = Math.Max(most, c.ForceOnA.Length);
            }

            _out.WriteLine($"the Z axis: {most:0} N at most between two of its parts");
            Assert.True(most < 1000, $"{most:0} N between two parts");
        }
    }
}
