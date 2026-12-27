using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [usb-tak] A computer's USB cable pulled out and plugged in while a world runs, through the API: what it fed is without its 5 V
    /// and a board's serial port is out of reach. Only the app's button could.
    /// </summary>
    public class UsbPlugTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public UsbPlugTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string args = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args.Replace('\'', '"') + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Call(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Refused(ApiSession s, string method, string args) => (string)Call(s, method, args)["error"]!["message"]!;

        /// <summary>A world with a part and a computer whose cable goes to it (O1 and O2).</summary>
        private static WorldDocument World(string preset, string parameters = "")
        {
            var w = new WorldDocument();
            var thing = w.AddComponent(Lib, preset, new WorldPose { Z = 0.05 });
            foreach (string p in parameters.Split(';', StringSplitOptions.RemoveEmptyEntries)) thing.Parameters[p.Split('=')[0]] = p.Split('=')[1];
            var pc = w.AddComponent(Lib, "usb-pc", new WorldPose { X = 0.4, Z = 0.05 });
            pc.Name = "Laptop";
            pc.Parameters["target"] = thing.Id;
            thing.IsStatic = pc.IsStatic = true;
            return w;
        }

        private static ApiSession Open(WorldDocument w)
        {
            var s = new ApiSession();
            s.Call("world.load", new JsonObject { ["world_json"] = w.ToJson() });
            return s;
        }

        private static JsonNode Row(ApiSession s, string id) => Ok(s, "control.list").AsArray().Single(r => (string)r!["id"]! == id)!;

        private static double Signal(ApiSession s, string part, string device, string signal) =>
            (double)Ok(s, "circuit.part", "{'ref':'" + part + "'}")["devices"]!.AsArray().Single(d => ((string)d!["id"]!).EndsWith("." + device, StringComparison.Ordinal))!["signals"]![signal]!;

        /// <summary>A pack charges while its cable is in, by the computer's row; a step refused whole leaves the cable as it was.</summary>
        [Fact]
        public void APackChargesWhileTheCableIsIn()
        {
            using var s = Open(World("bat-2s-usbc", "soc=0.5"));
            var row = Row(s, "O2");
            Assert.Equal("Laptop usb-host plug True", $"{row["name"]} {row["part"]} {row["kind"]} {(bool)row["value"]!}");
            Assert.Single(Ok(s, "control.list").AsArray());
            Ok(s, "sim.step", "{'dt':0.01,'steps':5}");
            double plugged = Signal(s, "O1", "USB", "I");
            Assert.False((bool)Ok(s, "control.set", "{'id':'Laptop','value':false}")["value"]!);
            Ok(s, "sim.step", "{'dt':0.01,'steps':5}");
            double pulled = Signal(s, "O1", "USB", "I");
            Assert.False((bool)Row(s, "O2")["value"]!);

            // refused for its second action: the first was not done
            Refused(s, "sim.step", "{'dt':0.01,'actions':[{'method':'control.set','params':{'id':'O2','value':true}},{'method':'control.set','params':{'id':'O7','value':true}}]}");
            Assert.False((bool)Row(s, "O2")["value"]!);
            Ok(s, "sim.step", "{'dt':0.01,'steps':5,'actions':[{'method':'control.set','params':{'id':'O2','value':true}}]}");
            double again = Signal(s, "O1", "USB", "I");
            _out.WriteLine(FormattableString.Invariant($"from the computer: {plugged:F3} A plugged in, {pulled:E1} A pulled out, {again:F3} A plugged in again"));
            Assert.InRange(plugged, 1.6, 1.8);
            Assert.InRange(Math.Abs(pulled), 0, 1e-6);
            Assert.InRange(again, 1.6, 1.8);

            string whose = Refused(s, "control.set", "{'id':'O1','value':true}");
            Assert.Contains("Laptop (O2)", whose, StringComparison.Ordinal);
            Assert.Contains("true (plugged in) or false (pulled out)", Refused(s, "control.set", "{'id':'O2','value':1}"), StringComparison.Ordinal);
        }

        /// <summary>The run's cable is the run's: the world's file stays as it was, and a checkpoint and a reset put the cable back.</summary>
        [Fact]
        public void ACheckpointAndAResetPutTheCableBack()
        {
            var w = World("bat-18650-usbc", "soc=0.5");
            using var s = Open(w);
            Ok(s, "sim.step", "{'dt':0.01,'steps':3}");
            string point = Ok(s, "sim.checkpoint", "{'name':'in'}")["id"]!.ToJsonString().Trim('"');
            Ok(s, "control.set", "{'id':'O2','value':false}");
            Ok(s, "sim.step", "{'dt':0.01,'steps':3}");
            Assert.DoesNotContain("plugged", Ok(s, "world.describe").ToJsonString(), StringComparison.Ordinal);
            Ok(s, "sim.checkpoint_restore", "{'id':'" + point + "'}");
            Assert.True((bool)Row(s, "O2")["value"]!);
            Ok(s, "sim.step", "{'dt':0.01,'steps':3}");
            Assert.InRange(Signal(s, "O1", "USB", "I"), 0.9, 1.1);
            Ok(s, "control.set", "{'id':'O2','value':false}");
            Ok(s, "world.reset");
            Assert.True((bool)Row(s, "O2")["value"]!);
        }

        /// <summary>An Uno fed by the computer prints while the cable is in. Pulled out it is off, nothing it wrote comes and nothing goes to it.</summary>
        [Fact]
        public void ABoardWithoutItsCableIsOffAndSilent()
        {
            var w = World("arduino-uno");
            string hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "uart-flags.hex"));
            w.Objects[0].Firmware = new FirmwareSource { Hex = hex };
            using var s = Open(w);
            Ok(s, "sim.step", "{'dt':0.01,'steps':10}");
            string first = (string)Ok(s, "serial.read").AsObject().Single().Value!;
            Assert.NotEmpty(first);
            Assert.InRange((double)Ok(s, "circuit.voltage", "{'node':'O1:5V'}"), 4.5, 5.1);
            Ok(s, "serial.write", "{'text':'x'}");
            Ok(s, "control.set", "{'id':'O2','value':false}");
            Ok(s, "sim.step", "{'dt':0.01,'steps':50}");
            double off = (double)Ok(s, "circuit.voltage", "{'node':'O1:5V'}");
            Assert.Equal("off", (string)Ok(s, "sim.status")["boards"]![0]!["power"]!);
            Assert.Equal(string.Empty, string.Concat(Ok(s, "serial.read").AsObject().Select(x => (string)x.Value!)));
            foreach (string to in new[] { "{'text':'x'}", "{'text':'x','board':'O1'}" })
                Assert.Equal("usb_unplugged", (string)Call(s, "serial.write", to)["error"]!["data"]!["reason"]!);
            Ok(s, "control.set", "{'id':'O2','value':true}");
            Ok(s, "sim.step", "{'dt':0.01,'steps':10}");
            string again = (string)Ok(s, "serial.read").AsObject().Single().Value!;
            _out.WriteLine(FormattableString.Invariant($"5 V line {off:F3} V with the cable out; it says '{first.Trim()}' and, plugged in again, '{again.Trim()}'"));
            Assert.InRange(off, -0.1, 1.0);
            Assert.NotEmpty(again);
        }

        /// <summary>Another supply holds the board up: it runs on with its cable out, and only the computer hears no more of it.</summary>
        [Fact]
        public void ABoardOnItsOwnSupplyRunsOnUnheard()
        {
            var w = World("arduino-uno");
            w.Objects[0].Firmware = new FirmwareSource { Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "uart-flags.hex")) };
            w.Objects[1].Parameters["plugged"] = "false";
            var source = w.AddComponent(Lib, "dc-source", new WorldPose { Y = 0.3, Z = 0.05 });
            source.Parameters["voltage"] = "9";
            source.IsStatic = true;
            CableEnd End(string id, string pin) => new CableEnd { ObjectId = id, Pin = pin };
            w.Connect(End(source.Id, "+"), End("O1", "VIN"), 20);
            w.Connect(End(source.Id, "-"), End("O1", "GND1"), 20);
            using var s = Open(w);
            Ok(s, "sim.step", "{'dt':0.01,'steps':10}");
            Assert.Equal("on", (string)Ok(s, "sim.status")["boards"]![0]!["power"]!);
            Assert.Empty(Ok(s, "serial.read").AsObject());
            Ok(s, "control.set", "{'id':'O2','value':true}");
            Ok(s, "serial.write", "{'text':'x'}");
        }

        /// <summary>The session's inputs replayed pull the same cable at the same instant, and text to a board out of reach stops no replay.</summary>
        [Fact]
        public void AReplayPullsTheCable()
        {
            using var run = new WorldRunner(World("bat-2s-usbc", "soc=0.5"), new RunnerOptions { Firmware = false });
            var contact = run.Compiled!.Circuit.Devices.OfType<Switch>().Single(d => d.Id.EndsWith(".USBSW", StringComparison.Ordinal));
            var journal = new InputJournal();
            journal.Note(0.005, InputEvent.Control, "O2", 0);
            journal.Note(0.006, InputEvent.Serial, string.Empty, 0, "x");
            journal.Note(0.015, InputEvent.Control, "Laptop", 1);
            var replay = new InputReplay(journal);
            replay.Step(run, 0.004);
            Assert.True(contact.Closed);
            replay.Step(run, 0.006);
            Assert.False(contact.Closed);
            replay.Step(run, 0.010);
            Assert.True(contact.Closed);
            Assert.Single(replay.Skipped);
        }

        /// <summary>A cable that goes nowhere, to a thing without a USB input, or to a board another computer is at already is told so.</summary>
        [Fact]
        public void ACableThatFeedsNothingIsNotWorked()
        {
            var w = World("arduino-uno");
            var second = w.AddComponent(Lib, "usb-pc", new WorldPose { X = 0.8, Z = 0.05 });
            second.Parameters["target"] = "O1";
            var loose = w.AddComponent(Lib, "usb-pc", new WorldPose { X = 1.2, Z = 0.05 });
            var lamp = w.AddComponent(Lib, "led5-red", new WorldPose { X = 0.2, Z = 0.05 });
            var wrong = w.AddComponent(Lib, "usb-pc", new WorldPose { X = 1.6, Z = 0.05 });
            wrong.Parameters["target"] = lamp.Id;
            using var s = Open(w);
            Assert.Equal(new[] { "O2" }, Ok(s, "control.list").AsArray().Select(r => (string)r!["id"]!));
            foreach (var pc in new[] { second, loose, wrong })
                Assert.Contains("its cable goes to no board or pack it feeds", Refused(s, "control.set", "{'id':'" + pc.Id + "','value':true}"), StringComparison.Ordinal);
        }

        /// <summary>On a bench there is no computer: a pack whose charger's cable is a loose one has its own plug.</summary>
        [Fact]
        public void APackOnTheBenchHasItsOwnPlug()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'bat-18650-usbc','ref':'BT1','params':{'usb':'cable','soc':0.5}},{'op':'add_part','part':'ground','ref':'G1'},{'op':'connect','a':'BT1.-','b':'G1.GND'}]}");
            Ok(s, "circuit.run");
            Assert.Equal("BT1 battery plug False", string.Join(";", Ok(s, "control.list").AsArray().Select(r => $"{r!["id"]} {r["part"]} {r["kind"]} {(bool)r["value"]!}")));
            Ok(s, "sim.step", "{'dt':0.01,'steps':3}");
            Assert.InRange(Math.Abs(Signal(s, "BT1", "USB", "I")), 0, 1e-6);
            Ok(s, "control.set", "{'id':'BT1','value':true}");
            Ok(s, "sim.step", "{'dt':0.01,'steps':3}");
            Assert.InRange(Signal(s, "BT1", "USB", "I"), 0.9, 1.1);
        }
    }
}
