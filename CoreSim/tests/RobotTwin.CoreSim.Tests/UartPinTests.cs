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
    /// [uart-pins] The boards' UARTs on their pins: what a sketch writes to Serial1/Serial2 goes out on its TX pad bit by bit
    /// at its baud rate and frame, across the wires of the circuit, and is decoded on the other side's RX pad bit by bit,
    /// as two chips' UARTs do. A wire to itself loops it back; an ESP32 and a Pico talk across two crossed wires.
    /// </summary>
    public class UartPinTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "robotwin-uart-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public UartPinTests(ITestOutputHelper output) => _out = output;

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

        private RunnerOptions Options() => new RunnerOptions
        {
            Esp32Builder = src =>
            {
                var build = new Esp32SketchCompiler().Compile(src, Path.Combine(_dir, "esp32"));
                Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                return build.DllPath;
            },
            Rp2040Builder = src =>
            {
                var build = new Esp32SketchCompiler { Target = "rp2040" }.Compile(src, Path.Combine(_dir, "rp2040"));
                Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                return build.DllPath;
            }
        };

        private static void Wire(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb) =>
            w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = a.Id, Pin = pa }, B = new CableEnd { ObjectId = b.Id, Pin = pb } });

        private const string Loopback = @"
void setup() {
  Serial.begin(115200);
  Serial2.begin(9600, SERIAL_8N1, 16, 17);
  delay(20);
  unsigned long t0 = micros();
  Serial2.print(""merhaba\n"");
  String back = Serial2.readStringUntil('\n');
  Serial.printf(""SONUC '%s' %lu us\n"", back.c_str(), micros() - t0);
}
void loop() { delay(10); }
";

        /// <summary>IO17 (TX2) wired to IO16 (RX2): eight characters at 9600 8N1 come back after their eight frames on the wire (8.33 ms).</summary>
        [Esp32Fact]
        public void AnEsp32sSerial2ComesBackOverAWire()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "loop.ino", Source = Loopback };
            Wire(w, esp, "IO17", esp, "IO16");
            using var runner = new WorldRunner(w, Options());
            var tx = runner.Compiled!.Circuit.Devices.OfType<DigitalPin>().Single(d => d.Id.EndsWith(".IO17", StringComparison.Ordinal));
            int lows = 0;
            bool wasLow = false;
            for (int i = 0; i < 8000; i++)   // 0.8 s, looking at the TX pad every 100 µs (a bit is 104 µs)
            {
                runner.Step(1e-4);
                bool low = tx.Voltage < 1.0;
                if (low && !wasLow) lows++;
                wasLow = low;
            }

            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            _out.WriteLine($"TX pad went low {lows} times");
            var m = System.Text.RegularExpressions.Regex.Match(text, @"SONUC 'merhaba' (\d+) us");
            Assert.True(m.Success, text);
            // 8 frames of 10 bits at 9600 baud: 8.33 ms, the last frame read at its stop bit; a slice (100 µs) either side
            if (m.Success)   // [d21-1b] 79.5 bit times at 9600 baud: the middle of the last frame's stop bit
                ValidationRecord.Row("el.serial2", 79.5 / 9600 * 1000, int.Parse(m.Groups[1].Value) / 1000.0, "ms", 3, 1);
            Assert.InRange(int.Parse(m.Groups[1].Value), 8200, 8700);
            Assert.True(lows >= 8, "every frame starts with its start bit low on the pad");
        }

        /// <summary>A [Fact] skipped unless RW_ESP32_UART_ELF names the loopback sketch's real-chip ELF (the same sketch as <see cref="Loopback"/>).</summary>
        public sealed class UartElfFactAttribute : FactAttribute
        {
            public UartElfFactAttribute()
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RW_ESP32_UART_ELF"))) Skip = "RW_ESP32_UART_ELF verilmedi.";
            }
        }

        /// <summary>
        /// The hardware-compatible mode: the same loopback built for the real chip runs on the emulator, whose UART2 the
        /// firmware routes through the GPIO matrix to IO17/IO16; its bytes go out on the pad and come back in through the wire.
        /// </summary>
        [UartElfFact]
        public void TheEmulatedEsp32sSerial2ComesBackOverAWire()
        {
            string elf = Environment.GetEnvironmentVariable("RW_ESP32_UART_ELF")!;
            string merged = Path.ChangeExtension(elf, ".merged.bin");
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Parameters[Esp32Parts.ModeKey] = Esp32Parts.HardwareMode;
            esp.Firmware = new FirmwareSource { FileName = "loop.ino", Source = Loopback };
            Wire(w, esp, "IO17", esp, "IO16");
            var options = new RunnerOptions { Esp32HardwareBuilder = _ => (File.ReadAllBytes(elf), File.Exists(merged) ? File.ReadAllBytes(merged) : null) };
            using var runner = new WorldRunner(w, options);
            for (int i = 0; i < 100; i++) runner.Step(0.01);   // the ROM and the bootloader take ~0.29 s
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            var m = System.Text.RegularExpressions.Regex.Match(text, @"SONUC 'merhaba' (\d+) us");
            Assert.True(m.Success, text);
            Assert.InRange(int.Parse(m.Groups[1].Value), 8200, 8900);
        }

        private const string GpsReader = @"
