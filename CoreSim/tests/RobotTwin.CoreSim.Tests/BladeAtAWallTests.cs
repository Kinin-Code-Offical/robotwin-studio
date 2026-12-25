using System;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [pervane-defteri] A frame pressed against a wall, with a blade a hundredth its weight driven round on it: the blade's corners meet the wall, and rub themselves further
    /// into it or out of it. Whatever they do, what the two parts gain in momentum is what the wall and the push gave them.
    /// </summary>
    public class BladeAtAWallTests
    {
        private readonly ITestOutputHelper _out;

        public BladeAtAWallTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void WhatTheBladeAndItsFrameGainIsWhatTheyWereGiven()
        {
            const int runs = 1000;
            var gaps = new double[runs];
            long met = 0;
            Parallel.For(0, runs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            {
                var r = new Random(1000 + k);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                var s = new PhysicsScene { Gravity = Vec3.Zero, AirDensity = 0, GroundEnabled = false };
                s.AddBody(SceneBody.StaticBox("wall", new Vec3(0.02, 2, 2), new Vec3(-0.01, 0, 0), Quat.Identity));
                double heavy = U(0.03, 0.3), light = U(5e-4, 5e-3);
                var q = Quat.FromAxisAngle(new Vec3(U(-1, 1), U(-1, 1), U(-1, 1)).Normalized(), U(0, 3.1));
                Vec3 at = new Vec3(U(0.045, 0.06), 0, 0), up = q.Rotate(new Vec3(0, 0, 0.02)), above = q.Rotate(new Vec3(0, 0, 0.026)), axis = q.Rotate(Vec3.UnitZ);
                Vec3 v = new Vec3(-U(0.05, 0.6), U(-0.2, 0.2), U(-0.2, 0.2)), w = new Vec3(U(-20, 20), U(-20, 20), U(-20, 20));
                double spin = U(-300, 300);
                SceneBody Add(SceneBody body, Vec3 arm, double turns)
                {
                    body.Orientation = q;
                    body.Velocity = v + w.Cross(arm);
                    body.AngularVelocity = w + axis * turns;
                    return s.AddBody(body);
                }

                var frame = Add(SceneBody.Box("frame", new Vec3(0.06, 0.06, 0.03), heavy, at), Vec3.Zero, 0);
                var blade = Add(SceneBody.Box("blade", new Vec3(0.055, 0.008, 0.002), light, at + up), up, spin);
                var axle = s.AddJoint(new SceneJoint("axle", JointKind.Hinge, blade, frame, at + up, axis));
                (axle.Drive, axle.TargetSpeed, axle.Damping, axle.Friction) = (JointDrive.Velocity, U(50, 2000) * (U(0, 1) < 0.5 ? -1 : 1), Math.Pow(10, U(-9, -6)), 5e-5);
                if (k % 2 == 0) s.AddJoint(new SceneJoint("shaft", JointKind.Fixed, Add(SceneBody.Cylinder("shaft", 0.006, 0.012, light, at + above), above, spin), blade, at + up, Vec3.UnitZ) { Weld = true });
                frame.ExternalForce = new Vec3(-U(0.02, 1), 0, 0);

                Vec3 Gap()
                {
                    var p = s.BodiesMomentum().Linear;
                    foreach (var source in Enum.GetValues<MomentumSource>()) p -= s.MomentumFrom(source);
                    return p;
                }

                var was = Gap();
                double most = 0, had = 0;
                for (int i = 0; i < 300; i++)
                {
                    s.Step(5e-4);
                    var now = Gap();
                    most = Math.Max(most, (now - was).Length);
                    had = Math.Max(had, s.BodiesMomentum().Linear.Length);
                    was = now;
                }

                gaps[k] = most / had;
                if (s.MomentumFrom(MomentumSource.Ground).Length > 1e-9) Interlocked.Increment(ref met);
            });

            Array.Sort(gaps);
            _out.WriteLine($"{met} of {runs} met the wall; the most a step's gain differs from what was given: {gaps[runs - 1]:E1}, {gaps[runs - 2]:E1}, {gaps[runs - 3]:E1} of their momentum, in the middle {gaps[runs / 2]:E1}");
            Assert.True(met > runs / 2);
            Assert.InRange(gaps[runs - 1], 0, 1e-9);
        }
    }
}
