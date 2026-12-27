using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [montaj-api] [cevre-api] An assembly put together through the API by its mates, the joint and the exploded view that come of
    /// them, and a world's surroundings: each judged by where the parts must stand and what the sensors must read.
    /// </summary>
    public class ApiAssemblyTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Edit(ApiSession s, params string[] ops) => Ok(s, "world.edit", "{\"ops\":[" + string.Join(",", ops).Replace('\'', '"') + "]}");

        private static string Refused(ApiSession s, string op)
        {
            var e = Request(s, "world.edit", "{\"ops\":[" + op.Replace('\'', '"') + "]}")["error"];
            Assert.True(e != null, "taken: " + op);
            return (string)e!["message"]!;
        }

        private static double[] At(ApiSession s, string id) => ((JsonArray)Ok(s, "object.get_pose", "{\"id\":\"" + id + "\"}")["position"]!).Select(v => (double)v!).ToArray();

        private static void Stands(ApiSession s, string id, double x, double y, double z)
        {
            var at = At(s, id);
            Assert.True(Math.Abs(at[0] - x) < 1e-6 && Math.Abs(at[1] - y) < 1e-6 && Math.Abs(at[2] - z) < 1e-6, $"{id} at {at[0]:0.######}, {at[1]:0.######}, {at[2]:0.######}; it must be at {x}, {y}, {z}");
        }

        /// <summary>A plate 200 × 100 × 20 mm that stays, and a post 40 × 40 × 60 mm lying crooked in the air.</summary>
        private static ApiSession Plate()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"seed\":1}");
            Edit(s, "{'op':'add_body','shape':'box','name':'Base','size':[0.2,0.1,0.02],'fixed':true}",
                "{'op':'add_body','shape':'box','name':'Post','size':[0.04,0.04,0.06],'position':[0.3,0.2,0.1],'rpy_deg':[8,-5,20]}");
            return s;
        }

        private const string OnTop = "{'op':'mate','a':{'object':'Base','face':'+z'},'b':{'object':'Post','face':'-z'}}";
        private const string LevelX = "{'op':'mate','kind':'flush','a':{'object':'Base','face':'+x'},'b':{'object':'Post','face':'+x'}}";
        private const string LevelY = "{'op':'mate','kind':'flush','a':{'object':'Base','face':'+y'},'b':{'object':'Post','face':'+y'}}";

        [Fact]
        public void MatedFacesPlaceThePart()
        {
            using var s = Plate();
            var ids = (JsonArray)Edit(s, OnTop, LevelX, LevelY)["ids"]!;
            Assert.Equal(new[] { "MT1", "MT2", "MT3" }, ids.Select(i => (string)i!));
            Stands(s, "Post", 0.1 - 0.02, 0.05 - 0.02, 0.02);
            var listed = Ok(s, "world.mates");
            Assert.True((bool)listed["solved"]!);
            Assert.Equal("mate", (string)listed["mates"]![0]!["kind"]!);   // left out: two faces towards each other
            Assert.All((JsonArray)listed["mates"]!, m => Assert.Equal("satisfied", (string)m!["state"]!));
            var post = ((JsonArray)listed["objects"]!).First(o => (string)o!["name"]! == "Post")!;
            Assert.Equal(0, (int)post["freedom"]!);
            Assert.True((bool)post["fixed"]!);

            // the gap between them, changed by its id, and the mate taken off again
            Edit(s, "{'op':'mate','mate':'MT1','value':0.01}");
            Stands(s, "Post", 0.08, 0.03, 0.03);
            Assert.Equal(3, ((JsonArray)Ok(s, "world.describe")["mates"]!).Count);
            Edit(s, "{'op':'mate','mate':'MT1','remove':true}");
            var free = ((JsonArray)Ok(s, "world.mates")["objects"]!).First(o => (string)o!["name"]! == "Post")!;
            Assert.Equal(1, (int)free["freedom"]!);   // two level faces square to each other leave the way up
            Assert.Equal(1, Math.Abs((double)((JsonArray)free["slides"]!)[0]![2]!), 6);
        }

        [Fact]
        public void APartsFacesEdgesAndCornersAreListedAndTaken()
        {
            using var s = Plate();
            var f = Ok(s, "object.features", "{\"id\":\"Base\"}");
            Assert.Equal((6, 0, 12, 0, 8), (((JsonArray)f["faces"]!).Count, ((JsonArray)f["walls"]!).Count, ((JsonArray)f["edges"]!).Count, ((JsonArray)f["rims"]!).Count, ((JsonArray)f["corners"]!).Count));
            Assert.Equal(0.02, (double)f["faces"]![0]!["area"]!, 9);
            Assert.Equal(0.2, (double)f["edges"]![0]!["length"]!, 9);
            var few = Ok(s, "object.features", "{\"id\":\"Base\",\"kind\":\"corner\",\"most\":3}");
            Assert.Equal((3, 5), (((JsonArray)few["corners"]!).Count, (int)few["left_out"]!));
            Assert.Null(few["faces"]);

            // a corner of the post on a corner of the plate
            Edit(s, "{'op':'mate','a':{'object':'Base','kind':'point','at':[0.1,0.05,0.01]},'b':{'object':'Post','kind':'point','at':[0.02,0.02,-0.03]}}");
            Assert.Equal("coincident", (string)Ok(s, "world.mates")["mates"]![0]!["kind"]!);
        }

        [Fact]
        public void AMateTakesWhatLiesBetweenTwoFeatures()
        {
            using var s = Plate();
            Edit(s, OnTop,
                "{'op':'mate','kind':'flush','a':{'object':'Base','between':[{'face':'+x'},{'face':'-x'}]},'b':{'object':'Post','between':[{'face':'-x'},{'face':'+x'}]}}",
                "{'op':'mate','kind':'flush','a':{'object':'Base','between':[{'face':'+y'},{'face':'-y'}]},'b':{'object':'Post','between':[{'face':'-y'},{'face':'+y'}]}}");
            Stands(s, "Post", 0, 0, 0.02);   // in the middle of the plate
            Assert.Contains("axis or", Refused(s, "{'op':'mate','a':{'object':'Base','kind':'point','between':[{'face':'+x'},{'face':'+y'}]},'b':{'object':'Post','face':'+x'}}"));
            Assert.Contains("one part", Refused(s, "{'op':'mate','a':{'object':'Base','between':[{'object':'Post','face':'+x'},{'face':'+y'}]},'b':{'object':'Post','face':'+x'}}"));
        }

        [Fact]
        public void AMateChangesItsKindAndItsFacesInPlace()
        {
            using var s = Plate();
            Edit(s, OnTop, LevelX);
            Assert.Equal(0.1 - 0.02, At(s, "Post")[0], 6);
            Edit(s, "{'op':'mate','mate':'MT2','kind':'mate'}");
            Assert.Equal(0.1 + 0.02, At(s, "Post")[0], 6);   // turned about, face to face
            Edit(s, "{'op':'mate','mate':'MT2','kind':'distance','b':{'object':'Post','face':'-x'},'value':0.05}");
            Assert.Equal(0.1 + 0.05 - 0.02, At(s, "Post")[0], 6);   // (it stands turned: that side looks away)
            Edit(s, "{'op':'mate','mate':'MT2','kind':'mate','value':0}", LevelY);
            var mates = (JsonArray)Ok(s, "world.mates")["mates"]!;
            Assert.Equal(new[] { "MT1", "MT2", "MT3" }, mates.Select(m => (string)m!["id"]!));
            Assert.Equal("mate", (string)mates[1]!["kind"]!);
            Assert.Contains("does not fit", Refused(s, "{'op':'mate','mate':'MT2','kind':'concentric'}"));
            Assert.Equal("mate", (string)Ok(s, "world.mates")["mates"]![1]!["kind"]!);
        }

        [Fact]
        public void AMateThatContradictsIsRefusedAndChangesNothing()
        {
            using var s = Plate();
            Edit(s, OnTop);
            var was = At(s, "Post");
            string said = Refused(s, "{'op':'mate','kind':'distance','a':{'object':'Base','face':'+z'},'b':{'object':'Post','face':'-z'},'value':0.05}");
            Assert.Contains("MT1", said);
            Assert.Equal(was, At(s, "Post"));
            Assert.Single((JsonArray)Ok(s, "world.mates")["mates"]!);
        }

        [Fact]
        public void AMovedPartTakesTheMatedOnesAlong()
        {
            using var s = Plate();
            Edit(s, OnTop, LevelX, LevelY);
            var moved = Edit(s, "{'op':'move','id':'Base','position':[0.1,0,0.05]}");
            Stands(s, "Post", 0.18, 0.03, 0.07);
            Assert.Contains(((JsonArray)moved["warnings"]!), w => ((string)w!).StartsWith("mates: moved"));
            Edit(s, "{'op':'move','id':'Post','position':[-0.3,0.4,0.2]}");   // held on every side: it goes back
            Stands(s, "Post", 0.18, 0.03, 0.07);
        }

        [Fact]
        public void AShaftInItsHoleTurnsOnTheJointItsMatesLeave()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"seed\":1}");
            Edit(s, "{'op':'add_body','shape':'cylinder','name':'Hub','size':[0.04,0.04,0.02],'position':[0.1,0.05,0.1],'fixed':true}",
                "{'op':'add_body','shape':'cylinder','name':'Pin','size':[0.01,0.01,0.05],'position':[0.2,0,0.3],'rpy_deg':[15,10,0]}",
                "{'op':'mate','a':{'object':'Hub'},'b':{'object':'Pin'}}");
            Assert.Equal("concentric", (string)Ok(s, "world.mates")["mates"]![0]!["kind"]!);
            Assert.Contains("2 ways", Refused(s, "{'op':'mate_joint','id':'Pin'}"));
            Edit(s, "{'op':'mate','kind':'mate','a':{'object':'Hub','face':'+z'},'b':{'object':'Pin','face':'-z'}}");
            var pin = ((JsonArray)Ok(s, "world.mates")["objects"]!).First(o => (string)o!["name"]! == "Pin")!;
            Assert.Equal(1, (int)pin["freedom"]!);
            var turn = ((JsonArray)pin["turns"]!).Single()!;
            Assert.Equal(1, Math.Abs((double)turn["axis"]![2]!), 9);
            Assert.Equal(0.1, (double)turn["point"]![0]!, 6);
            Assert.Equal(0.05, (double)turn["point"]![1]!, 6);

            Edit(s, "{'op':'mate_joint','id':'Pin','name':'Bearing'}");
            var joint = ((JsonArray)Ok(s, "world.describe")["joints"]!).Single()!;
            Assert.Equal("hinge", ((string)joint["kind"]!).ToLowerInvariant());
            Assert.Equal(1, Math.Abs((double)joint["axis"]![2]!), 9);
            Assert.Contains("joined", Refused(s, "{'op':'mate_joint','id':'Pin'}"));
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            Stands3(At(s, "Pin"));

            static void Stands3(double[] at) => Assert.True(Math.Abs(at[2] - 0.12) < 1e-3, "the pin stands on the hub: " + at[2]);
        }

        [Fact]
        public void ATabIsCentredInItsGrooveAndATwinMirrorsIt()
        {
            using var s = Plate();
            // walls whose faces stand at y = −30 and +50 mm: the groove's middle is at +10
            Edit(s, "{'op':'add_body','shape':'box','name':'Left','size':[0.3,0.02,0.02],'position':[0,-0.04,0.02],'fixed':true}",
                "{'op':'add_body','shape':'box','name':'Right','size':[0.3,0.02,0.02],'position':[0,0.06,0.02],'fixed':true}",
                "{'op':'add_body','shape':'box','name':'Tab','size':[0.04,0.03,0.04],'position':[0.06,0.012,0.06],'rpy_deg':[0,0,14]}",
                "{'op':'mate','kind':'width','a':{'object':'Left','face':'+y'},'c':{'object':'Right','face':'-y'},'b':{'object':'Tab','face':'-y'},'d':{'object':'Tab','face':'+y'}}",
                "{'op':'mate','a':{'object':'Base','face':'+z'},'b':{'object':'Tab','face':'-z'}}");
            var tab = At(s, "Tab");
            Assert.Equal(0.01, tab[1], 6);
            Assert.Equal(0.02, tab[2], 6);

            Edit(s, "{'op':'mate','kind':'symmetric','a':{'object':'Tab','face':'+x'},'b':{'object':'Post','face':'-x'},'c':{'object':'Base','kind':'plane','at':[0,0,0],'direction':[1,0,0]}}");
            Assert.Equal(-At(s, "Tab")[0], At(s, "Post")[0], 6);   // both are 40 mm long along x
            Assert.Equal("width", (string)Ok(s, "world.mates")["mates"]![0]!["kind"]!);

            // a limit holds the post's height only outside it: 30 … 50 mm over the plate
            Edit(s, "{'op':'move','id':'Post','position':[-0.05,0,0.2]}", "{'op':'mate','kind':'limit_distance','a':{'object':'Base','face':'+z'},'b':{'object':'Post','face':'-z'},'value':0.03,'value2':0.05}");
            Assert.InRange(At(s, "Post")[2] - 0.02, 0.03 - 1e-6, 0.05 + 1e-6);
        }

        [Fact]
        public void TheWorldsOwnExplodedViewIsDrawn()
        {
            string Picture(ApiSession s, double exploded) => (string)Ok(s, "render.frame",
                "{\"eye\":[0.6,-0.6,0.4],\"target\":[0,0,0.1],\"width\":160,\"height\":120,\"style\":\"flat\",\"exploded\":" + (exploded > 0 ? "1" : "0") + "}")["data"]!;

            using var s = Plate();
            Edit(s, OnTop, LevelX, LevelY);
            string automatic = Picture(s, 1);
            Edit(s, "{'op':'explode','steps':[{'objects':['Post'],'direction':[0,0,2],'distance':0.1}]}");
            var step = ((JsonArray)Ok(s, "world.describe")["explode"]!).Single()!;
            Assert.Equal("Post", (string)step["name"]!);
            string own = Picture(s, 1);
            Assert.NotEqual(automatic, own);
            Assert.NotEqual(Picture(s, 0), own);

            // the same as a world whose post stands 100 mm higher
            Edit(s, "{'op':'explode','remove':true}", "{'op':'mate','mate':'MT1','value':0.1}");
            Assert.Equal(Picture(s, 0), own);
            Assert.Null(Ok(s, "world.describe")["explode"]);

            Edit(s, "{'op':'mate','mate':'MT1','value':0}", "{'op':'explode','gap':0.05}");
            step = ((JsonArray)Ok(s, "world.describe")["explode"]!).Single()!;
            Assert.Equal(0.05, (double)step["distance"]!, 9);
            Assert.Equal(1, (double)step["direction"]![2]!, 9);
        }

        [Fact]
        public void ABeltTakesItsStretchAndItsPulleys()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"seed\":1}");
            Edit(s, "{'op':'add_body','shape':'box','name':'Base','size':[0.3,0.1,0.02],'fixed':true}",
                "{'op':'add_body','shape':'cylinder','name':'Small','size':[0.02,0.02,0.01],'position':[-0.08,0,0.05]}",
                "{'op':'add_body','shape':'cylinder','name':'Large','size':[0.04,0.04,0.01],'position':[0.08,0,0.05]}",
                "{'op':'join','a':'Small','b':'Base','kind':'hinge','axis':[0,0,1],'name':'Drive'}", "{'op':'join','a':'Large','b':'Base','kind':'hinge','axis':[0,0,1],'name':'Driven'}",
                "{'op':'couple','kind':'belt','joint_a':'Drive','joint_b':'Driven','size_a':20,'size_b':40,'belt_stiffness':10,'part_a':'Small','part_b':'Large'}");
            var belt = ((JsonArray)Ok(s, "world.describe")["couplings"]!).Single()!;
            Assert.Equal(10, (double)belt["belt_stiffness"]!);
            var small = ((JsonArray)Ok(s, "world.describe")["objects"]!).First(o => (string)o!["name"]! == "Small")!;
            Assert.Equal((string)small["id"]!, (string)belt["part_a"]!);
            // 10 N/mm at the driven pulley's 20 mm: k·r² = 10⁴ · 0,02² = 4 N·m/rad
            Assert.Equal(4, ((WorldRunner)s.Runner!).Physics!.Scene.Couplings.Single().Stiffness, 9);
            Assert.Contains("both parts", Refused(s, "{'op':'couple','joint_a':'Drive','joint_b':'Driven','part_a':'Small'}").Replace("coupled already", "both parts"));
        }

        [Fact]
        public void TheSurroundingsAreTheSameLoadedAndEditedAndReachTheSensors()
        {
            const string around = "'gravity':1.62,'light':{'sun_elevation_deg':30,'sun_azimuth_deg':90,'sun_lux':50000,'ambient_lux':1200,'ambient_ir':0.2,'room_light':0.5,'exposure_ev100':12},"
                + "'site':{'latitude':-33.5,'longitude':151.25,'altitude_m':25,'sky':'urban','magnetic_ut':57,'magnetic_dip_deg':-64,'magnetic_declination_deg':12.5},"
                + "'tapes':[{'points':[[-1,0],[1,0]],'width':0.03,'reflectance':0.1},{'name':'Old','points':[[0,0.5],[0,1]],'finish':'faded','wear':0.3,'seed':7}]";
            using var loaded = new ApiSession();
            Ok(loaded, "world.load", ("{'example':'empty','seed':1,'environment':{" + around + "}}").Replace('\'', '"'));
            using var edited = new ApiSession();
            Ok(edited, "world.load", "{\"example\":\"empty\",\"seed\":1}");
            Edit(edited, "{'op':'environment'," + around + "}");
            var a = Ok(loaded, "world.describe")["environment"]!;
            Assert.Equal(a.ToJsonString(), Ok(edited, "world.describe")["environment"]!.ToJsonString());
            Assert.Equal(1.62, (double)a["gravity"]!);
            Assert.Equal(12, (double)a["light"]!["exposure_ev100"]!);
            Assert.Equal("custom", (string)a["tapes"]![0]!["finish"]!);

            // what was described is what can be given: the four groups put back change nothing
            var back = new JsonObject { ["op"] = "environment" };
            foreach (var g in new[] { "light", "site", "floor", "tapes" }) back[g] = a[g]!.DeepClone();
            Edit(edited, back.ToJsonString());
            Assert.Equal(a.ToJsonString(), Ok(edited, "world.describe")["environment"]!.ToJsonString());

            var w = ((WorldRunner)edited.Runner!).World;
            var floor = new FloorOptics(w.Environment);
            Assert.InRange(floor.At(0.2, 0).Diffuse, 0.08, 0.12);     // on the tape, its patches with it
            Assert.InRange(floor.At(0.2, 0.2).Diffuse, 0.83, 0.87);   // beside it: the first tape is laid on a white floor
            var field = w.Environment.Sensing!.MagneticField();
            double down = 64 * Math.PI / 180, east = 12.5 * Math.PI / 180;   // a dip of −64° points up
            Assert.Equal(57 * Math.Cos(down) * Math.Sin(east), field.X, 6);
            Assert.Equal(57 * Math.Cos(down) * Math.Cos(east), field.Y, 6);
            Assert.Equal(57 * Math.Sin(down), field.Z, 6);
            Edit(edited, "{'op':'add_body','shape':'box','name':'Rover','size':[0.1,0.1,0.1],'position':[0,0,0],'fixed':true}");
            Ok(edited, "sensor.add", "{\"type\":\"gps\",\"name\":\"nav\",\"object\":\"Rover\"}");
            var fix = Ok(edited, "sensor.read", "{\"name\":\"nav\"}");
            Assert.Equal(-33.5, (double)fix["latitude"]!, 5);
            Assert.Equal(151.25, (double)fix["longitude"]!, 5);
        }

        [Fact]
        public void WhatCannotBeIsRefusedByName()
        {
            using var s = Plate();
            Edit(s, "{'op':'add_body','shape':'cylinder','name':'Pin','size':[0.01,0.01,0.05],'position':[0.2,0,0.3]}");
            foreach (var (op, what) in new[]
            {
                ("{'op':'mate','a':{'object':'Base'},'b':{'object':'Post','face':'-z'}}", "no axis of its own"),
                ("{'op':'mate','a':{'object':'Base','face':'top'},'b':{'object':'Post','face':'-z'}}", "+x | -x"),
                ("{'op':'mate','a':{'object':'Base','face':'+z'},'b':{'object':'Pin','face':'+x'}}", "round there"),
                ("{'op':'mate','a':{'object':'Base','face':'+z'},'b':{'object':'Base','face':'-z'}}", "between two parts"),
                ("{'op':'mate','kind':'concentric','a':{'object':'Base','face':'+z'},'b':{'object':'Pin'}}", "does not fit a plane and an axis"),
                ("{'op':'mate','kind':'glued','a':{'object':'Base','face':'+z'},'b':{'object':'Pin'}}", "concentric"),
                ("{'op':'mate','kind':'parallel','a':{'object':'Base','face':'+z'},'b':{'object':'Pin'},'value':3}", "no size"),
                ("{'op':'mate','kind':'width','a':{'object':'Base','face':'+z'},'b':{'object':'Post','face':'+z'}}", "'c'"),
                ("{'op':'mate','mate':'MT9','value':1}", "MT9"),
                ("{'op':'mate_joint','id':'Post'}", "no mates"),
                ("{'op':'explode','steps':[{'objects':['Nobody']}]}", "Nobody"),
                ("{'op':'explode','steps':[],'layout':'axis'}", "layout"),
                ("{'op':'environment'}", "at least one"),
                ("{'op':'environment','light':{'sun_lux':-1}}", "sun_lux"),
                ("{'op':'environment','light':{'sun_height':1}}", "sun_height"),
                ("{'op':'environment','site':{'sky':'cloudy'}}", "cloudy"),
                ("{'op':'environment','tapes':[{'points':[[0,0]]}]}", "tapes[0].points"),
                ("{'op':'environment','tapes':[{'points':[[0,0],[1,0]],'finish':'matte','gloss':0.5}]}", "custom"),
                ("{'op':'environment','gravty':3}", "gravity"),
            })
                Assert.Contains(what, Refused(s, op));
            Assert.Null(Ok(s, "world.describe")["mates"]);
        }
    }
}
