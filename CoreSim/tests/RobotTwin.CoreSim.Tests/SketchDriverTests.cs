using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>The sketches of <see cref="SketchDriverTests"/>, compiled once.</summary>
    public sealed class SketchDriverFixture : IDisposable
    {
        /// <summary>LED PWM fades by the core's calls and by the IDF's driver, an inverted output, a sigma-delta pin.</summary>
        public const string Fades = @"
#include ""driver/ledc.h""
volatile unsigned long ended = 0;
void done() { ended = micros(); }
bool idfDone(const ledc_cb_param_t* p, void* arg) { *(volatile uint32_t*)arg = p->duty + 1; return false; }
volatile uint32_t idfDuty = 0;
void setup() {
  Serial.begin(115200);
  ledcAttach(13, 5000, 8);
  unsigned long t0 = micros();
  bool ok = ledcFadeWithInterrupt(13, 0, 255, 500, done);
  bool again = ledcFade(13, 0, 100, 100);
  delay(230);
  int middle = ledcRead(13);
  while (!ended) delay(1);
  Serial.printf(""core ok=%d again=%d middle=%d end=%d ms=%d\n"", ok, again, middle, (int)ledcRead(13), (int)((ended - t0 + 500) / 1000));

  ledcAttach(14, 1000, 10);
  ledcWrite(14, 256);
  Serial.printf(""invert %d\n"", ledcOutputInvert(14, true));
  sigmaDeltaAttach(27, 312500);
  sigmaDeltaWrite(27, 64);

  ledc_timer_config_t timer = {};
  timer.speed_mode = LEDC_LOW_SPEED_MODE;
  timer.duty_resolution = LEDC_TIMER_13_BIT;
  timer.timer_num = LEDC_TIMER_1;
  timer.freq_hz = 4000;
  timer.clk_cfg = LEDC_AUTO_CLK;
  esp_err_t a = ledc_timer_config(&timer);
  ledc_channel_config_t channel = {};
  channel.gpio_num = 25;
  channel.speed_mode = LEDC_LOW_SPEED_MODE;
  channel.channel = LEDC_CHANNEL_2;
  channel.timer_sel = LEDC_TIMER_1;
  channel.duty = 0;
  esp_err_t b = ledc_channel_config(&channel);
  ledc_set_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_2, 2048);
  delay(2);
  uint32_t before = ledc_get_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_2);
  ledc_update_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_2);
  delay(2);
  Serial.printf(""idf %d %d set=%u updated=%u hz=%u\n"", a, b, (unsigned)before, (unsigned)ledc_get_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_2), (unsigned)ledc_get_freq(LEDC_LOW_SPEED_MODE, LEDC_TIMER_1));
  ledc_fade_func_install(0);
  ledc_cbs_t cbs = { idfDone };
  ledc_cb_register(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_2, &cbs, (void*)&idfDuty);
  t0 = micros();
  ledc_set_fade_with_time(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_2, 6144, 256);
  ledc_fade_start(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_2, LEDC_FADE_WAIT_DONE);
  Serial.printf(""idf fade ms=%d duty=%u\n"", (int)((micros() - t0 + 500) / 1000), (unsigned)idfDuty - 1);
}
void loop() { delay(100); }
";

        /// <summary>The hash classes, base64, the EEPROM's stores and the ADC driver.</summary>
        public const string Texts = @"