void setup() {
  Serial.begin(115200);
  Serial2.begin(9600, SERIAL_8N1, 16, 17);
}
int lines = 0, good = 0;
void loop() {
  if (!Serial2.available()) { delay(1); return; }
  String s = Serial2.readStringUntil('\n');
  s.trim();
  if (!s.startsWith(""$"")) return;
  int star = s.indexOf('*');
  if (star < 0) return;
  uint8_t sum = 0;
  for (int i = 1; i < star; i++) sum ^= (uint8_t)s[i];
  lines++;
  if (strtol(s.substring(star + 1).c_str(), nullptr, 16) == sum) good++;
  if (s.startsWith(""$GPRMC"")) Serial.printf(""RMC %s\n"", s.c_str());
  if (lines == 8) Serial.printf(""SONUC %d satir, %d dogru\n"", lines, good);
}
";

        /// <summary>
        /// A GPS module's TX wired to an ESP32's IO16 (RX2): its NMEA arrives over the wire at 9600 8N1, every sentence whole
        /// and with its checksum right, as a sketch reading Serial2 sees it from a real module.
        /// </summary>
        [Esp32Fact]
        public void AGpsModulesNmeaArrivesOverItsTxWire()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "gps.ino", Source = GpsReader };
            var gps = w.AddComponent(lib, "gps-neo6m", new WorldPose { X = 0.05 });
            Wire(w, esp, "5V", gps, "VCC");
            Wire(w, esp, "GND1", gps, "GND");
            Wire(w, gps, "TX", esp, "IO16");
            using var runner = new WorldRunner(w, Options());
            for (int i = 0; i < 300; i++) runner.Step(0.01);   // 3 s: a warm start and two or three epochs at 1 Hz
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Contains("RMC $GPRMC,", text);
            Assert.Contains("SONUC 8 satir, 8 dogru", text);
        }

        private const string Ld06Reader = @"
