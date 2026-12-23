using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [duyu-rastgele] The API's sensors in worlds put together at random, against what the geometry says: a picture's pixels
    /// turned back into points by the numbers the reading gives lie on the things that are there, and what is mounted on a
    /// turning body moves as the point it is mounted on does.
    /// </summary>
    public class RandomSensorTests
    {
        private static JsonNode Ok(ApiSession s, string method, JsonObject? p = null)
        {
            var r = JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p ?? new JsonObject() }.ToJsonString())!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonArray V(Vec3 v) => new JsonArray(v.X, v.Y, v.Z);

        private static Vec3 P(JsonNode? n) => new Vec3((double)n![0]!, (double)n[1]!, (double)n[2]!);

        private static Quat Rpy(Vec3 a) => Quat.FromAxisAngle(Vec3.UnitZ, a.Z * Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitY, a.Y * Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitX, a.X * Math.PI / 180);

        private static double Between(Random r, double a, double b) => a + (b - a) * r.NextDouble();

        private static Vec3 Within(Random r, double a) => new Vec3(Between(r, -a, a), Between(r, -a, a), Between(r, -a, a));

        /// <summary>A box or a ball where it was put (an object stands on its foot), and how far away a ray meets it.</summary>
        private sealed record Thing(bool Ball, Vec3 Size, Vec3 Middle, Quat Q)
        {
            public double Along(Vec3 from, Vec3 way)
            {
                Vec3 o = Q.InverseRotate(from - Middle), d = Q.InverseRotate(way);
                if (Ball)
                {
                    double b = o.Dot(d), under = b * b - o.Dot(o) + Size.X * Size.X / 4;
                    return under >= 0 && b < 0 ? -b - Math.Sqrt(under) : double.PositiveInfinity;
                }

                double enter = 0, leave = double.PositiveInfinity;
                foreach (var (at, speed, half) in new[] { (o.X, d.X, Size.X / 2), (o.Y, d.Y, Size.Y / 2), (o.Z, d.Z, Size.Z / 2) })
                {
                    double s = (-half - at) / speed, e = (half - at) / speed;
                    enter = Math.Max(enter, Math.Min(s, e));
                    leave = Math.Min(leave, Math.Max(s, e));
                }

                return enter < leave ? enter : double.PositiveInfinity;
            }
        }

        private static List<Thing> Fill(ApiSession s, Random r)
        {
            Ok(s, "world.load", new JsonObject { ["world_json"] = new WorldDocument().ToJson() });
            var things = new List<Thing>();
            var ops = new JsonArray();
            for (int i = 0; i < 8; i++)
            {
                bool ball = r.Next(2) == 0;
                var size = ball ? new Vec3(1, 1, 1) * Between(r, 0.05, 0.6) : new Vec3(Between(r, 0.03, 0.6), Between(r, 0.03, 0.6), Between(r, 0.03, 0.6));
                var foot = new Vec3(Between(r, -1.2, 1.2), Between(r, -1.2, 1.2), Between(r, 0.4, 1.8));
                var turn = new Vec3(Between(r, -180, 180), Between(r, -89, 89), Between(r, -180, 180));
                ops.Add(new JsonObject
                {
                    ["op"] = "add_body", ["shape"] = ball ? "sphere" : "box", ["size"] = V(size), ["name"] = "B" + i, ["fixed"] = true, ["position"] = V(foot), ["rpy_deg"] = V(turn),
                });
                var q = Rpy(turn);
                things.Add(new Thing(ball, size, foot + q.Rotate(new Vec3(0, 0, size.Z / 2)), q));
            }

            Ok(s, "world.edit", new JsonObject { ["ops"] = ops });
            return things;
        }

        /// <summary>The point a pixel shows in the camera's axes (x forward, y left, z up): K's inverse, the lens undone, times the depth.</summary>
        private static Vec3 PointOf(JsonNode reading, int u, int v, double depth)
        {
            double x = (u - (double)reading["cx"]!) / (double)reading["fx"]!, y = (v - (double)reading["cy"]!) / (double)reading["fy"]!, xd = x, yd = y;
            if (reading["distortion"] is { } lens)
            {
                double k1 = (double)lens["k1"]!, k2 = (double)lens["k2"]!, p1 = (double)lens["p1"]!, p2 = (double)lens["p2"]!;
                for (int i = 0; i < 200; i++)
                {
                    double r2 = x * x + y * y, s = 1 + k1 * r2 + k2 * r2 * r2;
                    (x, y) = ((xd - 2 * p1 * x * y - p2 * (r2 + 2 * x * x)) / s, (yd - p1 * (r2 + 2 * y * y) - 2 * p2 * x * y) / s);
                }
            }

            return new Vec3(depth, -x * depth, -y * depth);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADepthPicturesPixelsAreThePointsThatAreThere(bool lens)
        {
            int seen = 0, bodies = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var r = new Random(4100 + seed);
                using var s = new ApiSession();
                var things = Fill(s, r);
                const int w = 96, h = 72;
                Vec3 at;
                do at = new Vec3(Between(r, -3, 3), Between(r, -3, 3), Between(r, 0.2, 2.5));
                while (things.Any(t => (t.Middle - at).Length < 0.8));
                var toward = things[r.Next(things.Count)].Middle - at;
                var turn = new Vec3(Between(r, -40, 40), -Math.Asin(toward.Z / toward.Length) * 180 / Math.PI, Math.Atan2(toward.Y, toward.X) * 180 / Math.PI + Between(r, -40, 40));   // it is anywhere in the picture, the edges too
                var q = Rpy(turn);
                var look = new JsonObject { ["offset"] = V(at), ["rpy_deg"] = V(turn), ["width"] = w, ["height"] = h, ["fov_deg"] = 75, ["range_max"] = 30, ["temporary"] = true };
                if (lens)
                {
                    // a barrel, which sees past the edges a pinhole's picture has, or a pincushion
                    look["k1"] = seed % 3 != 0 ? Between(r, -0.35, -0.2) : Between(r, 0.05, 0.2);
                    look["k2"] = Between(r, 0.08, 0.12);
                    look["p1"] = Between(r, -0.01, 0.01);
                    look["p2"] = Between(r, -0.01, 0.01);
                }

                JsonNode Read(string type)
                {
                    var p = (JsonObject)look.DeepClone();
                    p["name"] = type;
                    p["type"] = type;
                    Ok(s, "sensor.add", p);
                    return Ok(s, "sensor.read", new JsonObject { ["name"] = type });
                }

                var depth = Read("depth");
                Assert.Equal(lens, depth["distortion"] != null);
                var metres = Convert.FromBase64String((string)depth["data"]!);
                var instance = Read("instance");
                var ids = Convert.FromBase64String((string)instance["data"]!);
                var names = instance["instances"]!.AsArray().ToDictionary(n => (int)n!["id"]!, n => (string)n!["name"]!);
                var cloud = Convert.FromBase64String((string)Read("pointcloud")["data"]!);
                int point = 0;
                for (int v = 0; v < h; v++)
                    for (int u = 0; u < w; u++)
                    {
                        // what is really there, first on the pixel's way: the nearest thing, or the floor
                        var way = q.Rotate(PointOf(depth, u, v, 1).Normalized());
                        double reach = way.Z < 0 ? -at.Z / way.Z : double.PositiveInfinity;
                        string there = reach < 30 ? "the floor" : "nothing";
                        for (int i = 0; i < things.Count; i++)
                            if (things[i].Along(at, way) is var t && t < reach) (reach, there) = (t, "B" + i);
                        float d = BitConverter.ToSingle(metres, 4 * (v * w + u));
                        int id = BitConverter.ToUInt16(ids, 2 * (v * w + u));
                        string where = "seed " + seed + ", pixel " + u + ", " + v + ": " + there + " " + reach + " m away, the pictures say " + (id == 0 ? "none" : names[id]) + ", " + d + " m deep";
                        Assert.True(float.IsFinite(d) == reach < 30, where);
                        Assert.True(there[0] == 'B' ? id != 0 && names[id] == there : id == 0, where);
                        if (!float.IsFinite(d)) continue;
                        var p = at + q.Rotate(PointOf(depth, u, v, d));
                        Assert.True((p - (at + way * reach)).Length < 2e-4, where);
                        var inCloud = new Vec3(BitConverter.ToSingle(cloud, 12 * point), BitConverter.ToSingle(cloud, 12 * point + 4), BitConverter.ToSingle(cloud, 12 * point + 8));
                        point++;
                        Assert.True((inCloud - p).Length < 2e-4, where + ", in the point cloud " + inCloud);
                        seen++;
                        if (id != 0) bodies++;
                    }

                Assert.Equal(cloud.Length, 12 * point);
            }

            Assert.True(seen > 80000 && bodies > 12000, seen + " pixels, " + bodies + " on a body");
        }

        /// <summary>A region cut out of a picture and a picture of many rays a pixel show the same points as the plain one.</summary>
        [Fact]
        public void APicturesNumbersFollowItsCropAndItsSamples()
        {
            using var s = new ApiSession();
            var things = Fill(s, new Random(7));
            JsonObject Look() => new JsonObject { ["eye"] = new JsonArray(-3, 0.4, 1.4), ["target"] = V(things[0].Middle), ["width"] = 48, ["height"] = 36 };
            var part = Look();
            part["output"] = "depth";
            part["crop"] = new JsonArray(12, 9, 24, 18);
            var whole = Look();
            whole["output"] = "depth";
            JsonNode a = Ok(s, "render.frame", whole), b = Ok(s, "render.frame", part);
            byte[] da = Convert.FromBase64String((string)a["data"]!), db = Convert.FromBase64String((string)b["data"]!);
            for (int v = 0; v < 18; v++)
                for (int u = 0; u < 24; u++)
                {
                    float x = BitConverter.ToSingle(da, 4 * ((v + 9) * 48 + u + 12)), y = BitConverter.ToSingle(db, 4 * (v * 24 + u));
                    Assert.Equal(x, y);
                    if (float.IsFinite(x)) Assert.True((PointOf(a, u + 12, v + 9, x) - PointOf(b, u, v, y)).Length < 1e-6);
                }

            var smooth = Look();
            smooth["samples"] = 16;
            var c = Ok(s, "render.frame", smooth);
            foreach (var key in new[] { "fx", "fy", "cx", "cy" }) Assert.Equal((double)a[key]!, (double)c[key]!, 9);
        }

        [Fact]
        public void AGpsMovesAsItsAntennaDoes()
        {
            for (int seed = 0; seed < 8; seed++)
            {
                var r = new Random(900 + seed);
                using var s = new ApiSession();
                var world = new WorldDocument();
                var here = world.Environment.Sensing = new SensingEnvironment { OriginLatitude = Between(r, -60, 60), OriginLongitude = Between(r, -170, 170), OriginAltitude = Between(r, 0, 900) };
                Ok(s, "world.load", new JsonObject { ["world_json"] = world.ToJson() });
                Ok(s, "world.edit", new JsonObject
                {
                    ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_body", ["shape"] = "box", ["size"] = new JsonArray(0.4, 0.2, 0.1), ["name"] = "Ucan", ["position"] = new JsonArray(80, -40, 9), ["mass_g"] = 500 }),
                });
                Ok(s, "sensor.add", new JsonObject { ["name"] = "g", ["type"] = "gps", ["object"] = "Ucan", ["offset"] = V(Within(r, 0.6)), ["temporary"] = true });
                Ok(s, "object.set_pose", new JsonObject { ["id"] = "Ucan", ["velocity"] = V(Within(r, 2)), ["angular_velocity"] = V(Within(r, 6)) });
                Ok(s, "sim.step", new JsonObject { ["dt"] = 0.05 });
                const double h = 0.002;
                var fix = new JsonNode[3];
                for (int k = 0; k < 3; k++)
                {
                    fix[k] = Ok(s, "sensor.read", new JsonObject { ["name"] = "g" });
                    Ok(s, "sim.step", new JsonObject { ["dt"] = h });
                }

                var moved = (P(fix[2]["position_enu"]) - P(fix[0]["position_enu"])) / (2 * h);
                Assert.True((P(fix[1]["velocity_enu"]) - moved).Length < 0.02, "seed " + seed + ": it says " + fix[1]["velocity_enu"]!.ToJsonString() + ", it moves " + moved);
                var at = P(fix[1]["position_enu"]);
                var (lat, lon, alt) = GpsReceiver.ToGeodetic(here, at.X, at.Y, at.Z);
                Assert.Equal(lat, (double)fix[1]["latitude"]!, 10);
                Assert.Equal(lon, (double)fix[1]["longitude"]!, 10);
                Assert.Equal(alt, (double)fix[1]["altitude"]!, 6);
            }
        }
    }
}
