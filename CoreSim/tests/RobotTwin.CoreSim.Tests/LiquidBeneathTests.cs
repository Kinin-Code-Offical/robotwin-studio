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
    /// <summary>[dipte-kaldirma] What lies on the floor under a liquid has the liquid's pressure under it too, in a gap none of its particles gets into.</summary>
    public class LiquidBeneathTests
    {
        private const double Water = 998.2, Side = 0.072, Floor = 0.005;
        private readonly ITestOutputHelper _out;

        public LiquidBeneathTests(ITestOutputHelper output) => _out = output;

        private static string Text(double v) => v.ToString(CultureInfo.InvariantCulture);

        /// <summary>A glass tank with a floor of its own or, of the pieces given, one with a hole or a seam in it.</summary>
        private static WorldDocument Tank(double wide = Side, double across = Side, params (double X, double Y, double Wide, double Across)[] floor) => Tank(0.08, wide, across, floor);

        private static WorldDocument Tank(double high, double wide, double across, params (double X, double Y, double Wide, double Across)[] floor)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            void Plate(double x, double y, double z, double sx, double sy, double sz) => w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "CAM").IsStatic = true;
            if (floor.Length == 0) floor = new[] { (0.0, 0.0, wide + 0.02, across + 0.02) };
            foreach (var f in floor) Plate(f.X, f.Y, 0, f.Wide, f.Across, Floor);
            foreach (int side in new[] { -1, 1 })
            {
                Plate(side * (wide / 2 + 0.005), 0, Floor, 0.01, across + 0.02, high);
                Plate(0, side * (across / 2 + 0.005), Floor, wide, 0.01, high);
            }

            return w;
        }

        private static void Pour(WorldDocument w, double x, double wide, double across, double deep)
        {
            var water = w.AddBody("box", wide - 0.0006, across - 0.0006, deep, new WorldPose { X = x, Z = Floor + 0.0003 }, "PLA");
            (water.Parameters["liquid"], water.Parameters["liquid.spacing"]) = ("water", Text(0.0045));
        }

        /// <summary>The world as it runs live or, [render-kaldirma], as a precise render solves it: to a tolerance, in short steps.</summary>
        private static WorldPhysics Build(WorldDocument w, bool precise = false) =>
            WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null, precise ? new AnalysisSettings { Accuracy = AccuracyPreset.Fast }.LiquidQuality : null);

        /// <summary>
        /// [bilye-yuruyor] A steel ball let go rolling in a glass of still water comes to rest: what presses it goes through its middle and turns it no way. The gap under it was kept by the ball
        /// itself, turned with it and pressed it from behind, so that balls went about for ever at 5 to 16 cm/s. In a glass that stands fast and in one that may go.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABallRollingInStillWaterComesToRest(bool fast)
        {
            const double inner = 0.027, wall = 0.003, ball = 0.0136, density = 4800;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var glass = w.AddBody("cylinder", 2 * (inner + wall), 2 * (inner + wall), 0.08, new WorldPose(), "CAM");
            glass.IsStatic = fast;
            glass.MassKg = 0.15;
            (glass.Parameters["tube.wall"], glass.Parameters["tube.bottom"]) = (Text(wall), Text(Floor));
            var poured = w.AddBody("cylinder", 2 * inner - 0.0006, 2 * inner - 0.0006, 0.03, new WorldPose { Z = Floor + 0.0003 }, "PLA");
            (poured.Parameters["liquid"], poured.Parameters["liquid.spacing"]) = ("water", Text(0.003));
            var steel = w.AddBody("sphere", ball, ball, ball, new WorldPose { X = -0.008, Z = Floor }, "steel");
            steel.MassKg = density * Math.PI / 6 * ball * ball * ball;
            var p = Build(w);
            var liquid = p.Liquids.Single().Body;
            var rolls = p.Scene.Bodies.Where(b => !b.IsStatic).OrderBy(b => b.Mass).First();
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            (rolls.Velocity, rolls.AngularVelocity) = (new Vec3(0.05, 0, 0), new Vec3(0, 0.05 / (ball / 2), 0));
            double turned = 0, went = 0;
            for (int i = 0; i < 1500; i++)
            {
                p.Advance(1e-3, null);
                // how it is turned the way it rolls, by its weight at its radius
                var v = new Vec3(rolls.Velocity.X, rolls.Velocity.Y, 0);
                if (i < 200 && liquid.LastTorques.TryGetValue(rolls, out var t)) turned += t.Dot(Vec3.UnitZ.Cross(v.Normalized())) / (rolls.Mass * 9.81 * ball / 2) / 200;
                if (i >= 1000) went += v.Length / 500;
            }

            _out.WriteLine($"{(fast ? "fixed" : "free")} glass: the water turns the ball on by {turned:0.0000} of its weight at its radius; a second later it goes at {went * 1000:0.00} mm/s");
            Assert.InRange(turned, -0.02, 0.002);
            Assert.InRange(went, 0, 0.004);
        }

        /// <summary>The liquid's push on each body, upwards, over the steps after it has settled.</summary>
        private static Dictionary<SceneBody, double> Pushes(WorldPhysics p, int settles, int steps)
        {
            var pushes = p.Scene.Bodies.ToDictionary(b => b, _ => 0.0);
            var liquid = p.Liquids.Single().Body;
            for (int i = 1; i <= steps; i++)
            {
                p.Advance(1e-3, null);
                if (i <= settles) continue;
                foreach (var b in p.Scene.Bodies)
                    if (liquid.LastForces.TryGetValue(b, out var f)) pushes[b] += f.Z / (steps - settles);
            }

            return pushes;
        }

        /// <summary>
        /// A body that lies on the floor of a tank bears on it with its weight less that of the water it displaces (Archimedes). No particle gets into the gap under it, and nothing
        /// pushed it from below: a stone block bore on the floor with one and a half times its weight, a plate of 6 mm with four times. The floor and the walls together still
        /// bear the water and what the body lost. [render-ilik] A precise render found each particle's pressure a fifth of the tank's off, and the lift by where the body stood: the
        /// cylinder bore 0.49 to 0.63 of its weight at five places within one spacing. As the running world does it, 0.58 to 0.60.
        /// </summary>
        [Theory]
        [InlineData("box", 0.030, 0.020, false, "liq.on-the-floor")]
        [InlineData("cylinder", 0.030, 0.020, false, null)]
        [InlineData("box", 0.040, 0.006, false, null)]
        [InlineData("box", 0.030, 0.020, true, null)]
        [InlineData("cylinder", 0.030, 0.020, true, null)]
        public void WhatLiesOnTheFloorBearsItsWeightLessTheWaterItDisplaces(string shape, double side, double tall, bool precise, string? row)
        {
            const double density = 2500;
            var w = Tank();
            Pour(w, 0, Side, Side, 0.036);
            double volume = side * side * tall * (shape == "box" ? 1 : Math.PI / 4);
            w.AddBody(shape, side, side, tall, new WorldPose { Z = Floor + 0.0001 }, "steel").MassKg = density * volume;
            var p = Build(w, precise);
            var body = p.Scene.Bodies.Single(b => !b.IsStatic);
            var pushes = Pushes(p, 300, 700);
            double load = 1 - pushes[body] / (body.Mass * 9.81), theory = 1 - Water / density, all = -pushes.Values.Sum() / (p.Liquids.Single().Body.TotalMass * 9.81);
            _out.WriteLine($"{shape} {side * 1e3:0}x{tall * 1e3:0} mm{(precise ? ", precise" : "")}: bears on the floor with {load:0.000} of its weight, {theory:0.000} by Archimedes; all the bodies bear {all:0.000} of the water's weight");
            double off = precise ? 0.04 : 0.1;
            Assert.InRange(load, theory - off, theory + off);
            Assert.InRange(all, 0.98, 1.02);
            if (row != null) ValidationRecord.Row(row, theory, load, "", 3);
        }

        /// <summary>
        /// [dip-basinci] [dip-alani] The deeper it lies the more each part in a hundred of the pressure under it counts: a plate of 6 mm under 15 cm of water has 4 % more under it than over it,
        /// and was lifted by 0.45 and 0.30 of what it displaces, by where in the tank it lay.
        /// </summary>
        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(0, 0)]
        [InlineData(0.0018, 0.0011)]
        public void AThinPlateDeepUnderWaterIsLiftedByWhatItDisplaces(double x, double y)
        {
            const double density = 7850, side = 0.03, tall = 0.006, wide = 0.066, deep = 0.15;
            var w = Tank(0.18, wide, wide);
            Pour(w, 0, wide, wide, deep);
            w.AddBody("box", side, side, tall, new WorldPose { X = x, Y = y, Z = Floor + 0.0001 }, "steel").MassKg = density * side * side * tall;
            var p = Build(w);
            var plate = p.Scene.Bodies.Single(b => !b.IsStatic);
            double lift = Pushes(p, 400, 900)[plate] / (Water * 9.81 * side * side * tall);
            _out.WriteLine($"a plate at {x * 1e3:0.0}, {y * 1e3:0.0} mm is lifted by {lift:0.00} of what the water it displaces weighs");
            Assert.InRange(lift, 0.5, 1.3);
        }

        /// <summary>
        /// What stands under water on one edge, held, is lifted by what it displaces and turned by nothing: Archimedes at any lean. [egik-aralik] Leaning less than some 6 degrees
        /// the gap's plane goes through the body, and the gap pressed it down by up to five times what the water lifts it by; [kama-moment] what the particles under its open side
        /// leave of the pressure's push was given evenly, and it went on leaning. Both as a pressure over the body's face.
        /// </summary>
        [Theory]
        [InlineData(0.020, 0.006, 2.5)]
        [InlineData(0.020, 0.006, 5)]
        [InlineData(0.020, 0.006, 10)]
        [InlineData(0.030, 0.0016, 2.5)]
        [InlineData(0.020, 0.020, 5)]
        [InlineData(0.020, 0.020, 10)]
        public void WhatLeansOnTheFloorUnderWaterIsLiftedByWhatItDisplacesAndTurnedByNothing(double side, double tall, double leans)
        {
            var w = Tank();
            Pour(w, 0, Side, Side, 0.045);
            double angle = leans * Math.PI / 180, up = Floor + 0.00005 + side / 2 * Math.Sin(angle) + tall / 2 * Math.Cos(angle);
            var middle = new Vec3(0, 0, up);
            var foot = middle - new Vec3(Math.Sin(angle), 0, Math.Cos(angle)) * (tall / 2);
            w.AddBody("box", side, side, tall, new WorldPose { X = foot.X, Y = foot.Y, Z = foot.Z, Pitch = leans }, "steel").MassKg = 1000;
            var p = Build(w);
            var body = p.Scene.Bodies.Single(b => !b.IsStatic);
            var liquid = p.Liquids.Single().Body;
            var (at, way) = (body.Position, body.Orientation);
            var edge = way.Rotate(new Vec3(side / 2, 0, -tall / 2)) + at;
            Assert.InRange(edge.Z - Floor, 0.00004, 0.00006);
            double lift = 0, turn = 0;
            for (int i = 1; i <= 700; i++)
            {
                p.Advance(1e-3, null);
                (body.Position, body.Orientation, body.Velocity, body.AngularVelocity) = (at, way, Vec3.Zero, Vec3.Zero);
                if (i <= 300) continue;
                if (liquid.LastForces.TryGetValue(body, out var f)) lift += f.Z / 400;
                if (liquid.LastTorques.TryGetValue(body, out var t)) turn += t.Y / 400;
            }

            double face = side * side, over = lift / face - Water * 9.81 * tall, turns = turn / (face * side / 2);
            _out.WriteLine($"{side * 1e3:0} x {tall * 1e3:0.0} mm leaning {leans} deg: lifted by {over:+0;-0} Pa more than what it displaces ({Water * 9.81 * tall:0} Pa), turned by {turns:+0;-0} Pa");
            Assert.InRange(over, -60, 60);
            Assert.InRange(turns, -60, 60);
        }

        /// <summary>Two blocks, one on the other: the water's push comes up through the gap between them as well, equal and opposite on the two.</summary>
        [Fact]
        public void AStackUnderWaterBearsWhatArchimedesLeavesOfIt()
        {
            const double density = 2500, side = 0.03, tall = 0.012;
            var w = Tank();
            Pour(w, 0, Side, Side, 0.036);
            for (int k = 0; k < 2; k++) w.AddBody("box", side, side, tall, new WorldPose { Z = Floor + 0.0001 + k * (tall + 0.0001) }, "steel").MassKg = density * side * side * tall;
            var p = Build(w);
            var stack = p.Scene.Bodies.Where(b => !b.IsStatic).OrderBy(b => b.Position.Z).ToArray();
            var pushes = Pushes(p, 300, 700);
            double due = Water * 9.81 * side * side * tall;
            _out.WriteLine($"the lower block {pushes[stack[0]] / due:0.00}, the upper {pushes[stack[1]] / due:0.00} of what the water each displaces weighs");
            foreach (var b in stack) Assert.InRange(pushes[b] / due, 0.75, 1.25);
            Assert.InRange((stack[1].Position - stack[0].Position).Z, tall - 0.0005, tall + 0.0005);
        }

        /// <summary>A wooden block put on the floor of the tank comes up and floats: it stayed down for ever, held by the water over it.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AWoodenBlockComesUpFromTheFloor(bool precise)
        {
            const double side = 0.03, tall = 0.02;
            var w = Tank();
            Pour(w, 0, Side, Side, 0.036);
            w.AddBody("box", side, side, tall, new WorldPose { Z = Floor + 0.0001 }, "AHŞAP").MassKg = 700 * side * side * tall;
            var p = Build(w, precise);
            var block = p.Scene.Bodies.Single(b => !b.IsStatic);
            double fastest = 0;
            for (int i = 0; i < 2000; i++)
            {
                p.Advance(1e-3, null);
                fastest = Math.Max(fastest, block.Velocity.Length);
            }

            double top = Floor + (p.Liquids.Single().Body.TotalMass / Water + 0.7 * side * side * tall) / (Side * Side);
            _out.WriteLine($"its middle at {block.Position.Z * 1e3:0.0} mm, the water's top at {top * 1e3:0.0} mm; at most {fastest:0.00} m/s on its way");
            Assert.InRange(block.Position.Z, top - 0.7 * tall + 0.5 * tall - 0.003, top - 0.7 * tall + 0.5 * tall + 0.003);
            Assert.InRange(fastest, 0, 0.6);
        }

        /// <summary>
        /// A dam across the tank, dry behind it: under it the pressure falls evenly from the water's to nought, and lifts it by half of ρ·g·h over its foot. A plug on a hole in the
        /// floor, dry below, is held down by the water over it, however wet its rim: by what falls off from the rim to the hole.
        /// </summary>
        [Fact]
        public void ADamIsLiftedByHalfAndAPlugIsHeldDown()
        {
            const double across = 0.036, foot = 0.03, wide = 0.09, room = (wide - foot) / 2;
            var w = Tank(wide, across);
            w.AddBody("box", 0.02, 0.01, 0.01, new WorldPose { X = foot / 2 + 0.0102, Z = Floor + 0.02 }, "CAM").IsStatic = true;   // what it leans on
            Pour(w, -(foot + room) / 2, room, across, 0.03);
            w.AddBody("box", foot, across - 0.0004, 0.04, new WorldPose { Z = Floor + 0.0001 }, "steel").MassKg = 7850 * foot * across * 0.04;
            var p = Build(w);
            var dam = p.Scene.Bodies.Single(b => !b.IsStatic);
            double deep = p.Liquids.Single().Body.TotalMass / Water / (room * across), lift = Pushes(p, 300, 700)[dam], half = 0.5 * Water * 9.81 * deep * foot * across;
            _out.WriteLine($"the dam: lifted by {lift * 1e3:0} mN, {half * 1e3:0} by the pressure's even fall under it");
            Assert.InRange(lift / half, 0.8, 1.2);

            const double hole = 0.01, side = 0.03, tall = 0.008;
            double strip = (Side + 0.02 - hole) / 2, off = (hole + strip) / 2;
            w = Tank(Side, Side, (-off, 0, strip, Side + 0.02), (off, 0, strip, Side + 0.02), (0, -off, hole, strip), (0, off, hole, strip));
            Pour(w, 0, Side, Side, 0.036);
            w.AddBody("box", side, side, tall, new WorldPose { Z = Floor + 0.0001 }, "steel").MassKg = 7850 * side * side * tall;
            p = Build(w);
            var plug = p.Scene.Bodies.Single(b => !b.IsStatic);
            int all = p.Liquids.Single().Body.Count;
            double push = Pushes(p, 300, 700)[plug], none = -Water * 9.81 * (0.036 - tall) * side * side;
            _out.WriteLine($"the plug: pushed by {push * 1e3:0} mN, {none * 1e3:0} were there nothing under it; {all - p.Liquids.Single().Body.Count} of {all} particles gone");
            Assert.InRange(push, 0.9 * none, 0.05 * none);
            Assert.Equal(all, p.Liquids.Single().Body.Count);
        }
    }
}
