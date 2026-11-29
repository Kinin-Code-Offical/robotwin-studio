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
    public class Rp2040Tests : IDisposable
    {
        private readonly ITestOutputHelper _out;

        /// <summary>This test's builds, removed after it.</summary>
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "robotwin-pico-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public Rp2040Tests(ITestOutputHelper output) => _out = output;

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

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

        /// <summary>
        /// The pinout of the Pico datasheet: 40 pins numbered 1–40 once each, 1–20 down the left (GP0 … GP15) and 21–40 up the
        /// right (GP16 … VBUS), the eight grounds tied together, and a pad for every pin on the footprint at its place.
        /// </summary>
        [Fact]
        public void ThePicoHasItsDatasheetPinout()
        {
            var def = PartLibrary.Default.Get(Rp2040Parts.PicoId);
            Assert.Equal(40, def.Pins.Count);
            Assert.Equal(Enumerable.Range(1, 40).Select(i => i.ToString()), def.Pins.Select(p => p.Pad).OrderBy(int.Parse));
            Assert.Equal(def.Pins.Count, def.Pins.Select(p => p.Name).Distinct().Count());
            int N(string name) => int.Parse(def.FindPin(name)!.Pad);
            Assert.Equal(1, N("GP0"));
            Assert.Equal(3, N("GND"));
            Assert.Equal(20, N("GP15"));
            Assert.Equal(21, N("GP16"));
            Assert.Equal(23, N("GND5"));
            Assert.Equal(25, N("GP19"));
            Assert.Equal(26, N("GP20"));
            Assert.Equal(28, N("GND6"));
            Assert.Equal(30, N("RUN"));
            Assert.Equal(31, N("GP26"));
            Assert.Equal(33, N("AGND"));
            Assert.Equal(35, N("ADC_VREF"));
            Assert.Equal(36, N("3V3"));
            Assert.Equal(37, N("3V3_EN"));
            Assert.Equal(38, N("GND7"));
            Assert.Equal(39, N("VSYS"));
            Assert.Equal(40, N("VBUS"));
            Assert.Equal(8, def.InternalConnections.Single(g => g.Contains("GND")).Length);

            var fp = RobotTwin.CoreSim.Pcb.FootprintLibrary.Get(def.Footprint)!;
            Assert.Equal(40, fp.Pads.Count);
            foreach (var pin in def.Pins) Assert.NotNull(fp.FindPad(pin.Pad));
            var gp16 = fp.FindPad("21")!;
            var gp15 = fp.FindPad("20")!;
            Assert.Equal(17.78, gp16.X - gp15.X, 3);   // 21 faces 20 across the board
            Assert.Equal(gp15.Y, gp16.Y, 3);
        }

        private static string? FindRepoFile(string relative)
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, relative);
                if (File.Exists(candidate)) return candidate;
            }

            return null;
        }

        /// <summary>
        /// The app's "Pico: İki Çekirdek" example, wired as there: its sketch dims the LED on GP15 from the pot on GP26 with
        /// analogWrite (no pinMode: analogWrite gives the pin to the PWM itself, as on the board) and core 1 blinks GP25.
        /// </summary>
        /// <summary>The example's world: the Pico with the example's own sketch, the pot on GP26, 220 Ω and a red LED on GP15.</summary>
        private static WorldDocument PicoExampleWorld()
        {
            string? ino = FindRepoFile(Path.Combine("Studio", "RobotWin.Studio", "Firmware", "pico-dual-core.ino"));
            Assert.NotNull(ino);
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var pico = w.AddComponent(lib, Rp2040Parts.PicoId, new WorldPose());
            pico.Name = "Pico";
            pico.Firmware = new FirmwareSource { FileName = "pico-dual-core.ino", Source = File.ReadAllText(ino!) };
            var pot = w.AddComponent(lib, "pot-10k", new WorldPose { X = 0.05 });
            pot.Parameters["position"] = "0.4";
            var r = w.AddComponent(lib, "res-220", new WorldPose { X = -0.05 });
            var led = w.AddComponent(lib, "led5-red", new WorldPose { X = -0.08 });
            led.Name = "LED";
            void Wire(WorldObject a, string pa, WorldObject b, string pb) =>
                w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = a.Id, Pin = pa }, B = new CableEnd { ObjectId = b.Id, Pin = pb } });
            Wire(pico, "3V3", pot, "A");
            Wire(pico, "AGND", pot, "B");
            Wire(pico, "GP26", pot, "W");
            Wire(pico, "GP15", r, "B");
            Wire(r, "A", led, "A");
            Wire(led, "K", pico, "GND4");
            return w;
        }

        /// <summary>Builds a Pico's sketch as the app does, into a folder of its own that the test removes.</summary>
        private static Func<string, string?> PicoBuilder(string dir) => src =>
        {
            var build = new Esp32SketchCompiler { Target = "rp2040" }.Compile(src, dir);
            Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
            return build.DllPath;
        };

        [Esp32Fact]
        public void ThePicoExampleDimsItsLedAndBlinksFromTheOtherCore()
        {
            var w = PicoExampleWorld();
            var options = new RunnerOptions { Rp2040Builder = PicoBuilder(_dir) };
            using var runner = new WorldRunner(w, options);
            var leds = runner.Compiled!.Circuit.Devices.OfType<Led>().ToList();
            var onboard = leds.Single(d => d.Id.Contains(".LED", StringComparison.Ordinal));
            var red = leds.Single(d => d != onboard);
            var gp15 = runner.Compiled.Circuit.Devices.OfType<DigitalPin>().Single(d => d.Id.EndsWith(".GP15", StringComparison.Ordinal));
            int blinks = 0;
            bool lit = false;
            for (int i = 0; i < 120; i++)   // 1.2 s
            {
                runner.Step(0.01);
                bool on = onboard.Current > 0.001;
                if (on && !lit) blinks++;
                lit = on;
            }

            // inside the PWM: 2 ms (ten 200 µs periods) looked at every 10 µs; a look every 10 ms would land on the same
            // phase of the 5 kHz each time
            double redMax = 0, redSum = 0;
            for (int i = 0; i < 200; i++)
            {
                runner.Step(10e-6);
                redMax = Math.Max(redMax, red.Current);
                redSum += red.Current;
            }

            double redMean = redSum / 200;
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            _out.WriteLine($"GP15 PWM {gp15.PwmActive} {gp15.PwmDuty:0.000} at {gp15.PwmFrequency:0} Hz, red LED peak {redMax * 1000:0.00} mA, mean {redMean * 1000:0.00} mA, on-board blinks {blinks}");
            Assert.Contains("Pico hazir", text);
            // the wiper 0.4 of the way from A: 0.6 × 3.3 V = 1.98 V, 12 bits: 2457
            var m = System.Text.RegularExpressions.Regex.Match(text, @"pot=\s*(\d+)\s+(\d+) mV");
            Assert.True(m.Success, text);
            Assert.InRange(int.Parse(m.Groups[1].Value), 2445, 2470);
            Assert.InRange(int.Parse(m.Groups[2].Value), 1970, 1990);
            // the LED on GP15 at the pot's share, at analogWriteFreq's 5 kHz
            Assert.True(gp15.PwmActive);
            Assert.Equal(2457 / 4095.0, gp15.PwmDuty, 2);
            Assert.Equal(5000, gp15.PwmFrequency, 0);
            // on, a red LED through 220 Ω from 3.3 V: (3.3 − ~1.9 V) / 220 Ω, about 6 mA
            Assert.InRange(redMax, 0.004, 0.0075);
            Assert.Equal(0.6, redMean / redMax, 1);   // on 60 % of the time: its mean is the duty's share of the peak
            // core 1 lights GP25 every 0.5 s on its own: twice or three times in 1.2 s
            Assert.InRange(blinks, 2, 3);
        }

        /// <summary>
        /// An analysis of the example's world runs the Pico's own code, as the live world does: its serial lines are in the
        /// result with their times, and the recorded LED current is the PWM's (on at the pot's 60 %), not an idle board's 0.
        /// </summary>
        [Esp32Fact]
        public void AnAnalysisRunsThePicosCode()
        {
            var w = PicoExampleWorld();
            var before = RobotTwin.CoreSim.Analysis.AnalysisRun.Rp2040Builder;
            RobotTwin.CoreSim.Analysis.AnalysisRun.Rp2040Builder = PicoBuilder(_dir);
            try
            {
                var s = new RobotTwin.CoreSim.Analysis.AnalysisSettings
                {
                    Preset = RobotTwin.CoreSim.Analysis.AnalysisPreset.Custom, Duration = 0.6, OutputRate = 1000, Firmware = true
                };
                var r = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(w, s);
                string serial = string.Join("\n", r.Serial.Select(l => $"[{l.Time:0.000}] {l.Board}: {l.Text}"));
                _out.WriteLine(serial);
                string led = w.Objects.Single(o => o.Name == "LED").Id;
                foreach (var c in r.Channels.Channels.Where(c => c.Name.Contains(led, StringComparison.Ordinal))) _out.WriteLine($"{c.Name}: max {c.Max():0.#####}");
                Assert.Contains(r.Serial, l => l.Text.Contains("Pico hazir", StringComparison.Ordinal));
                var pot = r.Serial.Select(l => System.Text.RegularExpressions.Regex.Match(l.Text, @"pot=\s*(\d+)")).First(m => m.Success);
                Assert.InRange(int.Parse(pot.Groups[1].Value), 2445, 2470);
                Assert.DoesNotContain(r.Events, e => e.Message.Contains("derlenemiyor", StringComparison.Ordinal) || e.Message.Contains("derlenemedi", StringComparison.Ordinal));
                // the LED's recorded current reaches what the live run measures while the PWM is on (4.9 mA)
                var current = r.Channels.Channels.Single(c => c.Name.StartsWith("dev/" + led + "/", StringComparison.Ordinal) && c.Name.EndsWith(":I", StringComparison.Ordinal));
                Assert.InRange(current.Max(), 0.004, 0.0075);
            }
            finally
            {
                RobotTwin.CoreSim.Analysis.AnalysisRun.Rp2040Builder = before;
            }
        }

        private const string PicoWBt = @"#include <SerialBT.h>
