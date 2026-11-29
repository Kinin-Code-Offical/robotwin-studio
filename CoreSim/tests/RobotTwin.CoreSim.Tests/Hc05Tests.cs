using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [spp] An HC-05 module in a world, its TXD wired back to its RXD and a battery on VCC: an ESP32's BluetoothSerial finds
    /// it by name, and what it sends comes back: over the air, out on TXD bit by bit, across the wire, decoded on RXD and
    /// over the air again. STATE is high while the link is up; with the battery off the module is gone.
    /// </summary>
    public class Hc05Tests
    {
        private readonly ITestOutputHelper _out;

        public Hc05Tests(ITestOutputHelper output) => _out = output;

        private const string Master = @"
#include <BluetoothSerial.h>
BluetoothSerial SerialBT;
void setup() {
  Serial.begin(115200);
  SerialBT.begin(""kumanda"", true);
  SerialBT.setPin(""1234"", 4);   // the module's PIN: without one Bluedroid leaves its PIN request unanswered
  bool ok = SerialBT.connect(""HC-05"");
  Serial.printf(""baglandi %d\n"", ok);
  if (!ok) return;
  delay(100);
  unsigned long t0 = millis();
  SerialBT.print(""merhaba\n"");
  String back;
  while (millis() - t0 < 2000) {
    if (SerialBT.available()) { back = SerialBT.readStringUntil('\n'); break; }
    delay(1);
  }
  Serial.printf(""SONUC %s %lu ms\n"", back.c_str(), millis() - t0);
}
void loop() { delay(10); }
";

        [Esp32Fact]
        public void AnEsp32ReachesAnHc05AndItsLoopedBackUartAnswers()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "kumanda.ino", Source = Master };
            var hc = w.AddComponent(lib, "hc-05", new WorldPose { X = 1.0 });
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { X = 1.0, Y = 0.1 });
            void Wire(WorldObject a, string pa, WorldObject b, string pb) =>
                w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = a.Id, Pin = pa }, B = new CableEnd { ObjectId = b.Id, Pin = pb } });
            Wire(bat, "+", hc, "VCC");
            Wire(bat, "-", hc, "GND");
            Wire(hc, "TXD", hc, "RXD");   // loopback: whatever comes over the air goes back

            string dir = Path.Combine(Path.GetTempPath(), "robotwin-hc05-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var runner = new WorldRunner(w, options);
            var state = runner.Compiled!.Circuit.Devices.OfType<DigitalPin>().First(d => d.Id.EndsWith(".STATE", StringComparison.Ordinal));
            var load = runner.Compiled.Circuit.Devices.OfType<Resistor>().First(d => d.Id.EndsWith(".ISUPPLY", StringComparison.Ordinal));
            bool stateSeenHigh = false;
            double waiting = double.NaN;
            // no EIR on the module: BluetoothSerial's inquiry (20.48 s) ends before its name is asked for and it is connected
            for (int i = 0; i < 240; i++)
            {
                runner.Step(0.1);
                if (state.Mode == PinMode.OutputHigh) stateSeenHigh = true;
                if (i == 4) waiting = load.Current;   // 0.5 s: discoverable, not linked yet
            }

            // [radio-current] about 35 mA while it waits, about 8 mA linked, whatever the battery's voltage (its regulator)
            _out.WriteLine($"HC-05 draw: waiting {waiting * 1000:0.0} mA, linked {load.Current * 1000:0.0} mA");
            Assert.InRange(waiting, 0.0343, 0.0357);
            Assert.InRange(load.Current, 0.0078, 0.0082);

            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Contains("baglandi 1", text);
            var m = System.Text.RegularExpressions.Regex.Match(text, @"SONUC merhaba (\d+) ms");
            Assert.True(m.Success, text);
            // 8 characters each way at 9600 baud (1.04 ms each) plus a connection event each way
            Assert.InRange(int.Parse(m.Groups[1].Value), 15, 60);
            Assert.True(stateSeenHigh, "STATE goes high while connected");

            // the radio panel's view: the module as a module, its link on Bluetooth Classic, the board's status
            var radio = runner.Radio!;
            var module = radio.Nodes.Single(n => n.Kind == RobotTwin.CoreSim.Sandbox.Radio.RadioNodeKind.BtModule);
            _out.WriteLine(module.Status);
            Assert.Contains("BT seri", module.Status);
            Assert.Contains("ile bağlı", module.Status);
            var link = radio.Links().Single(l => l.Label.StartsWith("BT seri", StringComparison.Ordinal));
            Assert.Equal(RobotTwin.CoreSim.Sandbox.Radio.RadioTech.Bluetooth, link.Tech);
            // the link's level is the medium's own Bluetooth Classic propagation from the module's class 2 power (4 dBm)
            double mean = radio.MeanRssi(link.A, link.B, RobotTwin.CoreSim.Sandbox.Radio.RadioTech.Bluetooth);
            double metres = (link.A.Position() - link.B.Position()).Length;
            _out.WriteLine($"{metres:0.00} m: {link.RssiDbm:0.0} dBm (mean {mean:0.0}), tx {radio.TxPower(module, RobotTwin.CoreSim.Sandbox.Radio.RadioTech.Bluetooth):0} dBm");
            Assert.Equal(4.0, radio.TxPower(module, RobotTwin.CoreSim.Sandbox.Radio.RadioTech.Bluetooth));
            Assert.InRange(link.RssiDbm, mean - 12, mean + 12);
        }

        private Func<string, string?> EspBuilder(string dir) => src =>
        {
            var build = new Esp32SketchCompiler().Compile(src, dir);
            Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
            return build.DllPath;
        };

        private static void Wire(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb) =>
            w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = a.Id, Pin = pa }, B = new CableEnd { ObjectId = b.Id, Pin = pb } });

        private const string AtSketch = @"