uint8_t crc8(const uint8_t* p, int n) {
  uint8_t c = 0;
  for (int i = 0; i < n; i++) { c ^= p[i]; for (int k = 0; k < 8; k++) c = (c & 0x80) ? (uint8_t)((c << 1) ^ 0x4D) : (uint8_t)(c << 1); }
  return c;
}
uint8_t buf[47];
int n = 0, good = 0, bad = 0;
long frontSum = 0, frontN = 0;
unsigned speedDps = 0;
bool printed = false;
void setup() {
  Serial.begin(115200);
  Serial2.begin(230400, SERIAL_8N1, 16, 17);
}
void loop() {
  while (Serial2.available()) {
    uint8_t b = Serial2.read();
    if (n == 0 && b != 0x54) continue;
    if (n == 1 && b != 0x2C) { n = 0; continue; }
    buf[n++] = b;
    if (n < 47) continue;
    n = 0;
    if (crc8(buf, 46) != buf[46]) { bad++; continue; }
    good++;
    speedDps = buf[2] | buf[3] << 8;
    unsigned start = buf[4] | buf[5] << 8, end = buf[42] | buf[43] << 8;
    float step = ((end + 36000 - start) % 36000) / 11.0f;
    for (int i = 0; i < 12; i++) {
      float a = (start + step * i) / 100.0f;
      if (a >= 360) a -= 360;
      unsigned d = buf[6 + 3 * i] | buf[7 + 3 * i] << 8;
      if ((a < 1.5f || a > 358.5f) && d > 0) { frontSum += d; frontN++; }
    }
  }
  if (millis() > 1200 && !printed) { printed = true; Serial.printf(""SONUC iyi=%d bozuk=%d on=%ld hiz=%u\n"", good, bad, frontN ? frontSum / frontN : -1L, speedDps); }
}
";

        /// <summary>
        /// [lidar-uart] An LD06 streams its packets out of its TX pin at 230 400 baud: an ESP32 reading Serial2 finds them by
        /// their header, checks each one's CRC-8 and reads the wall a metre in front (its near face at 0.9 m; the mean of
        /// the points within 1.5° of the front, each ±45 mm), the speed 3600 °/s (10 turns a second) and about 375 packets
        /// a second (4500 points, 12 a packet).
        /// </summary>
        [Esp32Fact]
        public void AnLd06sPacketsArriveOverItsTxWire()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = -0.3 });
            esp.Firmware = new FirmwareSource { FileName = "ld06.ino", Source = Ld06Reader };
            var lidar = w.AddComponent(lib, "lidar-ld06", new WorldPose());
            w.AddBody("box", 0.2, 2.0, 0.5, new WorldPose { X = 1.0, Y = 0, Z = 0 }, "PLA");   // its pose is its base, on the ground
            Wire(w, esp, "5V", lidar, "VCC");
            Wire(w, esp, "GND1", lidar, "GND");
            Wire(w, lidar, "TX", esp, "IO16");
            using var runner = new WorldRunner(w, Options());
            for (int i = 0; i < 160; i++) runner.Step(0.01);
            var scan = runner.Sensing!.Sensors.Get<RobotTwin.CoreSim.Sandbox.Sensing.LidarReading>(lidar.Id)!.Scan!;
            var front = scan.Ranges.Where((r, k) => !float.IsNaN(r) && (scan.AnglesDeg[k] < 1.5f || scan.AnglesDeg[k] > 358.5f)).ToList();
            _out.WriteLine($"the scanner's own last turn: {front.Count} points in front, mean {front.Average() * 1000:0} mm");
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            var m = System.Text.RegularExpressions.Regex.Match(text, @"SONUC iyi=(\d+) bozuk=(\d+) on=(-?\d+) hiz=(\d+)");
            Assert.True(m.Success, text);
            int good = int.Parse(m.Groups[1].Value), bad = int.Parse(m.Groups[2].Value);
            Assert.True(good > 200, $"{good} packets");
            Assert.InRange(bad, 0, 1);   // at most the one the sketch joined halfway
            Assert.InRange(int.Parse(m.Groups[3].Value), 880, 925);
            Assert.Equal(3600, int.Parse(m.Groups[4].Value));
        }

        private const string A1Reader = @"
