using System;
using System.Collections.Generic;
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
    /// <summary>
    /// [yuk-tetik] Loads that wait for something to happen in the world: a touch, a part in a zone, a pin past a voltage, a break.
    /// Each starts in the step after its event, where the closed form puts it, and gives what a load on the clock gives.
    /// </summary>
    public class LoadEventTests
    {
        private readonly ITestOutputHelper _out;

        public LoadEventTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Room(double gravity = 9.81)
        {
            var w = new WorldDocument { Loads = new List<TimedLoad>() };
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            w.Sdk.Aero.Drag = false;
            return w;
        }

        private static WorldPhysics Build(WorldDocument w)
        {
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        private static WorldObject Box(WorldDocument w, double x, double z, double kg, double size = 0.1)
        {
            var o = w.AddBody("box", size, size, size, new WorldPose { X = x, Z = z }, "ÇELİK");
            o.MassKg = kg;
            return o;
        }

        private static SceneBody BodyOf(WorldPhysics p, WorldObject o) => p.Scene.Bodies.First(b => b.Tag == o);

        private static void Run(WorldPhysics p, double until)
        {
            while (p.Scene.Time < until - 1e-9) p.Advance(p.Step, null);
        }

        [Fact]
        public void ABlowWaitsForAFallingBoxToLand()
        {
            var w = Room();
            var falls = Box(w, 0, 0.5, 2);
            var waits = Box(w, 1, 0, 1);
            w.Loads!.Add(new TimedLoad { Id = "L1", Target = waits.Id, Kind = TimedLoadKind.Impulse, Z = 3, When = new LoadTrigger { Event = LoadEvent.Contact, Of = falls.Id, With = "world" } });
            w.Loads.Add(new TimedLoad { Id = "L2", Target = waits.Id, Kind = TimedLoadKind.Impulse, Z = 3, When = new LoadTrigger { Event = LoadEvent.Contact, Of = falls.Id, With = waits.Id } });
            w.Loads.Add(new TimedLoad { Id = "L3", Target = falls.Id, Kind = TimedLoadKind.Force, X = 5, Start = 0.2, Duration = 0.1, When = new LoadTrigger { Event = LoadEvent.Contact, Of = falls.Id } });
            var p = Build(w);
            double lands = Math.Sqrt(2 * 0.5 / 9.81);
            Run(p, lands - 0.003);
            Assert.Null(p.TimedLoadEventAt("L1"));
            while (p.TimedLoadEventAt("L1") == null && p.Scene.Time < 1) p.Advance(p.Step, null);
            double at = p.TimedLoadEventAt("L1")!.Value;
            _out.WriteLine($"landed at {at:F4} s of {lands:F4}");
            Assert.InRange(at, lands - 0.5 * p.Step, lands + 3 * p.Step);
            Assert.InRange(BodyOf(p, waits).Velocity.Z, 2.97, 3.01);   // given in that very step: J/m less a step's fall
            Assert.Null(p.TimedLoadEventAt("L2"));                      // it never met the other box
            double? start = null;
            while (p.Scene.Time < at + 0.35)
            {
                if (p.TimedLoadNow("L3") != null) start ??= p.Scene.Time;
                p.Advance(p.Step, null);
            }

            Assert.InRange(start!.Value - at, 0.2 - 1e-6, 0.2 + 2 * p.Step);   // its start is counted from the landing
        }

        [Fact]
        public void AForceThresholdLetsALightTouchPass()
        {
            var w = Room();
            var light = Box(w, 0, 0, 1);
            w.Loads!.Add(new TimedLoad { Id = "L1", Target = light.Id, Kind = TimedLoadKind.Impulse, X = 1, When = new LoadTrigger { Event = LoadEvent.Contact, Level = 15 } });
            w.Loads.Add(new TimedLoad { Id = "L2", Target = light.Id, Kind = TimedLoadKind.Force, Z = -20, Duration = 1, Start = 0.5, Rise = 1 });
            var p = Build(w);
            Run(p, 0.6);
            Assert.Null(p.TimedLoadEventAt("L1"));   // its own weight: 9.81 N
            while (p.TimedLoadEventAt("L1") == null && p.Scene.Time < 2) p.Advance(p.Step, null);
            _out.WriteLine($"15 N at {p.TimedLoadEventAt("L1"):F4} s");
            Assert.InRange(p.TimedLoadEventAt("L1")!.Value, 0.5 + (15 - 9.81) / 20 - 0.01, 0.5 + (15 - 9.81) / 20 + 0.01);   // where the push and the weight come to 15 N
        }

        [Fact]
        public void AZonePushesWhatComesIntoItEachTime()
        {
            var w = Room(0);
            var zone = w.AddBody("box", 0.2, 0.2, 0.2, new WorldPose { X = 1, Z = 1 }, "PLA");
            zone.Parameters[WorldPhysics.TriggerKey] = "1";
            var first = Box(w, 0, 1.05, 1, 0.04);
            var second = Box(w, -1, 1.05, 1, 0.04);
            var tells = Box(w, 5, 1, 1, 0.04);
            foreach (var o in new[] { first, second }) w.Loads!.Add(new TimedLoad { Id = "V" + o.Id, Target = o.Id, Kind = TimedLoadKind.Velocity, X = 1 });
            w.Loads!.Add(new TimedLoad { Id = "L1", Target = tells.Id, Kind = TimedLoadKind.Impulse, Y = 0.5, When = new LoadTrigger { Event = LoadEvent.Enter, With = zone.Id, Again = true } });
            w.Loads.Add(new TimedLoad { Id = "L2", Target = tells.Id, Kind = TimedLoadKind.Impulse, Z = 2, When = new LoadTrigger { Event = LoadEvent.Exit, With = zone.Id, Of = second.Id } });
            var p = Build(w);
            Run(p, 1.5);
            double came = p.TimedLoadEventAt("L1")!.Value;
            Assert.InRange(came, 0.9 - 0.04, 0.9 + 0.002);   // its bounding sphere at the zone's side
            Assert.InRange(BodyOf(p, tells).Velocity.Y, 0.499, 0.501);
            Assert.Null(p.TimedLoadEventAt("L2"));
            Run(p, 2.5);
            Assert.InRange(p.TimedLoadEventAt("L1")!.Value, 1.9 - 0.04, 1.9 + 0.002);   // and the second one, a metre behind
            Assert.InRange(BodyOf(p, tells).Velocity.Y, 0.998, 1.002);
            _out.WriteLine($"in at {came:F3} and {p.TimedLoadEventAt("L1"):F3} s, out at {p.TimedLoadEventAt("L2"):F3} s");
            Assert.InRange(p.TimedLoadEventAt("L2")!.Value, 2.1 - 0.002, 2.1 + 0.04);
            Assert.InRange(BodyOf(p, tells).Velocity.Z, 1.998, 2.002);
        }

        [Fact]
        public void ARestingBoxMeetsTheGroundOnceAndAThrownOneEachTimeItLands()
        {
            var w = Room();
            var rests = Box(w, 0, 0, 1);
            var hops = Box(w, 1, 0, 1);
            var tells = Box(w, 5, 0, 1);
            tells.IsStatic = false;
            w.Loads!.Add(new TimedLoad { Id = "L1", Target = hops.Id, Kind = TimedLoadKind.Impulse, Z = 2, When = new LoadTrigger { Event = LoadEvent.Contact, With = "world", Again = true } });
            w.Loads.Add(new TimedLoad { Id = "L2", Target = rests.Id, Kind = TimedLoadKind.Force, X = 1, Duration = 0.01, When = new LoadTrigger { Event = LoadEvent.Contact, With = "world", Again = true } });
            var p = Build(w);
            var landed = new List<double>();
            while (p.Scene.Time < 2)
            {
                p.Advance(p.Step, null);
                if (p.TimedLoadEventAt("L1") is { } at && (landed.Count == 0 || at != landed[landed.Count - 1])) landed.Add(at);
            }

            _out.WriteLine("landed " + string.Join(", ", landed.Select(t => t.ToString("F3"))));
            double flight = 2 * 2 / 9.81;   // thrown up at 2 m/s
            Assert.InRange(landed.Count, 4, 6);
            Assert.InRange(landed[1] - landed[0], flight * 0.99, flight * 1.02 + 0.003);
            Assert.InRange(p.TimedLoadEventAt("L2")!.Value, 0, 0.005);   // it lay there from the start: told once, though it goes on lying there
        }

        [Fact]
        public void WhatBreaksStartsALoadElsewhere()
        {
            var w = Room(0);
            w.Environment.Fracture = true;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", 0.2, 0.01, 0.012, new WorldPose { X = 0.1, Z = 0.994 }, "CAM");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorZ = 1 });
            var tells = Box(w, 5, 1, 2);
            w.Loads!.Add(new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -200, Duration = 2, Rise = 2, At = new[] { 0.1, 0, 0.012 } });
            w.Loads.Add(new TimedLoad { Id = "L2", Target = tells.Id, Kind = TimedLoadKind.Velocity, Y = 1, When = new LoadTrigger { Event = LoadEvent.Break, Of = bar.Id } });
            var p = Build(w);
            while (p.Breaks.Count == 0 && p.Scene.Time < 2) p.Advance(p.Step, null);
            Assert.NotEmpty(p.Breaks);
            p.Advance(p.Step, null);
            Assert.InRange(p.TimedLoadEventAt("L2")!.Value, p.Breaks[0].Time, p.Breaks[0].Time + 2 * p.Step);
            Assert.InRange(BodyOf(p, tells).Velocity.Y, 0.999, 1.001);
        }

        [Fact]
        public void AnEditKeepsWhatHasHappenedAndACopyWaitsForItsOwnParts()
        {
            var w = Room();
            var box = Box(w, 0, 0, 1);
            var other = Box(w, 0.5, 0, 1);
            w.Loads!.Add(new TimedLoad { Id = "L1", Target = box.Id, Kind = TimedLoadKind.Force, X = 1, Duration = 5, When = new LoadTrigger { Event = LoadEvent.Contact, Of = other.Id, With = "world" } });
            var p = Build(w);
            Run(p, 0.5);
            double at = p.TimedLoadEventAt("L1")!.Value;
            w.Loads[0].X = 2;
            p.SetTimedLoads(w.Loads);
            p.Advance(p.Step, null);
            Assert.Equal(at, p.TimedLoadEventAt("L1")!.Value);
            Assert.InRange(p.TimedLoadNow("L1")!.Value.Force.X, 1.999, 2.001);
            var copies = WorldFragment.Take(w, new[] { box.Id, other.Id }).PasteInto(w, new Vec3(0, 1, 0));
            var load = w.Loads.Last();
            Assert.NotEqual("L1", load.Id);
            Assert.Contains(copies, o => o.Id == load.When!.Of);
            Assert.Equal("world", load.When!.With);
            Assert.NotEqual(other.Id, load.When.Of);
        }

        [Fact]
        public void ThroughTheApiAPinsVoltageStartsALoad()
        {
            using var s = new ApiSession();
            JsonNode Call(string method, string json)
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!;
                return r["error"] ?? r["result"]!;
            }

            JsonNode Ok(string method, string json)
            {
                var r = Call(method, json);
                Assert.True((r as JsonObject)?["code"] == null || (r as JsonObject)?["message"] == null, method + ": " + r.ToJsonString());
                return r;
            }

            Ok("world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[100,100,100],\"position\":[0.5,0,0],\"name\":\"Kutu\",\"mass_g\":1000}," +
                "{\"op\":\"add_part\",\"part\":\"signal-generator\",\"position\":[-0.2,0,0],\"name\":\"Gen\",\"fixed\":true,\"params\":{\"shape\":\"sine\",\"frequency\":1,\"amplitude\":5}}," +
                "{\"op\":\"add_part\",\"part\":\"resistor\",\"position\":[-0.4,0,0],\"name\":\"R\",\"fixed\":true,\"params\":{\"resistance\":\"1k\"}}," +
                "{\"op\":\"connect\",\"a\":\"Gen:+\",\"b\":\"R:A\"},{\"op\":\"connect\",\"a\":\"R:B\",\"b\":\"Gen:-\"}]}");
            var up = Ok("load.add", "{\"target\":\"Kutu\",\"kind\":\"impulse\",\"vector\":[0,0,2],\"when\":{\"event\":\"above\",\"node\":\"Gen:+\",\"level\":2.5}}");
            var down = Ok("load.add", "{\"target\":\"Kutu\",\"kind\":\"impulse\",\"vector\":[0,1,0],\"start\":0.1,\"when\":{\"event\":\"below\",\"node\":\"Gen:+\",\"level\":-2.5}}");
            Assert.Equal(0, (double)up["start"]!);
            Assert.Null(up["when"]!["happened"]);
            double above = 0, below = 0, peak = 0;
            for (int i = 1; i <= 700; i++)
            {
                Ok("sim.step", "{\"dt\":0.001,\"steps\":1}");
                double v = (double)Ok("circuit.voltage", "{\"node\":\"Gen:+\"}");
                peak = Math.Max(peak, v);
                if (v > 2.5 && above == 0) above = i * 1e-3;
                if (v < -2.5 && below == 0) below = i * 1e-3;
            }

            double At(JsonNode load) => (double)Ok("load.list", "{}").AsArray().First(l => (string)l!["id"]! == (string)load["id"]!)!["when"]!["happened"]!;
            _out.WriteLine($"above 2.5 V at {At(up):F4} s of {above:F4}, below −2.5 V at {At(down):F4} s of {below:F4}; peak {peak:F3} V");
            Assert.InRange(At(up), above - 0.001 - 1e-9, above + 1e-9);   // at the start of the very step that ends with the pin past it
            Assert.InRange(At(down), below - 0.001 - 1e-9, below + 1e-9);
            Assert.InRange(above, Math.Asin(2.5 / peak) / (2 * Math.PI) - 1e-9, Math.Asin(2.5 / peak) / (2 * Math.PI) + 0.0015);
            Assert.Contains("event", Call("load.add", "{\"target\":\"Kutu\",\"kind\":\"impulse\",\"vector\":[0,1,0],\"when\":{\"event\":\"never\"}}").ToJsonString());
            Assert.Contains("zone", Call("load.add", "{\"target\":\"Kutu\",\"kind\":\"impulse\",\"vector\":[0,1,0],\"when\":{\"event\":\"enter\",\"zone\":\"Kutu\"}}").ToJsonString());
            Assert.Contains("not found", Call("load.add", "{\"target\":\"Kutu\",\"kind\":\"impulse\",\"vector\":[0,1,0],\"when\":{\"event\":\"above\",\"node\":\"YOK\"}}").ToJsonString());
            var cleared = Ok("load.set", "{\"id\":\"" + (string)up["id"]! + "\",\"when\":null}");
            Assert.Null(cleared["when"]);
        }
    }
}
