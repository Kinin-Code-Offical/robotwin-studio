using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gercek-yuzey] geometry.clashes, geometry.clearance and geometry.hole_alignment: what the parts' own surfaces share, leave between
    /// them and line up, where the parts are now.
    /// </summary>
    public class ApiClashTests
    {
        private static JsonObject Answer(ApiSession s, string method, JsonObject? args = null) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            var r = Answer(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static ApiSession Load(WorldDocument w)
        {
            var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() });
            return s;
        }

        private static double Mm(JsonNode? n) => (double)n! * 1000;

        /// <summary>A 30 × 30 × 5 mm plate with a hole of 1.6 mm radius at x.</summary>
        private static MeshModel Plate(double x) =>
            Csg.Difference(PrimitiveBuilder.Box(30, 30, 5), PrimitiveBuilder.Cylinder(1.6, 8, 32).Translate(new Vec3(x, 0, 0))).ToMeshModel();

        [Fact]
        public void TwoBoxesInEachOtherShareWhatTheirSidesSay()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var a = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.1 }, "PLA");
            var b = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.018, Y = 0.005, Z = 0.1 }, "PLA");
            w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.2, Z = 0.1 }, "PLA");
            var s = Load(w);
            var one = Assert.Single(Ok(s, "geometry.clashes").AsArray())!;
            Assert.Equal(new[] { a.Id, b.Id }.OrderBy(x => x), new[] { (string)one["a"]!, (string)one["b"]! }.OrderBy(x => x));
            Assert.InRange((double)one["volume_m3"]! * 1e9, 2 * 15 * 20 * 0.99, 2 * 15 * 20 * 1.01);
            Assert.InRange(Mm(one["depth_m"]), 1.99, 2.01);
            Assert.InRange(Mm(one["centre"]![0]), 8.95, 9.05);
            Assert.InRange(Mm(one["max"]![0]) - Mm(one["min"]![0]), 1.95, 2.05);
            Assert.False((bool)one["joined"]!);

            Assert.Empty(Ok(s, "geometry.clashes", new JsonObject { ["min_depth_m"] = 0.003 }).AsArray());
            Assert.Empty(Ok(s, "geometry.clashes", new JsonObject { ["objects"] = new JsonArray(w.Objects[2].Id) }).AsArray());
            Assert.Single(Ok(s, "geometry.clashes", new JsonObject { ["objects"] = new JsonArray(b.Id) }).AsArray());
            Assert.True(Answer(s, "geometry.clashes", new JsonObject { ["objects"] = new JsonArray("yok") })["error"] != null);

            var near = Assert.Single(Ok(s, "geometry.clearance").AsArray())!;
            Assert.True((bool)near["overlapping"]!);
            Assert.Equal(0, (double)near["gap_m"]!);
            Assert.Empty(Ok(s, "geometry.clearance", new JsonObject { ["overlapping"] = false }).AsArray());
        }

        [Fact]
        public void FacesThatOnlyTouchAreToldWhenAskedFor()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.1 }, "PLA");
            w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.02, Z = 0.1 }, "PLA");
            var s = Load(w);
            Assert.Empty(Ok(s, "geometry.clashes").AsArray());
            var one = Assert.Single(Ok(s, "geometry.clashes", new JsonObject { ["touching"] = true }).AsArray())!;
            Assert.InRange((double)one["volume_m3"]!, 0, 1e-12);
            Assert.False((bool)Assert.Single(Ok(s, "geometry.clearance").AsArray())!["overlapping"]!);
        }

        [Fact]
        public void TheGapIsWhereThePartsAreNow()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var a = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.1 }, "PLA");
            var b = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.0205, Z = 0.1 }, "PLA");
            var s = Load(w);
            var one = Assert.Single(Ok(s, "geometry.clearance").AsArray())!;
            Assert.InRange(Mm(one["gap_m"]), 0.499, 0.501);
            Assert.InRange(Math.Abs(Mm(one["point_b"]![0]) - Mm(one["point_a"]![0])), 0.499, 0.501);
            Assert.Empty(Ok(s, "geometry.clearance", new JsonObject { ["min_m"] = 0.0004 }).AsArray());

            Ok(s, "object.set_pose", new JsonObject { ["id"] = b.Id, ["position"] = new JsonArray(0.0203, 0, 0.1) });
            Assert.InRange(Mm(Assert.Single(Ok(s, "geometry.clearance").AsArray())!["gap_m"]), 0.29, 0.31);
            Ok(s, "object.set_pose", new JsonObject { ["id"] = b.Id, ["position"] = new JsonArray(0.019, 0, 0.1) });
            Assert.InRange(Mm(Assert.Single(Ok(s, "geometry.clashes").AsArray())!["depth_m"]), 0.98, 1.02);
            Assert.NotEqual(a.Id, b.Id);
        }

        [Fact]
        public void PartsAJointTiesAreToldOnlyWhenAskedFor()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var a = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.1 }, "PLA");
            var b = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.018, Z = 0.1 }, "PLA");
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = a.Id, ObjectB = b.Id });
            var s = Load(w);
            Assert.Empty(Ok(s, "geometry.clashes").AsArray());
            Assert.Empty(Ok(s, "geometry.clearance").AsArray());
            Assert.True((bool)Assert.Single(Ok(s, "geometry.clashes", new JsonObject { ["joined"] = true }).AsArray())!["joined"]!);
            Assert.True((bool)Assert.Single(Ok(s, "geometry.clearance", new JsonObject { ["joined"] = true }).AsArray())!["joined"]!);
        }

        [Fact]
        public void HolesOffEachOthersAxisAreToldWithHowFar()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.AddModel(Plate(5), "alt.stl", new WorldPose { Z = 0.1 });
            var top = w.AddModel(Plate(5.4), "ust.stl", new WorldPose { Z = 0.105 });
            var s = Load(w);
            var one = Assert.Single(Ok(s, "geometry.hole_alignment").AsArray())!;
            Assert.InRange(Mm(one["off_m"]), 0.38, 0.42);
            Assert.InRange(Mm(one["diameter_a_m"]), 3.15, 3.25);
            Assert.Empty(Ok(s, "geometry.hole_alignment", new JsonObject { ["max_m"] = 0.0003 }).AsArray());

            // lifted by 3 mm: past the washer's gap, until that is allowed
            Ok(s, "object.set_pose", new JsonObject { ["id"] = top.Id, ["position"] = new JsonArray(0, 0, 0.108) });
            Assert.Empty(Ok(s, "geometry.hole_alignment").AsArray());
            Assert.Single(Ok(s, "geometry.hole_alignment", new JsonObject { ["axial_gap_m"] = 0.004 }).AsArray());
        }
    }
}
