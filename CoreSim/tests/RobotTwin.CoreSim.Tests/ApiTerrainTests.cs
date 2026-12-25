using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[arazi-api] A world's ground made and shaped through the API, judged by what each tool must leave, and by what rolls on it.</summary>
    public class ApiTerrainTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();

        private static JsonNode? Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson.Replace('\'', '"'));
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"];
        }

        private static JsonNode Edit(ApiSession s, params string[] ops) => Ok(s, "world.edit", "{'ops':[" + string.Join(",", ops) + "]}")!;

        private static string Terrain(string tool, string rest = "") => "{'op':'terrain','tool':'" + tool + "'" + (rest.Length > 0 ? "," + rest : string.Empty) + "}";

        private static ApiSession World(string environment = "", params string[] ops)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','seed':1" + (environment.Length > 0 ? ",'environment':{" + environment + "}" : string.Empty) + "}");
            if (ops.Length > 0) Edit(s, ops);
            return s;
        }

        private static (double Z, double Slope, string Layer) At(ApiSession s, double x, double y)
        {
            var p = Ok(s, "terrain.sample", FormattableString.Invariant($"{{'points':[[{x},{y}]]}}"))![0]!;
            return ((double)p["z"]!, (double)p["slope_deg"]!, (string)p["layer"]!);
        }

        private static double[][] Heights(ApiSession s) => ((JsonArray)Ok(s, "terrain.describe", "{'heights':true}")!["heights"]!).Select(r => ((JsonArray)r!).Select(h => (double)h!).ToArray()).ToArray();

        private const string Flat = "{'op':'terrain','tool':'create','width':4,'depth':3,'cell':0.05,'layer':'asphalt'}";

        [Fact]
        public void EachToolLeavesTheGroundItMust()
        {
            using var s = World(ops: Flat);
            var t = Ok(s, "world.describe")!["terrain"]!;
            Assert.Equal((81, 61), ((int)t["columns"]!, (int)t["rows"]!));
            Assert.Equal((4.0, 3.0), (Math.Round((double)t["width"]!, 9), Math.Round((double)t["depth"]!, 9)));
            Assert.Equal("asphalt", (string)t["layers"]![0]!["id"]!);

            // a soft brush: its whole height in the middle, half of it at half its radius (3t² − 2t³ at t = ½)
            Edit(s, Terrain("raise", "'points':[[0,0]],'radius':0.4,'hardness':0,'amount':0.1"));
            Assert.Equal(0.1, At(s, 0, 0).Z, 6);
            Assert.Equal(0.05, At(s, 0.2, 0).Z, 6);
            Assert.Equal(0, At(s, 0.4, 0).Z, 6);

            Edit(s, Terrain("flatten", "'points':[[0,0]],'radius':1,'hardness':1,'shape':'square','height':0"), Terrain("stamp", "'kind':'pothole','points':[[-1,0],[1,0]],'height':0.04,'length':0.4"));
            Assert.Equal(-0.04, At(s, -1, 0).Z, 6);
            Assert.Equal(-0.04, At(s, 1.05, 0).Z, 6);   // its bottom is flat
            Assert.Equal(0, At(s, 0, 0).Z, 6);

            // a ramp up to 200 mm over 2 m, tan⁻¹ 0,1 steep
            Edit(s, Terrain("flatten", "'points':[[0,0]],'radius':5,'hardness':1,'height':0"), Terrain("ramp", "'from':[-1,0,0],'to':[1,0,0.2],'width':1,'hardness':1"));
            Assert.Equal(0.1, At(s, 0, 0).Z, 6);
            Assert.Equal(Math.Atan(0.1) * 180 / Math.PI, At(s, 0.33, 0.21).Slope, 4);

            Edit(s, Terrain("terrace", "'points':[[0,0]],'radius':5,'hardness':1,'step':0.05"));
            Assert.Equal(0.05, At(s, -0.4, 0).Z, 6);   // 60 mm on the ramp: on the flat of the 50 mm step

            Edit(s, Terrain("paint", "'points':[[1.5,1]],'radius':0.3,'hardness':1,'layer':'sand'"));
            Assert.Equal("sand", At(s, 1.5, 1).Layer);
            Assert.Equal("asphalt", At(s, 0, 1).Layer);
            Edit(s, Terrain("road", "'points':[[-1.8,-1.2],[1.8,-1.2]],'width':0.4,'layer':'concrete'"));
            Assert.Equal("concrete", At(s, 0.7, -1.2).Layer);
            Edit(s, Terrain("fill", "'layer':'ice'"));
            Assert.Equal("ice", At(s, 1.5, 1).Layer);

            Edit(s, Terrain("remove"));
            Assert.Null(Ok(s, "terrain.describe"));
            Assert.Null(Ok(s, "world.describe")!["terrain"]);
            Ok(s, "edit.undo");
            Assert.Equal("ice", At(s, 1.5, 1).Layer);
        }

        [Fact]
        public void ErosionMovesTheSoilAndMakesNone()
        {
            using var s = World(ops: new[] { "{'op':'terrain','tool':'create','width':3,'depth':3,'cell':0.05,'layer':'sand'}", Terrain("raise", "'points':[[0,0]],'radius':0.5,'hardness':0.6,'amount':0.5") });
            var before = Heights(s);
            Edit(s, Terrain("erode", "'points':[[0,0]],'radius':2.5,'hardness':1,'passes':1000,'amount':1,'repose_deg':30"));
            var after = Heights(s);
            double sum0 = before.Sum(r => r.Sum()), sum1 = after.Sum(r => r.Sum());
            Assert.Equal(sum0, sum1, sum0 * 1e-4);
            double steepest = 0;
            for (int r = 0; r < after.Length; r++)
                for (int c = 1; c < after[r].Length; c++) steepest = Math.Max(steepest, Math.Abs(after[r][c] - after[r][c - 1]) / 0.05);
            Assert.InRange(Math.Atan(steepest) * 180 / Math.PI, 25, 32);
            Assert.Equal(0, before[30][44], 6);
            Assert.True(after[30][44] > 0.02, "its foot spread: 0.7 m out the ground rose by " + after[30][44]);
        }

        [Fact]
        public void HeightsReadBackAreTheOnesGiven()
        {
            using var a = World(ops: new[] { Flat, Terrain("noise", "'points':[[0,0]],'radius':3,'hardness':1,'amount':0.05,'scale':0.3"), Terrain("stamp", "'kind':'kerb','points':[[0.5,0.2]],'angle_deg':30") });
            var heights = (JsonArray)Ok(a, "terrain.describe", "{'heights':true}")!["heights"]!;
            Assert.True(heights.SelectMany(r => (JsonArray)r!).Max(h => (double)h!) > 0.03);
            using var b = World(ops: Terrain("create", "'cell':0.05,'layer':'asphalt','heights':" + heights.ToJsonString()));
            Assert.Equal(Ok(a, "world.describe")!["terrain"]!.ToJsonString(), Ok(b, "world.describe")!["terrain"]!.ToJsonString());
            Assert.Equal(heights.ToJsonString(), Ok(b, "terrain.describe", "{'heights':true}")!["heights"]!.ToJsonString());

            // made larger on one side it stays where it is, resampled it is the same ground
            var (z, _, _) = At(a, 0.52, 0.23);
            Edit(a, Terrain("extend", "'east':1"));
            Assert.Equal(z, At(a, 0.52, 0.23).Z, 6);
            Assert.Equal(5, (double)Ok(a, "terrain.describe")!["width"]!, 6);
            double left = At(a, 1, 0).Z;
            Edit(a, Terrain("resample", "'cell':0.025"));
            Assert.Equal(left, At(a, 1, 0).Z, 6);
        }

        [Fact]
        public void ABallRollsDownTheRampThatWasLaid()
        {
            // on ice's hardest neighbour, asphalt: it rolls without slipping, a = 5/7·g·(sin θ − what the ground's rolling holds)
            using var s = World(ops: new[]
            {
                Flat, Terrain("ramp", "'from':[-1.9,0,0],'to':[1.9,0,0.38],'width':2,'hardness':1"),
                "{'op':'add_body','shape':'sphere','name':'Ball','size':[0.1,0.1,0.1],'material':'ÇELİK','position':[1,0,0]}", "{'op':'ground','id':'Ball'}"
            });
            double X() => (double)Ok(s, "object.get_pose", "{'id':'Ball'}")!["position"]![0]!;
            double Z() => (double)Ok(s, "object.get_pose", "{'id':'Ball'}")!["position"]![2]!;
            Assert.Equal(0.29, Z(), 3);
            Ok(s, "sim.step", "{'dt':0.01,'steps':100}");
            double gone = 1 - X(), theta = Math.Atan(0.1), free = 0.5 * 5.0 / 7 * 9.81 * Math.Sin(theta) * Math.Cos(theta);
            Assert.True(gone > 0.75 * free && gone < 1.02 * free, $"rolled {gone:0.000} m in a second; without losses {free:0.000} m");
            Assert.InRange(Z() - (0.29 - 0.1 * gone), -0.004, 0.004);   // along the ground
        }

        [Fact]
        public void PropsAndObjectsStandOnTheGroundAndWhatIsCoveredIsSaid()
        {
            using var s = World(ops: new[] { Flat, Terrain("ramp", "'from':[-1.9,0,0],'to':[1.9,0,0.38],'width':2,'hardness':1") });
            var ids = (JsonArray)Edit(s, "{'op':'add_prop','prop':'cone','x':0.5,'y':0.2,'name':'Gate'}", "{'op':'add_prop','prop':'wall','x':-0.5,'y':0,'yaw_deg':90,'size':[0.5,0.04,0.2],'align':true}",
                "{'op':'add_body','shape':'box','name':'Crate','size':[0.1,0.1,0.1],'position':[1,0,2]}", "{'op':'ground','id':'Crate','align':true}")["ids"]!;
            double[] Pose(string id, string what) => ((JsonArray)Ok(s, "object.get_pose", "{'id':'" + id + "'}")![what]!).Select(v => (double)v!).ToArray();
            Assert.Equal(0.24, Pose("Gate", "position")[2], 5);
            Assert.Equal(0.14, Pose((string)ids[1]!, "position")[2], 5);   // fixed, and in convex pieces: it has its place all the same
            Assert.Equal(new double[] { 0, 0, 0 }, Pose((string)ids[1]!, "linear_velocity"));
            Ok(s, "sensor.add", "{'type':'imu','name':'on wall','object':'" + ids[1] + "'}");
            Assert.Equal(0.29, Pose("Crate", "position")[2], 5);
            void Measures(double x, double y, double z)
            {
                var size = MeshModel.FromEmbedded(((WorldRunner)s.Runner!).World.Find((string)ids[1]!)!.Mesh!).Bounds.Size;
                Assert.Equal((x, y, z), (Math.Round(size.X, 5), Math.Round(size.Y, 5), Math.Round(size.Z, 5)));
            }

            Measures(0.5, 0.04, 0.2);
            Edit(s, "{'op':'set','id':'" + ids[1] + "','size':[0.8,0.05,0.3]}");
            Measures(0.8, 0.05, 0.3);
            Assert.Equal(-Math.Atan(0.1), Pose("Crate", "rpy")[1], 4);   // its nose up the slope

            var said = Edit(s, Terrain("raise", "'points':[[1,0]],'radius':0.3,'hardness':1,'amount':0.2"))["warnings"]!;
            Assert.Contains("foot of Crate (", (string)said[0]!);
            Assert.Null(Edit(s, "{'op':'ground','id':'Crate'}")["warnings"]);
            Assert.Null(Edit(s, Terrain("raise", "'points':[[1,0]],'radius':0.3,'hardness':1,'amount':-0.1"))["warnings"]);
        }

        [Fact]
        public void TheSoilsBearingIsThisWorldsNotTheEarths()
        {
            foreach (var (g, env) in new[] { (9.80665, ""), (1.62, "'gravity':1.62") })
            {
                using var s = World(env, "{'op':'terrain','tool':'create','width':2,'depth':2,'layer':'sand'}");
                var layer = TerrainLayers.Find("sand")!;
                var soil = layer.SoilAt(layer.Moisture)!.Value;
                double weight = env.Length > 0 ? g : (double)Ok(s, "world.describe")!["environment"]!["gravity"]!;
                double phi = soil.FrictionAngle * Math.PI / 180, nq = Math.Exp(Math.PI * Math.Tan(phi)) * Math.Pow(Math.Tan(Math.PI / 4 + phi / 2), 2);
                double q = soil.Cohesion * (nq - 1) / Math.Tan(phi) + 0.5 * layer.BulkDensity * weight * 0.01 * 2 * (nq + 1) * Math.Tan(phi);   // Terzaghi's strip, 10 mm wide
                Assert.Equal(q / 1000, (double)Ok(s, "terrain.soil", "{'x':0,'y':0}")!["bearing_kpa"]!, 6);
            }
        }

        /// <summary>[engebeli-api] Uneven ground from the API: rises over a flat bottom, bumps of a centimetre on them, the same each time.</summary>
        [Fact]
        public void UnevenGroundIsTheSameEachTime()
        {
            string uneven = Terrain("create", "'width':8,'depth':6,'uneven':true");
            using var a = World(ops: uneven);
            using var b = World(ops: uneven);
            var ground = Ok(a, "terrain.describe", "{'heights':true}")!;
            Assert.Equal(ground.ToJsonString(), Ok(b, "terrain.describe", "{'heights':true}")!.ToJsonString());
            double low = (double)ground["min"]!, high = (double)ground["max"]!;
            Assert.InRange(low, -0.013, 0);
            Assert.InRange(high, 0.05, 0.2);
            using var flat = World(ops: Terrain("create", "'width':8,'depth':6"));
            Assert.Equal(0, (double)Ok(flat, "terrain.describe")!["max"]!);
        }

        [Fact]
        public void WhatCannotBeIsRefusedByName()
        {
            using var bare = World();
            string Refused(ApiSession s, string op)
            {
                var e = Request(s, "world.edit", ("{'ops':[" + op + "]}").Replace('\'', '"'))["error"];
                Assert.True(e != null, "taken: " + op);
                return (string)e!["message"]!;
            }

            Assert.Contains("no terrain yet", Refused(bare, Terrain("raise", "'points':[[0,0]],'amount':0.1")));
            Assert.Equal(0, (double)Ok(bare, "terrain.sample", "{'points':[[0,0]]}")![0]!["z"]!);
            using var s = World(ops: Flat);
            string was = Ok(s, "terrain.describe", "{'heights':true}")!.ToJsonString();
            foreach (var (op, what) in new[]
            {
                (Terrain("dig"), "raise"), (Terrain("raise", "'points':[[0,0]]"), "'amount'"), (Terrain("raise", "'points':[[9,9]],'amount':0.1"), "goes from (-2, -1.5) to (2, 1.5)"),
                (Terrain("raise", "'points':[],'amount':0.1"), "points"), (Terrain("raise", "'points':[[0,0,0]],'amount':0.1"), "points[0]"), (Terrain("raise", "'points':[[0,0]],'amount':0.1,'layer':'sand'"), "not a field of terrain 'raise'"),
                (Terrain("paint", "'points':[[0,0]],'layer':'sandd'"), "sand"), (Terrain("paint", "'points':[[0,0]]"), "'layer'"), (Terrain("smooth", "'points':[[0,0]],'shape':'star'"), "square"),
                (Terrain("smudge", "'points':[[0,0]]"), "2 … 10000"), (Terrain("ramp", "'from':[0,0],'to':[0.01,0]"), "a cell (0.05 m)"), (Terrain("stamp", "'kind':'hole','points':[[0,0]]"), "pothole"),
                (Terrain("extend"), "west"), (Terrain("extend", "'east':2000,'north':2000"), "2049"), (Terrain("create", "'heights':[[0,0],[0]],'cell':0.1"), "heights[1]"),
                (Terrain("create", "'heights':[[0,0],[0,0]]"), "'cell'"), (Terrain("create", "'heights':[[0,0],[0,1e9]],'cell':0.1"), "heights[1][1]"),
                (Terrain("create", "'heights':[[0,0],[0,0]],'cell':0.1,'width':3"), "width"), (Terrain("create", "'heights':[[0,0],[0,0]],'cell':0.1,'uneven':true"), "uneven"), ("{'op':'add_prop','prop':'tre','x':0,'y':0}", "tree"), ("{'op':'add_prop','prop':'tree','x':0}", "'y'"),
                ("{'op':'ground','id':'Nobody'}", "Nobody"),
            })
                Assert.Contains(what, Refused(s, op));
            Assert.Equal(was, Ok(s, "terrain.describe", "{'heights':true}")!.ToJsonString());

            // finer than a terrain can be: it is laid coarser, and says so
            Assert.Contains("2049", (string)Edit(s, Terrain("create", "'width':50,'depth':50,'cell':0.02"))["warnings"]![0]!);
        }
    }
}
