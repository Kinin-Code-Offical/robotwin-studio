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
    /// [stm32] An STM32 Blue Pill (STM32F103C8) in a world: its sketch with STM32duino's names, its pins as the board has them,
    /// and what is the F103's own: the LED on PC13 lit when the pin is low, the 12-bit ADC read as 10 bits, analogWrite() a
    /// 1 kHz PWM on a timer channel and a level elsewhere, a USART the sketch declares by its pins, HardwareTimer's update
    /// interrupt, the EEPROM emulation, delay() ending on its millisecond, Wire on PB7/PB6 and SPI on PA5–PA7.
    /// </summary>
    public class Stm32Tests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "robotwin-stm32-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public Stm32Tests(ITestOutputHelper output) => _out = output;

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

        [Fact]
        public void TheBluePillHasItsHeader()
        {
            var def = PartLibrary.Default.Get(Stm32Parts.BluePillId);
            Assert.Equal(40, def.Pins.Count);
            Assert.Equal(Enumerable.Range(1, 40).Select(i => i.ToString()), def.Pins.Select(p => p.Pad).OrderBy(int.Parse));
            Assert.Equal(def.Pins.Count, def.Pins.Select(p => p.Name).Distinct().Count());
            int N(string name) => int.Parse(def.FindPin(name)!.Pad);
            Assert.Equal(1, N("VBAT"));
            Assert.Equal(2, N("PC13"));
            Assert.Equal(5, N("PA0"));
            Assert.Equal(17, N("NRST"));
            Assert.Equal(23, N("5V"));
            Assert.Equal(26, N("PB7"));
            Assert.Equal(35, N("PA9"));
            Assert.Equal(40, N("PB12"));
            var fp = RobotTwin.CoreSim.Pcb.FootprintLibrary.Get(def.Footprint)!;
            Assert.Equal(40, fp.Pads.Count);
            foreach (var pin in def.Pins) Assert.NotNull(fp.FindPad(pin.Pad));
            Assert.Equal(15.24, fp.FindPad("40")!.X - fp.FindPad("1")!.X, 3);   // VBAT faces PB12 across the 600 mil
            Assert.Equal(0, Stm32Parts.IndexOf("PA0"));
            Assert.Equal(23, Stm32Parts.IndexOf("PB7"));
            Assert.Equal(32, Stm32Parts.IndexOf("PC13"));
            Assert.Equal("PC15", Stm32Parts.PinName(34));
            Assert.Equal("PB12", Stm32Parts.PinName(28));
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
        /// The app's "STM32: Zamanlayıcı ve Servo" example, wired as there: the pot at 0.25 (2.475 V on PA0: 767 in 10 bits)
        /// gives map(767, 0, 1023, 1000, 2000) = 1749 µs, TIM1 sends it to the SG90 on PA8 at 50 Hz (its 20 ms from
        /// STM32duino's prescaler 22 and ARR 65453), the servo turns to that pulse's angle, and TIM2 blinks PC13 at 2 Hz.
        /// </summary>
        [Esp32Fact]
        public void TheBluePillExampleDrivesItsServoFromThePotAndBlinksFromATimer()
        {
            string? ino = FindRepoFile(Path.Combine("Studio", "RobotWin.Studio", "Firmware", "bluepill-timer-servo.ino"));
            Assert.NotNull(ino);
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var bp = w.AddComponent(lib, Stm32Parts.BluePillId, new WorldPose());
            bp.Firmware = new FirmwareSource { FileName = "bluepill-timer-servo.ino", Source = File.ReadAllText(ino!) };
            var pot = w.AddComponent(lib, "pot-10k", new WorldPose { X = -0.08 });
            pot.Parameters["position"] = "0.25";
            var servo = w.AddComponent(lib, "servo-sg90", new WorldPose { X = 0.08 });
            Wire(w, bp, "3V3", pot, "A");
            Wire(w, bp, "GND", pot, "B");
            Wire(w, bp, "PA0", pot, "W");
            Wire(w, bp, "5V", servo, "V+");
            Wire(w, bp, "GND2", servo, "GND");
            Wire(w, bp, "PA8", servo, "SIG");
            using var runner = new WorldRunner(w, Options());
            var pa8 = runner.Compiled!.Circuit.Devices.OfType<DigitalPin>().Single(d => d.Id.EndsWith(".PA8", StringComparison.Ordinal));
            var led = runner.Compiled.Circuit.Devices.OfType<Led>().Single(d => d.Id.EndsWith(".LED", StringComparison.Ordinal));
            var sg = runner.Compiled.Circuit.Devices.OfType<Servo>().Single();
            int blinks = 0;
            bool lit = false;
            for (int i = 0; i < 120; i++)
            {
                runner.Step(0.01);
                bool on = led.Current > 0.0005;
                if (on && !lit) blinks++;
                lit = on;
            }

            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            _out.WriteLine($"PA8 {pa8.PwmFrequency:0.000} Hz {pa8.PwmDuty:0.00000}, servo pulse {sg.PulseWidth * 1e6:0} µs angle {sg.AngleDeg:0.0}°, blinks {blinks}");
            Assert.Contains("Blue Pill hazir", text);
            Assert.Contains("pot= 767 darbe=1749 us", text);
            Assert.Equal(72e6 / (22.0 * 65454), pa8.PwmFrequency, 3);   // 50.0003 Hz: the timer's integer steps
            Assert.Equal(1749 * 72 / 22 / 65454.0, pa8.PwmDuty, 4);
            Assert.InRange(sg.PulseWidth, 1745e-6, 1752e-6);
            double expected = (1749e-6 - sg.MinPulse) / (sg.MaxPulse - sg.MinPulse) * sg.MaxAngleDeg;
            Assert.InRange(sg.AngleDeg, expected - 1.5, expected + 1.5);
            Assert.InRange(blinks, 2, 3);   // lit for 250 ms of every 500
        }

        private const string Sketch = @"#include <Wire.h>
#include <SPI.h>
#include <EEPROM.h>
HardwareSerial Serial2(PA3, PA2);   // USART2, as an STM32duino sketch declares it
HardwareTimer *tim = new HardwareTimer(TIM2);
volatile int ticks = 0;
void onTick() { ticks++; }
void setup() {
  Serial.begin(115200);
  Serial2.begin(9600);
  pinMode(LED_BUILTIN, OUTPUT);
  digitalWrite(LED_BUILTIN, LOW);   // the Blue Pill's LED lights with PC13 low
  analogWrite(PA8, 64);    // TIM1 CH1: a quarter at 1 kHz
  analogWrite(PA4, 200);   // no timer channel on PA4: a level
  tim->setOverflow(100, HERTZ_FORMAT);
  tim->attachInterrupt(onTick);
  tim->resume();
  Serial2.print(""bluepill\n"");   // PA2 wired to PA3
  String back = Serial2.readStringUntil('\n');
  Wire.begin();
  Wire.beginTransmission(0x68);
  Wire.write(0x75);
  Wire.endTransmission(false);
  Wire.requestFrom(0x68, 1);
  int who = Wire.available() ? Wire.read() : -1;
  SPI.begin();
  pinMode(PA4, OUTPUT);
  EEPROM.write(10, 0x5A);
  unsigned long t0 = millis();
  delay(7);
  unsigned long dt = millis() - t0;
  delay(500);
  tim->pause();
  Serial.printf(""SONUC a0=%d back='%s' tik=%d gecikme=%lu ee=%d led=%d f=%lu psc=%lu who=0x%02X clk=%lu\n"", analogRead(PA0), back.c_str(), ticks, dt,
                EEPROM.read(10), LED_BUILTIN, (unsigned long)tim->getOverflow(HERTZ_FORMAT), (unsigned long)tim->getPrescaleFactor(), who,
                (unsigned long)tim->getTimerClkFreq());
}
void loop() { delay(10); }
";

        private RunnerOptions Options() => new RunnerOptions
        {
            Esp32Builder = src =>
            {
                var build = new Esp32SketchCompiler().Compile(src, Path.Combine(_dir, "hal"));
                Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                return build.DllPath;
            }
        };

        private static void Wire(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb) =>
            w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = a.Id, Pin = pa }, B = new CableEnd { ObjectId = b.Id, Pin = pb } });

        /// <summary>
        /// The pot at a quarter on PA0: 0.825 V, 1024 of 4095, 256 in 10 bits. PA2 → PA3 brings "bluepill" back at 9600.
        /// TIM2 at 100 Hz (72 MHz / 11 / 65454, STM32duino's own prescaler choice) ticks 51–52 times in the ~517 ms after it
        /// starts; delay(7) ends on its 7th millisecond; EEPROM holds 0x5A; LED_BUILTIN is PC13 (32) and the on-board LED
        /// draws while PC13 sinks; PA8 makes 1 kHz at 64/255, PA4 (no timer) a high level that the later pinMode(OUTPUT) keeps; the MPU-6050 on PB7/PB6 answers.
        /// </summary>
        [Esp32Fact]
        public void ABluePillRunsItsSketchWithTheF103sOwnWays()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var bp = w.AddComponent(lib, Stm32Parts.BluePillId, new WorldPose());
            bp.Firmware = new FirmwareSource { FileName = "bluepill.ino", Source = Sketch };
            var pot = w.AddComponent(lib, "pot-10k", new WorldPose { X = 0.1 });
            pot.Parameters["position"] = "0.75";   // the wiper a quarter of the way up from B (GND)
            var mpu = w.AddComponent(lib, "gy-521", new WorldPose { X = -0.1 });
            Wire(w, bp, "3V3", pot, "A");
            Wire(w, bp, "GND", pot, "B");
            Wire(w, bp, "PA0", pot, "W");
            Wire(w, bp, "PA2", bp, "PA3");
            Wire(w, bp, "3V3_2", mpu, "VCC");
            Wire(w, bp, "GND2", mpu, "GND");
            Wire(w, bp, "PB7", mpu, "SDA");
            Wire(w, bp, "PB6", mpu, "SCL");
            using var runner = new WorldRunner(w, Options());
            var pins = runner.Compiled!.Circuit.Devices.OfType<DigitalPin>().ToList();
            var pa8 = pins.Single(d => d.Id.EndsWith(".PA8", StringComparison.Ordinal));
            var pa4 = pins.Single(d => d.Id.EndsWith(".PA4", StringComparison.Ordinal));
            var led = runner.Compiled.Circuit.Devices.OfType<Led>().Single(d => d.Id.EndsWith(".LED", StringComparison.Ordinal));
            double ledMax = 0;
            for (int i = 0; i < 60; i++)
            {
                runner.Step(0.01);
                ledMax = Math.Max(ledMax, led.Current);
            }

            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            _out.WriteLine($"PA8 PWM {pa8.PwmActive} {pa8.PwmDuty:0.000} at {pa8.PwmFrequency:0} Hz, PA4 {pa4.Mode}, LED {ledMax * 1000:0.00} mA");
            var m = System.Text.RegularExpressions.Regex.Match(text,
                @"SONUC a0=(\d+) back='([^']*)' tik=(\d+) gecikme=(\d+) ee=(\d+) led=(\d+) f=(\d+) psc=(\d+) who=0x([0-9A-F]{2}) clk=(\d+)");
            Assert.True(m.Success, text);
            int G(int i) => int.Parse(m.Groups[i].Value);
            Assert.InRange(G(1), 254, 258);
            Assert.Equal("bluepill", m.Groups[2].Value);
            Assert.InRange(G(3), 50, 53);
            Assert.Equal(7, G(4));
            Assert.Equal(0x5A, G(5));
            Assert.Equal(32, G(6));
            Assert.Equal(100, G(7));
            Assert.Equal(11, G(8));   // 720 000 cycles: 720 000 / 65 536 + 1
            Assert.Equal("68", m.Groups[9].Value);
            Assert.Equal(72000000, G(10));
            Assert.True(pa8.PwmActive);
            Assert.Equal(64 / 255.0, pa8.PwmDuty, 2);
            Assert.Equal(1000, pa8.PwmFrequency, 0);
            // a level, not a PWM; pinMode(PA4, OUTPUT) after it leaves the output latch high, as HAL_GPIO_Init leaves ODR
            Assert.False(pa4.PwmActive);
            Assert.Equal(PinMode.OutputHigh, pa4.Mode);
            Assert.InRange(ledMax, 0.0012, 0.003);   // (3.3 V − the LED) through 510 Ω and PC13's weak sink
        }
    }
}
