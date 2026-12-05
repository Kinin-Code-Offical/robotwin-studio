using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
    /// [h-esp32-hesap-zamani] The fast mode's sketch sees its own computing take time on its own clock: a CRC over 4 KB that
    /// the chip takes about a millisecond for read 0 µs before, so a PID's dt, a timeout or a sample rate measured with
    /// micros() was wrong. The estimate is the same from run to run, and the loop's cost grows with its work.
    /// </summary>
    public class Esp32ComputeTimeTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-esp32-cost-" + Guid.NewGuid().ToString("N"));

        public Esp32ComputeTimeTests(ITestOutputHelper output) => _out = output;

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

        private const string Sketch = @"
static uint8_t buf[4096];
uint32_t crc(int n) {
  uint32_t c = 0xFFFFFFFFu;
  for (int i = 0; i < n; i++) {
    c ^= buf[i];
    for (int k = 0; k < 8; k++) c = (c >> 1) ^ (0xEDB88320u & (0u - (c & 1u)));
  }
  return ~c;
}
void setup() { Serial.begin(115200); for (int i = 0; i < 4096; i++) buf[i] = (uint8_t)(i * 7); }
void loop() {
  uint32_t t0 = micros(); uint32_t a = crc(1024); uint32_t t1 = micros(); uint32_t b = crc(4096); uint32_t t2 = micros();
  Serial.printf(""small=%lu big=%lu sum=%08lx\n"", (unsigned long)(t1 - t0), (unsigned long)(t2 - t1), (unsigned long)(a ^ b));
  delay(5);
}
";

        private (long Small, long Big) Run()
        {
            var w = WorldExamples.TrafficLight(PartLibrary.Default);
            var esp = w.Objects.First(o => o.PartId?.StartsWith("esp32", StringComparison.OrdinalIgnoreCase) == true);
            esp.Parameters.Remove("firmware");
            esp.Firmware = new FirmwareSource { FileName = "crc.ino", Target = "esp32:esp32:esp32", Source = Sketch };
            using var runner = new WorldRunner(w, new RunnerOptions { Esp32Builder = Esp32SketchCache.Builder(_dir) });
            runner.Step(0.5);
            string serial = string.Concat(runner.ReadSerial(null, false).Values);
            var m = Regex.Matches(serial, @"small=(\d+) big=(\d+)").Cast<Match>().ToList();
            Assert.NotEmpty(m);
            _out.WriteLine($"{m.Count} rounds; first: small {m[0].Groups[1].Value} µs, big {m[0].Groups[2].Value} µs");
            return (long.Parse(m[0].Groups[1].Value), long.Parse(m[0].Groups[2].Value));
        }

        [Fact]
        public void ASketchsOwnComputingTakesTimeOnItsClock()
        {
            if (!Esp32SketchCompiler.IsToolchainAvailable) return;   // no MSVC here: the fast mode does not build
            var first = Run();
            Assert.InRange(first.Small, 100, 2000);   // the chip: about 0.25 ms for 1 KB (57 cycles a byte at 240 MHz)
            Assert.InRange((double)first.Big / first.Small, 3.5, 4.5);   // four times the work, four times the time
            Assert.Equal(first, Run());   // the same from run to run, whatever the host's load
        }
    }
}