int readN(uint8_t* p, int n, unsigned long ms) {
  int k = 0;
  unsigned long t0 = millis();
  while (k < n && millis() - t0 < ms) { if (Serial2.available()) p[k++] = Serial2.read(); else delay(1); }
  return k;
}
void cmd(uint8_t c) { uint8_t b[2] = { 0xA5, c }; Serial2.write(b, 2); }
void setup() {
  Serial.begin(115200);
  Serial2.begin(115200, SERIAL_8N1, 16, 17);
  delay(100);
  uint8_t h[10];
  cmd(0x52);
  int n = readN(h, 10, 100);
  Serial.printf(""SAGLIK n=%d %02X %02X tip=%02X durum=%d\n"", n, h[0], h[1], h[6], h[7]);
  uint8_t info[27];
  cmd(0x50);
  n = readN(info, 27, 100);
  Serial.printf(""BILGI n=%d model=%02X fw=%d.%d hw=%d\n"", n, info[7], info[9], info[8], info[10]);
  uint8_t d[7];
  cmd(0x20);
  n = readN(d, 7, 100);
  Serial.printf(""TARAMA n=%d %02X %02X %02X %02X %02X %02X %02X\n"", n, d[0], d[1], d[2], d[3], d[4], d[5], d[6]);
  unsigned long t0 = millis();
  int nodes = 0, turns = 0, bad = 0;
  long sum = 0, cnt = 0;
  uint8_t node[5];
  while (millis() - t0 < 1000) {
    if (readN(node, 5, 50) < 5) continue;
    bool s = node[0] & 1, ns = (node[0] >> 1) & 1;
    if (s == ns || !(node[1] & 1)) { bad++; continue; }   // S and its complement, the check bit C = 1
    nodes++;
    if (s) turns++;
    float a = ((node[1] >> 1) | (node[2] << 7)) / 64.0f;
    float dist = (node[3] | node[4] << 8) / 4.0f;
    if ((a < 2 || a > 358) && dist > 0) { sum += (long)dist; cnt++; }
  }
  cmd(0x25);
  Serial.printf(""SONUC dugum=%d tur=%d bozuk=%d on=%ld\n"", nodes, turns, bad, cnt ? sum / cnt : -1L);
}
void loop() { delay(10); }
";

        /// <summary>
        /// [lidar-uart] An RPLIDAR A1 on an ESP32's Serial2: GET_HEALTH, GET_INFO and SCAN answered as Slamtec's protocol
        /// gives them, then a 5-byte node for each measurement: 2000 a second in the standard scan, a new turn 5.5 times a
        /// second, every node's flags right, and the wall in front at its 0.9 m.
        /// </summary>
        [Esp32Fact]
        public void AnRplidarA1AnswersItsRequestsAndScansOverItsWires()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = -0.3 });
            esp.Firmware = new FirmwareSource { FileName = "a1.ino", Source = A1Reader };
            var lidar = w.AddComponent(lib, "lidar-a1", new WorldPose());
            w.AddBody("box", 0.2, 2.0, 0.5, new WorldPose { X = 1.0, Y = 0, Z = 0 }, "PLA");   // its pose is its base, on the ground
            Wire(w, esp, "5V", lidar, "VCC");
            Wire(w, esp, "GND1", lidar, "GND");
            Wire(w, lidar, "TX", esp, "IO16");
            Wire(w, esp, "IO17", lidar, "RX");
            using var runner = new WorldRunner(w, Options());
            for (int i = 0; i < 200; i++) runner.Step(0.01);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Contains("SAGLIK n=10 A5 5A tip=06 durum=0", text);
            Assert.Contains("BILGI n=27 model=18 fw=1.29 hw=7", text);
            Assert.Contains("TARAMA n=7 A5 5A 05 00 00 40 81", text);
            var m = System.Text.RegularExpressions.Regex.Match(text, @"SONUC dugum=(\d+) tur=(\d+) bozuk=(\d+) on=(-?\d+)");
            Assert.True(m.Success, text);
            Assert.InRange(int.Parse(m.Groups[1].Value), 1900, 2050);   // 2000 measurements a second
            Assert.InRange(int.Parse(m.Groups[2].Value), 5, 6);          // 5.5 turns a second
            Assert.Equal(0, int.Parse(m.Groups[3].Value));
            Assert.InRange(int.Parse(m.Groups[4].Value), 885, 915);      // the wall's face at 0.9 m (A1: about 1 %)
        }

        private const string A1Express = @"