void setup() {
  Serial.begin(115200);
  SerialBT.setName(""PicoW Robot"");
  SerialBT.begin();
}
void loop() {
  while (SerialBT.available()) {
    char c = SerialBT.read();
    SerialBT.write((char)toupper(c));
  }
  delay(1);
}
";

        private const string EspBtMaster = @"#include <BluetoothSerial.h>
BluetoothSerial bt;
void setup() {
  Serial.begin(115200);
  bt.begin(""esp-master"", true);
  bool ok = bt.connect(""PicoW Robot"");
  bt.print(""merhaba\n"");
  String back = bt.readStringUntil('\n');
  Serial.printf(""BAGLANDI %d ESP aldi '%s'\n"", ok, back.c_str());
}
void loop() { delay(10); }
";

        /// <summary>
        /// [pico-w] A Pico W's Arduino-Pico SerialBT (Bluetooth Classic SPP on its CYW43439): an ESP32 master finds it by the name
        /// setName() gave, connects and what it sends comes back upper-cased, over the world's radio.
        /// </summary>
        [Esp32Fact]
        public void APicoWsSerialBtTalksToAnEsp32Master()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var pico = w.AddComponent(lib, Rp2040Parts.PicoWId, new WorldPose());
            pico.Firmware = new FirmwareSource { FileName = "bt.ino", Source = PicoWBt };
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = 1.0 });
            esp.Firmware = new FirmwareSource { FileName = "master.ino", Source = EspBtMaster };
            var options = new RunnerOptions
            {
                Rp2040Builder = PicoBuilder(_dir),
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, Path.Combine(_dir, "esp32"));
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var runner = new WorldRunner(w, options);
            for (int i = 0; i < 400; i++) runner.Step(0.01);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Contains("BAGLANDI 1 ESP aldi 'MERHABA'", text);
        }

        private const string WifiSketch = @"
