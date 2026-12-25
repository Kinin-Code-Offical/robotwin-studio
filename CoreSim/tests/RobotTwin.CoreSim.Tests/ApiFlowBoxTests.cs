using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [akis-kutusu] The world's own flow box, title and description, which only the app could write: made, changed, read back and
    /// taken off through the API, and solved by cfd.solve without a box.
    /// </summary>
    public class ApiFlowBoxTests
    {
        private static JsonObject Send(ApiSession s, string method, JsonNode args) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, JsonNode? args = null)
        {
            var r = Send(s, method, args ?? new JsonObject());
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Op(string op) => new JsonObject { ["ops"] = new JsonArray(JsonNode.Parse(op)!) };

        private static ApiSession Empty()
        {
            var s = new ApiSession();
            Ok(s, "world.load", JsonNode.Parse("{\"example\":\"empty\",\"world\":true}")!);
            return s;
        }

        private static WorldDocument World(ApiSession s) => ((WorldRunner)s.Runner!).World;
        private static string Kept(ApiSession s) => JsonSerializer.Serialize(World(s).Cfd);

        private const string Duct = "{\"op\":\"flow_box\",\"box\":[[0,0,0],[0.024,0.009,0.009]],\"cell_mm\":1.5,\"faces\":{\"x_min\":{\"velocity_m_s\":[0.05,0,0]},\"x_max\":{\"pressure_pa\":0}}}";

        [Fact]
        public void AFlowBoxIsMadeSolvedChangedAndTakenOff()
        {
            using var s = Empty();
            Assert.Null(Ok(s, "world.describe")["flow_box"]);
            Assert.Equal("flow_box", (string)Ok(s, "world.edit", Op(Duct))["ids"]![0]!);
            var air = Ok(s, "cfd.solve");
            double drop = (double)air["pressure_drop_pa"]!;
            Assert.True(drop > 0);

            // what is given stands on the box the world keeps, for that run alone
            string kept = Kept(s);
            double faster = (double)Ok(s, "cfd.solve", JsonNode.Parse("{\"faces\":{\"x_min\":{\"velocity_m_s\":[0.1,0,0]}}}")!)["pressure_drop_pa"]!;
            Assert.InRange(faster / drop, 2, 4);   // between friction's, with the speed, and the entry's, with its square
            Assert.Equal(kept, Kept(s));

            // an edit changes what it names
            Ok(s, "world.edit", Op("{\"op\":\"flow_box\",\"fluid\":\"water\"}"));
            var now = Ok(s, "world.describe")["flow_box"]!;
            Assert.Equal("water", (string)now["fluid"]!);
            Assert.Equal(0.05, (double)now["faces"]!["x_min"]!["velocity_m_s"]![0]!);
            Ok(s, "world.undo");
            Assert.Equal(kept, Kept(s));

            // null: its own again
            Ok(s, "world.edit", Op("{\"op\":\"flow_box\",\"seconds\":2,\"probe\":[0.01,0.005,0.005],\"length_m\":0.003}"));
            Ok(s, "world.edit", Op("{\"op\":\"flow_box\",\"seconds\":null,\"probe\":null,\"length_m\":null}"));
            Assert.Equal(kept, Kept(s));
            Ok(s, "world.edit", Op("{\"op\":\"flow_box\",\"cell_mm\":null}"));
            Assert.Null(Ok(s, "world.describe")["flow_box"]!["cell_mm"]);
            Ok(s, "world.undo");

            // and it goes with the world's file
            string path = Path.Combine(Path.GetTempPath(), "rw-akis-" + Guid.NewGuid().ToString("N") + ".rwworld");
            try
            {
                Ok(s, "world.save", new JsonObject { ["path"] = path });
                using var other = new ApiSession();
                Ok(other, "world.load", new JsonObject { ["path"] = path });
                Assert.Equal(kept, Kept(other));
            }
            finally
            {
                File.Delete(path);
            }

            Ok(s, "world.edit", Op("{\"op\":\"flow_box\",\"remove\":true}"));
            Assert.Null(World(s).Cfd);
            Assert.NotNull(Send(s, "cfd.solve", new JsonObject())["error"]);
        }

        [Theory]
        [InlineData("{\"op\":\"flow_box\",\"cell_mm\":1}", "box", false)]
        [InlineData("{\"op\":\"flow_box\",\"remove\":true}", "the world has none", false)]
        [InlineData("{\"op\":\"flow_box\",\"box\":[[0,0,0],[0.1,0,0.1]]}", "flow_box", false)]
        [InlineData("{\"op\":\"flow_box\",\"face\":{}}", "did you mean 'faces'?", true)]
        [InlineData("{\"op\":\"flow_box\",\"faces\":{\"x_mni\":\"wall\"}}", "did you mean 'x_min'?", true)]
        [InlineData("{\"op\":\"flow_box\",\"faces\":{\"x_min\":\"open\"}}", "faces.x_min", true)]
        [InlineData("{\"op\":\"flow_box\",\"faces\":{\"z_min\":\"periodic\"}}", "z", true)]
        [InlineData("{\"op\":\"flow_box\",\"regions\":[{\"box\":[[0,0,0],[1,1,1]],\"kind\":\"porous\"}]}", "resistance", true)]
        [InlineData("{\"op\":\"flow_box\",\"regions\":[{\"box\":[[0,0,0],[1,1,1]],\"sort\":\"solid\"}]}", "sort", true)]
        [InlineData("{\"op\":\"flow_box\",\"fluid\":\"oil\"}", "fluid", true)]
        [InlineData("{\"op\":\"flow_box\",\"fluid\":{\"density\":900}}", "viscosity", true)]
        [InlineData("{\"op\":\"flow_box\",\"cell_mm\":-1}", "cell_mm", true)]
        [InlineData("{\"op\":\"about\"}", "title or description", true)]
        [InlineData("{\"op\":\"about\",\"title\":\"  \"}", "title", true)]
        [InlineData("{\"op\":\"about\",\"name\":\"x\"}", "name", true)]
        public void WhatCannotBeIsRefusedAndTheWorldStays(string op, string says, bool withBox)
        {
            using var s = Empty();
            if (withBox) Ok(s, "world.edit", Op(Duct));
            string before = Kept(s);
            var e = Send(s, "world.edit", Op(op))["error"];
            Assert.True(e != null, "took " + op);
            Assert.Contains(says, (string)e!["message"]!);
            Assert.DoesNotContain("kutu", (string)e["message"]!);   // in English
            Assert.Equal(before, Kept(s));
        }

        [Fact]
        public void AWorldIsNamedAndDescribed()
        {
            using var s = Empty();
            Ok(s, "world.edit", Op("{\"op\":\"about\",\"title\":\" Kanal \",\"description\":\"a duct\"}"));
            var d = Ok(s, "world.describe");
            Assert.Equal(("Kanal", "a duct"), ((string)d["title"]!, (string)d["description"]!));
            Ok(s, "world.edit", Op("{\"op\":\"about\",\"description\":null}"));
            d = Ok(s, "world.describe");
            Assert.Equal(("Kanal", ""), ((string)d["title"]!, (string)d["description"]!));
        }

        /// <summary>Random boxes: what is read is what was written, a second world made of it is the same, and an edit of one field leaves the others.</summary>
        [Fact]
        public void ARandomBoxReadsBackAsItWasWritten()
        {
            int runs = int.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_HUNT"), out int h) ? 40 * h : 40;
            using var s = Empty();
            using var other = Empty();
            for (int seed = 0; seed < runs; seed++)
            {
                var r = new Random(seed);
                JsonArray P(double scale) => new JsonArray(Enumerable.Range(0, 3).Select(_ => (JsonNode)Math.Round((r.NextDouble() - 0.3) * scale, 4)).ToArray());
                JsonArray B()
                {
                    var a = P(1);
                    return new JsonArray(a, new JsonArray(a.Select(x => (JsonNode)Math.Round((double)x! + 0.01 + r.NextDouble(), 4)).ToArray()));
                }

                var op = new JsonObject { ["op"] = "flow_box", ["box"] = B() };
                if (r.Next(2) == 0) op["cell_mm"] = Math.Round(0.1 + 5 * r.NextDouble(), 3);
                op["fluid"] = r.Next(3) switch { 0 => "air", 1 => "water", _ => new JsonObject { ["density"] = 100 + r.Next(2000), ["viscosity"] = 0.001 * (1 + r.Next(50)) } };
                var faces = new JsonObject { ["x_min"] = new JsonObject { ["pressure_pa"] = r.Next(-50, 50) } };
                foreach (string f in new[] { "x_max", "y_min", "y_max" })
                    if (r.Next(2) == 0) faces[f] = r.Next(3) switch { 0 => "wall", 1 => new JsonObject { ["pressure_pa"] = r.Next(100) }, _ => new JsonObject { ["velocity_m_s"] = P(3) } };
                if (r.Next(3) == 0) (faces["z_min"], faces["z_max"]) = ("periodic", "periodic");
                op["faces"] = faces;
                if (r.Next(2) == 0)
                    op["regions"] = new JsonArray(Enumerable.Range(0, r.Next(4)).Select(i =>
                    {
                        var g = new JsonObject { ["box"] = B(), ["kind"] = r.Next(2) == 0 ? "solid" : "porous" };
                        if ((string)g["kind"]! == "porous") g["resistance"] = 1 + r.Next(1000);
                        if (r.Next(2) == 0) g["name"] = "r" + i;
                        return (JsonNode)g;
                    }).ToArray());
                if (r.Next(2) == 0) op["world_solids"] = r.Next(2) == 0;
                if (r.Next(2) == 0) op["seconds"] = r.Next(10);
                if (r.Next(2) == 0) op["probe"] = P(1);
                if (r.Next(2) == 0) op["length_m"] = 0.5 + r.Next(5);
                if (r.Next(2) == 0) op["max_steps"] = 1000 + r.Next(100000);

                if (World(s).Cfd != null) Ok(s, "world.edit", Op("{\"op\":\"flow_box\",\"remove\":true}"));
                Ok(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(op.DeepClone()) });
                var read = Ok(s, "world.describe")["flow_box"]!.AsObject();
                foreach (var kv in op)
                {
                    if (kv.Key == "op") continue;
                    if (kv.Key == "faces")
                        foreach (var f in kv.Value!.AsObject()) Assert.True(JsonNode.DeepEquals(Same(f.Value), Same(read["faces"]![f.Key])), seed + " " + f.Key + ": " + read["faces"]!.ToJsonString());
                    else Assert.True(JsonNode.DeepEquals(Same(kv.Value), Same(read[kv.Key])), seed + " " + kv.Key + ": wrote " + kv.Value!.ToJsonString() + ", read " + read[kv.Key]?.ToJsonString());
                }

                // a world made of only what was read
                var again = read.DeepClone().AsObject();
                again["op"] = "flow_box";
                if (World(other).Cfd != null) Ok(other, "world.edit", Op("{\"op\":\"flow_box\",\"remove\":true}"));
                Ok(other, "world.edit", new JsonObject { ["ops"] = new JsonArray(again) });
                Assert.Equal(Kept(s), Kept(other));

                // one field changed: the others as they were
                string[] names = { "cell_mm", "seconds", "probe", "length_m", "fluid" };
                string one = names[r.Next(names.Length)];
                Ok(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "flow_box", [one] = one switch { "probe" => P(1), "fluid" => "air", _ => 2.5 } }) });
                var after = Ok(s, "world.describe")["flow_box"]!.AsObject();
                foreach (string k in read.Select(x => x.Key).Union(after.Select(x => x.Key)).Where(k => k != one))
                    Assert.True(JsonNode.DeepEquals(read[k], after[k]), seed + ": " + one + " changed " + k);
            }
        }

        /// <summary>Numbers told apart by value (1 and 1.0 are one).</summary>
        private static JsonNode? Same(JsonNode? n) => n switch
        {
            JsonArray a => new JsonArray(a.Select(Same).ToArray()),
            JsonObject o => new JsonObject(o.Select(k => KeyValuePair.Create(k.Key, Same(k.Value)))),
            JsonValue v when v.TryGetValue(out string? t) => t,
            JsonValue v when v.TryGetValue(out bool b) => b,
            null => null,
            _ => double.Parse(n.ToJsonString(), CultureInfo.InvariantCulture)
        };
    }
}
