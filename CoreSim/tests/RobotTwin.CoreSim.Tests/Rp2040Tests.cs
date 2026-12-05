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
                    Preset = RobotTwin.CoreSim.Analysis.AnalysisPreset.Custom, Duration = 0.6, OutputRate = 1170, Firmware = true   // not a divisor of the 5 kHz PWM: 1000 a second looked at one phase of it, on or off by luck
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

        private const string PicoWPeripheral = @"#include <BTstackLib.h>
#include <ble/att_server.h>
uint8_t level = 42;
uint16_t hLevel, hName;
hci_con_handle_t con = 0;
bool notifyOn = false;
int lengthAsks = 0;
void connected(BLEStatus s, BLEDevice* d) {
  if (s == BLE_STATUS_OK) { con = d->getHandle(); Serial.println(""PICO baglandi""); }
}
void disconnected(BLEDevice* d) { con = 0; notifyOn = false; }
uint16_t onRead(uint16_t h, uint8_t* buf, uint16_t size) {
  if (h != hLevel) return 0;
  if (!buf) { lengthAsks++; return 1; }
  buf[0] = level;
  Serial.printf(""PICO okundu %u boyut=%u uzunluk-sorusu=%d\n"", level, size, lengthAsks);
  return 1;
}
int onWrite(uint16_t h, uint8_t* buf, uint16_t size) {
  if (h == hLevel) { level = buf[0]; Serial.printf(""PICO yazildi %u\n"", level); }
  if (h == hLevel + 1) { notifyOn = buf[0] & 1; Serial.printf(""PICO cccd %u %u\n"", buf[0], buf[1]); }
  return 0;
}
void setup() {
  Serial.begin(115200);
  BTstack.setBLEDeviceConnectedCallback(connected);
  BTstack.setBLEDeviceDisconnectedCallback(disconnected);
  BTstack.setGATTCharacteristicRead(onRead);
  BTstack.setGATTCharacteristicWrite(onWrite);
  BTstack.addGATTService(new UUID(""B8E06067-62AD-41BA-9231-206AE80AB551""));
  hName = BTstack.addGATTCharacteristic(new UUID(""f897177b-aee8-4767-8ecc-cc694fd5fcef""), ATT_PROPERTY_READ, ""Pico W"");
  hLevel = BTstack.addGATTCharacteristicDynamic(new UUID(""f897177b-aee8-4767-8ecc-cc694fd5fce0""), ATT_PROPERTY_READ | ATT_PROPERTY_WRITE | ATT_PROPERTY_NOTIFY, 0);
  BTstack.setup(""PicoW BLE"");
  BTstack.startAdvertising();
}
unsigned long last = 0;
void loop() {
  BTstack.loop();
  if (notifyOn && con && millis() - last >= 100) {
    last = millis();
    level++;
    att_server_notify(con, hLevel, &level, 1);
  }
}
";

        private const string EspCentral = @"#include <BLEDevice.h>
#define SVC ""b8e06067-62ad-41ba-9231-206ae80ab551""
#define NAME ""f897177b-aee8-4767-8ecc-cc694fd5fcef""
#define LEVEL ""f897177b-aee8-4767-8ecc-cc694fd5fce0""
volatile int notes = 0, lastv = -1;
void onNotify(BLERemoteCharacteristic* c, uint8_t* d, size_t n, bool) { notes++; lastv = d[0]; }
void setup() {
  Serial.begin(115200);
  BLEDevice::init(""esp-central"");
  BLEScan* scan = BLEDevice::getScan();
  scan->setActiveScan(true);
  BLEScanResults found = scan->start(1, false);
  for (int i = 0; i < found.getCount(); i++) {
    BLEAdvertisedDevice d = found.getDevice(i);
    if (d.getName() != ""PicoW BLE"") continue;
    BLEClient* c = BLEDevice::createClient();
    bool ok = c->connect(&d);
    BLERemoteService* s = ok ? c->getService(SVC) : nullptr;
    BLERemoteCharacteristic* nm = s ? s->getCharacteristic(NAME) : nullptr;
    BLERemoteCharacteristic* lv = s ? s->getCharacteristic(LEVEL) : nullptr;
    String name = nm ? nm->readValue() : String(""-"");
    int v1 = lv ? lv->readUInt8() : -1;
    if (lv) lv->writeValue((uint8_t)7);
    delay(100);
    int v2 = lv ? lv->readUInt8() : -1;
    if (lv) lv->registerForNotify(onNotify);
    Serial.printf(""ESP ok=%d ad=%s v1=%d v2=%d\n"", ok, name.c_str(), v1, v2);
  }
}
void loop() { delay(250); Serial.printf(""notes=%d last=%d\n"", notes, lastv); }
";

        /// <summary>
        /// [pico-w] A Pico W as a BLE peripheral with Arduino-Pico's BTstackLib: an ESP32 central finds it by the name setup()
        /// advertises, reads its fixed characteristic as it is and its dynamic one through the read callback (asked first for
        /// the length, then with MTU − 1 = 22 bytes), writes it through the write callback, and its subscription arrives as a
        /// write of {1, 0} to the CCCD (the value's handle + 1); att_server_notify() then reaches the ESP32.
        /// </summary>
        [Esp32Fact]
        public void APicoWsBtstackPeripheralServesAnEsp32Central()
        {
            string text = RunPicoAndEsp(PicoWPeripheral, EspCentral, 300);
            Assert.Contains("PICO baglandi", text);
            Assert.Contains("ESP ok=1 ad=Pico W v1=42 v2=7", text);
            {
                var size = System.Text.RegularExpressions.Regex.Match(text, @"PICO okundu \d+ boyut=(\d+)");   // [d21-1b] MTU 23 less the opcode
                if (size.Success)
                {
                    int n = int.Parse(size.Groups[1].Value);
                    ValidationRecord.Cells("el.ble-read", ValidationRecord.Cell.Of("22 bayt", "22 bytes"), ValidationRecord.Text("{0} bayt", "{0} bytes", ValidationRecord.Num(n, "0")),
                        ValidationRecord.Text("{0}", "{0}", ValidationRecord.Num(n - 22, "+0")), ValidationRecord.Cell.Of("—"));
                }
            }

            Assert.Contains("PICO okundu 42 boyut=22 uzunluk-sorusu=1", text);
            Assert.Contains("PICO yazildi 7", text);
            Assert.Contains("PICO cccd 1 0", text);
            var last = text.Split('\n').Last(l => l.StartsWith("notes=", StringComparison.Ordinal));
            int notes = int.Parse(last.Split(' ')[0].Substring(6));
            int value = int.Parse(last.Split(' ')[1].Substring(5).Trim());
            Assert.True(notes >= 5, last);
            Assert.True(value > 7, last);
        }

        private const string PicoWCentral = @"#include <BTstackLib.h>
