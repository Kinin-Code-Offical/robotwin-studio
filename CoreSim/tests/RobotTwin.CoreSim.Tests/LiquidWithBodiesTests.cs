using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sivi-govde] [agdali-cozum] A liquid and what moves in it are solved together, and a thick one sticks to its walls with all it loses to them.</summary>
    public class LiquidWithBodiesTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidWithBodiesTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A thick liquid sinks between two plates under its own weight: how fast is known from its viscosity alone (the ends of a slab that long are open), and the
        /// plates bear all of its weight. Each step's drag was one pass over the neighbours, what one took of another lost on the way: honey ran up to five times too fast.
        /// </summary>
        [Theory]
        [InlineData("honey", 3.0, 1e-3)]
        [InlineData("honey", 3.0, 3e-3)]
        [InlineData("glycerol", 2.0, 1e-3)]
        [InlineData("oil", 1.5, 1e-3)]
        public void AThickLiquidSinksBetweenPlatesAsItsViscosityLets(string name, double gapMm, double dt)
        {
            var kind = LiquidKind.Find(name)!;
            double H = gapMm * 1e-3, s = H / 6, W = 14 * s, L = 12 * s, nu = kind.KinematicViscosity, t = 0.005;
            var scene = new PhysicsScene { GroundEnabled = false };
            void Plate(Vec3 at, Vec3 size) => scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = at, IsStatic = true, Material = "glass" });
            foreach (int side in new[] { -1, 1 })
            {
                Plate(new Vec3(side * (H + t) / 2, 0, 0), new Vec3(t, W + 2 * t, 6 * L));
                Plate(new Vec3(0, side * (W + t) / 2, 0), new Vec3(H, t, 6 * L));
            }

            var liquid = new LiquidBody("w", kind, s) { SleepEnabled = false, MaxStep = dt, SurfaceTensionFactor = 0 };   // (its surface would hold a slab this small)
            liquid.Add(LiquidBody.Lattice(new Vec3(-H / 2, -W / 2, -L / 2), new Vec3(H / 2, W / 2, L / 2), s, _ => true));
            double Middle() => Enumerable.Range(0, liquid.Count).Average(i => liquid.Position(i).Z);
            int steps = (int)Math.Round(0.024 / dt);
            double from = 0, borne = 0;
            for (int i = 1; i <= steps; i++)
            {
                if (i == steps / 2 + 1) from = Middle();
                liquid.Step(scene, dt);
                if (i > steps / 2) borne -= liquid.LastForces.Values.Sum(f => f.Z) / (steps - steps / 2);
            }

            double t1 = steps / 2 * dt, t2 = steps * dt, speed = (from - Middle()) / (t2 - t1), theory = 0;
            for (int a = 1; a < 60; a += 2)
                for (int b = 1; b < 60; b += 2)
                {
                    double k = nu * Math.PI * Math.PI * (a * a / H / H + b * b / W / W);
                    theory += 64 / Math.Pow(Math.PI, 4) / (a * a * b * b) * 9.81 / k * (1 - (Math.Exp(-k * t1) - Math.Exp(-k * t2)) / (k * (t2 - t1)));
                }

            double weight = liquid.TotalMass * 9.81;
            _out.WriteLine($"{name} in a {gapMm:0.0} mm gap, {dt * 1e3:0} ms a step: {speed * 1e3:0.00} mm/s (theory {theory * 1e3:0.00}), the plates bear {borne / weight:0.00} of its weight");
            if (dt == 1e-3) ValidationRecord.Row("liq.sinks-" + name, theory * 1e3, speed * 1e3, "mm/s", 1, 1);
            Assert.InRange(speed / theory, 0.85, 1.15);
            if (t1 > H * H / (4 * nu)) Assert.InRange(borne / weight, 0.95, 1.05);
        }

        /// <summary>
        /// A cup comes down on the table and its liquid with it: nothing throws the liquid back up. The walls had gone on through the table for a step, and coming back they
        /// threw it out up to four times as fast as it had come. And the cup comes down as fast as it falls ([inis-adimi]): its liquid, going ahead of it by three steps, pressed
        /// it onto the table before it had met it.
        /// </summary>
        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(0)]
        [InlineData(4)]
        [InlineData(8)]
        [InlineData(11)]
        [InlineData(15)]
        public void ADroppedCupsLiquidIsNotThrownUp(int seed)
        {
            var r = new Random(9100 + seed);
            double U(double lo, double hi) => lo + (hi - lo) * r.NextDouble();
            string Of(params string[] of) => of[r.Next(of.Length)];
            string Text(double v) => v.ToString(CultureInfo.InvariantCulture);
            var w = new WorldDocument();
            w.AddBody("box", 0.5, 0.5, 0.02, new WorldPose(), "CAM").IsStatic = true;
            bool square = r.Next(2) == 0;
            double half = U(0.018, 0.045), wall = U(0.001, 0.003), high = U(0.06, 0.12), deep = U(0.3, 0.7) * (high - 0.004), over = U(0.005, 0.06);
            string material = Of("PLA", "ALÜMİNYUM", "CAM"), kind = Of("water", "water", "oil", "ethanol", "glycerol", "honey");
            var vessel = w.AddBody(square ? "box" : "cylinder", 2 * half, 2 * half, high, new WorldPose { Z = 0.02 + over }, material);
            if (square) (vessel.Parameters["shell"], vessel.Parameters["wall"]) = ("true", Text(wall));
            else (vessel.Parameters["tube.wall"], vessel.Parameters["tube.bottom"]) = (Text(wall), Text(wall));
            double inner = 2 * (half - wall) - 6e-4;
            w.AddBody(square ? "box" : "cylinder", inner, inner, deep, new WorldPose { Z = 0.02 + over + wall + 3e-4 }, "PLA").Parameters["liquid"] = kind;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var liquid = p.Liquids.Single().Body;
            double lands = Math.Sqrt(2 * 9.81 * over), up = double.MinValue, down = 0;
            for (int i = 0; i < 200; i++)
            {
                p.Advance(1e-3, null);
                up = Math.Max(up, Enumerable.Range(0, liquid.Count).Average(k => liquid.Velocity(k).Z));
                down = Math.Max(down, p.Scene.Bodies.Where(b => !b.IsStatic).Max(b => -b.Velocity.Z));
            }

            _out.WriteLine($"{seed}: {material}, {kind} {liquid.TotalMass * 1e3:0} g, let go {over * 1e3:0} mm over the table: comes down at {down:0.000} m/s ({lands:0.000} by its fall), goes up at {Math.Max(0, up):0.000} m/s");
            Assert.InRange(up, -1, 0.2 * lands);   // (a glass cup itself bounces at up to half)
            Assert.InRange(down, 0.95 * lands - 0.01, 1.02 * lands + 0.01);   // (one step of falling)
        }

        /// <summary>
        /// [altinda-ezilen] A block sinks to the floor of a glass of water, and nobody gives it or its water any energy on the way. What was caught under it crept out to its edge and
        /// was put up beside it in one step, into the water that stood there, which was thrown apart: up to 43 % of all the energy in the glass out of nothing, and water at 12 m/s.
        /// Now what it presses together makes way without speed: at most 0.44 % in 36 glasses, as the block enters the water. [render-patlama] As a precise render solves it nothing was let go so: 86 % and 16 m/s.
        /// </summary>
        [Theory]
        [InlineData("box", 0.030, 0.024, 0.0108, 0.0086, false)]
        [InlineData("cylinder", 0.036, 0.034, 0.0130, 0.0104, false)]
        [InlineData("cylinder", 0.036, 0.034, 0.0270, 0.0162, false)]
        [InlineData("box", 0.036, 0.034, 0.0270, 0.0162, false)]
        [InlineData("box", 0.044, 0.044, 0.0242, 0.0242, false)]
        [InlineData("box", 0.044, 0.044, 0.0330, 0.0198, false)]
        [InlineData("box", 0.030, 0.024, 0.0108, 0.0086, true)]
        [InlineData("cylinder", 0.036, 0.034, 0.0130, 0.0104, true)]
        [InlineData("cylinder", 0.036, 0.034, 0.0270, 0.0162, true)]
        [InlineData("box", 0.036, 0.034, 0.0270, 0.0162, true)]
        [InlineData("box", 0.044, 0.044, 0.0242, 0.0242, true)]
        [InlineData("box", 0.044, 0.044, 0.0330, 0.0198, true)]
        public void WhatSinksToTheFloorThrowsNoWaterUp(string shape, double bore, double deep, double side, double tall, bool precise)
        {
            static string Text(double v) => v.ToString(CultureInfo.InvariantCulture);
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var glass = w.AddBody("cylinder", 2 * bore + 0.006, 2 * bore + 0.006, deep + 0.045, new WorldPose(), "CAM");
            glass.IsStatic = true;
            (glass.Parameters["tube.wall"], glass.Parameters["tube.bottom"]) = ("0.003", "0.005");
            var water = w.AddBody("cylinder", 2 * bore - 0.0006, 2 * bore - 0.0006, deep, new WorldPose { Z = 0.0053 }, "PLA");
            (water.Parameters["liquid"], water.Parameters["liquid.spacing"]) = ("water", Text(Math.Round(bore / 9, 4)));
            w.AddBody(shape, side, side, tall, new WorldPose { X = 0.1 * bore, Z = deep + 0.02 }, "steel").MassKg = 1800 * side * side * tall * (shape == "box" ? 1 : Math.PI / 4);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null, precise ? new AnalysisSettings { Accuracy = AccuracyPreset.Fast }.LiquidQuality : null);
            var liquid = p.Liquids.Single().Body;
            var before = new Queue<double>();
            double first = 0, given = 0, fastest = 0;
            for (int i = 1; i <= 400; i++)
            {
                p.Advance(1e-3, null);
                double all = p.Scene.KineticEnergy() + p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass * 9.81 * b.Position.Z), quickest = 0;
                for (int k = 0; k < liquid.Count; k++)
                {
                    double v2 = liquid.Velocity(k).LengthSquared;
                    all += liquid.Mass * (v2 / 2 + 9.81 * liquid.Position(k).Z);
                    quickest = Math.Max(quickest, v2);
                }

                if (i == 1) first = all;
                if (i > 60) fastest = Math.Max(fastest, Math.Sqrt(quickest));
                before.Enqueue(all);
                if (before.Count > 10) given = Math.Max(given, all - before.Dequeue());
            }

            _out.WriteLine($"{shape} {side * 1e3:0}x{tall * 1e3:0} mm in {deep * 1e3:0} mm of water: at most {given * 1e6:0} µJ of {first * 1e6:0} more within 10 ms, water at up to {fastest:0.00} m/s");
            Assert.InRange(given / first, 0, 0.01);
            Assert.InRange(fastest, 0, 2);
        }

        /// <summary>
        /// [ilk-temas] A glass that stands from the start bears its water from the first step on. The liquids are stepped before the bodies, so the run began with no contact
        /// known: the glass was taken to fall with its water, which shook up and down for 25 ms, and a render's first load on the glass was a third too large.
        /// </summary>
        [Theory]
        [InlineData("the ground")]
        [InlineData("a table")]
        [InlineData("a tray on the ground")]
        public void AGlassThatStandsBearsItsWaterFromTheFirstStep(string on)
        {
            var w = new WorldDocument();
            double z = on == "the ground" ? 0 : 0.01;
            if (z > 0) w.AddBody("box", 0.12, 0.12, z, new WorldPose(), "AHŞAP").IsStatic = on == "a table";
            var glass = w.AddBody("cylinder", 0.05, 0.05, 0.05, new WorldPose { Z = z }, "CAM");
            (glass.Parameters["tube.wall"], glass.Parameters["tube.bottom"]) = ("0.003", "0.004");
            w.AddBody("cylinder", 0.044, 0.044, 0.03, new WorldPose { Z = z + 0.004 }, "PLA").Parameters["liquid"] = "water";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null, new WorldPhysics.LiquidQuality { Particles = 3000 });
            var water = p.Liquids.Single().Body;
            double weight = water.TotalMass * 9.81, least = double.MaxValue, most = 0;
            for (int i = 0; i < 30; i++)
            {
                p.Advance(1e-3, null);
                double borne = -water.LastForces.Values.Sum(f => f.Z) / weight;
                (least, most) = (Math.Min(least, borne), Math.Max(most, borne));
            }

            _out.WriteLine($"on {on}: {water.Count} particles, the glass bears {least:0.000} to {most:0.000} of their weight");
            Assert.InRange(least, 0.7, 1);
            Assert.InRange(most, 1, 1.15);
        }

        /// <summary>A light box of honey pushed along the table drags its honey with it and stops: it was thrown off, the honey's hold on its walls taken for a wall's that stands still.</summary>
        [Theory]
        [InlineData(1e-3)]
        [InlineData(3e-3)]
        public void APushedBoxOfHoneyStopsWithIt(double longest)
        {
            var scene = new PhysicsScene { GroundEnabled = true };
            const double wide = 0.06, high = 0.05, wall = 0.0016, deep = 0.03, density = 1240;
            var parts = new System.Collections.Generic.List<SceneBody>();
            SceneBody Part(Vec3 at, Vec3 size)
            {
                double m = density * size.X * size.Y * size.Z;
                var body = scene.AddBody(new SceneBody
                {
                    Shape = CollisionShape.Box(size), Position = at, Mass = m, Material = "pla", Velocity = new Vec3(0.18, 0, 0),
                    Inertia = new Vec3(size.Y * size.Y + size.Z * size.Z, size.X * size.X + size.Z * size.Z, size.X * size.X + size.Y * size.Y) * (m / 12),
                });
                if (parts.Count > 0) scene.AddJoint(JointKind.Fixed, parts[0], body, at, Vec3.UnitZ).Weld = true;
                parts.Add(body);
                return body;
            }

            var floor = Part(new Vec3(0, 0, wall / 2), new Vec3(wide, wide, wall));
            foreach (int side in new[] { -1, 1 })
            {
                Part(new Vec3(side * (wide - wall) / 2, 0, wall + high / 2), new Vec3(wall, wide, high));
                Part(new Vec3(0, side * (wide - wall) / 2, wall + high / 2), new Vec3(wide - 2 * wall, wall, high));
            }

            var honey = new LiquidBody("w", LiquidKind.Find("honey")!, 0.004) { SleepEnabled = false, MaxStep = longest };
            double inner = wide / 2 - wall;
            honey.Add(LiquidBody.Lattice(new Vec3(-inner, -inner, wall), new Vec3(inner, inner, wall + deep), honey.Spacing, _ => true));
            double box = parts.Sum(b => b.Mass), fastest = 0;
            for (int i = 0; i < 200; i++)
            {
                honey.Step(scene, 1e-3);
                honey.ApplyForces();
                scene.Step(1e-3);
                fastest = Math.Max(fastest, floor.Velocity.Length);
            }

            _out.WriteLine($"{box * 1e3:0} g of box, {honey.TotalMass * 1e3:0} g of honey, {longest * 1e3:0} ms at most: at most {fastest:0.000} m/s, {floor.Velocity.Length * 1e3:0.00} mm/s at the end, {floor.Position.X * 1e3:0.0} mm along");
            Assert.True(honey.TotalMass > 3 * box);
            Assert.InRange(fastest, 0, 0.18);
            Assert.InRange(floor.Velocity.Length, 0, 1e-3);
            Assert.InRange(floor.Position.X, 0, 0.18 * 0.18 / (2 * 0.2 * 9.81));   // (no further than by itself on a smooth table)
        }
    }
}
