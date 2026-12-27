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
    /// [stm32] An STM32 board the HAL model runs: its part, the marker its sketch is built with (its own HAL cache, STM32duino's
    /// names for it), and its variant's digital pins. A sketch's pin number is the variant's digital pin (its index in
    /// STM32duino's digitalPin[], rw_stm32_board.h), and so is the model's GPIO index; an analog-capable pin's name is PIN_Ax
    /// in the sketch, the same digital pin here.
    /// </summary>
    public sealed class Stm32Board
    {
        public Stm32Board(string partId, string key, string mcu, string marker, double bootDelay, double costScale, string?[] digital, string sda, string scl)
        {
            PartId = partId;
            Key = key;
            Mcu = mcu;
            Marker = marker;
            BootDelay = bootDelay;
            CostScale = costScale;
            Digital = digital;
            Sda = sda;
            Scl = scl;
        }

        public string PartId { get; }

        /// <summary>The HAL build's board ("bluepill", "nucleo-f401re").</summary>
        public string Key { get; }

        public string Mcu { get; }

        /// <summary>The first line its sketch is built with (any of the HAL model's builders takes it).</summary>
        public string Marker { get; }

        /// <summary>From reset to setup().</summary>
        public double BootDelay { get; }

        /// <summary>Its core against the ESP32's 240 MHz LX6 the HAL's call costs are measured on: its calls take this many times as long.</summary>
        public double CostScale { get; }

        /// <summary>STM32duino's digitalPin[]: the chip pin of each digital pin number (null: not connected).</summary>
        public IReadOnlyList<string?> Digital { get; }

        /// <summary>Wire's default pins (PIN_WIRE_SDA / PIN_WIRE_SCL) by their chip names.</summary>
        public string Sda { get; }

        public string Scl { get; }

        /// <summary>The model's index (the digital pin number) of a chip pin, or −1.</summary>
        public int IndexOf(string pin)
        {
            if (string.IsNullOrEmpty(pin)) return -1;
            for (int i = 0; i < Digital.Count; i++)
                if (string.Equals(Digital[i], pin, StringComparison.Ordinal)) return i;
            return -1;
        }

        /// <summary>The chip pin of a model index ("PB7"), or null.</summary>
        public string? PinName(int index) => index >= 0 && index < Digital.Count ? Digital[index] : null;
    }

    /// <summary>
    /// [stm32] The STM32 boards: the "Blue Pill" (STM32F103C8T6) and ST's NUCLEO-F401RE (MB1136), each with its pins as the
    /// board has them and its sketch run by the same Arduino model as the ESP32's fast mode built as that STM32 (STM32duino's
    /// names: the variant's digital pins, PIN_Ax, the LED, analogRead() 10 bits by default of the 12-bit ADC against VDDA).
    /// </summary>
    public static class Stm32Parts
    {
        public const string BluePillId = "stm32-bluepill";
        public const string NucleoF401Id = "stm32-nucleo-f401re";

        /// <summary>The first line a Blue Pill's sketch is built with.</summary>
        public const string Marker = "//@robotwin stm32 bluepill\n";

        /// <summary>The first line a NUCLEO-F401RE's sketch is built with.</summary>
        public const string NucleoMarker = "//@robotwin stm32 nucleo-f401re\n";

        /// <summary>From reset to setup() on a Blue Pill: the HSE's start, the PLL's lock and STM32duino's init take about 2 ms (no bootloader).</summary>
        public const double BootDelay = 0.002;

        /// <summary>A Cortex-M3 at 72 MHz against the ESP32's 240 MHz LX6.</summary>
        public const double CostScale = 240.0 / 72.0;

        /// <summary>The Blue Pill: STM32duino's variant_PILL_F103Cx (D0–D16 down the left side from the USB, D17–D34 the right).</summary>
        public static readonly Stm32Board BluePill = new Stm32Board(BluePillId, "bluepill", "stm32f103", Marker, BootDelay, CostScale, new string?[]
        {
            "PB9", "PB8", "PB7", "PB6", "PB5", "PB4", "PB3", "PA15", "PA12", "PA11", "PA10", "PA9", "PA8", "PB15", "PB14", "PB13", "PB12",
            "PC13", "PC14", "PC15", "PA0", "PA1", "PA2", "PA3", "PA4", "PA5", "PA6", "PA7", "PB0", "PB1", "PB10", "PB11", "PB2", "PA13", "PA14"
        }, "PB7", "PB6");

        /// <summary>
        /// The NUCLEO-F401RE: STM32duino's variant_NUCLEO_F401RE (D0–D15 the Arduino headers, D16–D51 the ST morpho ones; D18
        /// is BOOT0). Its HSE is the ST-LINK's 8 MHz MCO, no crystal to start: the PLL's lock and STM32duino's init take about
        /// 1 ms. A Cortex-M4F at 84 MHz.
        /// </summary>
        public static readonly Stm32Board NucleoF401RE = new Stm32Board(NucleoF401Id, "nucleo-f401re", "stm32f401", NucleoMarker, 0.001, 240.0 / 84.0,
            new string?[]
            {
                "PA3", "PA2", "PA10", "PB3", "PB5", "PB4", "PB10", "PA8", "PA9", "PC7", "PB6", "PA7", "PA6", "PA5", "PB9", "PB8",
                "PC10", "PC12", null, "PA13", "PA14", "PA15", "PB7", "PC13", "PC14", "PC15", "PH0", "PH1", "PC2", "PC3",
                "PC11", "PD2", "PC9", "PC8", "PC6", "PC5", "PA12", "PA11", "PB12", "PB11", "PB2", "PB1", "PB15", "PB14", "PB13", "PC4",
                "PA0", "PA1", "PA4", "PB0", "PC1", "PC0"
            }, "PB9", "PB8");

        public static IReadOnlyList<Stm32Board> Boards { get; } = new[] { BluePill, NucleoF401RE };

        /// <summary>The board of a part, or null.</summary>
        public static Stm32Board? Board(string? partId) => Boards.FirstOrDefault(b => string.Equals(b.PartId, partId, StringComparison.OrdinalIgnoreCase));

        /// <summary>The board whose marker a sketch starts with, or null.</summary>
        public static Stm32Board? BoardOfSource(string source) => source == null ? null : Boards.FirstOrDefault(b => source.StartsWith(b.Marker, StringComparison.Ordinal));

        /// <summary>The board a compiled part is, from the pins it has (a Nucleo's morpho PD2, a Blue Pill's PB12 header), or null.</summary>
        public static Stm32Board? BoardByPins(Func<string, bool> hasPin) =>
            hasPin("PD2") && hasPin("PC10") ? NucleoF401RE : hasPin("PA0") && hasPin("VBAT") ? BluePill : null;

        public static bool IsStm32Part(string? partId) => Board(partId) != null;

        /// <summary>A Blue Pill's model index of a pin (its digital pin number), or −1.</summary>
        public static int IndexOf(string pin) => BluePill.IndexOf(pin);

        /// <summary>A Blue Pill's pin of a model index ("PB7"), or null.</summary>
        public static string? PinName(int index) => BluePill.PinName(index);

        // ================================================================ the Blue Pill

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

        // ================================================================ the NUCLEO-F401RE

        /// <summary>
        /// The ST morpho connector CN7 from pin 1 to 38 (UM1724's Figure 18): odd pins on its outer row, even ones on the inner
        /// row beside the Arduino CN6/CN8. PC14/PC15 (SB48/SB49) and PH0/PH1 (SB54/SB55) are left off it by the board's default
        /// solder bridges: the pins are there, nothing is on them.
        /// </summary>
        public static readonly string[] Cn7 =
        {
            "PC10", "PC11", "PC12", "PD2", "VDD", "E5V", "BOOT0", "GND", "NC1", "NC2", "NC3", "IOREF", "PA13", "NRST", "PA14", "3V3", "PA15", "5V",
            "GND2", "GND3", "PB7", "GND4", "PC13", "VIN", "PC14", "NC4", "PC15", "PA0", "PH0", "PA1", "PH1", "PA4", "VBAT", "PB0", "PC2", "PC1",
            "PC3", "PC0"
        };

        /// <summary>CN10 from pin 1 to 38: odd pins on its inner row beside the Arduino CN5/CN9, even ones outside. Its pin 18 is NC on the F401RE.</summary>
        public static readonly string[] Cn10 =
        {
            "PC9", "PC8", "PB8", "PC6", "PB9", "PC5", "AVDD", "U5V", "GND5", "NC5", "PA5", "PA12", "PA6", "PA11", "PA7", "PB12", "PB6", "NC6",
            "PC7", "GND6", "PA9", "PB2", "PA8", "PB1", "PB10", "PB15", "PB4", "PB14", "PB5", "PB13", "PB3", "AGND", "PA10", "PC4", "PA2", "NC7",
            "PA3", "NC8"
        };

        /// <summary>The F401RE's timer channels (PinMap_TIM): analogWrite() makes a PWM there.</summary>
        public static readonly string[] NucleoPwmPins =
        {
            "PA0", "PA1", "PA2", "PA3", "PA5", "PA6", "PA7", "PA8", "PA9", "PA10", "PA11", "PA15", "PB0", "PB1", "PB3", "PB4", "PB5", "PB6",
            "PB7", "PB8", "PB9", "PB10", "PB13", "PB14", "PB15", "PC6", "PC7", "PC8", "PC9"
        };

        /// <summary>The morpho pins with nothing of the chip on them by the board's default (solder bridges open, or no such pin).</summary>
        /// <summary>[pin-koruma] The STM32F103's pins that are not five-volt tolerant (its sheet's pin table has no FT on them); PC13–15 are the others.</summary>
        private static readonly HashSet<string> BluePillOrdinary = new HashSet<string>(StringComparer.Ordinal) { "PA0", "PA1", "PA2", "PA3", "PA4", "PA5", "PA6", "PA7", "PB0", "PB1", "PB5" };

        private static readonly HashSet<string> NucleoUnwired = new HashSet<string>(StringComparer.Ordinal) { "PC14", "PC15", "PH0", "PH1" };

        public static void Register(PartLibrary lib)
        {
            if (lib == null) throw new ArgumentNullException(nameof(lib));
            RegisterBluePill(lib);
            RegisterNucleo(lib);
        }

        private static void RegisterBluePill(PartLibrary lib)
        {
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
            part.Build = BuildBluePill;
            lib.Add(part);
            lib.AddPreset(new PartPreset(BluePillId, "STM32 Blue Pill", part.Id, StandardParts.Boards,
                "STM32F103C8T6, Cortex-M3 72 MHz, 64 KB flash, PC13'te LED, 3.3 V lojik, 40 pin", new Dictionary<string, string>()));
        }

        private static void BuildBluePill(PartBuildContext c)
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
                Dropout = 0.25, CurrentLimit = 0.25, MaxInputVoltage = 6, ThermalResistance = 250, QuiescentCurrent = 1e-6, ChipPackage = "SOT23", PassesBack = true
            });
            c.Add(new Capacitor(c.Sub("C3V3"), v3, gnd, 10e-6));

            c.Add(new Resistor(c.Sub("RNRST"), v3, nrst, 10e3));   // NRST: 10 kΩ to 3V3, the reset button and 100 nF on the board
            c.Add(new Esp32ChipLoad(c.Sub("CHIP"), v3, gnd, nrst, c.Num("idle", 0.03)) { Chip = "STM32F103", MaxSupply = 4.0 });   // [cip-besleme] VDD − VSS: 4.0 V
            c.Add(new Resistor(c.Sub("RVBAT"), c.Pin("VBAT"), gnd, 10e6));

            foreach (string name in Left.Concat(Right).Where(n => BluePill.IndexOf(n) >= 0))
            {
                bool backup = name.StartsWith("PC", StringComparison.Ordinal);   // PC13–15: 3 mA sink, 2 MHz
                c.Add(new DigitalPin(c.Sub(name), c.Pin(name), v3, gnd)
                {
                    DriveResistance = backup ? 150.0 : 50.0,
                    PullupResistance = 40e3,
                    AbsoluteMaxCurrent = backup ? 0.01 : 0.025,
                    Protection = backup || BluePillOrdinary.Contains(name) ? PinProtection.Stm32 : PinProtection.Stm32FiveVolt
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

        private static void RegisterNucleo(PartLibrary lib)
        {
            var part = new PartDefinition
            {
                Id = NucleoF401Id,
                Name = "STM32 Nucleo-F401RE",
                Category = StandardParts.Boards,
                RefPrefix = "U",
                Symbol = SymbolKind.Board,
                SymbolVariant = "nucleo-64",
                Footprint = "STM32-NUCLEO64",
                ValueKey = string.Empty,
                Description = "ST'nin NUCLEO-F401RE kartı (MB1136): STM32F401RET6 (Cortex-M4F, 84 MHz, 512 KB flash, 96 KB RAM), çizim " +
                              "STM32duino'nun adlarıyla (D0–D15 Arduino başlıkları, D16–D51 ST morpho), RobotWin'in Arduino modeliyle çalışır. " +
                              "Pinler morpho başlıkları CN7 ve CN10'da (Arduino başlıkları aynı hatlara bağlı). LD2 PA5'te (D13), pin yüksekken " +
                              "yanar; B1 PC13'te, basılınca düşük. Serial USART2 PA2/PA3'te, ST-LINK'in sanal COM portu. Wire D14/D15 " +
                              "(PB9/PB8), SPI D13/D12/D11/D10. USB'nin 5 V'u ST-LINK'in anahtarıyla 5V'a, LD39050 3V3'e; VIN 7–12 V LD1117 " +
                              "ile E5V'ye (JP5 E5V'de)."
            };
            part.Parameters.Add(new ParameterDefinition("usb", "USB bağlı", "true", "", new[] { "true", "false" }));
            part.Parameters.Add(new ParameterDefinition("jp5", "JP5 (güç kaynağı)", "U5V", "", new[] { "U5V", "E5V" }));
            part.Parameters.Add(new ParameterDefinition("vcp", "ST-LINK sanal COM (PA2/PA3)", "true", "", new[] { "true", "false" }));
            part.Parameters.Add(new ParameterDefinition("idle", "Çalışma akımı", "13m", "A"));
            for (int i = 0; i < Cn7.Length; i++) part.Pins.Add(new PinDefinition(Cn7[i], "CN7-" + (i + 1).ToString(CultureInfo.InvariantCulture), -9, -37 + 2 * i));
            for (int i = 0; i < Cn10.Length; i++) part.Pins.Add(new PinDefinition(Cn10[i], "CN10-" + (i + 1).ToString(CultureInfo.InvariantCulture), 9, -37 + 2 * i));
            part.HalfWidth = 8;
            part.HalfHeight = 38;
            part.InternalConnections.Add(new[] { "GND", "GND2", "GND3", "GND4", "GND5", "GND6", "AGND" });
            part.InternalConnections.Add(new[] { "3V3", "IOREF", "VDD", "AVDD" });   // VDD through JP6 (IDD), AVDD with it, IOREF the 3.3 V
            part.Build = BuildNucleo;
            lib.Add(part);
            lib.AddPreset(new PartPreset(NucleoF401Id, "STM32 Nucleo-F401RE", part.Id, StandardParts.Boards,
                "STM32F401RET6, Cortex-M4F 84 MHz, 512 KB flash, ST-LINK, Arduino ve morpho başlıkları, PA5'te LED, PC13'te buton",
                new Dictionary<string, string>()));
        }

        /// <summary>
        /// The NUCLEO-F401RE as MB1136 rev C's schematic has it: the USB's 5 V (U5V) switched to 5V by the ST-LINK's T2
        /// (STS7PF30L) with JP5 on U5V, or 5V from E5V with JP5 on E5V, where VIN comes through the LD1117S50 (U3) and D4
        /// (STPS2L30A); the LD39050PU33R (U4) makes 3V3 from 5V; LD3 (red, 1 kΩ) shows 5V; LD2 (green) from D13 through 510 Ω
        /// (SB21); B1 on PC13 through 100 Ω with 4.7 kΩ to VDD and 100 nF (released); the ST-LINK's TX on PA3 and its RX on
        /// PA2 (SB13/SB14) while it is powered. GPIOs push 8 mA within 0.4 V (about 50 Ω); PC13 sinks 3 mA.
        /// </summary>
        private static void BuildNucleo(PartBuildContext c)
        {
            int v5 = c.Pin("5V"), v3 = c.Pin("3V3"), gnd = c.Pin("GND"), nrst = c.Pin("NRST"), u5v = c.Pin("U5V"), e5v = c.Pin("E5V"), vin = c.Pin("VIN");
            bool usb = c.Flag("usb") || WirelessParts.UsbFromCable(c);
            if (usb)
            {
                int bus = WirelessParts.UsbSupply(c, gnd, 0.2);
                c.Add(new Resistor(c.Sub("RVBUS"), bus, u5v, 0.05));
            }

            bool e5vJumper = string.Equals(c.Text("jp5").Trim(), "E5V", StringComparison.OrdinalIgnoreCase);
            if (e5vJumper) c.Add(new Resistor(c.Sub("JP5"), e5v, v5, 0.01));
            else c.Add(new Resistor(c.Sub("T2"), u5v, v5, 0.03));   // STS7PF30L: 21 mΩ on, with the board's traces

            // VIN (7–12 V) → LD1117S50TR: 5 V, 800 mA, 950 mA into a short, 1.1 V dropout, up to 15 V, 5 mA quiescent, SOT-223
            int u3 = c.Internal("u3");
            c.Add(new Capacitor(c.Sub("C16"), vin, gnd, 10e-6));
            c.Add(new LinearRegulator(c.Sub("U3"), vin, gnd, u3, 5.0)
            {
                Dropout = 1.1, RatedCurrent = 0.8, CurrentLimit = 0.95, MaxInputVoltage = 15, ThermalResistance = 110, QuiescentCurrent = 5e-3, ChipPackage = "SOT223", PassesBack = true
            });
            c.Add(new Capacitor(c.Sub("C17"), u3, gnd, 10e-6));
            c.Add(new Diode(c.Sub("D4"), u3, e5v)   // STPS2L30A: 30 V, 2 A Schottky
            {
                SaturationCurrent = 2e-5, Ideality = 1.05, SeriesResistance = 0.04, BreakdownVoltage = 30, BreakdownCurrent = 1e-3, BandGap = 0.69,
                MaxCurrent = 2.0, ThermalResistance = 75
            });

            // 5V → LD39050PU33R: 3.3 V, 500 mA, 800 mA into a short, 160 °C, 0.2 V dropout at 500 mA, up to 5.5 V, 20 µA quiescent, DFN6 3 × 3
            c.Add(new LinearRegulator(c.Sub("U4"), v5, gnd, v3, 3.3)
            {
                Dropout = 0.2, RatedCurrent = 0.5, CurrentLimit = 0.8, ShutdownTempC = 160, MaxInputVoltage = 5.5, ThermalResistance = 55, QuiescentCurrent = 20e-6, ChipPackage = "DFN3X3", PassesBack = true
            });
            c.Add(new Capacitor(c.Sub("C18"), v3, gnd, 1e-6));
            c.Add(new Capacitor(c.Sub("C19"), v3, gnd, 100e-9));

            // LD3: red, 5V through R32 (1 kΩ)
            int l3 = c.Internal("ld3");
            c.Add(new Resistor(c.Sub("R32"), v5, l3, 1e3));
            c.Add(new Led(c.Sub("LD3"), l3, gnd, 1.9, 0.02));

            c.Add(new Resistor(c.Sub("RNRST"), v3, nrst, 40e3));   // NRST: the chip's own pull-up, B2 and 100 nF on the board
            c.Add(new Esp32ChipLoad(c.Sub("CHIP"), v3, gnd, nrst, c.Num("idle", 0.013)) { Chip = "STM32F401", MaxSupply = 4.0 });
            c.Add(new Resistor(c.Sub("RBOOT0"), c.Pin("BOOT0"), gnd, 10e3));   // BOOT0 held low: the flash boots
            c.Add(new Resistor(c.Sub("RVBAT"), c.Pin("VBAT"), gnd, 10e6));

            foreach (string name in Cn7.Concat(Cn10).Where(n => NucleoF401RE.IndexOf(n) >= 0 && !NucleoUnwired.Contains(n) && n != "PB11"))
            {
                bool backup = name == "PC13";   // the backup domain's pin: 3 mA sink
                c.Add(new DigitalPin(c.Sub(name), c.Pin(name), v3, gnd)
                {
                    DriveResistance = backup ? 150.0 : 50.0,
                    PullupResistance = 40e3,
                    AbsoluteMaxCurrent = backup ? 0.01 : 0.025,
                    Protection = name == "PB5" ? PinProtection.Stm32 : PinProtection.Stm32FiveVolt   // its errata sheet keeps PB5 to VDD
                });
            }

            // LD2: green, from D13 (PA5) through R31 (510 Ω) and SB21; lit while the pin is high
            int l2 = c.Internal("ld2");
            c.Add(new Resistor(c.Sub("R31"), c.Pin("PA5"), l2, 510));
            c.Add(new Led(c.Sub("LD2"), l2, gnd, 2.0, 0.02));

            // B1 (released): PC13 through R29 (100 Ω) to the button's node, held up by R30 (4.7 kΩ), C15 100 nF
            int b1 = c.Internal("b1");
            c.Add(new Resistor(c.Sub("R30"), v3, b1, 4.7e3));
            c.Add(new Resistor(c.Sub("R29"), b1, c.Pin("PC13"), 100));
            c.Add(new Capacitor(c.Sub("C15"), b1, gnd, 100e-9));

            // the ST-LINK's virtual COM port on USART2 (SB13/SB14): its TX holds PA3 high while it is powered from the USB
            if (usb && c.Flag("vcp")) c.Add(new Resistor(c.Sub("STLKTX"), v3, c.Pin("PA3"), 50));
        }
    }
}