#include <WiFi.h>
void setup() {
  Serial.begin(115200);
  pinMode(LED_BUILTIN, OUTPUT);
#if defined(ARDUINO_RASPBERRY_PI_PICO_W)
  Serial.println(""pico w"");
#endif
  WiFi.begin(""RoboTwin-Ev"", ""12345678"");
  unsigned long t0 = millis();
  while (WiFi.status() != WL_CONNECTED && millis() - t0 < 2000) delay(50);
  Serial.printf(""SONUC led=%d bagli=%d ip=%s mac=%s\n"", LED_BUILTIN, WiFi.status() == WL_CONNECTED, WiFi.localIP().toString().c_str(), WiFi.macAddress().c_str());
}
void loop() { digitalWrite(LED_BUILTIN, (millis() / 100) % 2); delay(10); }
";

        /// <summary>
        /// [pico-w] A Pico W and the world's modem: its sketch sees the Pico W's names (LED_BUILTIN 64, on the CYW43439's
        /// GPIO0), joins the network with WiFi.begin as an ESP32 would, under a Raspberry Pi address (28:CD:C1), lights its
        /// LED, and draws the CYW43439's current while the radio is up. The same sketch on a plain Pico finds no network: it
        /// has no radio.
        /// </summary>
        [Esp32Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void APicoWJoinsTheWorldsWifiAndAPicoCannot(bool wireless)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var pico = w.AddComponent(lib, wireless ? Rp2040Parts.PicoWId : Rp2040Parts.PicoId, new WorldPose());
            pico.Firmware = new FirmwareSource { FileName = "wifi.ino", Source = WifiSketch };
            w.AddComponent(lib, "wifi-router", new WorldPose { X = 3.0 });
            using var runner = new WorldRunner(w, new RunnerOptions { Rp2040Builder = PicoBuilder(_dir) });
            var led = runner.Compiled!.Circuit.Devices.OfType<Led>().Single(d => d.Id.EndsWith(".LED", StringComparison.Ordinal));
            var chip = runner.Compiled.Circuit.Devices.OfType<Esp32ChipLoad>().Single();
            double ledMax = 0, chipAfter = 0;
            for (int i = 0; i < 300; i++)
            {
                runner.Step(0.01);
                ledMax = Math.Max(ledMax, led.Current);
                if (i == 290) chipAfter = chip.Current;
            }

            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            _out.WriteLine($"LED {ledMax * 1000:0.00} mA, the chip's draw {chipAfter * 1000:0.0} mA");
            var m = System.Text.RegularExpressions.Regex.Match(text, @"SONUC led=(\d+) bagli=(\d) ip=(\S+) mac=(\S+)");
            Assert.True(m.Success, text);
            if (wireless)
            {
                Assert.Contains("pico w", text);
                Assert.Equal("64", m.Groups[1].Value);
                Assert.Equal("1", m.Groups[2].Value);
                Assert.StartsWith("192.168.", m.Groups[3].Value);
                Assert.StartsWith("28:CD:C1", m.Groups[4].Value, StringComparison.OrdinalIgnoreCase);
                Assert.InRange(ledMax, 0.0018, 0.0030);   // the LED on the CYW43439's GPIO0, through its resistor
                Assert.InRange(chipAfter, 0.025 + 0.035, 0.025 + 0.045);   // the RP2040's run current and the radio's
            }
            else
            {
                Assert.DoesNotContain("pico w", text);
                Assert.Equal("25", m.Groups[1].Value);
                Assert.Equal("0", m.Groups[2].Value);   // no CYW43439 on a Pico
                Assert.Equal("00:00:00:00:00:00", m.Groups[4].Value);   // and no address
                Assert.InRange(ledMax, 0.0018, 0.0030);
                Assert.InRange(chipAfter, 0.020, 0.030);
            }
        }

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
            if (Environment.GetEnvironmentVariable("RW_PICOW_WORLD_SAVE") is { Length: > 0 } saveW)
            {
                // [pico-w] a Pico W joining the world's modem
                var ww = new WorldDocument();
                var pw = ww.AddComponent(lib, Rp2040Parts.PicoWId, new WorldPose());
                pw.Name = "Pico W";
                pw.Firmware = new FirmwareSource { FileName = "wifi.ino", Source = WifiSketch };
                ww.AddComponent(lib, "wifi-router", new WorldPose { X = 0.4 });
                ww.Save(saveW);
            }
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

            var options = new RunnerOptions { Rp2040Builder = PicoBuilder(_dir) };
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
