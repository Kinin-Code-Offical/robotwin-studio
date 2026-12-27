using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>[ters-besleme] Which supply pins of a part have a chip behind them, and so a diode from their ground.</summary>
    internal static class SupplyJunctions
    {
        private static readonly (string, string)[] Vcc = { ("VCC", "GND") }, Vm = { ("VM", "GND") };

        private static readonly Dictionary<string, (string Supply, string Ground)[]> ByPart = new Dictionary<string, (string, string)[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["opamp"] = new[] { ("V+", "V-") },
            ["gate1"] = Vcc,
            ["gate2"] = Vcc,
            ["timer555"] = Vcc,
            ["regulator"] = new[] { ("IN", "GND") },
            ["buck-module"] = new[] { ("IN+", "IN-") },
            ["boost-module"] = new[] { ("IN+", "IN-") },
            ["servo"] = new[] { ("V+", "GND") },
            ["hc-sr04"] = Vcc,
            ["sensor-module"] = Vcc,
            ["oled-ssd1306"] = Vcc,
            ["lcd-i2c"] = Vcc,
            ["mpu6050"] = Vcc,
            ["bmp280"] = Vcc,
            ["hmc5883l"] = Vcc,
            ["ms5611"] = Vcc,
            ["adxl375"] = Vcc,
            ["ms5837"] = Vcc,
            ["mcp2515-module"] = Vcc,
            ["can-transceiver"] = new[] { ("3V3", "GND") },
            ["mcp3008"] = new[] { ("VDD", "DGND") },
            ["hc-05"] = Vcc,
            ["ir-receiver"] = new[] { ("VS", "GND") },
            ["line-tcrt5000"] = Vcc,
            ["line-5ch"] = Vcc,
            ["qtr-8a"] = Vcc,
            ["qtr-8rc"] = Vcc,
            ["camera"] = Vcc,
            ["lidar"] = Vcc,
            ["gps"] = Vcc,
            ["motor-encoder"] = Vcc,
            ["ws2812-strip"] = new[] { ("VDD", "GND") },
            ["l298n"] = new[] { ("12V", "GND"), ("5V", "GND") },
            ["tb6612fng"] = new[] { ("VCC", "GND"), ("VM", "GND") },
            ["drv8833"] = Vm,
            ["a4988"] = new[] { ("VDD", "GND"), ("VMOT", "GND") },
            ["drv8825-stepper"] = new[] { ("VMOT", "GND") },
            ["tmc2209"] = new[] { ("VM", "GND"), ("VIO", "GND") },
            ["motor-driver"] = Vm,
            ["flight-controller"] = new[] { ("VBAT", "GND") }
        };

        /// <summary>The inputs that take it: Pololu's TB6612FNG and DRV8833 carriers (the motors' supply), the HC-SR501's diode.</summary>
        private static readonly HashSet<string> Guarded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tb6612fng.VM", "drv8833.VM", "tb6612-ch.VM", "pir-hcsr501.VCC" };

        /// <summary>
        /// [yonga-siniri] The absolute maximum of a chip's supply (V), by preset or by part. A module is here where its chips sit on its supply pin
        /// themselves and their sheets were read; behind a regulator that no sheet names, or with a sheet that gives none, it is not judged.
        /// </summary>
        private static readonly Dictionary<string, double> Most = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["lm358.V+"] = 32,
            ["lm324.V+"] = 32,
            ["lm741.V+"] = 44,              // ±22 V
            ["tl072.V+"] = 36,              // "larger than 36 V can permanently damage the device"; the newer die's table says 42
            ["ne5532.V+"] = 44,             // ±22 V
            ["mcp6002.V+"] = 7,
            ["gate1.VCC"] = 7,              // SN74HC
            ["gate2.VCC"] = 7,
            ["timer555.VCC"] = 18,          // NE555 and TLC555 alike
            ["mcp3008.VDD"] = 7,
            ["mcp2515-module.VCC"] = 6,     // its TJA1050; the MCP2515 itself takes 7
            ["can-transceiver.3V3"] = 6,    // SN65HVD230
            ["ir-receiver.VS"] = 6,         // TSOP382xx
            ["lm35.VCC"] = 35,
            ["tmp36.VCC"] = 7,
            ["lcd-i2c.VCC"] = 7,            // its PCF8574
            ["bmp280.VCC"] = 4.25,          // [modul-rayi] the module of six pins has no regulator
            ["ws2812-strip.VDD"] = 5.3,     // WS2812B
            ["tb6612fng.VCC"] = 6,
            ["l298n.5V"] = 7,               // the L298's VSS
            ["a4988.VDD"] = 5.5
        };

        /// <summary>Two potentiometers: nothing to burn.</summary>
        private const string NoChip = "joystick-axis";

        /// <summary>Lays them beside the devices the part has just been built of.</summary>
        internal static void Lay(PartBuildContext c, PartDefinition def, string? presetId, Func<string, int> nodeOf)
        {
            var board = c.Devices.OfType<ChipLoad>().FirstOrDefault();
            if (board != null)
            {
                Board(c, def, board, nodeOf);
                return;
            }

            if (string.Equals(presetId, NoChip, StringComparison.OrdinalIgnoreCase) || !ByPart.TryGetValue(def.Id, out var pins)) return;
            var chip = c.Devices.Where(IsSilicon).ToList();
            foreach (var (supply, ground) in pins)
            {
                var d = c.Add(new SubstrateDiode(c.Sub("SUB" + (pins.Length > 1 ? "." + supply : string.Empty)), c.Pin(supply), c.Pin(ground), supply, ground)
                {
                    Guarded = Guarded.Contains(def.Id + "." + supply) || Guarded.Contains(presetId + "." + supply),
                    MaxSupply = Most.TryGetValue(presetId + "." + supply, out double most) || Most.TryGetValue(def.Id + "." + supply, out most) ? most : 0,
                    Watched = SupplyRatings.Of(presetId, def.Id).Any(r => string.Equals(r.Pin, supply, StringComparison.OrdinalIgnoreCase))
                });
                d.Takes(chip);
            }
        }

        /// <summary>A board has its chips by themselves: its microcontroller, and the regulators before it.</summary>
        private static void Board(PartBuildContext c, PartDefinition def, ChipLoad chip, Func<string, int> nodeOf)
        {
            var on = new HashSet<int>();
            Put(chip, chip.Vdd, chip.Ground);
            foreach (var d in c.Devices.ToList())
            {
                if (d is LinearRegulator r) Put(r, r.Input, r.Ground);
                else if (d is SwitchingRegulator s) Put(s, s.Vin, s.Gnd);
            }

            void Put(AnalogDevice piece, int supply, int ground)
            {
                if (!on.Add(supply)) return;   // the 5 V line of an Arduino feeds the chip and the 3.3 V regulator
                string pin = def.Pins.FirstOrDefault(p => nodeOf(p.Name) == supply)?.Name ?? string.Empty;
                if (pin.Length == 0) return;    // reached through the board only
                string low = def.Pins.FirstOrDefault(p => nodeOf(p.Name) == ground)?.Name ?? "GND";
                c.Add(new SubstrateDiode(piece.Id + ".SUB", supply, ground, pin, low)).Takes(new[] { piece });
            }
        }

        internal static bool IsSilicon(AnalogDevice d) =>
            d is LinearRegulator or SwitchingRegulator or OpAmp or LogicGate or Timer555 or Servo or StepperDriver or AveragedPwmDriver;
    }
}