String ask(const char* cmd) {
  Serial2.print(cmd);
  String r;
  unsigned long t0 = millis();
  while (millis() - t0 < 150) { while (Serial2.available()) r += (char)Serial2.read(); delay(1); }
  r.replace(""\r\n"", ""|"");
  return r;
}
void setup() {
  Serial.begin(115200);
  Serial2.begin(38400, SERIAL_8N1, 16, 17);
  delay(50);
  Serial.println(""1 "" + ask(""AT\r\n""));
  Serial.println(""2 "" + ask(""AT+NAME=ROBOT\r\n""));
  Serial.println(""3 "" + ask(""AT+NAME?\r\n""));
  Serial.println(""4 "" + ask(""AT+UART=115200,0,0\r\n""));
  Serial.println(""5 "" + ask(""AT+UART?\r\n""));
  Serial.println(""6 "" + ask(""AT+ROLE?\r\n""));
  Serial.println(""7 "" + ask(""AT+ADDR?\r\n""));
  Serial.println(""8 "" + ask(""AT+VERSION?\r\n""));
  Serial.println(""9 "" + ask(""AT\n""));
  Serial.println(""10 "" + ask(""AT+FOO\r\n""));
  Serial.println(""11 "" + ask(""AT+UART=12345,0,0\r\n""));
  Serial.println(""12 "" + ask(""AT+PSWD=\""4321\""\r\n""));
  Serial.println(""13 "" + ask(""AT+PSWD?\r\n""));
  Serial.println(""BITTI"");
}
void loop() { delay(10); }
";

        /// <summary>
        /// [hc05-at] EN high at power-up: the HC-05 answers AT commands at 38 400 baud over its UART wires (an ESP32's Serial2),
        /// each line ended with CR LF (one ended with LF alone gets nothing), with the datasheet's replies and error codes; what
        /// it was told stays in its settings and goes back into the world object after the run.
        /// </summary>
        [Esp32Fact]
        public void AnHc05AnswersAtCommandsWithEnHighAtPowerUp()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "at.ino", Source = AtSketch };
            var hc = w.AddComponent(lib, "hc-05", new WorldPose { X = 0.05 });
            Wire(w, esp, "5V", hc, "VCC");
            Wire(w, esp, "GND1", hc, "GND");
            Wire(w, esp, "3V3", hc, "EN");      // KEY high as it powers up: the AT mode
            Wire(w, esp, "IO17", hc, "RXD");
            Wire(w, hc, "TXD", esp, "IO16");
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-hc05-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                using (var runner = new WorldRunner(w, new RunnerOptions { Esp32Builder = EspBuilder(dir) }))
                {
                    for (int i = 0; i < 300; i++) runner.Step(0.01);
                    foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
                    string text = string.Concat(runner.ReadSerial(null, false).Values);
                    _out.WriteLine(text);
                    var module = runner.Radio!.SerialModules.Single();
                    string mac = RobotTwin.CoreSim.Sandbox.Radio.Hc05Settings.FormatAddress(module.Node.BluetoothMac);
                    Assert.True(module.AtMode);
                    Assert.Contains("AT komut kipi (38400 baud)", module.Node.Status);   // the radio panel's line for it
                    Assert.Contains("BITTI", text);
                    Assert.Contains("1 OK|", text);
                    Assert.Contains("2 OK|", text);
                    Assert.Contains("3 +NAME:ROBOT|OK|", text);
                    Assert.Contains("4 OK|", text);
                    Assert.Contains("5 +UART:115200,0,0|OK|", text);
                    Assert.Contains("6 +ROLE:0|OK|", text);
                    Assert.Contains("7 +ADDR:" + mac + "|OK|", text);
                    Assert.Contains("8 +VERSION:2.0-20100601|OK|", text);
                    Assert.Contains("9 \r\n", text);                       // LF alone: no answer
                    Assert.Contains("10 ERROR:(0)|", text);
                    Assert.Contains("11 ERROR:(12)|", text);               // not one of its rates
                    Assert.Contains("12 OK|", text);
                    Assert.Contains("13 +PSWD:4321|OK|", text);
                    Assert.StartsWith("98d3:31:", mac);
                    // its flash goes back into the world object, as through a power cut
                    Assert.True(RobotTwin.CoreSim.Sandbox.Radio.WorldRadio.KeepModuleSettings(runner.Radio, w));
                }

                Assert.Equal("ROBOT", hc.Parameters["name"]);
                Assert.Equal("115200", hc.Parameters["baud"]);
                Assert.Equal("4321", hc.Parameters["pin"]);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>
        /// [hc05-at] The everyday way to set an HC-05 up: an Uno's SoftwareSerial (bit-banged on D11, read by its pin-change
        /// interrupt on D10) at 38 400 baud, EN on the Uno's 3V3 at power-up. The AVR's own edges and the module's frames
        /// meet on the wires as on a breadboard (Fixtures/hc05-at-uno.ino, built with arduino-cli into its .hex).
        /// </summary>
        [Fact]
        public void AnUnosSoftwareSerialSetsAnHc05UpInItsAtMode()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var uno = w.AddComponent(lib, "arduino-uno", new WorldPose());
            uno.Parameters["firmware"] = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hc05-at-uno.hex");
            var hc = w.AddComponent(lib, "hc-05", new WorldPose { X = 0.06 });
            Wire(w, uno, "5V", hc, "VCC");
            Wire(w, uno, "GND1", hc, "GND");
            Wire(w, uno, "3V3", hc, "EN");
            Wire(w, uno, "D11", hc, "RXD");
            Wire(w, hc, "TXD", uno, "D10");
            using var runner = new WorldRunner(w, new RunnerOptions());
            for (int i = 0; i < 150; i++) runner.Step(0.01);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Contains("1 OK|", text);
            Assert.Contains("2 OK|", text);
            Assert.Contains("3 +NAME:ROBOTWIN|OK|", text);
            Assert.Contains("4 +VERSION:2.0-20100601|OK|", text);
            Assert.Equal("ROBOTWIN", runner.Radio!.SerialModules.Single().Settings.Name);
        }

        private const string PingSketch = @"
