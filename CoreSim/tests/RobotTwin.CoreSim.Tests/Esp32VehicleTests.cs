using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// A vehicle an ESP32 drives by its motors' encoders: the chip's pulse counter reads them, its PWM channels feed a bridge at the
    /// chip's own 3.3 V. The counter was only tried on a motor on a table, and the vehicles only with a 5 V board.
    /// </summary>
    [Trait("Category", "Firmware")]
    public class Esp32VehicleTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public Esp32VehicleTests(ITestOutputHelper output) => _out = output;

        /// <summary>A turn of the wheels ahead (28 edges a turn of the motor, 100 turns of it), a stop of half a second and a turn back: the Uno's sketch (Fixtures/encoder-drive.ino) with the chip's counters for its interrupts.</summary>
        private const string Sketch = @"
#include ""driver/pulse_cnt.h""
const int A[2] = {34, 32}, B[2] = {35, 33}, IN1[2] = {25, 27}, IN2[2] = {26, 14}, PWM[2] = {18, 19}, TURN = 2800;
pcnt_unit_handle_t unit[2];
int count(int k) { int c = 0; pcnt_unit_get_count(unit[k], &c); return c; }
void drive(int k, int duty) {
  digitalWrite(IN1[k], duty > 0);
  digitalWrite(IN2[k], duty < 0);
  ledcWrite(PWM[k], min(abs(duty), 1023));
}
void stopBoth() {
  for (int k = 0; k < 2; k++) { digitalWrite(IN1[k], HIGH); digitalWrite(IN2[k], HIGH); ledcWrite(PWM[k], 1023); }
}
void go(int target, float speed) {   // counts a 20 ms, as the Uno's sketch holds them
  float held[2] = {0, 0};
  int last[2] = {count(0), count(1)};
  TickType_t next = xTaskGetTickCount();
  while (true) {
    int n[2] = {count(0), count(1)};
    bool there = true;
    for (int k = 0; k < 2; k++) {
      if ((target - n[k]) * (speed > 0 ? 1 : -1) > 0) there = false;
      float error = speed - 0.05f * (n[k] - n[1 - k]) - (n[k] - last[k]);
      last[k] = n[k];
      held[k] = constrain(held[k] + 2.0f * error, -1023.0f, 1023.0f);
      drive(k, (int)(held[k] + 4.0f * error));
    }
    if (there) break;
    vTaskDelayUntil(&next, pdMS_TO_TICKS(20));
  }
  stopBoth();
  delay(500);
}
void setup() {
  Serial.begin(115200);
  for (int k = 0; k < 2; k++) {
    pinMode(IN1[k], OUTPUT); pinMode(IN2[k], OUTPUT);
    ledcAttach(PWM[k], 20000, 10);
    pcnt_unit_config_t u = {}; u.low_limit = -32000; u.high_limit = 32000;
    ESP_ERROR_CHECK(pcnt_new_unit(&u, &unit[k]));
    pcnt_chan_config_t a = {}; a.edge_gpio_num = A[k]; a.level_gpio_num = B[k];
    pcnt_chan_config_t b = {}; b.edge_gpio_num = B[k]; b.level_gpio_num = A[k];
    pcnt_channel_handle_t ca, cb;
    ESP_ERROR_CHECK(pcnt_new_channel(unit[k], &a, &ca));
    ESP_ERROR_CHECK(pcnt_new_channel(unit[k], &b, &cb));
    pcnt_channel_set_edge_action(ca, PCNT_CHANNEL_EDGE_ACTION_DECREASE, PCNT_CHANNEL_EDGE_ACTION_INCREASE);
    pcnt_channel_set_level_action(ca, PCNT_CHANNEL_LEVEL_ACTION_KEEP, PCNT_CHANNEL_LEVEL_ACTION_INVERSE);
    pcnt_channel_set_edge_action(cb, PCNT_CHANNEL_EDGE_ACTION_INCREASE, PCNT_CHANNEL_EDGE_ACTION_DECREASE);
    pcnt_channel_set_level_action(cb, PCNT_CHANNEL_LEVEL_ACTION_KEEP, PCNT_CHANNEL_LEVEL_ACTION_INVERSE);
    ESP_ERROR_CHECK(pcnt_unit_enable(unit[k]));
    ESP_ERROR_CHECK(pcnt_unit_clear_count(unit[k]));
    ESP_ERROR_CHECK(pcnt_unit_start(unit[k]));
  }
  stopBoth();
  delay(300);
  go(TURN, 60);
  Serial.printf(""ahead %d %d\n"", count(0), count(1));
  go(0, -60);
  Serial.printf(""back %d %d\n"", count(0), count(1));
}
void loop() { delay(100); }
";

        private static void Tie(Schematic sch, SchematicPart part, params (string Pin, string Net)[] ties)
        {
            foreach (var (pin, net) in ties) VehicleTemplates.Tie(sch, Lib, part, pin, net);
        }

        [Esp32Theory]
        [InlineData("l298n")]
        [InlineData("tb6612fng")]
        public void ItDrivesByTheChipsPulseCounters(string board)
        {
            var sch = new Schematic();
            Tie(sch, sch.AddPart(Lib, "bat-2s-lipo", new GridPoint(-30, 0)), ("+", "VBAT"), ("-", "GND"));
            var esp = sch.AddPart(Lib, "esp32-devkit-v1", new GridPoint(0, 0));
            Tie(sch, esp, ("VIN", "VBAT"), ("GND1", "GND"), ("3V3", "3V3"), ("IO18", "SL"), ("IO19", "SR"), ("IO25", "L1"), ("IO26", "L2"), ("IO27", "R1"), ("IO14", "R2"), ("IO34", "LA"), ("IO35", "LB"), ("IO32", "RA"), ("IO33", "RB"));
            var drv = sch.AddPart(Lib, board, new GridPoint(40, 0));
            if (board == "l298n") Tie(sch, drv, ("12V", "VBAT"), ("GND", "GND"), ("ENA", "SL"), ("IN1", "L1"), ("IN2", "L2"), ("ENB", "SR"), ("IN3", "R1"), ("IN4", "R2"), ("OUT1", "OL1"), ("OUT2", "OL2"), ("OUT3", "OR1"), ("OUT4", "OR2"));
            else Tie(sch, drv, ("VM", "VBAT"), ("VCC", "3V3"), ("STBY", "3V3"), ("GND", "GND"), ("PWMA", "SL"), ("AIN1", "L1"), ("AIN2", "L2"), ("PWMB", "SR"), ("BIN1", "R1"), ("BIN2", "R2"), ("AO1", "OL1"), ("AO2", "OL2"), ("BO1", "OR1"), ("BO2", "OR2"));
            foreach (string h in new[] { "L", "R" })
                Tie(sch, sch.AddPart(Lib, "motor-n20-encoder", new GridPoint(70, h == "L" ? 0 : 20)), ("M1", "O" + h + "1"), ("M2", "O" + h + "2"), ("VCC", "3V3"), ("GND", "GND"), ("C1", h + "A"), ("C2", h + "B"));
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
            var project = new ProjectPackage { Schematic = sch };
            project.Firmware.Add(new FirmwareSource { BoardRefDes = esp.RefDes, FileName = "sayac.ino", Target = "esp32:esp32:esp32", Source = Sketch });
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-esp32-arac-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            using var r = new VehicleRunner(sch, project, new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            });
            var body = r.Mechanics!.Body;
            double from = body.Position.X, farthest = from, turned = 0;
            for (int k = 0; k < 600; k++)
            {
                r.Step(0.01);
                farthest = Math.Max(farthest, body.Position.X);
                turned = Math.Max(turned, Math.Abs(body.Orientation.ToEuler().Yaw));
            }

            string said = string.Concat(r.ReadSerial(null, false).Values);
            double round = 2 * Math.PI * r.Mechanics.Wheels[0].Wheel.Radius;
            foreach (var e in r.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            var encoders = r.Compiled!.Circuit.Devices.OfType<QuadratureEncoder>().Select(e => (long)e.Count).ToArray();
            _out.WriteLine($"{board}: {said.Replace("\n", "; ")} encoders {string.Join(" ", encoders)}; went {farthest - from:F4} m ahead (a turn is {round:F4}), ended at {body.Position.X - from:F4}, turned {turned:F4} rad at most");
            long[] Counts(string what) => said.Split('\n').Single(l => l.StartsWith(what, StringComparison.Ordinal)).Trim().Split(' ').Skip(1).Select(long.Parse).ToArray();
            // the same way past its mark as the Uno's vehicle, which counts every other edge (DualBridgeTests.ASketchDrivesItByItsEncoders)
            int least = board == "l298n" ? 200 : 80, most = board == "l298n" ? 440 : 240;
            Assert.All(Counts("ahead"), n => Assert.InRange(n, 2800 + least, 2800 + most));
            Assert.All(Counts("back"), n => Assert.InRange(n, -most, -least));
            Assert.Equal(Counts("ahead").Average() / 2800 * round, farthest - from, 0.0015);   // the wheels' way by the counters is the vehicle's
            Assert.Equal(Counts("back").Average() / 2800 * round, body.Position.X - from, 0.0015);
            Assert.Equal(encoders, Counts("back"));   // edge for edge
            Assert.True(turned < 0.05);
        }
    }
}
