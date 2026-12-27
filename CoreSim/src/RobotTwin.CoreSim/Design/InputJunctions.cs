using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [giris-siniri] What the pins of modules and logic chips may be given, as their chips' data sheets say (the absolute maxima). A part is here where
    /// the pin goes to the chip itself and its sheet was read; a module whose board shifts the levels, or that no schematic was found of, is not judged.
    /// </summary>
    internal static class InputJunctions
    {
        private sealed class Row
        {
            public Row(string pins, string supply, string ground, PinProtection of) => (Pins, Supply, Ground, Of) = (pins.Split(' '), supply, ground, of);

            public string[] Pins { get; }
            public string Supply { get; }
            public string Ground { get; }
            public PinProtection Of { get; }
        }

        /// <summary>A module's own 3.3 V, which no pin of it has.</summary>
        private const string OwnRail = "#V33";

        private static readonly PinProtection
            Hc = PinProtection.Clamped(0.5, 20e-3),              // SN74HC: 20 mA for an input under the ground or above VCC
            Pcf8574 = PinProtection.Clamped(0.5, 20e-3),         // VDD + 0.5 V, 20 mA
            Mcp3008 = PinProtection.Clamped(0.6),                // VDD + 0.6 V
            Mcp2515 = PinProtection.Clamped(1.0),                // VDD + 1.0 V
            Sn65Hvd230 = PinProtection.Clamped(0.5),             // D and R: VCC + 0.5 V
            Ws2812B = PinProtection.Clamped(0.5),                // VDD + 0.5 V
            Mpu6050 = PinProtection.Clamped(0.5),                // VDD + 0.5 V
            Bmp280 = PinProtection.Clamped(0.3),                 // VDDIO + 0.3 V
            Tl072 = PinProtection.Clamped(0.5, 10e-3),           // clamped to both rails, 10 mA
            Mcp6002 = PinProtection.Clamped(1.0, 2e-3),          // VDD + 1.0 V, 2 mA
            Lm358 = PinProtection.UpTo(32),                      // whatever its supply
            Drivers = PinProtection.UpTo(7),                     // L298, DRV8833, DRV8825
            Tb6612 = PinProtection.UpTo(6),
            A4988 = PinProtection.UpTo(5.5);

        private static readonly Dictionary<string, Row[]> ByPart = new Dictionary<string, Row[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["gate1"] = One("A", "VCC", "GND", Hc),
            ["gate2"] = One("A B", "VCC", "GND", Hc),
            ["lm358"] = One("IN+ IN-", "V+", "V-", Lm358),
            ["lm324"] = One("IN+ IN-", "V+", "V-", Lm358),
            ["tl072"] = One("IN+ IN-", "V+", "V-", Tl072),
            ["mcp6002"] = One("IN+ IN-", "V+", "V-", Mcp6002),
            ["mcp3008"] = One("CH0 CH1 CH2 CH3 CH4 CH5 CH6 CH7 VREF CLK DIN DOUT CS", "VDD", "DGND", Mcp3008),
            ["mcp2515-module"] = One("CS SO SI SCK INT", "VCC", "GND", Mcp2515),
            ["can-transceiver"] = One("CTX CRX", "3V3", "GND", Sn65Hvd230),
            ["ws2812-strip"] = One("DIN", "VDD", "GND", Ws2812B),
            ["mpu6050"] = One("SDA SCL AD0 INT", OwnRail, "GND", Mpu6050),
            ["bmp280"] = One("SDA SCL CSB SDO", "VCC", "GND", Bmp280),
            ["lcd-i2c"] = One("SDA SCL", "VCC", "GND", Pcf8574),
            ["l298n"] = One("ENA IN1 IN2 IN3 IN4 ENB", "5V", "GND", Drivers),
            ["tb6612fng"] = One("PWMA AIN2 AIN1 STBY BIN1 BIN2 PWMB", "VCC", "GND", Tb6612),
            ["drv8833"] = One("AIN1 AIN2 BIN1 BIN2", "VM", "GND", Drivers),
            ["a4988"] = One("EN MS1 MS2 MS3 RST SLP STEP DIR", "VDD", "GND", A4988),
            ["drv8825-stepper"] = One("EN M0 M1 M2 RST SLP STEP DIR", "VMOT", "GND", Drivers)
        };

        private static Row[] One(string pins, string supply, string ground, PinProtection of) => new[] { new Row(pins, supply, ground, of) };

        /// <summary>Every pin that is judged: by part or preset, with the pin its supply comes in at (none for a rail of the module's own).</summary>
        internal static IEnumerable<(string Part, string Pin, string? Supply, string Ground, PinProtection Of)> Judged =>
            ByPart.SelectMany(p => p.Value.SelectMany(r => r.Pins.Select(pin => (p.Key, pin, r.Supply == OwnRail ? null : r.Supply, r.Ground, r.Of))));

        /// <summary>Lays them on the part's pins that something is wired to; a pin that is modelled as a digital one takes it on.</summary>
        internal static void Lay(PartBuildContext c, PartDefinition def, string? presetId)
        {
            if (!ByPart.TryGetValue(presetId ?? string.Empty, out var rows) && !ByPart.TryGetValue(def.Id, out rows)) return;
            var chip = c.Devices.Where(SupplyJunctions.IsSilicon).ToArray();
            foreach (var row in rows)
            {
                int supply = row.Supply == OwnRail ? c.Internal(OwnRail.Substring(1)) : c.Pin(row.Supply), ground = c.Pin(row.Ground);
                foreach (string pin in row.Pins)
                {
                    if (def.FindPin(pin) == null || !c.Wired(pin) || c.Pin(pin) == ground || c.Pin(pin) == supply) continue;
                    if (c.Devices.OfType<DigitalPin>().FirstOrDefault(d => d.Pin == c.Pin(pin)) is { } modelled)
                    {
                        modelled.Protection ??= row.Of;
                        continue;
                    }

                    c.Add(new InputPad(c.Sub("PAD." + pin), pin, c.Pin(pin), supply, ground, row.Of)).Takes(chip);
                }
            }
        }
    }
}
