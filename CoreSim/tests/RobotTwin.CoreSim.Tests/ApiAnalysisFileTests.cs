using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kayit-eksik] analysis.save and analysis.open: a run's result kept in a file and answered from again, nothing run twice.</summary>
    public sealed class ApiAnalysisFileTests : IDisposable
    {
        private const string Falling = "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.04,0.04,0.04],\"position\":[0,0,0.1],\"name\":\"Bilye\",\"material\":\"ÇELİK\"}]}";
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "rw-api-study-" + Guid.NewGuid().ToString("N"));

        public ApiAnalysisFileTests() => Directory.CreateDirectory(_folder);

        public void Dispose() => Directory.Delete(_folder, true);

        private static JsonNode Request(ApiSession s, string method, string json) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(json) }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, string json = "{}")
        {
            var answer = Request(s, method, json);
            Assert.True(answer["error"] == null, method + ": " + answer["error"]?.ToJsonString());
            return answer["result"]!;
        }

        private static string Reason(ApiSession s, string method, string json) => (string)Request(s, method, json)["error"]!["data"]!["reason"]!;

        private ApiSession Session() => new ApiSession(new ApiHostOptions { Workspace = _folder });

        [Fact]
        public void ASavedAnalysisAnswersInAnotherSession()
        {
            string channels, moments, hash, runId, band;
            using (var s = Session())
            {
                Ok(s, "world.load", new JsonObject { ["world_json"] = MotorAndBall().ToJson() }.ToJsonString());
                Assert.Equal("no_analysis", Reason(s, "analysis.save", "{\"path\":\"dusus\"}"));
                Ok(s, "world.save", "{\"path\":\"dusus\"}");
                var run = Ok(s, "analysis.run", "{\"seconds\":0.25,\"accuracy\":\"fast\",\"rate\":200,\"uncertainty_runs\":2}");
                hash = (string)run["provenance"]!["results_sha256"]!;
                runId = (string)run["provenance"]!["run_id"]!;
                channels = Ok(s, "analysis.channels").ToJsonString();
                moments = Ok(s, "analysis.moments").ToJsonString();
                band = FirstBand(s);

                var saved = Ok(s, "analysis.save", "{\"path\":\"calisma/dusus\"}");
                Assert.True(File.Exists((string)saved["path"]!));
                Assert.EndsWith(".rwanalysis", (string)saved["path"]!);
                Assert.Equal(new FileInfo((string)saved["path"]!).Length, (long)saved["bytes"]!);
                Assert.Equal(Path.Combine(_folder, "dusus.rwworld"), (string)saved["world_path"]!);   // the app opens the study with its world
            }

            using (var s = Session())
            {
                Ok(s, "world.load", "{\"path\":\"dusus.rwworld\"}");
                var opened = Ok(s, "analysis.open", "{\"path\":\"calisma/dusus.rwanalysis\"}");
                Assert.True((bool)opened["world"]!["same"]!);
                Assert.Equal(hash, (string)opened["provenance"]!["results_sha256"]!);
                Assert.Equal(runId, (string)opened["provenance"]!["run_id"]!);
                Assert.Equal(runId, (string)Ok(s, "analysis.provenance")["run_id"]!);
                Assert.Equal(channels, Ok(s, "analysis.channels").ToJsonString());
                Assert.Equal(moments, Ok(s, "analysis.moments").ToJsonString());
                Assert.Equal(band, FirstBand(s));

                // a world changed since still takes it, and says so
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.02,0.02,0.02],\"position\":[0.5,0,0.01]}]}");
                Assert.False((bool)Ok(s, "analysis.open", "{\"path\":\"calisma/dusus.rwanalysis\"}")["world"]!["same"]!);
            }
        }

        /// <summary>A ball that falls beside a motor on four AA cells, whose resistance and constant have their tolerances.</summary>
        private static WorldDocument MotorAndBall()
        {
            var w = new WorldDocument { Title = "Motor ve bilye" };
            w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = 0.3, Z = 0.1 }, "ÇELİK");
            var motor = w.AddComponent(PartLibrary.Default, "motor-tt", new WorldPose { Z = 0.02 });
            var cells = w.AddComponent(PartLibrary.Default, "bat-4aa", new WorldPose { Y = 0.1 });
            motor.IsStatic = cells.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = cells.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" });
            w.Connect(new CableEnd { ObjectId = cells.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" });
            return w;
        }

        private static string FirstBand(ApiSession s)
        {
            foreach (var c in Ok(s, "analysis.channels").AsArray())
            {
                var one = Ok(s, "analysis.channel", new JsonObject { ["name"] = (string)c!["name"]!, ["max"] = 20 }.ToJsonString())["channels"]![0]!;
                if (!(one["band"] is JsonObject band)) continue;
                Assert.Equal(2, (int)band["runs"]!);
                var low = band["low"]!.AsArray();
                var high = band["high"]!.AsArray();
                Assert.Equal(one["values"]!.AsArray().Count, low.Count);
                if (low.Zip(high).Any(x => (double)x.First! < (double)x.Second!)) return one.ToJsonString();
            }

            Assert.Fail("no channel the tolerances moved");
            return string.Empty;
        }

        [Fact]
        public void AnAnalysisOfAnotherWorldIsRefused()
        {
            using var s = Session();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", Falling);
            Ok(s, "analysis.run", "{\"seconds\":0.05,\"accuracy\":\"fast\"}");
            Assert.Null(Ok(s, "analysis.save", "{\"path\":\"a\"}")["world_path"]);   // the world is in no file
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Assert.Equal("wrong_world", Reason(s, "analysis.open", "{\"path\":\"a.rwanalysis\"}"));
            Assert.Equal("no_analysis", Reason(s, "analysis.channels", "{}"));
            Assert.Equal("unknown_file", Reason(s, "analysis.open", "{\"path\":\"yok.rwanalysis\"}"));
            File.WriteAllBytes(Path.Combine(_folder, "bozuk.rwanalysis"), File.ReadAllBytes(Path.Combine(_folder, "a.rwanalysis")).Take(500).ToArray());
            Assert.Equal("invalid_data", Reason(s, "analysis.open", "{\"path\":\"bozuk.rwanalysis\"}"));
        }

        /// <summary>One the app wrote before the file said what made it: opened, its run's record made of what it does say.</summary>
        [Fact]
        public void AnOlderStudyOpens()
        {
            using var s = Session();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", Falling);
            Ok(s, "world.save", "{\"path\":\"w\"}");
            var w = WorldDocument.Load(Path.Combine(_folder, "w.rwworld"));
            var r = AnalysisRun.Run(w, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.05, OutputRate = 100, Accuracy = AccuracyPreset.Fast, Seed = 7 });
            r.Provenance = null;
            r.Save(Path.Combine(_folder, "eski.rwanalysis"));
            var opened = Ok(s, "analysis.open", "{\"path\":\"eski.rwanalysis\"}");
            Assert.Null(opened["world"]!["same"]);
            Assert.Null(opened["provenance"]!["version"]);
            Assert.Equal(7, (int)opened["provenance"]!["seed"]!);
            Assert.NotNull((string?)opened["provenance"]!["results_sha256"]);
        }

        /// <summary>A render given live inputs is carried on with those in its checkpoint; others are refused.</summary>
        [Fact]
        public void ACheckpointCarriesItsInputs()
        {
            using var s = Session();
            Ok(s, "world.load", "{\"example\":\"ps5-car\",\"firmware\":false}");
            Ok(s, "gamepad.set", "{\"throttle\":0.5}");
            Ok(s, "sim.step", "{\"duration\":0.05}");
            Ok(s, "gamepad.set", "{\"left\":[0.8,0]}");
            var run = Ok(s, "analysis.run", "{\"seconds\":0.15,\"accuracy\":\"fast\",\"rate\":100,\"inputs\":\"session\",\"checkpoint\":{\"path\":\"ara.rwanalysis\",\"every_s\":0.04}}");
            Assert.True((bool)Ok(s, "analysis.open", "{\"path\":\"ara.rwanalysis\"}")["partial"]!);
            var resumed = Ok(s, "analysis.resume", "{\"path\":\"ara.rwanalysis\"}");
            Assert.Equal((string)run["provenance"]!["results_sha256"]!, (string)resumed["provenance"]!["results_sha256"]!);
            Assert.Equal(2, (int)resumed["inputs"]!["events"]!);
            Assert.Equal(run["inputs"]!.ToJsonString(), resumed["inputs"]!.ToJsonString());
            Assert.Contains(s.LastAnalysis!.Log, n => n.Contains("(2 olay uygulandı)"));
            Ok(s, "gamepad.set", "{\"left\":[0,0]}");   // no longer those the render was started with
            Assert.Equal("invalid_param", Reason(s, "analysis.resume", "{\"path\":\"ara.rwanalysis\",\"inputs\":\"session\"}"));
        }
    }
}
