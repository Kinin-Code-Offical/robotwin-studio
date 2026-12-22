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
    /// <summary>[dayama-rotor] A joint's end stop does not give, whatever pushes against it and however light what turns is.</summary>
    public class JointStopTests
    {
        private readonly ITestOutputHelper _out;

        public JointStopTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneJoint Joint) Wheel(double inertia, JointKind kind = JointKind.Hinge)
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var wheel = SceneBody.Cylinder("wheel", Math.Sqrt(2 * inertia / 0.1), 0.01, 0.1, new Vec3(0, 0, 0.5));
            wheel.LinearDrag = wheel.AngularDrag = 0;
            s.AddBody(wheel);
            var j = s.AddJoint(kind, wheel, null, wheel.Position, Vec3.UnitZ, "j");
            (j.Lower, j.Upper) = (-1, 1);
            return (s, j);
        }

        /// <summary>
        /// [dayama-sinirsiz] A drive with no most (a joint load without a limit) told to go on past its stop: it stands there, its push
        /// finite, holds against a pull off it, and leaves at once at its speed. The two pushed against each other without end, and
        /// the joint's angle was no number from its stop on.
        /// </summary>
        [Theory]
        [InlineData(JointKind.Hinge, 1)]
        [InlineData(JointKind.Hinge, -1)]
        [InlineData(JointKind.Slider, 1)]
        [InlineData(JointKind.Slider, -1)]
        public void ADriveWithoutAMostStandsAtItsStop(JointKind kind, int way)
        {
            var (s, j) = Wheel(1e-4, kind);
            (j.Lower, j.Upper, j.Drive, j.TargetSpeed) = (-0.05, 0.05, JointDrive.Velocity, way * 0.5);
            for (int i = 0; i < 400; i++)
            {
                if (i == 200) j.MotorTorque = -way * 0.02;
                s.Step(1e-3);
                Assert.True(double.IsFinite(j.Angle) && double.IsFinite(j.DriveTorque), $"{i} ms: {j.Angle}, {j.DriveTorque}");
                Assert.True(way * j.Angle < 0.05 + 1e-9, $"{i} ms: {j.Angle}");
                if (i > 110) Assert.True(Math.Abs(way * j.Angle - 0.05) < 1e-7 && Math.Abs(j.Speed) < 1e-6, $"{i} ms: {j.Angle}, {j.Speed}");
                if (i > 210) Assert.True(Math.Abs(j.DriveTorque - way * 0.02) < 1e-4, $"{i} ms: {j.DriveTorque}");   // what pulls it off, and no more
            }

            (j.MotorTorque, j.TargetSpeed) = (0, -way * 0.5);
            for (int i = 0; i < 50; i++) s.Step(1e-3);
            Assert.True(Math.Abs(j.Angle - way * 0.025) < 1e-6 && Math.Abs(j.Speed + way * 0.5) < 1e-6, $"{j.Angle}, {j.Speed}");
        }

        /// <summary>[dayama-sinirsiz] The same from a world: a joint load without a limit, its speed or its place past the joint's stop.</summary>
        [Theory]
        [InlineData(false, TimedLoadKind.JointSpeed)]
        [InlineData(false, TimedLoadKind.JointPosition)]
        [InlineData(true, TimedLoadKind.JointSpeed)]
        [InlineData(true, TimedLoadKind.JointPosition)]
        public void AJointLoadWithoutALimitStandsAtTheStop(bool slide, TimedLoadKind kind)
        {
            var w = new WorldDocument { Loads = new List<TimedLoad>() };
            w.Environment.Gravity = 0;
            var a = w.AddBody("box", 0.2, 0.02, 0.02, new WorldPose { X = 0.1, Z = 1 }, "ÇELİK");
            a.MassKg = 0.5;
            w.Joints.Add(new WorldJoint
            {
                Id = "J1", Kind = slide ? WorldJointKind.Slider : WorldJointKind.Hinge, ObjectA = a.Id, AnchorZ = 1.01, AxisX = slide ? 1 : 0, AxisZ = slide ? 0 : 1,
                Lower = slide ? -0.05 : -20, Upper = slide ? 0.05 : 20
            });
            w.Loads.Add(new TimedLoad { Id = "L1", Target = "J1", Kind = kind, X = slide ? 0.2 : 1, Duration = 1 });
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var j = p.Scene.Joints.First(x => x.Id == "J1");
            double stop = j.Upper!.Value, most = 0;
            while (p.Scene.Time < 0.9)
            {
                p.Advance(p.Step, null);
                Assert.True(double.IsFinite(j.Angle), $"no number at {p.Scene.Time * 1e3:F0} ms");
                most = Math.Max(most, j.Angle);
            }

            _out.WriteLine($"stop {stop:F4}, furthest {most:F6}, at {j.Angle:F6}, drive {j.DriveTorque:G3}");
            Assert.True(most < stop + 1e-6 && Math.Abs(j.Angle - stop) < 1e-5, $"{most} of {stop}, at {j.Angle}");
        }

        /// <summary>A steady torque on a wheel at its stop: as a spring on the wheel's own inertia, 2 N·m went 0.88 rad past it on 1e-6 kg·m².</summary>
        [Theory]
        [InlineData(1e-6, 2, 1)]
        [InlineData(1e-6, 2, -1)]
        [InlineData(1e-4, 2, 1)]
        [InlineData(1e-2, 2, 1)]
        [InlineData(1e-6, 0.01, 1)]
        public void AStopHoldsUnderASteadyTorque(double inertia, double torque, int way)
        {
            var (s, j) = Wheel(inertia);
            double most = 0;
            for (int i = 0; i < 400; i++)
            {
                j.MotorTorque = way * torque;
                s.Step(1e-3);
                most = Math.Max(most, way * j.Angle - 1);
            }

            _out.WriteLine($"{torque} N·m on {inertia:E0} kg·m²: at most {most:E1} rad past the stop, at {j.Angle:F6} rad and {j.Speed:E1} rad/s, the stop's {j.ReactionTorque.Z:F6} N·m");
            Assert.InRange(most, -1e-3, 1e-9);
            Assert.InRange(Math.Abs(j.Speed), 0, 1e-9);
            Assert.Equal(-way * torque, j.ReactionTorque.Z, 6);
        }

        /// <summary>A slider's stop under a force, likewise.</summary>
        [Fact]
        public void ASlidersStopHoldsUnderASteadyForce()
        {
            var (s, j) = Wheel(1e-5, JointKind.Slider);
            for (int i = 0; i < 400; i++)
            {
                j.MotorForce = 500;
                s.Step(1e-3);
            }

            _out.WriteLine($"at {j.Position:F6} m, {j.Speed:E1} m/s, the stop's {j.ReactionForce.Z:F3} N");
            Assert.InRange(j.Position - 1, -1e-3, 1e-9);
            Assert.InRange(Math.Abs(j.Speed), 0, 1e-9);
            Assert.Equal(-500, j.ReactionForce.Z, 3);
        }

        /// <summary>
        /// A gear motor's rotor, hundreds of times its wheel's inertia at the shaft, running into the stop: it stands there at once, with the
        /// wheel. Solved one after the other, the stop saw the wheel alone and the rotor went on knocking at it at 5 rad/s.
        /// </summary>
        [Theory]
        [InlineData(4.8e-7, 2.47e-4, 0.32)]
        [InlineData(1.1e-6, 3.32e-4, 0.51)]
        [InlineData(1e-3, 1e-4, 0.03)]
        public void AMotorsRotorStopsWithItsWheel(double wheel, double rotor, double torque)
        {
            const double dt = 1e-3;
            var (s, j) = Wheel(wheel);
            j.Drive = JointDrive.Velocity;
            j.DriveInertia = rotor;
            int met = -1;
            double most = 0, after = 0, ran = 0;
            for (int i = 0; i < 1500; i++)
            {
                j.TargetSpeed = j.DriveRun + torque / rotor * dt;   // what the winding gives its rotor over the step
                double was = j.Speed;
                s.Step(dt);
                most = Math.Max(most, j.Angle - 1);
                if (met < 0 && was > 0 && j.Speed < 0.5 * was) (met, ran) = (i, was);
                if (met >= 0 && i > met) after = Math.Max(after, Math.Max(Math.Abs(j.Speed), Math.Abs(j.DriveRun)));
            }

            _out.WriteLine($"rotor {rotor:E2} on {wheel:E1} kg·m²: met the stop at {ran:F1} rad/s; {most:E1} rad past it at most, {after:E1} rad/s after; the drive gives {j.DriveTorque:F5} N·m of {torque}");
            Assert.True(met >= 0, "it never met its stop");
            Assert.InRange(most, -1e-3, 1e-9);
            Assert.InRange(after, 0, 1e-6);
            Assert.Equal(torque, j.DriveTorque, 5);
        }

        /// <summary>
        /// [lastik-dayama] A 5 kg block on a slide falls onto a rubber stop of 0.2 N/µm at 0.3 m/s: without damping it goes in by v·√(m/k) (and what its
        /// weight adds) and comes back as fast; with it, it comes back slower, and comes to rest its weight over the stiffness in.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(300)]
        public void ARubberStopGivesByItsStiffness(double damping)
        {
            const double k = 2e5, m = 5, v = 0.3;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.1, 0.1, 0.1), m, new Vec3(0, 0, 1)));
            foreach (var b in s.Bodies) (b.LinearDrag, b.AngularDrag, b.LinearDamping, b.AngularDamping) = (0, 0, 0, 0);
            var slide = s.AddJoint(JointKind.Slider, block, null, block.Position, Vec3.UnitZ, "slide");
            slide.Lower = -0.002;
            (slide.StopStiffness, slide.StopDamping) = (k, damping);
            block.Velocity = Vec3.UnitZ * -v;
            double deepest = 0, back = 0, g = s.Gravity.Length, hit = Math.Sqrt(v * v + 2 * g * 0.002);
            for (int i = 0; i < 3000; i++)
            {
                s.Step(2.5e-4);
                deepest = Math.Max(deepest, -0.002 - slide.Position);
                if (i < 200) back = Math.Max(back, slide.Speed);
            }

            double still = m * g / k, undamped = still + Math.Sqrt(still * still + hit * hit * m / k);
            _out.WriteLine($"damping {damping}: {deepest * 1e3:F3} mm in ({undamped * 1e3:F3} undamped), back at {back / hit:F3} of its speed; {(-0.002 - slide.Position) * 1e6:F1} µm in at the end ({still * 1e6:F1})");
            if (damping == 0)
            {
                Assert.InRange(deepest / undamped, 0.95, 1.01);   // (a quarter-millisecond implicit step takes a little of it)
                Assert.InRange(back / hit, 0.9, 1.01);
                return;
            }

            Assert.InRange(deepest / undamped, 0.6, 0.95);
            Assert.InRange(back / hit, 0.4, 0.8);
            Assert.InRange((-0.002 - slide.Position) / still, 0.98, 1.02);
        }
    }
}
