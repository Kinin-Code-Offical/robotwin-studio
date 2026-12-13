using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[hertz-leke] [adim-temas] A ball's contact patch from its load, its radius and the two materials; and a contact's force over a whole step.</summary>
    public class HertzPatchTests
    {
        private readonly ITestOutputHelper _out;

        public HertzPatchTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A ball spinning on the spot is braked by M = (3π/16)·μ·N·a with a = ∛(3·N·R/4E*): its spin falls at M/I, I = ⅖mR².
        /// A patch of 6 % of the radius for every ball braked a steel one several times too hard.
        /// </summary>
        [Theory]
        [InlineData("steel", 0.0227)]
        [InlineData("steel", 0.05)]
        [InlineData("rubber", 0.025)]
        [InlineData("wood", 0.03)]
        public void ASpinningBallSlowsAsHertzsPatchBrakesIt(string material, double radius)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            var table = s.AddBody(SceneBody.Box("table", new Vec3(1, 1, 0.05), 10, new Vec3(0, 0, 0.5), material));
            table.IsStatic = true;
            double mass = 0.3;
            var ball = s.AddBody(SceneBody.Sphere("ball", radius, mass, new Vec3(0, 0, 0.525 + radius), material));
            ball.DragArea = Vec3.Zero;
            for (int i = 0; i < 300; i++) s.Step(1e-3);   // settled
            ball.AngularVelocity = new Vec3(0, 0, 60);
            double w0 = ball.AngularVelocity.Z;
            const int steps = 400;
            for (int i = 0; i < steps; i++) s.Step(1e-3);
            var m = StructuralMaterial.For(ball.Material);
            double es = m.E / (2 * (1 - m.Nu * m.Nu)), load = mass * 9.81, patch = Math.Cbrt(0.75 * load * radius / es);
            double mu = s.PairOf(ball.MaterialIndex, table.MaterialIndex).StaticFriction;
            double expected = 3 * Math.PI / 16 * mu * load * patch / (0.4 * mass * radius * radius);
            double braked = (w0 - ball.AngularVelocity.Z) / (steps * 1e-3);
            _out.WriteLine($"{material}, {radius * 1000} mm: patch {patch * 1000:F3} mm ({patch / radius:P1} of the radius), braked {braked:F3} rad/s2, Hertz {expected:F3}");
            Assert.InRange(braked / expected, 0.97, 1.03);
        }

        /// <summary>
        /// A steel bar dropped 5 cm flat on a table: in every step, its contacts' forces over the step and its weight are its mass
        /// times its change of speed over the step, the knock's too. The last substep's forces miss a knock that ended before it.
        /// </summary>
        [Fact]
        public void AContactsForceOverTheStepIsWhatChangedTheSpeed()
        {
            var s = new PhysicsScene { AirDensity = 0, KeepStepContacts = true };
            var table = s.AddBody(SceneBody.Box("table", new Vec3(1, 1, 0.05), 10, new Vec3(0, 0, 0.5), "steel"));
            table.IsStatic = true;
            var bar = s.AddBody(SceneBody.Box("bar", new Vec3(0.1, 0.02, 0.02), 0.314, new Vec3(0, 0, 0.585), "steel"));
            bar.DragArea = Vec3.Zero;
            double worst = 0, worstLast = 0, hardest = 0;
            var list = new List<ContactSample>();
            for (int i = 0; i < 600; i++)
            {
                var v = bar.Velocity;
                s.Step(1e-3);
                double needed = bar.Mass * ((bar.Velocity.Z - v.Z) / 1e-3 + 9.81);
                list.Clear();
                s.CopyStepContacts(list);
                double step = list.Sum(c => c.ForceOnA.Z * (c.A == bar ? 1 : -1));
                list.Clear();
                s.CopyContacts(list);
                double last = list.Sum(c => c.ForceOnA.Z * (c.A == bar ? 1 : -1));
                worst = Math.Max(worst, Math.Abs(step - needed));
                worstLast = Math.Max(worstLast, Math.Abs(last - needed));
                hardest = Math.Max(hardest, needed);
            }

            _out.WriteLine($"the knock's {hardest:F1} N: over the step within {worst:E1} N, the last substep's off by {worstLast:F1} N");
            Assert.True(hardest > 100, "it was struck");
            Assert.True(worst < 1e-6 * hardest, $"{worst:E2} N");
        }
    }
}
