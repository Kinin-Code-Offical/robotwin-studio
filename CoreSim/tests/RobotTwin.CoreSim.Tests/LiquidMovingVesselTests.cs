using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-duvar-yolu] Water in a vessel that moves: at a steady speed it stands as in one at rest (Galileo), turning with it its surface is the
    /// paraboloid Ω²r²/2g and nothing brakes it. [sivi-sikisma] And how dense a column of it stands.
    /// </summary>
    public class LiquidMovingVesselTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidMovingVesselTests(ITestOutputHelper output) => _out = output;

        /// <summary>An open tank L × W, H high inside, its inner floor corner at the origin.</summary>
        private static SceneBody Tank(PhysicsScene scene, double L, double W, double H)
        {
            const double t = 0.005;
            double top = H + t;
            CollisionShape Piece(Vec3 c, Vec3 size)
            {
                var h = size * 0.5;
                var pts = new List<Vec3>();
                foreach (double x in new[] { -h.X, h.X })
                foreach (double y in new[] { -h.Y, h.Y })
                foreach (double z in new[] { -h.Z, h.Z })
                    pts.Add(c + new Vec3(x, y, z));
                return CollisionShape.ConvexHull(pts, 8);
            }

            var tank = new SceneBody { Shape = CollisionShape.Box(new Vec3(L + 2 * t, W + 2 * t, top)), Position = new Vec3(L / 2, W / 2, top / 2 - t), Mass = 1000, Material = "glass" };
            tank.Pieces = new[]
            {
                Piece(new Vec3(0, 0, -top / 2 + t / 2), new Vec3(L + 2 * t, W + 2 * t, t)),
                Piece(new Vec3(-L / 2 - t / 2, 0, t / 2), new Vec3(t, W + 2 * t, top - t)), Piece(new Vec3(L / 2 + t / 2, 0, t / 2), new Vec3(t, W + 2 * t, top - t)),
                Piece(new Vec3(0, -W / 2 - t / 2, t / 2), new Vec3(L, t, top - t)), Piece(new Vec3(0, W / 2 + t / 2, t / 2), new Vec3(L, t, top - t)),
            };
            return scene.AddBody(tank);
        }

        private static LiquidBody Fill(PhysicsScene scene, double L, double W, double H, double s)
        {
            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false, AirDrag = false };
            water.Add(LiquidBody.Lattice(Vec3.Zero, new Vec3(L + 1e-9, W + 1e-9, H + 1e-9), s, _ => true));
            water.Settle(scene);
            return water;
        }

        [Fact]
        public void WaterInATankAtASteadySpeedStandsAsInOneAtRest()
        {
            const double s = 0.003, L = 20 * s, W = 10 * s, H = 10 * s;
            (int Out, double Quiver, int Substeps) Go(double speed)
            {
                var scene = new PhysicsScene { GroundEnabled = false };
                var tank = Tank(scene, L, W, H + 0.04);
                var home = tank.Position;
                var water = Fill(scene, L, W, H, s);
                var way = new Vec3(speed, 0, 0);
                for (int i = 0; i < water.Count; i++) water.SetVelocity(i, way);
                double energy = 0;
                for (int i = 1; i <= 300; i++)
                {
                    tank.Velocity = way - scene.Gravity * 1e-3;
                    scene.Step(1e-3);
                    water.Step(scene, 1e-3);
                    water.ApplyForces();
                    if (i > 200) energy += Enumerable.Range(0, water.Count).Average(k => (water.Velocity(k) - way).LengthSquared) / 100;
                }

                var o = tank.Position - home;
                int gone = Enumerable.Range(0, water.Count).Count(k =>
                {
                    var p = water.Position(k) - o;
                    return p.X < 0 || p.X > L || p.Y < 0 || p.Y > W || p.Z < 0;
                });
                return (gone, Math.Sqrt(energy), water.LastSubsteps);
            }

            var still = Go(0);
            foreach (double speed in new[] { 2.0, 15 })
            {
                var going = Go(speed);
                _out.WriteLine($"{speed} m/s: {going.Out} out of the tank, its particles quiver at {going.Quiver * 1000:F1} mm/s about its speed ({still.Quiver * 1000:F1} in a tank at rest), {going.Substeps} substeps");
                Assert.Equal(0, going.Out);
                Assert.InRange(going.Quiver, 0.8 * still.Quiver, 1.2 * still.Quiver);
                Assert.Equal(still.Substeps, going.Substeps);   // (it stands still in its tank: no more of them than there)
            }
        }

        /// <summary>
        /// A ball that stood at one side of a tank goes away and comes back at the other: it has not gone through the water. The liquid kept where it had last been near, and
        /// had it sweep from there: the water left the tank at 97 m/s.
        /// </summary>
        [Fact]
        public void ABodyThatComesBackFromElsewhereHasNotSweptTheWater()
        {
            const double s = 0.004, L = 20 * s, W = 10 * s, H = 10 * s;
            var scene = new PhysicsScene { GroundEnabled = false };
            Tank(scene, L, W, H + 0.04).IsStatic = true;
            var water = Fill(scene, L, W, H, s);
            var ball = scene.AddBody(new SceneBody { Shape = CollisionShape.Sphere(0.012), Position = new Vec3(-0.02, W / 2, H / 2), Mass = 0.02, Material = "steel" });
            double fastest = 0;
            for (int i = 0; i < 130; i++)
            {
                if (i == 20) ball.Position = new Vec3(-5, 0, 0);
                if (i == 80) ball.Position = new Vec3(L + 0.02, W / 2, H / 2);
                ball.Velocity = scene.Gravity * -1e-3;
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i >= 80) fastest = Math.Max(fastest, Enumerable.Range(0, water.Count).Max(k => water.Velocity(k).Length));
            }

            _out.WriteLine($"the fastest water once it is back: {fastest:0.00} m/s");
            Assert.InRange(fastest, 0, 0.4);
        }

        [Fact]
        public void WaterTurnsWithItsTankAndItsSurfaceIsAParaboloid()
        {
            const double s = 0.003, L = 24 * s, H = 12 * s, turn = 12;
            var scene = new PhysicsScene { GroundEnabled = false };
            var tank = Tank(scene, L, L, H + 0.045);
            var water = Fill(scene, L, L, H, s);
            var spin = new Vec3(0, 0, turn);
            for (int i = 0; i < water.Count; i++) water.SetVelocity(i, spin.Cross(water.Position(i) - tank.Position));
            const int m = 10;
            double along = 0, rise = 0;
            int samples = 0;
            for (int i = 1; i <= 1200; i++)
            {
                tank.Velocity = scene.Gravity * -1e-3;
                tank.AngularVelocity = spin;
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i <= 900 || i % 5 != 0) continue;
                samples++;
                double lz = 0, iz = 0;
                var high = new double[m * m];
                for (int k = 0; k < water.Count; k++)
                {
                    Vec3 d = water.Position(k) - tank.Position, v = water.Velocity(k), q = tank.Orientation.InverseRotate(d);
                    lz += d.X * v.Y - d.Y * v.X;
                    iz += d.X * d.X + d.Y * d.Y;
                    int a = (int)Math.Floor((q.X / L + 0.5) * m), b = (int)Math.Floor((q.Y / L + 0.5) * m);
                    if (a >= 0 && b >= 0 && a < m && b < m) high[a * m + b] += s * s * s / (L * L / m / m);
                }

                along += lz / iz / turn;
                double sr = 0, sh = 0, srr = 0, srh = 0;
                for (int c = 0; c < m * m; c++)
                {
                    double x = ((c / m + 0.5) / m - 0.5) * L, y = ((c % m + 0.5) / m - 0.5) * L, r2 = x * x + y * y;
                    sr += r2;
                    sh += high[c];
                    srr += r2 * r2;
                    srh += r2 * high[c];
                }

                rise += (srh - sr * sh / (m * m)) / (srr - sr * sr / (m * m));
            }

            along /= samples;
            rise /= samples * turn * turn / (2 * 9.81);
            _out.WriteLine($"at {turn} rad/s the water turns at {along:F3} of its tank's rate, its surface rises as {rise:F3} of Ω²r²/2g");
            ValidationRecord.Cells("liq.spin", ValidationRecord.Cell.Of("1; 1"),
                ValidationRecord.Text("{0}; {1}", "{0}; {1}", ValidationRecord.Num(along, "0.000"), ValidationRecord.Num(rise, "0.00")), ValidationRecord.Cell.Of("—"),
                ValidationRecord.Text("{0} %; {1} %", "{0} %; {1} %", ValidationRecord.Num((along - 1) * 100, "+0.0"), ValidationRecord.Num((rise - 1) * 100, "+0")));
            Assert.InRange(along, 0.96, 1.02);
            Assert.InRange(rise, 0.9, 1.1);
        }

        [Fact]
        public void AColumnOfWaterStandsAtItsOwnDensity()
        {
            const double s = 0.002, L = 10 * s, H = 25 * s;
            var scene = new PhysicsScene { GroundEnabled = false };
            Tank(scene, L, L, H + 0.02).IsStatic = true;
            var water = Fill(scene, L, L, H, s);
            for (int i = 0; i < 300; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
            }

            double level = 2 * Enumerable.Range(0, water.Count).Average(k => water.Position(k).Z) / H, dense = water.MeanInteriorDensity / water.RestDensity;
            _out.WriteLine($"50 mm of water in 2 mm particles: it stands {(dense - 1) * 100:F2} % too dense, its level {level:F3} of what it holds");
            ValidationRecord.Cells("liq.column", ValidationRecord.Cell.Of("1; 1"),
                ValidationRecord.Text("{0}; {1}", "{0}; {1}", ValidationRecord.Num(dense, "0.000"), ValidationRecord.Num(level, "0.000")), ValidationRecord.Cell.Of("—"),
                ValidationRecord.Text("{0} %; {1} %", "{0} %; {1} %", ValidationRecord.Num((dense - 1) * 100, "+0.0"), ValidationRecord.Num((level - 1) * 100, "+0.0")));
            Assert.InRange(dense, 0.998, 1.002);
            Assert.InRange(level, 0.99, 1.01);
        }

        /// <summary>
        /// [sivi-kaba-duzey] The pressure's rounds reach a few particles each, so deep water stood 1 to 8 % too dense and bobbed: its wide part is found on coarse nodes now,
        /// and the substep follows the pressure (200 mm in 2 mm particles flew apart at 1 ms).
        /// </summary>
        [Theory]
        [InlineData(2, 100, 1)]
        [InlineData(2, 200, 2)]
        [InlineData(1, 16, 0)]
        [InlineData(4, 200, 1)]
        public void DeepWaterStandsAtItsOwnDensity(double size, double depth, int substeps)
        {
            double s = size * 1e-3, L = 10 * s, H = depth * 1e-3;
            var scene = new PhysicsScene { GroundEnabled = false };
            Tank(scene, L, L, H + 0.02).IsStatic = true;
            var water = Fill(scene, L, L, H, s);
            double dense = 0, level = 0, still = 0;
            for (int i = 1; i <= 250; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i <= 150) continue;
                dense += water.MeanInteriorDensity / water.RestDensity / 100;
                level += 2 * Enumerable.Range(0, water.Count).Average(k => water.Position(k).Z) / H / 100;
                still += Math.Sqrt(Enumerable.Range(0, water.Count).Average(k => water.Velocity(k).LengthSquared)) / 100;
            }

            _out.WriteLine($"{depth} mm of water in {size} mm particles: {(dense - 1) * 100:F3} % too dense, its level {level:F4} of what it holds, {still * 1000:F1} mm/s, {water.LastSubsteps} substep(s)");
            Assert.InRange(dense, 0.999, 1.001);
            Assert.InRange(level, 0.99, 1.01);
            Assert.InRange(still, 0, 0.03);
            if (substeps > 0) Assert.Equal(substeps, water.LastSubsteps);
        }

        /// <summary>[sivi-kaba-duzey] A vessel full to its lid: the same pressure everywhere moves nothing, so no equation holds it. The water stays in, still and at its density.</summary>
        [Fact]
        public void AVesselFullToItsLidHoldsItsWater()
        {
            const double s = 0.002, L = 10 * s, H = 15 * s, t = 0.004;
            var scene = new PhysicsScene { GroundEnabled = false };
            Tank(scene, L, L, H).IsStatic = true;
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(L + 4 * t, L + 4 * t, t)), Position = new Vec3(L / 2, L / 2, H + t / 2), IsStatic = true });
            var water = Fill(scene, L, L, H, s);
            double dense = 0, still = 0;
            for (int i = 1; i <= 500; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                dense = Math.Max(dense, water.MeanInteriorDensity / water.RestDensity);
                still = Math.Max(still, Math.Sqrt(Enumerable.Range(0, water.Count).Average(k => water.Velocity(k).LengthSquared)));
            }

            _out.WriteLine($"full to the lid: at most {(dense - 1) * 100:F2} % too dense, {still * 1000:F1} mm/s");
            Assert.All(Enumerable.Range(0, water.Count), k => Assert.InRange(water.Position(k).Z, 0, H));
            Assert.InRange(dense, 0.99, 1.002);
            Assert.InRange(still, 0, 0.06);
        }

        [Fact]
        public void DeepWaterGoesTheSameWayOnAnyNumberOfCores()
        {
            float[] Run(int cores)
            {
                const double s = 0.003;
                var scene = new PhysicsScene { GroundEnabled = false };
                Tank(scene, 0.06, 0.03, 0.1).IsStatic = true;
                var water = Fill(scene, 0.04, 0.03, 0.06, s);
                water.Cores = cores;
                for (int i = 0; i < 60; i++)
                {
                    scene.Step(1e-3);
                    water.Step(scene, 1e-3);
                    water.ApplyForces();
                }

                return water.Snapshot();
            }

            Assert.Equal(Run(1), Run(6));
        }
    }
}
