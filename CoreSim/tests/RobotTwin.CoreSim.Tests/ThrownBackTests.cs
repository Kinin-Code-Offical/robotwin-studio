using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [esneme-sekme] What strikes a part that bends is thrown back by the part's own spring: a light ball leaves much of its speed ringing in a thin strip, one
    /// several times the strip's weight gets nearly all of it back, whatever the two materials' own bounce; on a thick block the materials' bounce is all.
    /// </summary>
    public class ThrownBackTests
    {
        private readonly ITestOutputHelper _out;

        public ThrownBackTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.3, B = 0.04, H = 0.003;

        /// <summary>A mass on the middle of a bar on two pins, by the bar's own modes (Euler and Bernoulli) and the contact's spring: how much of its speed it leaves with, and how long it pressed.</summary>
        private static (double Back, double Lasts) ByModes(StructuralMaterial m, double mass, double spring, int modes = 30)
        {
            double area = B * H, bend = m.E * B * H * H * H / 12, own = m.Density * area * L / 2;
            double[] w = new double[modes], q = new double[modes], v = new double[modes];
            for (int i = 0; i < modes; i++) w[i] = Math.Pow((2 * i + 1) * Math.PI / L, 2) * Math.Sqrt(bend / (m.Density * area));
            double x = 0, speed = 1, dt = Math.Min(0.02 * Math.PI * Math.Sqrt(Math.Min(mass, own) / spring), 0.05 / w[modes - 1]), last = 0, period = 2 * Math.PI / w[0];
            for (double t = 0; t < 8 * period; t += dt)
            {
                double middle = 0;
                for (int i = 0; i < modes; i++) middle += (i % 2 == 0 ? 1 : -1) * q[i];
                double push = spring * Math.Max(0, x - middle);
                if (push > 0) last = t;
                for (int i = 0; i < modes; i++)
                {
                    v[i] += ((i % 2 == 0 ? 1 : -1) * push / own - w[i] * w[i] * q[i]) * dt;
                    q[i] += v[i] * dt;
                }

                speed -= push / mass * dt;
                x += speed * dt;
                if (t > last + 0.5 * period && last > 0) break;
            }

            return (-speed, last);
        }

        [Theory]
        [InlineData(0.033)]
        [InlineData(0.13)]
        [InlineData(0.5)]
        [InlineData(1.5)]
        public void AStruckBarThrowsBackAsItsModesSay(double mass)
        {
            // a light bar chatters against what strikes it, and which touch is the last one hangs on the contact's spring: the mean of twelve
            var m = StructuralMaterial.For("ALÜMİNYUM");
            double back = 0, expected = 0;
            const int springs = 12;
            for (int i = 0; i < springs; i++)
            {
                double spring = 8e6 * Math.Pow(5, i / (springs - 1.0));
                var (theirs, lasts) = ByModes(m, mass, spring);
                var mesh = WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(L + 2e-3, B, H)))!;
                double weight = m.Density * (L + 2e-3) * B * H, shortest = Math.PI * Math.Sqrt(mass * weight / (mass + weight) / spring);
                var rough = SectionChain.Of(mesh, Vec3.UnitX, weight, m.Density, SectionChain.Fewest)!;
                var chain = SectionChain.Of(mesh, Vec3.UnitX, weight, m.Density, mass < weight ? rough.For(shortest, m.E, m.Density) : rough.For(shortest, m.E, m.Density) / 2, new[] { Vec3.Zero })!;
                var part = new StruckPart(chain, m.E, m.Nu, new PartingStrength(1e30, 1, m.E, double.NaN), new List<StruckPart.Other> { new StruckPart.Other(mass, new Vec3(0, 0, 0.02), Mat3.Identity * (mass * 1e-4)) });
                foreach (double end in new[] { -L / 2, L / 2 })
                    foreach (var way in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }) part.Tie(StruckPart.Part, StruckPart.Ground, new Vec3(end, 0, 0), way);
                part.Touch(0, StruckPart.Part, new Vec3(0, 0, H / 2), Vec3.UnitZ, Vec3.UnitZ, spring, 0, 1);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var after = part.Bounce(shortest, mass < weight ? 40 : 20);
                Assert.NotNull(after);
                double ours = after!.Others[0].Moves.Z - 1;
                _out.WriteLine($"{mass * 1000:F0} g on {weight * 1000:F0} g, {spring:E1} N/m: goes back at {ours:F3}, by the bar's modes {theirs:F3}; pressed {after.Lasts * 1000:F1} ms of {lasts * 1000:F1}; {after.Steps} steps of {chain.Sections.Length} sections in {watch.Elapsed.TotalMilliseconds:F0} ms");
                (back, expected) = (back + ours / springs, expected + theirs / springs);
            }

            _out.WriteLine($"{mass * 1000:F0} g: {back:F3} of {expected:F3}");
            Assert.InRange(back, expected - 0.08, expected + 0.08);
        }

        /// <summary>
        /// [sekme-adimi] A heavy ball rides a clamped strip for a hundred touches, each begun and ended somewhere within a step. The steps the engine takes
        /// give what eight times as many do, wherever the touches fall (the contact's spring a millionth apart), and never more than came.
        /// </summary>
        [Fact]
        public void AHeavyBallLeavesAlikeWhereverInAStepItsTouchesFall()
        {
            const double l = 0.15, b = 0.02, h = 0.003, mass = 0.111, spring = 1e6;
            var m = StructuralMaterial.For("PLA");
            double weight = m.Density * l * b * h, shortest = Math.PI * Math.Sqrt(mass * weight / (mass + weight) / spring);
            var mesh = WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(l, b, h)))!;
            var rough = SectionChain.Of(mesh, Vec3.UnitX, weight, m.Density, SectionChain.Fewest)!;
            var struck = new Vec3(0.06, 0, h / 2);
            var chain = SectionChain.Of(mesh, Vec3.UnitX, weight, m.Density, Math.Max(12, rough.For(shortest, m.E, m.Density) / 2), new[] { struck })!;
            double[] Leaves(int steps) => Enumerable.Range(0, 8).Select(k =>
            {
                var part = new StruckPart(chain, m.E, m.Nu, new PartingStrength(1e30, 1, m.E, double.NaN), new List<StruckPart.Other> { new StruckPart.Other(mass, struck + new Vec3(0, 0, 0.015), Mat3.Identity * (0.4 * mass * 0.015 * 0.015)) });
                foreach (var way in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
                {
                    part.Tie(StruckPart.Part, StruckPart.Ground, new Vec3(-l / 2, 0, 0), way);
                    part.Hold(StruckPart.Part, StruckPart.Ground, new Vec3(-l / 2, 0, 0), way);
                }

                part.Touch(0, StruckPart.Part, struck, Vec3.UnitZ, Vec3.UnitZ, spring * (1 + k * 1e-6), 0, 1);
                return part.Bounce(shortest, steps)!.Others[0].Moves.Z - 1;
            }).ToArray();

            var ours = Leaves(20);
            var fine = Leaves(160);
            _out.WriteLine($"goes back at {string.Join(" ", ours.Select(x => x.ToString("F4")))} of its speed; in eight times the steps {string.Join(" ", fine.Select(x => x.ToString("F4")))}");
            Assert.All(ours, x => Assert.InRange(x, fine.Average() - 0.02, Math.Min(1, fine.Average() + 0.02)));
        }

        /// <summary>[sira-vurus] A contact names the ball first or the strip: a hammer's long press on a clamped strip is watched to its end, bends it as much and is thrown back alike.</summary>
        [Theory]
        [InlineData(0.01)]
        [InlineData(0.1)]
        [InlineData(1.0)]
        public void WhichOfTheTwoAContactNamesFirstChangesNothing(double mass)
        {
            const double l = 0.15, b = 0.02, h = 0.003, spring = 1e6, speed = 0.5;
            var m = StructuralMaterial.For("PLA");
            double weight = m.Density * l * b * h, shortest = Math.PI * Math.Sqrt(mass * weight / (mass + weight) / spring);
            var struck = new Vec3(0.06, 0, h / 2);
            var chain = SectionChain.Of(WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(l, b, h)))!, Vec3.UnitX, weight, m.Density, 24, new[] { struck })!;
            StruckPart Of(bool ballFirst)
            {
                var part = new StruckPart(chain, m.E, m.Nu, new PartingStrength(m.Ultimate, 1e-4, m.E, double.NaN), new List<StruckPart.Other> { new StruckPart.Other(mass, struck + new Vec3(0, 0, 0.015), Mat3.Identity * (0.4 * mass * 0.015 * 0.015)) });
                foreach (var way in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
                {
                    if (ballFirst) part.Tie(StruckPart.Ground, StruckPart.Part, new Vec3(-l / 2, 0, 0), way);
                    else part.Tie(StruckPart.Part, StruckPart.Ground, new Vec3(-l / 2, 0, 0), way);
                    part.Hold(StruckPart.Part, StruckPart.Ground, new Vec3(-l / 2, 0, 0), way);
                }

                if (ballFirst) part.Touch(0, StruckPart.Part, struck, Vec3.UnitZ, Vec3.UnitZ, spring, 0, speed);
                else part.Touch(StruckPart.Part, 0, struck, -Vec3.UnitZ, -Vec3.UnitZ, spring, 0, speed);
                return part;
            }

            double[] Told(bool ballFirst)
            {
                var most = Of(ballFirst).Run(shortest, true)!.Value;
                var after = Of(ballFirst).Bounce(shortest, 20);
                return new[] { most.Load.Used, after == null ? double.NaN : after.Others[0].Moves.Z / speed };
            }

            double[] one = Told(true), two = Told(false);
            double root = speed * Math.Sqrt(mass * 3 * m.E * (b * h * h * h / 12) / Math.Pow(l / 2 + struck.X, 3)) * (l / 2 + struck.X) * 6 / (b * h * h) / m.Ultimate;
            _out.WriteLine($"{mass * 1000:0} g: the root at {one[0]:F4} of its strength and {two[0]:F4} (the ball's energy in the strip's spring {root:F4}), given {one[1]:F4} and {two[1]:F4} of its speed");
            for (int i = 0; i < 2; i++) Assert.InRange(one[i] / two[i], 0.98, 1.02);
            if (mass > 0.05) Assert.InRange(two[0] / root, 0.95, 1.2);   // (its own ringing on top)
        }

        /// <summary>
        /// A steel ball at 2 m/s on an aluminium strip, 300 × 40 × 3 mm: what it goes back with, against a separate solver of the strip's own (56 bending
        /// elements, 34 modes, Hertz's contact that gives back 0.72 on a rigid part as the engine's does here, the mean of 1.9, 2 and 2.1 m/s; on two stands Euler's modes of the 28 cm between them).
        /// </summary>
        [Theory]
        [InlineData("stands", 0.04, 1.692)]
        [InlineData("stands", 0.062, 1.908)]
        [InlineData("clamp", 0.04, 1.803)]
        [InlineData("clamp", 0.062, 1.944)]
        [InlineData("free", 0.02, 0.197)]
        [InlineData("free", 0.04, -1.077)]
        public void ABallLeavesAStripAsTheStripsSpringSays(string held, double size, double expected)
        {
            double back = Back(held, size, 0.003, out var p);
            _out.WriteLine($"{held}, {Math.PI / 6 * size * size * size * 7850 * 1000:F0} g: goes back at {back:F3} m/s, by the strip's modes {expected:F3}");
            if (held == "clamp" && size == 0.04) ValidationRecord.Row("mech.strip-spring", expected, back, "m/s", 3, 1);
            if (held == "stands" && size == 0.04) ValidationRecord.Row("mech.strip-stands", expected, back, "m/s", 3, 1);
            if (held == "free" && size == 0.04) ValidationRecord.Row("mech.strip-free", -expected, -back, "m/s", 3, 1);
            double off = held == "free" && size == 0.02 ? 0.2 : 0.1;   // (the light one chatters on the strip, in both solvers)
            Assert.InRange(back, expected - off, expected + off);

            // and its books close
            while (p.Scene.Time < 0.6) p.Advance(p.Step, null);
            while (Math.Abs(p.Scene.Time / WorldPhysics.ThermalStep - Math.Round(p.Scene.Time / WorldPhysics.ThermalStep)) > 0.01) p.Advance(p.Step, null);
            var books = p.EnergyBalance().First(x => x.Account == EnergyAccount.Mechanical);
            var momentum = p.MomentumBalance();
            _out.WriteLine($"{books.Unaccounted * 1000:F2} mJ of {books.Out * 1000:F0} unbooked; momentum {momentum.UnaccountedLinear.Length:E1} N·s, angular {momentum.UnaccountedAngular.Length:E1} N·m·s");
            Assert.InRange(Math.Abs(books.Unaccounted), 0, 0.01);   // (half a step's fall of a ball still aloft, 7 mJ for the heavy one, is booked as it lands)
            Assert.InRange(momentum.UnaccountedLinear.Length, 0, 1e-8);
            Assert.InRange(momentum.UnaccountedAngular.Length, 0, 1e-4);
        }

        /// <summary>A thick bar gives back what its material does, as before: it has sprung straight long before the ball is gone.</summary>
        [Fact]
        public void AThickBarGivesBackItsMaterialsShare() => Assert.InRange(Back("stands", 0.04, 0.04, out _), 0.5, 1.25);

        /// <summary>Off with the breaking or on, at any step the world is asked for, the ball leaves alike.</summary>
        [Fact]
        public void TheBounceHangsOnNeitherTheStepNorTheBreaking()
        {
            double one = Back("clamp", 0.04, 0.003, out _), fine = Back("clamp", 0.04, 0.003, out _, 2.5e-4), breaking = Back("clamp", 0.04, 0.003, out _, 1e-3, true);
            _out.WriteLine($"{one:F4}, {fine:F4} at a quarter of the step, {breaking:F4} where parts may break");
            Assert.InRange(fine - one, -0.02, 0.02);
            Assert.InRange(breaking - one, -0.02, 0.02);
        }

        private static double Back(string held, double size, double thick, out WorldPhysics p, double step = 1e-3, bool breaks = false)
        {
            const double z = 0.3;
            var w = new WorldDocument();
            w.Environment.Gravity = held == "free" ? 0 : 9.81;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = breaks;
            w.Sdk.Aero.Drag = false;
            if (held == "stands")
                foreach (double x in new[] { -0.14, 0.14 }) w.AddBody("box", 0.02, 0.06, z, new WorldPose { X = x }, "ÇELİK").IsStatic = true;
            var strip = w.AddBody("box", 0.3, 0.04, thick, new WorldPose { Z = z }, "ALÜMİNYUM");
            if (held == "clamp")
            {
                var block = w.AddBody("box", 0.05, 0.06, z + 0.05, new WorldPose { X = -0.175 }, "ÇELİK");
                block.IsStatic = true;
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = strip.Id, ObjectB = block.Id, AnchorX = -0.15, AnchorZ = z + thick / 2 });
            }

            var ball = w.AddBody("sphere", size, size, size, new WorldPose { X = held == "clamp" ? 0.13 : 0, Z = z + thick + 0.004 }, "ÇELİK");
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = ball.Id, Kind = TimedLoadKind.Velocity, Z = -2, Start = 0 } };
            p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            SceneBody it = p.Scene.Bodies.First(b => b.Tag == ball), bar = p.Scene.Bodies.First(b => b.Tag == strip);
            while (p.Scene.Time < 0.03)
            {
                p.Advance(step, null);
                if (it.Velocity.Z - bar.Velocity.Z > 0) return it.Velocity.Z;
            }

            return double.NaN;
        }
    }
}
