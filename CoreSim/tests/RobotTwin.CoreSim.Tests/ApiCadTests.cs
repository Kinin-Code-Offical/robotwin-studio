using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-cad] Parametric CAD through the API: a dimensioned sketch drawn out, its dimensions formulas of the model's parameters;
    /// pockets, bosses, holes and threads on it and their patterns; the part built again when a parameter changes, every volume
    /// against the one worked out by hand; and the part out as STEP and back.
    /// </summary>
    public class ApiCadTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCadTests(ITestOutputHelper output)
        {
            _out = output;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "third_party", "occt", (OperatingSystem.IsWindows() ? "win-" : "linux-") + (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64"));
                if (!Directory.Exists(candidate)) continue;
                OcctBridge.AddSearchFolder(candidate);
                break;
            }
        }

        private static JsonNode Send(ApiSession s, string method, string p) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(p.Replace('\'', '"')) }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Send(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Refused(ApiSession s, string method, string p)
        {
            var r = Send(s, method, p);
            Assert.True(r["error"] != null, method + " was not refused");
            return (string)r["error"]!["message"]!;
        }

        private static double Volume(ApiSession s, string id) => (double)((JsonArray)Ok(s, "model.get")["objects"]!).Single(o => (string)o!["id"]! == id || (string)o!["name"]! == id)!["volume_mm3"]!;

        private static double V(JsonNode r) => (double)r["volume_mm3"]!;

        [Fact]
        public void ASketchIsDrawnByItsDimensions()
        {
            using var s = new ApiSession();
            Ok(s, "model.new", "{'title':'Braket'}");
            Ok(s, "model.constrain", "{'parameters':{'w':60,'h':40,'t':5,'d':8}}");
            // drawn roughly: the rules and the dimensions put it right. A plate with a round end and a hole round its centre.
            var made = Ok(s, "model.sketch", "{'make':'extrude','name':'Braket','height':'t'," +
                "'points':{'a':[0,0],'b':[48,1],'c':[49,19],'e':[47,41],'f':[1,39]}," +
                "'entities':[{'id':'alt','line':['a','b']},{'id':'uc','arc':{'center':'c','from':'b','to':'e'}},{'id':'ust','line':['e','f']},{'id':'sol','line':['f','a']},{'id':'delik','circle':{'center':'c','diameter':6}}]," +
                "'constraints':[{'kind':'fix','a':'a'},{'kind':'horizontal','a':'alt'},{'kind':'horizontal','a':'ust'},{'kind':'vertical','a':'sol'},{'kind':'tangent','a':'alt','b':'uc'},{'kind':'tangent','a':'ust','b':'uc'}," +
                "{'id':'en','kind':'length','a':'alt','value':'w - h / 2'},{'id':'boy','kind':'length','a':'sol','value':'h'},{'id':'cap','kind':'diameter','a':'delik','value':'d'}]}");
            Assert.Equal("full", (string)made["state"]!);
            Assert.Equal(0, (int)made["freedom"]!);
            double Area(double w, double h, double d) => (w - h / 2) * h + Math.PI * h * h / 8 - Math.PI * d * d / 4;
            Assert.Equal(Area(60, 40, 8), (double)made["area_mm2"]!, 1);
            string id = (string)made["id"]!;
            Assert.InRange(Volume(s, id) / (5 * Area(60, 40, 8)), 0.998, 1.0005);   // the round edges are polygons of 64 sides

            // a parameter changed: the sketch is solved again, the part built again, its foot where it was
            var changed = Ok(s, "model.constrain", "{'parameters':{'w':90,'t':8,'d':12}}");
            var part = changed["objects"]![0]!;
            Assert.Equal(90, (double)part["size"]![0]!, 2);
            Assert.Equal(8, (double)part["size"]![2]!, 6);
            Assert.Equal(4, (double)part["position"]![2]!, 6);
            Assert.InRange((double)part["volume_mm3"]! / (8 * Area(90, 40, 12)), 0.998, 1.0005);

            // read back, and edited: a dimension set to a number, a corner rounded
            var read = Ok(s, "model.sketch", "{'id':'Braket'}");
            Assert.Equal("w - h / 2", (string)((JsonArray)read["sketch"]!["constraints"]!).Single(c => (string)c!["id"]! == "en")!["formula"]!);
            var edited = Ok(s, "model.sketch", "{'id':'Braket','set':{'cap':10},'fillet':[{'point':'a','radius':5}]}");
            Assert.Equal("full", (string)edited["state"]!);
            Assert.Equal(Area(90, 40, 10) - (1 - Math.PI / 4) * 25, (double)edited["area_mm2"]!, 1);

            // rules that cannot all hold change nothing, and are named
            string why = Refused(s, "model.sketch", "{'id':'Braket','constraints':[{'id':'bozuk','kind':'distance','a':'a','b':'f','value':55}]}");
            Assert.Contains("bozuk", why);
            Assert.Equal(Area(90, 40, 10) - (1 - Math.PI / 4) * 25, (double)Ok(s, "model.sketch", "{'id':'Braket'}")["area_mm2"]!, 1);
            Assert.Contains("did you mean", Refused(s, "model.sketch", "{'id':'Braket','constraints':[{'kind':'tangnt','a':'alt','b':'uc'}]}"));
            Assert.Contains("two lines", Refused(s, "model.sketch", "{'id':'Braket','constraints':[{'kind':'parallel','a':'alt','b':'a'}]}"));
        }

        [Fact]
        public void ASketchMakesATurnedPartAPocketAndABoss()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            // a pulley's section turned: X the radius, Y the height; with a hollow inside its rim
            var turned = Ok(s, "model.sketch", "{'make':'revolve','name':'Kasnak','entities':[{'polyline':[[5,0],[20,0],[20,10],[5,10],[5,0]]},{'rect':{'from':[10,3],'to':[15,7]}}]}");
            double ring = Math.PI * (400 - 25) * 10 - Math.PI * (225 - 100) * 4;
            Assert.InRange(Volume(s, "Kasnak") / ring, 0.995, 1.0);
            Assert.Equal("free", (string)turned["state"]!);

            // a triangle cut into a box's top as it is seen from above, and the same raised on its side
            Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'box','name':'Blok','params':{'x':40,'y':30,'z':20},'at':[100,0,0]}]}");
            var cut = Ok(s, "model.sketch", "{'make':'cut','id':'Blok','at':[100,0,20],'normal':[0,0,1],'depth':6,'entities':[{'polyline':[[0,0],[12,0],[0,9],[0,0]]}]}");
            Assert.Equal(40 * 30 * 20 - 54 * 6, Volume(s, "Blok"), 3);
            // its right angle at the origin, its legs along +X and +Y: not mirrored
            var doc = Ok(s, "model.get");
            string id = (string)((JsonArray)doc["objects"]!).Single(o => (string)o!["name"]! == "Blok")!["id"]!;
            Ok(s, "model.sketch", "{'make':'boss','id':'Blok','at':[120,0,10],'normal':[1,0,0],'x_axis':[0,1,0],'depth':4,'entities':[{'rect':{'from':[-5,-2],'to':[5,2]}}]}");
            Assert.Equal(40 * 30 * 20 - 54 * 6 + 10 * 4 * 4, Volume(s, "Blok"), 3);
            var size = ((JsonArray)Ok(s, "model.get")["objects"]!).Single(o => (string)o!["id"]! == id)!["size"]!;
            Assert.Equal(44, (double)size[0]!, 6);

            // a plane other than the floor: drawn in xz, it stands up and runs along Y
            Ok(s, "model.sketch", "{'make':'extrude','height':3,'plane':'xz','name':'Dik','at':[0,100,0],'entities':[{'rect':{'from':[0,0],'to':[10,25]}}]}");
            var up = ((JsonArray)Ok(s, "model.get")["objects"]!).Single(o => (string)o!["name"]! == "Dik")!["size"]!;
            Assert.Equal(new[] { 10.0, 3, 25 }, up.AsArray().Select(x => Math.Round((double)x!, 6)));
            _out.WriteLine((string)cut["feature"]!);
        }

        [Fact]
        public void FeaturesArePatternedAndFollowTheirOriginal()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.constrain", "{'parameters':{'n':6,'t':5,'r':30}}");
            Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'cylinder','name':'Flans','params':{'d':100,'h':'t','seg':128}}]}");
            double disc = Volume(s, "Flans");
            // a through hole on the bolt circle, its place a formula, and n of them round the middle
            var hole = Ok(s, "model.feature", "{'id':'Flans','kind':'hole','size':'M6','at':['r',0,'t']}");
            double one = disc - V(hole);
            string f = (string)hole["made"]![0]!;
            var ring = Ok(s, "model.feature", "{'id':'Flans','kind':'pattern','of':['" + f + "'],'count':'n','axis':'z','center':[0,0,0]}");
            Assert.InRange((disc - V(ring)) / one, 6 - 1e-3, 6 + 1e-3);
            string pattern = (string)ring["made"]![0]!;

            // more of them, the circle wider, the plate thicker: one parameter each
            var after = Ok(s, "model.constrain", "{'parameters':{'n':10,'t':9,'r':40}}");
            var part = after["objects"]![0]!;
            Assert.Equal(9, (double)part["size"]![2]!, 6);
            double thick = disc / 5 * 9;
            Assert.InRange((thick - (double)part["volume_mm3"]!) / (one / 5 * 9), 10 - 1e-3, 10 + 1e-3);

            // a deep pocket is not a through one: the hole's depth set, the copies follow
            var shallow = Ok(s, "model.feature", "{'id':'Flans','kind':'set','feature':'" + f + "','values':{'depth':'t / 3'}}");
            Assert.InRange((thick - V(shallow)) / (one / 5 * 3), 10 - 1e-3, 10 + 1e-3);
            var features = (JsonArray)shallow["features"]!;
            Assert.Equal("t / 3", (string)features[0]!["formulas"]!["depth"]!);
            Assert.Equal(10, (double)features[1]!["values"]!["count"]!);

            // the original suppressed takes its copies with it; it is not removed from under them
            Assert.InRange(V(Ok(s, "model.feature", "{'id':'Flans','kind':'suppress','feature':'" + f + "'}")) / thick, 1 - 1e-9, 1 + 1e-9);
            Ok(s, "model.feature", "{'id':'Flans','kind':'unsuppress','feature':'" + f + "'}");
            Assert.Contains("pattern", Refused(s, "model.feature", "{'id':'Flans','kind':'remove','feature':'" + f + "'}"));
            Ok(s, "model.feature", "{'id':'Flans','kind':'remove','feature':'" + pattern + "'}");
            Ok(s, "model.feature", "{'id':'Flans','kind':'remove','feature':'" + f + "'}");
            Assert.InRange(Volume(s, "Flans") / thick, 1 - 1e-9, 1 + 1e-9);
        }

        /// <summary>[api-dil] Why a formula has no value, a measure is refused and a feature does nothing was told in Turkish.</summary>
        [Fact]
        public void WhatIsRefusedIsToldInEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'cylinder','name':'Disc','params':{'d':100,'h':5}}]}");
            Assert.Contains("a: 'b' is not defined", Refused(s, "model.constrain", "{'parameters':{'a':'b + 1'}}"));
            Assert.Contains("a: loop: a → c → a", Refused(s, "model.constrain", "{'parameters':{'a':'c','c':'a'}}"));
            Assert.Contains("division by zero", Refused(s, "model.feature", "{'id':'Disc','kind':'hole','size':'M6','at':['1/0',0,5]}"));

            string hole = (string)Ok(s, "model.feature", "{'id':'Disc','kind':'hole','size':'M6','at':[30,0,5]}")["made"]![0]!;
            Assert.Contains("cannot be negative", Refused(s, "model.feature", "{'id':'Disc','kind':'set','feature':'" + hole + "','values':{'depth':-1}}"));
            var away = Ok(s, "model.feature", "{'id':'Disc','kind':'set','feature':'" + hole + "','values':{'at.x':300}}");
            Assert.Equal("No effect: the hole does not touch the part.", (string)away["features"]![0]!["note"]!);
        }

        /// <summary>A parameter of an opened model whose formula has no value was given with its last one, as if it had.</summary>
        [Fact]
        public void AParameterWithoutAValueSaysWhy()
        {
            var doc = new ModelDocument { Parameters = new System.Collections.Generic.List<ModelParameter> { new ModelParameter { Name = "w", Expression = "h * 2" } } };
            string path = Path.Combine(Path.GetTempPath(), "rw-param-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".rwmodel");
            try
            {
                doc.Save(path);
                using var s = new ApiSession();
                var one = Ok(s, "model.open", new JsonObject { ["path"] = path }.ToJsonString())["parameters"]![0]!;
                Assert.Equal("'h' is not defined", (string)one["error"]!);
                Assert.Null(one["value"]);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void RowsOfRowsAndAMirror()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'box','name':'Levha','params':{'x':100,'y':60,'z':4}}]}");
            // a 6 × 4 pocket, 5 of it along X in 3 rows along Y
            var pocket = Ok(s, "model.feature", "{'id':'Levha','kind':'pocket','width':6,'length':4,'at':[-40,-20,4]}");
            Assert.Equal(24000 - 6 * 4 * 4, V(pocket), 6);
            var grid = Ok(s, "model.feature", "{'id':'Levha','kind':'pattern','of':[0],'count':5,'step':[12,0,0],'count2':3,'step2':[0,15,0]}");
            Assert.Equal(24000 - 15 * 96, V(grid), 4);
            // a boss in a corner and its mirror image beyond the middle
            var boss = Ok(s, "model.feature", "{'id':'Levha','kind':'boss','shape':'rect','width':5,'length':8,'depth':10,'at':[35,-22,4],'name':'Kulak'}");
            Assert.Equal(24000 - 15 * 96 + 400, V(boss), 4);
            var both = Ok(s, "model.feature", "{'id':'Levha','kind':'mirror','of':['Kulak'],'plane':'y'}");
            Assert.Equal(24000 - 15 * 96 + 800, V(both), 4);
            Assert.Equal(60, (double)both["size"]![1]!, 6);
            // a pattern of the pattern: what it makes and what it makes it of, once each
            Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'box','name':'Uzun','params':{'x':100,'y':60,'z':4},'at':[0,200,0]}]}");
            Ok(s, "model.feature", "{'id':'Uzun','kind':'pocket','shape':'round','diameter':3,'at':[-40,180,4]}");
            double hole = 24000 - Volume(s, "Uzun");
            Ok(s, "model.feature", "{'id':'Uzun','kind':'pattern','of':[0],'count':4,'step':[5,0,0]}");
            var twice = Ok(s, "model.feature", "{'id':'Uzun','kind':'pattern','of':[0,1],'count':3,'step':[0,12,0]}");
            Assert.InRange((24000 - V(twice)) / hole, 12 - 1e-6, 12 + 1e-6);
            Assert.Contains("step", Refused(s, "model.feature", "{'id':'Uzun','kind':'pattern','of':[0],'count':4}"));
            Assert.Contains("did you mean", Refused(s, "model.feature", "{'id':'Levha','kind':'pattern','of':['Kulk'],'count':4,'step':[5,0,0]}"));
        }

        [Fact]
        public void ABoltGoesIntoItsThreadedHole()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'box','name':'Blok','params':{'x':30,'y':30,'z':12}},{'op':'add_part','template':'hex-bolt','name':'Cıvata','params':{'d':'M8','l':16,'clr':0.05},'at':[60,0,0]}," +
                "{'op':'add_shape','kind':'cylinder','name':'Mil','params':{'d':10,'h':30,'seg':64},'at':[100,0,0]}]}");
            var tapped = Ok(s, "model.feature", "{'id':'Blok','kind':'thread','size':'M8','at':[0,0,12]}");
            double minor = ScrewThread.MinorDiameter(8, 1.25), gone = 30 * 30 * 12 - V(tapped);
            Assert.InRange(gone, Math.PI * minor * minor / 4 * 12, Math.PI * 16 * 12);
            Assert.Null((string?)tapped["features"]![0]!["note"]);
            // a thread on a bar's end: 12 mm of M10 off the top, the pitch fine
            double bar = Volume(s, "Mil");
            var outside = Ok(s, "model.feature", "{'id':'Mil','kind':'thread','external':true,'size':'M10x1','depth':12,'at':[100,0,30]}");
            double want = (Math.PI * 25 - Math.PI * Math.Pow(ScrewThread.PitchDiameter(10, 1), 2) / 4) * 12;
            Assert.InRange((bar - V(outside)) / want, 0.85, 1.15);
            _out.WriteLine($"tapped {gone:0.0} mm³ out, threaded {bar - V(outside):0.0} mm³ off (about {want:0.0})");
            Assert.Contains("M1.6", Refused(s, "model.edit", "{'ops':[{'op':'add_part','template':'hex-nut','params':{'d':'M7'}}]}").Replace("M2,", "M1.6,"));
            Assert.Contains("metric", Refused(s, "model.feature", "{'id':'Blok','kind':'thread','size':'UNC 1/4','at':[0,0,12]}"));
        }

        [Fact]
        public void TheLibrarySaysWhatThereIs()
        {
            using var s = new ApiSession();
            var all = Ok(s, "model.library");
            Assert.Equal(RobotParts.All.Count, ((JsonArray)all["parts"]!).Count);
            Assert.DoesNotContain((JsonArray)all["parts"]!, p => ((string)p!["template"]!).StartsWith("thread-t", StringComparison.Ordinal) || (string)p["template"]! == "thread-die");
            var bearing = ((JsonArray)Ok(s, "model.library", "{'search':'ball-bearing'}")["parts"]!).Single()!;
            Assert.Contains("608", ((JsonArray)bearing["params"]![0]!["choices"]!).Select(x => (string)x!));
            // every part and shape it names can be added with what it says
            Ok(s, "model.new");
            foreach (var p in (JsonArray)all["parts"]!)
            {
                var ps = new JsonObject();
                foreach (var q in (JsonArray)p!["params"]!) ps[(string)q!["key"]!] = q["choices"] is JsonArray c ? c[c.Count / 2]!.DeepClone() : q["default"]!.DeepClone();
                Ok(s, "model.edit", "{'ops':[{'op':'add_part','template':'" + (string)p["template"]! + "','params':" + ps.ToJsonString() + "}]}");
            }

            foreach (var shape in (JsonArray)all["shapes"]!) Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'" + (string)shape!["kind"]! + "'}]}");
            Assert.Contains((JsonArray)all["relations"]!, r => (string)r!["kind"]! == "point_on_line");
        }

        [Fact]
        public void AProductGoesOutAsStepAndComesBack()
        {
            string folder = Path.Combine(Path.GetTempPath(), "rw-cad-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                using var s = new ApiSession();
                string P(string file) => "'path':" + JsonValue.Create(Path.Combine(folder, file))!.ToJsonString();
                Ok(s, "model.new", "{'title':'Flanş'}");
                Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'cylinder','name':'Flanş','params':{'d':60,'h':8,'seg':96}}]}");
                Ok(s, "model.feature", "{'id':'Flanş','kind':'pocket','shape':'round','diameter':20,'at':[0,0,8]}");
                Ok(s, "model.feature", "{'id':'Flanş','kind':'pocket','shape':'round','diameter':6,'at':[22,0,8],'name':'Delik'}");
                Ok(s, "model.feature", "{'id':'Flanş','kind':'pattern','of':['Delik'],'count':6,'axis':'z'}");
                double exact = Math.PI * (900 - 100 - 6 * 9) * 8;
                var step = Ok(s, "model.export", "{" + P("flans.step") + "}");
                Assert.Equal(1, (int)step["solids"]!);
                Assert.Equal(16, (int)step["curved"]!);   // two halves of the rim, the bore and each of six holes
                Assert.Equal(18, (int)step["faces"]!);
                if (OcctBridge.Available)
                {
                    var back = Ok(s, "model.import", "{" + P("flans.step") + ",'name':'Geri','deflection_mm':0.005}");
                    Assert.True((bool)back["closed"]!);
                    Assert.InRange(V(back) / exact, 0.9995, 1.0005);
                    Assert.InRange(Volume(s, "Flanş") / exact, 0.99, 0.9999);   // the mesh's own polygons are smaller: the file is the part's
                }
                else Assert.Contains("Open CASCADE", Refused(s, "model.import", "{" + P("flans.step") + "}"));
                Ok(s, "model.export", "{" + P("flans.stl") + ",'objects':['Flanş']}");
                var mesh = Ok(s, "model.import", "{" + P("flans.stl") + "}");
                Assert.InRange(V(mesh) / Volume(s, "Flanş"), 1 - 1e-4, 1 + 1e-4);

                // saved and opened: the features, the pattern and their formulas are there
                Ok(s, "model.constrain", "{'parameters':{'n':6}}");
                Ok(s, "model.feature", "{'id':'Flanş','kind':'set','feature':2,'values':{'count':'n'}}");
                double before = Volume(s, "Flanş");
                Ok(s, "model.save", "{" + P("flans.rwmodel") + "}");
                Ok(s, "model.open", "{" + P("flans.rwmodel") + "}");
                Assert.Equal(before, Volume(s, "Flanş"), 6);
                Ok(s, "model.constrain", "{'parameters':{'n':3}}");
                Assert.True(Volume(s, "Flanş") > before + 600);
            }
            finally
            {
                Scratch.Delete(folder);
            }
        }

        [Theory]
        [InlineData("docs/API.md", "Bracket", "holes")]
        [InlineData("docs/gelistirici/API.md", "Braket", "adet")]
        public void TheDocumentsExampleBuildsWhatItSays(string document, string part, string count)
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "docs", "API.md"))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            string text = File.ReadAllText(Path.Combine(dir!, document)).Replace("\r", "");
            int from = text.IndexOf("{\"method\": \"model.new\", \"params\": {\"title\": \"" + part + "\"}}", StringComparison.Ordinal);
            string block = text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from);
            string folder = Path.Combine(Path.GetTempPath(), "rw-cad-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                using var s = new ApiSession();
                foreach (string call in block.Split("\n{\"method\"").Select((c, n) => n == 0 ? c : "{\"method\"" + c))
                {
                    var j = JsonNode.Parse(call)!;
                    if ((string?)j["params"]!["path"] is { } file) j["params"]!["path"] = Path.Combine(folder, file);
                    Ok(s, (string)j["method"]!, j["params"]!.ToJsonString());
                }

                var made = ((JsonArray)Ok(s, "model.get")["objects"]!).Single()!;
                Assert.Equal(new[] { 90.0, 40, 5 }, made["size"]!.AsArray().Select(x => Math.Round((double)x!, 6)));
                var features = (JsonArray)made["features"]!;
                Assert.Equal(6, (double)features[1]!["values"]!["count"]!);
                Assert.Equal(count, (string)features[1]!["formulas"]!["count"]!);
                Assert.Equal(14, (double)features[1]!["values"]!["step.x"]!, 9);
                // six M4 holes with their threads, through 5 mm
                double gone = (90 * 40 * 5 - (double)made["volume_mm3"]!) / 6, minor = ScrewThread.MinorDiameter(4, 0.7);
                Assert.InRange(gone, Math.PI * minor * minor / 4 * 5, Math.PI * 4 * 5);
                Assert.Single(Directory.GetFiles(folder, "*.step"));
            }
            finally
            {
                Scratch.Delete(folder);
            }
        }
    }
}
