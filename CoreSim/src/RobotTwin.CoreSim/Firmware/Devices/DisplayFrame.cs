namespace RobotTwin.CoreSim.Firmware.Devices
{
    /// <summary>
    /// What a display module shows at one moment, dot by dot: a graphic panel's pixels, or a character display's cells of 5×8 dots side
    /// by side without the gaps between them. A copy: the module goes on without it.
    /// </summary>
    public sealed record DisplayFrame(int Version, DisplayKind Kind, int Width, int Height, byte[] Dots, double Light)
    {
        /// <summary>Whether the dot at (x, y) is on, (0, 0) at the top left.</summary>
        public bool this[int x, int y] => Dots[y * Width + x] != 0;

        /// <summary>What <paramref name="device"/> shows, unless that is still picture <paramref name="seen"/>; null for what is no display.</summary>
        public static DisplayFrame? Of(object? device, int seen = -1) => device switch
        {
            Ssd1306 oled when oled.Version != seen => Of(oled),
            Pcf8574Lcd lcd when lcd.Version != seen => Of(lcd),
            _ => null
        };

        private static DisplayFrame Of(Ssd1306 oled)
        {
            var dots = new byte[oled.Width * oled.Height];
            if (oled.PanelPowered)
                for (int y = 0; y < oled.Height; y++)
                    for (int x = 0; x < oled.Width; x++)
                        if (oled.GetPixel(x, y)) dots[y * oled.Width + x] = 1;
            return new DisplayFrame(oled.Version, DisplayKind.Graphic, oled.Width, oled.Height, dots, oled.PanelPowered ? oled.Contrast / 255.0 : 0);
        }

        private static DisplayFrame Of(Pcf8574Lcd lcd)
        {
            int width = lcd.Columns * CellWidth, height = lcd.Rows * CellHeight;
            var dots = new byte[width * height];
            if (lcd.DisplayOn)   // (the cursor too: the controller drives none of the glass with its display off)
            {
                int cursorRow = -1, cursorColumn = -1;
                if (lcd.CursorOn) lcd.TryGetCursorCell(out cursorRow, out cursorColumn);
                for (int r = 0; r < lcd.Rows; r++)
                {
                    for (int c = 0; c < lcd.Columns; c++)
                    {
                        byte[] glyph = lcd.Glyph(lcd.CodeAt(r, c));
                        for (int y = 0; y < CellHeight; y++)
                        {
                            int line = r == cursorRow && c == cursorColumn && y == CellHeight - 1 ? 0x1F : y < glyph.Length ? glyph[y] : 0;
                            for (int x = 0; x < CellWidth; x++)
                                if ((line & (0x10 >> x)) != 0) dots[(r * CellHeight + y) * width + c * CellWidth + x] = 1;
                        }
                    }
                }
            }

            return new DisplayFrame(lcd.Version, DisplayKind.Character, width, height, dots, lcd.Backlight ? 1 : 0);
        }

        /// <summary>A character cell's dots.</summary>
        public const int CellWidth = 5, CellHeight = 8;
    }

    public enum DisplayKind
    {
        /// <summary>A panel of pixels that shine themselves (SSD1306); its light is the contrast set, 0–1.</summary>
        Graphic,

        /// <summary>Characters of dark or clear dots before a backlight (HD44780); its light is 1 with the backlight on.</summary>
        Character
    }
}