int readN(uint8_t* p, int n, unsigned long ms) {
  int k = 0;
  unsigned long t0 = millis();
  while (k < n && millis() - t0 < ms) { if (Serial2.available()) p[k++] = Serial2.read(); else delay(1); }
  return k;
}
void req(uint8_t c, const uint8_t* pl, int n) {
  uint8_t b[16]; int k = 0;
  b[k++] = 0xA5; b[k++] = c; b[k++] = n;
  for (int i = 0; i < n; i++) b[k++] = pl[i];
  uint8_t cs = 0; for (int i = 0; i < k; i++) cs ^= b[i];
  b[k++] = cs;
  Serial2.write(b, k);
}
int conf(uint32_t type, int id, uint8_t* out) {
  uint8_t pl[6] = { (uint8_t)type, (uint8_t)(type >> 8), (uint8_t)(type >> 16), (uint8_t)(type >> 24), (uint8_t)id, (uint8_t)(id >> 8) };
  req(0x84, pl, id >= 0 ? 6 : 4);
  uint8_t d[7];
  if (readN(d, 7, 100) < 7 || d[6] != 0x20) return -1;
  int len = d[2] | d[3] << 8;
  uint8_t buf[64];
  if (readN(buf, len, 100) < len) return -1;
  memcpy(out, buf + 4, len - 4);
  out[len - 4] = 0;
  return len - 4;
}
// Slamtec's decoding (rplidar_sdk handler_capsules.cpp)
int vbs(int scaled, int* lvl) {
  static const int SB[5] = { 3328, 1792, 1280, 512, 0 }, SL[5] = { 4, 3, 2, 1, 0 }, TB[5] = { 1 << 14, 1 << 12, 1 << 11, 1 << 9, 0 };
  for (int i = 0; i < 5; i++) { int r = scaled - SB[i]; if (r >= 0) { *lvl = SL[i]; return TB[i] + (r << SL[i]); } }
  *lvl = 0; return 0;
}
long pts = 0, wall = 0; double sq = 0, sx = 0;
void point(int aq6, int dq2) {
  if (aq6 < 0) aq6 += 360 << 6;
  if (aq6 >= 360 << 6) aq6 -= 360 << 6;
  pts++;
  float a = aq6 / 64.0f, d = dq2 / 4.0f;
  if (d > 0 && (a < 30 || a > 330)) { float x = d * cosf(a * 3.14159265f / 180); sx += x; sq += (x - 900) * (x - 900); wall++; }
}
uint32_t word(const uint8_t* b, int pos) { const uint8_t* q = b + 4 + pos * 4; return q[0] | q[1] << 8 | q[2] << 16 | (uint32_t)q[3] << 24; }
void decode(const uint8_t* p, const uint8_t* c, bool ultra) {
  int prev = ((p[2] | p[3] << 8) & 0x7FFF) << 2, cur = ((c[2] | c[3] << 8) & 0x7FFF) << 2;
  int diff = cur - prev; if (prev > cur) diff += 360 << 8;
  int raw = prev << 8;
  if (!ultra) {
    int inc = diff << 3;
    for (int pos = 0; pos < 16; pos++) {
      const uint8_t* cb = p + 4 + pos * 5;
      int da[2] = { cb[0] | cb[1] << 8, cb[2] | cb[3] << 8 };
      int off[2] = { (cb[4] & 0xF) | ((da[0] & 3) << 4), (cb[4] >> 4) | ((da[1] & 3) << 4) };
      for (int j = 0; j < 2; j++) { point((raw - (off[j] << 13)) >> 10, da[j] & 0xFFFC); raw += inc; }
    }
    return;
  }
  int inc = (diff << 3) / 3;
  for (int pos = 0; pos < 32; pos++) {
    uint32_t w = word(p, pos);
    int major = w & 0xFFF, p1 = ((int)(w << 10)) >> 22, p2 = ((int)w) >> 22;
    int major2 = (pos == 31 ? word(c, 0) : word(p, pos + 1)) & 0xFFF;
    int l1, l2;
    major = vbs(major, &l1); major2 = vbs(major2, &l2);
    int b1 = major, b2 = major2;
    if (!major && major2) { b1 = major2; l1 = l2; }
    int q[3] = { major << 2, (p1 == (int)0xFFFFFE00 || p1 == 0x1FF) ? 0 : (((p1 << l1) + b1) << 2), (p2 == (int)0xFFFFFE00 || p2 == 0x1FF) ? 0 : (((p2 << l2) + b2) << 2) };
    for (int j = 0; j < 3; j++) {
      int off = (int)(7.5 * 3.1415926535 * 65536 / 180.0);
      if (q[j] >= 200) { int k2 = 98361 / q[j]; off = (int)(8 * 3.1415926535 * 65536 / 180) - (k2 << 6) - (k2 * k2 * k2) / 98304; }
      point((raw - (int)(off * 180 / 3.14159265)) >> 10, q[j]);
      raw += inc;
    }
  }
}
void scan(int mode) {
  uint8_t pl[5] = { (uint8_t)mode, 0, 0, 0, 0 };
  req(0x82, pl, 5);
  uint8_t d[7];
  int n = readN(d, 7, 100);
  int size = d[2] | d[3] << 8;
  Serial.printf(""KIP %d n=%d %02X %02X %02X %02X %02X %02X %02X\n"", mode, n, d[0], d[1], d[2], d[3], d[4], d[5], d[6]);
  static uint8_t cap[132], prev[132];
  int pos = 0, caps = 0, bad = 0, first = 0;
  bool have = false;
  pts = 0; wall = 0; sq = 0; sx = 0;
  unsigned long t0 = millis();
  while (millis() - t0 < 500) {
    if (!Serial2.available()) { delay(1); continue; }
    uint8_t b = Serial2.read();
    if (pos == 0 && (b >> 4) != 0xA) continue;
    if (pos == 1 && (b >> 4) != 0x5) { pos = 0; continue; }
    cap[pos++] = b;
    if (pos < size) continue;
    pos = 0;
    uint8_t cs = 0;
    for (int i = 2; i < size; i++) cs ^= cap[i];
    if (cs != (uint8_t)((cap[0] & 0xF) | (cap[1] << 4))) { bad++; continue; }
    if (cap[3] & 0x80) { first++; have = false; }
    caps++;
    if (have) decode(prev, cap, size == 132);
    memcpy(prev, cap, size);
    have = true;
  }
  uint8_t stop[2] = { 0xA5, 0x25 };
  Serial2.write(stop, 2);
  delay(20);
  while (Serial2.available()) Serial2.read();
  Serial.printf(""SONUC %d kapsul=%d bozuk=%d ilk=%d nokta=%ld duvar=%ld x=%ld rms=%ld\n"", mode, caps, bad, first, pts, wall, wall ? (long)(sx / wall) : -1L, wall ? (long)sqrt(sq / wall) : -1L);
}
void setup() {
  Serial.begin(115200);
  Serial2.begin(115200, SERIAL_8N1, 16, 17);
  delay(100);
  uint8_t o[40];
  conf(0x70, -1, o);
  int count = o[0] | o[1] << 8;
  conf(0x7C, -1, o);
  int typ = o[0] | o[1] << 8;
  conf(0x7F, typ, o);
  Serial.printf(""KIPLER %d tipik=%d %s\n"", count, typ, (char*)o);
  conf(0x71, typ, o);
  uint32_t us = o[0] | o[1] << 8 | o[2] << 16 | (uint32_t)o[3] << 24;
  conf(0x75, typ, o);
  Serial.printf(""TIPIK us=%u tip=%02X\n"", us >> 8, o[0]);
  scan(typ);
  scan(1);
}
void loop() { delay(10); }
";

        /// <summary>
        /// [lidar-uart] An ESP32 asks an A1 for its scan modes (GET_LIDAR_CONF: three, Boost the typical one at 125 µs a
        /// point), then scans in Boost and in Express and decodes the capsules with Slamtec's own code: 8000 and 4000
        /// points a second, no checksum error, the first capsule flagged, and the wall in front at x = 0.9 m over ±30° to
        /// within the A1's noise — the angle compensation, which the Boost capsule leaves to the host's formula, right.
        /// </summary>
        [Esp32Fact]
        public void AnRplidarA1ScansInBoostAndExpressAsSlamtecsDriverReadsThem()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = -0.3 });
            esp.Firmware = new FirmwareSource { FileName = "a1x.ino", Source = A1Express };
            var lidar = w.AddComponent(lib, "lidar-a1", new WorldPose());
            w.AddBody("box", 0.2, 4.0, 0.5, new WorldPose { X = 1.0, Y = 0, Z = 0 }, "PLA");
            Wire(w, esp, "5V", lidar, "VCC");
            Wire(w, esp, "GND1", lidar, "GND");
            Wire(w, lidar, "TX", esp, "IO16");
            Wire(w, esp, "IO17", lidar, "RX");
            using var runner = new WorldRunner(w, Options());
            for (int i = 0; i < 200; i++) runner.Step(0.01);
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Contains("KIPLER 3 tipik=2 Boost", text);
            Assert.Contains("TIPIK us=125 tip=84", text);
            Assert.Contains("KIP 2 n=7 A5 5A 84 00 00 40 84", text);
            Assert.Contains("KIP 1 n=7 A5 5A 54 00 00 40 82", text);
            foreach (var (mode, rate) in new[] { (2, 8000), (1, 4000) })
            {
                var m = System.Text.RegularExpressions.Regex.Match(text, $@"SONUC {mode} kapsul=(\d+) bozuk=(\d+) ilk=(\d+) nokta=(\d+) duvar=(\d+) x=(-?\d+) rms=(-?\d+)");
                Assert.True(m.Success, text);
                int G(int i) => int.Parse(m.Groups[i].Value);
                Assert.Equal(0, G(2));
                Assert.Equal(1, G(3));
                Assert.InRange(G(4), rate * 0.5 * 0.85, rate * 0.5 * 1.02);   // half a second of points
                Assert.InRange(G(6), 893, 907);
                Assert.InRange(G(7), 0, 16);
            }
        }

        private const string EspTalk = @"
