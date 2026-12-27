using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [parca-kutle] What the library's modules and small parts weigh, from their makers' sheets and distributors' unit
    /// weights: a rover carries a 170 g lidar, a thermistor's bead warms in seconds. Each of these weighed 10 g, in the app
    /// and headless alike. A part standing for no one thing (a fixed source) is not here.
    /// </summary>
    internal static class PartWeights
    {
        private static readonly Dictionary<string, double> Grams = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            // sensors
            ["lidar|"] = 170, ["lidar|lidar-ld06"] = 42, ["lidar|lidar-16ch"] = 830,
            ["camera|"] = 4, ["camera|cam-ov7670"] = 12, ["camera|cam-pi-v2"] = 3, ["camera|cam-usb720"] = 80,
            ["gps|"] = 16,                                                          // with its ceramic patch antenna
            ["mpu6050|"] = 2.1, ["hmc5883l|"] = 1.5, ["bmp280|"] = 1.3, ["ms5611|"] = 1.3, ["ms5837|"] = 14, ["adxl375|"] = 1.3,
            ["line-tcrt5000|"] = 4, ["line-5ch|"] = 10, ["qtr-8a|"] = 3.1, ["qtr-8rc|"] = 3.1,
            ["sensor-module|"] = 3, ["sensor-module|ir-obstacle"] = 4, ["sensor-module|tcrt5000"] = 4, ["sensor-module|sound-sensor"] = 4,
            ["sensor-module|pir-hcsr501"] = 6, ["sensor-module|joystick-axis"] = 12, ["sensor-module|soil-moisture"] = 6,
            ["ntc|"] = 0.3, ["ldr|"] = 0.3,
            // displays and lights
            ["lcd-i2c|"] = 37, ["lcd-i2c|lcd2004-i2c"] = 77, ["oled-ssd1306|"] = 4, ["oled-ssd1306|oled-128x32"] = 3,
            ["led-rgb|"] = 0.4, ["led-strip|"] = 3, ["ws2812-strip|"] = 5, ["lamp|"] = 1.5,
            ["led-power|"] = 1.6, ["led-power|led-3w-white"] = 11, ["led-power|led-3w-red"] = 11, ["led-power|led-3w-blue"] = 11,   // the star; on its heat sink
            // power and drivers
            ["buck-module|"] = 11, ["buck-module|mp1584-module"] = 2, ["buck-module|xl4015-module"] = 21,
            ["boost-module|"] = 4, ["boost-module|xl6009-module"] = 13,
            ["motor-driver|"] = 2, ["motor-driver|l298n-ch"] = 28, ["drv8833|"] = 2, ["l298n|"] = 28, ["tb6612fng|"] = 2.5,
            ["multimeter|"] = 340, ["ground|"] = 6, ["power-rail|"] = 6,            // a handheld meter with its batteries; a binding post on its foot
            ["a4988|"] = 3.5, ["drv8825-stepper|"] = 3.5, ["tmc2209|"] = 3.5,       // on their headers, the heat sink stuck on
            ["relay|"] = 10,
            // radio and buses
            ["hc-05|"] = 3.5, ["can-transceiver|"] = 2, ["mcp2515-module|"] = 6,
            // protection and bench
            ["mcb|"] = 125, ["rcd|"] = 200, ["fuse-box|"] = 118, ["bench-psu|"] = 3000, ["acdc-psu|"] = 3000,
            ["e-match|"] = 1, ["bare-wire|"] = 30,                                  // (the wire on its ceramic posts)
            // small parts
            ["button|"] = 0.3, ["switch|"] = 5,                                     // (a miniature toggle)
            ["buzzer|"] = 2, ["potentiometer|"] = 1.5, ["potentiometer|trimpot-10k"] = 0.8,
            ["terminal-2|"] = 1.5, ["terminal-3|"] = 2.2,
            ["header-2|"] = 0.4, ["header-3|"] = 0.6, ["header-4|"] = 0.8, ["header-5|"] = 1.0, ["header-6|"] = 1.2, ["header-8|"] = 1.6,
            ["fuse|polyfuse-500mA"] = 0.3,
            ["nmos|ao3400"] = 0.008, ["pmos|ao3401"] = 0.008, ["schottky|bat54"] = 0.008,   // SOT-23
            ["regulator|ams1117-3v3"] = 0.12, ["regulator|ams1117-5v0"] = 0.12,     // SOT-223
        };

        /// <summary>The weight of a part (kg): its preset's, else its part's as it comes; null for one that is not here.</summary>
        public static double? Of(WorldObject o)
        {
            string part = (o.PartId ?? string.Empty) + "|";
            if (o.PresetId != null && Grams.TryGetValue(part + o.PresetId, out double g)) return g / 1000;
            return Grams.TryGetValue(part, out g) ? g / 1000 : (double?)null;
        }

        /// <summary>[modul-isi] Parts that are a small circuit board on its header; an RGB LED and what a panel holds only have their wires drawn so.</summary>
        public static bool OnItsBoard(Design.PartDefinition def) =>
            (def.Footprint.StartsWith("HDR-", StringComparison.OrdinalIgnoreCase) || def.Footprint.StartsWith("MODULE-", StringComparison.OrdinalIgnoreCase)) &&
            !(def.Id is "led-rgb" or "fuse-box" or "rcd");

        /// <summary>The table's keys (part|preset), for its test.</summary>
        public static IEnumerable<string> Keys => Grams.Keys;
    }
}
