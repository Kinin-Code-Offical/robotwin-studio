using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [carpisma-denetim] What collides beside what is seen, and what a world could not be built with: hollow parts by their pieces, holes
    /// the pieces leave open or close, parts in each other, parts fixed to each other across the air.
    /// </summary>
    public class ApiCollisionTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCollisionTests(ITestOutputHelper output) => _out = output;

        private JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            var r = JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString())!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            _out.WriteLine(method + " → " + r["result"]!.ToJsonString());
            return r["result"]!;
        }

        private ApiSession Load(WorldDocument w)
        {
            var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() });
            return s;
        }

        /// <summary>A 60 × 40 × 30 mm tray, its walls and floor 2.5 mm, open above, its bottom at z = 0.</summary>
        private static MeshModel Tray() =>
            Csg.Difference(PrimitiveBuilder.Box(60, 40, 30).Translate(new Vec3(0, 0, 15)), PrimitiveBuilder.Box(55, 35, 30).Translate(new Vec3(0, 0, 17.5))).ToMeshModel();

        /// <summary>A 60 × 40 × 30 mm block with a Ø10 bore down through it, a Ø6 one across it and a Ø3 one along it.</summary>
        private static MeshModel Block()
        {
            var b = PrimitiveBuilder.Box(60, 40, 30).Translate(new Vec3(0, 0, 15));
            b = Csg.Difference(b, PrimitiveBuilder.Cylinder(5, 40, 32).Translate(new Vec3(-18, 0, 15)));
            return Csg.Difference(b, PrimitiveBuilder.Cylinder(3, 60, 32).Transform(Affine.Translate(new Vec3(12, 0, 15)) * Affine.Rotate(new Vec3(1, 0, 0), 90))).ToMeshModel();
        }

        [Fact]
        public void ABallInATrayIsInTheAirAndTheTrayIsItsWallsAndFloor()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var tray = w.AddModel(Tray(), "tepsi.stl", new WorldPose { Z = 0.1 });
            var ball = w.AddBody("sphere", 0.01, 0.01, 0.01, new WorldPose { Z = 0.115 }, "ÇELİK");   // its bottom at 115 mm, the tray's floor at 102.5
            var s = Load(w);
            Assert.InRange((double)Ok(s, "geometry.distance", new JsonObject { ["a"] = tray.Id, ["b"] = ball.Id })["distance_m"]! * 1000, 12.49, 12.51);   // (measured to the tray's filled hull it was 0)

            var rows = Ok(s, "geometry.collision").AsArray();
            var fit = rows.First(r => (string)r!["object"]! == tray.Id)!;
            double volume = 60e-3 * 40e-3 * 30e-3 - 55e-3 * 35e-3 * 27.5e-3;
            Assert.Equal("pieces", (string)fit["shape"]!);
            Assert.InRange((double)fit["model_volume_m3"]! / volume, 0.999, 1.001);
            Assert.InRange((double)fit["ratio"]!, 0.98, 1.05);
            Assert.InRange((double)fit["beyond_m"]! * 1000, 0, 0.1);
            Assert.InRange((double)fit["left_out_m"]! * 1000, 0, 0.01);
            Assert.Equal("own", (string)rows.First(r => (string)r!["object"]! == ball.Id)!["shape"]!);
        }

        [Fact]
        public void WhatIsLeftOfEachHoleIsToldAndAClosedOneIsFound()
        {
            var w = new WorldDocument();
            var block = w.AddModel(Block(), "blok.stl", new WorldPose { Z = 0.1 });
            var s = Load(w);
            var fit = Ok(s, "geometry.collision", new JsonObject { ["object"] = block.Id }).AsArray().Single()!;
            var holes = fit["holes"]!.AsArray();
            Assert.Equal(new[] { 10.0, 6.0 }, holes.Select(h => Math.Round((double)h!["diameter_m"]! * 1000, 3)));
            Assert.Equal(new[] { 10.0, 6.0 }, holes.Select(h => Math.Round((double)h!["clear_m"]! * 1000, 3)));   // (by volume alone both were solid)
            Assert.InRange((double)fit["ratio"]!, 0.99, 1.001);
            Assert.InRange((double)fit["beyond_m"]! * 1000, 0, 0.01);
            Assert.InRange((double)fit["left_out_m"]! * 1000, 0, 0.45);   // the round wall between two of its flats
            Assert.True((bool)Ok(s, "world.check")["ok"]!);
        }

        /// <summary>Two bores crossing each other: neither has whole material round it, so the pieces close them, and the check says so.</summary>
        [Fact]
        public void AHoleThatCannotBeKeptIsTold()
        {
            var b = PrimitiveBuilder.Box(60, 40, 30).Translate(new Vec3(0, 0, 15));
            foreach (var axis in new[] { new Vec3(1, 0, 0), new Vec3(0, 1, 0) })
                b = Csg.Difference(b, PrimitiveBuilder.Cylinder(3, 80, 32).Transform(Affine.Translate(new Vec3(12, 0, 15)) * Affine.Rotate(axis, 90)));
            var w = new WorldDocument();
            var block = w.AddModel(b.ToMeshModel(), "kesisen.stl", new WorldPose { Z = 0.1 });
            var r = Ok(Load(w), "world.check");
            Assert.False((bool)r["ok"]!);
            Assert.All(r["holes"]!.AsArray(), h => Assert.Equal(block.Id, (string)h!["object"]!));
            Assert.Contains(r["holes"]!.AsArray(), h => (double)h!["diameter_m"]! is > 0.0059 and < 0.0061 && (double)h!["clear_m"]! < 0.001);
        }

        /// <summary>A pin 0.2 mm thinner than the bore falls through it, and one 0.4 mm thicker stays on the block.</summary>
        [Theory]
        [InlineData(9.8, true)]
        [InlineData(10.4, false)]
        [InlineData(9.6, true)]
        [InlineData(9, true)]
        [InlineData(8, true)]
        [InlineData(6, true)]
        public void APinGoesThroughTheHoleItFits(double diameter, bool through)
        {
            var w = new WorldDocument();
            var block = w.AddModel(Block(), "blok.stl", new WorldPose { Z = 0.1 });
            block.IsStatic = false;
            block.Material = "ÇELİK";
            w.Joints.Add(new WorldJoint { Id = "W", Kind = WorldJointKind.Fixed, ObjectA = block.Id, AnchorZ = 0.1 });
            var pin = w.AddBody("cylinder", diameter / 1000, diameter / 1000, 0.02, new WorldPose { X = -0.018, Z = 0.1325 }, "ÇELİK");
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            double lowest = 1;
            for (int i = 0; i < 400; i++)
            {
                p.Advance(p.Step, null);
                lowest = Math.Min(lowest, p.PoseOf(pin.Id)!.Value.Position.Z);
            }

            _out.WriteLine($"Ø{diameter}: down to {lowest * 1000:F2} mm");
            if (through) Assert.True(lowest < 0.02, $"{lowest * 1000:F1} mm");
            else Assert.InRange(lowest * 1000, 129.5, 130.5);   // on the block's top
        }

        [Fact]
        public void PartsInEachOtherAndPartsFixedAcrossTheAirAreFound()
        {
            var w = new WorldDocument();
            WorldObject Box(string name, double x, double y)
            {
                var o = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = x, Y = y, Z = 0.2 }, "ÇELİK");
                o.Name = name;
                return o;
            }

            void Weld(WorldObject a, WorldObject b) => w.Joints.Add(new WorldJoint { Id = "W" + w.Joints.Count, Kind = WorldJointKind.Fixed, ObjectA = a.Id, ObjectB = b.Id, AnchorX = (a.Pose.X + b.Pose.X) / 2, AnchorY = a.Pose.Y, AnchorZ = 0.25 });
            var (a, b) = (Box("a", 0, 0), Box("b", 0.095, 0));   // free, 5 mm in each other
            var (c, d) = (Box("c", 0, 1), Box("d", 0.104, 1));   // welded, 4 mm apart
            var (e, f) = (Box("e", 0, 2), Box("f", 0.097, 2));   // welded, 3 mm in each other
            var (g, h) = (Box("g", 0, 3), Box("h", 0.1, 3));     // welded face to face
            Weld(c, d);
            Weld(e, f);
            Weld(g, h);
            var r = Ok(Load(w), "world.check");
            Assert.False((bool)r["ok"]!);
            var overlaps = r["overlaps"]!.AsArray();
            Assert.Equal(2, overlaps.Count);
            var free = overlaps.Single(o => !(bool)o!["joined"]!)!;
            Assert.Equal((a.Id, b.Id), ((string)free["a"]!, (string)free["b"]!));
            Assert.InRange((double)free["depth_m"]! * 1000, 4.99, 5.01);
            var joined = overlaps.Single(o => (bool)o!["joined"]!)!;
            Assert.Equal(new[] { e.Id, f.Id }.OrderBy(x => x), new[] { (string)joined["a"]!, (string)joined["b"]! }.OrderBy(x => x));
            Assert.InRange((double)joined["depth_m"]! * 1000, 2.99, 3.01);
            var gap = r["gaps"]!.AsArray().Single()!;
            Assert.Equal(new[] { c.Id, d.Id }.OrderBy(x => x), new[] { (string)gap["a"]!, (string)gap["b"]! }.OrderBy(x => x));
            Assert.InRange((double)gap["gap_m"]! * 1000, 3.99, 4.01);

            // [baslangic-denetimi] and the run says so at its start, as the app does: both pairs, by name and depth
            using var run = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var told = run.DrainEvents().Where(x => x.Code == EventCodes.PartsOverlap).ToList();
            Assert.Equal(2, told.Count);
            Assert.All(told, x => Assert.Equal((RunnerEventKind.Warning, 0.0), (x.Kind, x.Time)));
            Assert.Contains("a and b start 5.0 mm inside each other", told[0].English);
            Assert.Contains("inside each other (joined parts", told[1].English);
            Assert.InRange(told[1].Value * 1000, 2.99, 3.01);
        }
    }
}
