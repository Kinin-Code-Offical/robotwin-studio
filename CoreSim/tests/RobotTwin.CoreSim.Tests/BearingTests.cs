using System;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[bearing] Bearing friction grows with the load: a heavy wheel coasts down faster on a bushing than on a ball bearing.</summary>
    public class BearingTests
    {
        private readonly ITestOutputHelper _out;

        public BearingTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 10 kg flywheel on a vertical shaft, spun to 10 rad/s, after 2 s on a bearing of this friction per newton.</summary>
        private static double Coast(double perNewton, double mass = 10)
        {
            var scene = new PhysicsScene();
            var wheel = SceneBody.Cylinder("wheel", 0.1, 0.03, mass, new Vec3(0, 0, 0.5));
            scene.AddBody(wheel);
            var shaft = scene.AddJoint(JointKind.Hinge, wheel, null, new Vec3(0, 0, 0.5), Vec3.UnitZ, "shaft");
            shaft.LoadFriction = perNewton;
            wheel.AngularVelocity = new Vec3(0, 0, 10);
            for (int i = 0; i < 2000; i++) scene.Step(1e-3);
            return shaft.Speed;
        }

        [Fact]
        public void AFlywheelCoastsDownAtItsBearingsFrictionTimesItsWeight()
        {
            double inertia = 0.5 * 10 * 0.1 * 0.1;
            foreach (var (id, bore) in new[] { ("ball", 8.0), ("bronze", 8.0) })
            {
                var spec = Bearings.Find(id)!;
                double perNewton = spec.Mu * bore / 2000;
                double expected = 10 - perNewton * 10 * 9.81 / inertia * 2;   // T = μ·m·g·d/2, ω = ω0 − T/I·t
                double heavy = Coast(perNewton), light = Coast(perNewton, 2.5);
                _out.WriteLine($"{spec.Name}: 2 s sonra {heavy:0.0000} rad/s (kuram {expected:0.0000}); dörtte bir ağır tekerde {light:0.0000}");
                Assert.InRange(heavy, expected - 0.02 * (10 - expected) - 1e-4, expected + 0.02 * (10 - expected) + 1e-4);
                Assert.InRange(10 - light, (10 - heavy) * 0.97, (10 - heavy) * 1.03);   // a quarter of the load, a quarter of the inertia: the same slowing
            }

            Assert.True(Coast(Bearings.Find("bronze")!.Mu * 0.004) < Coast(Bearings.Find("ball")!.Mu * 0.004) - 1, "a bushing brakes far more than a ball bearing");
        }

        [Fact]
        public void ACarriageSlidesToAStopAtItsBearingsFriction()
        {
            foreach (var id in new[] { "linear-ball", "slide" })
            {
                var spec = Bearings.Find(id)!;
                var scene = new PhysicsScene();
                var cart = SceneBody.Box("cart", new Vec3(0.05, 0.05, 0.03), 2, new Vec3(0, 0, 0.5));
                scene.AddBody(cart);
                var rail = scene.AddJoint(JointKind.Slider, cart, null, new Vec3(0, 0, 0.5), Vec3.UnitX, "rail");
                rail.LoadFriction = spec.Mu;
                cart.Velocity = new Vec3(1, 0, 0);
                for (int i = 0; i < 500; i++) scene.Step(1e-3);
                double expected = 1 - spec.Mu * 9.81 * 0.5;   // decelerates at μ·g
                _out.WriteLine($"{spec.Name}: 0,5 s sonra {rail.Speed:0.0000} m/s (kuram {expected:0.0000}), sürtünme {rail.BearingFriction:0.000} N");
                Assert.InRange(rail.Speed, expected - 0.02 * (1 - expected) - 1e-4, expected + 0.02 * (1 - expected) + 1e-4);
            }
        }

        /// <summary>
        /// [mentese-surtunme-adim] A part on a hinge 15 mm off its centre of mass, spun to 50 rad/s about a still mount,
        /// braked by the hinge's friction T (no gravity, no air): it slows at T / I about the hinge and stops at
        /// ω0²·I / (2T), at any substep, light or heavy, and stays there. At 0.1 ms a 2 g horn on 0.068 N·m stopped at 0.6°
        /// and then went on, its velocity reading nought, to −17° in 20 ms.
        /// </summary>
        [Fact]
        public void AHingesFrictionSlowsAPartTheSameWayAtAnySubstep()
        {
            foreach (var mass in new[] { 0.002, 0.2 })
            foreach (var (friction, label) in new[] { (34.0, "durur"), (0.5, "yavaşlar") })
            foreach (var dt in new[] { 1e-3, 5e-4, 1e-4 })
            {
                var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero };
                var mount = s.AddBody(SceneBody.Box("base", new Vec3(0.05, 0.05, 0.05), 1.0, new Vec3(0, 0, 0.5)));
                mount.IsStatic = true;
                var part = s.AddBody(SceneBody.Box("horn", new Vec3(0.03, 0.005, 0.003), mass, new Vec3(0.04, 0, 0.5)));
                var j = s.AddJoint(JointKind.Hinge, mount, part, new Vec3(0.025, 0, 0.5), Vec3.UnitZ, "hinge");
                j.Friction = friction * mass;   // the same slowing for both parts
                part.AngularVelocity = new Vec3(0, 0, 50);
                part.Velocity = new Vec3(0, 50 * 0.015, 0);
                double inertia = mass * (0.03 * 0.03 + 0.005 * 0.005) / 12 + mass * 0.015 * 0.015;
                double slowing = j.Friction / inertia, stop = 50 / slowing;
                double turned = 0, slowest = double.MaxValue, at10 = double.NaN;
                int n = (int)Math.Round(0.02 / dt);
                for (int i = 0; i < n; i++)
                {
                    var q0 = part.Orientation;
                    s.Step(dt);
                    var dq = part.Orientation * q0.Conjugate;
                    turned += 2 * Math.Atan2(dq.Z, dq.W);
                    slowest = Math.Min(slowest, part.AngularVelocity.Z);
                    if (i == (int)Math.Round(0.01 / dt) - 1) at10 = part.AngularVelocity.Z;
                }

                double law = stop <= 0.02 ? 50 * 50 / (2 * slowing) : 50 * 0.02 - 0.5 * slowing * 0.02 * 0.02;
                double speed10 = Math.Max(0, 50 - slowing * 0.01);
                _out.WriteLine($"{mass * 1000:0} g, {label}, {dt * 1000} ms: {turned * 180 / Math.PI:0.000}° (yasa {law * 180 / Math.PI:0.000}°), 10 ms'de {at10:0.000} rad/s (yasa {speed10:0.000}), en yavaş {slowest:0.0000}");
                Assert.True(slowest > -1e-3, "the friction never turns it back");
                Assert.InRange(turned, law * 0.97 - 50 * dt, law * 1.03 + 50 * dt);
                Assert.InRange(at10, speed10 - 0.01 * 50 - 1e-3, speed10 + 0.01 * 50 + 1e-3);
            }
        }
    }
}
