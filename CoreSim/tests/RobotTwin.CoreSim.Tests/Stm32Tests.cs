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
            // STM32duino's variant_PILL_F103Cx: D0 is PB9 down the left side, PC13 is D17, PA0 is A0 (D20)
            Assert.Equal(0, Stm32Parts.IndexOf("PB9"));
            Assert.Equal(20, Stm32Parts.IndexOf("PA0"));
            Assert.Equal(2, Stm32Parts.IndexOf("PB7"));
            Assert.Equal(17, Stm32Parts.IndexOf("PC13"));
            Assert.Equal("PC15", Stm32Parts.PinName(19));
            Assert.Equal("PB12", Stm32Parts.PinName(16));
            Assert.Equal("PA14", Stm32Parts.PinName(34));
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
            ValidationRecord.Cells("el.bluepill-servo", ValidationRecord.Text("1749 µs, {0} Hz", "1749 µs, {0} Hz", ValidationRecord.Num(72e6 / (22.0 * 65454), "0.0000")),   // [d21-1b]
                ValidationRecord.Text("{0} µs, {1} Hz", "{0} µs, {1} Hz", ValidationRecord.Num(sg.PulseWidth * 1e6, "0"), ValidationRecord.Num(pa8.PwmFrequency, "0.000")),
                new ValidationRecord.Cell(sg.PulseWidth * 1e6 - 1749, "+0", "µs"), new ValidationRecord.Cell((sg.PulseWidth * 1e6 / 1749 - 1) * 100, "+0.0", "", true));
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
  // STM32duino's numbers: PA0 is PIN_A0 (0xC0), analogRead(0) is A0, analogRead(20) (PA0's digital number) no analog input
  Serial.printf(""NUMARA pa0=%d a0=%d d20=%d len=%d\n"", (int)PA0, analogRead(0), analogRead(20), (int)EEPROM.length());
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
            Assert.Equal(17, G(6));   // LED_BUILTIN: PC13 is the variant's D17
            Assert.Equal(100, G(7));
            ValidationRecord.Cells("el.bluepill-tim2", ValidationRecord.Text("PSC {0}", "PSC {0}", ValidationRecord.Num(720000 / 65536 + 1, "0")), ValidationRecord.Cell.Of(G(8).ToString(System.Globalization.CultureInfo.InvariantCulture)),   // [d21-1b]
                ValidationRecord.Text("{0}", "{0}", ValidationRecord.Num(G(8) - (720000 / 65536 + 1), "+0")), ValidationRecord.Cell.Of("—"));
            ValidationRecord.Cells("el.bluepill-adc", ValidationRecord.Cell.Of("256"), ValidationRecord.Cell.Of(G(1).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ValidationRecord.Text("{0}", "{0}", ValidationRecord.Num(G(1) - 256, "+0")), new ValidationRecord.Cell((G(1) / 256.0 - 1) * 100, "+0", "", true));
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
            var n = System.Text.RegularExpressions.Regex.Match(text, @"NUMARA pa0=(\d+) a0=(\d+) d20=(\d+) len=(\d+)");
            Assert.True(n.Success, text);
            Assert.Equal(192, int.Parse(n.Groups[1].Value));
            Assert.InRange(int.Parse(n.Groups[2].Value), 254, 258);
            Assert.Equal(0, int.Parse(n.Groups[3].Value));
            Assert.Equal(1024, int.Parse(n.Groups[4].Value));
        }

        /// <summary>
        /// The app's "STM32 Nucleo: Potansiyometre, LED ve IMU" example, wired as there: the pot at 0.25 (2.475 V on A0: 767 in
        /// 10 bits) dims LD2 on D13 (PA5, TIM2's PWM) to 767 / 4 = 191 of 255 at 1 kHz; the MPU-6050 lying flat on D14/D15
        /// gives a tilt near 0° (within its noise) on the ST-LINK's serial port.
        /// </summary>
        [Esp32Fact]
        public void TheNucleoExampleDimsLd2FromThePotAndReadsTheImu()
        {
            string? ino = FindRepoFile(Path.Combine("Studio", "RobotWin.Studio", "Firmware", "nucleo-pot-imu.ino"));
            Assert.NotNull(ino);
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var nu = w.AddComponent(lib, Stm32Parts.NucleoF401Id, new WorldPose());
            nu.Firmware = new FirmwareSource { FileName = "nucleo-pot-imu.ino", Source = File.ReadAllText(ino!) };
            var pot = w.AddComponent(lib, "pot-10k", new WorldPose { X = 0.1 });
            pot.Parameters["position"] = "0.25";
            var imu = w.AddComponent(lib, "gy-521", new WorldPose { X = -0.1 });
            Wire(w, nu, "3V3", pot, "A");
            Wire(w, nu, "GND", pot, "B");
            Wire(w, nu, "PA0", pot, "W");
            Wire(w, nu, "IOREF", imu, "VCC");
            Wire(w, nu, "GND2", imu, "GND");
            Wire(w, nu, "PB9", imu, "SDA");
            Wire(w, nu, "PB8", imu, "SCL");
            using var runner = new WorldRunner(w, Options());
            var pa5 = runner.Compiled!.Circuit.Devices.OfType<DigitalPin>().Single(d => d.Id.EndsWith(".PA5", StringComparison.Ordinal));
            for (int i = 0; i < 60; i++) runner.Step(0.01);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            _out.WriteLine($"PA5 {pa5.PwmActive} {pa5.PwmDuty:0.0000} at {pa5.PwmFrequency:0} Hz");
            var m = System.Text.RegularExpressions.Regex.Matches(text, @"pot (\d+)  egim (-?[0-9.]+) derece").Cast<System.Text.RegularExpressions.Match>().LastOrDefault();
            Assert.NotNull(m);
            Assert.InRange(int.Parse(m!.Groups[1].Value), 765, 769);
            Assert.InRange(double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), -5.0, 5.0);   // the sensor's noise, lying on the ground
            Assert.True(pa5.PwmActive);
            Assert.Equal(191 / 255.0, pa5.PwmDuty, 2);
            Assert.Equal(1000, pa5.PwmFrequency, 0);
        }

        /// <summary>
        /// The Arduino Uno R3's headers against its holes at (0.55, 0.1), (0.6, 2.0) and (2.6, 1.4) in, as ST's Nucleo-64 drawing
        /// dimensions them from the same holes (UM1724, Figure 5): the power header's first pin 13.97 mm past the first hole, SCL
        /// 3.56 mm past the second, D0 2.54 mm short of the third; A5 and D0 side by side.
        /// </summary>
        [Fact]
        public void TheUnoHeadersStandWhereItsHolesPutThem()
        {
            var fp = RobotTwin.CoreSim.Pcb.FootprintLibrary.Get("ARDUINO-UNO")!;
            {
                double a = fp.FindPad("NC")!.X - 0.55 * 25.4, b = fp.FindPad("SCL")!.X - 0.6 * 25.4, c = 2.6 * 25.4 - fp.FindPad("D0")!.X;   // [d21-1b]
                ValidationRecord.Cells("el.uno-headers", ValidationRecord.Cell.Of("13,97 / 3,56 / 2,54 mm", "13.97 / 3.56 / 2.54 mm"), ValidationRecord.Nums("0.00", "mm", " / ", a, b, c),
                    ValidationRecord.Text("{0}", "{0}", ValidationRecord.Num(new[] { a - 13.97, b - 3.556, c - 2.54 }.OrderByDescending(Math.Abs).First(), "+0.00")), ValidationRecord.Cell.Of("—"));
            }

            Assert.Equal(13.97, fp.FindPad("NC")!.X - 0.55 * 25.4, 3);
            Assert.Equal(3.556, fp.FindPad("SCL")!.X - 0.6 * 25.4, 3);
            Assert.Equal(2.54, 2.6 * 25.4 - fp.FindPad("D0")!.X, 3);
            Assert.Equal(fp.FindPad("D0")!.X, fp.FindPad("A5")!.X, 3);
            Assert.Equal(5.08, fp.FindPad("A0")!.X - fp.FindPad("VIN")!.X, 3);
            Assert.Equal(4.064, fp.FindPad("D7")!.X - fp.FindPad("D8")!.X, 3);
        }

        [Fact]
        public void TheNucleoHasItsMorphoHeaders()
        {
            var def = PartLibrary.Default.Get(Stm32Parts.NucleoF401Id);
            Assert.Equal(76, def.Pins.Count);
            Assert.Equal(def.Pins.Count, def.Pins.Select(p => p.Name).Distinct().Count());
            string Pad(string name) => def.FindPin(name)!.Pad;
            // UM1724's Figure 18: CN7 and CN10 pin by pin
            Assert.Equal("CN7-1", Pad("PC10"));
            Assert.Equal("CN7-4", Pad("PD2"));
            Assert.Equal("CN7-14", Pad("NRST"));
            Assert.Equal("CN7-16", Pad("3V3"));
            Assert.Equal("CN7-23", Pad("PC13"));
            Assert.Equal("CN7-24", Pad("VIN"));
            Assert.Equal("CN7-28", Pad("PA0"));
            Assert.Equal("CN7-38", Pad("PC0"));
            Assert.Equal("CN10-3", Pad("PB8"));
            Assert.Equal("CN10-11", Pad("PA5"));
            Assert.Equal("CN10-18", Pad("NC6"));   // PB11 is not on the F401RE
            Assert.Equal("CN10-37", Pad("PA3"));
            var fp = RobotTwin.CoreSim.Pcb.FootprintLibrary.Get(def.Footprint)!;
            Assert.Equal(76, fp.Pads.Count);
            foreach (var pin in def.Pins) Assert.NotNull(fp.FindPad(pin.Pad));
            // UM1724's Figure 5: the morpho connectors' outer rows 63.50 mm apart, 19 rows at 2.54 mm
            {
                double apart = fp.FindPad("CN10-2")!.X - fp.FindPad("CN7-1")!.X;   // [d21-1b]
                ValidationRecord.Cells("el.nucleo-morpho", ValidationRecord.Cell.Of("63,50 mm", "63.50 mm"), new ValidationRecord.Cell(apart, "0.00", "mm"),
                    ValidationRecord.Text("{0}", "{0}", ValidationRecord.Num(apart - 63.50, "+0.00")), ValidationRecord.Cell.Of("—"));
            }

            Assert.Equal(63.50, fp.FindPad("CN10-2")!.X - fp.FindPad("CN7-1")!.X, 3);
            Assert.Equal(2.54, fp.FindPad("CN7-2")!.X - fp.FindPad("CN7-1")!.X, 3);
            Assert.Equal(60.96, fp.FindPad("CN10-1")!.X - fp.FindPad("CN7-1")!.X, 3);
            Assert.Equal(45.72, fp.FindPad("CN7-37")!.Y - fp.FindPad("CN7-1")!.Y, 3);
            // STM32duino's variant_NUCLEO_F401RE: D13 is PA5, A0 is D46, D18 is BOOT0 (no pin)
            var b = Stm32Parts.NucleoF401RE;
            Assert.Equal(52, b.Digital.Count);
            Assert.Equal(13, b.IndexOf("PA5"));
            Assert.Equal(0, b.IndexOf("PA3"));
            Assert.Equal(46, b.IndexOf("PA0"));
            Assert.Equal(23, b.IndexOf("PC13"));
            Assert.Null(b.PinName(18));
            Assert.Same(b, Stm32Parts.Board(Stm32Parts.NucleoF401Id));
            Assert.Same(b, Stm32Parts.BoardOfSource(Stm32Parts.NucleoMarker + "void setup(){}"));
        }

        private const string NucleoSketch = @"#include <Wire.h>