#include <EEPROM.h>
#include <FunctionalInterrupt.h>
#include <HMACBuilder.h>
#include <MD5Builder.h>
#include <WiFi.h>
#include <driver/twai.h>
#include <PBKDF2_HMACBuilder.h>
#include <SHA1Builder.h>
#include <SHA2Builder.h>
#include <SHA3Builder.h>
#include <StreamString.h>
#include <base64.h>
#include ""driver/adc.h""
#include ""esp_adc_cal.h""
#include ""soc/soc_caps.h""
static void hash(const char* name, HashBuilder& h, int n) {
  h.begin();
  for (int i = 0; i < n; i++) { uint8_t b = (uint8_t)(i * 7 + 3); h.add(&b, 1); }
  h.calculate();
  Serial.printf(""%s %d %s\n"", name, n, h.toString().c_str());
}
EEPROMClass other(""other"");
void setup() {
  Serial.begin(115200);
  MD5Builder md5; SHA1Builder sha1; SHA224Builder sha224; SHA256Builder sha256; SHA384Builder sha384; SHA512Builder sha512;
  int sizes[] = { 0, 1, 55, 56, 64, 111, 112, 300 };
  for (int n : sizes) { hash(""md5"", md5, n); hash(""sha1"", sha1, n); hash(""sha256"", sha256, n); hash(""sha384"", sha384, n); hash(""sha512"", sha512, n); }
  sha224.begin(); sha224.add(""abc""); sha224.calculate(); Serial.println(""sha224 "" + sha224.toString());
  SHA3_256Builder k256; k256.begin(); k256.add(""abc""); k256.calculate(); Serial.println(""sha3-256 "" + k256.toString());
  SHA3_512Builder k512; k512.begin(); k512.add(""abc""); k512.calculate(); Serial.println(""sha3-512 "" + k512.toString());
  HMACBuilder mac(&sha512);
  String key;
  for (int i = 0; i < 200; i++) key += (char)('a' + i % 26);
  mac.setKey(key);
  mac.begin(); mac.add(""Robot""); mac.calculate();
  PBKDF2_HMACBuilder derive(&sha512, ""parola"", ""tuz"", 50);   // with the same hash, before the first is read
  derive.calculate();
  Serial.println(""hmac "" + mac.toString());
  Serial.println(""pbkdf2 "" + derive.toString());
  Serial.println(""base64 "" + base64::encode(""Robot"") + "" "" + base64::encode(""Robots"") + "" "" + base64::decode(""Um9ib3Rz""));
  Serial.printf(""twai %x %x %x %x %x %x\n"", TWAI_ALERT_TX_IDLE, TWAI_ALERT_BUS_ERROR, TWAI_ALERT_RX_QUEUE_FULL, TWAI_ALERT_BUS_OFF, TWAI_ALERT_PERIPH_RESET, TWAI_ALERT_ALL);
  Serial.printf(""events %d %d %d %d %d\n"", ARDUINO_EVENT_WIFI_SCAN_DONE, ARDUINO_EVENT_WIFI_STA_GOT_IP, ARDUINO_EVENT_WIFI_AP_STACONNECTED, ARDUINO_EVENT_PROV_END, ARDUINO_EVENT_PPP_GOT_IP);
  Serial1.begin(9600, SERIAL_8N1, 16, 17);
  uart_internal_loopback(1, 16);
  Serial1.print(""geri"");
  delay(8);
  Serial.print(""loopback "");
  while (Serial1.available()) Serial.write(Serial1.read());
  Serial.println();
  StreamString s;
  s.printf(""%d,%d"", 12, 34);
  int first = s.parseInt();
  Serial.printf(""stream %d left=%s\n"", first, s.c_str());
  EEPROM.begin(64);
  other.begin(32);
  EEPROM.writeString(4, ""merhaba"");
  other.writeULong(0, 0xDEADBEEF);
  EEPROM.writeDouble(20, 2.5);
  Serial.printf(""eeprom %s %x %.1f long=%d\n"", EEPROM.readString(4).c_str(), (unsigned)other.readULong(0), EEPROM.readDouble(20), (int)EEPROM.writeString(60, ""toolong""));
  adc1_config_width(ADC_WIDTH_BIT_12);
  adc1_config_channel_atten(ADC1_CHANNEL_6, ADC_ATTEN_DB_11);
  int raw = adc1_get_raw(ADC1_CHANNEL_6);
  esp_adc_cal_characteristics_t chars;
  esp_adc_cal_characterize(ADC_UNIT_1, ADC_ATTEN_DB_11, ADC_WIDTH_BIT_12, 1100, &chars);
  Serial.printf(""adc raw=%d mv=%u cores=%d\n"", raw, (unsigned)esp_adc_cal_raw_to_voltage(raw, &chars), SOC_CPU_CORES_NUM);
}
void loop() { delay(100); }
";

        /// <summary>A touch pad's interrupt, told on the touch and on the release.</summary>
        public const string Touches = @"
volatile int calls = 0;
void touched(void* arg) { calls = calls + 1; *(volatile int*)arg = touchInterruptGetLastStatus(4); }
volatile int down = -1;
void setup() {
  Serial.begin(115200);
  touchAttachInterruptArg(4, touched, (void*)&down, 40);
}
void loop() {
  static int seen = 0;
  if (calls != seen) { seen = calls; Serial.printf(""touch %d down=%d ms=%d\n"", seen, down, (int)millis()); }
  delay(5);
}
";

        /// <summary>A sketch on a supply that sinks: with the detector on it restarts, with it off it runs on.</summary>
        public const string BrownOut = @"
