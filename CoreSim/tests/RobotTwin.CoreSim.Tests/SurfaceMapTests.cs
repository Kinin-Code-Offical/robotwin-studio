using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[delik-ekseni] [bag-secim] A part's faces, walls, edges and corners, picked and listed.</summary>
    public class SurfaceMapTests
    {
        /// <summary>A plate 60 × 30 × 6 mm with a hole of 5.5 mm at (12, 4) and a boss of 14 mm, 18 high, at (−15, 0); its own frame in metres.</summary>
        private static MeshModel Plate(int segments = 32)
        {
            var plate = PrimitiveBuilder.Box(60, 30, 6);
            var hole = PrimitiveBuilder.Cylinder(2.75, 20, segments);
            hole.Transform(Affine.Translate(new Vec3(12, 4, 0)));
            var boss = PrimitiveBuilder.Cylinder(7, 18, segments);
            boss.Transform(Affine.Translate(new Vec3(-15, 0, 9)));
            var solid = Csg.Union(Csg.Difference(plate, hole), boss);
            return solid.ToMeshModel();
        }

        [Theory]
        [InlineData(12)]
        [InlineData(32)]
        [InlineData(64)]
        public void AHoleAndABossGiveTheirAxis(int segments)
        {
            var m = Plate(segments);
            var hole = Wall(m, new Vec3(0.012 + 0.00275, 0.004, 0.001), -Vec3.UnitX);
            Assert.NotNull(hole);
            Assert.Equal(0.012, hole!.At.X, 6);
            Assert.Equal(0.004, hole.At.Y, 6);
            Assert.Equal(0.00275, hole.Radius, 6);
            Assert.Equal(1, hole.Direction.Z, 9);
            var boss = Wall(m, new Vec3(-0.015, -0.007, 0.012));
            Assert.NotNull(boss);
            Assert.Equal(-0.015, boss!.At.X, 6);
            Assert.Equal(0, boss.At.Y, 6);
            Assert.Equal(0.007, boss.Radius, 6);
        }

        [Fact]
        public void AFlatHasNone()
        {
            var m = Plate();
            Assert.Null(Wall(m, new Vec3(0.02, -0.01, 0.003), Vec3.UnitZ));
            Assert.Null(Wall(m, new Vec3(-0.015, 0, 0.018), Vec3.UnitZ));   // the boss's end
            Assert.Null(Wall(m, new Vec3(0.03, 0, 0), Vec3.UnitX));
            Assert.Null(Wall(Hexagon(), new Vec3(0, 0.01 * Math.Cos(Math.PI / 6), 0)));   // a nut's sides are flats
        }

        private static SurfaceSpot? Wall(MeshModel m, Vec3 at, Vec3? outward = null) => SurfaceMap.Of(m).WallAt(at, outward);

        private static MeshModel Hexagon()
        {
            return PrimitiveBuilder.Cylinder(10, 8, 6).ToMeshModel();
        }

        [Fact]
        public void ACylinderHoweverItLiesGivesItsAxis()
        {
            var random = new Random(7);
            for (int i = 0; i < 200; i++)
            {
                double r = 1 + 30 * random.NextDouble(), l = 1 + 90 * random.NextDouble();
                var c = PrimitiveBuilder.Cylinder(r, l, 12 + random.Next(80));
                var q = new Quat(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized();
                var at = new Vec3(100 * random.NextDouble(), 100 * random.NextDouble(), 100 * random.NextDouble());
                var m = c.ToMeshModel();
                for (int k = 0; k < m.Vertices.Count; k++) m.Vertices[k] = (q.Rotate(m.Vertices[k]) + at * 0.001);
                double turn = 2 * Math.PI * random.NextDouble();
                var side = q.Rotate(new Vec3(Math.Cos(turn), Math.Sin(turn), 0));
                var axis = q.Rotate(Vec3.UnitZ);
                var found = Wall(m, (at + side * r + axis * (l * 0.8 * (random.NextDouble() - 0.5))) * 0.001, side);
                Assert.True(found != null, $"{i}: radius {r}, length {l}");
                Assert.Equal(1, Math.Abs(found!.Direction.Dot(axis)), 9);
                var off = found.At - at * 0.001;
                Assert.True(off.Length < 1e-7, $"{i}: off by {off.Length}");
                Assert.Equal(r * 0.001, found.Radius, 7);
            }
        }

        [Fact]
        public void AHoleGoesOverABossByAMate()
        {
            var w = new WorldDocument();
            var plate = w.AddModel(Plate(), "plaka.stl", new WorldPose { X = 0.1, Z = 0.05 });
            plate.IsStatic = true;
            var arm = w.AddModel(Plate(), "kol.stl", new WorldPose { X = 0.4, Y = 0.2, Z = 0.3 });
            var geometry = new ApproximateGeometry(w, PartLibrary.Default);
            var boss = SurfaceMap.Of(plate, geometry, PartLibrary.Default)!.WallAt(On(plate, geometry, new Vec3(-0.015 + 0.007, 0, 0.012)))!;
            var hole = SurfaceMap.Of(arm, geometry, PartLibrary.Default)!.WallAt(On(arm, geometry, new Vec3(0.012 + 0.00275, 0.004, 0)))!;
            var (_, result) = WorldMates.Add(w, MateKind.Concentric, boss.Of(plate.Id), hole.Of(arm.Id));
            Assert.NotEqual(MateState.Conflicting, result.State);
            Vec3 a = plate.Pose.ToWorld(boss.At), b = arm.Pose.ToWorld(hole.At);
            Assert.True(Math.Abs(a.X - b.X) < 1e-7 && Math.Abs(a.Y - b.Y) < 1e-7, $"{a} and {b}");
        }

        [Fact]
        public void ABoxHasSixFacesTwelveEdgesAndEightCorners()
        {
            var map = new SurfaceMap(PrimitiveBuilder.Box(60, 30, 6).ToMeshModel());
            var faces = map.Faces();
            Assert.Equal(6, faces.Count);
            Assert.Equal(new[] { 0.0018, 0.0018, 0.00036, 0.00036, 0.00018, 0.00018 }, faces.ConvertAll(f => Math.Round(f.Area, 9)));
            Assert.All(faces, f => Assert.Equal(SurfaceSpotKind.Face, f.Kind));
            var edges = map.Edges();
            Assert.Equal(12, edges.Count);
            Assert.Equal(4 * (0.06 + 0.03 + 0.006), edges.ConvertAll(e => e.Length).Sum(), 9);
            Assert.Equal(8, map.Corners().Count);
        }

        [Theory]
        [InlineData(12)]
        [InlineData(32)]
        [InlineData(64)]
        public void AHoleAndABossHaveTheirWallsAndRims(int segments)
        {
            var map = new SurfaceMap(Plate(segments));
            var faces = map.Faces();
            Assert.Equal(2, faces.Count(f => f.Kind == SurfaceSpotKind.Wall));
            Assert.Equal(7, faces.Count(f => f.Kind == SurfaceSpotKind.Face));   // the plate's six and the boss's end
            var edges = map.Edges();
            Assert.Equal(12, edges.Count(e => e.Kind == SurfaceSpotKind.Edge));
            var rims = edges.Where(e => e.Kind == SurfaceSpotKind.Rim).OrderBy(e => Math.Round(e.Radius, 6)).ThenBy(e => e.At.Z).ToList();
            Assert.Equal(4, rims.Count);
            Assert.All(rims.Take(2), r => Assert.Equal(0.00275, r.Radius, 7));
            Assert.All(rims.Skip(2), r => Assert.Equal(0.007, r.Radius, 7));
            Assert.Equal(-0.003, rims[0].At.Z, 7);
            Assert.Equal(0.003, rims[1].At.Z, 7);
            Assert.Equal(0.012, rims[1].At.X, 7);
            Assert.Equal(0.018, rims[3].At.Z, 7);
            Assert.All(rims, r => Assert.Equal(1, r.Direction.Z, 9));
            Assert.Equal(8, map.Corners().Count);   // a rim has none
            Assert.Same(edges[0], map.Edges()[0]);
        }

        [Fact]
        public void ALongEdgeIsOneThoughItsSideIsBrokenByAStep()
        {
            // a rib on the plate's edge: the plate's bottom edge runs along under it in one piece
            var rib = PrimitiveBuilder.Box(10, 5, 20);
            rib.Transform(Affine.Translate(new Vec3(0, 12.5, 10)));
            var map = new SurfaceMap(Csg.Union(PrimitiveBuilder.Box(60, 30, 6), rib).ToMeshModel());
            Assert.Contains(map.Edges(), e => Math.Abs(e.Length - 0.06) < 1e-9 && e.At.Y > 0.0149 && e.At.Z < 0);
        }

        [Fact]
        public void APickTakesTheCornerTheEdgeOrTheFaceUnderThePointer()
        {
            var map = new SurfaceMap(Plate());
            SurfaceSpot? Pick(double x, double y, SpotFilter filter = SpotFilter.Any) =>
                map.Pick(filter, new Vec3(x, y, 1), new Vec3(0, 0, -1), new Vec3(x, y, 0.003), Vec3.UnitZ, 0.001);
            Assert.Equal(SurfaceSpotKind.Face, Pick(0.02, -0.01)!.Kind);
            Assert.Equal(SurfaceSpotKind.Corner, Pick(0.0297, 0.0147)!.Kind);
            var edge = Pick(0.02, 0.0143)!;
            Assert.Equal(SurfaceSpotKind.Edge, edge.Kind);
            Assert.Equal(1, edge.Direction.X, 9);
            var rim = Pick(0.012 + 0.0032, 0.004)!;
            Assert.Equal(SurfaceSpotKind.Rim, rim.Kind);
            Assert.True((rim.At - new Vec3(0.012, 0.004, 0.003)).Length < 1e-8);

            // with a filter the nearest of the face's own, however far
            Assert.Equal(SurfaceSpotKind.Rim, Pick(0.012 + 0.006, 0.004, SpotFilter.Axis)!.Kind);
            Assert.Equal(SurfaceSpotKind.Edge, Pick(0.027, -0.005, SpotFilter.Edge)!.Kind);
            var centre = Pick(0.012 + 0.0035, 0.004, SpotFilter.Point)!;
            Assert.Equal(SurfaceSpotKind.Centre, centre.Kind);
            Assert.True((centre.At - new Vec3(0.012, 0.004, 0.003)).Length < 1e-8);
            Assert.Equal(SurfaceSpotKind.Middle, Pick(0.029, -0.001, SpotFilter.Point)!.Kind);
            Assert.Equal(SurfaceSpotKind.Face, Pick(0.0297, 0.0147, SpotFilter.Face)!.Kind);
        }

        [Fact]
        public void ARayGoesThroughEveryFaceInItsWay()
        {
            var map = new SurfaceMap(Plate());
            var hits = map.Hits(new Vec3(-0.015, 0.001, 1), new Vec3(0, 0, -1));   // the boss's end, then the plate's underside
            Assert.Equal(2, hits.Count);
            Assert.Equal(1 - 0.018, hits[0].Far, 9);
            Assert.Equal(1 + 0.003, hits[1].Far, 9);
            Assert.Equal(-1, map.Pick(SpotFilter.Face, new Vec3(-0.015, 0.001, 1), new Vec3(0, 0, -1), hits[1].Triangle, 0.001)!.Direction.Z, 9);
        }

        [Theory]
        [InlineData("servo-sg90")]
        [InlineData("motor-130")]
        [InlineData("stepper")]
        public void AReadyPartGivesTheShaftItIsDrawnWith(string part)
        {
            var library = PartLibrary.Default;
            var w = new WorldDocument();
            var o = w.AddComponent(library, part, new WorldPose());
            var map = SurfaceMap.Of(o, new ApproximateGeometry(w, library), library)!;
            Assert.Same(map, SurfaceMap.Of(o, new ApproximateGeometry(w, library), library));   // made once
            Assert.Contains(map.Faces(), f => f.Kind == SurfaceSpotKind.Wall && f.Radius > 0.0005 && f.Radius < 0.01);
        }

        [Fact]
        public void AFaceIsDrawnByItsTrianglesAndItsOutline()
        {
            var map = new SurfaceMap(Plate());
            var top = map.FaceAt(new Vec3(0.02, -0.01, 0.003), Vec3.UnitZ)!;
            var fill = map.Fill(top);
            double area = 0;
            for (int i = 0; i < fill.Length; i += 3) area += (fill[i + 1] - fill[i]).Cross(fill[i + 2] - fill[i]).Length / 2;
            Assert.Equal(top.Area, area, 12);
            var outline = map.Outline(top);
            double length = 0;
            for (int i = 0; i < outline.Length; i += 2) length += (outline[i + 1] - outline[i]).Length;
            double Round(double r) => 32 * 2 * r * Math.Sin(Math.PI / 32);
            Assert.Equal(0.18 + Round(0.00275) + Round(0.007), length, 7);
        }

        [Fact]
        public void AFreeCurveGivesNoEdge()
        {
            // an oval column: its rim is no circle and none of its pieces an edge worth an axis
            var oval = PrimitiveBuilder.Cylinder(10, 8, 48);
            oval.Transform(Affine.Scale(new Vec3(1, 0.5, 1)));
            Assert.Empty(new SurfaceMap(oval.ToMeshModel()).Edges());
        }

        // a model added to a world stands on its own middle
        private static Vec3 On(WorldObject o, IWorldGeometry g, Vec3 drawn)
        {
            var body = g.GeometryOf(o);
            return drawn - new Vec3(0, 0, 0.0075) + (body.Min + body.Max) / 2;
        }

        [Fact]
        public void TheApiTakesAnAxisByAPlaceOnItsWall()
        {
            using var s = new ApiSession();
            JsonNode Call(string method, string p) => JsonNode.Parse(s.Handle("{\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}"))!;
            Call("world.load", "{\"example\":\"empty\",\"seed\":1}");
            string Body(string name, double x) => "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"name\":\"" + name + "\",\"size\":[0.02,0.02,0.05],\"position\":[" + J(x) + ",0,0.1]}";
            var made = Call("world.edit", "{\"ops\":[" + Body("A", 0) + "," + Body("B", 0.2) + ",{\"op\":\"add_body\",\"shape\":\"box\",\"name\":\"C\",\"size\":[0.02,0.02,0.02],\"position\":[0.5,0,0.1]}]}");
            Assert.True(made["result"] != null, made.ToJsonString());
            var mated = Call("world.edit", "{\"ops\":[{\"op\":\"mate\",\"kind\":\"concentric\",\"a\":{\"object\":\"A\",\"kind\":\"axis\",\"at\":[0.01,0,0.02]},\"b\":{\"object\":\"B\",\"kind\":\"axis\",\"at\":[0,0.01,0.02]}}]}");
            Assert.True(mated["result"] != null, mated.ToJsonString());
            var refused = Call("world.edit", "{\"ops\":[{\"op\":\"mate\",\"kind\":\"concentric\",\"a\":{\"object\":\"A\"},\"b\":{\"object\":\"C\",\"kind\":\"axis\",\"at\":[0.01,0,0.01]}}]}");
            Assert.Contains("round", refused["error"]!.ToJsonString());

            string J(double x) => x.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
