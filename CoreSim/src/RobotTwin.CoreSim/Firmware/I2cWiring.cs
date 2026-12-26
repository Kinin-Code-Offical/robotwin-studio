using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>[i2c-adres] Which modules answer on a board's I²C lines and at which address: for the runs and for fault finding.</summary>
    internal static class I2cWiring
    {
        /// <summary>
        /// The pins a board's Wire is on: an Uno's A4/A5, an ESP32's IO21/IO22, a Pico's GP4/GP5 (Arduino-Pico's Wire), an STM32's PIN_WIRE_SDA/SCL
        /// (a Blue Pill's PB7/PB6, a Nucleo's PB9/PB8: D14/D15).
        /// </summary>
        /// <param name="hasPin">Whether the board has a pin of the name.</param>
        public static (string[] Sda, string[] Scl) BoardPins(Func<string, bool> hasPin)
        {
            var stm = Stm32Parts.BoardByPins(hasPin);
            return (new[] { "SDA", "A4", "IO21", "GP4", stm?.Sda ?? "PB7" }, new[] { "SCL", "A5", "IO22", "GP5", stm?.Scl ?? "PB6" });
        }

        /// <summary>The address a module is set to; 0: it is not a module with one.</summary>
        public static byte Address(string partId, IReadOnlyDictionary<string, string> parameters)
        {
            byte own = partId switch
            {
                "oled-ssd1306" => 0x3C,
                "lcd-i2c" => 0x27,
                "mpu6050" => 0x68,
                "bmp280" => 0x76,
                AvionicsParts.Ms5611Id => 0x77,
                AvionicsParts.Ms5837Id => 0x76,
                AvionicsParts.Adxl375Id => 0x53,
                SensingParts.CompassId => 0x1E,
                _ => 0
            };
            if (own == 0 || partId == AvionicsParts.Ms5837Id) return own;   // (the MS5837 has only the one)
            return parameters.TryGetValue("address", out var text) && Parse(text) is > 0 and var set ? set : own;
        }

        /// <summary>Whether a module only shows what is written to it: two of them at one address show the same.</summary>
        public static bool OnlyShows(string partId) => partId is "oled-ssd1306" or "lcd-i2c";

        internal static byte Parse(string? text)
        {
            string t = (text ?? string.Empty).Trim();
            return t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? byte.TryParse(t.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte hex) ? hex : (byte)0
                : byte.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte v) ? v : (byte)0;
        }
    }
}
