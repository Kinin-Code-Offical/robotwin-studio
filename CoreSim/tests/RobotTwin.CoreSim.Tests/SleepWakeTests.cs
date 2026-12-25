using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [uyku-uyan] A body asleep is left out of the solve, so whatever held it has to wake it when it goes: the lock on its axes, the
    /// joint or the rope it hung from, the body it stood on, the friction that kept it on a slope. Each taken away from a body that has
    /// slept, and the body half a second later compared with what free fall or the slope gives.
    /// </summary>
    public class SleepWakeTests
    {
        private readonly ITestOutputHelper _out;

        public SleepWakeTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("lock")]
        [InlineData("joint off")]
        [InlineData("joint gone")]
        [InlineData("rope gone")]
        [InlineData("support gone")]
        [InlineData("support moved")]
        [InlineData("support let through")]
        [InlineData("support asleep gone")]
        [InlineData("static freed")]
        [InlineData("ice")]
        [InlineData("heavier on a spring")]
        [InlineData("belt started")]
        public void WhatHeldASleeperWakesItWhenItGoes(string what)
        {
            var s = new PhysicsScene { SleepEnabled = true, GroundEnabled = false };
            var body = SceneBody.Box("body", new Vec3(0.1, 0.1, 0.1), 1, new Vec3(0, 0, 1));
            s.AddBody(body);
            body.LinearDamping = body.AngularDamping = what.StartsWith("rope", StringComparison.Ordinal) || what.StartsWith("heavier", StringComparison.Ordinal) ? 8 : 0;   // a swing dies away
            Action release;
            double want = 0.5 * 9.81 * 0.25 * 0.9;   // nine tenths of half a second's fall
            SceneBody Under(double z = 0.925, bool still = true)
            {
                var b = SceneBody.Box("under", new Vec3(0.4, 0.4, 0.05), 2, new Vec3(0, 0, z));
                b.IsStatic = still;
                return s.AddBody(b);
            }

            switch (what)
            {
                case "lock":
                    body.LockPosition = 4;
                    body.LockRotation = 7;
                    var slab = Under();
                    release = () =>
                    {
                        body.LockPosition = body.LockRotation = 0;
                        s.Bodies.Remove(slab);
                    };
                    break;
                case "joint off":
                case "joint gone":
                {
                    var j = s.AddJoint(JointKind.Fixed, body, null, new Vec3(0, 0, 1.05), Vec3.UnitZ);
                    release = what == "joint off" ? () => j.Enabled = false : () => s.Joints.Remove(j);
                    break;
                }

                case "rope gone":
                {
                    var rope = new SceneTether(null, new Vec3(0, 0, 2), body, new Vec3(0, 0, 0.05)) { Length = 0.95, Stiffness = 2e6, Damping = 2e3 };
                    s.Tethers.Add(rope);
                    release = () =>
                    {
                        s.Tethers.Remove(rope);
                        body.LinearDamping = 0;
                    };
                    break;
                }

                case "support gone":
                {
                    var u = Under();
                    release = () => s.Bodies.Remove(u);
                    break;
                }

                case "support moved":
                {
                    var u = Under();
                    release = () => u.Position = new Vec3(3, 0, 0.925);
                    break;
                }

                case "support let through":
                {
                    var u = Under();
                    release = () => u.Collides = false;
                    break;
                }

                case "support asleep gone":
                {
                    Under(0.9);
                    var mid = SceneBody.Box("mid", new Vec3(0.2, 0.2, 0.05), 1, new Vec3(0, 0, 0.95));
                    s.AddBody(mid);
                    body.Position = new Vec3(0, 0, 1.025);
                    want = 0.04;   // down on the slab
                    release = () => s.Bodies.Remove(mid);
                    break;
                }

                case "static freed":
                {
                    var u = Under();
                    release = () => u.IsStatic = false;
                    break;
                }

                case "ice":
                {
                    var tilt = Quat.FromAxisAngle(Vec3.UnitY, 10 * Math.PI / 180);
                    var u = Under();
                    u.Orientation = tilt;
                    body.Orientation = tilt;
                    body.Position = u.Position + tilt.Rotate(new Vec3(0, 0, 0.075));
                    body.Material = u.Material = "rubber";
                    want = 0.5 * 9.81 * Math.Sin(10 * Math.PI / 180) * 0.25 * Math.Sin(10 * Math.PI / 180) * 0.8;
                    release = () => body.Material = u.Material = "ice";
                    break;
                }

                case "belt started":
                {
                    var u = Under();
                    body.Material = u.Material = "rubber";
                    release = () => u.SurfaceVelocity = new Vec3(0.3, 0, 0);
                    break;
                }

                default:
                {
                    // a weight on a stiff spring: ten times the mass sinks it ten times as far
                    var rope = new SceneTether(null, new Vec3(0, 0, 2), body, new Vec3(0, 0, 0.05)) { Length = 0.95, Stiffness = 1000, Damping = 60 };
                    s.Tethers.Add(rope);
                    want = 0.05;
                    release = () => body.Mass *= 10;
                    break;
                }
            }

            for (int i = 0; i < 4000 && !s.IsSleeping(body); i++) s.Step(0.001);
            Assert.True(s.IsSleeping(body), "it never slept");
            double from = body.Position.Z;
            release();
            for (int i = 0; i < 500; i++) s.Step(0.001);
            if (what == "belt started")
            {
                _out.WriteLine($"UYAN {what}: {body.Position.X * 1000:0.0} mm along in half a second");
                Assert.True(body.Position.X > 0.1, "the belt runs and the box on it sleeps");
                return;
            }

            _out.WriteLine($"UYAN {what}: {(from - body.Position.Z) * 1000:0.0} mm down in half a second, at least {want * 1000:0.0}");
            Assert.True(from - body.Position.Z >= want, $"{what}: {(from - body.Position.Z) * 1000:0.0} mm down, at least {want * 1000:0.0}");
        }

        [Theory]
        [InlineData("pushed on top")]
        [InlineData("heavier on top")]
        [InlineData("top taken off")]
        public void ASleepingPileGivesWhatItsSpringGives(string what)
        {
            // three boxes on a plate on a spring, asleep: what changes on the top one is the spring's to carry too
            var s = new PhysicsScene { SleepEnabled = true, GroundEnabled = false };
            var plate = s.AddBody(SceneBody.Box("plate", new Vec3(0.3, 0.3, 0.02), 1, new Vec3(0, 0, 1)));
            var slide = s.AddJoint(JointKind.Slider, plate, null, new Vec3(0, 0, 1), Vec3.UnitZ);
            slide.SpringStiffness = 5000;
            slide.SpringDamping = 200;
            var pile = new SceneBody[3];
            for (int i = 0; i < 3; i++) pile[i] = s.AddBody(SceneBody.Box("box" + i, new Vec3(0.1, 0.1, 0.1), 2, new Vec3(0, 0, 1.06 + 0.1 * i)));
            for (int i = 0; i < 6000 && !(s.IsSleeping(plate) && s.IsSleeping(pile[0]) && s.IsSleeping(pile[2])); i++) s.Step(0.001);
            Assert.True(s.IsSleeping(plate) && s.IsSleeping(pile[2]), "it never slept");
            double from = plate.Position.Z;
            double want = what switch { "pushed on top" => 50.0 / 5000, "heavier on top" => 4 * 9.81 / 5000, _ => -2 * 9.81 / 5000 };
            if (what == "heavier on top") pile[2].Mass = 6;
            if (what == "top taken off") s.Bodies.Remove(pile[2]);
            for (int i = 0; i < 2000; i++)
            {
                if (what == "pushed on top") pile[2].AddForce(new Vec3(0, 0, -50));
                s.Step(0.001);
            }

            double sank = from - plate.Position.Z;
            _out.WriteLine($"UYAN pile {what}: the plate sank {sank * 1000:0.00} mm, the spring's {want * 1000:0.00}");
            Assert.Equal(want, sank, Math.Abs(want) * 0.03);
        }

        [Fact]
        public void AGearTakenOutLetsItsWeightDown()
        {
            // a drum with a weight, geared to a shaft whose bearing holds it: without the gear nothing does
            var s = new PhysicsScene { SleepEnabled = true, GroundEnabled = false };
            var arm = s.AddBody(SceneBody.Box("arm", new Vec3(0.2, 0.02, 0.02), 0.5, new Vec3(0.1, 0, 1)));
            var shaft = s.AddBody(SceneBody.Box("shaft", new Vec3(0.05, 0.05, 0.05), 0.5, new Vec3(0, 0, 1.5)));
            var a = s.AddJoint(JointKind.Hinge, arm, null, new Vec3(0, 0, 1), Vec3.UnitY);
            var b = s.AddJoint(JointKind.Hinge, shaft, null, new Vec3(0, 0, 1.5), Vec3.UnitY);
            b.Friction = 5;
            var gear = s.AddCoupling(a, b, 1);
            for (int i = 0; i < 4000 && !s.IsSleeping(arm); i++) s.Step(0.001);
            Assert.True(s.IsSleeping(arm), "it never slept");
            double from = arm.Position.Z;
            s.Couplings.Remove(gear);
            for (int i = 0; i < 100; i++) s.Step(0.001);
            _out.WriteLine($"UYAN gear gone: {(from - arm.Position.Z) * 1000:0.0} mm down in a tenth of a second, free {0.5 * 0.75 * 9.81 * 0.01 * 1000:0.0}");
            Assert.InRange(from - arm.Position.Z, 0.03, 0.04);
        }

        /// <summary>
        /// [yigin-alti] A part that carries far more than itself and grows a little as it sleeps: woken without what lies on it, it held a load
        /// thousands of times its own with nothing of the load's to move, and was thrown 0.6 mm into the one or the other.
        /// </summary>
        [Theory]
        [InlineData(100)]
        [InlineData(10000)]
        public void WhatCarriesAPileWakesWithIt(double ratio)
        {
            var scene = new PhysicsScene { AirDensity = 0, SleepEnabled = true };
            var light = SceneBody.Box("light", new Vec3(0.05, 0.05, 0.05), 1 / ratio, new Vec3(0, 0, 0.025), "pla");
            var heavy = SceneBody.Box("heavy", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(0, 0, 0.075), "pla");
            scene.AddBody(light);
            scene.AddBody(heavy);
            for (int i = 0; i < 2000 && !scene.IsSleeping(heavy); i++) scene.Step(1e-3);
            Assert.True(scene.IsSleeping(light) && scene.IsSleeping(heavy));

            light.Shape = light.Shape!.Grown(1 + 1e-5)!;
            scene.WakeAlone(light);
            double most = 0;
            for (int i = 0; i < 100; i++)
            {
                scene.Step(1e-3);
                most = Math.Max(most, Math.Max(Math.Abs(light.Position.Z - 0.025), Math.Abs(heavy.Position.Z - 0.075)));
            }

            Assert.InRange(most, 0, 5e-6);
        }
    }
}
