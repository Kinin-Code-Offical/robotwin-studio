using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>ESP32 sketches talk to wired SPI devices, and the task watchdog really fires.</summary>
    [Trait("Category", "Firmware")]
    public class Esp32SpiWdtTests
    {
        private readonly ITestOutputHelper _out;

        public Esp32SpiWdtTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private string Run(WorldDocument w, WorldObject esp, string sketch, double seconds)
        {
            esp.Firmware = new FirmwareSource { FileName = "test.ino", Source = sketch };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-spi-" + Guid.NewGuid().ToString("N").Substring(0, 8));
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
            runner.Step(seconds);
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            _out.WriteLine(text);
            return text;
        }

        private static void Wire(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb) =>
            w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb });

        [Esp32Fact]
        public void Mcp3008ReadsTheCircuitVoltagesOverSpi()
        {
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            var adc = w.AddComponent(Lib, "mcp3008", new WorldPose { X = 0.1 });
            Wire(w, esp, "3V3", adc, "VDD");
            Wire(w, esp, "3V3", adc, "VREF");
            Wire(w, esp, "GND1", adc, "AGND");
            Wire(w, esp, "GND2", adc, "DGND");
            Wire(w, esp, "IO18", adc, "CLK");
            Wire(w, esp, "IO23", adc, "DIN");
            Wire(w, esp, "IO19", adc, "DOUT");
            Wire(w, esp, "IO5", adc, "CS");
            Wire(w, esp, "3V3", adc, "CH0");
            Wire(w, esp, "GND3", adc, "CH1");
            Wire(w, esp, "IO25", adc, "CH2");   // the ESP32's own DAC output
            CheckReadings(Run(w, esp, ReadAdc, 0.6));
        }

        private const string ReadAdc = @"
