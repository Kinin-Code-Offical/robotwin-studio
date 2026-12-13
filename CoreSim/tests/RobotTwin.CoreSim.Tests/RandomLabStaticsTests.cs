using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-lab] Random worlds whose answer statics gives beforehand: a block laid on another stands when its centre is over their
    /// faces' overlap and falls when it is not; a block on a slope stays while the slope's tangent is under the static friction
    /// and slides over it, and tips when its centre is past its lower edge.
    /// </summary>
    public class RandomLabStaticsTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabStaticsTests(ITestOutputHelper output) => _out = output;

        /// <summary>The overlap of a rectangle (2hx × 2hy about the origin) and another at a place and a turn, and how far a point is inside it (negative outside).</summary>
        private static double Inside(double hx, double hy, double ox, double oy, double yaw, double px, double py, double qx, double qy)
        {
            var poly = new List<(double X, double Y)>();
            double c = Math.Cos(yaw), s = Math.Sin(yaw);
            foreach (var (u, v) in new[] { (1, 1), (-1, 1), (-1, -1), (1, -1) }) poly.Add((ox + c * u * px - s * v * py, oy + s * u * px + c * v * py));
            foreach (var (nx, ny, d) in new[] { (1.0, 0.0, hx), (-1.0, 0.0, hx), (0.0, 1.0, hy), (0.0, -1.0, hy) })
            {
                var next = new List<(double, double)>();
                for (int i = 0; i < poly.Count; i++)
                {
                    var (ax, ay) = poly[i];
                    var (bx, by) = poly[(i + 1) % poly.Count];
                    double fa = nx * ax + ny * ay - d, fb = nx * bx + ny * by - d;
                    if (fa <= 0) next.Add((ax, ay));
                    if (fa <= 0 != fb <= 0) next.Add((ax + (bx - ax) * fa / (fa - fb), ay + (by - ay) * fa / (fa - fb)));
                }

                poly = next;
                if (poly.Count < 3) return -1;
            }

            double depth = double.PositiveInfinity;
            for (int i = 0; i < poly.Count; i++)
            {
                var (ax, ay) = poly[i];
                var (bx, by) = poly[(i + 1) % poly.Count];
                double l = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                if (l > 1e-9) depth = Math.Min(depth, ((bx - ax) * (qy - ay) - (by - ay) * (qx - ax)) / l);
            }

            return depth;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABlockStandsWhileItsCentreIsOverTheOverlap(bool hull)
        {
            int stood = 0, fell = 0;
            var wrong = new List<string>();
            for (int seed = 0; seed < 150; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var low = new Vec3(U(0.03, 0.1), U(0.03, 0.1), U(0.02, 0.05));
                var top = new Vec3(U(0.03, 0.1), U(0.03, 0.1), U(0.01, 0.05));
                double yaw = U(-Math.PI, Math.PI), x = U(-0.7, 0.7) * low.X, y = U(-0.7, 0.7) * low.Y;
                double inside = Inside(low.X / 2, low.Y / 2, x, y, yaw, top.X / 2, top.Y / 2, x, y);
                if (Math.Abs(inside) < 0.0015) continue;   // too near the edge to call
                var s = new PhysicsScene { AirDensity = 0 };
                var under = s.AddBody(SceneBody.Box("low", low, 5, new Vec3(0, 0, low.Z / 2), "wood"));
                var b = SceneBody.Box("top", top, 0.2, new Vec3(x, y, low.Z + top.Z / 2), "wood");
                b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, yaw);
                if (hull)
                    b.Shape = CollisionShape.ConvexHull(Enumerable.Range(0, 8).Select(k => new Vec3(((k & 1) - 0.5) * top.X, ((k >> 1 & 1) - 0.5) * top.Y, ((k >> 2) - 0.5) * top.Z)).ToList());
                s.AddBody(b);
                for (int i = 0; i < 2000; i++) s.Step(1e-3);
                double drop = low.Z + top.Z / 2 - b.Position.Z;
                bool stands = Math.Abs(drop) < 1e-3;
                if (stands) stood++;
                else fell++;
                if (stands != inside > 0) wrong.Add($"seed {seed}: centre {inside * 1000:F1} mm {(inside > 0 ? "inside" : "outside")}, {(stands ? "stands" : "fell")} (drop {drop * 1000:F2} mm)");
            }

            _out.WriteLine($"hull {hull}: {stood} stood, {fell} fell; {wrong.Count} against statics");
            foreach (var l in wrong) _out.WriteLine("  " + l);
            Assert.Empty(wrong);
        }

        [Fact]
        public void ABlockOnASlopeSlidesOverItsFrictionsAngle()
        {
            int stayed = 0, slid = 0;
            var wrong = new List<string>();
            for (int seed = 0; seed < 80; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                string material = new[] { "wood", "steel", "aluminium", "pla", "rubber" }[rng.Next(5)];
                double tilt = U(3, 40) * Math.PI / 180;
                var size = new Vec3(U(0.04, 0.12), U(0.04, 0.12), U(0.01, 0.03));
                var s = new PhysicsScene { AirDensity = 0 };
                var turn = Quat.FromAxisAngle(Vec3.UnitY, tilt);
                var up = turn.Rotate(Vec3.UnitZ);
                var ramp = s.AddBody(SceneBody.Box("ramp", new Vec3(2, 0.5, 0.02), 1, new Vec3(0, 0, 1), "wood"));
                ramp.Orientation = turn;
                ramp.IsStatic = true;
                var b = SceneBody.Box("block", size, U(0.05, 3), new Vec3(0, 0, 1) + up * (0.01 + size.Z / 2), material);
                b.Orientation = turn * Quat.FromAxisAngle(Vec3.UnitZ, U(0, Math.PI));
                s.AddBody(b);
                double mu = s.PairOf(b.MaterialIndex, ramp.MaterialIndex).StaticFriction;
                if (Math.Abs(Math.Tan(tilt) / mu - 1) < 0.03) continue;
                var start = b.Position;
                for (int i = 0; i < 1000; i++) s.Step(1e-3);
                double moved = (b.Position - start).Length;
                bool slides = moved > 0.002;
                if (slides) slid++;
                else stayed++;
                if (slides != Math.Tan(tilt) > mu) wrong.Add($"seed {seed}: {material}, tan {Math.Tan(tilt):F3} against {mu:F3}, moved {moved * 1000:F2} mm");
            }

            _out.WriteLine($"{stayed} stayed, {slid} slid; {wrong.Count} against statics");
            foreach (var l in wrong) _out.WriteLine("  " + l);
            Assert.Empty(wrong);
        }
    }
}
