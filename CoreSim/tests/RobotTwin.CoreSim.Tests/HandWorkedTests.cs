using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [elle-isletme] Buttons, knobs and sensors worked by hand in a running circuit, vehicle and world through the API. Only a world's
    /// loose switches could be: a sketch with a start button could not be tried on its circuit.
    /// </summary>
    public class HandWorkedTests
    {
        private readonly ITestOutputHelper _out;

        public HandWorkedTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string args = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args.Replace('\'', '"') + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Call(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Refused(ApiSession s, string method, string args) => (string)Call(s, method, args)["error"]!["message"]!;

        private static double Volts(ApiSession s, string node) => (double)Ok(s, "circuit.voltage", "{'node':'" + node + "'}");

        /// <summary>A 5 V supply, a button into 1 kΩ, a potentiometer, a thermometer, a photoresistor's divider and an emergency stop's two channels.</summary>
        private static ApiSession Bench()
        {
            var s = new ApiSession();
            Ok(s, "circuit.new");
            var ops = new List<string>();
            void Part(string id, string name, string more = "") => ops.Add("{'op':'add_part','part':'" + id + "','ref':'" + name + "'" + more + "}");
            void Wire(string a, string b, string net = "") => ops.Add("{'op':'connect','a':'" + a + "','b':'" + b + "'" + (net.Length > 0 ? ",'net':'" + net + "'" : "") + "}");
            Part("dc-source", "V1", ",'params':{'voltage':5}");
            foreach (var (id, name) in new[] { ("button", "S1"), ("potentiometer", "P1"), ("lm35", "T1"), ("tmp36", "T2"), ("ldr", "L1"), ("ntc", "N1"), ("estop-40", "E1"), ("relay", "K1"), ("hc-sr04", "U1") }) Part(id, name);
            foreach (string r in new[] { "R1", "R2", "R3", "R4" }) Part("resistor", r, ",'params':{'resistance':10000}");
            Wire("S1.A", "V1.+", "VCC");
            Wire("S1.B", "R1.A", "OUT");
            Wire("R1.B", "V1.-", "GND");
            Wire("P1.A", "V1.-");
            Wire("P1.B", "V1.+");
            foreach (string t in new[] { "T1", "T2" })
            {
                Wire(t + ".VCC", "V1.+");
                Wire(t + ".GND", "V1.-");
            }

            Wire("L1.A", "V1.+");
            Wire("L1.B", "R2.A", "DARK");
            Wire("R2.B", "V1.-");
            Wire("E1.11", "V1.+");
            Wire("E1.12", "R3.A", "CH1");
            Wire("R3.B", "V1.-");
            Wire("E1.21", "V1.+");
            Wire("E1.22", "R4.A", "CH2");
            Wire("R4.B", "V1.-");
            Ok(s, "circuit.edit", "{'ops':[" + string.Join(",", ops) + "]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            return s;
        }

        private static void Step(ApiSession s, double seconds = 0.02) => Ok(s, "sim.step", FormattableString.Invariant($"{{'dt':0.01,'steps':{(int)Math.Round(seconds / 0.01)}}}"));

        /// <summary>What a hand gives a part is what the circuit gets: the button feeds its node, the knob divides, the thermometer gives 10 mV/°C.</summary>
        [Fact]
        public void WhatAHandGivesTheCircuitGets()
        {
            using var s = Bench();
            Step(s);
            Assert.InRange(Volts(s, "OUT"), -0.001, 0.001);
            var row = Ok(s, "control.set", "{'id':'S1','value':true}");
            Assert.True((bool)row["value"]!);
            Ok(s, "control.set", "{'id':'P1','value':0.25}");
            Ok(s, "control.set", "{'id':'T1','value':60}");
            Ok(s, "control.set", "{'id':'T2','value':-10}");
            Step(s);
            Assert.InRange(Volts(s, "OUT"), 4.99, 5.01);
            Assert.InRange(Volts(s, "P1.W"), 1.24, 1.26);
            Assert.InRange(Volts(s, "T1.OUT"), 0.599, 0.601);
            Assert.InRange(Volts(s, "T2.OUT"), 0.399, 0.401);

            double before = Volts(s, "DARK");
            Ok(s, "control.set", "{'id':'L1','value':1000}");
            Step(s);
            double lit = Volts(s, "DARK");
            _out.WriteLine($"photoresistor's divider: {before:F3} V at 100 lx, {lit:F3} V at 1000 lx");
            Assert.True(lit > before + 0.5, "more light, less resistance");

            Ok(s, "control.set", "{'id':'S1','value':false}");
            Step(s);
            Assert.InRange(Volts(s, "OUT"), -0.001, 0.001);
        }

        /// <summary>A pressed emergency stop opens both of its channels, by its cap or by its contact; turned back it closes both.</summary>
        [Fact]
        public void AnEmergencyStopOpensBothChannels()
        {
            using var s = Bench();
            void Both(double volts)
            {
                Step(s);
                Assert.InRange(Volts(s, "CH1"), volts - 0.01, volts + 0.01);
                Assert.InRange(Volts(s, "CH2"), volts - 0.01, volts + 0.01);
            }

            Both(5);
            Assert.True((bool)Ok(s, "control.set", "{'id':'E1','value':true}")["value"]!);
            Assert.False((bool)Ok(s, "switch.get", "{'id':'E1'}")["closed"]!);
            Both(0);
            Assert.True((bool)Ok(s, "switch.set", "{'id':'E1','closed':true}")["closed"]!);
            Assert.False((bool)Row(s, "E1")["value"]!);
            Both(5);
        }

        private static JsonNode Row(ApiSession s, string id) => Ok(s, "control.list").AsArray().Single(r => (string)r!["id"]! == id)!;

        /// <summary>A wrong value, a part no hand works and a part that is not there are told by what they are; nothing changes.</summary>
        [Fact]
        public void WhatCannotBeWorkedIsTold()
        {
            using var s = Bench();
            string before = Ok(s, "control.list").ToJsonString();
            Assert.Contains("true (pressed) or false (let go)", Refused(s, "control.set", "{'id':'S1','value':1}"));
            Assert.Contains("0 … 1", Refused(s, "control.set", "{'id':'P1','value':1.5}"));
            Assert.Contains("0 … 150 °C", Refused(s, "control.set", "{'id':'T1','value':true}"));
            Assert.Contains("nothing of a relay is", Refused(s, "control.set", "{'id':'K1','value':true}"));
            Assert.Contains("nothing of a relay is", Refused(s, "switch.set", "{'id':'K1','closed':true}"));
            Assert.Contains("no contacts", Refused(s, "switch.set", "{'id':'P1','closed':true}"));
            Assert.Contains("no contacts", Refused(s, "switch.get", "{'id':'R1'}"));
            Assert.Contains("did you mean 'S1'", Refused(s, "control.set", "{'id':'S2','value':true}"));
            Assert.Equal(before, Ok(s, "control.list").ToJsonString());
        }

        /// <summary>An action of a step works a part before it; a step refused for another action works none.</summary>
        [Fact]
        public void AStepsActionWorksAPart()
        {
            using var s = Bench();
            Ok(s, "sim.step", "{'dt':0.01,'steps':2,'actions':[{'method':'control.set','params':{'id':'S1','value':true}}]}");
            Assert.InRange(Volts(s, "OUT"), 4.99, 5.01);
            Refused(s, "sim.step", "{'dt':0.01,'steps':2,'actions':[{'method':'control.set','params':{'id':'S1','value':false}},{'method':'control.set','params':{'id':'P1','value':7}}]}");
            Assert.True((bool)Row(s, "S1")["value"]!);
        }

        /// <summary>
        /// A ready vehicle: a button wired beside it is worked; what its own place on the vehicle gives (a distance sensor's
        /// distance, a wheel motor's load) is not.
        /// </summary>
        [Fact]
        public void AVehiclesButtonIsPressed()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'line-follower','world':false,'firmware':false}");
            var parts = Ok(s, "circuit.open")["parts"]!.AsArray();
            string motor = (string)parts.First(p => (string)p!["part"]! == "dc-motor")!["ref"]!;
            string line = (string)parts.First(p => ((string)p!["part"]!).Contains("line", StringComparison.Ordinal))!["ref"]!;
            string battery = (string)parts.First(p => (string)p!["part"]! == "battery")!["ref"]!;
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'button','ref':'S9'},{'op':'add_part','part':'hc-sr04','ref':'U9'},{'op':'add_part','part':'resistor','ref':'R9','params':{'resistance':1000}},"
                + "{'op':'connect','a':'S9.A','b':'" + battery + ".+'},{'op':'connect','a':'S9.B','b':'R9.A','net':'PRESSED'},{'op':'connect','a':'R9.B','b':'" + battery + ".-'}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            var ids = Ok(s, "control.list").AsArray().Select(r => (string)r!["id"]!).ToList();
            _out.WriteLine(string.Join(" ", ids));
            Assert.Contains("S9", ids);
            Assert.DoesNotContain(motor, ids);
            Assert.DoesNotContain("U9", ids);
            Assert.Contains("its load is given by what it turns on the vehicle", Refused(s, "control.set", "{'id':'" + motor + "','value':0.1}"));
            Assert.Contains("its distance is given by what stands before it on the vehicle", Refused(s, "control.set", "{'id':'U9','value':0.1}"));
            Assert.Contains("nothing of a line", Refused(s, "control.set", "{'id':'" + line + "','value':0.1}"));
            Ok(s, "control.set", "{'id':'S9','value':true}");
            Step(s);
            Assert.True(Volts(s, "PRESSED") > 3);
        }

        /// <summary>
        /// A world: its loose parts by their objects' names, a knob as well; what is around a part there works the rest. A limit
        /// switch and a safety relay said they were turned and were back a step later.
        /// </summary>
        [Fact]
        public void AWorldsPartsAreWorkedByTheirNames()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','firmware':false}");
            string[] parts = { "estop-40", "potentiometer", "ldr", "limit-switch-roller", "relay", "bat-9v", "button", "safety-relay" };
            Ok(s, "world.edit", "{'ops':[" + string.Join(",", parts.Select((p, i) => FormattableString.Invariant($"{{'op':'add_part','part':'{p}','name':'P{i}','position':[{0.2 * i},0,0]}}"))) + "]}");
            var rows = Ok(s, "control.list").AsArray();
            Assert.Equal(new[] { "P0", "P1", "P6" }, rows.Select(r => (string)r!["name"]!).ToArray());
            var objects = Ok(s, "object.list").AsArray().ToDictionary(o => (string)o!["name"]!, o => (string)o!["id"]!);
            Assert.All(rows, r => Assert.Equal(objects[(string)r!["name"]!], (string)r["id"]!));
            Ok(s, "control.set", "{'id':'P1','value':0.2}");
            Ok(s, "control.set", "{'id':'" + objects["P0"] + "','value':true}");
            Step(s, 0.1);
            Assert.Equal(0.2, (double)Row(s, objects["P1"])["value"]!, 9);
            Assert.False((bool)Ok(s, "switch.get", "{'id':'P0'}")["closed"]!);
            Assert.Contains("its light is given by what is around it in the world", Refused(s, "control.set", "{'id':'P2','value':5}"));
            Assert.Contains("it is worked by what is around it in the world", Refused(s, "control.set", "{'id':'P3','value':true}"));
            Assert.Contains("nothing of a relay is", Refused(s, "switch.set", "{'id':'P4','closed':true}"));
            Assert.Contains("nothing of a battery is", Refused(s, "switch.set", "{'id':'P5','closed':false}"));
            Assert.Contains("nothing of a safety-relay is", Refused(s, "switch.set", "{'id':'P7','closed':true}"));
            Assert.False((bool)Ok(s, "switch.get", "{'id':'P3'}")["closed"]!);   // a limit switch's NO contact is still read
        }

        /// <summary>A button on a board in a world is pressed there, and a replay of the session's inputs presses it at the same instant.</summary>
        [Fact]
        public void AButtonOnABoardInAWorldIsPressed()
        {
            var sch = new Schematic();
            var source = sch.AddPart(PartLibrary.Default, "dc-source", new GridPoint(0, 0));
            var button = sch.AddPart(PartLibrary.Default, "button", new GridPoint(20, 0));
            var r = sch.AddPart(PartLibrary.Default, "resistor", new GridPoint(40, 0));
            VehicleTemplates.Tie(sch, PartLibrary.Default, source, "+", "VCC");
            VehicleTemplates.Tie(sch, PartLibrary.Default, source, "-", "GND");
            VehicleTemplates.Tie(sch, PartLibrary.Default, button, "A", "VCC");
            VehicleTemplates.Tie(sch, PartLibrary.Default, button, "B", "OUT");
            VehicleTemplates.Tie(sch, PartLibrary.Default, r, "A", "OUT");
            VehicleTemplates.Tie(sch, PartLibrary.Default, r, "B", "GND");
            var world = new Sandbox.WorldDocument();
            world.Designs.Add(new Sandbox.WorldDesign { Id = "d1", Name = "Panel", Package = new Formats.ProjectPackage { Schematic = sch } });
            world.Objects.Add(new Sandbox.WorldObject { Id = "O1", Name = "Panel", Kind = Sandbox.WorldObjectKind.Board, DesignId = "d1", Pose = new Sandbox.WorldPose { Z = 0.01 } });

            using var run = new WorldRunner(world.Clone(), new RunnerOptions { Firmware = false });
            var hand = Assert.Single(run.Hands());
            Assert.Equal("O1/" + button.RefDes, hand.Id);
            Assert.Equal(hand.Id, run.ShortRef(hand.Id));
            var contact = (Switch)hand.Hand.Device;
            var journal = new InputJournal();
            journal.Note(0.005, InputEvent.Control, "Panel/" + button.RefDes, 1);
            journal.Note(0.012, InputEvent.Control, hand.Id, 0);
            journal.Note(0.013, InputEvent.Control, "O1/" + r.RefDes, 1);
            var replay = new InputReplay(journal);
            replay.Step(run, 0.004);
            Assert.False(contact.Closed);
            replay.Step(run, 0.004);
            Assert.True(contact.Closed);
            Assert.True(run.Simulator!.NodeVoltage(contact.B) > 4);
            replay.Step(run, 0.008);
            Assert.False(contact.Closed);
            Assert.Equal(3, replay.Applied);
            Assert.Single(replay.Skipped);
        }

        /// <summary>
        /// Every part of the library a hand works takes the ends and the middle of its range and gives them back; a part with
        /// contacts no hand works is one whose contacts something else moves.
        /// </summary>
        [Fact]
        public void EveryPartTakesItsWholeRange()
        {
            var lib = PartLibrary.Default;
            var kinds = new HashSet<string>();
            var notWorked = new HashSet<string>();
            int tried = 0;
            foreach (string id in lib.Parts.Select(p => p.Id).Concat(lib.Presets.Select(p => p.Id)).Distinct())
            {
                var sch = new Schematic();
                var part = sch.AddPart(lib, id, new GridPoint(0, 0));
                var compiled = CircuitCompiler.Compile(sch, lib);
                var def = lib.Get(part.PartId);
                var devices = compiled.DevicesOf(part.RefDes);
                var hand = HandWorked.Of(def, sch.ResolveParameters(lib, part), devices);
                if (hand == null)
                {
                    if (devices.OfType<Switch>().Any()) notWorked.Add(def.Id);
                    continue;
                }

                tried++;
                kinds.Add(hand.Kind);
                foreach (double share in hand.TwoState ? new[] { 0.0, 1, 0 } : new[] { 0.0, 1, 0.5 })
                {
                    double value = hand.Min + share * (hand.Max - hand.Min);
                    hand.Value = value;
                    Assert.True(Math.Abs(hand.Value - value) <= 1e-9 * Math.Max(1, hand.Max), $"{id}: {value} given, {hand.Value} read");
                    if (!hand.TwoState) continue;
                    var contacts = devices.OfType<Switch>().ToList();
                    if (def.Id == CellParts.LimitId) Assert.NotEqual(contacts[0].Closed, contacts[1].Closed);
                    else Assert.All(contacts, c => Assert.Equal(contacts[0].Closed, c.Closed));
                    Assert.Equal(contacts[0].Closed, hand.Closed);
                }
            }

            _out.WriteLine($"{tried} parts, kinds {string.Join(" ", kinds)}; contacts moved by something else: {string.Join(" ", notWorked)}");
            Assert.Equal(8, kinds.Count);
            Assert.True(tried > 30);
            Assert.All(notWorked, id => Assert.True(id == CellParts.SafetyRelayId || lib.Get(id).Category != "Anahtar & Röle", id));
        }
    }
}
