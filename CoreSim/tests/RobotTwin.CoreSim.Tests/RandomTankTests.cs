using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-kose-yogunluk] Still water in tanks put together from separate walls at odd corners, turned any way: it falls asleep, stands as
    /// dense in the corners as in the middle and presses on its floor and sides as statics says; and where gravity leans, its surface leans with it.
    /// </summary>
    public class RandomTankTests
    {
        private readonly ITestOutputHelper _out;

        public RandomTankTests(ITestOutputHelper output) => _out = output;

        private static SceneBody Slab(PhysicsScene scene, Vec3 size, Vec3 at, Quat turned) =>
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = at, Orientation = turned, IsStatic = true, Material = "glass" });

        [Theory]
        [InlineData("rhombus of 60 and 120 degrees")]
        [InlineData("triangle")]
        [InlineData("hexagon")]
        [InlineData("octagon")]
        [InlineData("square, its floor of nine tiles")]
        [InlineData("square, each wall of three boards")]
        public void StillWaterStandsInATankOfOddCorners(string tank)
        {
            var r = new Random(tank.Length);
            double U(double a, double b) => a + (b - a) * r.NextDouble();
            double s = U(0.003, 0.004), reach = U(8, 11) * s, high = 9 * s, wall = 0.006, top = high + 0.03, turn = U(0, 2 * Math.PI);
            int n = tank == "triangle" ? 3 : tank == "hexagon" ? 6 : tank == "octagon" ? 8 : 4;
            bool boards = tank.EndsWith("boards"), tiles = tank.EndsWith("tiles");
            var corners = new List<Vec3>();
            Vec3 To(double angle) => new Vec3(Math.Cos(angle), Math.Sin(angle), 0);
            if (tank.StartsWith("rhombus"))
            {
                Vec3 a = To(turn) * (2 * reach), b = To(turn + Math.PI / 3) * (2 * reach);
                corners.AddRange(new[] { (a + b) * -0.5, (a - b) * 0.5, (a + b) * 0.5, (b - a) * 0.5 });
            }
            else
                for (int i = 0; i < n; i++) corners.Add(To(turn + 2 * Math.PI * i / n) * (reach * (n == 3 ? 1.6 : n == 4 ? Math.Sqrt(2) : 1.15)));

            var scene = new PhysicsScene { GroundEnabled = false };
            var walls = new List<(SceneBody Body, Vec3 In)>();
            var floor = new List<SceneBody>();
            double area = 0, round = 0;
            for (int i = 0; i < n; i++)
            {
                Vec3 a = corners[i], b = corners[(i + 1) % n], along = (b - a).Normalized(), inward = new Vec3(-along.Y, along.X, 0);
                double length = (b - a).Length, board = boards ? length / 3 : length + 2 * wall;
                area += 0.5 * (a.X * b.Y - a.Y * b.X);
                round += length;
                for (int p = boards ? -1 : 0; p <= (boards ? 1 : 0); p++)
                    walls.Add((Slab(scene, new Vec3(board, wall, top), (a + b) * 0.5 - inward * (wall / 2) + along * (p * board) + new Vec3(0, 0, top / 2), Quat.FromYaw(Math.Atan2(along.Y, along.X))), inward));
            }

            if (tiles)
            {
                double t = 2 * reach / 3;
                var q = Quat.FromYaw(turn + Math.PI / 4);
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++) floor.Add(Slab(scene, new Vec3(t, t, wall), q.Rotate(new Vec3(i * t, j * t, -wall / 2)), q));
            }
            else floor.Add(Slab(scene, new Vec3(4 * reach, 4 * reach, wall), new Vec3(0, 0, -wall / 2), Quat.Identity));

            double Off(Vec3 p, int i) => new Vec3(-(corners[(i + 1) % n] - corners[i]).Y, (corners[(i + 1) % n] - corners[i]).X, 0).Normalized().Dot(p - corners[i]);
            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false };
            water.Add(LiquidBody.Lattice(new Vec3(-2 * reach, -2 * reach, 0), new Vec3(2 * reach, 2 * reach, high), s, p => Enumerable.Range(0, n).All(i => Off(p, i) >= 0.4 * s)));
            water.Settle(scene);
            double onFloor = 0, onSides = 0, corner = 0, middle = 0;
            int corners3 = 0, middles = 0, asleep = -1;
            for (int i = 1; i <= 2300 && asleep < 0; i++)
            {
                if (i == 301) water.SleepEnabled = true;
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i > 300 && water.Asleep) asleep = i - 300;
                if (i <= 100 || i > 300) continue;
                foreach (var f in floor) onFloor -= water.LastForces.TryGetValue(f, out var v) ? v.Z / 200 : 0;
                foreach (var (body, inward) in walls) onSides -= water.LastForces.TryGetValue(body, out var v) ? v.Dot(inward) / 200 : 0;
                if (i % 10 != 0) continue;
                for (int k = 0; k < water.Count; k++)
                {
                    var p = water.Position(k);
                    if (p.Z > high - 2.5 * s) continue;
                    var off = Enumerable.Range(0, n).Select(m => Off(p, m)).Append(p.Z).ToList();
                    if (off.Count(d => d < 1.2 * s) >= 2) (corner, corners3) = (corner + water.DensityOf(k), corners3 + 1);
                    else if (off.Min() > 2 * s) (middle, middles) = (middle + water.DensityOf(k), middles + 1);
                }
            }

            double weight = water.TotalMass * 9.81, depth = water.TotalMass / water.RestDensity / area, sides = 0.5 * water.RestDensity * 9.81 * depth * depth * round;
            double dense = corner / corners3 / (middle / middles);
            int gone = Enumerable.Range(0, water.Count).Count(k => water.Position(k).Z < 0 || Enumerable.Range(0, n).Any(i => Off(water.Position(k), i) < 0));
            _out.WriteLine($"{tank}, {water.Count} particles of {s * 1e3:F2} mm, {depth * 1e3:F0} mm deep: asleep after {asleep} ms, {gone} out; its corners {dense:F3} as dense as its middle; on the floor {onFloor / weight:F3} of its weight, on the sides {onSides / sides:F3} of the hydrostatic push");
            Assert.True(asleep > 0, "still water went on moving for two seconds");
            Assert.Equal(0, gone);
            Assert.InRange(dense, 0.985, 1.015);
            Assert.InRange(onFloor / weight, 0.995, 1.005);
            Assert.InRange(onSides / sides, 0.95, 1.05);
        }

        /// <summary>Gravity leaning by up to half: the water's middle comes to where a surface square to it puts it, tan·L²/12H along and tan²·L²/24H up. It sloshes there and back for seconds yet: its mean over two of its periods counts.</summary>
        [Theory]
        [InlineData(0.1)]
        [InlineData(0.15)]
        [InlineData(0.3)]
        [InlineData(0.5)]
        public void TheSurfaceStandsSquareToGravity(double lean)
        {
            const double s = 0.003, length = 30 * s, width = 8 * s, depth = 15 * s, wall = 0.006, top = depth + 0.5 * length + 0.02;
            var scene = new PhysicsScene { GroundEnabled = false, Gravity = new Vec3(9.81 * lean, 0, -9.81) };
            Slab(scene, new Vec3(length + 2 * wall, width + 2 * wall, wall), new Vec3(length / 2, width / 2, -wall / 2), Quat.Identity);
            foreach (double x in new[] { -wall / 2, length + wall / 2 }) Slab(scene, new Vec3(wall, width + 2 * wall, top), new Vec3(x, width / 2, top / 2), Quat.Identity);
            foreach (double y in new[] { -wall / 2, width + wall / 2 }) Slab(scene, new Vec3(length, wall, top), new Vec3(length / 2, y, top / 2), Quat.Identity);
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-1e-9, -1e-9, -1e-9), new Vec3(length + 1e-9, width + 1e-9, depth + 1e-9), s, _ => true));
            water.Settle(scene);
            double k = Math.PI / length;
            int last = (int)Math.Round(2 * 2 * Math.PI / Math.Sqrt(9.81 * Math.Sqrt(1 + lean * lean) * k * Math.Tanh(k * depth)) * 1000);
            var middle = Vec3.Zero;
            for (int i = 1; i <= 2000; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i > 2000 - last) middle += water.CentreOfMass() / last;
            }

            double along = lean * length * length / (12 * depth), up = depth / 2 + lean * lean * length * length / (24 * depth);
            _out.WriteLine($"gravity leaning by {lean:F2}: the middle {(middle.X - length / 2) * 1e3:F2} mm along against {along * 1e3:F2}, {middle.Z * 1e3:F2} mm up against {up * 1e3:F2}");
            Assert.InRange((middle.X - length / 2 - along) / s, -0.1, 0.1);   // the surface is a particle deep: 0.05 of one off at the most of six leans
            Assert.InRange(middle.Z / up, 0.97, 1.03);
        }
    }
}
