using System;
using RobotTwin.CoreSim.Mechanics;
using System.Globalization;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [f-islak-surtunme] Water between two surfaces lubricates them: a wet contact's friction is its pair's wet share of
    /// the dry (Mechanics/Materials.cs), for as long as the film is there. A steel block on a glass ramp at 20° holds dry
    /// (μs 0.60 against tan 20° = 0.36), slides wetted (μk 0.40 × 0.49) at g·(sin θ − μk·cos θ), and stops again on dry
    /// glass (its kinetic 0.40 over the slope's 0.36).
    /// </summary>
    public class WetFrictionTests
    {
        private readonly ITestOutputHelper _out;

        public WetFrictionTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ASteelBlockOnAGlassRampSlidesWhenItIsWetAndStopsWhenItDries()
        {
            const double Angle = 20 * Math.PI / 180;
            bool wet = false;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Wetting = (_, _, _, _) => wet ? (1e-3, 1e-4) : null };
            var tilt = Quat.FromAxisAngle(Vec3.UnitY, Angle);
            var normal = tilt.Rotate(Vec3.UnitZ);
            var down = (s.Gravity - normal * s.Gravity.Dot(normal)).Normalized();   // down the slope
            var ramp = s.AddBody(SceneBody.Box("ramp", new Vec3(2, 0.3, 0.02), 10, new Vec3(0, 0, 1), "glass"));
            ramp.Orientation = tilt;
            ramp.IsStatic = true;
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(0, 0, 1) - down * 0.7 + normal * 0.0351, "steel"));
            block.Orientation = tilt;
            var pair = Materials.Pair("steel", "glass");
            double Along() => (block.Position - new Vec3(0, 0, 1)).Dot(down);   // how far down the slope it is

            for (int i = 0; i < 300; i++) s.Step(1e-3);   // dry: it settles and holds
            double held = Along();
            double drySlip = Math.Abs(held + 0.7);

            wet = true;
            double x0 = Along();
            for (int i = 0; i < 300; i++) s.Step(1e-3);
            double slid = Along() - x0, muWet = pair.KineticFriction * pair.WetFactor;
            // [film-kayma] and the water between them, as thick as they are rough, is sheared: v' = g·(sin θ − μk·cos θ) − k·v, k = μ·A / (h·m)
            double k = 1e-3 * (1 - PhysicsScene.FilmFloor / 1e-4) * 0.0025 / PhysicsScene.FilmFloor, t = 0.3;
            double theory = 9.81 * (Math.Sin(Angle) - muWet * Math.Cos(Angle)) / k * (t - (1 - Math.Exp(-k * t)) / k);

            wet = false;
            for (int i = 0; i < 2000; i++) s.Step(1e-3);   // braking at g·(μk·cos θ − sin θ), 0.33 m/s²
            double speed = block.Velocity.Length;
            _out.WriteLine($"dry: crept {drySlip * 1000:F3} mm in 0.3 s; wet (μk {muWet:F3}): slid {slid * 1000:F2} mm in 0.3 s against {theory * 1000:F2} mm; dried: {speed * 1000:F3} mm/s after 2 s, {Along() * 1000:F0} mm down");
            ValidationRecord.Cells("mech.wet-glass", ValidationRecord.Text("0; {0} mm; 0", "0; {0} mm; 0", ValidationRecord.Num(theory * 1000, "0.00")),   // [d21-1b]
                ValidationRecord.Text("{0} mm; {1} mm; {2} mm/s", "{0} mm; {1} mm; {2} mm/s", ValidationRecord.Num(drySlip * 1000, "0.000"), ValidationRecord.Num(slid * 1000, "0.00"), ValidationRecord.Num(speed * 1000, "0.000")),
                new ValidationRecord.Cell((slid - theory) * 1000, "+0.00", "mm"),
                ValidationRecord.Text("{0} (5 mm/s yapışma hızının altındaki ilk 8 ms'si ıslak statik sürtünmede)", "{0} (its first 8 ms under the 5 mm/s stick speed, at the wet static friction)",
                    ValidationRecord.Pct((slid / theory - 1) * 100, "+0.0")));
            Assert.True(drySlip < 1e-3, "dry, it holds on the slope");
            // its first 8 ms under the 5 mm/s stick speed go at the wet static friction (0.29): 2 mm short of the kinetic's
            Assert.InRange(slid, 0.96 * theory, 1.0 * theory);
            Assert.True(speed < 1e-3, "dry again, it stops");
        }

        /// <summary>
        /// [film-kap-tabani] What is in a cup does not wet the table under it. The oil's film held the cup a tenth of a millimetre over the table, and a push sent it off
        /// at 0.08 m/s that nothing slowed; a box of honey, whose walls ask for themselves, crept on at 4 mm/s.
        /// </summary>
        [Theory]
        [InlineData("cylinder", 0.052, 0.054, 0.0024, "oil", 0.041)]
        [InlineData("box", 0.075, 0.060, 0.0016, "honey", 0.044)]
        public void WhatIsInACupDoesNotWetTheTableUnderIt(string shape, double wide, double high, double wall, string liquid, double deep)
        {
            const double Table = 0.02, Over = 1e-4, Pushed = 0.25;
            var w = new WorldDocument();
            var table = w.AddBody("box", 0.5, 0.5, Table, new WorldPose(), "CAM");
            table.IsStatic = true;
            var cup = w.AddBody(shape, wide, wide, high, new WorldPose { Z = Table + Over }, "PLA");
            string thick = wall.ToString(CultureInfo.InvariantCulture);
            if (shape == "box") (cup.Parameters["shell"], cup.Parameters["wall"]) = ("true", thick);
            else (cup.Parameters["tube.wall"], cup.Parameters["tube.bottom"]) = (thick, thick);
            double inner = wide - 2 * wall - 6e-4;
            w.AddBody(shape, inner, inner, deep, new WorldPose { Z = Table + Over + wall + 3e-4 }, "PLA").Parameters["liquid"] = liquid;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.FindBody(cup.Id)!;
            var under = p.Scene.FindBody(table.Id)!;
            body.Velocity = new Vec3(Pushed, 0, 0);
            var from = body.Position;
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            double slid = (body.Position - from).X, speed = body.Velocity.Length;
            var foot = body.Position + body.Orientation.Rotate(new Vec3(0.4 * wide, 0, 0));
            bool wet = p.Liquids[0].Body.Wets(p.Scene, new Vec3(foot.X, foot.Y, Table), body, under);
            _out.WriteLine($"{shape} of {liquid}: slid {slid * 1000:F2} mm, {speed * 1000:F3} mm/s after 0.2 s, {(from.Z - body.Position.Z) * 1000:F3} mm down, {(wet ? "wet" : "dry")} under it");
            Assert.False(wet, "its floor is between");
            Assert.InRange(slid, 0, 1.5e-3);
            Assert.InRange(speed, 0, 1e-3);
            Assert.InRange(from.Z - body.Position.Z, 0.9 * Over, 1.3 * Over);
        }

        /// <summary>[film-kap-tabani] A stone on the floor of the same cup is wet under it, and the cup's outside is wet where it stands in a puddle.</summary>
        [Fact]
        public void AStoneOnTheFloorOfACupIsWetUnderItAndACupInAPuddleToo()
        {
            var w = new WorldDocument();
            WorldObject Cup(double wide, double high, double z, string material)
            {
                var o = w.AddBody("cylinder", wide, wide, high, new WorldPose { Z = z }, material);
                o.IsStatic = true;
                (o.Parameters["tube.wall"], o.Parameters["tube.bottom"]) = ("0.003", "0.003");
                return o;
            }

            var pan = Cup(0.12, 0.04, 0, "CAM");
            var cup = Cup(0.05, 0.05, 0.0032, "PLA");
            var ball = w.AddBody("sphere", 0.012, 0.012, 0.012, new WorldPose { X = 0.01, Z = 0.0063 }, "steel");
            w.AddBody("cylinder", 0.113, 0.113, 0.02, new WorldPose { Z = 0.0033 }, "PLA").Parameters["liquid"] = "water";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 100; i++) p.Advance(1e-3, null);
            var water = p.Liquids[0].Body;
            SceneBody Of(WorldObject o) => p.Scene.FindBody(o.Id)!;
            var at = Of(ball).Position;
            Assert.True(water.Wets(p.Scene, new Vec3(at.X, at.Y, at.Z - 0.006), Of(ball), Of(cup)), "the ball meets the cup's floor in the water");
            Assert.True(water.Wets(p.Scene, new Vec3(0.0245, 0, 0.003), Of(cup), Of(pan)), "the cup's foot stands in the pan's water");
            Assert.False(water.Wets(p.Scene, new Vec3(0, 0, 0.003), Of(ball), Of(pan)), "the cup's floor is between the ball and the pan");
        }
    }
}
