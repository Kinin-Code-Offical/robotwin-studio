using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Sandbox.Radio;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [bas-isik] What colour each lamp of a part's model shines in as the world runs, asked by the app's scene and by a picture made
    /// without a window alike: a gamepad's light bar by its link, an addressable strip's LEDs by what they latched, a sensor
    /// module's own LEDs by their current.
    /// </summary>
    public static class PartLamps
    {
        /// <summary>
        /// Writes the colours of <paramref name="lamps"/> into <paramref name="colours"/> (as long, black for dark; sRGB); false when
        /// all are dark. <paramref name="devices"/>: the part's own in the circuit; <paramref name="radio"/>: it on the air.
        /// </summary>
        public static bool Read(string? partId, IReadOnlyList<PartLamp> lamps, IEnumerable<AnalogDevice>? devices, RadioNode? radio, double time, (byte R, byte G, byte B)[] colours)
        {
            Array.Clear(colours, 0, colours.Length);
            if (lamps.Count == 0) return false;
            switch (partId)
            {
                case WirelessParts.GamepadId:
                    colours[0] = LightBar(radio as GamepadNode, time);
                    break;
                case LedStripWiring.PartId:
                    foreach (var d in devices ?? Array.Empty<AnalogDevice>())
                    {
                        if (d is not Ws2812Load strip) continue;
                        if (strip.Powered)
                            for (int i = 0; i < colours.Length && i < strip.Strip.Count; i++) colours[i] = Seen(strip.Strip.Colors[i]);
                        break;
                    }

                    break;
                default:
                    foreach (var d in devices ?? Array.Empty<AnalogDevice>())
                    {
                        if (d is not Led led || led.IsFailed) continue;
                        for (int i = 0; i < lamps.Count; i++)
                            if (Of(lamps[i].Name) is { } own && d.Id.EndsWith(own.Device, StringComparison.OrdinalIgnoreCase)) colours[i] = Shone(own.Colour, led.Brightness);
                    }

                    break;
            }

            foreach (var c in colours)
                if ((c.R | c.G | c.B) != 0) return true;
            return false;
        }

        /// <summary>The LED of a sensor module's circuit a lamp is, and its colour.</summary>
        private static (string Device, (byte R, byte G, byte B) Colour)? Of(string lamp) => lamp switch
        {
            "signal" => ("LEDSIG", ((byte)0xFF, (byte)0x40, (byte)0x30)),
            "power" => ("LEDPWR", ((byte)0x40, (byte)0xE8, (byte)0x60)),
            _ => null
        };

        private static (byte R, byte G, byte B) Shone((byte R, byte G, byte B) colour, double brightness)
        {
            double b = Math.Sqrt(Math.Max(0, Math.Min(1, brightness)));   // (as the eye takes it)
            return ((byte)(colour.R * b), (byte)(colour.G * b), (byte)(colour.B * b));
        }

        /// <summary>[neopixel] A latched PWM duty as the eye sees it, so dim colours stay visible.</summary>
        private static (byte R, byte G, byte B) Seen((byte R, byte G, byte B) c)
        {
            static byte One(byte v) => (byte)Math.Round(255 * Math.Sqrt(v / 255.0));
            return (One(c.R), One(c.G), One(c.B));
        }

        /// <summary>
        /// [radio] A controller's light bar: dark while it is off, a fast double blink while it pairs, a slow blue one while it looks for
        /// its host, then blue, or the colour the host set.
        /// </summary>
        public static (byte R, byte G, byte B) LightBar(GamepadNode? pad, double time)
        {
            if (pad == null || !pad.PoweredOn) return (0, 0, 0);
            if (pad.PairingMode) return (int)(time * 8) % 2 == 0 ? ((byte)0xC0, (byte)0xD8, (byte)0xFF) : ((byte)0x10, (byte)0x20, (byte)0x60);
            if (pad.Connected) return pad.Feedback.ColorSet ? (pad.Feedback.Red, pad.Feedback.Green, pad.Feedback.Blue) : ((byte)0x20, (byte)0x50, (byte)0xFF);
            return (int)(time * 2) % 2 == 0 ? ((byte)0x10, (byte)0x30, (byte)0x90) : ((byte)0x04, (byte)0x08, (byte)0x20);
        }
    }
}