#include <EEPROM.h>
HardwareTimer *tim = new HardwareTimer(TIM2);
volatile int ticks = 0;
void onTick() { ticks++; }
void setup() {
  Serial.begin(115200);   // USART2: the ST-LINK's virtual COM port
  pinMode(LED_BUILTIN, OUTPUT);
  digitalWrite(13, HIGH);   // D13 is PA5, LD2: lit while high
  pinMode(USER_BTN, INPUT);
  analogWrite(9, 128);      // D9 is PC7, TIM3 CH2: half at 1 kHz
  analogWrite(A2, 200);     // A2 is PA4: no timer channel, a level
  tim->setOverflow(100, HERTZ_FORMAT);
  tim->attachInterrupt(onTick);
  tim->resume();
  Wire.begin();             // D14/D15: PB9/PB8
  Wire.beginTransmission(0x68);
  Wire.write(0x75);
  Wire.endTransmission(false);
  Wire.requestFrom(0x68, 1);
  int who = Wire.available() ? Wire.read() : -1;
  EEPROM.write(100, 0xA5);
  delay(500);
  tim->pause();
  Serial.printf(""NUCLEO a0=%d a0b=%d d46=%d a4=%d btn=%d led=%d tik=%d psc=%lu clk=%lu who=0x%02X ee=%d len=%d fcpu=%lu pa0=%d\n"",
                analogRead(A0), analogRead(0), analogRead(46), analogRead(A4), digitalRead(USER_BTN), LED_BUILTIN, ticks,
                (unsigned long)tim->getPrescaleFactor(), (unsigned long)tim->getTimerClkFreq(), who, EEPROM.read(100),
                (int)EEPROM.length(), (unsigned long)F_CPU, (int)PA0);
}
void loop() { delay(10); }
";

        /// <summary>
        /// A NUCLEO-F401RE with STM32duino's NUCLEO_F401RE names: D13 (PA5) lights LD2 through its 510 Ω while high; the pot
        /// at a quarter on A0 (PA0) reads 256 by A0 and by analogRead(0), and nothing by 46 (A0's digital number is no analog
        /// input to STM32duino); A4 is PC1 (ADC IN11, which the F103 has not): tied to 3V3 it reads 1023. B1 holds PC13 high
        /// through its 4.7 kΩ. TIM2 at 100 Hz from 84 MHz takes STM32duino's prescaler 13 (840 000 / 65 536 + 1); D9 (PC7,
        /// TIM3) makes a PWM, A2 (PA4) a level. The MPU-6050 answers on D14/D15 (PB9/PB8); the F401's EEPROM emulation is
        /// 8 KB. LD3 shows 5V through 1 kΩ.
        /// </summary>
        [Esp32Fact]
        public void ANucleoRunsItsSketchWithTheF401sOwnWays()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var nu = w.AddComponent(lib, Stm32Parts.NucleoF401Id, new WorldPose());
            nu.Firmware = new FirmwareSource { FileName = "nucleo.ino", Source = NucleoSketch };
            var pot = w.AddComponent(lib, "pot-10k", new WorldPose { X = 0.1 });
            pot.Parameters["position"] = "0.75";
            var mpu = w.AddComponent(lib, "gy-521", new WorldPose { X = -0.1 });
            Wire(w, nu, "3V3", pot, "A");
            Wire(w, nu, "GND", pot, "B");
            Wire(w, nu, "PA0", pot, "W");
            Wire(w, nu, "PC1", nu, "IOREF");
            Wire(w, nu, "IOREF", mpu, "VCC");
            Wire(w, nu, "GND2", mpu, "GND");
            Wire(w, nu, "PB9", mpu, "SDA");
            Wire(w, nu, "PB8", mpu, "SCL");
            using var runner = new WorldRunner(w, Options());
            var devices = runner.Compiled!.Circuit.Devices;
            var pc7 = devices.OfType<DigitalPin>().Single(d => d.Id.EndsWith(".PC7", StringComparison.Ordinal));
            var pa4 = devices.OfType<DigitalPin>().Single(d => d.Id.EndsWith(".PA4", StringComparison.Ordinal));
            var ld2 = devices.OfType<Led>().Single(d => d.Id.EndsWith(".LD2", StringComparison.Ordinal));
            var ld3 = devices.OfType<Led>().Single(d => d.Id.EndsWith(".LD3", StringComparison.Ordinal));
            for (int i = 0; i < 70; i++) runner.Step(0.01);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            _out.WriteLine($"LD2 {ld2.Current * 1000:0.00} mA, LD3 {ld3.Current * 1000:0.00} mA, PC7 {pc7.PwmActive} {pc7.PwmDuty:0.000} {pc7.PwmFrequency:0} Hz, PA4 {pa4.Mode}");
            var m = System.Text.RegularExpressions.Regex.Match(text,
                @"NUCLEO a0=(\d+) a0b=(\d+) d46=(\d+) a4=(\d+) btn=(\d+) led=(\d+) tik=(\d+) psc=(\d+) clk=(\d+) who=0x([0-9A-F]{2}) ee=(\d+) len=(\d+) fcpu=(\d+) pa0=(\d+)");
            Assert.True(m.Success, text);
            int G(int i) => int.Parse(m.Groups[i].Value);
            Assert.InRange(G(1), 254, 258);
            Assert.InRange(G(2), 254, 258);
            Assert.Equal(0, G(3));
            Assert.InRange(G(4), 1020, 1023);
            Assert.Equal(1, G(5));
            Assert.Equal(207, G(6));   // LED_BUILTIN is PA5, which the variant names PIN_A15 (0xCF): D13 through analogInputPin[15]
            Assert.InRange(G(7), 50, 53);
            ValidationRecord.Cells("el.nucleo-tim2", ValidationRecord.Text("PSC {0}", "PSC {0}", ValidationRecord.Num(840000 / 65536 + 1, "0")), ValidationRecord.Cell.Of(G(8).ToString(System.Globalization.CultureInfo.InvariantCulture)),   // [d21-1b]
                ValidationRecord.Text("{0}", "{0}", ValidationRecord.Num(G(8) - (840000 / 65536 + 1), "+0")), ValidationRecord.Cell.Of("—"));
            Assert.Equal(13, G(8));
            Assert.Equal(84000000, G(9));
            Assert.Equal("68", m.Groups[10].Value);
            Assert.Equal(0xA5, G(11));
            Assert.Equal(8192, G(12));
            Assert.Equal(84000000, G(13));
            Assert.Equal(192, G(14));   // PA0 is PIN_A0
            Assert.True(pc7.PwmActive);
            Assert.Equal(128 / 255.0, pc7.PwmDuty, 2);
            Assert.Equal(1000, pc7.PwmFrequency, 0);
            Assert.False(pa4.PwmActive);
            Assert.Equal(PinMode.OutputHigh, pa4.Mode);
            Assert.InRange(ld2.Current, 0.0018, 0.0029);   // (3.3 V − the LED) / (510 Ω + the pin's ≈ 50 Ω)
            Assert.InRange(ld3.Current, 0.0026, 0.0033);   // (5 V − 1.9 V) / 1 kΩ
        }
    }
}
