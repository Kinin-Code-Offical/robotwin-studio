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
    /// <summary>The sketches of <see cref="SketchTaskTests"/>, compiled once.</summary>
    public sealed class SketchTaskFixture : IDisposable
    {
        /// <summary>Three tasks, a queue, a semaphore, a timer, and exceptions held over a wait by two tasks at once.</summary>
        public const string Tasks = @"
#include <Arduino.h>
QueueHandle_t q;
SemaphoreHandle_t m;
volatile int ticks = 0;
void IRAM_ATTR tick() { ticks++; }

int held(int mine, int wait) {
  try { throw mine; }
  catch (int e) {
    try { vTaskDelay(wait); throw; }     // the other task throws and catches its own meanwhile
    catch (int again) { return again == e ? again : -1; }
  }
  return -2;
}

void maker(void* arg) {
  int base = (int)(intptr_t)arg;
  for (int i = 0; i < 40; i++) {
    int v = held(base + i, 1 + i % 3);
    xQueueSend(q, &v, portMAX_DELAY);
  }
  vTaskDelete(NULL);
}

void setup() {
  Serial.begin(115200);
  q = xQueueCreate(4, sizeof(int));
  m = xSemaphoreCreateMutex();
  hw_timer_t* t = timerBegin(1000000);
  timerAttachInterrupt(t, tick);
  timerAlarm(t, 7000, true, 0);
  xTaskCreate(maker, ""a"", 4096, (void*)100, 2, NULL);
  xTaskCreate(maker, ""b"", 4096, (void*)1000, 3, NULL);
}

void loop() {
  static long sum = 0;
  static int n = 0;
  int v;
  if (xQueueReceive(q, &v, pdMS_TO_TICKS(20))) {
    xSemaphoreTake(m, portMAX_DELAY);
    sum += v; n++;
    if (n % 8 == 0) Serial.printf(""%lu n=%d sum=%ld ticks=%d\n"", micros(), n, sum, ticks);
    xSemaphoreGive(m);
  } else if (n == 80) {
    Serial.printf(""all n=%d sum=%ld\n"", n, sum);
    n++;
  }
}
";

        /// <summary>Two tasks counting in a variable of their own.</summary>
        public const string PerTask = @"
thread_local int mine = 0;
void counter(void* arg) {
  for (int i = 0; i < 20; i++) { mine++; vTaskDelay(1); }
  Serial.printf(""%s=%d\n"", (const char*)arg, mine);
  vTaskDelete(NULL);
}
void setup() {
  Serial.begin(115200);
  xTaskCreate(counter, ""a"", 4096, (void*)""a"", 1, NULL);
  xTaskCreate(counter, ""b"", 4096, (void*)""b"", 1, NULL);
}
void loop() { delay(10); }
";

        /// <summary>A loop that never calls the chip's functions, in a macro, where no computing time is counted: only the computer's clock can end it.</summary>
        public const string Hangs = @"
#define SPIN { volatile unsigned x = 0; for (;;) x = x + 1; }
struct Left { ~Left() { Serial.println(""left""); } };
void other(void*) { Left l; for (;;) vTaskDelay(5); }
void setup() {
  Serial.begin(115200);
  Serial.printf(""up reason=%d\n"", (int)esp_reset_reason());
  xTaskCreate(other, ""other"", 4096, NULL, 1, NULL);
}
void loop() {
  delay(20);
  if (millis() > 60) SPIN
}
";

        /// <summary>The loop's thread is off the core for 0.9 s once, as on a loaded computer, and then for 4 s.</summary>
        public const string Held = @"
extern ""C"" __declspec(dllimport) void __stdcall Sleep(unsigned long ms);
RTC_NOINIT_ATTR int n;
void setup() {
  Serial.begin(115200);
  if (esp_reset_reason() == ESP_RST_POWERON) n = 0;
  Serial.printf(""up %d reason=%d\n"", ++n, (int)esp_reset_reason());
}
void loop() {
  delay(20);
  if (n > 1) return;
  Sleep(900);
  Serial.printf(""went on %d\n"", n);
  delay(20);
  Sleep(4000);
}
";

        /// <summary>[yigin-payi] A task runs out of its stack while something else looks at the fault first, on what is left of that stack: 12 KB of it.</summary>
        private const string Deep = @"
extern ""C"" __declspec(dllimport) void* __stdcall AddVectoredExceptionHandler(unsigned long, long(__stdcall*)(void*));
extern ""C"" __declspec(dllimport) unsigned long __stdcall RemoveVectoredExceptionHandler(void*);
void* looks;
struct Faults { unsigned long* record; void* context; };
__declspec(noinline) void takes() { volatile char room[12000]; for (int i = 11999; i >= 0; i -= 256) room[i] = 1; }
long __stdcall first(void* p) {
  if (*((Faults*)p)->record != 0xC00000FDul) return 0;
  RemoveVectoredExceptionHandler(looks);
  takes();
  return 0;
}
volatile int stop = 0;
int down(int n) { volatile char a[200]; a[n % 200] = 1; if (stop) return 1; int r = down(n + 1); return r + a[n % 200]; }
void dive(void*) {
  looks = AddVectoredExceptionHandler(1, first);
  Serial.println(down(1));
  vTaskDelete(NULL);
}
void setup() {
  Serial.begin(115200);
  Serial.println(""up"");
  xTaskCreatePinnedToCore(dive, ""diving"", 4096, NULL, 1, NULL, 1);
}
void loop() { delay(10); }
";

        /// <summary>A task beside the loop dies, in turn, of a store to nowhere, a load from nowhere, a division by nought and a stack without end.</summary>
        public const string Dies = @"
#include <Preferences.h>
volatile int* nowhere = nullptr;
volatile int nought = 0;
int deep(int n) { volatile char room[2000]; room[n % 2000] = (char)n; return deep(n + 1) + room[(n + 1) % 2000]; }
void dying(void* arg) {
  vTaskDelay(10);
  switch ((int)(intptr_t)arg) {
    case 0: *nowhere = 1; break;
    case 1: Serial.println(*nowhere); break;
    case 2: Serial.println(7 / nought); break;
    case 3: Serial.println(deep(0)); break;
  }
  vTaskDelete(NULL);
}
void setup() {
  Serial.begin(115200);
  Preferences p;
  p.begin(""n"");
  int n = p.getInt(""n"", 0);
  p.putInt(""n"", n + 1);
  p.end();
  Serial.printf(""up %d reason=%d\n"", n, (int)esp_reset_reason());
  xTaskCreate(dying, ""dying"", 4096, (void*)(intptr_t)n, 2, NULL);
}
void loop() { delay(3); }
";

        public const string Waits = @"
void setup() { Serial.begin(115200); pinMode(2, OUTPUT); }
void loop() {
  digitalWrite(2, !digitalRead(2));
  Serial.printf(""%lu\n"", millis());
  delay(50);
}
";

        public SketchTaskFixture()
        {
            OutputDir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-tasks", Guid.NewGuid().ToString("N").Substring(0, 8));
            if (!Esp32SketchCompiler.IsToolchainAvailable) return;
            var sources = new Dictionary<string, string> { ["tasks"] = Tasks, ["pertask"] = PerTask, ["hangs"] = Hangs, ["dies"] = Dies, ["waits"] = Waits };
            if (OperatingSystem.IsWindows()) (sources["held"], sources["deep"]) = (Held, Deep);
            var compiler = new Esp32SketchCompiler();
            var results = new ConcurrentDictionary<string, Esp32BuildResult>();
            Parallel.ForEach(sources, kv => results[kv.Key] = compiler.Compile(kv.Value, Path.Combine(OutputDir, kv.Key)));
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
    /// [cizim-lif] [bos-dilim] In a process of its own a sketch's tasks share one thread and slices in which all of them wait are not run:
    /// everything it does stays as it is with a thread per task, run slice by slice in the app's process.
    /// </summary>
    [Trait("Category", "Firmware")]
    public class SketchTaskTests : IClassFixture<SketchTaskFixture>
    {
        private readonly SketchTaskFixture _fx;
        private readonly ITestOutputHelper _out;

        public SketchTaskTests(SketchTaskFixture fixture, ITestOutputHelper output)
        {
            _fx = fixture;
            _out = output;
        }

        private (string Serial, int Boots, long Skipped) Run(string key, bool apart, double seconds, int watchdogMs = 2000)
        {
            var build = _fx.Builds[key];
            Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
            var lib = PartLibrary.Default;
            var sch = new Schematic { Title = key };
            var part = sch.AddPart(lib, Esp32Parts.DevKitCId, new GridPoint(0, 0));
            var pin = lib.Get(part.PartId).FindPin("GND2")!;
            sch.Labels.Add(new NetLabel { Name = "GND", Position = part.Transform(pin.X, pin.Y) });
            var compiled = CircuitCompiler.Compile(sch, lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            var serial = new StringBuilder();
            using var board = new Esp32CoSimulation(build.DllPath!, compiled, "U1", null, new Esp32Options { BootDelay = 0.05, Isolate = apart, WatchdogMilliseconds = watchdogMs });
            board.SerialOutput += s => serial.Append(s);
            const double slice = 100e-6;
            for (int i = 0; i < (int)Math.Round(seconds / slice); i++)
            {
                board.Advance(slice, sim.Time);
                sim.Step(slice);
            }

            return (serial.ToString(), board.BootCount, board.SlicesSkipped);
        }

        [Esp32Fact]
        public void TasksThatShareAThreadDoWhatTasksWithTheirOwnDo()
        {
            var own = Run("tasks", false, 0.6);
            var shared = Run("tasks", true, 0.6);
            _out.WriteLine(shared.Serial);
            Assert.Contains($"all n=80 sum={Enumerable.Range(0, 40).Sum(i => 1100 + 2 * i)}", shared.Serial);   // every exception came back to the task that threw it
            Assert.Equal(own.Serial, shared.Serial);
            Assert.Equal(0, own.Skipped);
        }

        [Esp32Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AVariablePerThreadIsEachTasksOwn(bool apart)
        {
            var run = Run("pertask", apart, 0.3);
            Assert.Contains("a=20", run.Serial);
            Assert.Contains("b=20", run.Serial);
        }

        /// <summary>The thread is taken from a task that never gives it back: the chip's watchdog says so and the board starts again.</summary>
        [Esp32Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ATaskThatHangsRebootsItsBoard(bool apart)
        {
            var run = Run("hangs", apart, 0.4, 300);
            _out.WriteLine(run.Serial);
            Assert.True(run.Boots >= 3, "boots: " + run.Boots);
            Assert.Contains("loopTask ran for more than 300 ms without calling the Arduino API", run.Serial);
            Assert.Contains("up reason=6", run.Serial);
        }

        /// <summary>
        /// [yuk-bekcisi] What counts is the time on a core: a task the computer let wait for 0.9 s has not hung (it was reset for its turn coming late),
        /// and one that waits for what never comes is given up all the same.
        /// </summary>
        [Esp32Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ATaskTheComputerLetsWaitHasNotHung(bool apart)
        {
            if (!OperatingSystem.IsWindows()) return;
            var run = Run("held", apart, 0.4, 300);
            _out.WriteLine(run.Serial);
            Assert.Contains("went on 1", run.Serial);
            Assert.Contains("up 2 reason=6", run.Serial);
            Assert.DoesNotContain("went on 2", run.Serial);
        }

        /// <summary>A crash ends the board's run as the chip's does, whoever's stack it happened on, and the next one is found as well.</summary>
        [Esp32Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ATaskThatCrashesPanicsAndRebootsItsBoard(bool apart)
        {
            var run = Run("dies", apart, 1.2);
            _out.WriteLine(run.Serial);
            Assert.Contains("panic'ed (StoreProhibited)", run.Serial);
            Assert.Contains("panic'ed (LoadProhibited)", run.Serial);
            Assert.Contains("panic'ed (IntegerDivideByZero)", run.Serial);
            Assert.Contains("A stack overflow in task dying has been detected", run.Serial);
            for (int n = 1; n < 5; n++) Assert.Contains($"up {n} reason=4", run.Serial);
            Assert.DoesNotContain("simulator: the sketch", run.Serial);
            Assert.Equal(5, run.Boots);
        }

        /// <summary>
        /// [yigin-payi] What handles a stack that ran out runs on that stack: room for it is kept, or the sketch's process (or the app, where the
        /// sketch runs in it) ends there. How much it takes is the computer's: its processor's registers alone are kilobytes.
        /// </summary>
        [Esp32Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStackThatRanOutLeavesRoomToSaySo(bool apart)
        {
            if (!OperatingSystem.IsWindows()) return;
            var run = Run("deep", apart, 0.4);
            _out.WriteLine(run.Serial);
            Assert.Contains("A stack overflow in task diving has been detected", run.Serial);
            Assert.DoesNotContain("simulator: the sketch", run.Serial);
            Assert.True(run.Boots >= 2, "boots: " + run.Boots);
        }

        [Esp32Fact]
        public void SlicesInWhichEverythingWaitsAreNotRun()
        {
            var own = Run("waits", false, 1.0);
            var apart = Run("waits", true, 1.0);
            _out.WriteLine($"{apart.Skipped} of 10000 slices not run");
            Assert.Equal(own.Serial, apart.Serial);
            Assert.InRange(Regex.Matches(apart.Serial, @"(?m)^\d+\r?$").Count, 15, 20);
            Assert.InRange(apart.Skipped, 9000, 10000);
        }
    }
}
