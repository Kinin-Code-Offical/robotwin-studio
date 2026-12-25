using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>The sketches of <see cref="SketchClockTests"/>, compiled once.</summary>
    public sealed class SketchClockFixture : IDisposable
    {
        /// <summary>Three starts out of deep sleep and one by ESP.restart(): what each finds in the RTC memory and on the clock.</summary>
        public const string Sleeper = @"
#include <sys/time.h>
#include ""esp_attr.h""
struct Log { int n; float last[3]; };
struct Built { int marks; Built() { marks = atoi(""7""); } };
RTC_DATA_ATTR int boots = 40;
static RTC_DATA_ATTR Log kept;
int after RTC_DATA_ATTR = 5;
RTC_DATA_ATTR Built built;
RTC_DATA_ATTR String text;
RTC_NOINIT_ATTR uint32_t resets;
int plain = 3;

void setup() {
  Serial.begin(115200);
  static RTC_DATA_ATTR int inside = 0;
  if (esp_reset_reason() == ESP_RST_POWERON) {
    Serial.printf(""noise=%d\n"", resets != 0);
    resets = 0;
    timeval tv = { 1750000000, 250000 };
    settimeofday(&tv, NULL);
  }
  boots++; plain++; after++; inside++; resets++;
  timeval now;
  gettimeofday(&now, NULL);
  Serial.printf(""boot=%d plain=%d after=%d inside=%d built=%d text='%s' resets=%u reason=%d wake=%d log=%d/%.1f s=%lld ms=%d\n"", boots, plain, after, inside, built.marks, text.c_str(),
                (unsigned)resets, (int)esp_reset_reason(), (int)esp_sleep_get_wakeup_cause(), kept.n, kept.last[2], (long long)now.tv_sec, (int)(now.tv_usec / 1000));
  built.marks = 99;
  text = ""a text longer than the short ones a String keeps in itself"";
  kept.last[kept.n++ % 3] = boots / 2.0f;
  Serial.flush();
  if (resets < 3) esp_deep_sleep(200000);
  if (resets == 3) ESP.restart();
}
void loop() { delay(100); }
";

        /// <summary>The C library's clock and calendar on the chip's own time.</summary>
        public const string Calendar = @"
#include <time.h>
#include <sys/time.h>
void show(const char* zone, time_t t) {
  setenv(""TZ"", zone, 1);
  tzset();
  struct tm l;
  localtime_r(&t, &l);
  char a[64];
  strftime(a, sizeof a, ""%Y-%m-%d %H:%M:%S %a %j %U %V %p"", &l);
  Serial.printf(""%s|%s dst=%d back=%d\n"", zone, a, l.tm_isdst, (int)(mktime(&l) - t));
}
void setup() {
  Serial.begin(115200);
  time_t t0 = time(NULL);
  Serial.printf(""start=%d\n"", (int)t0);
  delay(2100);
  Serial.printf(""later=%d\n"", (int)(time(nullptr) - t0));
  timeval tv = { 1700000000, 600000 };
  settimeofday(&tv, NULL);
  delay(500);
  struct tm g;
  time_t now;
  time(&now);
  gmtime_r(&now, &g);
  Serial.printf(""set=%d wday=%d yday=%d %s"", (int)(now - 1700000000), g.tm_wday, g.tm_yday, asctime(&g));
  show(""UTC0"", 0);
  show(""<+03>-3"", 1700000000);
  show(""CET-1CEST,M3.5.0,M10.5.0/3"", 1711846799);
  show(""CET-1CEST,M3.5.0,M10.5.0/3"", 1711846800);
  show(""CET-1CEST,M3.5.0,M10.5.0/3"", 1729990799);
  show(""CET-1CEST,M3.5.0,M10.5.0/3"", 1729990800);
  show(""EST5EDT,M3.2.0,M11.1.0"", 1720000000);
  show(""AEST-10AEDT,M10.1.0,M4.1.0/3"", 1704067200);
  show(""NST3:30NDT,J60/2,300"", 1720000000);
  configTime(3600, 3600, ""pool.ntp.org"");
  struct tm l;
  time_t winter = 1705000000, summer = 1720000000;
  localtime_r(&winter, &l);
  int w = l.tm_hour;
  localtime_r(&summer, &l);
  Serial.printf(""config %d %d dst=%d\n"", w, l.tm_hour, l.tm_isdst);
  struct tm odd = {};
  odd.tm_year = 124; odd.tm_mon = 13; odd.tm_mday = 0; odd.tm_hour = 25; odd.tm_isdst = -1;
  setenv(""TZ"", ""UTC0"", 1); tzset();
  time_t made = mktime(&odd);
  Serial.printf(""made=%lld %d-%d-%d %d\n"", (long long)made, odd.tm_year, odd.tm_mon, odd.tm_mday, odd.tm_hour);
  int r[5];
  for (int i = 0; i < 5; i++) { if (i == 3) srand(5); r[i] = rand(); }
  Serial.printf(""rand %d %d %d of %d\n"", r[0], r[1], r[2], RAND_MAX);
  Serial.printf(""seeded %d %d\n"", r[3], r[4]);
}
void loop() { delay(100); }
";

        public SketchClockFixture()
        {
            OutputDir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-clock", Guid.NewGuid().ToString("N").Substring(0, 8));
            if (!Esp32SketchCompiler.IsToolchainAvailable) return;
            var sources = new Dictionary<string, string> { ["sleep"] = Sleeper, ["calendar"] = Calendar };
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

    /// <summary>
    /// [uyku-bellegi] [cizim-saati] What outlives a deep sleep on the chip outlives it here, and time(), localtime_r() and the rest
    /// read the simulated chip's clock, not the computer's. The expected lines are the ones the real chip's build of the same
    /// sketches prints in the hardware-compatible mode.
    /// </summary>
    [Trait("Category", "Firmware")]
    public class SketchClockTests : IClassFixture<SketchClockFixture>
    {
        private readonly SketchClockFixture _fx;
        private readonly ITestOutputHelper _out;

        public SketchClockTests(SketchClockFixture fixture, ITestOutputHelper output)
        {
            _fx = fixture;
            _out = output;
        }

        private string Run(string key, double seconds)
        {
            var build = _fx.Builds[key];
            Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
            string own = Run(build, key, true, seconds), shared = Run(build, key, false, seconds);
            _out.WriteLine(own);
            Assert.Equal(own, shared);
            return own;
        }

        private static string Run(Esp32BuildResult build, string key, bool apart, double seconds)
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic { Title = key };
            var part = sch.AddPart(lib, Esp32Parts.DevKitCId, new GridPoint(0, 0));
            var pin = lib.Get(part.PartId).Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal));
            sch.Labels.Add(new NetLabel { Name = "GND", Position = part.Transform(pin.X, pin.Y) });
            var compiled = CircuitCompiler.Compile(sch, lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            var serial = new StringBuilder();
            using var board = new Esp32CoSimulation(build.DllPath!, compiled, "U1", null, new Esp32Options { BootDelay = 0.05, Isolate = apart });
            board.SerialOutput += s => serial.Append(s);
            const double slice = 1e-3;
            for (int i = 0; i < (int)Math.Round(seconds / slice); i++)
            {
                board.Advance(slice, sim.Time);
                sim.Step(slice);
            }

            return serial.ToString().Replace("\r", "");
        }

        /// <summary>
        /// RTC_DATA_ATTR variables keep their values through deep sleep and start again after a restart; RTC_NOINIT_ATTR ones keep
        /// them through both; an object is built again at every start; the clock goes on through all of them.
        /// </summary>
        [Esp32Fact]
        public void RtcMemoryAndTheClockOutliveDeepSleep()
        {
            string text = Run("sleep", 1.2);
            var lines = Regex.Matches(text, @"boot=.*").Select(m => m.Value).ToList();
            Assert.Equal(4, lines.Count);
            Assert.Contains("noise=1\n", text);          // the RTC memory's content after a power-on is whatever it woke with
            Assert.StartsWith("boot=41 plain=4 after=6 inside=1 built=7 text='' resets=1 reason=1 wake=0 log=0/0.0 s=1750000000 ms=25", lines[0]);
            Assert.StartsWith("boot=42 plain=4 after=7 inside=2 built=7 text='' resets=2 reason=8 wake=4 log=1/0.0 s=1750000000 ms=5", lines[1]);
            Assert.StartsWith("boot=43 plain=4 after=8 inside=3 built=7 text='' resets=3 reason=8 wake=4 log=2/0.0 s=1750000000 ms=7", lines[2]);
            Assert.StartsWith("boot=41 plain=4 after=6 inside=1 built=7 text='' resets=4 reason=3 wake=0 log=0/0.0 s=1750000000 ms=8", lines[3]);
        }

        /// <summary>The C library's clock and calendar: the chip's time, zones by their POSIX rules, mktime() both ways, newlib's rand().</summary>
        [Esp32Fact]
        public void TheCalendarReadsTheChipsClock()
        {
            string text = Run("calendar", 3.0);
            Assert.Contains("start=0\nlater=2\n", text);
            Assert.Contains("set=1 wday=2 yday=317 Tue Nov 14 22:13:21 2023\n", text);
            Assert.Contains("UTC0|1970-01-01 00:00:00 Thu 001 00 01 AM dst=0 back=0\n", text);
            Assert.Contains("<+03>-3|2023-11-15 01:13:20 Wed 319 46 46 AM dst=0 back=0\n", text);
            Assert.Contains("M10.5.0/3|2024-03-31 01:59:59 Sun 091 13 13 AM dst=0 back=0\n", text);
            Assert.Contains("M10.5.0/3|2024-03-31 03:00:00 Sun 091 13 13 AM dst=1 back=0\n", text);
            Assert.Contains("M10.5.0/3|2024-10-27 02:59:59 Sun 301 43 43 AM dst=1 back=0\n", text);
            Assert.Contains("M10.5.0/3|2024-10-27 02:00:00 Sun 301 43 43 AM dst=0 back=0\n", text);
            Assert.Contains("EST5EDT,M3.2.0,M11.1.0|2024-07-03 05:46:40 Wed 185 26 27 AM dst=1 back=0\n", text);
            Assert.Contains("M4.1.0/3|2024-01-01 11:00:00 Mon 001 00 01 AM dst=1 back=0\n", text);
            Assert.Contains("NST3:30NDT,J60/2,300|2024-07-03 07:16:40 Wed 185 26 27 AM dst=1 back=0\n", text);
            Assert.Contains("config 20 11 dst=1\n", text);
            Assert.Contains("made=1738371600 125-1-1 1\n", text);
            Assert.Contains("rand 1481765933 1085377743 1270216262 of 2147483647\nseeded 966378722 1647308631\n", text);
            Assert.DoesNotContain("assert failed", text);   // configTime() with no network waits for one
        }
    }
}
