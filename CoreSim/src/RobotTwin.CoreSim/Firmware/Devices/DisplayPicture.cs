using System;

namespace RobotTwin.CoreSim.Firmware.Devices
{
    /// <summary>A display's picture as the eye sees its glass, the dots apart from one another: the app's and that of a picture without a window.</summary>
    public static class DisplayPicture
    {
        /// <summary>Pixels a dot takes, the last of them its gap to the next.</summary>
        private const int Dot = 3;

        public static (int Width, int Height) SizeOf(DisplayFrame frame) => frame.Kind == DisplayKind.Graphic ? (frame.Width * Dot, frame.Height * Dot)
            : ((frame.Width / DisplayFrame.CellWidth * (DisplayFrame.CellWidth + 1) + 1) * Dot, (frame.Height / DisplayFrame.CellHeight * (DisplayFrame.CellHeight + 1) + 1) * Dot);

        /// <summary>The pixels (0xAARRGGBB, all opaque) row by row from the top; <paramref name="style"/>: a panel's colour ("white", "blue", "yellow-blue") or a backlight's ("blue", "green").</summary>
        public static int[] Draw(DisplayFrame frame, string style)
        {
            var (w, h) = SizeOf(frame);
            var pixels = new int[w * h];
            if (frame.Kind == DisplayKind.Graphic) DrawPanel(frame, style, pixels, w);
            else DrawCells(frame, style == "green", pixels, w);
            return pixels;
        }

        /// <summary>Pixels that shine themselves, each with a dim edge.</summary>
        private static void DrawPanel(DisplayFrame frame, string color, int[] pixels, int w)
        {
            double contrast = 0.55 + 0.45 * frame.Light;
            int off = Opaque(0x050506);
            for (int y = 0; y < frame.Height; y++)
            {
                uint colour = Scale(color switch
                {
                    "blue" => 0x5AB8FF,
                    "yellow-blue" => y < 16 ? 0xFFD23Cu : 0x5AB8FFu,
                    _ => 0xEEF4FF
                }, contrast);
                int lit = Opaque(colour), edge = Opaque(Scale(colour, 0.45));
                for (int x = 0; x < frame.Width; x++)
                {
                    bool on = frame[x, y];
                    for (int dy = 0; dy < Dot; dy++)
                        for (int dx = 0; dx < Dot; dx++)
                            pixels[(y * Dot + dy) * w + x * Dot + dx] = !on ? off : dx == Dot - 1 || dy == Dot - 1 ? edge : lit;
                }
            }
        }

        /// <summary>Character cells a dot apart on the backlight's ground.</summary>
        private static void DrawCells(DisplayFrame frame, bool green, int[] pixels, int w)
        {
            bool light = frame.Light > 0;
            int ground = Opaque(green ? (light ? 0x9CC43Au : 0x4A5A22u) : (light ? 0x2F63E0u : 0x12204Au));
            int clear = Opaque(green ? (light ? 0x92B935u : 0x45531Fu) : (light ? 0x3A6EEAu : 0x172756u));
            int dark = Opaque(green ? 0x1C2710u : (light ? 0xEAF2FFu : 0x6A7BA8u));
            Array.Fill(pixels, ground);
            for (int y = 0; y < frame.Height; y++)
            {
                for (int x = 0; x < frame.Width; x++)
                {
                    int px = (1 + x + x / DisplayFrame.CellWidth) * Dot, py = (1 + y + y / DisplayFrame.CellHeight) * Dot, colour = frame[x, y] ? dark : clear;
                    for (int dy = 0; dy < Dot - 1; dy++)
                        for (int dx = 0; dx < Dot - 1; dx++) pixels[(py + dy) * w + px + dx] = colour;
                }
            }
        }

        private static int Opaque(uint rgb) => unchecked((int)(0xFF000000 | rgb));

        private static uint Scale(uint rgb, double k)
        {
            uint r = (uint)Math.Min(255, ((rgb >> 16) & 0xFF) * k);
            uint g = (uint)Math.Min(255, ((rgb >> 8) & 0xFF) * k);
            uint b = (uint)Math.Min(255, (rgb & 0xFF) * k);
            return (r << 16) | (g << 8) | b;
        }
    }
}