UUID svcUuid(""4fafc201-1fb5-459e-8fcc-c5c9c331914b"");
UUID chrUuid(""beb5483e-36e1-4688-b7f5-ea07361b26a8"");
BLEDevice dev;
BLEService svc;
BLECharacteristic chr;
bool haveSvc = false, haveChr = false, found = false;
volatile int notes = 0;
int lastv = -1;
unsigned long tConn = 0, tStep = 0;
void onAdv(BLEAdvertisement* a) {
  if (found || !a->containsService(&svcUuid)) return;
  found = true;
  Serial.printf(""PICO buldu %s\n"", a->getBdAddr()->getAddressString());
  BTstack.bleStopScanning();
  BTstack.bleConnect(a, 10000);
}
void onConn(BLEStatus s, BLEDevice* d) {
  if (s != BLE_STATUS_OK) { Serial.printf(""PICO baglanamadi %d\n"", s); return; }
  dev = *d;
  tConn = millis();
  int r = dev.discoverGATTServices();
  int r2 = dev.discoverGATTServices();
  Serial.printf(""PICO baglandi kesif=%d ikinci=%d\n"", r, r2);
}
void onSvc(BLEStatus s, BLEDevice* d, BLEService* sv) {
  if (s == BLE_STATUS_OK) {
    Serial.printf(""PICO servis %s\n"", sv->getUUID()->getUuidString());
    if (sv->matches(&svcUuid)) { svc = *sv; haveSvc = true; }
  } else if (s == BLE_STATUS_DONE) {
    Serial.printf(""PICO servisler bitti %lu ms\n"", millis() - tConn);
    tStep = millis();
    if (haveSvc) d->discoverCharacteristicsForService(&svc);
  }
}
void onChr(BLEStatus s, BLEDevice* d, BLECharacteristic* c) {
  if (s == BLE_STATUS_OK) {
    if (c->matches(&chrUuid)) { chr = *c; haveChr = true; Serial.printf(""PICO ozellik props=%02x\n"", c->getCharacteristic()->properties); }
  } else if (s == BLE_STATUS_DONE) {
    Serial.printf(""PICO ozellikler bitti %lu ms\n"", millis() - tStep);
    tStep = millis();
    if (haveChr) d->subscribeForNotifications(&chr);
  }
}
void onSub(BLEStatus s, BLEDevice* d) {
  Serial.printf(""PICO abone %d %lu ms\n"", s, millis() - tStep);
  d->readCharacteristic(&chr);
}
void onRead(BLEStatus s, BLEDevice* d, uint8_t* v, uint16_t n) {
  int x = 0;
  memcpy(&x, v, n < 4 ? n : 4);
  int w = d->writeCharacteristic(&chr, (uint8_t*)""x"", 1);
  Serial.printf(""PICO okudu %d (%u bayt) yazma=%d\n"", x, n, w);
}
void onWritten(BLEStatus s, BLEDevice* d) { Serial.printf(""PICO yazildi-cb %d\n"", s); }
void onNote(BLEDevice* d, uint16_t h, uint8_t* v, uint16_t n) { notes++; memcpy(&lastv, v, 4); }
void setup() {
  Serial.begin(115200);
  BTstack.setBLEAdvertisementCallback(onAdv);
  BTstack.setBLEDeviceConnectedCallback(onConn);
  BTstack.setGATTServiceDiscoveredCallback(onSvc);
  BTstack.setGATTCharacteristicDiscoveredCallback(onChr);
  BTstack.setGATTCharacteristicSubscribedCallback(onSub);
  BTstack.setGATTCharacteristicReadCallback(onRead);
  BTstack.setGATTCharacteristicWrittenCallback(onWritten);
  BTstack.setGATTCharacteristicNotificationCallback(onNote);
  BTstack.setup();
  BTstack.bleStartScanning();
}
unsigned long lastPrint = 0;
void loop() {
  BTstack.loop();
  if (millis() - lastPrint >= 250) { lastPrint = millis(); Serial.printf(""notes=%d last=%d\n"", notes, lastv); }
}
";

        /// <summary>
        /// [pico-w] A Pico W as a BLE central with BTstackLib: scanning actively (a 30 ms window every 300 ms) it finds an
        /// ESP32 server by the service its advertisement carries, connects, and BTstack's GATT client does one thing at a time
        /// (a second request returns GATT_CLIENT_IN_WRONG_STATE, 149). The services take the MTU exchange, one response for
        /// the 128-bit service and a last request (3 × 15 ms); the characteristics two (2 × 15 ms), the subscription two (the
        /// CCCD found, then written). A value is reported while the client is still busy, so a write from the read callback
        /// is refused (149) and the read's completion then reaches the written callback, as the library's own example sees it.
        /// The ESP32's notifications arrive.
        /// </summary>
        [Esp32Fact]
        public void APicoWsBtstackCentralFindsAnEsp32ServerAndSubscribes()
        {
            string text = RunPicoAndEsp(PicoWCentral, Esp32RadioFixture.BleServer, 400);
            Assert.Contains("PICO buldu", text);
            Assert.Contains("PICO baglandi kesif=0 ikinci=149", text);
            Assert.Contains("PICO servis 4FAFC201-1FB5-459E-8FCC-C5C9C331914B", text);
            Assert.Contains("PICO ozellik props=12", text);   // READ | NOTIFY
            {
                double services = Ms(text, "PICO servisler bitti "), chars = Ms(text, "PICO ozellikler bitti "), sub = Ms(text, "PICO abone 0 ");   // [d21-1b]
                ValidationRecord.Cells("el.ble-services", ValidationRecord.Cell.Of("45 ms"), new ValidationRecord.Cell(services, "0", "ms"),
                    ValidationRecord.Text("{0} ms (2 ms'lik bağlam adımı)", "{0} ms (the 2 ms context step)", ValidationRecord.Num(services - 45, "+0")), new ValidationRecord.Cell((services / 45 - 1) * 100, "+0.0", "", true));
                double off = Math.Abs(chars - 30) > Math.Abs(sub - 30) ? chars - 30 : sub - 30;
                ValidationRecord.Cells("el.ble-characteristic", ValidationRecord.Cell.Of("30 ms, 30 ms"),
                    ValidationRecord.Text("{0} ms, {1} ms", "{0} ms, {1} ms", ValidationRecord.Num(chars, "0"), ValidationRecord.Num(sub, "0")),
                    ValidationRecord.Text("{0} ms", "{0} ms", ValidationRecord.Num(off, "+0")), new ValidationRecord.Cell(off / 30 * 100, "+0", "", true));
            }

            Assert.InRange(Ms(text, "PICO servisler bitti "), 44, 54);
            Assert.InRange(Ms(text, "PICO ozellikler bitti "), 29, 36);
            Assert.Contains("PICO abone 0", text);
            Assert.InRange(Ms(text, "PICO abone 0 "), 29, 36);
            var read = text.Split('\n').First(l => l.StartsWith("PICO okudu ", StringComparison.Ordinal));
            Assert.Contains("(4 bayt) yazma=149", read);
            Assert.True(int.Parse(read.Split(' ')[2]) >= 100, read);
            Assert.Contains("PICO yazildi-cb 0", text);
            var last = text.Split('\n').Last(l => l.StartsWith("notes=", StringComparison.Ordinal));
            Assert.True(int.Parse(last.Split(' ')[0].Substring(6)) >= 5, last);
        }

        private static int Ms(string text, string prefix)
        {
            var line = text.Split('\n').First(l => l.StartsWith(prefix, StringComparison.Ordinal));
            return int.Parse(line.Substring(prefix.Length).Split(' ')[0]);
        }

        private string RunPicoAndEsp(string picoSketch, string espSketch, int steps)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var pico = w.AddComponent(lib, Rp2040Parts.PicoWId, new WorldPose());
            pico.Firmware = new FirmwareSource { FileName = "pico.ino", Source = picoSketch };
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = 1.0 });
            esp.Firmware = new FirmwareSource { FileName = "esp.ino", Source = espSketch };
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
            for (int i = 0; i < steps; i++) runner.Step(0.01);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            var serial = runner.ReadSerial(null, false);
            foreach (var kv in serial) _out.WriteLine($"--- {kv.Key}{Environment.NewLine}{kv.Value}");
            return string.Concat(serial.Values).Replace("\r", "");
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
