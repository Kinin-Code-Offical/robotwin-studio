using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [alt-kenar] [tepe-kenar] Cylinders standing on their end: one pushed along a wall it leans on rolls along it, and what is set
    /// on its round top stands there, still, while its middle is over the top, and falls when it is not.
    /// </summary>
    public class UprightCylinderTests
    {
        private readonly ITestOutputHelper _out;

        public UprightCylinderTests(ITestOutputHelper output) => _out = output;

        private static PhysicsScene Floor(double mu)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            s.AddBody(SceneBody.Box("floor", new Vec3(3, 3, 0.1), 10, new Vec3(0, 0, -0.05), "brass")).IsStatic = true;
            s.SetPair("steel", "brass", new ContactProperties(mu, mu, 0, 0, 1e8));
            return s;
        }

        /// <summary>
        /// On a floor without friction, pressed against a wall that stands on the same floor and pushed along it: it rolls at 2/3 of
        /// the push. The wall's underside, as near to its lower rim as the wall's side, had been taken for what it met.
        /// </summary>
        [Theory]
        [InlineData(0.0076, 0.0265, 0.5, 0.1, 0.015)]
        [InlineData(0.02, 0.0025, 0.5, 0.3, 0.1)]
        [InlineData(0.02, 0.02, 0.3, 0.3, 0.1)]
        [InlineData(0.02, 0.04, 0.8, 0.3, 0.1)]
        [InlineData(0.04, 0.02, 0.5, 0.6, 0.1)]
        public void ItRollsAlongTheWallItLeansOn(double r, double half, double mu, double press, double push)
        {
            var s = Floor(0);
            s.AddBody(SceneBody.Box("wall", new Vec3(3, 0.1, 0.4), 10, new Vec3(0, r + 0.05, 0.2), "glass")).IsStatic = true;
            s.SetPair("steel", "glass", new ContactProperties(mu, mu, 0, 0, 1e8));
            var c = s.AddBody(SceneBody.Cylinder("c", r, 2 * half, 0.3, new Vec3(0, 0, half), "steel"));
            c.DragArea = Vec3.Zero;
            for (int i = 0; i < 1000; i++)
            {
                c.AddForce(new Vec3(push, press, 0) * (0.3 * 9.81));
                s.Step(1e-3);
            }

            double expected = push * 9.81 / 1.5 / 2;
            _out.WriteLine($"r {r * 1000:F1} half {half * 1000:F1} mm, friction {mu}: {c.Position.X * 1000:F2} mm in a second, {expected * 1000:F2}; turns at {c.AngularVelocity.Z:F3} rad/s, v/r {c.Velocity.X / r:F3}");
            Assert.InRange(c.Position.X / expected, 0.98, 1.02);
            Assert.InRange(c.AngularVelocity.Z * r / c.Velocity.X, 0.99, 1.01);
        }

        /// <summary>
        /// A disc on its rim set into a 20 mm ramp, up to past the ramp's middle, comes out where its middle is, on top, and rolls
        /// down it. Nearer the underside, it had been pushed out there.
        /// </summary>
        [Theory]
        [InlineData(0.002)]
        [InlineData(0.009)]
        [InlineData(0.011)]
        [InlineData(0.017)]
        public void ADiscSetIntoARampComesOutOnItsTop(double deep)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var lean = Quat.FromAxisAngle(Vec3.UnitY, 15 * Math.PI / 180);
            Vec3 up = lean.Rotate(Vec3.UnitZ), down = lean.Rotate(Vec3.UnitX);
            var ramp = s.AddBody(SceneBody.Box("ramp", new Vec3(2, 0.4, 0.02), 10, Vec3.Zero, "steel"));
            ramp.IsStatic = true;
            ramp.Orientation = lean;
            s.SetPair("steel", "steel", new ContactProperties(0.5, 0.5, 0, 0, 1e8));
            var disc = s.AddBody(SceneBody.Cylinder("disc", 0.05, 0.04, 0.4, down * -0.8 + up * (0.06 - deep), "steel"));
            disc.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            disc.DragArea = Vec3.Zero;
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            double over = disc.Position.Dot(up) - 0.06, from = disc.Position.Dot(down), v = disc.Velocity.Dot(down);
            for (int i = 0; i < 500; i++) s.Step(1e-3);
            double a = 2 * (disc.Position.Dot(down) - from - v * 0.5) / 0.25, expected = 9.81 * Math.Sin(15 * Math.PI / 180) / 1.5;
            _out.WriteLine($"{deep * 1000:F0} mm in: {over * 1000:F3} mm over the ramp after 0.2 s, then rolls at {a:F3} m/s² ({expected:F3})");
            Assert.InRange(over, -1e-4, 1e-3);
            Assert.InRange(a / expected, 0.98, 1.02);
        }

        /// <summary>A box or another cylinder laid on an upright cylinder's top at random.</summary>
        [Fact]
        public void WhatIsSetOnItsTopStandsWhileItsMiddleIsOverIt()
        {
            int stood = 0, fell = 0;
            double crept = 0;
            string who = string.Empty;
            var wrong = new List<string>();
            for (int seed = 0; seed < 150; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                double r = U(0.01, 0.03), high = U(0.02, 0.06), angle = U(0, 2 * Math.PI), off = U(0, 1.4) * r, thick = U(0.01, 0.03);
                var s = Floor(0.4);
                s.SetPair("rubber", "steel", new ContactProperties(0.8, 0.8, 0, 0.002, 1e7));
                var under = s.AddBody(SceneBody.Cylinder("under", r, high, 5, new Vec3(0, 0, high / 2), "steel"));
                under.IsStatic = true;
                var at = new Vec3(off * Math.Cos(angle), off * Math.Sin(angle), high + thick / 2);
                bool round = seed % 3 == 2;
                double size = U(0.015, 0.06);
                var b = s.AddBody(round ? SceneBody.Cylinder("top", size / 2, thick, 0.05, at, "rubber") : SceneBody.Box("top", new Vec3(size, U(0.015, 0.06), thick), 0.05, at, "rubber"));
                b.DragArea = Vec3.Zero;
                b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, U(0, Math.PI));
                if (Math.Abs(off - r) < 0.0015) continue;   // too near the rim to call
                for (int i = 0; i < 200; i++) s.Step(1e-3);
                var from = b.Position;
                for (int i = 0; i < 2000; i++) s.Step(1e-3);
                double moved = (b.Position - from).Length;
                bool stands = b.Position.Z > high && b.Orientation.Rotate(Vec3.UnitZ).Z > 0.999;   // (a long box that tipped leans from the rim to the floor)
                if (stands != off < r) wrong.Add($"seed {seed}: {(round ? "cylinder" : "box")} {off * 1000:F1} of {r * 1000:F1} mm aside {(stands ? "stood" : "fell")}");
                if (!stands)
                {
                    fell++;
                    continue;
                }

                stood++;
                if (moved > crept) (crept, who) = (moved, $"seed {seed}, a {(round ? "cylinder" : "box")}");
            }

            _out.WriteLine($"{stood} stood, {fell} fell, {wrong.Count} against statics; one that stood crept {crept * 1e6:F1} um in two seconds at most ({who})");
            foreach (var w in wrong.Take(8)) _out.WriteLine(w);
            Assert.Empty(wrong);
            Assert.True(crept < 5e-5, $"{crept * 1000:F3} mm, {who}");
        }
    }
}