#include ""soc/soc.h""
#include ""soc/rtc_cntl_reg.h""
#include ""rom/rtc.h""
void setup() {
#ifdef OFF
  WRITE_PERI_REG(RTC_CNTL_BROWN_OUT_REG, 0);
#endif
  Serial.begin(115200);
  Serial.printf(""start reason=%d ena=%d\n"", (int)rtc_get_reset_reason(0), (READ_PERI_REG(RTC_CNTL_BROWN_OUT_REG) & RTC_CNTL_BROWN_OUT_ENA) != 0);
}
void loop() { delay(100); }
";

        /// <summary>Networks joined by WiFiMulti, an asynchronous scan, the 3.x core's names.</summary>
        public const string Networks = @"
#include <Network.h>
#include <WiFiMulti.h>
WiFiMulti multi;
NetworkClient client;
void setup() {
  Serial.begin(115200);
  WiFi.mode(WIFI_STA);
  unsigned long t0 = millis();
  int started = WiFi.scanNetworks(true);
  int waited = (int)(millis() - t0);
  while (WiFi.scanComplete() == WIFI_SCAN_RUNNING) delay(20);
  Serial.printf(""scan started=%d waited=%d took=%d found=%d\n"", started, waited < 5, (int)(millis() - t0) / 500, WiFi.scanComplete() > 0);
  multi.addAP(""evdeki"", ""parola123"");
  multi.addAP("""", ""x"");
  int status = multi.run();
  Serial.printf(""multi status=%d ssid=%s again=%d host=%d\n"", status, WiFi.SSID().c_str(), multi.run(), Network.getHostname() != nullptr);
}
void loop() { delay(100); }
";

        /// <summary>
        /// Eight starts, each asleep on another source: a pull-up held on EXT0's pad (the timer comes first), a finger, a pad driven
        /// high from outside for EXT0 and for EXT1, EXT1 with all its pads low, EXT1's and touch's own refusals.
        /// </summary>
        public const string Wakes = @"
RTC_DATA_ATTR int starts = 0;
void setup() {
  Serial.begin(115200);
  starts++;
  Serial.printf(""start=%d cause=%d ext1=%08lx%08lx touch=%d\n"", starts, (int)esp_sleep_get_wakeup_cause(),
    (unsigned long)(esp_sleep_get_ext1_wakeup_status() >> 32), (unsigned long)esp_sleep_get_ext1_wakeup_status(), (int)esp_sleep_get_touchpad_wakeup_status());
  switch (starts) {
    case 1:   // the pull-up keeps the pad high: only the timer wakes it
      pinMode(33, INPUT_PULLUP);
      esp_sleep_enable_ext0_wakeup(GPIO_NUM_33, 0);
      esp_sleep_enable_timer_wakeup(100000);
      break;
    case 2:   // T0 (GPIO4), touched from outside
      touchSleepWakeUpEnable(4, 40);
      touchSleepWakeUpEnable(32, 40);
      Serial.printf(""ext0 beside touch: %d\n"", (int)esp_sleep_enable_ext0_wakeup(GPIO_NUM_33, 0));
      break;
    case 3:   // GPIO26 driven high from outside
      esp_sleep_enable_ext0_wakeup(GPIO_NUM_26, 1);
      break;
    case 4:   // any of GPIO25 (pulled down) and GPIO26 high
      pinMode(25, INPUT_PULLDOWN);
      Serial.printf(""gpio5: %d\n"", (int)esp_sleep_enable_ext1_wakeup(1ULL << 5, ESP_EXT1_WAKEUP_ANY_HIGH));
      esp_sleep_enable_ext1_wakeup((1ULL << 25) | (1ULL << 26), ESP_EXT1_WAKEUP_ANY_HIGH);
      break;
    case 5:   // both low: GPIO26 is let go of from outside
      pinMode(25, INPUT_PULLDOWN);
      esp_sleep_enable_ext1_wakeup((1ULL << 25) | (1ULL << 26), ESP_EXT1_WAKEUP_ALL_LOW);
      break;
    case 6:   // light sleep: EXT1's pull-up is there already
      pinMode(33, INPUT_PULLUP);
      esp_sleep_enable_ext1_wakeup(1ULL << 33, ESP_EXT1_WAKEUP_ANY_HIGH);
      esp_light_sleep_start();
      Serial.printf(""light cause=%d ext1=%d\n"", (int)esp_sleep_get_wakeup_cause(), esp_sleep_get_ext1_wakeup_status() == 1ULL << 33);
      esp_sleep_disable_wakeup_source(ESP_SLEEP_WAKEUP_ALL);
      esp_sleep_enable_timer_wakeup(50000);
      break;
    default: Serial.println(""done""); return;
  }
  Serial.flush();
  esp_deep_sleep_start();
}
void loop() { delay(100); }
";

        public SketchDriverFixture()
        {
            OutputDir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-driver", Guid.NewGuid().ToString("N").Substring(0, 8));
            if (!Esp32SketchCompiler.IsToolchainAvailable) return;
            var sources = new Dictionary<string, string>
            {
                ["fades"] = Fades, ["texts"] = Texts, ["touches"] = Touches, ["networks"] = Networks, ["wakes"] = Wakes, ["weak"] = BrownOut, ["weak-off"] = "#define OFF 1\n" + BrownOut
            };
            var results = new ConcurrentDictionary<string, Esp32BuildResult>();
            Parallel.ForEach(sources, kv => results[kv.Key] = new Esp32SketchCompiler().Compile(kv.Value, Path.Combine(OutputDir, kv.Key)));
            Builds = new Dictionary<string, Esp32BuildResult>(results);
        }

        public string OutputDir { get; }
        public Dictionary<string, Esp32BuildResult> Builds { get; } = new Dictionary<string, Esp32BuildResult>();

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(OutputDir)) Directory.Delete(OutputDir, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>[led-solma] [dokunma-kesmesi] [ledc-surucu] [ornek-uyum] The core's and the IDF's calls that take time, tell back or compute a known answer.</summary>
    [Trait("Category", "Firmware")]
    public class SketchDriverTests : IClassFixture<SketchDriverFixture>
    {
        private readonly SketchDriverFixture _fx;
        private readonly ITestOutputHelper _out;

        public SketchDriverTests(SketchDriverFixture fixture, ITestOutputHelper output)
        {
            _fx = fixture;
            _out = output;
        }

        private string Run(string key, double seconds, Action<Esp32CoSimulation, double>? during = null, Func<double>? supply = null, Func<Esp32CoSimulation, string, double>? io26 = null)
        {
            var build = _fx.Builds[key];
            Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
            var lib = PartLibrary.Default;
            var sch = new Schematic { Title = key };
            var part = sch.AddPart(lib, Esp32Parts.DevKitCId, new GridPoint(0, 0));
            var pin = lib.Get(part.PartId).Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal));
            sch.Labels.Add(new NetLabel { Name = "GND", Position = part.Transform(pin.X, pin.Y) });
            var compiled = CircuitCompiler.Compile(sch, lib);
            var outside = new VoltageSource("outside", compiled.PinNode(part.RefDes, "IO26"), 0, new DcWaveform(0)) { SeriesResistance = 100 };
            if (io26 != null) compiled.Circuit.Add(outside);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            var serial = new StringBuilder();
            using var board = new Esp32CoSimulation(build.DllPath!, compiled, "U1", supply, new Esp32Options { BootDelay = 0.05 });
            board.SerialOutput += s => serial.Append(s);
            const double slice = 1e-3;
            for (int i = 0; i < (int)Math.Round(seconds / slice); i++)
            {
                during?.Invoke(board, sim.Time);
                if (io26 != null) outside.Waveform = new DcWaveform(io26(board, serial.ToString()));
                board.Advance(slice, sim.Time);
                sim.Step(slice);
            }

            _out.WriteLine(serial.ToString());
            return serial.ToString().Replace("\r", "");
        }

        /// <summary>[uyku-uyandirma] Each source wakes the board at its own condition and says so; a wake pad's pull stays on in the sleep.</summary>
        [Esp32Fact]
        public void EverySourceWakesTheBoardAndSaysSo()
        {
            double sleptAt = double.NaN, high = 0;
            string text = "";
            string Wait(Esp32CoSimulation board, double t, string start, Action act)
            {
                if (!text.Contains(start) || board.State != Esp32BoardState.DeepSleep) return "";
                if (double.IsNaN(sleptAt)) sleptAt = t;
                if (t < sleptAt + 0.02) return "";
                sleptAt = double.NaN;
                act();
                return start;
            }

            var seen = new List<string>();
            string all = Run("wakes", 1.6, (board, t) =>
            {
                if (seen.Count == 0 && Wait(board, t, "start=2", () => board.SetTouchValue(4, 12)) is { Length: > 0 } a) seen.Add(a);
                if (seen.Count == 1 && text.Contains("start=3")) board.SetTouchValue(4, 75);
                if (seen.Count == 1 && Wait(board, t, "start=3", () => high = 3.3) is { Length: > 0 } b) seen.Add(b);
                if (seen.Count == 2 && Wait(board, t, "start=5", () => high = 0) is { Length: > 0 } c) seen.Add(c);
            }, null, (_, s) =>
            {
                text = s;
                return high;
            });
            Assert.Equal(new[] { "start=2", "start=3", "start=5" }, seen);
            Assert.Contains("start=1 cause=0 ext1=0000000000000000 touch=-1", all);
            Assert.Contains("start=2 cause=4 ext1=0000000000000000 touch=-1", all);
            Assert.Contains("ext0 beside touch: 259", all);
            Assert.Contains("start=3 cause=5 ext1=0000000000000000 touch=1", all);
            Assert.Contains("start=4 cause=2 ext1=0000000000000000 touch=-1", all);
            Assert.Contains("gpio5: 258", all);
            Assert.Contains("start=5 cause=3 ext1=0000000004000000 touch=-1", all);
            Assert.Contains("start=6 cause=3 ext1=0000000006000000 touch=-1", all);
            Assert.Contains("light cause=3 ext1=1", all);
            Assert.Contains("start=7 cause=4 ext1=0000000000000000 touch=-1", all);
            Assert.Contains("done", all);
        }

        private static int Number(string text, string pattern)
        {
            var m = Regex.Match(text, pattern);
            Assert.True(m.Success, pattern + "\n" + text);
            return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 0 to 256 in 500 ms at 5 kHz: 2500 periods for 256 steps, nine periods a step, 460.8 ms; the duty half-way is half-way.
        /// 2048 to 6144 in 256 ms at 4 kHz: 1024 periods for 4096 steps, four a period, 256 ms.
        /// </summary>
        [Esp32Fact]
        public void AFadeTakesItsTimeAndAnInvertedPinIsTurnedOver()
        {
            var last = new Dictionary<int, Esp32PinState>();
            var halfway = double.NaN;
            string text = Run("fades", 1.0, (board, t) =>
            {
                foreach (int gpio in new[] { 13, 14, 25, 27 }) last[gpio] = board.GetPin(gpio);
                if (double.IsNaN(halfway) && t >= 0.05 + 0.25) halfway = last[13].PwmDuty;
            });
            Assert.Contains("core ok=1 again=0 ", text);
            Assert.InRange(Number(text, @"middle=(\d+)"), 118, 132);
            Assert.InRange(Number(text, @"end=(\d+)"), 255, 256);
            Assert.InRange(Number(text, @"core .* ms=(\d+)"), 460, 463);
            Assert.InRange(halfway, 0.35, 0.65);
            Assert.Contains("invert 1\n", text);
            Assert.Contains("idf 0 0 set=0 updated=2048 hz=4000\n", text);
            Assert.InRange(Number(text, @"idf fade ms=(\d+)"), 256, 258);
            Assert.Contains("duty=6144\n", text);
            Assert.Equal(0.75, last[14].PwmDuty, 3);
            Assert.Equal(0.75, last[25].PwmDuty, 3);
            Assert.Equal(0.25, last[27].PwmDuty, 3);
            Assert.Equal(312500.0 / 4, last[27].PwmFrequency, 0);
        }

        /// <summary>The hashes against the .NET library's own and the standards' examples; the EEPROM's stores apart; a pin's millivolts back from its reading.</summary>
        [Esp32Fact]
        public void HashesAndStoresAreTheStandards()
        {
            string text = Run("texts", 0.4);
            foreach (int n in new[] { 0, 1, 55, 56, 64, 111, 112, 300 })
            {
                byte[] data = Enumerable.Range(0, n).Select(i => (byte)(i * 7 + 3)).ToArray();
                foreach (var (name, hash) in new[] { ("md5", MD5.HashData(data)), ("sha1", SHA1.HashData(data)), ("sha256", SHA256.HashData(data)), ("sha384", SHA384.HashData(data)), ("sha512", SHA512.HashData(data)) })
                    Assert.Contains(name + " " + n + " " + Convert.ToHexString(hash).ToLowerInvariant() + "\n", text);
            }

            Assert.Contains("sha224 23097d223405d8228642a477bda255b32aadbce4bda0b3f7e36c9da7\n", text);
            Assert.Contains("sha3-256 3a985da74fe225b2045c172d6bd390bd855f086e3e9d525b46bfe24511431532\n", text);
            Assert.Contains("sha3-512 b751850b1a57168a5693cd924b6b096e08f621827444f70d884f5d0240d2712e10e116e9192af3c91a7ec57647e3934057340b4cf408d5a56592f8274eec53f0\n", text);
            Assert.Contains("base64 Um9ib3Q= Um9ib3Rz Robots\n", text);
            byte[] key = Enumerable.Range(0, 200).Select(i => (byte)('a' + i % 26)).ToArray();   // longer than a block
            Assert.Contains("hmac " + Convert.ToHexString(HMACSHA512.HashData(key, Encoding.ASCII.GetBytes("Robot"))).ToLowerInvariant() + "\n", text);
            Assert.Contains("pbkdf2 " + Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2("parola", Encoding.ASCII.GetBytes("tuz"), 50, HashAlgorithmName.SHA512, 64)).ToLowerInvariant() + "\n", text);
            Assert.Contains("loopback geri\n", text);
            Assert.Contains("twai 1 200 800 2000 10000 1ffff\n", text);   // the IDF's driver/twai.h
            Assert.Contains("events 102 115 132 163 204\n", text);   // the core's NetworkEvents.h
            Assert.Contains("stream 12 left=,34\n", text);
            Assert.Contains("eeprom merhaba deadbeef 2.5 long=0\n", text);
            Assert.Matches(@"adc raw=\d+ mv=\d+ cores=2\n", text);
        }

        [Esp32Fact]
        public void ATouchCallsTheHandlerAndSoDoesTheRelease()
        {
            string text = Run("touches", 0.6, (board, t) => board.SetTouchValue(4, t >= 0.2 && t < 0.4 ? 12 : 75));
            var lines = Regex.Matches(text, @"touch (\d) down=(-?\d) ms=(\d+)").ToList();
            // the driver's first threshold counts the pad as touched, so the handler hears of its release first, as on the chip
            Assert.Equal(new[] { "0", "1", "0" }, lines.Select(l => l.Groups[2].Value));
            int At(int i) => int.Parse(lines[i].Groups[3].Value, CultureInfo.InvariantCulture);
            Assert.InRange(At(0), 25, 50);
            Assert.InRange(At(2) - At(1), 180, 200);   // two looks of the filter to fall under the threshold, one to be back over it
        }

        [Esp32Fact]
        public void WiFiMultiJoinsAndAScanGoesOnBesideTheSketch()
        {
            string text = Run("networks", 12.0);
            Assert.Contains("scan started=-1 waited=1 took=4 found=1\n", text);
            Assert.Contains("multi status=3 ssid=evdeki again=3 host=1\n", text);
        }

        /// <summary>2.38 V: under the detector's 2.43 V, over the 2.3 V the chip works on. With the detector on it stops, with it off it runs on.</summary>
        [Esp32Fact]
        public void ASketchMaySwitchTheBrownOutDetectorOff()
        {
            foreach (var (key, stops) in new[] { ("weak", true), ("weak-off", false) })
            {
                double vdd = 3.3;
                bool stopped = false;
                string text = Run(key, 0.4, (board, t) =>
                {
                    vdd = t >= 0.2 && t < 0.3 ? 2.38 : 3.3;
                    if (t > 0.21 && t < 0.3 && board.State != Esp32BoardState.Running) stopped = true;
                }, () => vdd);
                Assert.Equal(stops, stopped);
                var starts = Regex.Matches(text, @"start reason=(\d+) ena=(\d)");
                Assert.Equal(stops ? 2 : 1, starts.Count);
                Assert.Equal(stops ? "1" : "0", starts[0].Groups[2].Value);
                if (stops) Assert.Equal("15", starts[1].Groups[1].Value);
            }
        }
    }
}
