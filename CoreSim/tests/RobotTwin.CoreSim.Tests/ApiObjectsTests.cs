using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[nesne-api] A body's size, infill, colour and layer, a cable's own settings and the layers' matrix changed where they stand, through the API.</summary>
    public sealed class ApiObjectsTests
    {
        private readonly ITestOutputHelper _out;

        public ApiObjectsTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string p) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(p.Replace('\'', '"')) }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + " " + p + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static ApiSession Empty()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','world':true}");
            return s;
        }

        private static JsonNode Edit(ApiSession s, params string[] ops) => Ok(s, "world.edit", "{'ops':[" + string.Join(",", ops) + "]}");

        private static string Refused(ApiSession s, string op)
        {
            string before = World(s).ToJson();
            var e = Call(s, "world.edit", "{'ops':[" + op + "]}")["error"];
            Assert.True(e != null, op + " was taken");
            Assert.Equal(before, World(s).ToJson());
            return (string)e!["message"]!;
        }

        private static WorldDocument World(ApiSession s) => ((WorldRunner)s.Runner!).World;

        private static JsonNode Of(ApiSession s, string name) => Ok(s, "world.describe")["objects"]!.AsArray().Single(o => (string)o!["name"]! == name)!;

        private static double[] At(ApiSession s, string id) => Ok(s, "object.get_pose", "{'id':'" + id + "'}")["position"]!.AsArray().Select(x => (double)x!).ToArray();

        private const string Box = "{'op':'add_body','shape':'box','name':'Box','size':[0.1,0.1,0.1],'position':[0,0,0.3]}";

        /// <summary>A body given another size and infill weighs its density times its volume, and is the very body added so from the start; what is joined to it stays.</summary>
        [Fact]
        public void ABodyChangesWhereItStands()
        {
            using var s = Empty();
            Edit(s, Box, "{'op':'add_body','shape':'sphere','name':'Ball','size':[0.04,0.04,0.04],'position':[0.2,0,0.3]}",
                "{'op':'join','a':'Ball','b':'Box','name':'Arm','kind':'hinge','axis':[0,1,0],'anchor':[0.12,0,0.32]}");
            Edit(s, "{'op':'set','id':'Box','size':[0.2,0.1,0.05],'infill':0.4,'color':'orange'}");
            var told = Of(s, "Box");
            double kg = MaterialDensity.Pla * (0.35 + 0.65 * 0.4) * 0.2 * 0.1 * 0.05;
            Assert.Equal(kg, (double)told["geometry"]!["mass"]!, 9);
            Assert.Equal((0.4, "#FFA500"), ((double)told["infill"]!, (string)told["color"]!));
            Assert.Single(World(s).Joints);

            using var t = Empty();
            Edit(t, "{'op':'add_body','shape':'box','name':'Box','size':[0.2,0.1,0.05],'infill':0.4,'position':[0,0,0.3]}",
                "{'op':'add_body','shape':'sphere','name':'Ball','size':[0.04,0.04,0.04],'position':[0.2,0,0.3]}",
                "{'op':'join','a':'Ball','b':'Box','name':'Arm','kind':'hinge','axis':[0,1,0],'anchor':[0.12,0,0.32]}");
            foreach (var x in new[] { s, t }) Ok(x, "sim.step", "{'dt':0.002,'steps':400}");
            Assert.Equal(At(t, "Box"), At(s, "Box"));
            Assert.Equal(At(t, "Ball"), At(s, "Ball"));
        }

        /// <summary>Two layers that pass through each other: the upper box falls through the lower one onto the floor, which every layer meets.</summary>
        [Fact]
        public void LayersPassThroughEachOther()
        {
            using var s = Empty();
            var made = Edit(s, "{'op':'add_body','shape':'box','name':'Low','size':[0.1,0.1,0.1],'position':[0,0,0],'layer':'table'}",
                "{'op':'add_body','shape':'box','name':'High','size':[0.05,0.05,0.05],'position':[0,0,0.12]}", "{'op':'set','id':'High','layer':'ghost'}",
                "{'op':'layers','a':'ghost','b':'Table','collide':false}");
            Assert.Contains(made["warnings"]!.AsArray(), w => ((string)w!).Contains("'ghost' is new"));
            Assert.Equal("ghost", (string)Of(s, "High")["layer"]!);
            var layers = Ok(s, "world.describe")["layers"]!.AsArray();
            Assert.Equal("[{\"layer\":1,\"name\":\"table\",\"passes\":[\"ghost\"]},{\"layer\":2,\"name\":\"ghost\",\"passes\":[\"table\"]}]", layers.ToJsonString());
            Ok(s, "sim.step", "{'dt':0.002,'steps':500}");
            Assert.InRange(At(s, "High")[2], -0.001, 0.001);
            Edit(s, "{'op':'layers','a':2,'b':1,'collide':true}");
            Ok(s, "sim.step", "{'dt':0.002,'steps':500}");
            Assert.InRange(At(s, "High")[2], 0.099, 0.101);
            Assert.Contains("ghost", Refused(s, "{'op':'layers','a':'gohst','b':'table','collide':false}"));
            Edit(s, "{'op':'set','id':'High','layer':null}");
            Assert.Null(Of(s, "High")["layer"]);
        }

        /// <summary>A plugged cable's resistance follows its gauge, its length and its soldered ends without being plugged again.</summary>
        [Fact]
        public void ACableChangesWhereItIsPlugged()
        {
            using var s = Empty();
            Edit(s, "{'op':'add_part','part':'bat-4aa','name':'Cell','position':[0,0,0.05],'fixed':true}", "{'op':'add_part','part':'motor-tt','name':'Motor','position':[0.2,0,0.05],'fixed':true}",
                "{'op':'connect','a':'Cell:+','b':'Motor:A','length':0.4,'electrical_only':true}", "{'op':'connect','a':'Cell:-','b':'Motor:B','electrical_only':true}");
            string id = World(s).Cables[0].Id;
            // copper as warm as it is (0.393 % a kelvin over 20 °C), and what its two ends add
            (double Told, double Formula) Ohms(double awg, double length, double ends)
            {
                Ok(s, "sim.step", "{'dt':0.001,'steps':2}");
                var wire = Ok(s, "cable.get", "{'id':'" + id + "'}");
                return ((double)wire["resistance_ohm"]!, WorldCable.Resistance(awg, length) * (1 + 0.00393 * ((double)wire["temperature_c"]! - 20)) + ends);
            }

            var (plugged, want24) = Ohms(24, 0.4, 2 * 0.025);
            Assert.InRange(plugged, want24 * 0.999, want24 * 1.001);
            Edit(s, "{'op':'cable','cable':'" + id + "','awg':18,'length':0.8,'soldered_a':true,'soldered_b':true,'color':'#00ff00'}");
            var (thick, want) = Ohms(18, 0.8, 2 * 0.0005);
            _out.WriteLine($"24 AWG 0.4 m plugged {plugged * 1000:F3} mOhm, 18 AWG 0.8 m soldered {thick * 1000:F3} (formula {want * 1000:F3})");
            Assert.InRange(thick, want * 0.999, want * 1.001);
            var told = Ok(s, "world.describe")["cables"]!.AsArray().Single(c => (string)c!["id"]! == id)!;
            Assert.Equal((0.8, "#00FF00", true, true), ((double)told["length"]!, (string)told["color"]!, (bool)told["soldered_a"]!, (bool)told["soldered_b"]!));
            Edit(s, "{'op':'cable','cable':'" + id + "','length':null,'soldered_a':false}");
            Assert.Equal((0.0, false, true, 18.0), (World(s).Cables[0].Length, World(s).Cables[0].SolderedA, World(s).Cables[0].SolderedB, World(s).Cables[0].Awg));
        }

        /// <summary>A joint taken out takes the load given to it.</summary>
        [Fact]
        public void AJointsLoadGoesWithIt()
        {
            using var s = Empty();
            Edit(s, Box, "{'op':'add_body','shape':'box','name':'Post','size':[0.02,0.02,0.4],'position':[0.2,0,0],'fixed':true}",
                "{'op':'join','a':'Box','b':'Post','name':'Turn','kind':'hinge','axis':[0,0,1],'anchor':[0.19,0,0.35]}");
            Ok(s, "load.add", "{'target':'Turn','kind':'joint_force','value':0.1,'duration':1}");
            Assert.Single(World(s).Loads!);
            Edit(s, "{'op':'unjoin','joint':'Turn'}");
            Assert.Null(World(s).Loads);
        }

        /// <summary>What world.describe tells of an object and of a cable, given back, changes nothing: every ready world.</summary>
        [Fact]
        public void WhatIsReadCanBeWritten()
        {
            int objects = 0, cables = 0;
            foreach (string name in WorldCatalog.Names)
            {
                using var s = new ApiSession();
                var loaded = Call(s, "world.load", new JsonObject { ["example"] = name, ["world"] = true, ["firmware"] = false }.ToJsonString().Replace('"', '\''));
                if (loaded["error"] != null || !(s.Runner is WorldRunner)) continue;
                string before = World(s).ToJson();
                var world = Ok(s, "world.describe");
                var ops = new JsonArray();
                foreach (var o in world["objects"]!.AsArray())
                {
                    var op = new JsonObject { ["op"] = "set", ["id"] = (string)o!["id"]! };
                    foreach (string key in new[] { "name", "color", "infill", "layer", "size", "params" })
                        if (o[key] is { } v) op[key] = v.DeepClone();
                    ops.Add(op);
                    objects++;
                }

                foreach (var c in world["cables"]!.AsArray())
                {
                    var op = new JsonObject { ["op"] = "cable", ["cable"] = (string)c!["id"]! };
                    foreach (string key in new[] { "name", "awg", "color", "length", "tied", "electrical_only", "soldered_a", "soldered_b" })
                        if (c[key] is { } v) op[key] = v.DeepClone();
                    ops.Add(op);
                    cables++;
                }

                foreach (var part in ops.Select(o => o!.DeepClone()).Chunk(400))
                {
                    var r = JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "world.edit", ["params"] = new JsonObject { ["ops"] = new JsonArray(part) } }.ToJsonString())!)!;
                    Assert.True(r["error"] == null, name + ": " + r["error"]?.ToJsonString());
                }

                Assert.Equal(before, World(s).ToJson());
            }

            _out.WriteLine(objects + " objects, " + cables + " cables");
            Assert.True(objects > 300 && cables > 100);
        }

        /// <summary>[katman-dayanimi] Which way a print's layers lie: by its shape, or as given; described as it is taken back.</summary>
        [Fact]
        public void TheWayItsLayersLieIsGivenAndTold()
        {
            using var s = Empty();
            Edit(s, "{'op':'add_body','shape':'box','name':'Bar','size':[0.1,0.01,0.02],'material':'PLA','position':[0,0,0.3]}", "{'op':'add_body','shape':'box','name':'Beam','size':[0.1,0.01,0.02],'material':'AHŞAP','grain':'z','position':[0,0.2,0.3]}",
                "{'op':'add_body','shape':'box','name':'Plate','size':[0.1,0.01,0.02],'material':'ÇELİK','position':[0,0.4,0.3]}");
            Assert.Equal(("auto", "y"), ((string)Of(s, "Bar")["grain"]!, (string)Of(s, "Bar")["grain_axis"]!));
            Assert.Equal(("z", "z"), ((string)Of(s, "Beam")["grain"]!, (string)Of(s, "Beam")["grain_axis"]!));
            Assert.Null(Of(s, "Beam")["params"]);
            Assert.Null(Of(s, "Plate")["grain"]);
            Edit(s, "{'op':'set','id':'Bar','grain':'x'}", "{'op':'set','id':'Beam','grain':'auto'}");
            Assert.Equal(("x", "x"), ((string)Of(s, "Bar")["grain"]!, (string)Of(s, "Bar")["grain_axis"]!));
            Assert.Equal(("auto", "x"), ((string)Of(s, "Beam")["grain"]!, (string)Of(s, "Beam")["grain_axis"]!));
            Assert.Contains("as strong every way", Refused(s, "{'op':'set','id':'Plate','grain':'x'}"));
            Assert.Contains("auto", Refused(s, "{'op':'set','id':'Bar','grain':'up'}"));
        }

        /// <summary>What does not fit is refused by its name, and the world stays as it was.</summary>
        [Fact]
        public void WhatDoesNotFitIsRefused()
        {
            using var s = Empty();
            Edit(s, Box, "{'op':'add_part','part':'bat-4aa','name':'Cell'}", "{'op':'add_part','part':'motor-tt','name':'Motor'}", "{'op':'connect','a':'Cell:+','b':'Motor:A'}");
            Assert.Contains("its own", Refused(s, "{'op':'set','id':'Cell','size':[1,1,1]}"));
            Assert.Contains("its own", Refused(s, "{'op':'set','id':'Cell','infill':0.2}"));
            Assert.Contains("above 0", Refused(s, "{'op':'set','id':'Box','size':[0.1,0,0.1]}"));
            Assert.Contains("infill", Refused(s, "{'op':'set','id':'Box','infill':0}"));
            Assert.Contains("not printed", Refused(s, "{'op':'set','id':'Box','material':'Steel','infill':0.5}"));
            Assert.Contains("#RRGGBB", Refused(s, "{'op':'set','id':'Box','color':'#12345'}"));
            Assert.Contains("#RRGGBB", Refused(s, "{'op':'cable','cable':'C1','color':'rouge'}"));
            Assert.Contains("#RRGGBB", Refused(s, "{'op':'connect','a':'Cell:-','b':'Motor:B','color':'rouge'}"));
            Assert.Contains("0 to 31", Refused(s, "{'op':'set','id':'Box','layer':32}"));
            Assert.Contains("0 to 31", Refused(s, "{'op':'layers','a':-1,'b':0,'collide':false}"));
            Assert.Contains("collide", Refused(s, "{'op':'layers','a':0,'b':0}"));
            Assert.Contains("C9", Refused(s, "{'op':'cable','cable':'C9','awg':20}"));
            Assert.Contains("awg", Refused(s, "{'op':'cable','cable':'C1','awg':2}"));
            Assert.Contains("10.0", Edit(s, "{'op':'set','id':'Box','mass_g':10,'infill':0.5}")["warnings"]!.ToJsonString().Replace("10 g", "10.0 g"));
        }
    }
}