void setup() {
  Serial.begin(115200);
  Serial2.begin(9600, SERIAL_8N1, 16, 17);
}
unsigned long last = 0;
bool first = true;
void loop() {
  if (millis() - last >= 100) { last = millis(); Serial2.print(""ping\n""); }
  if (Serial2.available()) {
    String s = Serial2.readStringUntil('\n');
    if (first && s == ""ping"") { first = false; Serial.printf(""SONUC yanki %lu ms\n"", millis()); }
  }
}
";

        /// <summary>
        /// [hc05-at] Two HC-05s: an ESP32 talks to the master on its UART, the slave's TXD loops back to its RXD. The master
        /// connects by itself (CMODE 1: any slave its inquiry finds, 1.28 s; CMODE 0: its bound address, paged in 0.16 s)
        /// and the ESP32's pings come back over the air; with the slave's PIN not the master's, pairing is refused.
        /// </summary>
        [Esp32Theory]
        [InlineData("any")]
        [InlineData("bind")]
        [InlineData("pin")]
        public void AnHc05MasterConnectsToItsSlaveByItself(string how)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "ping.ino", Source = PingSketch };
            var master = w.AddComponent(lib, "hc-05", new WorldPose { X = 0.05 });
            master.Name = "Ana";
            master.Parameters["role"] = "1";
            master.Parameters["cmode"] = how == "bind" ? "0" : "1";
            var slave = w.AddComponent(lib, "hc-05", new WorldPose { X = 1.0 });
            slave.Name = "Kole";
            if (how == "pin") slave.Parameters["pin"] = "0000";
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { X = 1.0, Y = 0.1 });
            Wire(w, esp, "5V", master, "VCC");
            Wire(w, esp, "GND1", master, "GND");
            Wire(w, esp, "IO17", master, "RXD");
            Wire(w, master, "TXD", esp, "IO16");
            Wire(w, bat, "+", slave, "VCC");
            Wire(w, bat, "-", slave, "GND");
            Wire(w, slave, "TXD", slave, "RXD");
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-hc05-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                if (how == "bind")
                {
                    // the slave's address, as AT+ADDR? would tell it, bound into the master
                    using var probe = new WorldRunner(w, new RunnerOptions { Firmware = false });
                    var s = probe.Radio!.SerialModules.Single(m => m.ObjectId == slave.Id);
                    master.Parameters["bind"] = RobotTwin.CoreSim.Sandbox.Radio.Hc05Settings.FormatAddress(s.Node.BluetoothMac);
                }

                using var runner = new WorldRunner(w, new RunnerOptions { Esp32Builder = EspBuilder(dir) });
                for (int i = 0; i < 300; i++) runner.Step(0.01);
                foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
                string text = string.Concat(runner.ReadSerial(null, false).Values);
                _out.WriteLine(text);
                var m = System.Text.RegularExpressions.Regex.Match(text, @"SONUC yanki (\d+) ms");
                var a = runner.Radio!.SerialModules.Single(x => x.ObjectId == master.Id);
                if (how == "pin")
                {
                    Assert.False(m.Success, text);
                    Assert.Equal(0, a.Connection);
                    return;
                }

                Assert.True(m.Success, text);
                Assert.True(a.Connection > 0);
                int ms = int.Parse(m.Groups[1].Value);
                // the sketch's millis() start after the ESP32's boot (about 0.3 s after power-up, when the modules power up too);
                // a ping goes out every 100 ms and its round trip (5 characters each way at 9600 baud, twice, and a connection
                // event each way over the air) is about 23 ms. CMODE 1: the link is up after the inquiry's 1.28 s, so the echo
                // comes with the ping after it (about 1.0 s on the sketch's clock); CMODE 0: the page (0.16 s) is done before
                // the first ping at 100 ms, which comes straight back
                if (how == "any") Assert.InRange(ms, 950, 1130);
                else Assert.InRange(ms, 115, 135);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
