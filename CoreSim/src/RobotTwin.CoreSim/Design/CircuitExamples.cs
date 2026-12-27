using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [hazir-devre-api] The ready-made circuits: the app's home page lists them with their pictures, <c>world.load</c>'s <c>example</c>
    /// opens them by the same names. Drawn with real wiring; a board's program is one of the app's own ("builtin:…").
    /// </summary>
    public static class CircuitExamples
    {
        public static IReadOnlyList<string> Names { get; } = new[]
        {
            "led-button", "arduino-blink", "arduino-displays", "esp32-dimmer", "esp32-neopixel", "pico-dual-core", "nucleo-pot-imu",
            "bluepill-timer-servo", "motor-driver", "opamp-amp", "power-7805", "rc-filter", "relay-lamp", "nand-logic", "front-panel", "timer-555"
        };

        /// <summary>The circuit as the app opens it: drawn, then its supplies and grounds as symbols (<see cref="SchematicTidy"/>); null for an unknown name.</summary>
        public static Schematic? Build(string name, PartLibrary lib)
        {
            using (Schematic.NamedUids("ornek/" + name.ToLowerInvariant()))   // [ayni-ozet]
            {
                if (!(Drawn(name, lib) is { } circuit)) return null;
                SchematicTidy.Apply(circuit, lib);
                return circuit;
            }
        }

        /// <summary>The circuit as it is drawn, not tidied yet; null for an unknown name.</summary>
        public static Schematic? Drawn(string name, PartLibrary lib) => name.ToLowerInvariant() switch
        {
            "led-button" => LedButton(lib),
            "arduino-blink" => ArduinoBlink(lib),
            "arduino-displays" => ArduinoDisplays(lib),
            "esp32-dimmer" => Esp32Dimmer(lib),
            "esp32-neopixel" => Esp32NeoPixel(lib),
            "pico-dual-core" => PicoDualCore(lib),
            "nucleo-pot-imu" => NucleoPotImu(lib),
            "bluepill-timer-servo" => BluePillTimerServo(lib),
            "motor-driver" => MotorDriver(lib),
            "opamp-amp" => OpAmpAmplifier(lib),
            "power-7805" => PowerSupply(lib),
            "rc-filter" => RcFilter(lib),
            "relay-lamp" => RelayLamp(lib),
            "nand-logic" => NandLogic(lib),
            "front-panel" => FrontPanel(lib),
            "timer-555" => TimerBlinker(lib),
            _ => null
        };

        /// <summary>[cok-kart] Two boards of one schematic: the supply and the resistor on the main board, the LED on a front panel, a harness between.</summary>
        private static Schematic FrontPanel(PartLibrary lib)
        {
            var b = new B(lib, "İki Kart: Ön Panel");
            var psu = b.Add("psu-5v", -14, 0);
            var r = b.Add("res-330", -2, -4);
            var j1 = b.Add("hdr-1x2", 8, 0);
            var j2 = b.Add("hdr-1x2", 22, 0);
            var led = b.Add("led5-blue", 32, 2, 270);
            j2.BoardName = led.BoardName = "Ön panel";
            b.S.MainBoardName = "Ana kart";
            b.Rail(psu, "+", "5V");
            b.Gnd(psu, "-");
            b.Rail(r, "A", "5V");
            b.Label(r, "B", "LED_A");
            b.Label(j1, "1", "LED_A");
            b.Gnd(j1, "2");
            b.Label(j2, "1", "LED_A");
            b.Gnd(j2, "2");
            b.Label(led, "A", "LED_A");
            b.Gnd(led, "K");
            b.S.Harnesses.Add(new BoardHarness { Name = "W1", A = "J1", B = "J2", LengthMm = 250 });
            return b.S;
        }

        /// <summary>Uno + pot on A0 + I²C LCD and OLED on A4/A5, connected with net labels.</summary>
        private static Schematic ArduinoDisplays(PartLibrary lib)
        {
            var b = new B(lib, "Arduino: LCD + OLED");
            var uno = b.Add("arduino-uno", 0, 0, 0, ("firmware", "builtin:i2c-displays.hex"));
            var lcd = b.Add("lcd1602-i2c", 34, -9);
            var oled = b.Add("oled-128x64", 31, 9);
            var pot = b.Add("pot-10k", -22, 16);   // below the A5 row: its labels clear the Uno's (A4's SDA beside the pot's GND overlapped)
            void L(SchematicPart part, string pin, string net) => VehicleTemplates.Tie(b.S, lib, part, pin, net);
            L(uno, "5V", "5V");
            L(uno, "GND1", "GND");
            L(uno, "A4", "SDA");
            L(uno, "A5", "SCL");
            L(uno, "A0", "POT");
            foreach (var d in new[] { lcd, oled })
            {
                L(d, "VCC", "5V");
                L(d, "GND", "GND");
                L(d, "SDA", "SDA");
                L(d, "SCL", "SCL");
            }

            L(pot, "A", "5V");
            L(pot, "B", "GND");
            L(pot, "W", "POT");
            pot.Parameters["position"] = "0.7";
            return b.S;
        }

        /// <summary>ESP32 DevKit V1 + pot on IO34 + LED with 220 Ω on IO25, connected with net labels.</summary>
        private static Schematic Esp32Dimmer(PartLibrary lib)
        {
            var b = new B(lib, "ESP32: PWM Işık Ayarı");
            var esp = b.Add("esp32-devkit-v1", 0, 0, 0, ("firmware", "builtin:esp32-dimmer.ino"));
            var pot = b.Add("pot-10k", -24, 6);
            var r = b.Add("res-220", 22, 2);
            var led = b.Add("led5-red", 30, 8);
            void L(SchematicPart part, string pin, string net) => VehicleTemplates.Tie(b.S, lib, part, pin, net);
            L(esp, "3V3", "3V3");
            L(esp, "GND1", "GND");
            L(esp, "IO34", "POT");
            L(esp, "IO25", "PWM");
            L(pot, "A", "3V3");
            L(pot, "B", "GND");
            L(pot, "W", "POT");
            L(r, "A", "PWM");
            L(r, "B", "LEDA");
            L(led, "A", "LEDA");
            L(led, "K", "GND");
            pot.Parameters["position"] = "0.6";
            return b.S;
        }

        /// <summary>[neopixel] ESP32 DevKit V1 + an 8-LED WS2812B strip on IO5 (5 V from VIN) + a brightness pot on IO34.</summary>
        private static Schematic Esp32NeoPixel(PartLibrary lib)
        {
            var b = new B(lib, "ESP32: NeoPixel Gökkuşağı");
            var esp = b.Add("esp32-devkit-v1", 0, 0, 0, ("firmware", "builtin:esp32-neopixel.ino"));
            var pot = b.Add("pot-10k", -24, 6);
            var strip = b.Add("ws2812-8", 26, 0);
            void L(SchematicPart part, string pin, string net) => VehicleTemplates.Tie(b.S, lib, part, pin, net);
            L(esp, "3V3", "3V3");
            L(esp, "GND1", "GND");
            L(esp, "VIN", "5V");
            L(esp, "IO34", "POT");
            L(esp, "IO5", "DIN");
            L(pot, "A", "3V3");
            L(pot, "B", "GND");
            L(pot, "W", "POT");
            L(strip, "VDD", "5V");
            L(strip, "GND", "GND");
            L(strip, "DIN", "DIN");
            pot.Parameters["position"] = "0.5";
            return b.S;
        }

        /// <summary>
        /// [rp2040] Raspberry Pi Pico (powered from its USB) + pot across 3V3 on GP26 + LED with 220 Ω on GP15; the sketch
        /// dims the LED from core 0 and blinks the on-board LED (GP25) from core 1.
        /// </summary>
        private static Schematic PicoDualCore(PartLibrary lib)
        {
            var b = new B(lib, "Pico: İki Çekirdek");
            var pico = b.Add(Rp2040Parts.PicoId, 0, 0, 0, ("firmware", "builtin:pico-dual-core.ino"));
            var pot = b.Add("pot-10k", 24, -6);
            var r = b.Add("res-220", -22, 14);
            var led = b.Add("led5-red", -30, 20);
            void L(SchematicPart part, string pin, string net) => VehicleTemplates.Tie(b.S, lib, part, pin, net);
            L(pico, "3V3", "3V3");
            L(pico, "AGND", "GND");
            L(pico, "GND4", "GND");
            L(pico, "GP26", "POT");
            L(pico, "GP15", "PWM");
            L(pot, "A", "3V3");
            L(pot, "B", "GND");
            L(pot, "W", "POT");
            L(r, "B", "PWM");
            L(r, "A", "LEDA");
            L(led, "A", "LEDA");
            L(led, "K", "GND");
            pot.Parameters["position"] = "0.4";
            return b.S;
        }

        /// <summary>[stm32] A Blue Pill: the pot on PA0 sets TIM1's 50 Hz servo pulse on PA8, TIM2's interrupt blinks PC13's LED.</summary>
        private static Schematic BluePillTimerServo(PartLibrary lib)
        {
            var b = new B(lib, "STM32: Zamanlayıcı ve Servo");
            var bp = b.Add(Stm32Parts.BluePillId, 0, 0, 0, ("firmware", "builtin:bluepill-timer-servo.ino"));
            var pot = b.Add("pot-10k", -24, -6);
            var servo = b.Add("servo-sg90", 24, 8);
            void L(SchematicPart part, string pin, string net) => VehicleTemplates.Tie(b.S, lib, part, pin, net);
            L(bp, "3V3", "3V3");
            L(bp, "GND", "GND");
            L(bp, "5V", "5V");
            L(bp, "PA0", "POT");
            L(bp, "PA8", "SERVO");
            L(pot, "A", "3V3");
            L(pot, "B", "GND");
            L(pot, "W", "POT");
            L(servo, "V+", "5V");
            L(servo, "GND", "GND");
            L(servo, "SIG", "SERVO");
            pot.Parameters["position"] = "0.25";
            return b.S;
        }

        /// <summary>[stm32] A Nucleo-F401RE: the pot on A0 (PA0) dims LD2 on D13, the MPU-6050 on D14/D15 (PB9/PB8) gives the tilt.</summary>
        private static Schematic NucleoPotImu(PartLibrary lib)
        {
            var b = new B(lib, "STM32 Nucleo: Potansiyometre, LED ve IMU");
            var nu = b.Add(Stm32Parts.NucleoF401Id, 0, 0, 0, ("firmware", "builtin:nucleo-pot-imu.ino"));
            var pot = b.Add("pot-10k", -30, -6);
            var imu = b.Add("gy-521", 30, 8);
            void L(SchematicPart part, string pin, string net) => VehicleTemplates.Tie(b.S, lib, part, pin, net);
            L(nu, "3V3", "3V3");
            L(nu, "GND", "GND");
            L(nu, "PA0", "POT");
            L(nu, "PB9", "SDA");
            L(nu, "PB8", "SCL");
            L(pot, "A", "3V3");
            L(pot, "B", "GND");
            L(pot, "W", "POT");
            L(imu, "VCC", "3V3");
            L(imu, "GND", "GND");
            L(imu, "SDA", "SDA");
            L(imu, "SCL", "SCL");
            pot.Parameters["position"] = "0.25";
            return b.S;
        }

        // ------------------------------------------------------------------ builder

        private sealed class B
        {
            private readonly PartLibrary _lib;

            public B(PartLibrary lib, string title)
            {
                _lib = lib;
                S = new Schematic { Title = title };
            }

            public Schematic S { get; }

            public SchematicPart Add(string preset, double x, double y, int rotation = 0, params (string Key, string Value)[] parameters)
            {
                var p = S.AddPart(_lib, preset, new GridPoint(x, y), rotation);
                foreach (var (k, v) in parameters) p.Parameters[k] = v;
                return p;
            }

            public GridPoint Pin(SchematicPart part, string pin)
            {
                var def = _lib.Get(part.PartId);
                var p = def.FindPin(pin) ?? throw new ArgumentException(pin);
                return part.Transform(p.X, p.Y);
            }

            /// <summary>Wire between two pins: horizontal first (or vertical first), with one elbow.</summary>
            public void Wire(SchematicPart a, string pa, SchematicPart b, string pb, bool verticalFirst = false)
            {
                var p = Pin(a, pa);
                var q = Pin(b, pb);
                Path(p, q, verticalFirst);
            }

            public void Path(GridPoint p, GridPoint q, bool verticalFirst = false)
            {
                var pts = new List<GridPoint> { p };
                if (p.X != q.X && p.Y != q.Y) pts.Add(verticalFirst ? new GridPoint(p.X, q.Y) : new GridPoint(q.X, p.Y));
                pts.Add(q);
                S.Wires.Add(new SchematicWire { Points = pts });
            }

            public void Wire(params GridPoint[] points) => S.Wires.Add(new SchematicWire { Points = new List<GridPoint>(points) });

            /// <summary>Ground symbol hanging below a pin.</summary>
            public void Gnd(SchematicPart part, string pin, double drop = 2)
            {
                var tip = Pin(part, pin);
                var g = Add("gnd", tip.X, tip.Y + drop + 1);
                Path(tip, Pin(g, "GND"));
            }

            /// <summary>Power-rail symbol above a pin.</summary>
            public void Rail(SchematicPart part, string pin, string net, double rise = 2)
            {
                var tip = Pin(part, pin);
                string preset = net switch { "5V" => "rail-5v", "3V3" => "rail-3v3", "12V" => "rail-12v", _ => "rail-vin" };
                var r = Add(preset, tip.X, tip.Y - rise - 1, 0, ("net", net));
                Path(tip, Pin(r, "PWR"));
            }

            public void Label(SchematicPart part, string pin, string name) =>
                S.Labels.Add(new NetLabel { Name = name, Position = Pin(part, pin) });
        }

        // ------------------------------------------------------------------ circuits

        private static Schematic LedButton(PartLibrary lib)
        {
            var b = new B(lib, "LED ve Buton");
            var bat = b.Add("bat-9v", 0, 0);
            var sw = b.Add("tact-6mm", 7, -6);
            var r = b.Add("res-470", 17, -6);
            var led = b.Add("led5-red", 25, 0, 270);
            b.Wire(bat, "+", sw, "A", verticalFirst: true);
            b.Wire(sw, "B", r, "A");
            b.Wire(r, "B", led, "A");
            b.Gnd(bat, "-");
            b.Gnd(led, "K");
            return b.S;
        }

        private static Schematic ArduinoBlink(PartLibrary lib)
        {
            var b = new B(lib, "Arduino: Gerçek Firmware");
            var uno = b.Add("arduino-uno", 0, 0, 0, ("firmware", "builtin:blink-serial.hex"));
            var r = b.Add("res-220", 16, 13);
            var led = b.Add("led5-red", 24, 17, 270);
            b.Wire(uno, "D13", r, "A");
            b.Wire(r, "B", led, "A");
            b.Gnd(led, "K");
            var gndPin = b.Pin(uno, "GND1");
            var g = b.Add("gnd", gndPin.X - 4, gndPin.Y + 3);
            b.Path(gndPin, b.Pin(g, "GND"));

            // A potentiometer on A0 to try analog readings.
            var pot = b.Add("pot-10k", -16, 4, 270);
            b.Rail(pot, "A", "5V");
            b.Gnd(pot, "B");
            var a0 = b.Pin(uno, "A0");
            var w = b.Pin(pot, "W");
            b.Path(w, a0, verticalFirst: true);
            var v5 = b.Pin(uno, "5V");
            b.Label(uno, "5V", "5V");
            _ = v5;
            return b.S;
        }

        private static Schematic MotorDriver(PartLibrary lib)
        {
            var b = new B(lib, "MOSFET ile Motor Sürme");
            var bat = b.Add("bat-3s-lipo", 0, 0);
            var pwm = b.Add("siggen-pwm", 10, 12, 0, ("duty", "0.6"), ("frequency", "490"));
            var rg = b.Add("res-100", 17, 9);
            var rpd = b.Add("res-10000", 22, 14, 270);
            var q = b.Add("irlz44n", 27, 9);
            var m = b.Add("motor-25ga370", 28, -2, 270);
            var d = b.Add("1n5819", 34, -2, 90);

            b.Rail(bat, "+", "VBAT");
            b.Gnd(bat, "-");
            b.Wire(pwm, "+", rg, "A", verticalFirst: true);
            b.Gnd(pwm, "-");
            b.Wire(rg, "B", q, "G");
            b.Wire(rpd, "A", rg, "B", verticalFirst: true);
            b.Gnd(rpd, "B");
            b.Wire(q, "D", m, "B", verticalFirst: true);
            b.Gnd(q, "S");
            b.Rail(m, "A", "VBAT");
            b.Wire(d, "A", m, "B");
            b.Wire(d, "K", m, "A");
            return b.S;
        }

        private static Schematic OpAmpAmplifier(PartLibrary lib)
        {
            var b = new B(lib, "Op-Amp Yükselteç");
            var vp = b.Add("psu-12v", -14, -6);
            var vn = b.Add("psu-12v", -14, 8);
            var sig = b.Add("siggen-sine", -4, 4, 0, ("amplitude", "0.5"));
            var u = b.Add("tl072", 8, 0);
            var rf = b.Add("res-100000", 10, 7);
            var rg = b.Add("res-10000", 2, 11, 270);
            var rl = b.Add("res-10000", 16, 4, 270);

            b.Label(vp, "+", "V+");
            b.Gnd(vp, "-");
            b.Label(vn, "-", "V-");
            var vnPlus = b.Pin(vn, "+");
            var g = b.Add("gnd", vnPlus.X + 4, vnPlus.Y + 1);
            b.Wire(vnPlus, new GridPoint(vnPlus.X, vnPlus.Y - 1), new GridPoint(vnPlus.X + 4, vnPlus.Y - 1), b.Pin(g, "GND"));
            b.Label(u, "V+", "V+");
            b.Label(u, "V-", "V-");
            b.Wire(sig, "+", u, "IN+", verticalFirst: true);
            b.Gnd(sig, "-");
            b.Wire(u, "OUT", rf, "B", verticalFirst: false);
            b.Wire(rg, "A", u, "IN-", verticalFirst: true);   // [giris-kisa] left of IN+: straight up from the resistor it ran over that pin and joined the two
            b.Wire(rf, "A", rg, "A", verticalFirst: false);
            b.Gnd(rg, "B");
            b.Wire(u, "OUT", rl, "A");
            b.Gnd(rl, "B");
            b.Label(u, "OUT", "VOUT");
            return b.S;
        }

        /// <summary>[zamanlayici-555] A 555 on its own: 10 µF charged through 10 k and 68 k and let out through the 68 k, once a second, and an LED on its output.</summary>
        private static Schematic TimerBlinker(PartLibrary lib)
        {
            var b = new B(lib, "555: Yanıp Sönen LED");
            var psu = b.Add("psu-5v", -22, 2);
            var u = b.Add("ne555", 0, 0);
            var ra = b.Add("res-10000", -14, -9, 270);
            var rb = b.Add("res-68000", -14, -2, 270);
            var c = b.Add("ecap-10u", -14, 7, 270);
            var cv = b.Add("cap-10n", -7, 9, 270);
            var r = b.Add("res-330", 13, 1);
            var led = b.Add("led5-green", 19, 6, 270);

            b.Rail(psu, "+", "5V");
            b.Gnd(psu, "-");
            b.Rail(ra, "A", "5V");
            b.Wire(b.Pin(ra, "B"), b.Pin(rb, "A"));
            var (disch, high) = (b.Pin(u, "DISCH"), b.Pin(rb, "A"));
            b.Wire(disch, new GridPoint(disch.X - 4, disch.Y), new GridPoint(disch.X - 4, high.Y), high);
            b.Wire(b.Pin(rb, "B"), b.Pin(c, "+"));
            var (thres, trig) = (b.Pin(u, "THRES"), b.Pin(u, "TRIG"));
            b.Wire(trig, b.Pin(rb, "B"));
            b.Wire(thres, new GridPoint(thres.X - 2, thres.Y), new GridPoint(trig.X - 2, trig.Y));
            b.Gnd(c, "-");
            b.Wire(u, "CONT", cv, "A");
            b.Gnd(cv, "B");
            b.Rail(u, "VCC", "5V");
            b.Wire(b.Pin(u, "RESET"), b.Pin(u, "VCC"));
            b.Gnd(u, "GND");
            b.Wire(u, "OUT", r, "A");
            b.Wire(r, "B", led, "A");
            b.Gnd(led, "K");
            return b.S;
        }

        private static Schematic PowerSupply(PartLibrary lib)
        {
            var b = new B(lib, "7805 Güç Kaynağı");
            var bat = b.Add("bat-12v-sla", 0, 0);
            var cin = b.Add("ecap-100u", 7, 3, 270);
            var reg = b.Add("lm7805", 14, -3);
            var cout = b.Add("cap-100n", 21, 3, 270);
            var load = b.Add("res-47", 27, 3, 270, ("power", "1"));
            var rled = b.Add("res-1000", 33, 0, 270);
            var led = b.Add("led5-green", 33, 8, 270);

            b.Wire(bat, "+", reg, "IN", verticalFirst: true);
            b.Wire(cin, "+", reg, "IN", verticalFirst: true);
            b.Gnd(bat, "-");
            b.Gnd(cin, "-");
            b.Gnd(reg, "GND");
            b.Wire(reg, "OUT", cout, "A");
            b.Wire(reg, "OUT", load, "A");
            b.Wire(reg, "OUT", rled, "A");
            b.Gnd(cout, "B");
            b.Gnd(load, "B");
            b.Wire(rled, "B", led, "A");
            b.Gnd(led, "K");
            b.Label(reg, "OUT", "5V");
            return b.S;
        }

        private static Schematic RcFilter(PartLibrary lib)
        {
            var b = new B(lib, "RC Alçak Geçiren Filtre");
            var gen = b.Add("siggen-square", 0, 0, 0, ("frequency", "200"));
            var r = b.Add("res-1000", 8, -3);
            var c = b.Add("cap-1u", 14, 1, 270);
            b.Wire(gen, "+", r, "A", verticalFirst: true);
            b.Wire(r, "B", c, "A");
            b.Gnd(gen, "-");
            b.Gnd(c, "B");
            b.Label(r, "A", "GİRİŞ");
            b.Label(c, "A", "ÇIKIŞ");
            return b.S;
        }

        private static Schematic RelayLamp(PartLibrary lib)
        {
            var b = new B(lib, "Röle ile Lamba");
            var psu = b.Add("psu-5v", -12, 0);
            var btn = b.Add("tact-6mm", -4, -6);
            var rb = b.Add("res-1000", 4, 2);
            var q = b.Add("2n2222a", 11, 2);
            var k = b.Add("relay-srd-05", 18, -10);
            var d = b.Add("1n4007", 10, -10, 90);
            var lamp = b.Add("lamp-12v-5w", 28, -6, 270);
            var bat = b.Add("bat-12v-sla", 34, 0);

            // Control side: button -> base resistor -> NPN low-side switch for the coil.
            b.Wire(psu, "+", btn, "A", verticalFirst: true);
            b.Label(psu, "+", "5V");
            b.Gnd(psu, "-");
            b.Wire(btn, "B", rb, "A");
            b.Wire(rb, "B", q, "B");
            b.Gnd(q, "E");
            b.Wire(q, "C", k, "COIL2", verticalFirst: true);
            b.Rail(k, "COIL1", "5V");
            b.Wire(d, "A", k, "COIL2", verticalFirst: true);
            b.Wire(d, "K", k, "COIL1", verticalFirst: true);

            // Load side: battery -> lamp -> NO contact; COM to ground.
            b.Wire(lamp, "A", k, "NO", verticalFirst: true);
            b.Wire(lamp, "B", bat, "+");
            b.Gnd(bat, "-");
            var com = b.Pin(k, "COM");
            var g = b.Add("gnd", com.X + 3, com.Y + 11);
            b.Path(com, b.Pin(g, "GND"));
            return b.S;
        }

        private static Schematic NandLogic(PartLibrary lib)
        {
            var b = new B(lib, "NAND Kapısı");
            var psu = b.Add("psu-5v", -14, 0);
            var s1 = b.Add("toggle-spst", -4, -6);
            // [fix] SW2's line runs below R1's grounded end: at y = 4 R1's lower pin sat on it and tied input B to ground
            var s2 = b.Add("toggle-spst", -4, 7);
            var r1 = b.Add("res-10000", 3, -1, 270);
            var r2 = b.Add("res-10000", 6, 12, 270);
            var u = b.Add("74hc00", 12, 0);
            var rl = b.Add("res-330", 20, 0);
            var led = b.Add("led5-blue", 26, 4, 270);

            b.Rail(psu, "+", "5V");
            b.Gnd(psu, "-");
            b.Rail(s1, "A", "5V");
            b.Rail(s2, "A", "5V");
            b.Wire(s1, "B", u, "A");
            b.Wire(s2, "B", u, "B");
            b.Wire(r1, "A", s1, "B", verticalFirst: true);
            b.Wire(r2, "A", s2, "B", verticalFirst: true);
            b.Gnd(r1, "B");
            b.Gnd(r2, "B");
            b.Rail(u, "VCC", "5V");
            b.Gnd(u, "GND");
            b.Wire(u, "Y", rl, "A");
            b.Wire(rl, "B", led, "A");
            b.Gnd(led, "K");
            return b.S;
        }
    }
}
