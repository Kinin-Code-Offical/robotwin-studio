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
            for (int i = 0; i < 40; i++)
            {
                runner.Step(0.1);
                if (state.Mode == PinMode.OutputHigh) stateSeenHigh = true;
                if (i == 4) waiting = load.Current;   // 0.5 s: discoverable, not linked yet (the inquiry takes 1.28 s)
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
    }
}
