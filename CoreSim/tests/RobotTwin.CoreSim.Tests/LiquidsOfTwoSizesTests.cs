using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-iki-boy] Two liquids whose particles are of two sizes: what falls into the other becomes part of it, and nothing of its volume, mass or momentum is lost.
    /// </summary>
    public class LiquidsOfTwoSizesTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidsOfTwoSizesTests(ITestOutputHelper output) => _out = output;

        private const double G = 9.81;

        private static PhysicsScene Tank(double l, double w, double h)
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            void Slab(Vec3 size, Vec3 at) => scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = at, IsStatic = true, Material = "glass" });
            const double b = 0.006;
            Slab(new Vec3(l + 2 * b, w + 2 * b, b), new Vec3(l / 2, w / 2, -b / 2));
            foreach (double x in new[] { -b / 2, l + b / 2 }) Slab(new Vec3(b, w + 2 * b, h), new Vec3(x, w / 2, h / 2));
            foreach (double y in new[] { -b / 2, w + b / 2 }) Slab(new Vec3(l, b, h), new Vec3(l / 2, y, h / 2));
            return scene;
        }

        private static LiquidBody Water(double s, Vec3 lo, Vec3 hi)
        {
            var e = new Vec3(1e-9, 1e-9, 1e-9);
            var l = new LiquidBody("water", LiquidKind.Water, s) { SleepEnabled = false };
            l.Add(LiquidBody.Lattice(lo - e, hi + e, s, _ => true));
            l.SetTotalMass(LiquidKind.Water.Density * (hi.X - lo.X) * (hi.Y - lo.Y) * (hi.Z - lo.Z));
            l.ResetBooks();
            return l;
        }

        private static Vec3 Books(LiquidBody l) => l.Book.Gravity + l.Book.Moving + l.Book.Fixed + l.Book.Ground + l.Book.Air + l.Book.Pushed + l.Book.Carried - l.Momentum();

        /// <summary>Water of one size falls into a tank with water of the other: the tank's level rises by what fell in, its floor bears both.</summary>
        [Theory]
        [InlineData(0.01, 0.004)]    // a glass into a pool
        [InlineData(0.004, 0.01)]    // a pool's into a glass
        public void WhatFallsInBecomesPartOfIt(double its, double fallen)
        {
            const double l = 0.12, w = 0.08, deep = 0.04, side = 0.04;
            var scene = Tank(l, w, 0.3);
            var floor = scene.Bodies[0];
            var pool = Water(its, Vec3.Zero, new Vec3(l, w, deep));
            var glass = Water(fallen, new Vec3(0.04, 0.02, 0.07), new Vec3(0.04 + side, 0.02 + side, 0.07 + side));
            double all = pool.TotalMass + glass.TotalMass, due = deep + side * side * side / (l * w), push = 0, high = 0, fastest = 0, most = 0, first = Energy(pool, glass);
            int count = pool.Count;
            for (int i = 1; i <= 2000; i++)
            {
                scene.Step(1e-3);
                LiquidBody.Meet(glass, pool, scene);
                foreach (var each in new[] { pool, glass })
                {
                    each.Step(scene, 1e-3);
                    each.ApplyForces();
                    fastest = Math.Max(fastest, each.Count > 0 ? each.LastMaxSpeed : 0);
                }

                if (i % 5 == 0) most = Math.Max(most, Energy(pool, glass));
                if (i <= 1500) continue;
                push += pool.LastForces.TryGetValue(floor, out var f) ? -f.Z / 500 : 0;
                high += 2 * Enumerable.Range(0, pool.Count).Average(k => pool.Position(k).Z) / 500;
            }

            double kg = pool.TotalMass + glass.TotalMass, off = (Books(pool) + Books(glass)).Length;
            _out.WriteLine($"{glass.Count} left of what fell, {count} -> {pool.Count} particles of {pool.Mass / (LiquidKind.Water.Density * its * its * its):0.000}, mass off by {kg / all - 1:0.0e0}, " +
                $"momentum by {off:0.0e0} N·s; {high * 1000:0.00} mm deep ({due * 1000:0.00}), {push:0.000} N on the floor ({all * G:0.000}), at most {fastest:0.00} m/s and {most / first - 1:0.0%} more energy than it began with");
            Assert.Equal(0, glass.Count);
            Assert.Equal(all, kg, 1e-12 * all);
            Assert.InRange(off, 0, 1e-3 * all);
            Assert.InRange(high / due, 0.98, 1.02);
            Assert.InRange(push / (all * G), 0.98, 1.02);
            Assert.InRange(pool.Mass / (LiquidKind.Water.Density * its * its * its), 0.97, 1.03);
            Assert.InRange(most / first, 0.9, 1.05);   // it is not thrown up: it only loses, but for the height a new particle is put at
        }

        /// <summary>
        /// Water in particles of 4 mm runs through a hole of 20 mm in the floor of its glass, 15 mm above a pool of 10 mm ones: the stream stands in the pool from soon
        /// after it starts. The glass empties as it does with no pool under it, no particle of the pool's size gets up into it, and the pool rises by what ran in.
        /// </summary>
        [Theory]
        [InlineData(0.055)]
        [InlineData(0.09)]
        public void AGlassEmptyingIntoAPoolRunsAsItDoesAlone(double at)
        {
            const double wide = 0.05, t = 0.004, hole = 0.02, l = 0.14, w = 0.1, deep = 0.04;
            (double[] Left, double High, double Pool) Run(bool pooled)
            {
                var scene = Tank(l, w, at - 0.005);
                void Slab(Vec3 size, Vec3 middle) => scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = middle + new Vec3(l / 2, w / 2, 0), IsStatic = true, Material = "glass" });
                double rim = (wide - hole) / 2;
                foreach (int s in new[] { -1, 1 })
                {
                    Slab(new Vec3(rim, wide, t), new Vec3(s * (hole + rim) / 2, 0, at + t / 2));   // the floor round the hole
                    Slab(new Vec3(hole, rim, t), new Vec3(0, s * (hole + rim) / 2, at + t / 2));
                    Slab(new Vec3(t, wide + 2 * t, 0.07), new Vec3(s * (wide + t) / 2, 0, at + 0.035));
                    Slab(new Vec3(wide, t, 0.07), new Vec3(0, s * (wide + t) / 2, at + 0.035));
                }

                var glass = Water(0.004, new Vec3((l - wide) / 2, (w - wide) / 2, at + t), new Vec3((l + wide) / 2, (w + wide) / 2, at + t + 0.048));
                var pool = pooled ? Water(0.01, Vec3.Zero, new Vec3(l, w, deep)) : new LiquidBody("none", LiquidKind.Water, 0.01);
                double all = glass.TotalMass, held = pool.TotalMass, high = 0;
                var left = new double[8];
                for (int i = 1; i <= 400; i++)
                {
                    scene.Step(1e-3);
                    if (pooled) LiquidBody.Meet(glass, pool, scene);
                    pool.Step(scene, 1e-3);
                    glass.Step(scene, 1e-3);
                    for (int k = 0; k < pool.Count; k++) high = Math.Max(high, pool.Position(k).Z);
                    if (i % 50 == 0) left[i / 50 - 1] = Enumerable.Range(0, glass.Count).Count(k => glass.Position(k).Z > at) * glass.Mass / all;
                }

                return (left, high, pooled ? (pool.TotalMass - held) / all : 0);
            }

            var alone = Run(false);
            var into = Run(true);
            _out.WriteLine($"left in the glass each 50 ms alone {string.Join(" ", alone.Left.Select(x => x.ToString("0.000")))}, over the pool {string.Join(" ", into.Left.Select(x => x.ToString("0.000")))}; the pool's particles got {into.High * 1000:0.0} mm up, {into.Pool:0.000} of it is the pool's");
            for (int i = 0; i < alone.Left.Length; i++) Assert.InRange(into.Left[i] - alone.Left[i], -0.02, 0.02);
            Assert.InRange(into.High, 0, at + t);   // (one in twelve splashes up into the hole itself, by as little as a glass a micron to the side)
            Assert.InRange(into.Pool + into.Left[7], 0.93, 1.0001);   // the rest is in the stream
        }

        private static double Energy(params LiquidBody[] each)
        {
            double e = 0;
            foreach (var l in each)
                for (int i = 0; i < l.Count; i++) e += l.Mass * (0.5 * l.Velocity(i).LengthSquared + G * l.Position(i).Z);
            return e;
        }

        /// <summary>A pane between them: neither has come into the other, however thin it is.</summary>
        [Fact]
        public void AcrossAPaneNeitherJoins()
        {
            const double l = 0.06, w = 0.04, thick = 0.001;
            var scene = Tank(2 * l + thick, w, 0.08);
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(thick, w, 0.08)), Position = new Vec3(l + thick / 2, w / 2, 0.04), IsStatic = true, Material = "glass" });
            var fine = Water(0.004, Vec3.Zero, new Vec3(l, w, 0.04));
            var coarse = Water(0.01, new Vec3(l + thick, 0, 0), new Vec3(2 * l + thick, w, 0.04));
            for (int i = 0; i < 200; i++)
            {
                scene.Step(1e-3);
                Assert.Equal((0.0, 0.0), LiquidBody.Meet(fine, coarse, scene));
                fine.Step(scene, 1e-3);
                coarse.Step(scene, 1e-3);
            }
        }

        /// <summary>A tank 120 × 80 mm inside with water 40 mm deep in particles of 8 mm, and over it 40 × 40 × 30 mm of another liquid's in particles of 3 mm.</summary>
        private static WorldPhysics Pour(string kind, double warm)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            void Slab(double x, double y, double z, double sx, double sy, double sz)
            {
                var b = w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "CAM");
                b.IsStatic = true;
            }

            Slab(0, 0, 0.001, 0.132, 0.092, 0.006);
            foreach (int s in new[] { -1, 1 })
            {
                Slab(s * 0.063, 0, 0.001, 0.006, 0.092, 0.2);
                Slab(0, s * 0.043, 0.001, 0.12, 0.006, 0.2);
            }

            void Liquid(string its, double z, double sx, double sy, double sz, double spacing, double t)
            {
                var l = w.AddBody("box", sx, sy, sz, new WorldPose { Z = z }, "PLA");
                l.Name = its;
                l.Parameters["liquid"] = its;
                l.Parameters["liquid.spacing"] = spacing.ToString(CultureInfo.InvariantCulture);
                l.Parameters["temperature"] = t.ToString(CultureInfo.InvariantCulture);
            }

            Liquid("water", 0.007, 0.12, 0.08, 0.04, 0.008, 20);
            Liquid(kind, 0.067, 0.04, 0.04, 0.03, 0.003, warm);
            return WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
        }

        [Theory]
        [InlineData(0.07, false)]    // held over it, or stood in it with its wall between
        [InlineData(0.05, true)]     // drawn on it: one liquid from the start
        public void AGlassByABasinKeepsItsOwnSize(double at, bool same)
        {
            var w = new WorldDocument();
            foreach (var (z, wide, deep) in new[] { (0.0, 0.3, 0.05), (at, 0.05, 0.05) })
            {
                var l = w.AddBody("box", wide, wide, deep, new WorldPose { Z = z }, "PLA");
                l.Parameters["liquid"] = "water";
            }

            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var (basin, glass) = (p.Liquids[0].Body, p.Liquids[1].Body);
            _out.WriteLine($"{glass.Count} particles of {glass.Spacing * 1000:0.0} mm by {basin.Count} of {basin.Spacing * 1000:0.0}");
            Assert.Equal(same, Math.Abs(basin.Spacing - glass.Spacing) < 1e-9);
            if (!same) Assert.InRange(glass.Count, p.LiquidParticles * 0.8, p.LiquidParticles * 1.25);
        }

        /// <summary>
        /// Two to four liquids of random kinds and sizes fall on one another in a tank. None is lost, and none gets energy from going over: by the first rule (each pair for
        /// itself, half in before it went) 21 of 24 such pours gained from 6 % up, and in one a particle put into a third liquid blew it apart.
        /// </summary>
        [Fact]
        public void RandomPoursKeepTheirMassAndMakeNoEnergy()
        {
            string[] kinds = { "water", "oil", "ethanol" };
            double sum = 0;
            const int runs = 12;
            for (int seed = 0; seed < runs; seed++)
            {
                var r = new Random(seed);
                double Between(double lo, double hi) => lo + (hi - lo) * r.NextDouble();
                double l = Between(0.08, 0.13), w = Between(0.06, 0.09), z = 0.007;
                var world = new WorldDocument();
                void Slab(double x, double y, double zz, double sx, double sy, double sz) => world.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = zz }, "CAM").IsStatic = true;
                Slab(0, 0, 0.001, l + 0.012, w + 0.012, 0.006);
                foreach (int s in new[] { -1, 1 })
                {
                    Slab(s * (l / 2 + 0.003), 0, 0.001, 0.006, w + 0.012, 0.4);
                    Slab(0, s * (w / 2 + 0.003), 0.001, l, 0.006, 0.4);
                }

                var said = new List<string>();
                int count = r.Next(2, 5);
                for (int k = 0; k < count; k++)
                {
                    double sx = k == 0 ? l : l * Between(0.3, 0.8), sy = k == 0 ? w : w * Between(0.3, 0.8), sz = Between(0.02, 0.04);
                    double spacing = Math.Min(Between(0.004, 0.009), Math.Min(sx, Math.Min(sy, sz)) / 3);
                    var each = world.AddBody("box", sx, sy, sz, new WorldPose { X = (l - sx) / 2 * Between(-1, 1), Y = (w - sy) / 2 * Between(-1, 1), Z = z }, "PLA");
                    each.Parameters["liquid"] = kinds[r.Next(kinds.Length)];
                    each.Parameters["liquid.spacing"] = spacing.ToString(CultureInfo.InvariantCulture);
                    said.Add($"{each.Parameters["liquid"]} {spacing * 1000:0.0}");
                    z += sz + Between(0.003, 0.02);
                }

                var p = WorldPhysics.Build(world, new ApproximateGeometry(world, PartLibrary.Default).GeometryOf, null);
                Dictionary<LiquidKind, double> Kinds() => p.Liquids.GroupBy(x => x.Body.Kind).ToDictionary(g => g.Key, g => g.Sum(x => x.Body.TotalMass));
                double All() => Energy(p.Liquids.Select(x => x.Body).ToArray()) - 0.007 * G * p.Liquids.Sum(x => x.Body.TotalMass);
                var had = Kinds();
                double first = All(), most = first;
                for (int i = 1; i <= 500; i++)
                {
                    p.Advance(1e-3, null);
                    if (i % 5 == 0) most = Math.Max(most, All());
                }

                var has = Kinds();
                double off = had.Max(x => Math.Abs(has[x.Key] / x.Value - 1));
                _out.WriteLine($"{seed}: {string.Join(", ", said)}: at most {most / first - 1:0.0%} more energy, mass off by {off:0.0e0}, {string.Join("+", p.Liquids.Select(x => x.Body.Count))} particles");
                Assert.InRange(off, 0, 1e-9);
                Assert.InRange(most / first, 1, 1.15);
                sum += most / first - 1;
            }

            Assert.InRange(sum / runs, 0, 0.03);
        }

        private static double High(LiquidBody l) => Enumerable.Range(0, l.Count).Average(i => l.Position(i).Z) - 0.007;

        [Fact]
        public void WarmWaterPouredIntoAPoolWarmsItByWhatItBrings()
        {
            var p = Pour("water", 60);
            LiquidBody pool = p.Liquids[0].Body, glass = p.Liquids[1].Body;
            double kg = pool.TotalMass + glass.TotalMass, due = (pool.TotalMass * 20 + glass.TotalMass * 60) / kg;
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            var books = p.MomentumBalance();
            double off = books.Media.Sum(m => Math.Abs(m.UnaccountedMass)), deep = 2 * High(pool), full = 0.04 + 0.04 * 0.04 * 0.03 / (0.12 * 0.08);
            _out.WriteLine($"{p.Liquids.Count} liquids, {glass.Count} particles left of what was poured; {p.Liquids[0].Temperature:0.00} °C ({due:0.00}), {deep * 1000:0.0} mm deep ({full * 1000:0.0}), mass off by {off / kg:0.0e0}");
            Assert.Equal(2, p.Liquids.Count);
            Assert.Equal(0, glass.Count);
            Assert.InRange(p.Liquids[0].Temperature, due - 0.3, due + 0.05);   // a little goes to the air and the tank
            Assert.InRange(deep / full, 0.97, 1.04);
            Assert.InRange(off / kg, 0, 1e-9);
        }

        [Fact]
        public void OilPouredOnAPoolStaysOnTheWater()
        {
            var p = Pour("oil", 20);
            var water = p.Liquids[0].Body;
            double kg = p.Liquids[1].Body.TotalMass, was = water.TotalMass;
            var told = new List<PhysicsEvent>();
            for (int i = 0; i < 3000; i++)
            {
                p.Advance(1e-3, null);
                told.AddRange(p.Scene.DrainEvents());
            }

            var oil = p.Liquids.Where(l => l.Body.Kind == LiquidKind.Find("oil")).Select(l => l.Body).ToList();
            var poured = oil[0];
            var on = oil.Single(l => l != poured);
            double low = High(water) * 2;
            _out.WriteLine($"{p.Liquids.Count} liquids: {poured.Count} particles left of the oil poured, {on.Count} of the water's size weigh {on.TotalMass / kg:0.0000} of it; their middle {High(on) * 1000:0.0} mm up, the water's {High(water) * 1000:0.0}");
            Assert.Equal(water.Spacing, on.Spacing, 12);
            Assert.Equal(kg, oil.Sum(l => l.TotalMass), 1e-12);
            Assert.InRange(was / water.TotalMass, 0.999, 1.001);
            Assert.InRange(poured.TotalMass / kg, 0, 0.02);
            Assert.InRange(High(on), 0.9 * low, 0.046);   // poured in particles of 8 mm it lies 39.8 mm up
            Assert.Equal(0.04, low, 0.003);
            Assert.DoesNotContain(told, e => e.Code == EventCodes.ModelLimit && e.English.Contains("push each other"));
        }
    }
}
