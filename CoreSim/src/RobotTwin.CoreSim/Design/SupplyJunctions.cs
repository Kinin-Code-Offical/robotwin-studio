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
                    Guarded = Guarded.Contains(def.Id + "." + supply) || Guarded.Contains(presetId + "." + supply)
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

        private static bool IsSilicon(AnalogDevice d) =>
            d is LinearRegulator or SwitchingRegulator or OpAmp or LogicGate or Servo or StepperDriver or AveragedPwmDriver;
    }
}
