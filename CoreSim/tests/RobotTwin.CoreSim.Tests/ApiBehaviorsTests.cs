using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Fmi;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;
using RobotTwin.CoreSim.Sdk.Scripting;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[davranis-api] A world's air, force fields, behaviours and C# scripts put in, run and read through the API.</summary>
    [Collection("SharedTypes")]   // one list of script types for the whole process: a class that loads scripts takes away another's
    public sealed class ApiBehaviorsTests
    {
        private readonly ITestOutputHelper _out;

        public ApiBehaviorsTests(ITestOutputHelper output) => _out = output;

        private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

        private static JsonNode Call(ApiSession s, string method, string p) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = O(p) }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + " " + p + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Refused(ApiSession s, string method, string p)
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] != null, method + " " + p + " was not refused");
            return (string)r["error"]!["message"]!;
        }

        private static JsonNode Edit(ApiSession s, params string[] ops) => Ok(s, "world.edit", "{\"ops\":[" + string.Join(",", ops) + "]}");

        private static string NotEdited(ApiSession s, string op) => Refused(s, "world.edit", "{\"ops\":[" + op + "]}");

        private const string Load = "{\"example\":\"empty\",\"world\":true,\"environment\":{\"gravity\":0}}";

        private static ApiSession Empty(ApiHostOptions? host = null)
        {
            var s = new ApiSession(host);
            Ok(s, "world.load", Load);
            return s;
        }

        private static ApiHostOptions WithScripts() =>
            new ApiHostOptions { Scripts = true, ScriptFolder = Path.Combine(Path.GetTempPath(), "rw-api-scripts") };

        private const string Box = "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"mass_g\":100,\"position\":[0,0,5],\"name\":\"Box\"}";

        private static Vec3 Velocity(ApiSession s, string id = "Box") => V(Ok(s, "object.get_pose", $"{{\"id\":\"{id}\"}}")["linear_velocity"]!);

        private static Vec3 Position(ApiSession s, string id = "Box") => V(Ok(s, "object.get_pose", $"{{\"id\":\"{id}\"}}")["position"]!);

        private static Vec3 V(JsonNode a) => new Vec3((double)a[0]!, (double)a[1]!, (double)a[2]!);

        private static JsonObject[] Events(ApiSession s) => Ok(s, "events.poll").AsArray().Select(e => (JsonObject)e!).ToArray();

        /// <summary>A force field and a wind asked for through the API do what their closed forms say.</summary>
        [Fact]
        public void AFieldAndTheAirDoWhatTheirFormulasSay()
        {
            using var s = Empty();
            // 0.5 N on 100 g without air: 5 m/s after a second; twice as heavy, half of it, unless it is an acceleration
            Edit(s, Box, "{\"op\":\"air\",\"drag\":false}", "{\"op\":\"field\",\"kind\":\"uniform\",\"strength\":0.5,\"direction\":[0,3,4]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":100}");
            var v = Velocity(s);
            Assert.InRange((v - new Vec3(0, 3, 4)).Length, 0, 1e-6);
            Edit(s, "{\"op\":\"field\",\"field\":\"uniform\",\"acceleration\":true,\"strength\":2,\"direction\":[1,0,0]}", "{\"op\":\"set\",\"id\":\"Box\",\"mass_g\":700}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":100}");
            Assert.InRange((Velocity(s) - new Vec3(2, 0, 0)).Length, 0, 1e-6);

            // a ball let fall through air of a known density, with a drag coefficient and an area of its own: sqrt(2 m g / (rho Cd A))
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            var made = Edit(s, "{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.1,0.1,0.1],\"mass_g\":50,\"position\":[0,0,300],\"name\":\"Ball\"}",
                "{\"op\":\"air\",\"density\":1.2}", "{\"op\":\"object_air\",\"id\":\"Ball\",\"cd\":0.5,\"area_m2\":0.01}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":1000}");
            double g = ((WorldRunner)s.Runner!).World.Environment.RunGravity, end = Math.Sqrt(2 * 0.05 * g / (1.2 * 0.5 * 0.01));
            _out.WriteLine($"v = {Velocity(s, "Ball").Z:F4}, formula {-end:F4}");
            Assert.InRange(Velocity(s, "Ball").Z, -end * 1.002, -end * 0.998);
            Assert.Equal(1.2, (double)Ok(s, "world.behaviors")["air"]!["density"]!, 12);

            // carried by a wind it comes to the wind's own speed
            Edit(s, "{\"op\":\"air\",\"wind_speed\":3,\"wind_direction_deg\":90}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":1000}");
            Assert.InRange(Velocity(s, "Ball").Y, 2.98, 3.001);
            Assert.InRange((double)Ok(s, "world.behaviors")["air"]!["wind"]![1]!, 2.999, 3.001);
        }

        /// <summary>A world made edit by edit moves bit for bit as the same one written by hand, and is saved as it.</summary>
        [Fact]
        public void EditsMakeTheWorldThatIsWrittenByHand()
        {
            using var s = Empty();
            var ids = Edit(s, Box, "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"mass_g\":300,\"position\":[0.4,0,5],\"name\":\"Other\"}",
                "{\"op\":\"air\",\"wind_speed\":2,\"turbulence\":\"dryden\",\"intensity\":0.4,\"length_scale\":3,\"seed\":7,\"pressure_hpa\":900}",
                "{\"op\":\"field\",\"kind\":\"vortex\",\"name\":\"Whirl\",\"position\":[0.2,0,5],\"direction\":[0,0,1],\"radius\":0.3,\"strength\":1.5,\"updraft\":0.2}",
                "{\"op\":\"field\",\"kind\":\"expression\",\"name\":\"Pull\",\"expression\":\"F.x = -k*x\",\"params\":{\"k\":0.6},\"targets\":[\"Other\"]}",
                "{\"op\":\"behavior\",\"type\":\"SpringDamper\",\"id\":\"Box\",\"name\":\"Spring\",\"params\":{\"K\":12.5,\"Other\":\"Other\",\"RestLength\":0.4}}",
                "{\"op\":\"behavior\",\"expression\":\"T.z = 1e-4*sin(6*t)\",\"id\":\"Other\"}")["ids"]!;
            var here = (WorldRunner)s.Runner!;
            var doc = here.World.Clone();
            var hand = doc.Sdk = new WorldSdkSettings { Seed = 7 };
            hand.Wind.Speed = 2;
            hand.Wind.Turbulence = "dryden";
            hand.Wind.Intensity = 0.4;
            hand.Wind.LengthScale = 3;
            hand.Atmosphere.PressureHPa = 900;
            string box = (string)ids[0]!, other = (string)ids[1]!;
            hand.Fields.Add(new ForceFieldSpec { Id = "F1", Name = "Whirl", Kind = "vortex", X = 0.2, Z = 5, DirX = 0, DirZ = 1, Radius = 0.3, Strength = 1.5, Updraft = 0.2 });
            hand.Fields.Add(new ForceFieldSpec { Id = "F2", Name = "Pull", Kind = "expression", Expression = "F.x = -k*x", Parameters = { ["k"] = "0.6" }, Targets = { other } });
            hand.Behaviors.Add(new BehaviorAttachment
            {
                Id = "B1", Name = "Spring", ObjectId = box, Type = "builtin:RobotTwin.CoreSim.Sdk.Builtins.SpringDamper", Parameters = { ["K"] = "12.5", ["Other"] = "Other", ["RestLength"] = "0.4" }
            });
            hand.Behaviors.Add(new BehaviorAttachment { Id = "B2", ObjectId = other, Expression = "T.z = 1e-4*sin(6*t)" });
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(hand), System.Text.Json.JsonSerializer.Serialize(here.World.Sdk));

            using var t = new ApiSession();
            Ok(t, "world.load", new JsonObject { ["world_json"] = doc.ToJson() }.ToJsonString());
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":60}");
            Ok(t, "sim.step", "{\"dt\":0.01,\"steps\":60}");
            foreach (string id in new[] { "Box", "Other" }) Assert.Equal(Position(s, id), Position(t, id));
            Assert.True(Velocity(s).Length > 0.01);
            var said = Ok(s, "world.behaviors");
            Assert.All(said["fields"]!.AsArray().Concat(said["behaviors"]!.AsArray()), x => Assert.True((bool)x!["active"]! && (int)x["errors"]! == 0, x.ToJsonString()));

            // taken back and put on again; a part taken out takes its behaviours along
            Ok(s, "edit.undo");
            Assert.Empty(((WorldRunner)s.Runner!).World.Sdk.Behaviors);
            Ok(s, "edit.redo");
            Edit(s, "{\"op\":\"remove\",\"id\":\"Other\"}", "{\"op\":\"field\",\"field\":\"Whirl\",\"remove\":true}", "{\"op\":\"behavior\",\"behavior\":\"Spring\",\"enabled\":false}");
            var left = ((WorldRunner)s.Runner!).World.Sdk;
            Assert.Equal(new[] { "Spring" }, left.Behaviors.Select(b => b.Name));
            Assert.All(left.Fields, f => Assert.False(f.Enabled && f.Targets.Count == 0, "a field for one part acts on every part once that one is gone"));
        }

        /// <summary>A slip in an edit is refused there, with its place and the likely name, and changes nothing.</summary>
        [Fact]
        public void ASlipIsRefusedWithItsPlace()
        {
            using var s = Empty();
            Edit(s, Box);
            string before = ((WorldRunner)s.Runner!).World.ToJson();
            Assert.Contains("column 8", NotEdited(s, "{\"op\":\"behavior\",\"id\":\"Box\",\"expression\":\"F.x = 2x\"}"));
            Assert.Contains("F.x", NotEdited(s, "{\"op\":\"behavior\",\"id\":\"Box\",\"expression\":\"a = 2\"}"));
            Assert.Contains("wind.x", NotEdited(s, "{\"op\":\"field\",\"kind\":\"expression\",\"expression\":\"a = 2\"}"));
            Assert.Contains("SpringDamper", NotEdited(s, "{\"op\":\"behavior\",\"id\":\"Box\",\"type\":\"SpringDampr\"}"));
            Assert.Contains("RestLength", NotEdited(s, "{\"op\":\"behavior\",\"id\":\"Box\",\"type\":\"SpringDamper\",\"params\":{\"RestLenght\":1}}"));
            Assert.Contains("params.K", NotEdited(s, "{\"op\":\"behavior\",\"id\":\"Box\",\"type\":\"SpringDamper\",\"params\":{\"K\":-1}}"));
            Assert.Contains("params.Anchor", NotEdited(s, "{\"op\":\"behavior\",\"id\":\"Box\",\"type\":\"SpringDamper\",\"params\":{\"Anchor\":3}}"));
            Assert.Contains("'id'", NotEdited(s, "{\"op\":\"behavior\",\"type\":\"SpringDamper\"}"));
            Assert.Contains("Box", NotEdited(s, "{\"op\":\"field\",\"kind\":\"uniform\",\"targets\":[\"Bix\"]}"));
            Assert.Contains("uniform", NotEdited(s, "{\"op\":\"field\",\"kind\":\"unifrom\"}"));
            Assert.Contains("direction", NotEdited(s, "{\"op\":\"field\",\"kind\":\"uniform\",\"direction\":[0,0,0]}"));
            Assert.Contains("dryden", NotEdited(s, "{\"op\":\"air\",\"turbulence\":\"driden\"}"));
            Assert.Contains("wind_speed", NotEdited(s, "{\"op\":\"air\",\"wind_sped\":3}"));
            Assert.Equal(before, ((WorldRunner)s.Runner!).World.ToJson());
        }

        /// <summary>What goes wrong while the world runs is told with the run's events, in English, with a code.</summary>
        [Fact]
        public void WhatABehaviourDoesWrongIsTold()
        {
            using var s = Empty();
            Edit(s, Box, "{\"op\":\"behavior\",\"id\":\"Box\",\"name\":\"Root\",\"expression\":\"F.x = sqrt(0.005 - t)\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":5}");
            var told = Events(s).Where(e => (string?)e["code"] == "behavior_failed").ToArray();
            foreach (var e in told) _out.WriteLine(e.ToJsonString());
            Assert.Contains(told, e => ((string)e["message"]!).Contains("not a number") || ((string)e["message"]!).Contains("NaN"));
            Assert.Contains(told, e => ((string)e["message"]!).Contains("Switched off after 3 errors"));
            var root = Ok(s, "world.behaviors")["behaviors"]![0]!;
            Assert.False((bool)root["active"]!);
            Assert.Equal(3, (int)root["errors"]!);
            Assert.DoesNotContain(root["last_error"]!.ToString(), c => "çğıöşüÇĞİÖŞÜ".Contains(c));

            // a type nobody has: told too (it did nothing and nobody said so)
            var doc = ((WorldRunner)s.Runner!).World.Clone();
            doc.Sdk.Behaviors[0].Type = "acme:Nothing";
            Ok(s, "world.load", new JsonObject { ["world_json"] = doc.ToJson() }.ToJsonString());
            Ok(s, "sim.step", "{\"dt\":0.01}");
            Assert.Contains(Events(s), e => (string?)e["code"] == "behavior_unknown" && ((string)e["message"]!).Contains("acme"));
        }

        private static string Script(string force) => @"
