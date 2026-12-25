using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>The sketches of <see cref="SketchTimerTests"/>, compiled once.</summary>
    public sealed class SketchTimerFixture : IDisposable
    {
        /// <summary>esp_timer and Ticker beside a loop() that never waits.</summary>
        public const string EspTimers = @"
#include ""esp_timer.h""
#include ""esp_err.h""
#include ""esp_log.h""
#include <Ticker.h>

volatile int ticks = 0, singles = 0, inside = -1;
int64_t first = 0, worst = 0;
esp_timer_handle_t every, single, gone;

void tick(void*) {
  int64_t t = esp_timer_get_time();
  if (!ticks) first = t;
  int64_t late = t - (first + 1000LL * ticks);
  if (llabs(late) > worst) worst = llabs(late);
  ticks++;
}
void once(void* arg) { singles += (int)(intptr_t)arg; inside = esp_timer_is_active(single); }
void leave(void*) { esp_timer_delete(gone); singles += 100; }

struct Slow { int calls; esp_timer_handle_t h; } slow[2];
void slowly(void* arg) { Slow* s = (Slow*)arg; if (s->calls++ == 0) { uint32_t t0 = micros(); while (micros() - t0 < 4500) {} } }

int added = 0, onces = 0, turns = 0;
void add(int n) { added += n; }
Ticker a, b, c;

void spin(uint32_t us) { uint32_t t0 = micros(); while (micros() - t0 < us) {} }

esp_timer_handle_t made(esp_timer_cb_t fn, void* arg, bool skip = false) {
  esp_timer_create_args_t args = {};
  args.callback = fn;
  args.arg = arg;
  args.name = ""t"";
  args.skip_unhandled_events = skip;
  esp_timer_handle_t h = nullptr;
  ESP_ERROR_CHECK(esp_timer_create(&args, &h));
  return h;
}

void setup() {
  Serial.begin(115200);
  Serial.printf(""none=%d\n"", (int)esp_timer_create(NULL, &every));
  every = made(tick, NULL);
  single = made(once, (void*)7);
  int r1 = esp_timer_start_periodic(every, 1000);
  int r2 = esp_timer_start_periodic(every, 1000);
  uint64_t expiry = 0;
  Serial.printf(""start=%d again=%d delete=%d expiry=%d active=%d\n"", r1, r2, (int)esp_timer_delete(every),
                (int)esp_timer_get_expiry_time(every, &expiry), (int)esp_timer_is_active(every));
  esp_timer_start_once(single, 2500);
  spin(5000);
  Serial.printf(""singles=%d inside=%d active=%d stop=%d restart=%d\n"", singles, inside, (int)esp_timer_is_active(single),
                (int)esp_timer_stop(single), (int)esp_timer_restart(single, 100));
  esp_timer_start_once(single, 50000);
  int64_t t0 = esp_timer_get_time();
  int r3 = esp_timer_restart(single, 1000);
  esp_timer_get_expiry_time(single, &expiry);
  Serial.printf(""restart=%d in=%d\n"", r3, (int)((int64_t)expiry - t0) / 100);
  spin(1500);
  gone = made(leave, NULL);
  esp_timer_start_once(gone, 0);
  spin(200);
  Serial.printf(""singles=%d\n"", singles);
  for (int i = 0; i < 2; i++) {
    slow[i].h = made(slowly, &slow[i], i == 1);
    esp_timer_start_periodic(slow[i].h, 1000);
    spin(10200);
    esp_timer_stop(slow[i].h);
  }
  Serial.printf(""caught up=%d skipped=%d\n"", slow[0].calls, slow[1].calls);
  ticks = 0; worst = 0;
  a.attach_ms(10, add, 5);
  b.once(0.02f, [] { onces++; });
  c.attach_ms(3, [] { if (++turns == 4) c.detach(); });
  spin(95000);
  Serial.printf(""ticker added=%d once=%d turns=%d active=%d%d%d\n"", added, onces, turns, a.active(), b.active(), c.active());
  a.detach();
  Serial.printf(""ticks=%d worst=%d us\n"", ticks, (int)worst);
  spin(30000);
  Serial.printf(""after detach=%d\n"", added);
}
void loop() { delay(100); }
";

        /// <summary>FreeRTOS's timers, event groups, stream and message buffers, and the states of tasks.</summary>
        public const string Kernel = @"
#include ""freertos/stream_buffer.h""
#include ""freertos/message_buffer.h""
int counted = 0;
TickType_t t0;
volatile int firedAt = -1, pended = 0, deleted = 0;
StaticTimer_t room;
EventGroupHandle_t group;
StreamBufferHandle_t bytes;
MessageBufferHandle_t messages;

void onEvery(TimerHandle_t t) { int* n = (int*)pvTimerGetTimerID(t); if (++*n == 5) xTimerStop(t, 0); }
void onSingle(TimerHandle_t t) { firedAt = xTaskGetTickCount() - t0; Serial.printf(""in %s '%s' active=%d\n"", pcTaskGetName(NULL), pcTimerGetName(t), (int)xTimerIsTimerActive(t)); }
void onGone(TimerHandle_t t) { xTimerDelete(t, 0); deleted++; }
void later(void* p, uint32_t n) { pended += (int)(intptr_t)p * 10 + n; }

void meets(void* arg) {
  int me = (int)(intptr_t)arg;
  vTaskDelay(5 * me);
  EventBits_t got = xEventGroupSync(group, 1 << me, 0x0E, portMAX_DELAY);
  Serial.printf(""task %d at %d with %02x\n"", me, (int)(xTaskGetTickCount() - t0), (unsigned)got);
  vTaskDelete(NULL);
}
void sender(void*) {
  for (int i = 0; i < 10; i++) { char c = 'a' + i; xStreamBufferSend(bytes, &c, 1, portMAX_DELAY); vTaskDelay(1); }
  const char* words[] = { ""one"", ""a longer message"", ""x"" };
  for (const char* w : words) xMessageBufferSend(messages, w, strlen(w), portMAX_DELAY);
  vTaskDelete(NULL);
}
void idle(void*) { for (;;) vTaskDelay(1000); }

void setup() {
  Serial.begin(115200);
  TimerHandle_t every = xTimerCreate(""every"", pdMS_TO_TICKS(10), pdTRUE, &counted, onEvery);
  TimerHandle_t single = xTimerCreateStatic(""single"", pdMS_TO_TICKS(20), pdFALSE, NULL, onSingle, &room);
  xTimerStart(every, 0);
  Serial.printf(""active=%d inside=%d period=%d\n"", (int)xTimerIsTimerActive(every), (void*)single == (void*)&room, (int)xTimerGetPeriod(every));
  delay(95);
  Serial.printf(""counted=%d active=%d\n"", counted, (int)xTimerIsTimerActive(every));
  xTimerReset(every, 0);
  delay(25);
  int mid = counted;
  xTimerChangePeriod(every, 5, 0);
  delay(23);
  xTimerStop(every, 0);
  Serial.printf(""again=%d faster=%d\n"", mid, counted - mid);
  t0 = xTaskGetTickCount();
  xTimerStart(single, 0);
  delay(15);
  xTimerReset(single, 0);
  delay(40);
  Serial.printf(""fired at %d\n"", firedAt);
  xTimerStart(xTimerCreate(""gone"", 2, pdTRUE, NULL, onGone), 0);
  xTimerPendFunctionCall(later, (void*)4, 2, 0);
  delay(20);
  Serial.printf(""deleted=%d pended=%d\n"", deleted, pended);

  group = xEventGroupCreate();
  t0 = xTaskGetTickCount();
  for (int i = 1; i <= 3; i++) xTaskCreate(meets, ""meets"", 2048, (void*)(intptr_t)i, 1 + i, NULL);
  delay(30);
  Serial.printf(""left=%02x\n"", (unsigned)xEventGroupGetBits(group));
  t0 = xTaskGetTickCount();
  EventBits_t none = xEventGroupWaitBits(group, BIT4 | BIT5, pdTRUE, pdTRUE, 7);
  Serial.printf(""timeout=%02x after %d\n"", (unsigned)none, (int)(xTaskGetTickCount() - t0));
  xEventGroupSetBits(group, BIT4 | BIT0);
  EventBits_t any = xEventGroupWaitBits(group, BIT4 | BIT5, pdTRUE, pdFALSE, 0);
  Serial.printf(""any=%02x left=%02x\n"", (unsigned)any, (unsigned)xEventGroupGetBits(group));

  bytes = xStreamBufferCreate(16, 8);
  messages = xMessageBufferCreate(64);
  TaskHandle_t from;
  xTaskCreate(sender, ""sender"", 2048, NULL, 1, &from);
  char got[32] = { 0 };
  int n = xStreamBufferReceive(bytes, got, sizeof got, portMAX_DELAY);
  Serial.printf(""stream %d '%s'\n"", n, got);
  delay(10);
  Serial.printf(""rest %d state=%d\n"", (int)xStreamBufferReceive(bytes, got, sizeof got, 0), (int)eTaskGetState(from));
  Serial.printf(""next %d\n"", (int)xMessageBufferNextLengthBytes(messages));
  while ((n = xMessageBufferReceive(messages, got, 10, 5)) > 0 || xMessageBufferNextLengthBytes(messages) > 0) {
    if (n == 0) n = xMessageBufferReceive(messages, got, sizeof got, 0);
    got[n] = 0;
    Serial.printf(""message %d '%s'\n"", n, got);
  }

  static StaticSemaphore_t mroom;
  static StaticQueue_t qroom;
  static uint8_t items[4 * sizeof(int)];
  static StaticTask_t troom;
  static StackType_t stack[2048];
  SemaphoreHandle_t m = xSemaphoreCreateMutexStatic(&mroom);
  xSemaphoreTake(m, 0);
  QueueHandle_t q = xQueueCreateStatic(4, sizeof(int), items, &qroom);
  int v = 42, w = 0;
  xQueueSend(q, &v, 0);
  xQueueReceive(q, &w, 0);
  TaskHandle_t still = xTaskCreateStatic(idle, ""idle"", sizeof stack, NULL, 1, stack, &troom);
  delay(1);
  int blocked = eTaskGetState(still);
  vTaskSuspend(still);
  int suspended = eTaskGetState(still);
  vTaskDelete(still);
  delay(1);
  Serial.printf(""static %d mine=%d stack=%d states=%d%d%d\n"", w, xSemaphoreGetMutexHolder(m) == xTaskGetCurrentTaskHandle(), (int)sizeof stack, blocked, suspended, (int)eTaskGetState(still));
}
void loop() { delay(100); }
";

        /// <summary>The Pico's repeating timers and alarms, and Arduino-Pico's Ticker.</summary>
        public const string Pico = @"
#include <Ticker.h>
struct repeating_timer steady, spaced;
volatile int ticks = 0, spacedCalls = 0, chain = 0, added = 0, late = 0;
uint64_t first = 0;
volatile int64_t worst = 0;
bool tick(struct repeating_timer*) {
  uint64_t t = time_us_64();
  if (!ticks) first = t;
  int64_t d = (int64_t)(t - (first + 1000ull * ticks));
  if (llabs(d) > worst) worst = llabs(d);
  ticks++;
  return true;
}
bool spacedTick(struct repeating_timer* t) { busy_wait_us_32(300); return ++spacedCalls < *(int*)t->user_data; }
int64_t again(alarm_id_t, void* p) { chain += (int)(intptr_t)p; return chain < 9 ? -500 : 0; }
int64_t never(alarm_id_t, void*) { late = 1; return 0; }
Ticker a;
void spin(uint32_t us) { uint32_t t0 = time_us_32(); while (time_us_32() - t0 < us) {} }
int most = 10;
void setup() {
  Serial.begin(115200);
  bool ok = add_repeating_timer_ms(-1, tick, NULL, &steady);
  spin(20500);
  bool stopped = cancel_repeating_timer(&steady), twice = cancel_repeating_timer(&steady);
  Serial.printf(""ok=%d ticks=%d worst=%d us cancel=%d%d\n"", ok, ticks, (int)worst, stopped, twice);
  add_repeating_timer_us(1000, spacedTick, &most, &spaced);
  spin(9000);
  int before = spacedCalls;
  spin(9000);
  Serial.printf(""spaced=%d then %d id=%d\n"", before, spacedCalls, (int)spaced.alarm_id);
  alarm_id_t id = add_alarm_in_us(1000, again, (void*)3, true);
  int64_t left = remaining_alarm_time_us(id);
  spin(3000);
  Serial.printf(""left=%d chain=%d gone=%d\n"", (int)(left + 50) / 100, chain, (int)remaining_alarm_time_us(id));
  alarm_id_t ids[17];
  for (int i = 0; i < 17; i++) ids[i] = add_alarm_in_ms(5, never, NULL, true);
  int held = 0;
  for (int i = 0; i < 17; i++) held += cancel_alarm(ids[i]);
  sleep_ms(8);
  Serial.printf(""held=%d last=%d late=%d past=%d\n"", held, (int)ids[16], late, (int)add_alarm_at(get_absolute_time(), never, NULL, false));
  a.attach_ms(10, +[](int n) { added += n; }, 2);
  spin(45000);
  a.detach();
  spin(20000);
  Serial.printf(""ticker=%d active=%d\n"", added, a.active());
}
void loop() { delay(100); }
";

        public SketchTimerFixture()
        {
            OutputDir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-timers", Guid.NewGuid().ToString("N").Substring(0, 8));
            if (!Esp32SketchCompiler.IsToolchainAvailable) return;
            var sources = new Dictionary<string, (string Source, string Target)> { ["esp"] = (EspTimers, ""), ["kernel"] = (Kernel, ""), ["pico"] = (Pico, "rp2040") };
            var results = new ConcurrentDictionary<string, Esp32BuildResult>();
            Parallel.ForEach(sources, kv =>
            {
                var compiler = new Esp32SketchCompiler();
                if (kv.Value.Target.Length > 0) compiler.Target = kv.Value.Target;
                results[kv.Key] = compiler.Compile(kv.Value.Source, Path.Combine(OutputDir, kv.Key));
            });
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
    /// [cizim-zamanlayici] The timers a sketch sets in software: ESP-IDF's esp_timer, the Ticker library, FreeRTOS's xTimer and the
    /// Pico's alarms, with FreeRTOS's event groups and stream buffers. What they do is counted beside a loop() that never waits, with
    /// the sketch in the app's process (a thread per task) and in its own (one thread for all).
    /// </summary>
    [Trait("Category", "Firmware")]
    public class SketchTimerTests : IClassFixture<SketchTimerFixture>
    {
        private readonly SketchTimerFixture _fx;
        private readonly ITestOutputHelper _out;

        public SketchTimerTests(SketchTimerFixture fixture, ITestOutputHelper output)
        {
            _fx = fixture;
            _out = output;
        }

        private string Run(string key, double seconds)
        {
            var build = _fx.Builds[key];
            Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
            string own = Run(build, key, false, seconds), shared = Run(build, key, true, seconds);
            _out.WriteLine(shared);
            Assert.Equal(own, shared);
            return shared;
        }

        private static string Run(Esp32BuildResult build, string key, bool apart, double seconds)
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic { Title = key };
            var part = sch.AddPart(lib, key == "pico" ? Rp2040Parts.PicoId : Esp32Parts.DevKitCId, new GridPoint(0, 0));
            var pin = lib.Get(part.PartId).Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal));
            sch.Labels.Add(new NetLabel { Name = "GND", Position = part.Transform(pin.X, pin.Y) });
            var compiled = CircuitCompiler.Compile(sch, lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize(InitialState.OperatingPoint);
            var serial = new StringBuilder();
            using var board = new Esp32CoSimulation(build.DllPath!, compiled, "U1", null, new Esp32Options { BootDelay = 0.05, Isolate = apart });
            board.SerialOutput += s => serial.Append(s);
            const double slice = 100e-6;
            for (int i = 0; i < (int)Math.Round(seconds / slice); i++)
            {
                board.Advance(slice, sim.Time);
                sim.Step(slice);
            }

            return serial.ToString().Replace("\r", "");
        }

        /// <summary>
        /// A 1 ms esp_timer keeps its microsecond beside a busy loop(), a one-shot fires once and may be started again or deleted by its
        /// own callback, and a periodic one held up for 4.5 ms makes its missed calls up, or skips them when it was told to.
        /// </summary>
        [Esp32Fact]
        public void EspTimerAndTickerCallOnTheirMicrosecond()
        {
            string text = Run("esp", 0.35);
            Assert.Contains("none=258\n", text);
            Assert.Contains("start=0 again=259 delete=259 expiry=262 active=1\n", text);
            Assert.Contains("singles=7 inside=1 active=0 stop=259 restart=259\n", text);
            Assert.Contains("restart=0 in=10\n", text);
            Assert.Contains("singles=114\n", text);
            Assert.Contains("caught up=10 skipped=6\n", text);
            Assert.Contains("ticker added=45 once=1 turns=4 active=100\n", text);
            var m = System.Text.RegularExpressions.Regex.Match(text, @"ticks=(\d+) worst=(\d+) us");
            Assert.True(m.Success, text);
            Assert.InRange(int.Parse(m.Groups[1].Value), 94, 96);
            Assert.InRange(int.Parse(m.Groups[2].Value), 0, 20);     // another timer's callback before it at the most
            Assert.Contains("after detach=45\n", text);
        }

        /// <summary>FreeRTOS's timers on the tick, and what tasks wait on besides queues: each value is the kernel's for the same calls.</summary>
        [Esp32Fact]
        public void KernelTimersEventGroupsAndBuffersKeepTheKernelsRules()
        {
            string text = Run("kernel", 0.6);
            Assert.Contains("active=1 inside=1 period=10\n", text);
            Assert.Contains("counted=5 active=0\n", text);           // stopped by its own callback at the fifth
            Assert.Contains("again=7 faster=4\n", text);
            Assert.Contains("in Tmr Svc 'single' active=0\n", text);
            Assert.Contains("fired at 35\n", text);                  // 15 ms after the start it was set back to 20
            Assert.Contains("deleted=1 pended=42\n", text);
            foreach (int task in new[] { 1, 2, 3 }) Assert.Contains($"task {task} at 15 with 0e\n", text);   // all go on when the last has come
            Assert.Contains("left=00\n", text);
            Assert.Contains("timeout=00 after 7\n", text);
            Assert.Contains("any=11 left=01\n", text);
            Assert.Contains("stream 8 'abcdefgh'\n", text);          // the reader wakes at the trigger level
            Assert.Contains("rest 2 state=4\n", text);
            Assert.Contains("next 3\n", text);
            Assert.Contains("message 3 'one'\nmessage 16 'a longer message'\nmessage 1 'x'\n", text);
            Assert.Contains("static 42 mine=1 stack=2048 states=234\n", text);
        }

        /// <summary>
        /// A negative delay keeps the starts apart and a positive one the end from the next start; an alarm goes on from its last time;
        /// the default pool holds sixteen.
        /// </summary>
        [Esp32Fact]
        public void ThePicosAlarmsAndRepeatingTimersFollowItsSdk()
        {
            string text = Run("pico", 0.35);
            var m = System.Text.RegularExpressions.Regex.Match(text, @"ok=1 ticks=20 worst=(\d+) us cancel=10\n");
            Assert.True(m.Success, text);
            Assert.InRange(int.Parse(m.Groups[1].Value), 0, 5);
            Assert.Contains("spaced=7 then 10 id=0\n", text);        // 1000 us + 1300 us each
            Assert.Contains("left=10 chain=9 gone=-1\n", text);
            Assert.Contains("held=16 last=-1 late=0 past=0\n", text);
            Assert.Contains("ticker=8 active=0\n", text);
        }
    }
}
