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
        /// 40 g part and 13 times with one of 4 g, whatever the step. Its turning is told about where the part starts: half a
        /// metre off, the one step the part pays later for what its wire has had weighed as much as all of it.
        /// </summary>
        [Theory]
        [InlineData(0.1)]
        [InlineData(0.4)]
        [InlineData(4)]
        [InlineData(40)]
        public void APartSpinningWithALooseWireGainsNothing(double grams)
        {
            const double dt = 1e-3, Spin = 20;
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
            double mass = grams * 1e-3, inertia = mass * 7.5e-6;
            var part = scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.005, 0.005, 0.008)), Position = Vec3.Zero });
            part.Mass = mass;
            part.Inertia = new Vec3(inertia, inertia, inertia);
            var wire = new CableRope("w", new RopeEnd { Body = part, Local = new Vec3(0, 0, 0.004) }, new RopeEnd { Local = new Vec3(0, 0, 0.084), Exit = new Vec3(0, 0, -1) }, 0.08, 24);
            wire.AttachTether(scene);
            wire.Detach(wire.B);
            wire.Damping = 60;
            for (int i = 0; i < 3000; i++) wire.Step(scene, dt, false);   // straight and still
            wire.Damping = 0;
            part.AngularVelocity = new Vec3(Spin, 0, 0);
            (mass, inertia) = (part.Mass, part.Inertia.X);   // [tel-ucu] with the wire's end in it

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
            Assert.InRange(last, 0.92, 1.05);   // (from 40 g up the wire takes some with it as it whips round, with or without its end weighed)
        }

        /// <summary>
        /// A small part lying among its three wires: they may tip it over and push it about, and it comes to rest. One of 0.4 g
        /// shook itself off the table in the ready world of lights and went up seventeen metres.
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

        /// <summary>
        /// [tel-ucu] A part far lighter than the wires it hangs on (a chip resistor of 5 mg, an LED of 0.1 g) stays with them however many they are and however it starts. What a wire has in its
        /// plug (41 mg here) was weighed nowhere: of 480 starts 60 flew off, some past all numbers.
        /// </summary>
        [Fact]
        public void APartLighterThanItsPlugsStaysWithItsWires()
        {
            const double dt = 1e-3;
            var bad = new List<string>();
            foreach (int n in new[] { 1, 2, 3, 4, 6 })
                foreach (double grams in new[] { 0.005, 0.02, 0.1 })
                    for (int start = 0; start < 3; start++)
                    {
                        var rnd = new Random(1000 * n + start);
                        double R() => rnd.NextDouble() * 2 - 1;
                        var scene = new PhysicsScene();
                        var part = scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.005, 0.005, 0.008)), Position = new Vec3(R() * 1e-3, R() * 1e-3, 0.0041), Material = "abs" });
                        part.Mass = grams * 1e-3;
                        part.Inertia = new Vec3(7.4e-6, 7.4e-6, 4.2e-6) * part.Mass;
                        var wires = Enumerable.Range(0, n).Select(i =>
                        {
                            double angle = 0.4 + i * ((0.4 + start * 0.35) * Math.PI / Math.Max(1, n - 1)) + R() * 0.05;
                            var far = new Vec3(0.09 * Math.Cos(angle), 0.09 * Math.Sin(angle), 0.01);
                            return new CableRope("w" + i, new RopeEnd { Body = part, Local = new Vec3((i - (n - 1) / 2.0) * 0.0012, 0, 0.004) }, new RopeEnd { Local = far }, CableRope.DefaultLength(0.09), 24);
                        }).ToArray();
                        foreach (var w in wires) w.AttachTether(scene);
                        foreach (var w in wires) w.Relax(scene, 300);
                        double highest = 0, fastest = 0;
                        for (int i = 0; i < 3000; i++)
                        {
                            foreach (var w in wires) w.Step(scene, dt, true);
                            scene.Step(dt);
                            highest = Math.Max(highest, part.Position.Length);
                            if (i >= 2500) fastest = Math.Max(fastest, part.Velocity.Length);
                        }

                        string all = $"{n} wires, {grams} g, start {start}: {highest * 1e3:F1} mm from where it stood at most, {fastest * 1e3:F2} mm/s in the end";
                        _out.WriteLine(all);
                        if (!(highest < 0.03 && fastest < 0.1)) bad.Add(all);
                    }

            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        /// <summary>[tel-ucu] A wire is weighed whole: what is free of it hangs on itself, what is in its plugs is on the parts they are in, until the plug comes out.</summary>
        [Fact]
        public void AWiresEndsWeighOnThePartsTheyArePluggedInto()
        {
            var scene = new PhysicsScene();
            SceneBody Box(double x)
            {
                var b = scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.005, 0.005, 0.008)), Position = new Vec3(x, 0, 0.0041), Material = "abs" });
                b.Mass = 1e-3;
                b.Inertia = new Vec3(7.4e-9, 7.4e-9, 4.2e-9);
                return b;
            }

            var (a, c) = (Box(0), Box(0.09));
            var own = a.Inertia;
            double length = CableRope.DefaultLength(0.09);
            var wire = new CableRope("w", new RopeEnd { Body = a, Local = new Vec3(0, 0, 0.004) }, new RopeEnd { Body = c, Local = new Vec3(0, 0, 0.004) }, length, 24);
            wire.AttachTether(scene);
            wire.AttachTether(scene);   // (asked twice: weighed once)
            double whole = wire.LinearDensity * wire.SegmentLength * wire.Segments;
            Assert.Equal(whole, wire.FreeMass() + (a.Mass - 1e-3) + (c.Mass - 1e-3), 12);
            Assert.Equal(1e-3, a.OwnMass, 12);
            Assert.True(a.Inertia.X > own.X && a.Inertia.Y > own.Y);

            wire.Detach(wire.A);
            Assert.Equal(1e-3, a.Mass, 15);
            Assert.InRange(a.Inertia.X / own.X, 1 - 1e-9, 1 + 1e-9);
            Assert.True(c.Mass > 1e-3);
            wire.DetachTether(scene);
            Assert.Equal(1e-3, c.Mass, 15);
        }
    }
}
