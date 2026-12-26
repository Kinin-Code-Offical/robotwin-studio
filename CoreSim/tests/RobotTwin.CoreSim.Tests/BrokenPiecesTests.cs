using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirilma-sonuclari] A broken part's pieces are parts of their own to everything that acts on them: each measured beside a part made
    /// its size from the start, in a world that is otherwise the same.
    /// </summary>
    public class BrokenPiecesTests
    {
        private const double L = 0.2, W = 0.02, Cut = 0.002;   // the left piece is the longer one and goes on as the part

        private readonly ITestOutputHelper _out;

        public BrokenPiecesTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Space(double gravity = 0)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            return w;
        }

        private static WorldPhysics Build(WorldDocument w)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        /// <summary>The bar broken at its middle, its right piece <paramref name="apart"/> away (m), and the same two made as two bars.</summary>
        private (WorldPhysics Broken, SceneBody Left, SceneBody Right, WorldPhysics Made, SceneBody MadeLeft, SceneBody MadeRight) Both(string material, double apart, Action<WorldDocument>? around = null, double gravity = 0, double z = 1, Action<WorldObject>? set = null)
        {
            var one = Space(gravity);
            var bar = one.AddBody("box", L, W, W, new WorldPose { Z = z }, material);
            bar.Id = "bar";
            set?.Invoke(bar);
            around?.Invoke(one);
            var p = Build(one);
            var body = p.BodiesOf("bar").Single();
            Assert.True(p.BreakApart(body, new Vec3(Cut, 0, 0), Vec3.UnitX), "it did not break");
            var other = p.BodiesOf("bar").Single(b => !ReferenceEquals(b, body));
            other.Position += new Vec3(apart, 0, 0);

            var two = Space(gravity);
            double left = L / 2 + Cut, right = L / 2 - Cut;
            var a = two.AddBody("box", left, W, W, new WorldPose { X = -L / 2 + left / 2, Z = z }, material);
            var b2 = two.AddBody("box", right, W, W, new WorldPose { X = L / 2 - right / 2 + apart, Z = z }, material);
            a.Id = "left";
            b2.Id = "right";
            set?.Invoke(a);
            set?.Invoke(b2);
            around?.Invoke(two);
            var q = Build(two);
            return (p, body, other, q, q.BodiesOf("left").Single(), q.BodiesOf("right").Single());
        }

        private static void Run(WorldPhysics p, double seconds, double dt = 1e-3)
        {
            for (int i = 0; i < (int)Math.Round(seconds / dt); i++) p.Advance(dt, null);
        }

        [Theory]
        [InlineData("ALÜMİNYUM")]
        [InlineData("PLA")]
        public void EachPieceCoolsAsAPartOfItsSize(string material)
        {
            var x = Both(material, 0.5, set: o => o.Parameters["temperature"] = "100");
            Run(x.Broken, 120, 0.05);
            Run(x.Made, 120, 0.05);
            double l = x.Broken.PieceTemperature(x.Left), r = x.Broken.PieceTemperature(x.Right), ml = x.Made.PieceTemperature(x.MadeLeft), mr = x.Made.PieceTemperature(x.MadeRight);
            _out.WriteLine($"PARCA {material} from 100 °C, two minutes in air: {l:0.00} and {r:0.00} °C, made so {ml:0.00} and {mr:0.00}");
            Assert.Equal(ml, l, 0.5);
            Assert.Equal(mr, r, 0.5);
        }

        [Fact]
        public void APieceOnAColdBlockDoesNotWarmWithTheOneOnAHotBlock()
        {
            var x = Both("ALÜMİNYUM", 0.01, w =>
            {
                foreach (var (at, t) in new[] { (-0.06, 100.0), (0.07, 0.0) })
                {
                    var block = w.AddBody("box", 0.06, 0.06, 0.04, new WorldPose { X = at, Z = 0.96 }, "BAKIR");
                    block.IsStatic = true;
                    block.Parameters["temperature"] = t.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    block.Parameters["heat.hold"] = t.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            }, 9.81);
            Run(x.Broken, 20, 2e-3);
            Run(x.Made, 20, 2e-3);
            double l = x.Broken.PieceTemperature(x.Left), r = x.Broken.PieceTemperature(x.Right), ml = x.Made.PieceTemperature(x.MadeLeft), mr = x.Made.PieceTemperature(x.MadeRight);
            _out.WriteLine($"PARCA one on a block at 100 °C, the other on one at 0: {l:0.00} and {r:0.00} °C, made so {ml:0.00} and {mr:0.00}");
            Assert.Equal(ml, l, 1.0);
            Assert.Equal(mr, r, 1.0);
        }

        [Fact]
        public void TheHeatThroughAJointStaysWithThePieceItIsOn()
        {
            // a bar glued by its end to a block held at 100 °C, warm along its length, then broken: the tip keeps its heat and gets no more
            var w = Space();
            var block = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = -L / 2 - 0.02, Z = 0.99 }, "BAKIR");
            block.IsStatic = true;
            block.Parameters["temperature"] = block.Parameters["heat.hold"] = "100";
            var bar = w.AddBody("box", L, W, W, new WorldPose { Z = 1 }, "ALÜMİNYUM");
            bar.Id = "bar";
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = "bar", ObjectB = block.Id, AnchorX = -L / 2, AnchorZ = 1.01, Fastening = "epoksi" });
            var p = Build(w);
            Run(p, 200, 0.05);
            var body = p.BodiesOf("bar").Single();
            double whole = p.PieceTemperature(body), mass = body.Mass;
            Assert.True(whole > 22, $"the bar is at {whole:0.0} °C: the joint brings it no heat");
            Assert.True(p.BreakApart(body, new Vec3(0.04, 0, 0), Vec3.UnitX), "it did not break");
            var tip = p.BodiesOf("bar").Single(b => !ReferenceEquals(b, body));
            double near = p.PieceTemperature(body), far = p.PieceTemperature(tip), mean = (near * body.Mass + far * tip.Mass) / mass;
            tip.Position += new Vec3(0.5, 0, 0);
            Run(p, 200, 0.05);
            double nearAfter = p.PieceTemperature(body), farAfter = p.PieceTemperature(tip);
            _out.WriteLine($"PARCA a bar glued to a block at 100 °C: {whole:0.000} °C whole, {near:0.000} and {far:0.000} broken ({mean:0.000} together), {nearAfter:0.000} and {farAfter:0.000} two hundred seconds on");
            Assert.Equal(whole, mean, 1e-6);   // the break makes no heat and takes none
            Assert.True(nearAfter > near + 1, "the piece on the joint goes on warming");
            Assert.InRange(farAfter, 20, far);
        }

        [Fact]
        public void ARecordingOfThePartsHeatGoesOnOverItsPieces()
        {
            // a plastic bar warm at one end, recorded over its whole length: the moment it breaks nothing in the record moves
            var w = Space();
            var block = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = -L / 2 - 0.02, Z = 0.99 }, "BAKIR");
            block.IsStatic = true;
            block.Parameters["temperature"] = block.Parameters["heat.hold"] = "100";
            var bar = w.AddBody("box", L, W, W, new WorldPose { Z = 1 }, "PLA");
            bar.Id = "bar";
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = "bar", ObjectB = block.Id, AnchorX = -L / 2, AnchorZ = 1.01 });
            var p = Build(w);
            Run(p, 200, 0.05);
            var grid = p.HeatFieldFrame("bar")!.Value.Grid;
            var before = p.TemperaturesOver("bar", grid)!.ToArray();
            var body = p.BodiesOf("bar").Single();
            Assert.True(p.BreakApart(body, new Vec3(0.03, 0, 0), Vec3.UnitX) && p.BreakApart(body, new Vec3(0, 0, 0), Vec3.UnitX), "it did not break");
            foreach (var b in p.BodiesOf("bar").Where(b => !ReferenceEquals(b, body))) b.Position += new Vec3(0.3, 0, 0);
            var after = p.TemperaturesOver("bar", grid)!;
            double off = before.Zip(after, (a, b) => Math.Abs(a - b)).Max();
            _out.WriteLine($"PARCA a PLA bar recorded over {grid.Count} cells, {before.Max():0.0} to {before.Min():0.0} °C: in {p.BodiesOf("bar").Count} pieces each cell within {off:0.00} °C");
            Assert.Equal(grid.Count, after.Length);
            Assert.True(before.Max() - before.Min() > 3, "it is as warm all along");
            Assert.True(off < 0.25 * (before.Max() - before.Min()), $"a cell moved by {off:0.00} °C");
        }

        [Fact]
        public void AMagnetPullsEachPieceOfABrokenSteelBar()
        {
            var x = Both("ÇELİK", 0.1, w =>
            {
                var m = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = L / 2 + 0.1 + 0.01, Z = 1 }, "ÇELİK");
                m.Parameters["magnet"] = "N42";
                m.IsStatic = true;
                m.Pose.Pitch = 90;
            });
            Run(x.Broken, 0.01);
            Run(x.Made, 0.01);
            _out.WriteLine($"PARCA a magnet 10 mm from the broken-off piece: {x.Right.Velocity.X * 1000:0.000} mm/s in 10 ms, made so {x.MadeRight.Velocity.X * 1000:0.000}; the other {x.Left.Velocity.X * 1000:0.000} and {x.MadeLeft.Velocity.X * 1000:0.000}");
            Assert.True(x.MadeRight.Velocity.X > 1e-3, "the magnet does not reach it");
            Assert.Equal(x.MadeRight.Velocity.X, x.Right.Velocity.X, Math.Abs(x.MadeRight.Velocity.X) * 0.02);
        }

        [Fact]
        public void ABrokenMagnetIsTwoMagnets()
        {
            var x = Both("ÇELİK", 0.1, w =>
            {
                var m = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = L / 2 + 0.1 + 0.02, Z = 1 }, "ÇELİK");
                m.IsStatic = true;
            }, set: o => o.Parameters["magnet"] = "N42");
            Run(x.Broken, 0.01);
            Run(x.Made, 0.01);
            _out.WriteLine($"PARCA steel 10 mm from a broken magnet's far piece: {x.Right.Velocity.X * 1000:0.000} mm/s in 10 ms, made so {x.MadeRight.Velocity.X * 1000:0.000}; the other {x.Left.Velocity.X * 1000:0.000} and {x.MadeLeft.Velocity.X * 1000:0.000}");
            Assert.True(Math.Abs(x.MadeRight.Velocity.X) > 1e-3, "nothing pulls it");
            Assert.Equal(x.MadeRight.Velocity.X, x.Right.Velocity.X, Math.Abs(x.MadeRight.Velocity.X) * 0.02);
            Assert.Equal(x.MadeLeft.Velocity.X, x.Left.Velocity.X, Math.Abs(x.MadeRight.Velocity.X) * 0.02);
        }

        [Fact]
        public void TheWindCarriesEachPieceByItsOwnFace()
        {
            var x = Both("PLA", 1, w =>
            {
                w.Sdk.Aero.Drag = true;
                w.Environment.WindY = 10;
            });
            Run(x.Broken, 0.5);
            Run(x.Made, 0.5);
            _out.WriteLine($"PARCA in a 10 m/s wind for half a second: {x.Left.Velocity.Y:0.0000} and {x.Right.Velocity.Y:0.0000} m/s, made so {x.MadeLeft.Velocity.Y:0.0000} and {x.MadeRight.Velocity.Y:0.0000}");
            Assert.True(x.MadeRight.Velocity.Y > 0.01, "the wind does not move it");
            // (a piece is a solid of its own faces, a made bar a box by its handbook drag: 0.95 and 1.05 square on)
            Assert.Equal(x.MadeLeft.Velocity.Y, x.Left.Velocity.Y, x.MadeLeft.Velocity.Y * 0.1);
            Assert.Equal(x.MadeRight.Velocity.Y, x.Right.Velocity.Y, x.MadeRight.Velocity.Y * 0.1);
        }

        [Fact]
        public void APieceThatWarmsGrowsFromItsOwnSize()
        {
            var x = Both("ALÜMİNYUM", 0.5, set: o => o.Parameters["heat.w"] = "40");
            Run(x.Broken, 20, 0.01);
            var (lo, hi) = AssemblyDrag.LocalBounds(x.Left.EffectiveShape!);
            _out.WriteLine($"PARCA the warm piece is {(hi.X - lo.X) * 1000:0.000} mm long at {x.Broken.PieceTemperature(x.Left):0.0} °C, cold {(L / 2 + Cut) * 1000:0.000}");
            Assert.InRange(hi.X - lo.X, L / 2 + Cut - 1e-6, (L / 2 + Cut) * 1.01);
        }

        [Fact]
        public void ABrokenOffPieceBreaksAgainAndThePartStaysWhereItIs()
        {
            var x = Both("CAM", 0.5);
            var before = x.Broken.PoseOf("bar")!.Value.Position;
            double mass = x.Broken.BodiesOf("bar").Sum(b => b.Mass);
            Assert.True(x.Broken.BreakApart(x.Right, new Vec3(0.01, 0, 0), Vec3.UnitX), "it did not break again");
            var after = x.Broken.PoseOf("bar")!.Value.Position;
            _out.WriteLine($"PARCA the far piece broken again: {x.Broken.BodiesOf("bar").Count} pieces, the part moved {(after - before).Length * 1000:0.000} mm");
            Assert.Equal(3, x.Broken.BodiesOf("bar").Count);
            Assert.Equal(mass, x.Broken.BodiesOf("bar").Sum(b => b.Mass), mass * 1e-9);
            Assert.True((after - before).Length < 1e-9);
        }

        [Fact]
        public void EachPieceFloatsAsDeepAsAPartOfItsSize()
        {
            var x = Both("wood", 0.3, w =>
            {
                var pool = w.AddBody("box", 2, 1, 0.5, new WorldPose(), "PLA");
                pool.Parameters["water"] = "water";
            }, 9.81, 0.49);
            Run(x.Broken, 3);
            Run(x.Made, 3);
            _out.WriteLine($"PARCA afloat: {x.Left.Position.Z * 1000:0.00} and {x.Right.Position.Z * 1000:0.00} mm up, made so {x.MadeLeft.Position.Z * 1000:0.00} and {x.MadeRight.Position.Z * 1000:0.00}");
            Assert.True(x.MadeRight.Position.Z > 0.45, "it sank");
            Assert.Equal(x.MadeLeft.Position.Z, x.Left.Position.Z, 1e-3);
            Assert.Equal(x.MadeRight.Position.Z, x.Right.Position.Z, 1e-3);
        }
    }
}