namespace Pushes
{
    [Behavior(""Push"")]
    public sealed class Push : WorldBehavior
    {
        [Parameter(""gain"", Min = 0)] public double Gain { get; set; } = 1;

        public override void OnStart(IBehaviorContext ctx) => ctx.Log(""it starts"");

        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            ctx.Self.ApplyForce(new Vec3(" + force + @" * Gain, 0.01 * ctx.Random.NextDouble(), 0));
            ctx.Publish(""gain"", Gain);
        }
    }
}";

        private static string ScriptOp(string source) => new JsonObject { ["op"] = "script", ["name"] = "Push.cs", ["source"] = source }.ToJsonString();

        private const string Push = "{\"op\":\"behavior\",\"id\":\"Box\",\"type\":\"script:Pushes.Push\",\"params\":{\"Gain\":2}}";

        /// <summary>A server that was not told to run scripts compiles none and starts no process; the world runs without them, and says so.</summary>
        [Fact]
        public void ScriptsRunOnlyWhereTheServerMay()
        {
            string folder = Path.Combine(Path.GetTempPath(), "rw-api-scripts-no-" + Guid.NewGuid().ToString("N"));
            using var s = Empty(new ApiHostOptions { ScriptFolder = folder });
            Assert.Contains("--scripts", Edit(s, ScriptOp("// nothing yet"))["warnings"]!.ToJsonString());
            Edit(s, "{\"op\":\"script\",\"script\":\"Push.cs\",\"remove\":true}");
            var made = Edit(s, Box, ScriptOp(Script("1")), Push);
            Assert.Contains("--scripts", made["warnings"]!.ToJsonString());
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            Assert.Equal(0, Velocity(s).Length);
            Assert.Single(Events(s), e => (string?)e["code"] == "script_not_allowed");
            Assert.Null(((WorldRunner)s.Runner!).Physics!.Sdk!.Sandbox);
            Assert.False(Directory.Exists(folder));
            Assert.Contains("--scripts", (string)Ok(s, "world.behaviors")["scripts_run"]!);
            Assert.Contains("--scripts", Refused(s, "script.build", "{}"));
        }

        /// <summary>
        /// A script through the API moves the world as it does in the app, and two sessions with different scripts of one name each run their
        /// own; nothing of them is loaded into the types the process shares.
        /// </summary>
        [ScriptSandboxFact]
        public void AWorldsScriptsRunApartThroughTheApi()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            using var s = Empty(WithScripts());
            Edit(s, Box, "{\"op\":\"air\",\"drag\":false}", ScriptOp(Script("0.5")), Push);
            using var t = Empty(WithScripts());
            Edit(t, Box, "{\"op\":\"air\",\"drag\":false}", ScriptOp(Script("-3")), Push);
            Assert.Null(BehaviorRegistry.Shared.Find("script:Pushes.Push"));
            foreach (var x in new[] { s, t }) Ok(x, "sim.step", "{\"dt\":0.01,\"steps\":50}");
            Assert.InRange(Velocity(s).X, 5 - 1e-6, 5 + 1e-6);     // 0.5 * 2 N on 100 g for half a second
            Assert.InRange(Velocity(t).X, -30 - 1e-6, -30 + 1e-6);
            Assert.True(((WorldRunner)s.Runner!).Physics!.Sdk!.Sandbox!.Alive);
            Assert.Contains(Events(s), e => (string?)e["code"] == "script_log" && ((string)e["message"]!).Contains("it starts"));
            var said = Ok(s, "world.behaviors");
            Assert.Equal("apart", (string)said["scripts_run"]!);
            Assert.Equal(2.0, (double)said["readings"]!["gain"]!);
            var type = Ok(s, "behavior.types", "{\"kind\":\"behavior\"}")["types"]!.AsArray().Single(x => (string)x!["key"]! == "script:Pushes.Push")!;
            Assert.Equal("1", (string)type["parameters"]![0]!["default"]!);
            Assert.Contains("params.Gain", NotEdited(s, "{\"op\":\"behavior\",\"behavior\":\"B1\",\"params\":{\"Gain\":-2}}"));

            // the same script, trusted and in this process, moves the same world bit for bit the same
            var doc = ((WorldRunner)s.Runner!).World.Clone();
            doc.Sdk.Scripts[0].Source += "// here";   // another content than the session's: a list of types of its own
            var built = ScriptCompiler.Build(new[] { ("Push.cs", doc.Sdk.Scripts[0].Source) }, "ApiPushHere", workRoot: WithScripts().ScriptFolder);
            Assert.True(built.Success, built.Summary);
            using (var held = ScriptTypes.Hold(doc, false, null)!)
            using (ScriptTypes.Ask(false))
            {
                Assert.Null(new PluginHost(held.Registry).LoadScripts(built.AssemblyPath!, trusted: true).Error);
                using var here = new WorldRunner(doc, new RunnerOptions());
                for (int i = 0; i < 50; i++) here.Step(0.01);
                Assert.Null(here.Physics!.Sdk!.Sandbox);
                Assert.Equal(here.Physics.PoseOf(doc.Objects.Single(o => o.Name == "Box").Id)!.Value.Position, Position(s));
            }

            // the runs an experiment makes of it, on threads of their own, have them too: 1 N on 100 g for 0.2 s
            var runs = Ok(s, "experiment.run", "{\"spec\":{\"duration\":0.2,\"repeats\":3,\"firmware\":false,\"metrics\":[{\"name\":\"x\",\"source\":\"Box.x\",\"reduce\":\"final\"}]}}")["runs"]!.AsArray();
            Assert.All(runs, r => Assert.InRange((double)r!["values"]!["x"]!, 0.199, 0.211));

            // a start again, a snapshot and an edit keep them; another world lets them go
            Ok(s, "world.reset");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":50}");
            Assert.InRange(Velocity(s).X, 5 - 1e-6, 5 + 1e-6);
            Edit(s, "{\"op\":\"behavior\",\"behavior\":\"B1\",\"params\":{\"Gain\":null}}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":50}");
            Assert.InRange(Velocity(s).X, 2.5 - 1e-6, 2.5 + 1e-6);
            var kept = ((WorldRunner)s.Runner!).World;
            Ok(s, "world.load", Load);
            using (ScriptTypes.Ask(true)) Assert.Null(ScriptTypes.Of(kept)!.Find("script:Pushes.Push"));
        }

        /// <summary>
        /// The app serves the API in the process it runs its own world in: a session that may not run scripts finds none of the app's, a world
        /// that names one of them is told there is none, and the app's own run of the very same world goes on running them.
        /// </summary>
        [ScriptSandboxFact]
        public void TheAppsScriptsAreNotTheApis()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var built = ScriptCompiler.Build(new[] { ("Push.cs", Script("1")) }, "ApiPushApp", workRoot: WithScripts().ScriptFolder);
            Assert.True(built.Success, built.Summary);
            Assert.Null(PluginHost.Shared.LoadScripts(built.AssemblyPath!).Error);   // the app has the world open
            try
            {
                using var s = Empty();
                Edit(s, Box, "{\"op\":\"air\",\"drag\":false}", ScriptOp(Script("1")), Push);
                using (var app = new WorldRunner(((WorldRunner)s.Runner!).World.Clone(), new RunnerOptions { IsolateScripts = true }))
                {
                    double X() => app.Physics!.PoseOf(app.World.Objects.Single(o => o.Name == "Box").Id)!.Value.Position.X;
                    for (int start = 0; start < 2; start++)
                    {
                        double from = X();
                        for (int i = 0; i < 10; i++) app.Step(0.01);
                        Assert.InRange(X() - from, 0.099, 0.111);   // 2 N on 100 g for 0.1 s: 0.1 m
                        Assert.DoesNotContain(app.DrainEvents(), e => e.Code == EventCodes.ScriptNotAllowed);   // it runs, and is not said not to
                        app.Reset();
                    }
                }

                Assert.DoesNotContain("script:", Ok(s, "behavior.types").ToJsonString());
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                Assert.Equal(0, Velocity(s).Length);
                Assert.Single(Events(s), e => (string?)e["code"] == "script_not_allowed");

                // a world without scripts of its own that names the app's
                var doc = ((WorldRunner)s.Runner!).World.Clone();
                doc.Sdk.Scripts.Clear();
                foreach (var host in new[] { new ApiHostOptions(), WithScripts() })
                {
                    using var t = new ApiSession(host);
                    Ok(t, "world.load", new JsonObject { ["world_json"] = doc.ToJson() }.ToJsonString());
                    Ok(t, "sim.step", "{\"dt\":0.01,\"steps\":10}");
                    Assert.Equal(0, Velocity(t).Length);
                    Assert.Contains(Events(t), e => (string?)e["code"] == "behavior_unknown");
                    var run = Ok(t, "experiment.run", "{\"spec\":{\"duration\":0.1,\"repeats\":2,\"firmware\":false,\"metrics\":[{\"name\":\"x\",\"source\":\"Box.x\",\"reduce\":\"final\"}]}}");
                    Assert.All(run["runs"]!.AsArray(), r => Assert.Equal(0, (double)r!["values"]!["x"]!, 9));   // nor do the runs it makes
                }
            }
            finally
            {
                PluginHost.Shared.Unload(BehaviorRegistry.ScriptId);
            }
        }

        /// <summary>A script that does not compile is told with its line, by script.build and by the run; the world runs without it.</summary>
        [ScriptSandboxFact]
        public void AScriptThatDoesNotCompileIsTold()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            using var s = Empty(WithScripts());
            string bad = Script("1").Replace("ctx.Publish(", "ctx.Publsh(");
            var built = Ok(s, "script.build", new JsonObject { ["sources"] = new JsonArray(new JsonObject { ["name"] = "Bad.cs", ["source"] = bad }) }.ToJsonString());
            Assert.False((bool)built["ok"]!);
            var first = built["diagnostics"]!.AsArray().First(d => (bool)d!["error"]!)!;
            Assert.Equal(("Bad.cs", 14, "CS1061"), ((string)first["file"]!, (int)first["line"]!, (string)first["code"]!));
            Edit(s, Box, ScriptOp(bad), Push);
            Ok(s, "sim.step", "{\"dt\":0.01}");
            var told = Events(s).Single(e => (string?)e["code"] == "script_not_built");
            _out.WriteLine(told.ToJsonString());
            Assert.Contains("CS1061", (string)told["message"]!);
            var good = Ok(s, "script.build", new JsonObject { ["sources"] = new JsonArray(new JsonObject { ["source"] = Script("1") }) }.ToJsonString());
            Assert.True((bool)good["ok"]!, good.ToJsonString());
            Assert.Equal("script:Pushes.Push", (string)good["types"]![0]!["key"]!);
        }
    }
}
