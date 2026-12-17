using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    /// [esp32-linux] The fast mode gives the same run on Windows (MSVC) and Linux (g++): the serial text and every pin change at
    /// its nanosecond, against a record kept in the repository (Fixtures/esp32-golden.json). RW_ESP32_GOLDEN=record writes it
    /// anew (on Windows), after a change that is meant to move them.
    /// </summary>
    [Trait("Category", "Firmware")]
    public class Esp32GoldenTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-esp32-golden-" + Guid.NewGuid().ToString("N"));

        public Esp32GoldenTests(ITestOutputHelper output) => _out = output;

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // What the two compilers and C libraries could answer differently: the width of long and its overflow, a double's place
        // in a struct, printf, float text, the heap's count, tasks, a timer, an interrupt, random numbers, the computing's time.
        private const string Features = @"
struct Mixed { char a; double b; char c; int64_t d; };
QueueHandle_t q;
hw_timer_t* timer = NULL;
volatile int ticks = 0, edges = 0;
void IRAM_ATTR onTimer() { ticks++; digitalWrite(18, ticks & 1); }
void IRAM_ATTR onEdge() { edges++; }
void producer(void*) {
  for (int i = 0; ; i++) { xQueueSend(q, &i, portMAX_DELAY); digitalWrite(19, i & 1); vTaskDelay(pdMS_TO_TICKS(7)); }
}
uint32_t crc(int n) {
  uint32_t c = 0xFFFFFFFFu;
  for (int i = 0; i < n; i++) { c ^= (uint8_t)(i * 7); for (int k = 0; k < 8; k++) c = (c >> 1) ^ (0xEDB88320u & (0u - (c & 1u))); }
  return ~c;
}
void setup() {
  Serial.begin(115200);
  pinMode(18, OUTPUT); pinMode(19, OUTPUT); pinMode(21, OUTPUT);
  Serial.printf(""long %u mixed %u\n"", (unsigned)sizeof(long), (unsigned)sizeof(Mixed));
  unsigned long a = 5, b = 4294967290UL;
  long n = -5;
  Serial.printf(""wrap %lu %ld %lx\n"", a - b, n, (unsigned long)n);
  Serial.println(a - b);
  Serial.println(n);
  Serial.println(3.14159, 4);
  String text = String(2.5f, 3); text += ""|""; text += String(-17); text += ""|""; text += String(255, HEX);
  Serial.println(text);
  Serial.printf(""%6.2f|%-5d|%05d|%e\n"", 12.345, 42, 42, 0.00012345);
  uint32_t before = ESP.getFreeHeap();
  void* p = malloc(1000);
  Serial.printf(""heap %u\n"", (unsigned)(before - ESP.getFreeHeap()));
  free(p);
  randomSeed(7);
  long r1 = random(1000), r2 = random(1000), r3 = random(10, 20);   // one call a statement: a compiler may order arguments as it likes
  Serial.printf(""random %ld %ld %ld\n"", r1, r2, r3);
  q = xQueueCreate(4, sizeof(int));
  xTaskCreate(producer, ""producer"", 2048, NULL, 2, NULL);
  attachInterrupt(digitalPinToInterrupt(18), onEdge, RISING);
  timer = timerBegin(1000000);
  timerAttachInterrupt(timer, &onTimer);
  timerAlarm(timer, 3000, true, 0);
}
void loop() {
  int v;
  if (xQueueReceive(q, &v, pdMS_TO_TICKS(50))) {
    uint32_t t0 = micros(); uint32_t c = crc(64 + v); uint32_t t1 = micros();
    digitalWrite(21, v & 1);
    unsigned long ms = millis(); int seen = ticks;
    if (v % 10 == 0) Serial.printf(""%d %08lx us=%lu ms=%lu ticks=%d\n"", v, (unsigned long)c, (unsigned long)(t1 - t0), ms, seen);
  }
}
";

        private JsonObject Run(string? sketch, double seconds)
        {
            var w = WorldExamples.TrafficLight(PartLibrary.Default);
            if (sketch != null)
            {
                var esp = w.Objects.First(o => o.PartId?.StartsWith("esp32", StringComparison.OrdinalIgnoreCase) == true);
                esp.Parameters.Remove("firmware");
                esp.Firmware = new FirmwareSource { FileName = "golden.ino", Target = "esp32:esp32:esp32", Source = sketch };
            }

            using var runner = new WorldRunner(w, new RunnerOptions { Esp32Builder = Esp32SketchCache.Builder(_dir, Array.Empty<string>()) });
            var edges = new List<string>();
            foreach (var esp32 in runner.Boards.Select(b => b.Esp).Where(b => b != null))
                esp32!.PinChanged += (t, gpio, on) => edges.Add(Math.Round(t * 1e9).ToString("F0", CultureInfo.InvariantCulture) + " " + gpio + (on ? " 1" : " 0"));
            runner.Step(seconds);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string serial = string.Concat(runner.ReadSerial(null, false).Values).Replace("\r", string.Empty);
            return new JsonObject
            {
                ["serial"] = new JsonArray(serial.Split('\n').Select(l => (JsonNode)l!).ToArray()),
                ["edges"] = new JsonArray(edges.Select(l => (JsonNode)l!).ToArray()),
            };
        }

        private static string RecordPath()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "CoreSim", "tests"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "CoreSim", "tests", "RobotTwin.CoreSim.Tests", "Fixtures", "esp32-golden.json");
        }

        /// <summary>
        /// A char is unsigned on the chips (Xtensa's, RISC-V's and ARM's GCC: DEFAULT_SIGNED_CHAR 0) and was signed in the fast
        /// mode on x86: a byte of 200 read into a char was -56, so a test such as c &gt; 127 took the other branch than on the board.
        /// </summary>
        [Esp32Fact]
        public void ACharIsUnsignedAsOnTheChip()
        {
            const string sketch = @"
#include <limits.h>
void setup() {
  Serial.begin(115200);
  volatile char c = (char)200;
  int v = c;
  Serial.printf(""char %d %d %d %d\n"", v, (int)CHAR_MIN, (int)CHAR_MAX, c > 127 ? 1 : 0);
}
void loop() { delay(100); }
";
            var serial = Run(sketch, 1.0)["serial"]!.AsArray().Select(n => (string)n!).ToList();
            _out.WriteLine(string.Join(" | ", serial));
            Assert.Contains("char 200 0 255 1", serial);
        }

        [Esp32Fact]
        public void TheSameSketchesRunTheSameOnWindowsAndLinux()
        {
            var now = new JsonObject { ["features"] = Run(Features, 1.0), ["traffic-light"] = Run(null, 12.0) };
            if (Environment.GetEnvironmentVariable("RW_ESP32_GOLDEN") == "record")
            {
                File.WriteAllText(RecordPath(), now.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n") + "\n");
                return;
            }

            var golden = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "esp32-golden.json")))!.AsObject();
            foreach (var run in now)
                foreach (string part in new[] { "serial", "edges" })
                {
                    var want = golden[run.Key]![part]!.AsArray().Select(n => (string)n!).ToList();
                    var got = run.Value![part]!.AsArray().Select(n => (string)n!).ToList();
                    Assert.True(want.Count > 3, run.Key + " " + part + " is empty in the record");
                    for (int i = 0; i < Math.Min(want.Count, got.Count); i++)
                        Assert.True(want[i] == got[i], $"{run.Key}, {part}, line {i + 1}: recorded \"{want[i]}\", now \"{got[i]}\"");
                    Assert.Equal(want.Count, got.Count);
                }
        }
    }
}
