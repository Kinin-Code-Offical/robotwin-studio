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
            Assert.InRange(dense, 0.99, 1.02);
            Assert.InRange(level, 0.97, 1.02);
        }
    }
}
