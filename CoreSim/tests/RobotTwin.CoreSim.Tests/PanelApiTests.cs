using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[panel-api] The operator panel without a window: built with world.edit, read with panel.get, its alarms kept by the run itself.</summary>
    public class PanelApiTests
    {
        // a scan every 10 ms: Blip is true in one scan of every hundred, Level is what the operator writes
        private const string Program =
            "VAR\n N : INT;\n Blip : BOOL;\n Level : REAL := 20.0;\n Run : BOOL;\n Name : STRING := 'idle';\nEND_VAR\n" +
            "N := N + 1;\nIF N >= 100 THEN N := 0; END_IF\nBlip := N = 50;\n";

        private static JsonNode Call(ApiSession s, string method, string p) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(p) }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + " " + p + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Edit(ApiSession s, params string[] ops) => Ok(s, "world.edit", "{\"ops\":[" + string.Join(",", ops) + "]}");

        private static string NotEdited(ApiSession s, string op)
        {
            var r = Call(s, "world.edit", "{\"ops\":[" + op + "]}");
            Assert.True(r["error"] != null, op + " was not refused");
            return (string)r["error"]!["message"]!;
        }

        private static ApiSession Cell()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            var plc = new JsonObject { ["op"] = "add_part", ["part"] = "plc-st-8di8do", ["name"] = "Line", ["params"] = new JsonObject { ["program"] = Program, ["cycle"] = "10" } };
            Edit(s, plc.ToJsonString());
            Assert.True((bool)Ok(s, "plc.get", "{\"id\":\"Line\"}")["running"]!);
            return s;
        }

        [Fact]
        public void AnAlarmThatLastsOneScanIsOnRecordHoweverSeldomAnybodyLooks()
        {
            using var s = Cell();
            Edit(s, "{\"op\":\"alarm\",\"variable\":\"Blip\",\"level\":\"message\",\"condition\":\"=\",\"threshold\":1,\"text\":\"Blip\"}",
                "{\"op\":\"alarm\",\"variable\":\"Level\",\"level\":\"HH\",\"threshold\":95,\"text\":\"Tank full\"}",
                "{\"op\":\"alarm\",\"variable\":\"Level\",\"level\":\"L\",\"threshold\":10}");
            Ok(s, "sim.step", "{\"duration\":5}");   // one call: nobody looks in between
            var now = Ok(s, "alarm.list", "{\"history\":3}");
            var blip = now["alarms"]![0]!;
            Assert.Equal((5, false, false, "message"), ((int)blip["count"]!, (bool)blip["active"]!, (bool)blip["acknowledged"]!, (string)blip["level"]!));
            Assert.InRange((double)blip["cleared_s"]! - (double)blip["raised_s"]!, 0.0099, 0.0101);
            Assert.Equal((0, 1), ((int)now["active"]!, (int)now["unacknowledged"]!));
            var latest = now["history"]!.AsArray();
            Assert.Equal(3, latest.Count);
            Assert.InRange((double)latest[0]!["raised_s"]! - (double)latest[1]!["raised_s"]!, 0.9999, 1.0001);
            Assert.Equal("<=", (string)now["alarms"]![2]!["condition"]!);   // a low alarm comes from above
            Assert.Equal(0, (int)now["alarms"]![2]!["count"]!);

            // it holds: seen, it stays on the list until it goes
            Ok(s, "plc.set", "{\"id\":\"Line\",\"name\":\"Level\",\"value\":97}");
            Ok(s, "sim.step", "{\"duration\":0.05}");
            Assert.True((bool)Ok(s, "alarm.list")["alarms"]![1]!["active"]!);
            var seen = Ok(s, "alarm.acknowledge", "{\"alarm\":\"Tank full\"}");
            Assert.True((bool)seen["alarms"]![1]!["acknowledged"]!);
            Assert.False((bool)seen["alarms"]![0]!["acknowledged"]!);
            Assert.Equal((1, 1), ((int)seen["active"]!, (int)seen["unacknowledged"]!));
            Assert.Equal(0, (int)Ok(s, "alarm.acknowledge")["unacknowledged"]!);
            Ok(s, "plc.set", "{\"id\":\"Line\",\"name\":\"Level\",\"value\":50}");
            Ok(s, "sim.step", "{\"duration\":0.05}");
            Assert.Equal(0, (int)Ok(s, "alarm.list")["active"]!);
        }

        [Fact]
        public void APanelBuiltThroughTheApiIsSavedReadAndChanged()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-panel-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using var s = Cell();
                var made = Edit(s, "{\"op\":\"panel\",\"width\":1024,\"height\":600}", "{\"op\":\"screen\",\"screen\":\"Service\"}",
                    "{\"op\":\"widget\",\"kind\":\"gauge\",\"label\":\"Level\",\"variable\":\"Level\",\"max\":120,\"unit\":\"cm\"}",
                    "{\"op\":\"widget\",\"kind\":\"motor\",\"label\":\"Pump\",\"roles\":{\"running\":\"Run\",\"fault\":\"Blip\"},\"screen\":\"Service\",\"x\":40,\"y\":60}",
                    "{\"op\":\"widget\",\"kind\":\"number\",\"label\":\"State\",\"variable\":\"Name\"}",
                    "{\"op\":\"widget\",\"kind\":\"screen\",\"label\":\"To service\",\"target\":\"Service\"}",
                    "{\"op\":\"widget\",\"kind\":\"trend\",\"variable\":\"Level\",\"roles\":{\"2\":\"N\"},\"seconds\":60}");
                Assert.Null(made["warnings"]);
                Assert.Equal(new[] { "0", "1", "2", "3", "4" }, made["ids"]!.AsArray().Skip(2).Select(i => i!.ToJsonString()));

                var panel = Ok(s, "panel.get");
                Assert.Equal((1024.0, 2), ((double)panel["width"]!, panel["screens"]!.AsArray().Count));
                var w = panel["widgets"]!.AsArray();
                Assert.Equal(new[] { "gauge", "motor", "number", "screen", "trend" }, w.Select(e => (string)e!["kind"]!));
                Assert.Equal((20.0, "cm", 120.0), ((double)w[0]!["value"]!, (string)w[0]!["unit"]!, (double)w[0]!["max"]!));
                Assert.Equal((40.0, 60.0, "Service"), ((double)w[1]!["x"]!, (double)w[1]!["y"]!, (string)w[1]!["screen"]!));
                Assert.Equal((0.0, "Run"), ((double)w[1]!["roles"]!["running"]!["value"]!, (string)w[1]!["roles"]!["running"]!["variable"]!));
                Assert.Equal("idle", (string)w[2]!["value"]!);
                Assert.Equal("Service", (string)w[3]!["target"]!);
                Assert.Equal(60.0, (double)w[4]!["seconds"]!);
                Assert.All(w, e => Assert.True((double)e!["width"]! > 0 && (double)e["height"]! > 0));
                Assert.Empty(panel["problems"]!.AsArray());

                // the file holds what the designer would have put there: the same panel again, and in the app's own words
                string file = Path.Combine(dir, "cell.rwworld");
                Ok(s, "world.save", new JsonObject { ["path"] = file }.ToJsonString());
                using (var again = new ApiSession())
                {
                    Ok(again, "world.load", new JsonObject { ["path"] = file }.ToJsonString());
                    Assert.Equal(panel.ToJsonString(), Ok(again, "panel.get").ToJsonString());
                }

                // a screen renamed takes its elements and the buttons that show it along; taken out, its elements go with it
                Edit(s, "{\"op\":\"screen\",\"screen\":\"Service\",\"rename\":\"Workshop\"}", "{\"op\":\"widget\",\"widget\":\"level\",\"max\":200}");
                w = Ok(s, "panel.get")["widgets"]!.AsArray();
                Assert.Equal(("Workshop", "Workshop", 200.0), ((string)w[1]!["screen"]!, (string)w[3]!["target"]!, (double)w[0]!["max"]!));
                Edit(s, "{\"op\":\"screen\",\"screen\":\"Workshop\",\"remove\":true}", "{\"op\":\"widget\",\"widget\":0,\"remove\":true}");
                Assert.Equal(new[] { "number", "screen", "trend" }, Ok(s, "panel.get")["widgets"]!.AsArray().Select(e => (string)e!["kind"]!));
                Ok(s, "world.undo");
                Assert.Equal(5, Ok(s, "panel.get")["widgets"]!.AsArray().Count);
                Edit(s, "{\"op\":\"panel\",\"remove\":true}");
                Assert.Empty(Ok(s, "panel.get")["widgets"]!.AsArray());
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void WhatThePanelCannotReadIsSaidAndWhatMakesNoSenseIsRefused()
        {
            using var s = Cell();
            // the program may be written later: a variable it does not have is kept, and said with the nearest there is
            var made = Edit(s, "{\"op\":\"widget\",\"kind\":\"lamp\",\"variable\":\"Levl\"}", "{\"op\":\"alarm\",\"variable\":\"Blipp\",\"text\":\"B\"}");
            var said = made["warnings"]!.AsArray().Select(x => (string)x!).ToList();
            Assert.Contains(said, x => x.Contains("lamp") && x.Contains("'Levl'") && x.Contains("Level", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(said, x => x.Contains("alarm") && x.Contains("'Blipp'"));
            Assert.Equal(2, Ok(s, "panel.get")["problems"]!.AsArray().Count);
            Assert.DoesNotContain(said, x => x.Any(c => "çğıöşüÇĞİÖŞÜ".Contains(c)));

            Assert.Contains("lamp", NotEdited(s, "{\"op\":\"widget\",\"kind\":\"lampp\",\"variable\":\"Level\"}"));
            Assert.Contains("variable", NotEdited(s, "{\"op\":\"widget\",\"kind\":\"bar\"}"));
            Assert.Contains("max", NotEdited(s, "{\"op\":\"widget\",\"kind\":\"bar\",\"variable\":\"Level\",\"min\":5,\"max\":5}"));
            Assert.Contains("nowhere", NotEdited(s, "{\"op\":\"widget\",\"kind\":\"bar\",\"variable\":\"Level\",\"screen\":\"nowhere\"}"));
            Assert.Contains("HH", NotEdited(s, "{\"op\":\"alarm\",\"variable\":\"Level\",\"level\":\"HHH\"}"));
            Assert.Contains("widget", NotEdited(s, "{\"op\":\"widget\",\"widget\":7,\"label\":\"x\"}"));
            Assert.Contains("at least one", NotEdited(s, "{\"op\":\"screen\",\"screen\":\"Ana ekran\",\"remove\":true}"));

            // two of one label: the number is asked for
            Edit(s, "{\"op\":\"widget\",\"kind\":\"bar\",\"label\":\"Tank\",\"variable\":\"Level\"}", "{\"op\":\"widget\",\"kind\":\"number\",\"label\":\"Tank\",\"variable\":\"Level\"}");
            Assert.Contains("1, 2", NotEdited(s, "{\"op\":\"widget\",\"widget\":\"Tank\",\"unit\":\"cm\"}"));
            Edit(s, "{\"op\":\"widget\",\"widget\":2,\"unit\":\"cm\"}");
            Assert.Equal("cm", (string)Ok(s, "panel.get")["widgets"]![2]!["unit"]!);
        }

        [Fact]
        public void ACheckpointHoldsTheAlarmsAsTheyWere()
        {
            using var s = Cell();
            Edit(s, "{\"op\":\"alarm\",\"variable\":\"Blip\",\"condition\":\"=\",\"threshold\":1,\"text\":\"Blip\"}", "{\"op\":\"alarm\",\"variable\":\"Level\",\"threshold\":15,\"text\":\"Level\"}");
            Ok(s, "sim.step", "{\"duration\":2}");
            Ok(s, "alarm.acknowledge", "{\"alarm\":0}");
            string id = (string)Ok(s, "sim.checkpoint")["id"]!, then = Ok(s, "alarm.list", "{\"history\":50}").ToJsonString();
            Ok(s, "alarm.acknowledge");
            Ok(s, "plc.set", "{\"id\":\"Line\",\"name\":\"Level\",\"value\":0}");
            Ok(s, "sim.step", "{\"duration\":2}");
            string on = Ok(s, "alarm.list", "{\"history\":50}").ToJsonString();
            Assert.NotEqual(then, on);
            for (int again = 0; again < 2; again++)
            {
                Ok(s, "sim.checkpoint_restore", "{\"id\":\"" + id + "\"}");
                Assert.Equal(then, Ok(s, "alarm.list", "{\"history\":50}").ToJsonString());
                Ok(s, "alarm.acknowledge");
                Ok(s, "plc.set", "{\"id\":\"Line\",\"name\":\"Level\",\"value\":0}");
                Ok(s, "sim.step", "{\"duration\":2}");
                Assert.Equal(on, Ok(s, "alarm.list", "{\"history\":50}").ToJsonString());
            }
        }

        private static (WorldDocument World, HmiAlarm Blip, HmiAlarm Level) Line()
        {
            var w = WorldCatalog.Build("empty", RobotTwin.CoreSim.Design.PartLibrary.Default)!;
            var plc = w.AddComponent(RobotTwin.CoreSim.Design.PartLibrary.Default, "plc-st-8di8do", new WorldPose { Z = 0.02 });
            (plc.Name, plc.Parameters["program"], plc.Parameters["cycle"]) = ("Line", Program, "10");
            var blip = new HmiAlarm { Variable = "Blip", Condition = "=", Level = HmiAlarm.Message, Text = "Blip" };
            var level = new HmiAlarm { Variable = "Level", Threshold = 15, Text = "Tank" };
            w.HmiAlarms = new List<HmiAlarm> { blip, level };
            return (w, blip, level);
        }

        private static List<PanelAlarm> Told(WorldDocument w) => (w.HmiAlarms ?? new List<HmiAlarm>()).Select(a => a.Told()).ToList();

        /// <summary>
        /// [panel-pencere] A window reads, acknowledges and changes the alarms while the run steps on another thread. (The run went through
        /// the world's own list: an alarm added in the designer meanwhile ended the step in an error.)
        /// </summary>
        [Fact]
        public void AWindowChangesTheAlarmsWhileTheRunGoesOn()
        {
            var (w, _, _) = Line();
            using var run = new WorldRunner(w, new RunnerOptions());
            IEngine engine = new RunnerEngine(run);
            Exception? wrong = null;
            bool done = false;
            long looks = 0, most = 0;
            var window = new System.Threading.Thread(() =>
            {
                try
                {
                    for (int i = 0; !System.Threading.Volatile.Read(ref done); i++)
                    {
                        var extra = new HmiAlarm { Variable = "Level", Threshold = i % 40, Text = "extra " + i };
                        w.HmiAlarms!.Add(extra);
                        engine.Plcs.WatchAlarms(Told(w));
                        var now = engine.Plcs.Alarms;
                        most = Math.Max(most, now.Shown.Count);
                        if (now.Shown.FirstOrDefault(e => e.Text.StartsWith("extra", StringComparison.Ordinal)) is { } seen) engine.Plcs.AcknowledgeAlarms(seen.Number);
                        w.HmiAlarms!.Remove(extra);
                        looks++;
                    }
                }
                catch (Exception ex)
                {
                    wrong = ex;
                }
            });
            window.Start();
            for (int k = 0; k < 5000; k++) run.Step(0.001);
            System.Threading.Volatile.Write(ref done, true);
            window.Join();
            Assert.Null(wrong);
            engine.Plcs.WatchAlarms(Told(w));
            var end = engine.Plcs.Alarms;
            Assert.True(looks > 100 && most >= 2, $"{looks} looks, at most {most} rows");
            Assert.Equal(5, run.Physics!.PanelAlarms.CountOf(run.Physics.PanelAlarmsWatched[0]));   // each of the scans it lasted, none lost and none twice
            Assert.Equal(new[] { "Tank" }, end.Shown.Where(e => e.Active).Select(e => e.Text));
            Assert.DoesNotContain(end.Shown, e => e.Text.StartsWith("extra", StringComparison.Ordinal));
        }

        [Fact]
        public void WhatCameOfAnAlarmStaysWithItWhenThePanelIsChanged()
        {
            var (w, blip, level) = Line();
            using var run = new WorldRunner(w, new RunnerOptions());
            IEngine engine = new RunnerEngine(run);
            void Steps(double seconds) { for (int k = 0; k < (int)Math.Round(seconds * 1000); k++) run.Step(0.001); }
            PanelAlarmReading Row(string text) => engine.Plcs.Alarms.Shown.Single(e => e.Text == text);
            Steps(0.8);
            var first = engine.Plcs.Alarms;
            Assert.Equal((1, 2), (first.Active, first.Unacknowledged));
            Assert.InRange(Row("Blip").Cleared - Row("Blip").Raised, 0.0099, 0.0101);

            // an undo puts another copy of the same alarms in their place, here in another order
            w.HmiAlarms = new List<HmiAlarm> { HmiAlarm.From(level.Told()), HmiAlarm.From(blip.Told()) };
            engine.Plcs.WatchAlarms(Told(w));
            Assert.Equal(first.Shown, engine.Plcs.Alarms.Shown);
            engine.Plcs.AcknowledgeAlarms(Row("Blip").Number);
            Assert.Equal(new[] { "Tank" }, engine.Plcs.Alarms.Shown.Select(e => e.Text));

            // changed where it stands: the same alarm, gone as soon as its condition does not hold
            double raised = Row("Tank").Raised;
            (w.HmiAlarms[0].Threshold, w.HmiAlarms[0].Text) = (50, "Tank high");
            engine.Plcs.WatchAlarms(Told(w));
            Steps(0.1);
            Assert.Equal((raised, false), (Row("Tank high").Raised, Row("Tank high").Active));

            // taken out: off the list, whether it was seen or not
            w.HmiAlarms.RemoveAt(0);
            engine.Plcs.WatchAlarms(Told(w));
            Assert.Empty(engine.Plcs.Alarms.Shown);
            Steps(1);
            Assert.Equal(2, run.Physics!.PanelAlarms.CountOf(run.Physics.PanelAlarmsWatched[0]));
            engine.Plcs.AcknowledgeAlarms(null);
            Assert.Equal((0, 0), (engine.Plcs.Alarms.Active, engine.Plcs.Alarms.Unacknowledged));
        }

        [Fact]
        public void AnAlarmThatComesAndGoesAllTheTimeDoesNotTakeOneThatHoldsOffTheList()
        {
            var holds = new HmiAlarm { Variable = "Pressure", Level = HmiAlarm.HighHigh };
            var flickers = new HmiAlarm { Variable = "Door", Level = HmiAlarm.Message };
            var monitor = new HmiAlarmMonitor();
            monitor.Update(holds, 5, 0);
            for (int i = 1; i <= 2 * HmiAlarmMonitor.MostKept; i++)
            {
                monitor.Update(flickers, 1, i);
                monitor.Update(flickers, 0, i + 0.5);
            }

            Assert.Equal(HmiAlarmMonitor.MostKept, monitor.History.Count);
            Assert.Same(holds, monitor.Shown.First().Alarm);
            Assert.Equal((1, 1, 2 * HmiAlarmMonitor.MostKept), (monitor.ActiveCount, monitor.CountOf(holds), monitor.CountOf(flickers)));

            // the ones the operator has seen go first
            monitor.AcknowledgeAll(20001);
            monitor.Update(flickers, 1, 20002);
            Assert.False(monitor.History.Last().Acked);
            Assert.Contains(monitor.History, e => e.Alarm == holds && e.Active);
            monitor.Reset();
            Assert.Equal(0, monitor.CountOf(flickers));
        }
    }
}
