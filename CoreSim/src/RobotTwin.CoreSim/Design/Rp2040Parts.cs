using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Firmware.Esp32;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [rp2040] The Raspberry Pi Pico (RP2040): its 40 pins as on the board, a sketch run by the same Arduino model as the
    /// ESP32's fast mode built as an RP2040 (Arduino-Pico's names: GP0–GP28, the LED on GP25, ADC0–2 on GP26–28,
    /// analogRead() 10 bits by default, delay() exact). Its supply as the board's: VBUS through the Schottky to VSYS, the
    /// RT6150 buck-boost to 3V3 (enabled by 3V3_EN, pulled up to VSYS); RUN is the reset with its pull-up; GPIOs drive 4 mA
    /// by default with 50 kΩ pulls, the LED on GP25 has its own resistor.
    /// </summary>
    public static class Rp2040Parts
    {
        public const string PicoId = "rpi-pico";

        /// <summary>
        /// [pico-w] The Pico W: the same board and pins with an Infineon CYW43439 for 2.4 GHz Wi-Fi beside the RP2040 (on
        /// GP23–25 and GP29 inside the board); its LED is on the CYW43439's own GPIO0, which Arduino-Pico calls pin 64.
        /// </summary>
        public const string PicoWId = "rpi-pico-w";

        /// <summary>
        /// [pico-w] The first line a Pico W's sketch is built with: the build takes Arduino-Pico's Pico W names from it
        /// (ARDUINO_RASPBERRY_PI_PICO_W, LED_BUILTIN 64), in its own cache apart from a Pico's.
        /// </summary>
        public const string PicoWMarker = "//@robotwin rp2040 pico-w\n";

        /// <summary>
        /// [pico-w] What the CYW43439 adds to the board's draw while its radio is on (A): it receives at about 40 mA from its
        /// 3.3 V (its datasheet's receive current); a Pico W with Wi-Fi up draws about twice a plain Pico's.
        /// </summary>
        public const double WifiCurrent = 0.04;

        /// <summary>The internal GPIO index the model gives the CYW43439's GPIO0 (pin 64 in the sketch).</summary>
        public const int WlGpio0 = 30;

        /// <summary>
        /// From reset to setup(): the boot ROM, boot2 setting up the flash's XIP and Arduino-Pico's start (clocks, USB) take
        /// about 20 ms on a Pico, where an ESP32's bootloader takes about 300.
        /// </summary>
        public const double BootDelay = 0.02;

        /// <summary>The board's header from pin 1 down the left and from pin 40 down the right, as its silkscreen.</summary>
        public static readonly string[] Left =
        {
            "GP0", "GP1", "GND", "GP2", "GP3", "GP4", "GP5", "GND2", "GP6", "GP7", "GP8", "GP9", "GND3", "GP10", "GP11", "GP12", "GP13",
            "GND4", "GP14", "GP15"
        };

        public static readonly string[] Right =
        {
            "VBUS", "VSYS", "GND7", "3V3_EN", "3V3", "ADC_VREF", "GP28", "AGND", "GP27", "GP26", "RUN", "GP22", "GND6", "GP21", "GP20",
            "GP19", "GP18", "GND5", "GP17", "GP16"
        };

        public static bool IsRp2040Part(string? partId) => string.Equals(partId, PicoId, StringComparison.OrdinalIgnoreCase) || IsPicoW(partId);

        /// <summary>[pico-w] A Pico W (Wi-Fi on the board).</summary>
        public static bool IsPicoW(string? partId) => string.Equals(partId, PicoWId, StringComparison.OrdinalIgnoreCase);

        /// <summary>The pin a GPIO is on ("GP7"), or null for one the board does not bring out (GP23–25, GP29 are on the board itself).</summary>
        public static string? PinName(int gpio) => gpio >= 0 && gpio <= 28 && (gpio <= 22 || gpio >= 26) ? "GP" + gpio.ToString(CultureInfo.InvariantCulture) : null;

        public static void Register(PartLibrary lib)
        {
            if (lib == null) throw new ArgumentNullException(nameof(lib));
            Register(lib, false);
            Register(lib, true);
        }

        private static void Register(PartLibrary lib, bool wireless)
        {
            var part = new PartDefinition
            {
                Id = wireless ? PicoWId : PicoId,
                Name = wireless ? "Raspberry Pi Pico W" : "Raspberry Pi Pico",
                Category = StandardParts.Boards,
                RefPrefix = "U",
                Symbol = SymbolKind.Board,
                SymbolVariant = wireless ? "pico w" : "pico",
                Footprint = "RPI-PICO",
                ValueKey = string.Empty,
                Description = wireless
                    ? "RP2040 ve CYW43439 (2,4 GHz Wi-Fi): çizim Arduino-Pico'nun Pico W adlarıyla, RobotWin'in Arduino modeliyle çalışır; WiFi.h " +
                      "dünyanın radyosuna bağlanır (modem, erişim noktası, UDP/TCP, internet sunucusu). Yerleşik LED CYW43439'un GPIO0'ında " +
                      "(LED_BUILTIN = 64). GP0–GP28 (3,3 V), ADC0–2 GP26–28'de. Radyo açıkken kart yaklaşık 40 mA fazla çeker. Pinleri Pico'nunkiyle aynı."
                    : "RP2040 (iki Cortex-M0+ çekirdek, 133 MHz): çizim Arduino-Pico'nun adlarıyla, RobotWin'in Arduino modeliyle çalışır. " +
                      "GP0–GP28 (3,3 V), yerleşik LED GP25'te, ADC0–2 GP26–28'de (12 bit, analogRead varsayılan 10 bit). VBUS (USB 5 V) " +
                      "Schottky ile VSYS'e, RT6150 buck-boost VSYS'ten (1,8–5,5 V) 3V3'e. RUN sıfırlama, 3V3_EN regülatörü kapatır."
            };
            part.Parameters.Add(new ParameterDefinition("usb", "USB bağlı", "true", "", new[] { "true", "false" }));
            part.Parameters.Add(new ParameterDefinition("idle", "Çalışma akımı", "25m", "A"));
            int rows = Math.Max(Left.Length, Right.Length);
            double top = -(rows - 1);
            for (int i = 0; i < Left.Length; i++) part.Pins.Add(new PinDefinition(Left[i], (i + 1).ToString(CultureInfo.InvariantCulture), -7, top + 2 * i));
            for (int i = 0; i < Right.Length; i++) part.Pins.Add(new PinDefinition(Right[i], (40 - i).ToString(CultureInfo.InvariantCulture), 7, top + 2 * i));
            part.HalfWidth = 6;
            part.HalfHeight = rows;
            part.InternalConnections.Add(new[] { "GND", "GND2", "GND3", "GND4", "GND5", "GND6", "GND7", "AGND" });
            part.Build = c => Build(c, wireless);
            lib.Add(part);
            // in the part library under Boards, as the ESP32 boards are
            lib.AddPreset(wireless
                ? new PartPreset(PicoWId, "Raspberry Pi Pico W", part.Id, StandardParts.Boards,
                    "RP2040 ve CYW43439 Wi-Fi (2,4 GHz), 2 MB flash, LED CYW43439'ta, 3.3 V lojik, 40 pin", new Dictionary<string, string>())
                : new PartPreset(PicoId, "Raspberry Pi Pico", part.Id, StandardParts.Boards,
                    "RP2040, iki Cortex-M0+ çekirdek 133 MHz, 2 MB flash, GP25'te yeşil LED, 3.3 V lojik, 40 pin", new Dictionary<string, string>()));
        }

        private static void Build(PartBuildContext c, bool wireless)
        {
            int vsys = c.Pin("VSYS"), vbus = c.Pin("VBUS"), v3 = c.Pin("3V3"), gnd = c.Pin("GND"), run = c.Pin("RUN"), en = c.Pin("3V3_EN");
            if (c.Flag("usb") || WirelessParts.UsbFromCable(c))
            {
                int usb = WirelessParts.UsbSupply(c, gnd, 0.2);
                c.Add(new Resistor(c.Sub("RVBUS"), usb, vbus, 0.05));
            }

            // VBUS → VSYS through the MBR120 Schottky (D1)
            c.Add(new Diode(c.Sub("D1"), vbus, vsys)
            {
                SaturationCurrent = 2e-6, Ideality = 1.1, SeriesResistance = 0.08, BreakdownVoltage = 20, BreakdownCurrent = 1e-3, BandGap = 0.69,
                MaxCurrent = 1.0, ThermalResistance = 150
            });
            c.Add(new Capacitor(c.Sub("CSYS"), vsys, gnd, 10e-6));
            c.Add(new Resistor(c.Sub("REN"), vsys, en, 100e3));   // 3V3_EN pulled up to VSYS

            // RT6150B: VSYS 1.8–5.5 V to 3.3 V, 800 mA. Buck from USB as most Picos run; below 3.3 V its boost stage holds the
            // rail, which the step-down model passes through less a drop.
            c.Add(new SwitchingRegulator(c.Sub("SMPS"), ConverterTopology.Buck, vsys, gnd, v3)
            {
                OutputVoltage = 3.3, CurrentLimit = 0.8, Synchronous = true, PowerSave = true,   // [guc-tasarrufu] GP23 holds its PS pin low
                Frequency = 1.5e6, Inductance = 1e-6, MinInput = 1.8, MaxInput = 5.5,
                QuiescentCurrent = 60e-6, SoftStart = 0.5e-3, MaxDuty = 1.0
            });
            c.Add(new Capacitor(c.Sub("C3V3"), v3, gnd, 22e-6));

            // RUN: the RP2040's reset, pulled up internally (≈ 50 kΩ)
            c.Add(new Resistor(c.Sub("RRUN"), v3, run, 50e3));
            c.Add(new Esp32ChipLoad(c.Sub("CHIP"), v3, gnd, run, c.Num("idle", 0.025)) { Chip = "RP2040", MaxSupply = 3.63 });   // [cip-besleme] IOVDD: 3.63 V

            foreach (string name in Left.Concat(Right).Where(n => n.StartsWith("GP", StringComparison.Ordinal)))
            {
                c.Add(new DigitalPin(c.Sub(name), c.Pin(name), v3, gnd)
                {
                    DriveResistance = 70.0,      // 4 mA drive (the default): ≈ 0.3 V drop at 4 mA
                    PullupResistance = 50e3,
                    AbsoluteMaxCurrent = 0.05,
                    Protection = name is "GP26" or "GP27" or "GP28" ? PinProtection.Rp2040Analog : PinProtection.Rp2040Digital
                });
            }

            // the green LED on the board through its 470 Ω (not on the header): on GP25, on a Pico W on the CYW43439's GPIO0
            string driver = wireless ? "WL_GPIO0" : "GP25";
            int led = c.Internal(driver), a = c.Internal("led");
            c.Add(new DigitalPin(c.Sub(driver), led, v3, gnd) { DriveResistance = 70.0, PullupResistance = 50e3, AbsoluteMaxCurrent = 0.05 });
            c.Add(new Resistor(c.Sub("RLED"), led, a, 470));
            c.Add(new Led(c.Sub("LED"), a, gnd, 2.0, 0.02));
        }
    }
}
