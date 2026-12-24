using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-ic-cekim] Water in a tank sloshes at its own frequency, ω² = g·k·tanh(kH) with k = π/L for the first mode, and
    /// is not held back like a jelly. Read from the water's centre of mass, which the particles' own quiver leaves alone.
    /// </summary>
    public class LiquidSloshTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidSloshTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A glass tank 20 mm wide, 100 mm long with 50 mm of water and 63 mm long with 16, in particles of 2 mm, given its first mode's flow (80 mm/s at the
        /// surface). The real water's damping here is its boundary layers', on the two long walls √(2νω)/W over 2ω, and what the floor and the two ends add,
        /// each by the flow along it; and its edge's on the glass, σ·(cos θ_r − cos θ_a)/2 on each metre of it over the way it goes up and down
        /// ([sivi-degme-cizgisi], as much again and more: in a tank this small it is the greater part).
        /// </summary>
        [Theory]
        [InlineData(0.1, 0.05)]
        [InlineData(0.063, 0.016)]   // [sivi-genis-cekim] 19 % with a pull that reached two spacings
        public void WaterInATankSloshesAtItsOwnFrequency(double length, double depth)
        {
            const double width = 0.02, speed = 0.08;
            double k = Math.PI / length, omega = Math.Sqrt(9.81 * k * Math.Tanh(k * depth));
            var (count, w, decay, off) = Slosh(length, width, depth, 0.002, speed, 1);
            double damping = decay / w, deepness = 2 * k * depth / Math.Sinh(2 * k * depth),
                layers = Math.Sqrt(2 * 1e-6 * omega) * (1 / width + deepness / (2 * depth) + (1 - deepness) / length) / (2 * omega);
            // a swing loses 4·f·∮|η| dl of its ¼·ρ·g·a²·L·W: a the height at the ends, midway through what was watched
            double rise = speed * Math.Tanh(k * depth) / omega * Math.Exp(-decay * 0.3), edge = LiquidKind.Water.SurfaceTension * LiquidBody.ContactHold("glass", LiquidKind.Water) / 2;
            double real = layers + 4 * edge * (2 * width + 4 * length / Math.PI) / (Math.PI * 998.2 * 9.81 * rise * length * width);
            _out.WriteLine($"{count} particles: period {2000 * Math.PI / w:F0} ms against {2000 * Math.PI / omega:F0}, damping {damping * 100:F1} % of critical against {real * 100:F1}, {layers * 100:F1} of it the boundary layers' (fit off by {off * 100:F0} %)");
            bool deep = length > 0.08;
            if (deep) ValidationRecord.Row("liq.slosh-period", 2000 * Math.PI / omega, 2000 * Math.PI / w, "ms", 0, 1);
            ValidationRecord.Cells(deep ? "liq.slosh-damping" : "liq.slosh-shallow", new ValidationRecord.Cell(real * 100, "0.0", percentFirst: true), new ValidationRecord.Cell(damping * 100, "0.0", percentFirst: true),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(off < 0.05, $"not one damped swing: {off:P0}");
            Assert.InRange(w / omega, 0.97, 1.03);
            Assert.InRange(damping, 0.7 * real, 1.3 * real);
        }

        /// <summary>
        /// [sivi-adim] What sloshing water loses is its own matter, not its step's: weighed at the end of the substep, a pair's push took 0.5 % of critical damping
        /// from it for every millisecond the substep lasted.
        /// </summary>
        [Fact]
        public void SloshingWaterLosesNoMoreInLongerSteps()
        {
            var each = new[] { 1, 2, 3 }.Select(every => Slosh(0.1, 0.04, 0.048, 0.004, 0.08, every)).ToArray();
            double Loses(int i) => each[i].Decay / each[i].W * 100;
            _out.WriteLine($"{each[0].Count} particles: damping {Loses(0):F2}, {Loses(1):F2} and {Loses(2):F2} % of critical at 1, 2 and 3 ms; periods {string.Join(", ", each.Select(e => (2000 * Math.PI / e.W).ToString("F0")))} ms");
            for (int i = 1; i < 3; i++)
            {
                Assert.InRange(Loses(i) - Loses(0), -0.5, 0.5);
                Assert.InRange(each[i].W / each[0].W, 0.985, 1.015);
            }
        }

        /// <summary>A glass tank's water given its first mode's flow and watched for 0.6 s, stepped once in <paramref name="every"/> ms: the frequency and decay of its swing.</summary>
        private static (int Count, double W, double Decay, double Off) Slosh(double length, double width, double depth, double s, double speed, int every)
        {
            const double wall = 0.004, top = 0.08;
            var scene = new PhysicsScene { GroundEnabled = false, Gravity = new Vec3(0, 0, -9.81) };
            void Wall(double x, double y, double z, double cx, double cy, double cz) =>
                scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(x, y, z)), Position = new Vec3(cx, cy, cz), IsStatic = true, Material = "glass" });
            Wall(length + 2 * wall, width + 2 * wall, wall, length / 2, width / 2, -wall / 2);
            Wall(wall, width + 2 * wall, top, -wall / 2, width / 2, top / 2);
            Wall(wall, width + 2 * wall, top, length + wall / 2, width / 2, top / 2);
            Wall(length, wall, top, length / 2, -wall / 2, top / 2);
            Wall(length, wall, top, length / 2, width + wall / 2, top / 2);
            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false, MaxStep = every * 1e-3 };
            water.Add(LiquidBody.Lattice(Vec3.Zero, new Vec3(length, width, depth), s, _ => true));
            water.Settle(scene);

            double k = Math.PI / length, omega = Math.Sqrt(9.81 * k * Math.Tanh(k * depth));
            double Middle() => Enumerable.Range(0, water.Count).Average(i => water.Position(i).X);
            double start = Middle();
            for (int i = 0; i < water.Count; i++)
            {
                var p = water.Position(i);
                water.SetVelocity(i, new Vec3(Math.Sin(k * p.X) * Math.Cosh(k * p.Z), 0, -Math.Cos(k * p.X) * Math.Sinh(k * p.Z)) * (speed / Math.Cosh(k * depth)));
            }

            var swing = new List<(double T, double X)> { (0, 0) };
            for (int i = 1; i <= 600; i++)
            {
                scene.Step(1e-3);
                if (i % every == 0) water.Step(scene, every * 1e-3);
                water.ApplyForces();
                if (i % (every == 1 ? 5 : 2 * every) == 0) swing.Add((i * 1e-3, Middle() - start));
            }

            var (w, decay, off) = Damped(swing, omega);
            return (water.Count, w, decay, off);
        }

        /// <summary>
        /// [sivi-kose-yogunluk] Still water in a tank put together from separate walls lies still and falls asleep. What lies behind
        /// two walls of a corner was counted twice: the water stood thinner there, rose as if it were warm, and went round for good.
        /// </summary>
        [Fact]
        public void StillWaterInATankOfSeparateWallsLiesStill()
        {
            const double side = 0.06, wall = 0.005, high = 0.08, s = 0.004;
            var scene = new PhysicsScene();
            void Wall(double x, double y, double z, double cx, double cy, double cz) =>
                scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(x, y, z)), Position = new Vec3(cx, cy, cz), IsStatic = true, Material = "PLA" });
            Wall(side + 2 * wall, side + 2 * wall, wall, 0, 0, wall / 2);
            foreach (int to in new[] { -1, 1 })
            {
                Wall(wall, side + 2 * wall, high, to * (side + wall) / 2, 0, high / 2);
                Wall(side, wall, high, 0, to * (side + wall) / 2, high / 2);
            }

            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-side / 2, -side / 2, wall), new Vec3(side / 2, side / 2, wall + 0.05), s, _ => true));
            water.Settle(scene);
            int asleep = -1;
            for (int i = 1; i <= 2000 && asleep < 0; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (water.Asleep) asleep = i;
            }

            _out.WriteLine($"asleep after {asleep} ms");
            Assert.True(asleep > 0, "still water went on moving for two seconds");
        }

        /// <summary>
        /// [sivi-ince-adim] Water of fine particles stays in a small tank. Its surface tension is stepped explicitly, and a step longer than a
        /// wave of one particle, √(ρs³/2πσ) (0.52 ms at 0.5 mm), boils it: laid down in steps of 1 ms the water was let go crushed and left
        /// the tank at 2 m/s. It was so as well where a render then steps it a tenth as long.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WaterOfFineParticlesStaysInASmallTank(bool solved)
        {
            const double length = 0.014, width = 0.005, depth = 0.006, s = 0.0005, wall = 0.004, top = 0.012;
            var scene = new PhysicsScene { GroundEnabled = false, Gravity = new Vec3(0, 0, -9.81) };
            void Wall(double x, double y, double z, double cx, double cy, double cz) =>
                scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(x, y, z)), Position = new Vec3(cx, cy, cz), IsStatic = true, Material = "PLA" });
            Wall(length + 2 * wall, width + 2 * wall, wall, length / 2, width / 2, -wall / 2);
            Wall(wall, width + 2 * wall, top, -wall / 2, width / 2, top / 2);
            Wall(wall, width + 2 * wall, top, length + wall / 2, width / 2, top / 2);
            Wall(length, wall, top, length / 2, -wall / 2, top / 2);
            Wall(length, wall, top, length / 2, width + wall / 2, top / 2);
            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false, CompressionTolerance = solved ? 0.005 : 0 };
            water.Add(LiquidBody.Lattice(Vec3.Zero, new Vec3(length, width, depth), s, _ => true));
            water.Settle(scene);
            double high = 0, went = 0;
            int outside = 0, steps = solved ? 20 : 60;
            var before = new Vec3[water.Count];   // by lasting number, 10 ms before the end: how far they really go (their speeds hold the solver's quiver)
            for (int i = 1; i <= steps; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                for (int j = 0; j < water.Count; j++)
                {
                    high = Math.Max(high, water.Position(j).Z);
                    if (i == steps - 10) before[water.ParticleId(j)] = water.Position(j);
                }
            }

            for (int j = 0; j < water.Count; j++)
            {
                var p = water.Position(j);
                if (p.X < 0 || p.X > length || p.Y < 0 || p.Y > width || p.Z < 0) outside++;
                went += (p - before[water.ParticleId(j)]).LengthSquared / water.Count;
            }

            _out.WriteLine($"{water.Count} particles, {(solved ? "solved" : "live")}: highest {high * 1000:F1} mm of {depth * 1000:F0} deep, {outside} outside, going {Math.Sqrt(went) / 0.01 * 1000:F1} mm/s");
            Assert.Equal(0, outside);
            Assert.True(high < top, $"the water rose to {high * 1000:F1} mm");
            Assert.True(Math.Sqrt(went) / 0.01 < 0.02, $"still water goes at {Math.Sqrt(went) / 0.01 * 1000:F0} mm/s");
        }

        /// <summary>The damped swing e^(−γt)·(a·cos ωt + b·sin ωt) + c nearest the points: ω, γ (searched on a grid made finer four times) and what is left over against its size.</summary>
        private static (double W, double Decay, double Off) Damped(List<(double T, double X)> points, double about)
        {
            double wLow = 0.6 * about, wHigh = 1.5 * about, gLow = -1, gHigh = 25;
            (double W, double G, double Left, double Size) best = (about, 0, double.MaxValue, 1);
            for (int pass = 0; pass < 4; pass++)
            {
                double dw = (wHigh - wLow) / 40, dg = (gHigh - gLow) / 40;
                for (int iw = 0; iw <= 40; iw++)
                    for (int ig = 0; ig <= 40; ig++)
                    {
                        double w = wLow + iw * dw, g = gLow + ig * dg;
                        var m = new double[3, 4];
                        foreach (var (t, x) in points)
                        {
                            double[] f = { Math.Exp(-g * t) * Math.Cos(w * t), Math.Exp(-g * t) * Math.Sin(w * t), 1, x };
                            for (int r = 0; r < 3; r++)
                                for (int c = 0; c < 4; c++) m[r, c] += f[r] * f[c];
                        }

                        for (int p = 0; p < 3; p++)
                            for (int r = 0; r < 3; r++)
                            {
                                if (r == p) continue;
                                double by = m[r, p] / m[p, p];
                                for (int c = p; c < 4; c++) m[r, c] -= by * m[p, c];
                            }

                        double a = m[0, 3] / m[0, 0], b = m[1, 3] / m[1, 1], e = m[2, 3] / m[2, 2];
                        double left = points.Sum(q => Math.Pow(Math.Exp(-g * q.T) * (a * Math.Cos(w * q.T) + b * Math.Sin(w * q.T)) + e - q.X, 2));
                        if (left < best.Left) best = (w, g, left, Math.Sqrt(a * a + b * b));
                    }

                (wLow, wHigh, gLow, gHigh) = (best.W - 2 * dw, best.W + 2 * dw, best.G - 2 * dg, best.G + 2 * dg);
            }

            return (best.W, best.G, Math.Sqrt(best.Left / points.Count) / best.Size);
        }
    }
}
