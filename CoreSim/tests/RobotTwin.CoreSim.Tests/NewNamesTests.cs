using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [adsiz-adlar] What the API makes without being given a name is named in the session's language: English, or Turkish over a
    /// world loaded with language "tr". A name somebody gave stays, and so does the app's own naming.
    /// </summary>
    public class NewNamesTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson.Replace('\'', '"') + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static ApiSession Empty(string? language = null)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','world':true" + (language == null ? "" : ",'language':'" + language + "'") + "}");
            return s;
        }

        private static List<string> Made(ApiSession s, string ops)
        {
            var before = ((WorldRunner)s.Runner!).World.Objects.Select(o => o.Id).ToHashSet();
            Ok(s, "world.edit", "{'ops':[" + ops + "]}");
            return ((WorldRunner)s.Runner!).World.Objects.Where(o => !before.Contains(o.Id)).Select(o => o.Name).ToList();
        }

        private const string Things = "{'op':'add_body','shape':'box','position':[0,0,1]},{'op':'add_body','shape':'box','position':[1,0,1]},{'op':'add_body','shape':'sphere','position':[2,0,1]}," +
            "{'op':'add_prop','prop':'ramp','x':3,'y':0},{'op':'add_part','part':'resistor','position':[4,0,1]}";

        [Fact]
        public void WhatIsAddedToAWorldWithoutANameIsNamedInTheSessionsLanguage()
        {
            using var english = Empty();
            using var turkish = Empty("tr");
            Assert.Equal(new[] { "Box", "Box 2", "Sphere", "Ramp", "Resistor" }, Made(english, Things));
            Assert.Equal(new[] { "Kutu", "Kutu 2", "Küre", "Rampa", "Direnç" }, Made(turkish, Things));
        }

        /// <summary>[api-metin] A circuit, a part and an experiment begun without a title.</summary>
        [Fact]
        public void ADocumentBegunWithoutATitleHasAnEnglishOne()
        {
            using var s = new ApiSession();
            Assert.Equal("New Circuit", (string)Ok(s, "circuit.new")["title"]!);
            Assert.Equal("New Model", (string)Ok(s, "model.new")["title"]!);
            Assert.Equal("Kart", (string)Ok(s, "circuit.new", "{'title':'Kart'}")["title"]!);
            Assert.Equal("Yeni Devre", new Schematic().Title);
            Assert.Equal("Deney", new ExperimentSpec().Name);

            using var turkish = Empty("tr");
            Assert.Equal("Yeni Devre", (string)Ok(turkish, "circuit.new")["title"]!);
        }

        /// <summary>The ready arena a vehicle stands in is told in the session's language ("Oval pist" has no letter that gives it away).</summary>
        [Theory]
        [InlineData("line-follower", null, "Oval track")]
        [InlineData("obstacle-avoider", null, "Obstacle area")]
        [InlineData("line-follower", "tr", "Oval pist")]
        public void AVehiclesArenaIsNamedInTheSessionsLanguage(string example, string? language, string arena)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','firmware':false" + (language == null ? "" : ",'language':'" + language + "'") + "}");
            Assert.Equal(arena, (string)Ok(s, "world.describe")["vehicle"]!["arena"]!);
            Ok(s, "world.reset");
            Assert.Equal(arena, (string)Ok(s, "world.describe")["vehicle"]!["arena"]!);
        }

        /// <summary>
        /// The main board nobody named was "Ana kart" in every answer. It is told in the session's language; its written name, which a
        /// script may hold, still finds it.
        /// </summary>
        [Fact]
        public void TheMainBoardNobodyNamedIsToldInTheSessionsLanguage()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            var draft = Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'resistor','ref':'R1'},{'op':'add_part','part':'resistor','ref':'R2','board':'Ana kart'}]}");
            Assert.Equal(new[] { "Main board", "Main board" }, ((JsonArray)draft["parts"]!).Select(p => (string)p!["board"]!));
            foreach (string name in new[] { "Main board", "Ana kart" }) Assert.Equal("Main board", (string)Ok(s, "pcb.layout", "{'board':'" + name + "'}")["name"]!);
        }

        /// <summary>An assembly begun from a circuit was titled "… — montaj".</summary>
        [Fact]
        public void AnAssemblyIsTitledInTheSessionsLanguage()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{'title':'Lamp'}");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'arduino-uno'}]}");
            Ok(s, "assembly.sync");
            Assert.Equal("Lamp — assembly", (string)Ok(s, "assembly.open")["title"]!);
        }

        /// <summary>A study refused before it is solved says why in English.</summary>
        [Fact]
        public void AStudyThatCannotBeSolvedSaysWhyInEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            string id = (string)((JsonArray)Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'box','at':[0,0,0]}]}")["objects"]!)[0]!["id"]!;
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"part.stress\",\"params\":{\"object\":\"" + id + "\",\"loads\":[{\"faces\":\"+x\",\"force\":[0,0,-10]}]}}")!)!;
            string message = (string)r["error"]!["message"]!;
            Assert.Contains("No fixed face", message);
        }

        [Fact]
        public void AGivenNameStaysAsItWasGiven()
        {
            using var s = Empty();
            Assert.Equal(new[] { "Kutu", "Rampa" }, Made(s, "{'op':'add_body','shape':'box','name':'Kutu','position':[0,0,1]},{'op':'add_prop','prop':'ramp','name':'Rampa','x':3,'y':0}"));
        }

        [Fact]
        public void EveryPartAndPropOfTheCatalogueHasAnEnglishName()
        {
            using var s = Empty();
            var turkish = new Regex("[çğışÇĞİŞ]", RegexOptions.CultureInvariant);
            var ids = ((JsonArray)Ok(s, "parts.list")).Select(p => (string)p!["id"]!).ToList();
            Assert.True(ids.Count > 400, ids.Count + " parts");
            var left = new List<string>();
            for (int i = 0; i < ids.Count; i += 200)
            {
                string ops = string.Join(",", ids.Skip(i).Take(200).Select(id => "{'op':'add_part','part':'" + id + "','position':[0,0,1]}"));
                left.AddRange(((JsonArray)Ok(s, "world.edit", "{'dry_run':true,'ops':[" + ops + "]}")["would"]!["added"]!).Select(a => (string)a!["name"]!).Where(n => turkish.IsMatch(n)));
            }

            string props = string.Join(",", new[] { "ramp", "step", "stairs", "wall", "kerb", "cone", "box", "pipe", "rock", "tree", "bush" }.Select((p, i) => "{'op':'add_prop','prop':'" + p + "','x':" + i + ",'y':0}"));
            left.AddRange(((JsonArray)Ok(s, "world.edit", "{'dry_run':true,'ops':[" + props + "]}")["would"]!["added"]!).Select(a => (string)a!["name"]!).Where(n => turkish.IsMatch(n)));
            Assert.Empty(left);
        }

        [Fact]
        public void APlcComesWithAnEnglishProgram()
        {
            const string plc = "{'op':'add_part','part':'plc','name':'P','position':[0,0,1]}";
            using var english = Empty();
            using var turkish = Empty("tr");
            Made(english, plc);
            Made(turkish, plc);
            string en = (string)Ok(english, "plc.program", "{'id':'P'}")["text"]!, tr = (string)Ok(turkish, "plc.program", "{'id':'P'}")["text"]!;
            Assert.DoesNotMatch("[çğışÇĞİŞ]", en);
            Assert.Matches("[çğışÇĞİŞ]", tr);
            Assert.True((bool)Ok(english, "plc.program", "{'id':'P'}")["builds"]!);
        }

        private static string[] Features(ApiSession s, string id) =>
            ((JsonArray)((JsonArray)Ok(s, "model.get")["objects"]!).First(o => (string)o!["id"]! == id)!["features"]!).Select(f => (string)f!["name"]!).ToArray();

        [Fact]
        public void APartsHistoryReadsInEnglishAndItsMeasuresFollow()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            string id = (string)((JsonArray)Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'box','at':[0,0,0]}]}")["objects"]!)[0]!["id"]!;
            Ok(s, "model.feature", "{'id':'" + id + "','kind':'hole','size':'M3','at':[0,0,20]}");
            Ok(s, "model.feature", "{'id':'" + id + "','kind':'chamfer','edges':'vertical','size':0.5}");
            Assert.Equal(new[] { "Hole: M3 clearance hole · Ø3.4 · all the way through", "Chamfer 0.5 mm · 4 edges" }, Features(s, id));

            Ok(s, "model.feature", "{'id':'" + id + "','kind':'set','feature':0,'values':{'depth':4.5}}");
            Ok(s, "model.feature", "{'id':'" + id + "','kind':'set','feature':1,'values':{'radius':0.75}}");
            Assert.Equal(new[] { "Hole: M3 clearance hole · Ø3.4 · 4.5 mm deep", "Chamfer 0.75 mm · 4 edges" }, Features(s, id));
        }

        [Fact]
        public void ANameSomebodyGaveAFeatureOutlivesItsMeasures()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            string id = (string)((JsonArray)Ok(s, "model.edit", "{'ops':[{'op':'add_shape','kind':'box','at':[0,0,0]}]}")["objects"]!)[0]!["id"]!;
            Ok(s, "model.feature", "{'id':'" + id + "','kind':'hole','size':'M3','at':[0,0,20],'name':'Kablo yolu'}");
            Ok(s, "model.feature", "{'id':'" + id + "','kind':'chamfer','edges':'vertical','size':0.5,'name':'Soft edge'}");
            Ok(s, "model.feature", "{'id':'" + id + "','kind':'set','feature':0,'values':{'depth':4}}");
            Ok(s, "model.feature", "{'id':'" + id + "','kind':'set','feature':1,'values':{'radius':0.75}}");
            Assert.Equal(new[] { "Kablo yolu", "Soft edge" }, Features(s, id));
        }

        /// <summary>A part made through the API and opened in the app: the name stays in the language it was made in, and follows the hole.</summary>
        [Theory]
        [InlineData(true, "Hole: M4 ")]
        [InlineData(false, "Delik: M4 ")]
        public void AHolesNameFollowsItInTheLanguageItWasMadeIn(bool english, string after)
        {
            var spec = new DrillSpec { Size = "M3" };
            var f = new ModelFeature { Drill = spec };
            using (NewNames.In(english)) f.Name = ModelFeatures.HoleName(spec);
            ModelFeatures.ChangeHole(f, d => d.Size = "M4");
            Assert.StartsWith(after, f.Name);

            f.Name = "Kablo yolu";
            ModelFeatures.ChangeHole(f, d => d.Type = HoleType.Countersink);
            Assert.Equal(("Kablo yolu", HoleType.Countersink), (f.Name, spec.Type));
        }

        /// <summary>Outside the API nobody asks: the app shows the names in its own language, and a measure changed there keeps the name's.</summary>
        [Fact]
        public void OutsideTheApiNamesAreWrittenAsTheyWere()
        {
            var w = new WorldDocument();
            Assert.Equal("Kutu", w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose()).Name);
            var doc = new ModelDocument();
            var box = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            Assert.Equal("Kutu", box.Name);
        }
    }
}
