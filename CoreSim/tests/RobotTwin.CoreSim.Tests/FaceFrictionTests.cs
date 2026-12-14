using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuz-surtunme] A face turning on a face is braked by its friction over the whole of it, M = μ·N·r̄ with r̄ its mean distance
    /// from its middle, not by its corners'; a straight slide and the two bodies' momenta are as they were.
    /// </summary>
    public class FaceFrictionTests
    {
        private readonly ITestOutputHelper _out;

        public FaceFrictionTests(ITestOutputHelper output) => _out = output;

        private static PhysicsScene Table(out SceneBody table, double mu)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            table = s.AddBody(SceneBody.Box("table", new Vec3(2, 2, 0.1), 10, new Vec3(0, 0, 0.05), "wood"));
            table.IsStatic = true;
            s.SetPair("steel", "wood", new ContactProperties(mu, mu, 0, 0, 1e7));
            return s;
        }

        private static SceneBody Make(string shape, double x, double y, double z)
        {
            if (shape == "cylinder") return SceneBody.Cylinder("part", x, z, 1, new Vec3(0, 0, 0.1 + z / 2), "steel");
            var b = SceneBody.Box("part", new Vec3(x, y, z), 1, new Vec3(0, 0, 0.1 + z / 2), "steel");
            if (shape == "hull")
                b.Shape = CollisionShape.ConvexHull(Enumerable.Range(0, 8).Select(k => new Vec3(((k & 1) - 0.5) * x, ((k >> 1 & 1) - 0.5) * y, ((k >> 2) - 0.5) * z)).ToArray());
            return b;
        }

        /// <summary>The mean distance of a rectangle (2a × 2b) from its middle.</summary>
        private static double Mean(double a, double b)
        {
            double d = Math.Sqrt(a * a + b * b);
            return d / 3 + (a * a / b * Math.Log((b + d) / a) + b * b / a * Math.Log((a + d) / b)) / 6;
        }

        [Theory]
        [InlineData("box", 0.06, 0.06, 0.03)]
        [InlineData("box", 0.10, 0.02, 0.03)]
        [InlineData("box", 0.10, 0.10, 0.03)]
        [InlineData("hull", 0.10, 0.06, 0.03)]
        [InlineData("cylinder", 0.03, 0, 0.03)]
        public void ASpinningBlockIsBrakedOverItsWholeFace(string shape, double x, double y, double z)
        {
            var (angle, expected) = Spin(shape, x, y, z);
            _out.WriteLine($"{shape} {x * 1000:F0} x {y * 1000:F0} mm: stops after {angle * 180 / Math.PI:F2} degrees, an even pressure {expected * 180 / Math.PI:F2}");
            Assert.InRange(angle / expected, 0.97, 1.03);
        }

        [Fact]
        public void TheValidationPagesSpinningBlocks()
        {
            var all = new[] { Spin("box", 0.06, 0.06, 0.03), Spin("box", 0.10, 0.02, 0.03), Spin("cylinder", 0.03, 0, 0.03) };
            ValidationRecord.Cells("mech.face-spin", ValidationRecord.Nums("0.00", "°", " / ", all.Select(a => a.Expected * 180 / Math.PI).ToArray()),
                ValidationRecord.Nums("0.00", "°", " / ", all.Select(a => a.Angle * 180 / Math.PI).ToArray()), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.All(all, a => Assert.InRange(a.Angle / a.Expected, 0.97, 1.03));
        }

        private static (double Angle, double Expected) Spin(string shape, double x, double y, double z)
        {
            const double mu = 0.4975, spin = 10;
            var s = Table(out _, mu);
            var b = s.AddBody(Make(shape, x, y, z));
            b.DragArea = Vec3.Zero;
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            b.AngularVelocity = new Vec3(0, 0, spin);
            double angle = 0;
            for (int i = 0; i < 2000 && b.AngularVelocity.Z > 1e-4; i++)
            {
                double before = b.AngularVelocity.Z;
                s.Step(1e-3);
                angle += 0.5 * (before + b.AngularVelocity.Z) * 1e-3;
            }

            double inertia = shape == "cylinder" ? x * x / 2 : (x * x + y * y) / 12, mean = shape == "cylinder" ? 2 * x / 3 : Mean(x / 2, y / 2);
            return (angle, spin * spin * inertia / (2 * mu * 9.81 * mean));
        }

        /// <summary>A straight slide goes as far as μ·g says and does not turn, with its load even or (a tall block) on its front edge.</summary>
        [Theory]
        [InlineData(0.03)]
        [InlineData(0.09)]
        public void AStraightSlideIsAsItWas(double height)
        {
            const double mu = 0.4;
            var s = Table(out _, mu);
            var b = s.AddBody(Make("box", 0.06, 0.04, height));
            b.DragArea = Vec3.Zero;
            b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, 0.3);
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            var from = b.Position;
            b.Velocity = new Vec3(0.8, 0, 0);
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            double far = (b.Position - from).X, expected = 0.8 * 0.8 / (2 * mu * 9.81), turned = 2 * Math.Acos(Math.Min(1, Math.Abs((b.Orientation * Quat.FromAxisAngle(Vec3.UnitZ, 0.3).Conjugate).W)));
            _out.WriteLine($"{height * 1000:F0} mm tall: {far * 1000:F2} mm, {expected * 1000:F2}; turned {turned * 180 / Math.PI:E1} degrees");
            Assert.InRange(far / expected, 0.99, 1.01);
            Assert.True(turned < 0.01);
        }

        /// <summary>Two blocks pressed face to face in empty space, one spinning: they come to turn as one, their angular momentum kept.</summary>
        [Fact]
        public void TwoBlocksRubbingInSpaceKeepTheirMomentum()
        {
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero };
            var a = s.AddBody(SceneBody.Box("a", new Vec3(0.06, 0.05, 0.03), 0.7, new Vec3(0, 0, 1), "steel"));
            var b = s.AddBody(SceneBody.Box("b", new Vec3(0.05, 0.07, 0.02), 0.4, new Vec3(0.004, 0.002, 1.025), "wood"));
            a.DragArea = b.DragArea = Vec3.Zero;
            a.AngularVelocity = new Vec3(0, 0, 8);
            var start = s.BodiesMomentum().Angular;
            for (int i = 0; i < 4000; i++)   // (the step's own substep: a force's point is worked out once a step, and the bodies move on)
            {
                a.AddForceAtPoint(new Vec3(0, 0, 2), new Vec3(0.002, 0.001, 1));   // along one line: no couple from outside
                b.AddForceAtPoint(new Vec3(0, 0, -2), new Vec3(0.002, 0.001, 1.025));
                s.Step(2.5e-4);
            }

            double off = (s.BodiesMomentum().Angular - start).Length / start.Length, apart = (a.AngularVelocity - b.AngularVelocity).Length;
            _out.WriteLine($"angular momentum off by {off:E1}; turning {apart:E1} rad/s apart at the end");
            Assert.True(apart < 0.01);
            Assert.True(off < 1e-9, $"{off:E2}");
        }
    }
}
