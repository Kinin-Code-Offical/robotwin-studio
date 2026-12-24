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
    /// [yuzen-titreme] A body that speeds up takes water with it. Told of that a step late, a body as light as that water was shaken by its own pushes: a thin cup was
    /// thrown off its table by the water standing in it, and a float never lay still.
    /// </summary>
    public class WaterTakenAlongTests
    {
        private readonly ITestOutputHelper _out;

        public WaterTakenAlongTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        [Theory]
        [InlineData(1.2, 50)]   // 42 g of cup, 176 g of water
        [InlineData(0.4, 80)]   // 26 g of cup, 295 g of water
        public void AThinCupStandsWithItsWater(double wallMm, double deepMm)
        {
            var w = new WorldDocument();
            w.AddBody("box", 0.3, 0.3, 0.02, new WorldPose(), "CAM").IsStatic = true;
            double wall = wallMm * 1e-3, inner = 2 * (0.035 - wall) - 6e-4;
            var cup = w.AddBody("cylinder", 0.07, 0.07, deepMm * 1e-3 + 0.03, new WorldPose { Z = 0.0201 }, "PLA");
            cup.Parameters["tube.wall"] = wall.ToString(CultureInfo.InvariantCulture);
            cup.Parameters["tube.bottom"] = "0.003";
            w.AddBody("cylinder", inner, inner, deepMm * 1e-3, new WorldPose { Z = 0.0234 }, "PLA").Parameters["liquid"] = "water";
            var p = Build(w);
            var body = p.Scene.FindBody(cup.Id)!;
            var home = body.Position;
            double fastest = 0, standing = 0;
            for (int i = 0; i < 300; i++)
            {
                p.Advance(1e-3, null);
                fastest = Math.Max(fastest, body.Velocity.Length);
                if (i >= 50) standing = Math.Max(standing, body.Velocity.Length);
            }

            double weight = p.Liquids.Single().Body.TotalMass;
            _out.WriteLine($"{body.Mass * 1e3:0} g of cup, {weight * 1e3:0} g of water: at most {fastest * 1e3:0.0} mm/s on its way down, {standing * 1e3:0.00} mm/s standing, {(body.Position - home).Length * 1e3:0.00} mm from where it stood");
            Assert.True(weight > 3 * body.Mass);
            Assert.InRange(fastest, 0, Math.Sqrt(2 * 9.81 * 1e-4));   // it is let go a tenth of a millimetre over the table
            Assert.InRange(standing, 0, 1e-3);
            Assert.InRange((body.Position - home).Length, 0, 1.2e-4);
        }

        /// <summary>[bosalan-sivi] Water that has all been taken away pushes nothing: its last push stayed on the plate it had stood on for ever.</summary>
        [Fact]
        public void WaterThatIsGonePushesNoMore()
        {
            const double side = 0.03, spacing = 0.005;
            var scene = new PhysicsScene { GroundEnabled = false, Gravity = new Vec3(0, 0, -9.81) };
            scene.AddBody(new SceneBody { IsStatic = true, Shape = CollisionShape.Box(new Vec3(1, 1, 0.01)), Position = new Vec3(0, 0, -0.016) });
            var plate = scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(side, side, 0.01)), Position = new Vec3(0, 0, -0.005), Mass = 0.02, Inertia = new Vec3(1e-5, 1e-5, 1e-5) });
            var water = new LiquidBody("w", LiquidKind.Water, spacing) { SleepEnabled = false };
            water.Add(LiquidBody.Lattice(new Vec3(-side / 2, -side / 2, 0), new Vec3(side / 2 + 1e-9, side / 2 + 1e-9, 0.02), spacing, _ => true));
            for (int i = 0; i < 40; i++)
            {
                water.Step(scene, 1e-3);
                water.ApplyForces();
                scene.Step(1e-3);
            }

            Assert.True(water.LastForces[plate].Z < -0.02);
            Assert.Equal(water.Count, water.Take(new Vec3(0, 0, 0.01), 0.1, 100000, 9.81, out _));
            Assert.Equal(0, water.Count);
            water.Step(scene, 1e-3);
            Assert.Empty(water.LastForces);
        }

        /// <summary>[hf-lab] Any vessel, whatever its wall and what is in it, let go on a table or just over it, stays there: 7 of 18 were thrown off at hundreds of metres a second.</summary>
        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(5)]
        [InlineData(9)]
        [InlineData(13)]
        [InlineData(16)]
        public void RandomVesselsStandWithWhatIsInThem(int seed)
        {
            var r = new Random(7700 + seed);
            double U(double lo, double hi) => lo + (hi - lo) * r.NextDouble();
            string Of(params string[] of) => of[r.Next(of.Length)];
            string Text(double v) => v.ToString(CultureInfo.InvariantCulture);
            var w = new WorldDocument();
            w.AddBody("box", 0.5, 0.5, 0.02, new WorldPose(), "CAM").IsStatic = true;
            bool square = r.Next(2) == 0;
            double half = U(0.018, 0.05), wall = U(0.0004, 0.003), high = U(0.05, 0.12), deep = U(0.25, 0.85) * (high - 0.004), over = r.Next(3) == 0 ? U(0.005, 0.03) : 0.0001;
            string material = Of("PLA", "PLA", "ALÜMİNYUM", "CAM"), kind = Of("water", "water", "oil", "ethanol", "glycerol", "honey");
            var vessel = w.AddBody(square ? "box" : "cylinder", 2 * half, 2 * half, high, new WorldPose { Z = 0.02 + over }, material);
            if (square) (vessel.Parameters["shell"], vessel.Parameters["wall"]) = ("true", Text(wall));
            else (vessel.Parameters["tube.wall"], vessel.Parameters["tube.bottom"]) = (Text(wall), Text(wall));
            double inner = 2 * (half - wall) - 6e-4;
            w.AddBody(square ? "box" : "cylinder", inner, inner, deep, new WorldPose { Z = 0.02 + over + wall + 3e-4 }, "PLA").Parameters["liquid"] = kind;
            var p = Build(w);
            var body = p.Scene.FindBody(vessel.Id)!;
            var home = body.Position;
            double fastest = 0, atEnd = 0;
            for (int i = 0; i < 400; i++)
            {
                p.Advance(1e-3, null);
                fastest = Math.Max(fastest, body.Velocity.Length);
                if (i >= 300) atEnd += body.Velocity.Length / 100;
            }

            double lands = Math.Sqrt(2 * 9.81 * over);
            _out.WriteLine($"{seed}: {material} {2e3 * half:0} × {high * 1e3:0} mm, wall {wall * 1e3:0.0} mm, {kind} {deep * 1e3:0} mm ({p.Liquids.Single().Body.TotalMass * 1e3:0} g), let go {over * 1e3:0.0} mm over the table: at most {fastest:0.000} m/s, {atEnd * 1e3:0.0} mm/s at the end");
            Assert.InRange(fastest, 0, 1.2 * lands + 0.05);
            Assert.InRange(atEnd, 0, 0.015);
            Assert.InRange(new Vec3(body.Position.X - home.X, body.Position.Y - home.Y, 0).Length, 0, 0.002);
        }

        [Theory]
        [InlineData(0.1)]
        [InlineData(0.5)]
        public void AFloatIsNotShakenByItsOwnWater(double share)
        {
            const double L = 0.09, D = 0.045, H = 0.1, t = 0.006, a = 0.04, high = 0.02;
            var w = new WorldDocument();
            void Plate(double x, double y, double sx, double sy, double sz) => w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y }, "CAM").IsStatic = true;
            Plate(0, 0, L + 2 * t, L + 2 * t, t);
            foreach (int s in new[] { -1, 1 })
            {
                Plate(s * (L + t) / 2, 0, t, L + 2 * t, H);
                Plate(0, s * (L + t) / 2, L, t, H);
            }

            w.AddBody("box", L, L, D, new WorldPose { Z = t }, "PLA").Parameters["liquid"] = "water";
            var box = w.AddBody("box", a, a, high, new WorldPose { Z = t + D + 0.002 }, "PLA");
            box.MassKg = share * LiquidKind.Water.Density * a * a * high;
            var p = Build(w);
            var body = p.Scene.FindBody(box.Id)!;
            for (int i = 0; i < 800; i++) p.Advance(1e-3, null);
            double shaken = 0, at = 0;
            for (int i = 0; i < 400; i++)
            {
                var had = body.Velocity;
                p.Advance(1e-3, null);
                shaken += (body.Velocity - had).LengthSquared / 400;
                at += body.Position.Z / 400;
            }

            double level = t + D + share * high * a * a / (L * L), floats = level - share * high + high / 2;   // its centre where it displaces its own mass
            _out.WriteLine($"{share:0%} of water's density: speeds up by {Math.Sqrt(shaken) / 1e-3 / 9.81:0.000} g from step to step, floats {(at - floats) * 1e3:+0.00;-0.00} mm from where Archimedes says");
            Assert.InRange(Math.Sqrt(shaken) / 1e-3, 0, 0.25 * 9.81);
            Assert.InRange(at - floats, -0.0015, 0.0006);
        }

        [Theory]
        [InlineData(false, 1)]
        [InlineData(true, 1)]
        [InlineData(true, 3)]    // [sivi-adim] the water stepped once for three of the bodies' steps: they get what it gave, no more
        [InlineData(false, 0)]   // and for one to four of them, by turns
        public void WhatIsHeldBackIsGivenInFull(bool welded, int every)
        {
            const double L = 0.06, D = 0.04;
            var scene = new PhysicsScene { GroundEnabled = false };
            scene.AddBody(new SceneBody { IsStatic = true, Shape = CollisionShape.Box(new Vec3(0.2, 0.2, 0.01)), Position = new Vec3(0, 0, -0.005) });
            foreach (int s in new[] { -1, 1 })
            {
                scene.AddBody(new SceneBody { IsStatic = true, Shape = CollisionShape.Box(new Vec3(0.01, 0.1, 0.12)), Position = new Vec3(s * (L / 2 + 0.005), 0, 0.06) });
                scene.AddBody(new SceneBody { IsStatic = true, Shape = CollisionShape.Box(new Vec3(L, 0.01, 0.12)), Position = new Vec3(0, s * (L / 2 + 0.005), 0.06) });
            }

            var parts = new List<SceneBody> { scene.AddBody(Part(0.03, 0.012, D + 0.008, 0.004)) };
            if (welded)
            {
                parts.Add(scene.AddBody(Part(0.02, 0.006, D + 0.017, 0.002)));
                scene.AddJoint(new SceneJoint("W", JointKind.Fixed, parts[0], parts[1], new Vec3(0, 0, D + 0.014), Vec3.UnitZ) { Weld = true });
            }

            SceneBody Part(double wide, double high, double z, double mass) => new SceneBody
            {
                Shape = CollisionShape.Box(new Vec3(wide, wide, high)), Position = new Vec3(0, 0, z), Mass = mass,
                Inertia = new Vec3(wide * wide + high * high, wide * wide + high * high, 2 * wide * wide) * (mass / 12), Velocity = new Vec3(0, 0, -0.5),
            };

            var water = new LiquidBody("w", LiquidKind.Water, 0.005) { SleepEnabled = false };
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, 0), new Vec3(L / 2 + 1e-9, L / 2 + 1e-9, D + 1e-9), 0.005, _ => true));
            var pushes = new LiquidPushes();
            var all = new List<LiquidBody> { water };
            var start = parts.Aggregate(Vec3.Zero, (sum, b) => sum + b.Velocity * b.Mass);
            double mass = parts.Sum(b => b.Mass), off = 0, most = 0;
            for (int i = 1; i <= 400; i++)
            {
                if (water.Ahead <= 0) water.Step(scene, 1e-3 * (every > 0 ? every : 1 + i / 7 % 4));
                pushes.Apply(all, scene, 1e-3);
                scene.Step(1e-3);
                var now = parts.Aggregate(Vec3.Zero, (sum, b) => sum + b.Velocity * b.Mass);
                // what they gained is gravity's and the water's, but for what is still owed them
                off = Math.Max(off, (now - start - scene.Gravity * (mass * i * 1e-3) + water.Book.Moving + pushes.Owed(all)).Length);
                most = Math.Max(most, water.Book.Moving.Length);
            }

            _out.WriteLine($"{(welded ? "two parts welded" : "one part")}, water every {every}: off by {off:0.0e0} of {most:0.0e0} N·s; owed at the end {pushes.Owed(all).Length:0.0e0}");
            Assert.True(most > 1e-3);
            Assert.InRange(off, 0, 1e-9);
            Assert.InRange(pushes.Owed(all).Length, 0, 0.02 * most);
        }
    }
}
