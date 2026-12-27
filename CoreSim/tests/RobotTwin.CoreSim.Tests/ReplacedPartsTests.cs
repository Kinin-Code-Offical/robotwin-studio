using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [parca-degistir] New parts in place of the burnt ones through the API, as the app's "replace" does: circuit.repair in a
    /// circuit, a vehicle and a world. A relay whose contacts had burnt away said it was whole.
    /// </summary>
    public class ReplacedPartsTests
    {
        private readonly ITestOutputHelper _out;

        public ReplacedPartsTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string p = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p.Replace('\'', '"') + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string[] Repaired(ApiSession s, string p = "{}") => Ok(s, "circuit.repair", p)["repaired"]!.AsArray().Select(x => (string)x!).ToArray();

        private static bool Failed(ApiSession s, string part) => (bool)Ok(s, "circuit.part", "{'ref':'" + part + "'}")["failed"]!;

        /// <summary>Two resistors of a quarter watt across 24 V, a sound one and a 48 V load a relay is not made to break.</summary>
        private static ApiSession Bench()
        {
            var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'dc-source','ref':'V1','params':{'voltage':24}},{'op':'add_part','part':'dc-source','ref':'V2','params':{'voltage':5}},"
                + "{'op':'add_part','part':'dc-source','ref':'V3','params':{'voltage':48}},{'op':'add_part','part':'ground','ref':'G1'},"
                + "{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':47}},{'op':'add_part','part':'resistor','ref':'R2','params':{'resistance':47}},{'op':'add_part','part':'resistor','ref':'R3','params':{'resistance':10000}},"
                + "{'op':'add_part','part':'button','ref':'S1'},{'op':'add_part','part':'relay-srd-05','ref':'K1'},{'op':'add_part','part':'resistor','ref':'RL','params':{'resistance':9.6,'power':500}},"
                + "{'op':'connect','a':'V1.-','b':'G1.GND'},{'op':'connect','a':'V2.-','b':'G1.GND'},{'op':'connect','a':'V3.-','b':'G1.GND'},"
                + "{'op':'connect','a':'V1.+','b':'R1.A'},{'op':'connect','a':'R1.B','b':'G1.GND'},{'op':'connect','a':'V1.+','b':'R2.A'},{'op':'connect','a':'R2.B','b':'G1.GND'},{'op':'connect','a':'V1.+','b':'R3.A'},{'op':'connect','a':'R3.B','b':'G1.GND'},"
                + "{'op':'connect','a':'V2.+','b':'S1.A'},{'op':'connect','a':'S1.B','b':'K1.COIL1'},{'op':'connect','a':'K1.COIL2','b':'G1.GND'},"
                + "{'op':'connect','a':'V3.+','b':'K1.COM'},{'op':'connect','a':'K1.NO','b':'RL.A'},{'op':'connect','a':'RL.B','b':'G1.GND'}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            return s;
        }

        [Fact]
        public void BurntPartsAreReplacedOneByOneOrAllAtOnce()
        {
            using var s = Bench();
            Assert.Empty(Repaired(s));
            Ok(s, "control.set", "{'id':'S1','value':true}");
            for (int i = 0; i < 600 && !(Failed(s, "R1") && Failed(s, "R2")); i++) Ok(s, "sim.step", "{'dt':0.1,'steps':1}");
            Assert.True(Failed(s, "R1") && Failed(s, "R2") && !Failed(s, "R3") && !Failed(s, "K1"));

            Ok(s, "control.set", "{'id':'S1','value':false}");
            for (int i = 0; i < 100 && !Failed(s, "K1"); i++) Ok(s, "sim.step", "{'dt':0.02,'steps':1}");
            var gone = Ok(s, "circuit.part", "{'ref':'K1'}");
            _out.WriteLine(gone["devices"]![0]!["failure"]!.ToJsonString());
            Assert.True((bool)gone["failed"]!);   // it said it was whole: its contacts had failed inside it
            Assert.Equal("open: the contacts were worn away by their arcs", (string)gone["devices"]![0]!["failure"]!);
            Assert.Equal("kontaklar arklarla aşınıp bitti", (string)gone["devices"]![0]!["failure_tr"]!);
            Assert.True((double)Ok(s, "circuit.voltage", "{'node':'RL.A'}") < 1);

            Assert.Empty(Repaired(s, "{'ref':'R3'}"));
            Assert.Equal(new[] { "R2" }, Repaired(s, "{'ref':'R2'}"));
            Assert.True(!Failed(s, "R2") && Failed(s, "R1") && Failed(s, "K1"));
            Assert.Equal(new[] { "K1", "R1" }, Repaired(s).OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.Empty(Repaired(s));

            Ok(s, "control.set", "{'id':'S1','value':true}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':1}");
            Assert.InRange((double)Ok(s, "circuit.voltage", "{'node':'RL.A'}"), 46, 48);   // the new contacts carry the load
            Assert.False(Failed(s, "R1"));
            for (int i = 0; i < 600 && !Failed(s, "R1"); i++) Ok(s, "sim.step", "{'dt':0.1,'steps':1}");
            Assert.True(Failed(s, "R1"));   // what burnt it is still there

            var wrong = Call(s, "circuit.repair", "{'ref':'R9'}")["error"]!;
            Assert.Contains("R9", (string)wrong["message"]!);
        }

        /// <summary>[bakilan-kosu] A run brought back to where its burnt part had been replaced has the new part.</summary>
        [Fact]
        public void ARunBroughtBackKeepsItsNewPart()
        {
            using var s = Bench();
            for (int i = 0; i < 600 && !Failed(s, "R1"); i++) Ok(s, "sim.step", "{'dt':0.1,'steps':1}");
            Assert.True(Failed(s, "R1"));
            Assert.Contains("R1", Repaired(s));
            Ok(s, "sim.step", "{'dt':0.05,'steps':1}");
            string was = Ok(s, "circuit.part", "{'ref':'R1'}").ToJsonString();
            Ok(s, "sim.snapshot", "{'name':'new'}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':1}");
            Ok(s, "sim.restore", "{'id':'new'}");
            Assert.False(Failed(s, "R1"));
            Assert.Equal(was, Ok(s, "circuit.part", "{'ref':'R1'}").ToJsonString());
        }

        /// <summary>A run played back from its inputs replaces the part at the same moment, on a board in a world.</summary>
        [Fact]
        public void AReplayPutsTheNewPartInAtTheSameMoment()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            var source = sch.AddPart(lib, "psu-12v", new GridPoint(0, 0));
            var heater = sch.AddPart(lib, "resistor", new GridPoint(20, 0));
            heater.Parameters["resistance"] = "10";
            VehicleTemplates.Tie(sch, lib, source, "+", "VCC");
            VehicleTemplates.Tie(sch, lib, source, "-", "GND");
            VehicleTemplates.Tie(sch, lib, heater, "A", "VCC");
            VehicleTemplates.Tie(sch, lib, heater, "B", "GND");
            var world = new Sandbox.WorldDocument();
            world.Designs.Add(new Sandbox.WorldDesign { Id = "d1", Name = "Panel", Package = new Formats.ProjectPackage { Schematic = sch } });
            world.Objects.Add(new Sandbox.WorldObject { Id = "O1", Name = "Panel", Kind = Sandbox.WorldObjectKind.Board, DesignId = "d1", Pose = new Sandbox.WorldPose { Z = 0.01 } });

            string part = "O1/" + heater.RefDes;
            double burnt = 0;
            using (var run = new WorldRunner(world.Clone(), new RunnerOptions { Firmware = false }))
            {
                while (run.Time < 30 && !run.IsDamaged(part)) run.Step(0.05);
                burnt = run.Time;
                Assert.Equal(new[] { part }, run.DamagedParts);
            }

            _out.WriteLine($"burnt by {burnt:F2} s");
            var journal = new InputJournal();
            journal.Note(burnt + 0.01, InputEvent.Repair, "Panel/" + heater.RefDes);
            journal.Note(burnt + 0.02, InputEvent.Repair, "Panel/" + source.RefDes);   // whole: nothing to put in
            using var again = new WorldRunner(world.Clone(), new RunnerOptions { Firmware = false });
            var replay = new InputReplay(journal);
            replay.Step(again, burnt);
            Assert.True(again.IsDamaged(part));
            replay.Step(again, 0.03);
            Assert.False(again.IsDamaged(part));
            Assert.Equal((2, 1), (replay.Applied, replay.Skipped.Count));
        }

        /// <summary>In a world by the object's name.</summary>
        [Fact]
        public void InAWorldByItsName()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','firmware':false}");
            Ok(s, "world.edit", "{'ops':[{'op':'add_part','part':'psu-12v','name':'Source','position':[0,0,0.05]},{'op':'add_part','part':'resistor','name':'Heater','position':[0.2,0,0.05],'params':{'resistance':'10'}},"
                + "{'op':'connect','a':'Source:+','b':'Heater:A'},{'op':'connect','a':'Heater:B','b':'Source:-'}]}");
            for (int i = 0; i < 600 && !Failed(s, "Heater"); i++) Ok(s, "sim.step", "{'dt':0.05,'steps':1}");
            Assert.True(Failed(s, "Heater"));
            Assert.Single(Repaired(s, "{'ref':'Heater'}"));
            Assert.False(Failed(s, "Heater"));
        }
    }
}
