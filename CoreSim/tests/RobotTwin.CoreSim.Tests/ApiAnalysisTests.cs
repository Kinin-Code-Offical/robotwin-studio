using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d12-7] The render's analysis through the API: run on a copy of the world, its channels read as time series.</summary>
    public class ApiAnalysisTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Reason(ApiSession s, string method, string paramsJson) => (string)Request(s, method, paramsJson)["error"]!["data"]!["reason"]!;

        [Fact]
        public void AFallingBoxIsRecordedAndReadBack()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Assert.Equal("no_analysis", Reason(s, "analysis.channels", "{}"));

            var run = Ok(s, "analysis.run", "{\"seconds\":0.25,\"accuracy\":\"fast\",\"rate\":200}");
            Assert.InRange((double)run["simulated_s"]!, 0.24, 0.26);
            Assert.True((int)run["channels"]! > 5);
            Assert.Equal(0.0, (double)Ok(s, "sim.status")["time"]!);   // the session's own run did not move

            var z = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"body/\"}")).Select(c => (string)c!["name"]!).FirstOrDefault(n => n.EndsWith("/z", StringComparison.Ordinal) || n.EndsWith("/pz", StringComparison.Ordinal));
            Assert.False(z == null, "a height channel for the box");
            var series = Ok(s, "analysis.channel", "{\"name\":\"" + z + "\",\"max\":20}");
            var values = ((JsonArray)series["channels"]![0]!["values"]!).Select(v => (double)v!).ToList();
            Assert.True(values.Count <= 21 && values.Count >= 10, "decimated to about 20: " + values.Count);
            // free fall from 0.5 m: after 0.25 s it has dropped g·t²/2 ≈ 0.31 m
            Assert.InRange(values[0] - values[values.Count - 1], 0.25, 0.36);
            Assert.Equal("unknown_channel", Reason(s, "analysis.channel", "{\"name\":\"no/such\"}"));
            Assert.Equal("invalid_param", Reason(s, "analysis.run", "{\"accuracy\":\"heroic\"}"));
        }

        [Fact]
        public void ARenderCarriedOnFromItsCheckpointIsTheSameRecord()
        {
            // [r-simulasyon] analysis.run writes its checkpoint as it goes; analysis.resume carries it on to the same record
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.3],\"name\":\"Kutu\"}]}");
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-api-ck-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                string json = "{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":100,\"cores\":2,\"record\":{\"dense_window_s\":0.02,\"dense_factor\":5},\"checkpoint\":{\"path\":\"" + path.Replace("\\", "\\\\") + "\",\"every_s\":0.1}}";
                var run = Ok(s, "analysis.run", json);
                Assert.True(System.IO.File.Exists(path), "the checkpoint written");
                var resumed = Ok(s, "analysis.resume", "{\"path\":\"" + path.Replace("\\", "\\\\") + "\"}");
                Assert.Equal((int)run["samples"]!, (int)resumed["samples"]!);
                Assert.Equal((string)run["provenance"]!["results_sha256"]!, (string)resumed["provenance"]!["results_sha256"]!);

                // another world does not take it
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.02,0.02,0.02],\"position\":[0.2,0,0.2]}]}");
                Assert.Equal("invalid_param", Reason(s, "analysis.resume", "{\"path\":\"" + path.Replace("\\", "\\\\") + "\"}"));
                Assert.Equal("invalid_param", Reason(s, "analysis.run", "{\"record\":{\"dense_windw_s\":0.1}}"));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public void TheRendersReportsComeThroughTheApi()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Assert.Equal("no_analysis", Reason(s, "analysis.report", "{}"));
            Ok(s, "analysis.run", "{\"seconds\":0.25,\"accuracy\":\"fast\",\"rate\":200}");

            var all = Ok(s, "analysis.report").AsObject();
            Assert.Equal(new[] { "motion", "joints", "contacts", "fatigue", "spectrum", "energy", "power" }, all.Select(kv => kv.Key).ToArray());

            var two = Ok(s, "analysis.report", "{\"kinds\":[\"motion\",\"energy\"]}").AsObject();
            Assert.Equal(2, two.Count);
            var box = ((JsonArray)two["motion"]!).Single(m => (string)m!["name"]! == "Kutu")!;
            // free fall for 0.25 s: g·t²/2 ≈ 0.31 m down at g·t ≈ 2.45 m/s
            Assert.InRange((double)box["path_m"]!, 0.25, 0.36);
            Assert.InRange((double)box["max_speed_m_s"]!, 2.1, 2.7);
            Assert.True((double)two["energy"]!["potential_change_j"]! < 0, "the box went down");
            Assert.Equal("invalid_param", Reason(s, "analysis.report", "{\"kinds\":[\"horoscope\"]}"));
        }

        [Fact]
        public void TheReplayIsAPictureAndEveryFieldIsThere()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            string box = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}")["ids"]![0]!;
            Assert.Equal("no_analysis", Reason(s, "analysis.frame", "{\"time\":0.1}"));
            Ok(s, "analysis.run", "{\"seconds\":0.25,\"accuracy\":\"fast\",\"rate\":200}");

            // the replay as a picture at two moments, the bodies painted by their speed
            var early = Ok(s, "analysis.frame", "{\"time\":0.0,\"width\":64,\"height\":48,\"overlay\":\"speed\"}");
            Assert.Equal(64, (int)early["width"]!);
            Assert.False(string.IsNullOrEmpty((string?)early["data"]));
            Assert.Equal("m/s", (string)early["scale"]!["unit"]!);
            var late = Ok(s, "analysis.frame", "{\"time\":0.24,\"width\":64,\"height\":48,\"overlay\":\"speed\",\"object\":\"Kutu\"}");
            Assert.True((double)late["values"]![box]! > (double)early["values"]![box]! + 1.5, "the box falls faster: " + late["values"]);
            Assert.True((double)late["target"]![2]! < 0.35, "the picture looks where the box is then");
            Assert.Equal("unknown_overlay", Reason(s, "analysis.frame", "{\"time\":0.1,\"overlay\":\"vibes\"}"));

            // the fields: none heated, none solved, no air here; the events are there to read
            Assert.Empty((JsonArray)Ok(s, "analysis.thermal"));
            Assert.Empty((JsonArray)Ok(s, "analysis.modal"));
            Assert.IsType<JsonArray>(Ok(s, "analysis.heat_field"));
            Assert.Equal("unknown_heat_field", Reason(s, "analysis.heat_field", "{\"object\":\"nothing\"}"));
            Assert.Empty((JsonArray)Ok(s, "analysis.flow"));
            Assert.IsType<JsonArray>(Ok(s, "analysis.events", "{\"max\":5}"));
            Assert.Equal("unknown_solved_part", Reason(s, "analysis.stress_field", "{\"object\":\"Kutu\"}"));
            Assert.Equal("unknown_heated_part", Reason(s, "analysis.thermal", "{\"object\":\"Kutu\"}"));
        }

        [Fact]
        public void EverySensorsReadingIsRecorded()
        {
            // a line sensor (and a GPS, whose first fix comes after a second) in an empty world: the readings become "sense/…" channels
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"line-tcrt5000\",\"position\":[0,0,0.02],\"name\":\"Çizgi\"},{\"op\":\"add_part\",\"part\":\"gps\",\"position\":[0.2,0,0.02],\"name\":\"GPS\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":100}");
            var sense = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"sense/\",\"max\":5000}")).ToList();
            var names = sense.Select(c => (string)c!["name"]!).ToList();
            Assert.Contains(names, n => n.EndsWith("/line0", StringComparison.Ordinal));     // the channel's reflectance
            Assert.Contains(names, n => n.EndsWith("/line0_x", StringComparison.Ordinal));   // and where its spot is
            Assert.Contains(sense, c => ((string)c!["group"]!).StartsWith("Sensörler/", StringComparison.Ordinal));
            Assert.Empty((JsonArray)Ok(s, "analysis.lidar"));
        }

        [Fact]
        public void ARenderIsWrittenAsAPageAndAsJson()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.25,\"accuracy\":\"fast\",\"rate\":200}");
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-report-" + Guid.NewGuid().ToString("N"));
            try
            {
                string html = System.IO.Path.Combine(dir, "box.html");
                var page = Ok(s, "analysis.export", "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(html) + "}");
                Assert.Equal("html", (string)page["format"]!);
                string text = System.IO.File.ReadAllText(html);
                Assert.StartsWith("<!doctype html>", text);
                Assert.Contains("<svg", text);              // the charts are in the page
                Assert.Contains("Energy balance", text);
                Assert.Contains("Kutu", text);
                Assert.DoesNotContain("http", text);        // nothing outside the file

                Ok(s, "analysis.export", "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(System.IO.Path.Combine(dir, "box-tr.html")) + ",\"language\":\"tr\"}");
                Assert.Contains("Enerji bilançosu", System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "box-tr.html")));

                string json = System.IO.Path.Combine(dir, "box.json");
                Assert.Equal("json", (string)Ok(s, "analysis.export", "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(json) + "}")["format"]!);
                var doc = JsonNode.Parse(System.IO.File.ReadAllText(json))!;
                Assert.InRange((double)doc["simulated_s"]!, 0.24, 0.26);
                Assert.Contains(((JsonArray)doc["reports"]!["motion"]!), m => (string)m!["name"]! == "Kutu");
                Assert.Equal("invalid_param", Reason(s, "analysis.export", "{\"path\":\"x.html\",\"language\":\"fr\"}"));
            }
            finally
            {
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            }
        }
    }
}