void setup() {
  Serial.begin(115200);
  Serial2.begin(19200, SERIAL_8N1, 16, 17);
  delay(400);   // the Pico's boot
  Serial2.print(""ping\n"");
  String back = Serial2.readStringUntil('\n');
  Serial.printf(""ESP aldi '%s'\n"", back.c_str());
}
void loop() { delay(10); }
";

        private const string PicoTalk = @"
void setup() {
  Serial1.begin(19200);   // UART0: GP0 TX, GP1 RX
}
void loop() {
  if (Serial1.available()) {
    String s = Serial1.readStringUntil('\n');
    Serial1.print(""pico:"" + s + ""\n"");
  }
}
";

        /// <summary>An ESP32's Serial2 and a Pico's Serial1 crossed (TX to RX both ways) with a common ground: the Pico answers.</summary>
        [Esp32Fact]
        public void AnEsp32AndAPicoTalkOverCrossedWires()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var esp = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "esp.ino", Source = EspTalk };
            var pico = w.AddComponent(lib, Rp2040Parts.PicoId, new WorldPose { X = 0.1 });
            pico.Firmware = new FirmwareSource { FileName = "pico.ino", Source = PicoTalk };
            Wire(w, esp, "IO17", pico, "GP1");
            Wire(w, pico, "GP0", esp, "IO16");
            Wire(w, esp, "GND1", pico, "GND");
            using var runner = new WorldRunner(w, Options());
            for (int i = 0; i < 100; i++) runner.Step(0.01);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Contains("ESP aldi 'pico:ping'", text);
        }
    }
}
