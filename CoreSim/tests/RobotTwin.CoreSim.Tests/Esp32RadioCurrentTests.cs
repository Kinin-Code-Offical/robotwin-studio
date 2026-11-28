using System;
using System.IO;
using System.Linq;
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
    /// [radio-current] What a board draws follows its radios: about 50 mA more with Wi-Fi on, as much again with the
    /// Bluetooth controller on (BLE or Classic), back down when they go off. A battery report sees it.
    /// </summary>
    public class Esp32RadioCurrentTests
    {
        private readonly ITestOutputHelper _out;

        public Esp32RadioCurrentTests(ITestOutputHelper output) => _out = output;

        // each phase is announced on the serial port, then held for 300 ms
        private const string Sketch = @"
#include <WiFi.h>
#include <BLEDevice.h>
#include <BluetoothSerial.h>
BluetoothSerial bt;
void phase(int n) { Serial.printf(""faz%d\n"", n); delay(300); }
void setup() {
  Serial.begin(115200);
  phase(0);
  WiFi.mode(WIFI_STA);      phase(1);
  BLEDevice::init(""rw"");  phase(2);
  WiFi.mode(WIFI_OFF);      phase(3);
  BLEDevice::deinit(false); phase(4);
  bt.begin(""rw-seri"");    phase(5);
}
void loop() { delay(10); }
";

        [Esp32Fact]
        public void TheSupplyCurrentFollowsTheRadios()
        {
            var w = new WorldDocument();
            var esp = w.AddComponent(PartLibrary.Default, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "radyolar.ino", Source = Sketch };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-radio-current-" + Guid.NewGuid().ToString("N").Substring(0, 8));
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
            var chip = runner.Compiled!.Circuit.Devices.OfType<Esp32ChipLoad>().Single();
            var mA = new double[6];
            for (int phase = 0; phase < 6; phase++)
            {
                // 150 ms into the phase its sketch announced
                for (int k = 0; k < 400 && !string.Concat(runner.ReadSerial(null, false).Values).Contains("faz" + phase); k++) runner.Step(0.01);
                runner.Step(0.15);
                mA[phase] = chip.Current;
            }

            double none = mA[0], wifi = mA[1], both = mA[2], ble = mA[3], off = mA[4], classic = mA[5];
            _out.WriteLine($"none {none * 1000:0} mA, Wi-Fi {wifi * 1000:0}, Wi-Fi+BLE {both * 1000:0}, BLE {ble * 1000:0}, off {off * 1000:0}, Classic {classic * 1000:0}");
            Assert.Equal(0.05, wifi - none, 6);
            Assert.Equal(0.10, both - none, 6);
            Assert.Equal(0.05, ble - none, 6);
            Assert.Equal(0.0, off - none, 6);
            Assert.Equal(0.05, classic - none, 6);
        }
    }
}
