using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fis-moment] A wire turns the part its plug sits in as well as pulling it, and a part lighter than its wires gives as they
    /// push it. A plug holds the wire by two points, the pin and the end of its housing nine millimetres on; the push of both was
    /// given to the part at the pin alone, so the part was never turned by it and a turning part drew energy from its wires.
    /// </summary>
    public class PlugMomentTests
    {
        private readonly ITestOutputHelper _out;

        public PlugMomentTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// Nothing else about: what the part and its wire have at the start is all there is. The energy went up 5.5 times with a
        /// 40 g part and 13 times with one of 4 g, whatever the step.
        /// </summary>
        [Theory]
        [InlineData(0.4, 0.35)]
        [InlineData(4, 0.35)]
        [InlineData(40, 0.3)]
        public void APartSpinningWithALooseWireGainsNothing(double grams, double within)
        {
            const double dt = 1e-3, Spin = 20;
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
            double mass = grams * 1e-3, inertia = mass * 7.5e-6;
            var part = scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.005, 0.005, 0.008)), Position = new Vec3(0, 0, 0.5) });
            part.Mass = mass;
            part.Inertia = new Vec3(inertia, inertia, inertia);
            var wire = new CableRope("w", new RopeEnd { Body = part, Local = new Vec3(0, 0, 0.004) }, new RopeEnd { Local = new Vec3(0, 0, 0.584), Exit = new Vec3(0, 0, -1) }, 0.08, 24);
            wire.Detach(wire.B);
            wire.Damping = 60;
            for (int i = 0; i < 3000; i++) wire.Step(scene, dt, false);   // straight and still
            wire.Damping = 0;
            part.AngularVelocity = new Vec3(Spin, 0, 0);

            double grain = wire.LinearDensity * wire.SegmentLength, turning0 = Spin * inertia, energy0 = 0.5 * turning0 * Spin;
            double most = 0, last = 0;
            for (int i = 0; i < 500; i++)
            {
                var before = wire.Points.ToArray();
                scene.Step(dt);
                wire.Step(scene, dt, true);
                var turning = part.Position.Cross(part.Velocity) * mass + part.AngularVelocity * inertia;
                double energy = 0.5 * mass * part.Velocity.LengthSquared + 0.5 * inertia * part.AngularVelocity.LengthSquared;
                for (int k = 2; k < before.Length; k++)
                {
                    var v = (wire.Points[k] - before[k]) / dt;
                    turning += wire.Points[k].Cross(v) * grain;
                    energy += 0.5 * grain * v.LengthSquared;
                }

                if (i >= 10) most = Math.Max(most, energy / energy0);   // (a push the wire has had, its part pays for a step later)
                last = turning.X / turning0;
            }

            _out.WriteLine($"{grams} g: energy at most {most:F2} of the start's, angular momentum after 0.5 s {last:F2}");
            Assert.True(most < 1.1, $"energy {most:F2} times the start's");
            Assert.InRange(last, 1 - within, 1 + within);
        }

        /// <summary>
        /// A small part lying among its three wires: they may tip it over and push it about, and it comes to rest. One of 0.4 g
        /// shook itself off the table in the ready world of lights and went up seventeen metres. At rest it still trembles in
        /// step with the solving, half of what gravity gives it in a step (0.05 g: 5.0 to 5.1 mm/s over 96 starts), in one place.
        /// </summary>
        [Theory]
        [InlineData(0.005)]
        [InlineData(0.05)]
        [InlineData(0.4)]
        [InlineData(2)]
        [InlineData(10)]
        public void ALightPartOnThreeWiresComesToRest(double grams)
        {
            const double dt = 1e-3;
            var scene = new PhysicsScene();
            double mass = grams * 1e-3;
            var part = scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.005, 0.005, 0.008)), Position = new Vec3(0, 0, 0.0041), Material = "abs" });
            part.Mass = mass;
            part.Inertia = new Vec3(7.4e-6, 7.4e-6, 4.2e-6) * mass;
            var wires = Enumerable.Range(0, 3).Select(i =>
            {
                double angle = 0.4 + i * 1.1;
                var far = new Vec3(0.09 * Math.Cos(angle), 0.09 * Math.Sin(angle), 0.01);
                return new CableRope("w" + i, new RopeEnd { Body = part, Local = new Vec3((i - 1) * 0.0015, 0, 0.004) }, new RopeEnd { Local = far }, CableRope.DefaultLength(0.09), 24);
            }).ToArray();
            foreach (var w in wires) w.AttachTether(scene);
            foreach (var w in wires) w.Relax(scene, 300);
            double highest = 0, fastest = 0, wanders = 0;
            var from = Vec3.Zero;
            for (int i = 0; i < 3000; i++)
            {
                foreach (var w in wires) w.Step(scene, dt, true);
                scene.Step(dt);
                highest = Math.Max(highest, part.Position.Z);
                if (i == 2500) from = part.Position;
                if (i < 2500) continue;
                fastest = Math.Max(fastest, part.Velocity.Length);
                wanders = Math.Max(wanders, (part.Position - from).Length);
            }

            _out.WriteLine($"{grams} g: at most {highest * 1e3:F1} mm up, {fastest * 1e3:F2} mm/s and {wanders * 1e6:F1} µm about in the last half second, at {part.Position}");
            Assert.InRange(highest, 0, 0.04);
            Assert.InRange(wanders, 0, 2e-4);
            Assert.InRange(fastest, 0, 9.81 * dt);
        }
    }
}
