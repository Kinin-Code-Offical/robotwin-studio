using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kesit-gorunus] Sections and details through the API: asked for in a call, kept with the part, saved with its file.</summary>
    public sealed class SheetSectionApiTests : IDisposable
    {
        private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "rw-sheet-" + Guid.NewGuid().ToString("N"))).FullName;

        public void Dispose() => Directory.Delete(_folder, true);

        private static JsonObject Send(ApiSession s, string method, string args = "{}") =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Refused(ApiSession s, string method, string args)
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] != null, method + " took " + args);
            return r["error"]!.ToJsonString();
        }

        private static string Text(JsonNode r) => Encoding.UTF8.GetString(Convert.FromBase64String((string)r["data"]!));

        private static string[] Names(JsonNode r, string kind) => r["views"]!.AsArray().Where(v => (string)v!["kind"]! == kind).Select(v => (string)v!["name"]!).ToArray();

        /// <summary>A block of 80 × 50 × 20 mm standing in the world.</summary>
        private static ApiSession World()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.08,0.05,0.02],\"name\":\"Block\",\"material\":\"PLA\",\"position\":[0,0,0.01]}]}");
            return s;
        }

        /// <summary>The world as its file has it.</summary>
        private string Saved(ApiSession s)
        {
            string file = Path.Combine(_folder, "saved.rwworld");
            Ok(s, "world.save", new JsonObject { ["path"] = file }.ToJsonString());
            return WorldDocument.Load(file).ToJson();
        }

        private const string Ways = "\"sections\":[{\"axis\":\"x\",\"at_mm\":30},{\"axis\":\"z\",\"at_mm\":5,\"flip\":true}],\"details\":[{\"view\":\"A\",\"x_mm\":10,\"y_mm\":10,\"radius_mm\":4,\"scale\":5}]";

        [Fact]
        public void ACallsSectionsAreDrawnAndNotKept()
        {
            var s = World();
            var r = Ok(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Block\"," + Ways + "}");
            Assert.Equal(new[] { "A", "B" }, Names(r, "section"));
            Assert.Equal(new[] { "C" }, Names(r, "detail"));
            var views = r["views"]!.AsArray();
            Assert.InRange((double)views.Single(v => (string)v!["name"]! == "A")!["area_mm2"]!, 999, 1001);
            Assert.InRange((double)views.Single(v => (string)v!["name"]! == "B")!["area_mm2"]!, 3999, 4001);
            Assert.Equal("5:1", (string)views.Single(v => (string)v!["name"]! == "C")!["scale"]!);
            Assert.Equal("1:1", (string)r["scale"]!);
            Assert.StartsWith("A", (string)r["sheet"]!);
            Assert.Null(r["left_out"]);
            string svg = Text(r);
            Assert.Contains("A–A", svg);
            Assert.Contains("B–B", svg);
            Assert.Contains("C (5:1)", svg);
            var plain = Ok(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Block\"}");
            Assert.Empty(Names(plain, "section"));
            Assert.Equal("A4", (string)plain["sheet"]!);
        }

        [Fact]
        public void WhatIsKeptWithAPartIsDrawnAndComesBackFromTheFile()
        {
            var s = World();
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Block\",\"drawing\":{" + Ways + ",\"hidden\":false}}]}");
            JsonNode Block() => Ok(s, "world.describe")["objects"]!.AsArray().Single(o => (string)o!["name"]! == "Block")!;
            var kept = Block()["drawing"]!;
            Assert.Equal("x", (string)kept["sections"]![0]!["axis"]!);
            Assert.True((bool)kept["sections"]![1]!["flip"]!);
            Assert.Equal(5, (double)kept["details"]![0]!["scale"]!);
            Assert.False((bool)kept["hidden"]!);
            var drawn = Ok(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Block\"}");
            Assert.Equal(new[] { "A", "B" }, Names(drawn, "section"));
            // a call's own sections stand in for the kept ones, and the kept ones stay
            Assert.Equal(new[] { "A" }, Names(Ok(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Block\",\"sections\":[{\"axis\":\"y\",\"at_mm\":20}],\"details\":[]}"), "section"));
            Assert.Equal(2, Block()["drawing"]!["sections"]!.AsArray().Count);
            // what was given is what an edit takes back
            Ok(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "set", ["id"] = "Block", ["drawing"] = kept.DeepClone() }) }.ToJsonString());
            Assert.Equal(kept.ToJsonString(), Block()["drawing"]!.ToJsonString());

            string file = Path.Combine(_folder, "w.rwworld");
            Ok(s, "world.save", new JsonObject { ["path"] = file }.ToJsonString());
            var read = WorldDocument.Load(file).Objects.Single(o => o.Name == "Block").Drawing!;
            Assert.Equal(new[] { "x", "z" }, read.Sections.Select(x => x.Axis));
            Assert.Equal("A", read.Details.Single().View);
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Block\",\"drawing\":null}]}");
            Assert.Null(Block()["drawing"]);
            Assert.DoesNotContain("\"drawing\"", Saved(s), StringComparison.OrdinalIgnoreCase);   // a plain part writes nothing of it
        }

        [Fact]
        public void ADraftsPartIsDrawnAsThePageDrawsIt()
        {
            var s = new ApiSession();
            Ok(s, "model.new", "{\"title\":\"Bracket\"}");
            string id = (string)Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":80,\"y\":50,\"z\":20}}]}")["objects"]![0]!["id"]!;
            Ok(s, "model.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "set", ["id"] = id, ["drawing"] = JsonNode.Parse("{" + Ways + "}") }) }.ToJsonString());
            Assert.Equal(2, Ok(s, "model.get")["objects"]![0]!["drawing"]!["sections"]!.AsArray().Count);
            string pdf = Path.Combine(_folder, "b.pdf"), svg = Path.Combine(_folder, "b.svg"), dxf = Path.Combine(_folder, "b.dxf");
            string At(string path, string more = "") => "{\"path\":" + JsonValue.Create(path)!.ToJsonString() + more + "}";
            Assert.Equal(new[] { "A", "B" }, Names(Ok(s, "model.export", At(pdf)), "section"));
            Assert.Equal("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 4));
            Assert.Equal(new[] { "A" }, Names(Ok(s, "model.export", At(svg, ",\"sections\":[{\"axis\":\"x\",\"at_mm\":7}],\"details\":[]")), "section"));
            Assert.Contains("A–A", File.ReadAllText(svg));
            Assert.Equal(4, (int)Ok(s, "model.export", At(dxf, ",\"view\":\"front\""))["lines"]!);

            // two parts together: the sheet of the whole, kept with the document
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":10,\"y\":10,\"z\":60},\"at\":[0,0,0]},{\"op\":\"about\",\"drawing\":{\"sections\":[{\"axis\":\"y\",\"at_mm\":25}]}}]}");
            Assert.Equal("y", (string)Ok(s, "model.get")["drawing"]!["sections"]![0]!["axis"]!);
            Assert.Equal(new[] { "A" }, Names(Ok(s, "model.export", At(pdf)), "section"));
            string file = Path.Combine(_folder, "b.rwmodel");
            Ok(s, "model.save", At(file));
            var read = ModelDocument.Load(file);
            Assert.Equal("y", read.Drawing!.Sections.Single().Axis);
            Assert.Equal(2, read.Find(id)!.Drawing!.Sections.Count);
        }

        [Fact]
        public void WhatCannotBeDrawnIsRefusedByName()
        {
            var s = World();
            string Ask(string more) => Refused(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Block\"," + more + "}");
            Assert.Contains("sections[0].axis", Ask("\"sections\":[{\"axis\":\"w\",\"at_mm\":5}]"));
            Assert.Contains("between 0 and 80", Ask("\"sections\":[{\"axis\":\"x\",\"at_mm\":80}]"));
            Assert.Contains("sections[1].at_mm", Ask("\"sections\":[{\"axis\":\"x\",\"at_mm\":8},{\"axis\":\"z\",\"at_mm\":-1}]"));
            Assert.Contains("at_mm", Ask("\"sections\":[{\"axis\":\"x\"}]"));
            Assert.Contains("angle", Ask("\"sections\":[{\"axis\":\"x\",\"at_mm\":5,\"angle\":3}]"));
            Assert.Contains("sections", Ask("\"sections\":{\"axis\":\"x\",\"at_mm\":5}"));
            Assert.Contains("details[0].view", Ask("\"details\":[{\"view\":\"A\",\"x_mm\":5,\"y_mm\":5,\"radius_mm\":2}]"));
            Assert.Contains("radius_mm", Ask("\"details\":[{\"view\":\"top\",\"x_mm\":5,\"y_mm\":5,\"radius_mm\":0}]"));
            string before = Saved(s);
            Assert.Contains("drawing", Refused(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Block\",\"drawing\":5}]}"));
            Assert.Contains("section", Refused(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Block\",\"drawing\":{\"section\":[]}}]}"));
            Assert.Equal(before, Saved(s));
        }
    }
}
