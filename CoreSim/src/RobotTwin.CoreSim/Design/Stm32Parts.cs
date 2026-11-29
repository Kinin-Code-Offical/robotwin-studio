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
    /// [stm32] The "Blue Pill" (STM32F103C8T6, a 72 MHz Cortex-M3, 64 KB flash, 20 KB RAM): its 40 header pins as the board
    /// has them, a sketch run by the same Arduino model as the ESP32's fast mode built as an STM32 (STM32duino's names:
    /// PA0–PA15, PB0–PB15, PC13–PC15, the LED on PC13 lit when the pin is low, analogRead() 10 bits by default of the 12-bit
    /// ADC against VDDA). Its supply as the board's: the 5V pin (the USB's VBUS on the board) through the 662K (XC6206) LDO to
    /// 3V3; NRST with its 10 kΩ pull-up; the power LED and the PC13 LED each behind 510 Ω; PA12 (USB D+) with the board's 10 kΩ
    /// pull-up. GPIOs push 8 mA within 0.4 V (about 50 Ω); PC13–PC15 sink only 3 mA (the backup domain's pins).
    /// </summary>
    public static class Stm32Parts
    {
        public const string BluePillId = "stm32-bluepill";

        /// <summary>
        /// The first line an STM32 sketch is built with: the build takes STM32duino's Blue Pill names from it, in its own cache
        /// apart from an ESP32's and a Pico's (any of the HAL model's builders takes it).
        /// </summary>
        public const string Marker = "//@robotwin stm32 bluepill\n";

        /// <summary>From reset to setup(): the HSE's start, the PLL's lock and STM32duino's init take about 2 ms (no bootloader).</summary>
        public const double BootDelay = 0.002;

        /// <summary>
        /// A Cortex-M3 at 72 MHz against the ESP32's 240 MHz LX6 the HAL's call costs are measured on: its calls take this many
        /// times as long.
        /// </summary>
        public const double CostScale = 240.0 / 72.0;

        /// <summary>The header from pin 1 (VBAT) down one row and from pin 40 (PB12) down the other, facing pin 1.</summary>
        public static readonly string[] Left =
        {
            "VBAT", "PC13", "PC14", "PC15", "PA0", "PA1", "PA2", "PA3", "PA4", "PA5", "PA6", "PA7", "PB0", "PB1", "PB10", "PB11", "NRST",
            "3V3", "GND", "GND2"
        };

        public static readonly string[] Right =
        {
            "PB12", "PB13", "PB14", "PB15", "PA8", "PA9", "PA10", "PA11", "PA12", "PA15", "PB3", "PB4", "PB5", "PB6", "PB7", "PB8", "PB9",
            "5V", "GND3", "3V3_2"
        };

        /// <summary>The timer channels analogWrite() makes a PWM on (STM32duino's PinMap_TIM for the F103C8); on the others a digital level.</summary>
        public static readonly string[] PwmPins =
        {
            "PA0", "PA1", "PA2", "PA3", "PA6", "PA7", "PA8", "PA9", "PA10", "PA11", "PA15", "PB0", "PB1", "PB3", "PB4", "PB5", "PB6", "PB7",
            "PB8", "PB9", "PB10", "PB11", "PB13", "PB14", "PB15"
        };

        public static bool IsStm32Part(string? partId) => string.Equals(partId, BluePillId, StringComparison.OrdinalIgnoreCase);

        /// <summary>The model's index of a pin: PA0–PA15 0–15, PB0–PB15 16–31, PC13–PC15 32–34 (STM32duino's own pin numbers).</summary>
        public static int IndexOf(string pin)
        {
            if (pin == null || pin.Length < 3 || pin[0] != 'P' || !int.TryParse(pin.Substring(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return -1;
            return pin[1] switch
            {
                'A' when n <= 15 => n,
                'B' when n <= 15 => 16 + n,
                'C' when n >= 13 && n <= 15 => 32 + n - 13,
                _ => -1
            };
        }

        /// <summary>The pin of a model index ("PB7"), or null.</summary>
        public static string? PinName(int index) =>
            index < 0 ? null : index < 16 ? "PA" + index.ToString(CultureInfo.InvariantCulture)
            : index < 32 ? "PB" + (index - 16).ToString(CultureInfo.InvariantCulture)
            : index < 35 ? "PC" + (index - 19).ToString(CultureInfo.InvariantCulture) : null;

        public static void Register(PartLibrary lib)
        {
            if (lib == null) throw new ArgumentNullException(nameof(lib));
            var part = new PartDefinition
            {
                Id = BluePillId,
                Name = "STM32 Blue Pill (STM32F103C8)",
                Category = StandardParts.Boards,
                RefPrefix = "U",
                Symbol = SymbolKind.Board,
                SymbolVariant = "blue pill",
                Footprint = "STM32-BLUEPILL",
                ValueKey = string.Empty,
                Description = "STM32F103C8T6 (Cortex-M3, 72 MHz, 64 KB flash, 20 KB RAM): çizim STM32duino'nun adlarıyla, RobotWin'in Arduino " +
                              "modeliyle çalışır. PA0–PA15, PB0–PB15, PC13–PC15 (3,3 V; PA8–PA15 ve PB'nin çoğu 5 V'a dayanıklı). Yerleşik LED " +
                              "PC13'te, pin düşükken yanar. ADC 12 bit (analogRead varsayılan 10 bit) PA0–PA7, PB0, PB1'de. Serial PA9/PA10, Wire " +
                              "PB7/PB6, SPI PA5–PA7. 5V pini USB'nin VBUS'udur; 662K LDO 3V3'ü verir."
            };
            part.Parameters.Add(new ParameterDefinition("usb", "USB bağlı", "true", "", new[] { "true", "false" }));
            part.Parameters.Add(new ParameterDefinition("idle", "Çalışma akımı", "30m", "A"));
            int rows = Math.Max(Left.Length, Right.Length);
            double top = -(rows - 1);
            for (int i = 0; i < Left.Length; i++) part.Pins.Add(new PinDefinition(Left[i], (i + 1).ToString(CultureInfo.InvariantCulture), -7, top + 2 * i));
            for (int i = 0; i < Right.Length; i++) part.Pins.Add(new PinDefinition(Right[i], (40 - i).ToString(CultureInfo.InvariantCulture), 7, top + 2 * i));
            part.HalfWidth = 6;
            part.HalfHeight = rows;
            part.InternalConnections.Add(new[] { "GND", "GND2", "GND3" });
            part.InternalConnections.Add(new[] { "3V3", "3V3_2" });
            part.Build = Build;
            lib.Add(part);
            lib.AddPreset(new PartPreset(BluePillId, "STM32 Blue Pill", part.Id, StandardParts.Boards,
                "STM32F103C8T6, Cortex-M3 72 MHz, 64 KB flash, PC13'te LED, 3.3 V lojik, 40 pin", new Dictionary<string, string>()));
        }

        private static void Build(PartBuildContext c)
        {
            int v5 = c.Pin("5V"), v3 = c.Pin("3V3"), gnd = c.Pin("GND"), nrst = c.Pin("NRST");
            if (c.Flag("usb") || WirelessParts.UsbFromCable(c))
            {
                int usb = WirelessParts.UsbSupply(c, gnd, 0.2);
                c.Add(new Resistor(c.Sub("RVBUS"), usb, v5, 0.05));   // the USB's VBUS is the 5V pin on the board
            }

            c.Add(new Capacitor(c.Sub("C5V"), v5, gnd, 10e-6));
            // 662K (XC6206P332MR): 3.3 V, 250 mA, 0.25 V dropout at 100 mA, up to 6 V in, ~1 µA quiescent
            c.Add(new LinearRegulator(c.Sub("REG3V3"), v5, gnd, v3, 3.3)
            {
                Dropout = 0.25, CurrentLimit = 0.25, MaxInputVoltage = 6, ThermalResistance = 250, QuiescentCurrent = 1e-6
            });
            c.Add(new Capacitor(c.Sub("C3V3"), v3, gnd, 10e-6));

            c.Add(new Resistor(c.Sub("RNRST"), v3, nrst, 10e3));   // NRST: 10 kΩ to 3V3, the reset button and 100 nF on the board
            c.Add(new Esp32ChipLoad(c.Sub("CHIP"), v3, gnd, nrst, c.Num("idle", 0.03)));
            c.Add(new Resistor(c.Sub("RVBAT"), c.Pin("VBAT"), gnd, 10e6));

            foreach (string name in Left.Concat(Right).Where(n => IndexOf(n) >= 0))
            {
                bool backup = name.StartsWith("PC", StringComparison.Ordinal);   // PC13–15: 3 mA sink, 2 MHz
                c.Add(new DigitalPin(c.Sub(name), c.Pin(name), v3, gnd)
                {
                    DriveResistance = backup ? 150.0 : 50.0,
                    PullupResistance = 40e3,
                    AbsoluteMaxCurrent = backup ? 0.01 : 0.025
                });
            }

            c.Add(new Resistor(c.Sub("RUSBDP"), v3, c.Pin("PA12"), 10e3));   // the board's USB D+ pull-up (10 kΩ, not the 1.5 kΩ USB asks for)

            // the power LED, and the PC13 LED from 3V3 to the pin (lit while PC13 sinks)
            int pa = c.Internal("pwr");
            c.Add(new Resistor(c.Sub("RPWR"), v3, pa, 510));
            c.Add(new Led(c.Sub("LEDPWR"), pa, gnd, 2.0, 0.02));
            int la = c.Internal("led");
            c.Add(new Resistor(c.Sub("RLED"), v3, la, 510));
            c.Add(new Led(c.Sub("LED"), la, c.Pin("PC13"), 2.0, 0.02));
        }
    }
}