#include <SPI.h>
int readCh(int ch) {
  digitalWrite(5, LOW);
  SPI.transfer(0x01);
  uint8_t hi = SPI.transfer(0x80 | (ch << 4));
  uint8_t lo = SPI.transfer(0x00);
  digitalWrite(5, HIGH);
  return ((hi & 0x03) << 8) | lo;
}
void setup() {
  Serial.begin(115200);
  pinMode(5, OUTPUT); digitalWrite(5, HIGH);
  dacWrite(25, 128);
  SPI.begin();
  SPI.beginTransaction(SPISettings(1000000, MSBFIRST, SPI_MODE0));
  delay(20);
  Serial.printf(""ch0=%d ch1=%d ch2=%d\n"", readCh(0), readCh(1), readCh(2));
  SPI.endTransaction();
  SPI.beginTransaction(SPISettings(8000000, MSBFIRST, SPI_MODE0));
  Serial.printf(""fast ch0=%d\n"", readCh(0));
  SPI.endTransaction();
}
void loop() { delay(100); }
";

        private static void CheckReadings(string text)
        {
            var line = text.Split('\n').First(l => l.StartsWith("ch0=", StringComparison.Ordinal));
            int Val(string key) => int.Parse(line.Split(key + "=")[1].Split(' ')[0].Trim());
            Assert.InRange(Val("ch0"), 1015, 1023);     // CH0 = VREF
            Assert.InRange(Val("ch1"), 0, 3);           // grounded
            Assert.InRange(Val("ch2"), 470, 560);       // DAC 128/255 × 3.3 V ≈ 1.65 V → ≈ 512
            // 8 MHz is above the MCP3008's 3.6 MHz limit (even less at 3.3 V): the reading is garbage.
            int fast = int.Parse(text.Split("fast ch0=")[1].Split('\n')[0].Trim());
            Assert.NotEqual(Val("ch0"), fast);
        }

        /// <summary>
        /// The same converter in a schematic without a world: its board had no SPI devices there, every byte read 0xFF. And
        /// what the fast mode says of the wiring (a clock the converter cannot follow) is an event, in both languages.
        /// </summary>
        [Esp32Fact]
        public void ACircuitsBoardReachesItsSpiDevicesAndTellsWhatIsWrong()
        {
            var sch = new Schematic { Title = "ADC" };
            var esp = sch.AddPart(Lib, Esp32Parts.DevKitCId, new GridPoint(0, 0));
            var adc = sch.AddPart(Lib, "mcp3008", new GridPoint(60, 0));
            void Label(SchematicPart part, string pin, string net)
            {
                var at = Lib.Get(part.PartId).FindPin(pin)!;
                sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(at.X, at.Y) });
            }

            foreach (var (net, board, chip) in new[]
                     {
                         ("V3", "3V3", "VDD VREF CH0"), ("GND", "GND1", "AGND DGND CH1"), ("SCK", "IO18", "CLK"), ("MOSI", "IO23", "DIN"),
                         ("MISO", "IO19", "DOUT"), ("CS", "IO5", "CS"), ("DAC", "IO25", "CH2")
                     })
            {
                Label(esp, board, net);
                foreach (string pin in chip.Split(' ')) Label(adc, pin, net);
            }

            var package = new ProjectPackage();
            package.Firmware.Add(new FirmwareSource { BoardRefDes = esp.RefDes, FileName = "adc.ino", Source = ReadAdc });
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-spi-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            using var runner = new CircuitRunner(sch, package, new RunnerOptions { Esp32Builder = Esp32SketchCache.Builder(dir) });
            runner.Step(0.6);
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            var events = runner.DrainEvents();
            foreach (var e in events) _out.WriteLine($"[{e.Time:0.000}] {e.Source} {e.Kind} {e.Code}: {e.English ?? e.Message}");
            CheckReadings(text);
            Assert.Contains(events, e => e.Code == EventCodes.DeviceAttached && e.English!.Contains("connected to the SPI bus"));
            Assert.Contains(events, e => e.Code == EventCodes.FirmwareLog && e.Kind == RunnerEventKind.Warning && e.English!.Contains("SPI clock 8 MHz, the device's limit is"));
        }

        [Esp32Fact]
        public void Bmp280OverSpiReturnsItsIdAndTheAirPressureAtItsHeight()
        {
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.IsStatic = true;
            var baro = w.AddComponent(Lib, "bmp280", new WorldPose { X = 0.1, Z = 100 });
            baro.IsStatic = true;   // on a 100 m mast
            Wire(w, esp, "3V3", baro, "VCC");
            Wire(w, esp, "GND1", baro, "GND");
            Wire(w, esp, "IO18", baro, "SCL");
            Wire(w, esp, "IO23", baro, "SDA");
            Wire(w, esp, "IO19", baro, "SDO");
            Wire(w, esp, "IO5", baro, "CSB");
            const string sketch = @"
#include <SPI.h>
uint8_t rd(int cs, uint8_t reg) { digitalWrite(cs, LOW); SPI.transfer(reg | 0x80); uint8_t v = SPI.transfer(0); digitalWrite(cs, HIGH); return v; }
void wr(uint8_t reg, uint8_t v) { digitalWrite(5, LOW); SPI.transfer(reg & 0x7F); SPI.transfer(v); digitalWrite(5, HIGH); }
uint16_t u16(uint8_t r) { return rd(5, r) | (rd(5, r + 1) << 8); }
int16_t s16(uint8_t r) { return (int16_t)u16(r); }
void setup() {
  Serial.begin(115200);
  pinMode(5, OUTPUT); digitalWrite(5, HIGH);
  pinMode(4, OUTPUT); digitalWrite(4, HIGH);
  SPI.begin();
  SPI.beginTransaction(SPISettings(4000000, MSBFIRST, SPI_MODE0));
  Serial.printf(""id=0x%02X wrongcs=0x%02X\n"", rd(5, 0xD0), rd(4, 0xD0));
  uint16_t T1 = u16(0x88); int16_t T2 = s16(0x8A), T3 = s16(0x8C);
  uint16_t P1 = u16(0x8E); int16_t P2 = s16(0x90), P3 = s16(0x92), P4 = s16(0x94), P5 = s16(0x96), P6 = s16(0x98), P7 = s16(0x9A), P8 = s16(0x9C), P9 = s16(0x9E);
  wr(0xF4, (5 << 5) | (5 << 2) | 1);   // forced, x16 / x16: 65.5 ms, 75.4 ms at most
  delay(80);
  int32_t adcP = ((int32_t)rd(5, 0xF7) << 12) | ((int32_t)rd(5, 0xF8) << 4) | (rd(5, 0xF9) >> 4);
  int32_t adcT = ((int32_t)rd(5, 0xFA) << 12) | ((int32_t)rd(5, 0xFB) << 4) | (rd(5, 0xFC) >> 4);
  int32_t v1 = ((((adcT >> 3) - ((int32_t)T1 << 1))) * ((int32_t)T2)) >> 11;
  int32_t v2 = (((((adcT >> 4) - ((int32_t)T1)) * ((adcT >> 4) - ((int32_t)T1))) >> 12) * ((int32_t)T3)) >> 14;
  int32_t tfine = v1 + v2;
  int64_t a = ((int64_t)tfine) - 128000, b = a * a * (int64_t)P6;
  b = b + ((a * (int64_t)P5) << 17); b = b + (((int64_t)P4) << 35);
  a = ((a * a * (int64_t)P3) >> 8) + ((a * (int64_t)P2) << 12);
  a = (((((int64_t)1) << 47) + a)) * ((int64_t)P1) >> 33;
  int64_t p = 1048576 - adcP; p = (((p << 31) - b) * 3125) / a;
  a = (((int64_t)P9) * (p >> 13) * (p >> 13)) >> 25; b = (((int64_t)P8) * p) >> 19;
  p = ((p + a + b) >> 8) + (((int64_t)P7) << 4);
  Serial.printf(""T=%ld P=%ld\n"", (long)((tfine * 5 + 128) >> 8), (long)(p / 256));
}
void loop() { delay(100); }
";
            string text = Run(w, esp, sketch, 0.5);
            Assert.Contains("id=0x58", text);
            Assert.Contains("wrongcs=0xFF", text);   // CS on an unwired pin: nothing answers, MISO floats high
            var line = text.Split('\n').First(l => l.StartsWith("T=", StringComparison.Ordinal));
            double t = int.Parse(line.Split("T=")[1].Split(' ')[0]) / 100.0;
            double p = int.Parse(line.Split("P=")[1].Trim());
            double expected = Bmp280.PressureAt(100);
            _out.WriteLine($"T {t} °C, P {p} Pa, ISA at 100 m {expected:0} Pa");
            Assert.InRange(t, w.Environment.AmbientC - 0.1, w.Environment.AmbientC + 0.1);
            Assert.InRange(p, expected - 8, expected + 8);
        }

        [Esp32Fact]
        public void FastLedLightsTheWiredStripInTheFastMode()
        {
            // [esp32fast] FastLED on its PC platform with the simulation's RMT (Esp32FastLedOverlay). The library is not in
            // the repository: RW_FASTLED_LIBROOT names a folder holding FastLED (as an Arduino libraries folder does).
            // FastLED 3.10 and later are left to the hardware-compatible mode: the test needs a 3.9 (3.9.13 tested).
            string? root = Environment.GetEnvironmentVariable("RW_FASTLED_LIBROOT");
            if (root == null || !Directory.Exists(Path.Combine(root, "FastLED"))) return;
            if (Esp32FastLedOverlay.LibraryVersion(Path.Combine(root, "FastLED")) is { } v && v >= new Version(3, 10)) return;
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            var eight = w.AddComponent(Lib, "ws2812-strip", new WorldPose { X = 0.1 });
            Wire(w, esp, "5V", eight, "VDD");
            Wire(w, esp, "GND1", eight, "GND");
            Wire(w, esp, "IO5", eight, "DIN");
            esp.Firmware = new FirmwareSource
            {
                FileName = "fastled.ino",
                Source = @"
#include <FastLED.h>
CRGB leds[8];
void setup() {
  Serial.begin(115200);
  pinMode(2, OUTPUT);   // the HAL's pin numbers stay the HAL's with FastLED in the build
  FastLED.addLeds<WS2812B, 5, GRB>(leds, 8);
  leds[0] = CRGB(255, 0, 0);
  leds[1] = CRGB(0, 255, 0);
  leds[7] = CRGB::Blue;
  FastLED.show();
  Serial.printf(""shown\n"");
}
void loop() {
  delay(100);
  if (millis() < 1500) return;
  FastLED.setBrightness(50);
  fill_solid(leds + 2, 3, CRGB(200, 100, 0));
  FastLED.show();
}
"
            };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-fastled-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var compiler = new Esp32SketchCompiler();
                    compiler.LibraryRoots.Add(root);
                    var build = compiler.Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var runner = new WorldRunner(w, options);
            runner.Step(1.0);
            var strip = runner.Compiled!.Circuit.Devices.OfType<Ws2812Load>().Single();
            _out.WriteLine(string.Concat(runner.ReadSerial(null, false).Values));
            var c = strip.Strip.Colors;
            Assert.Equal(((byte)255, (byte)0, (byte)0), c[0]);
            Assert.Equal(((byte)0, (byte)255, (byte)0), c[1]);
            Assert.Equal(((byte)0, (byte)0, (byte)0), c[2]);
            Assert.Equal(((byte)0, (byte)0, (byte)255), c[7]);

            runner.Step(1.0);   // brightness 50/255: the three filled LEDs at about a fifth of (200, 100, 0), FastLED's dithering aside
            _out.WriteLine($"dimmed {c[3]}, first {c[0]}");
            Assert.InRange(c[3].R, 36, 42);
            Assert.InRange(c[3].G, 17, 22);
            Assert.True(c[0].R < 60);
        }

        [Esp32Fact]
        public void WiFiManagerConnectsWithTheSavedNetworkInTheFastMode()
        {
            // [wifimgr] WiFiManager in the fast mode (esp_wifi.h, network events, Update.h, uploads): with a network saved, as
            // NVS would hold it, autoConnect joins it without opening its portal. RW_WIFIMANAGER_LIBROOT names a folder
            // holding WiFiManager (2.0.17 tested); the library is not in the repository.
            string? root = Environment.GetEnvironmentVariable("RW_WIFIMANAGER_LIBROOT");
            if (root == null || !Directory.Exists(Path.Combine(root, "WiFiManager"))) return;
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource
            {
                FileName = "wm.ino",
                Source = @"
#include <WiFiManager.h>
WiFiManager wm;
volatile int disconnects = 0, gotIp = 0;
void setup() {
  Serial.begin(115200);
  WiFi.onEvent([](WiFiEvent_t e, WiFiEventInfo_t info) { if (e == ARDUINO_EVENT_WIFI_STA_GOT_IP) gotIp++; });
  WiFi.mode(WIFI_STA);
  WiFi.begin(""Ev"", ""sifre123"", 0, nullptr, false);   // stored, not joined: what NVS holds after a reset
  wifi_config_t conf;
  esp_wifi_get_config(WIFI_IF_STA, &conf);
  Serial.printf(""saved=%s\n"", (const char*)conf.sta.ssid);
  wm.setDebugOutput(false);
  wm.setConnectTimeout(10);
  wm.setConfigPortalTimeout(5);
  bool ok = wm.autoConnect(""RW-Kurulum"");
  delay(50);
  Serial.printf(""SONUC ok=%d ssid=%s gotip=%d\n"", ok, WiFi.SSID().c_str(), gotIp);
}
void loop() { delay(100); }
"
            };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-wm-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var compiler = new Esp32SketchCompiler();
                    compiler.LibraryRoots.Add(root);
                    var build = compiler.Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var runner = new WorldRunner(w, options);
            runner.Step(4.0);
            string serial = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(serial);
            Assert.Contains("saved=Ev", serial);
            Assert.Contains("SONUC ok=1 ssid=Ev gotip=1", serial);
        }

        [Esp32Fact]
        public void PreferencesEepromAndTheSavedNetworkOutliveARestart()
        {
            // [nvs] The fast mode's flash (Esp32CoSimulation.Flash): a boot counter in Preferences, a byte committed to EEPROM
            // and the Wi-Fi network begin() saved are there again after ESP.restart(); NVS's type rule holds (an int read
            // as a float gives the default).
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource
            {
                FileName = "nvs.ino",
                Source = @"
#include <Preferences.h>
#include <EEPROM.h>
#include <WiFi.h>
#include <esp_wifi.h>
Preferences p;
void setup() {
  Serial.begin(115200);
  p.begin(""app"", false);
  int boots = p.getInt(""boots"", 0) + 1;
  p.putInt(""boots"", boots);
  EEPROM.begin(16);
  int before = EEPROM.read(0);
  EEPROM.write(0, boots);
  EEPROM.write(1, 99);
  if (boots == 1) EEPROM.commit();     // byte 1 committed once; byte 0 every boot but the second
  else if (boots == 3) EEPROM.commit();
  WiFi.mode(WIFI_STA);
  if (boots == 1) WiFi.begin(""Ev"", ""sifre123"");
  wifi_config_t conf;
  esp_wifi_get_config(WIFI_IF_STA, &conf);
  Serial.printf(""boot=%d eeprom=%d type=%d asfloat=%d saved=%s long=%d\n"", boots, before, (int)p.getType(""boots""), (int)p.getFloat(""boots"", -1),
                (const char*)conf.sta.ssid, (int)p.putInt(""bir-cok-uzun-anahtar"", 1));
  p.end();
  if (boots < 3) { delay(50); ESP.restart(); }
}
void loop() { delay(100); }
"
            };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-nvs-" + Guid.NewGuid().ToString("N").Substring(0, 8));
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
            runner.Step(2.0);
            string serial = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(serial);
            // boot 2 sees boot 1's commit; boot 3 sees it too (boot 2 committed nothing); a 20-character key is refused
            Assert.Contains("boot=1 eeprom=255 type=4 asfloat=-1 saved=Ev long=0", serial);
            Assert.Contains("boot=2 eeprom=1 type=4 asfloat=-1 saved=Ev long=0", serial);
            Assert.Contains("boot=3 eeprom=1 type=4 asfloat=-1 saved=Ev long=0", serial);
        }

        [Esp32Fact]
        public void LittleFsKeepsItsFilesAndFoldersAcrossARestart()
        {
            // [fs] LittleFS in the fast mode, on the board's flash: a fresh partition does not mount until it is formatted,
            // a file needs its folder, append adds, the directory lists, a counter file outlives ESP.restart(), and SPIFFS
            // does not mount the partition LittleFS formatted.
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource
            {
                FileName = "fs.ino",
                Source = @"
#include <LittleFS.h>
#include <SPIFFS.h>
void setup() {
  Serial.begin(115200);
  bool plain = LittleFS.begin(false);
  bool mounted = plain || LittleFS.begin(true);
  File f0 = LittleFS.open(""/cfg/a.txt"", ""w"");
  bool noDir = !f0;
  f0.close();
  LittleFS.mkdir(""/cfg"");
  File f = LittleFS.open(""/cfg/a.txt"", ""w"");
  f.print(""merhaba"");
  f.close();
  File g = LittleFS.open(""/cfg/a.txt"", ""a"");
  g.print("" dunya"");
  g.close();
  File r = LittleFS.open(""/cfg/a.txt"");
  String text = r.readString();
  unsigned size = r.size();
  r.close();
  int boots = 0;
  if (LittleFS.exists(""/boots"")) { File b = LittleFS.open(""/boots""); boots = b.readString().toInt(); b.close(); }
  boots++;
  File b = LittleFS.open(""/boots"", ""w"");
  b.print(boots);
  b.close();
  File root = LittleFS.open(""/"");
  int entries = 0;
  for (File e = root.openNextFile(); e; e = root.openNextFile()) entries++;
  bool missing = !LittleFS.open(""/yok.txt"");
  bool spiffs = SPIFFS.begin(false);
  Serial.printf(""plain=%d mounted=%d nodir=%d text=%s size=%u boots=%d entries=%d missing=%d spiffs=%d\n"", plain, mounted, noDir, text.c_str(), size, boots, entries, missing, spiffs);
  if (boots < 2) { delay(50); ESP.restart(); }
}
void loop() { delay(100); }
"
            };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-fs-" + Guid.NewGuid().ToString("N").Substring(0, 8));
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
            runner.Step(5.0);   // readString() waits its stream timeout (1 s) at the end of a file, as the core's does
            string serial = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(serial);
            Assert.Contains("plain=0 mounted=1 nodir=1 text=merhaba dunya size=13 boots=1 entries=2 missing=1 spiffs=0", serial);
            Assert.Contains("plain=1 mounted=1 nodir=0 text=merhaba dunya size=13 boots=2 entries=2 missing=1 spiffs=0", serial);
        }

        [Esp32Fact]
        public void NeoPixelLibraryAndRgbLedWriteLightTheWiredStrips()
        {
            // [neopixel] The fast mode: Adafruit_NeoPixel on an 8-LED strip at IO5, rgbLedWrite on a single LED at IO18.
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            var eight = w.AddComponent(Lib, "ws2812-strip", new WorldPose { X = 0.1 });
            var one = w.AddComponent(Lib, "ws2812-strip", new WorldPose { X = 0.2 });
            one.Parameters["count"] = "1";
            Wire(w, esp, "5V", eight, "VDD");
            Wire(w, esp, "GND1", eight, "GND");
            Wire(w, esp, "IO5", eight, "DIN");
            Wire(w, esp, "5V", one, "VDD");
            Wire(w, esp, "GND2", one, "GND");
            Wire(w, esp, "IO18", one, "DIN");
            esp.Firmware = new FirmwareSource
            {
                FileName = "neo.ino",
                Source = @"
#include <Adafruit_NeoPixel.h>
Adafruit_NeoPixel strip(8, 5, NEO_GRB + NEO_KHZ800);
void setup() {
  Serial.begin(115200);
  strip.begin();
  strip.setPixelColor(0, strip.Color(255, 0, 0));
  strip.setPixelColor(1, 0, 255, 0);
  strip.setPixelColor(7, 0x0000FF);
  strip.show();
  rgbLedWrite(18, 10, 20, 30);
  Serial.printf(""shown %u\n"", strip.getPixelColor(1) == strip.Color(0, 255, 0));
}
void loop() {
  delay(100);
  if (millis() < 1500) return;
  strip.setBrightness(50);
  strip.fill(strip.Color(200, 100, 0), 2, 3);
  strip.show();
}
"
            };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-neo-" + Guid.NewGuid().ToString("N").Substring(0, 8));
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
            runner.Step(1.0);
            var strips = runner.Compiled!.Circuit.Devices.OfType<Ws2812Load>().OrderByDescending(s => s.Strip.Count).ToList();
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            _out.WriteLine(string.Concat(runner.ReadSerial(null, false).Values));
            Assert.Equal(2, strips.Count);
            var c8 = strips[0].Strip.Colors;
            Assert.Equal(((byte)255, (byte)0, (byte)0), c8[0]);
            Assert.Equal(((byte)0, (byte)255, (byte)0), c8[1]);
            Assert.Equal(((byte)0, (byte)0, (byte)0), c8[2]);
            Assert.Equal(((byte)0, (byte)0, (byte)255), c8[7]);
            Assert.Equal(((byte)10, (byte)20, (byte)30), strips[1].Strip.Colors[0]);
            double litCurrent = strips[0].Strip.SupplyCurrent;
            Assert.InRange(litCurrent, 0.067, 0.069);   // 8 × 1 mA idle + three full channels × 20 mA

            runner.Step(1.0);   // dimmed to 50/255: the three filled LEDs at about a fifth of (200, 100, 0)
            Assert.Equal(((byte)39, (byte)19, (byte)0), c8[3]);
            Assert.True(strips[0].Strip.Colors[0].R < 60);
        }

        [Esp32Fact]
        public void TaskWatchdogRebootsAStarvedTaskWithResetReasonTaskWdt()
        {
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            const string sketch = @"
#include <esp_task_wdt.h>
int n = 0;
void setup() {
  Serial.begin(115200);
  Serial.printf(""boot reason=%d\n"", (int)esp_reset_reason());
  esp_task_wdt_config_t c = { 1000, 0, true };
  Serial.printf(""init=0x%x\n"", (int)esp_task_wdt_init(&c));
  Serial.printf(""reconf=0x%x add=0x%x\n"", (int)esp_task_wdt_reconfigure(&c), (int)esp_task_wdt_add(NULL));
}
void loop() {
  if (n++ < 4) { esp_task_wdt_reset(); delay(300); }
  else { delay(50); }   // stops feeding: the watchdog must fire ~1 s later
}
";
            string text = Run(w, esp, sketch, 4.0);
            Assert.Contains("boot reason=1", text);
            Assert.Contains("init=0x103", text);     // already running since boot (IDF 5)
            Assert.Contains("reconf=0x0 add=0x0", text);
            Assert.Contains("task_wdt: Task watchdog got triggered", text);
            Assert.Contains(" - loopTask (CPU 1)", text);
            Assert.Contains("boot reason=6", text);  // ESP_RST_TASK_WDT after the reboot
        }
    }
}
