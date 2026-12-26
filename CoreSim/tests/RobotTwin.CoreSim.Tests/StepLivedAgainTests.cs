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
    /// [kirbac-geri] A step taken back and lived the same way again comes out the same. Where things stood is not all a step begins with: what each contact pushed with and since when, how the
    /// joints shared their loads, what a rope had, a wheel's turn. Whatever is left out, the second time starts from the wrong push: a chain over a drum lost a twentieth of its speed that way.
    /// </summary>
    public class StepLivedAgainTests
    {
        private readonly ITestOutputHelper _out;

        public StepLivedAgainTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("chain over a drum", 260, 0)]
        [InlineData("heap", 300, 0)]
        [InlineData("jointed heap", 300, 0)]
        [InlineData("car", 300, 0)]
        [InlineData("rope and hold", 300, 0)]
        public void AStepLivedAgainTheSameWayComesOutTheSame(string what, int steps, double most)
        {
            PhysicsScene once = Build(what), twice = Build(what);
            twice.LivesTwice = true;
            double worst = 0;
            int first = -1;
            for (int i = 0; i < steps; i++)
            {
                once.Step(1e-3);
                twice.Step(1e-3);
                for (int k = 0; k < once.Bodies.Count; k++)
                {
                    SceneBody a = once.Bodies[k], b = twice.Bodies[k];
                    double off = Math.Max((a.Velocity - b.Velocity).Length, Math.Max((a.Position - b.Position).Length, 0.01 * (a.AngularVelocity - b.AngularVelocity).Length));
                    if (off > 0 && first < 0) first = i;
                    worst = Math.Max(worst, off);
                }

                Assert.True(worst <= most, $"step {i}: {worst:G3} m/s off, first in step {first}");
            }

            _out.WriteLine($"{what}: {worst:G3} m/s off at most in {steps} steps, each lived twice");
            Assert.Equal(steps + once.StepsTakenBack, twice.StepsTakenBack);
            Assert.Equal(once.Time, twice.Time, 1e-12);
            Assert.Equal(once.PendingEvents.Select(e => (e.Time, e.Source, e.Kind)), twice.PendingEvents.Select(e => (e.Time, e.Source, e.Kind)));   // told once
            Assert.Equal(once.ContactHeatTotal, twice.ContactHeatTotal, 1e-12);
            foreach (var (a, b) in once.Bodies.Zip(twice.Bodies)) Assert.Equal(a.ContactHeat, b.ContactHeat, 1e-12);   // [duran-isi] what stands still too
            foreach (MomentumSource source in Enum.GetValues(typeof(MomentumSource)))
            {
                Vec3 gave = once.MomentumFrom(source), again = twice.MomentumFrom(source);
                Assert.True((gave - again).Length < 1e-10, $"{source} gave {gave.X:G6}, {gave.Y:G6}, {gave.Z:G6} N·s, lived twice {again.X:G6}, {again.Y:G6}, {again.Z:G6}");
            }
        }

        /// <summary>And in the ready worlds, with all that is in them: welded groups that keep a place of their own, joints held still, gears and their friction, magnets, wheels, what sleeps.</summary>
        [Theory]
        [InlineData("line-follower")]
        [InlineData("sensor-rover")]
        [InlineData("z-axis")]
        [InlineData("containers")]
        [InlineData("esnek-govdeler")]
        [InlineData("buhar-kapak")]
        [InlineData("sarkac")]
        public void AWorldWhoseStepsAreLivedTwiceIsTheSameWorld(string name)
        {
            WorldRunner Runner(bool twice)
            {
                var r = new WorldRunner(WorldCatalog.Build(name, PartLibrary.Default)!, new RunnerOptions { Firmware = true });
                r.Step(1e-3);
                var s = r.Physics!.Scene;
                (s.MultiRate, s.KeepStepContacts, s.LivesTwice) = (false, true, twice);   // (lived again it goes at one rate)
                return r;
            }

            using WorldRunner once = Runner(false), again = Runner(true);
            for (int i = 0; i < 120; i++)   // (joints come to be held after a twentieth of a second, and sleep after two fifths)
            {
                once.Step(5e-3);
                again.Step(5e-3);
                foreach (var (a, b) in once.Physics!.Scene.Bodies.Zip(again.Physics!.Scene.Bodies))
                    Assert.True(a.Position.Equals(b.Position) && a.Orientation.Equals(b.Orientation) && a.Velocity.Equals(b.Velocity) && a.AngularVelocity.Equals(b.AngularVelocity),
                        $"{name} after {i} × 5 ms: {a.Id} {(a.Position - b.Position).Length:G3} m, {(a.Velocity - b.Velocity).Length:G3} m/s off");
            }

            Assert.InRange(again.Physics!.Scene.StepsTakenBack, 600, int.MaxValue);
        }

        private static PhysicsScene Build(string what)
        {
            var random = new Random(4);
            double Between(double a, double b) => a + (b - a) * random.NextDouble();
            var s = new PhysicsScene { AirDensity = 0, KeepStepContacts = true };
            switch (what)
            {
                case "chain over a drum":
                {
                    const double r = 0.02, link = 0.012;
                    var drum = SceneBody.Cylinder("drum", r, 0.02, 0.05, new Vec3(0, 0, 0.4), "steel");
                    drum.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                    drum.IsStatic = true;
                    s.AddBody(drum);
                    double rp = r + 0.0025, turn = 2 * Math.Asin(link / (2 * rp));
                    Vec3 At(double u)   // link by link: up the left side, over the drum, down the right
                    {
                        double a = Math.PI - u * turn;
                        if (a > Math.PI) return new Vec3(-rp, 0, 0.4 + u * link);
                        return a < 0 ? new Vec3(rp, 0, 0.4 + a / turn * link) : new Vec3(rp * Math.Cos(a), 0, 0.4 + rp * Math.Sin(a));
                    }

                    SceneBody? last = null;
                    for (int k = -8; k < 16; k++)
                    {
                        Vec3 a = At(k), b = At(k + 1), along = (b - a).Normalized();
                        var x = SceneBody.Box($"link{k}", new Vec3(link, 0.006, 0.004), 0.003, (a + b) * 0.5, "ice");
                        x.Orientation = Quat.FromAxisAngle(Vec3.UnitY, -Math.Atan2(along.Z, along.X));
                        s.AddBody(x);
                        if (last != null) s.AddJoint(JointKind.Hinge, x, last, a, Vec3.UnitY, $"pin{k}");
                        if (k == -8 || k == 15)
                        {
                            var end = k < 0 ? a : b;
                            var w = s.AddBody(SceneBody.Box($"load{k}", new Vec3(0.02, 0.02, 0.02), k < 0 ? 1 : 3, end - new Vec3(0, 0, 0.015), "steel"));
                            s.AddJoint(JointKind.Ball, w, x, end, Vec3.UnitY, $"hook{k}");
                            s.NoCollide.Add((w, x));
                        }

                        last = x;
                    }

                    return s;
                }

                case "heap":
                case "jointed heap":
                {
                    s.ContactHeatShare = (_, _) => 0.5;
                    var plate = s.AddBody(SceneBody.Box("plate", new Vec3(0.3, 0.3, 0.01), 1, new Vec3(0, 0, 0.005), "steel"));
                    plate.IsStatic = true;
                    for (int i = 0; i < 18; i++)
                    {
                        var at = new Vec3(Between(-0.04, 0.04), Between(-0.04, 0.04), 0.04 + 0.035 * i);
                        var q = Quat.FromAxisAngle(new Vec3(Between(-1, 1), Between(-1, 1), 1).Normalized(), Between(0, 3));
                        SceneBody Part(string name, Vec3 place)
                        {
                            var b = SceneBody.Box(name, new Vec3(Between(0.015, 0.04), Between(0.015, 0.03), Between(0.01, 0.02)), Between(0.01, 0.2), place, random.Next(2) == 0 ? "steel" : "PLA");
                            b.Orientation = q;
                            return s.AddBody(b);
                        }

                        var one = Part($"a{i}", at);
                        if (what == "heap") continue;
                        var other = Part($"b{i}", at + q.Rotate(new Vec3(0.045, 0, 0)));
                        s.AddJoint(random.Next(2) == 0 ? JointKind.Hinge : JointKind.Ball, other, one, at + q.Rotate(new Vec3(0.0225, 0, 0)), q.Rotate(Vec3.UnitZ), $"j{i}");
                    }

                    return s;
                }

                case "car":
                {
                    s.AirDensity = 1.2;
                    var body = s.AddBody(SceneBody.Box("body", new Vec3(0.2, 0.1, 0.03), 0.6, new Vec3(0, 0, 0.05), "PLA"));
                    for (int i = 0; i < 4; i++)
                    {
                        var at = new Vec3(i < 2 ? 0.07 : -0.07, i % 2 == 0 ? 0.065 : -0.065, 0.03);
                        var tyre = SceneBody.Cylinder($"tyre{i}", 0.03, 0.02, 0.03, at, "rubber");
                        tyre.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                        s.AddBody(tyre);
                        var axle = s.AddJoint(JointKind.Hinge, tyre, body, at, Vec3.UnitY, $"axle{i}");
                        axle.MotorTorque = 0.01 + 0.002 * i;
                        (axle.DriveInertia, axle.DriveSpin) = (1e-6, 2e-6);
                    }

                    var cart = s.AddBody(SceneBody.Box("cart", new Vec3(0.1, 0.1, 0.02), 0.3, new Vec3(0, 0.5, 0.04), "PLA"));
                    foreach (double x in new[] { -0.04, 0.04 })
                        foreach (double y in new[] { -0.05, 0.05 })
                            s.Wheels.Add(new Wheel { Body = cart, Mount = new Vec3(x, y, -0.01), Radius = 0.025, Drive = WheelDrive.Torque, DriveTorque = 2e-3 });
                    s.Propellers.Add(new Propeller { Body = cart, AngularVelocity = 300, Mount = new Vec3(0, 0, 0.03) });
                    s.AddBody(SceneBody.Sphere("ball", 0.02, 0.05, new Vec3(0.3, 0, 0.02), "steel"));
                    return s;
                }

                default:
                {
                    var a = s.AddBody(SceneBody.Box("a", new Vec3(0.03, 0.03, 0.03), 0.2, new Vec3(0, 0, 0.5), "steel"));
                    var b = s.AddBody(SceneBody.Box("b", new Vec3(0.03, 0.03, 0.03), 0.1, new Vec3(0.1, 0, 0.3), "steel"));
                    s.AddJoint(JointKind.Ball, a, null, new Vec3(0, 0, 0.6), Vec3.UnitZ, "ceiling");
                    s.Tethers.Add(new SceneTether(a, Vec3.Zero, b, Vec3.Zero) { Length = 0.2, Stiffness = 2000, Damping = 0.5 });
                    var held = s.AddBody(SceneBody.Box("held", new Vec3(0.03, 0.03, 0.03), 0.1, new Vec3(0.5, 0, 0.3), "steel"));
                    s.Holds.Add(new SceneHold(held, Vec3.UnitZ, false) { Local = new Vec3(0.01, 0, 0), Limit = 3, SpeedFrom = 0.1, SpeedTo = 0.1 });
                    return s;
                }
            }
        }
    }
}
