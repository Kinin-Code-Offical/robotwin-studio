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
    /// [rp2040] A Raspberry Pi Pico in a world: the sketch with Arduino-Pico's names (LED_BUILTIN = 25, A0 = GP26, 10-bit
    /// analogRead), its LED on GP25 lit through its resistor, a potentiometer across 3V3 read on A0, and the board's own
    /// supply from USB through VBUS, the Schottky and the buck-boost.
    /// </summary>
    public class Rp2040Tests
    {
        private readonly ITestOutputHelper _out;

        public Rp2040Tests(ITestOutputHelper output) => _out = output;

        private const string Sketch = @"
volatile int core1Loops = 0;
void setup1() { pinMode(15, OUTPUT); }
void loop1() { core1Loops++; digitalWrite(15, core1Loops & 1); delay(50); }   // the second core
void setup() {
  Serial.begin(115200);
  pinMode(LED_BUILTIN, OUTPUT);
  analogWriteRange(1000);
  analogWriteFreq(20000);
  analogWrite(14, 250);   // a quarter on, at 20 kHz
#if defined(ARDUINO_ARCH_RP2040) && !defined(ESP32)
  Serial.println(""rp2040"");
#endif
}
int n = 0;
void loop() {
  digitalWrite(LED_BUILTIN, n % 2);
  if (n == 4) {
    unsigned long t0 = millis();
    delay(7);
    Serial.printf(""SONUC led=%d a0=%d pin=%d gecikme=%lu cekirdek1=%d\n"", LED_BUILTIN, analogRead(A0), A0, millis() - t0, core1Loops);
  }
  n++;
  delay(100);
}
";

        /// <summary>RW_PICO_WORLD_SAVE=&lt;file.rwworld&gt;: the Pico, its potentiometer and its sketch, to open in the app.</summary>
        [Fact]
        public void APicoWorldCanBeSaved()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var pico = w.AddComponent(lib, Rp2040Parts.PicoId, new WorldPose());
            pico.Name = "Pico";
            pico.Firmware = new FirmwareSource { FileName = "pico.ino", Source = Sketch };
            var pot = w.AddComponent(lib, "pot-10k", new WorldPose { X = 0.05 });
            w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = pico.Id, Pin = "3V3" }, B = new CableEnd { ObjectId = pot.Id, Pin = "A" } });
            w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = pico.Id, Pin = "AGND" }, B = new CableEnd { ObjectId = pot.Id, Pin = "B" } });
            w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = pico.Id, Pin = "GP26" }, B = new CableEnd { ObjectId = pot.Id, Pin = "W" } });
            Assert.Equal(Rp2040Parts.PicoId, WorldDocument.FromJson(w.ToJson()).Find(pico.Id)!.PartId);
            if (Environment.GetEnvironmentVariable("RW_PICO_WORLD_SAVE") is { Length: > 0 } save) w.Save(save);
        }

        [Esp32Fact]
        public void APicoRunsItsSketchWithItsOwnPinsAndSupply()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var pico = w.AddComponent(lib, Rp2040Parts.PicoId, new WorldPose());
            pico.Firmware = new FirmwareSource { FileName = "pico.ino", Source = Sketch };
            var pot = w.AddComponent(lib, "pot-10k", new WorldPose { X = 0.05 });
            pot.Parameters["position"] = "0.25";
            void Wire(WorldObject a, string pa, WorldObject b, string pb) =>
                w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = a.Id, Pin = pa }, B = new CableEnd { ObjectId = b.Id, Pin = pb } });
            Wire(pico, "3V3", pot, "A");
            Wire(pico, "AGND", pot, "B");
            Wire(pico, "GP26", pot, "W");

            string dir = Path.Combine(Path.GetTempPath(), "robotwin-pico-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Rp2040Builder = src =>
                {
                    var build = new Esp32SketchCompiler { Target = "rp2040" }.Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var runner = new WorldRunner(w, options);
            var led = runner.Compiled!.Circuit.Devices.OfType<Led>().Single(d => d.Id.Contains(".LED", StringComparison.Ordinal));
            double ledMax = 0;
            for (int i = 0; i < 60; i++)   // 0.6 s: the Pico is in setup() 20 ms after power-up
            {
                runner.Step(0.01);
                ledMax = Math.Max(ledMax, led.Current);
            }

            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            var rail = runner.Compiled.Circuit.Devices.OfType<Esp32ChipLoad>().Single();
            _out.WriteLine($"LED {ledMax * 1000:0.00} mA");
            Assert.Contains("rp2040", text);
            Assert.DoesNotContain("ets Jun", text);   // no ESP32 ROM
            var m = System.Text.RegularExpressions.Regex.Match(text, @"SONUC led=25 a0=(\d+) pin=26 gecikme=(\d+)");
            Assert.True(m.Success, text);
            // the wiper a quarter of the way from A (3V3): ¾ of 3.3 V, 10 bits: 767 (the ADC's input loads the pot by nothing)
            Assert.InRange(int.Parse(m.Groups[1].Value), 762, 772);
            Assert.Equal(7, int.Parse(m.Groups[2].Value));   // delay(7) is 7 ms on the Pico (no FreeRTOS tick)
            // the second core ran loop1() every 50 ms alongside: about 9 times by then
            var core1 = System.Text.RegularExpressions.Regex.Match(text, @"cekirdek1=(\d+)");
            Assert.InRange(int.Parse(core1.Groups[1].Value), 7, 10);
            // analogWriteRange(1000) and analogWrite(250): a quarter on, at the 20 kHz analogWriteFreq set
            var gp14 = runner.Compiled.Circuit.Devices.OfType<DigitalPin>().Single(d => d.Id.EndsWith(".GP14", StringComparison.Ordinal));
            Assert.True(gp14.PwmActive);
            Assert.Equal(0.25, gp14.PwmDuty, 3);
            Assert.Equal(20000, gp14.PwmFrequency, 0);
            // the LED: (3.3 V − its 2 V − the pin's drop) over 470 Ω, about 2.5 mA
            Assert.InRange(ledMax, 0.0018, 0.0030);
        }
    }
}
