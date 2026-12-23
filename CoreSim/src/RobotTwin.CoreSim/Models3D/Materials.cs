using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// Shared materials for component models: matte and glossy plastics, metals, translucent epoxy and glass, and printed
    /// surfaces. Identical requests return the same instance, so meshes group by material.
    /// </summary>
    public static class Mat
    {
        private static readonly Dictionary<string, Material> Cache = new Dictionary<string, Material>();
        private static readonly object Gate = new object();

        public static Color C(uint rgb, byte a = 255) => Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        private static Material Get(string key, Func<Material> make)
        {
            lock (Gate)
            {
                if (!Cache.TryGetValue(key, out var m)) Cache[key] = m = make();
                return m;
            }
        }

        /// <summary>Plastic: its colour with a soft highlight.</summary>
        public static Material Plastic(Color c, double spec = 0.12, double power = 18) =>
            Get(FormattableString.Invariant($"P{c}{spec:0.00}{power:0}"), () => new Material { Colour = c, Shine = spec, Tightness = power });

        public static Material Plastic(uint rgb, double spec = 0.12, double power = 18) => Plastic(C(rgb), spec, power);

        /// <summary>Glossy moulded epoxy / lacquer.</summary>
        public static Material Gloss(uint rgb, double spec = 0.45) => Plastic(C(rgb), spec, 45);

        /// <summary>Metal: a strong tight highlight in its own colour.</summary>
        public static Material Metal(uint rgb, double spec = 0.9, double power = 55) =>
            Get(FormattableString.Invariant($"M{rgb:X6}{spec:0.00}{power:0}"), () => new Material { Colour = C(rgb), Shine = spec, Tightness = power, Metal = true });

        /// <summary>Translucent material (epoxy lens, glass, clear plastic).</summary>
        public static Material Clear(Color c, double spec = 0.8, double power = 60) =>
            Get(FormattableString.Invariant($"T{c}{spec:0.00}{power:0}"), () => new Material { Colour = c, Shine = spec, Tightness = power, Clear = true });

        public static Material Clear(uint rgb, byte alpha, double spec = 0.8) => Clear(C(rgb, alpha), spec);

        /// <summary>Self-lit colour (indicator LEDs that are on, backlights, glowing filaments).</summary>
        public static Material Lit(uint rgb) => Get($"L{rgb:X6}", () => new Material { Colour = C(rgb), Glow = C(rgb) });

        /// <summary>[bas-isik] A lens or a display that glows in one colour over its own.</summary>
        public static Material Glowing(uint rgb, uint glow, double spec = 0.4) =>
            Get(FormattableString.Invariant($"G{rgb:X6}{glow:X6}{spec:0.00}"), () => new Material { Colour = C(rgb), Glow = C(glow), Shine = spec, Tightness = 40 });

        /// <summary>A printed surface (labels, markings, silkscreen).</summary>
        public static Material Image(string key, Func<ModelPicture> image, double spec = 0.0, bool transparent = false) =>
            Get("I" + key + spec.ToString("0.00", CultureInfo.InvariantCulture), () => new Material { Picture = image(), Shine = spec, Clear = transparent });

        // ------------------------------------------------------------------ palette

        public static Material Gold => Metal(0xE2B54A, 0.9, 60);
        public static Material Tin => Metal(0xD6D8DC, 0.85, 50);
        public static Material Nickel => Metal(0xBFC3CA, 0.9, 55);
        public static Material Steel => Metal(0xA6ABB3, 0.8, 45);
        public static Material Chrome => Metal(0xE4E7EC, 1.0, 80);
        public static Material Aluminium => Metal(0xC8CCD2, 0.7, 30);
        public static Material Brass => Metal(0xCDA650, 0.85, 50);
        public static Material Copper => Metal(0xC97A45, 0.85, 50);
        public static Material Solder => Metal(0xCDD0D4, 1.0, 90);
        public static Material BlackPlastic => Plastic(0x1E1E21, 0.10, 16);
        public static Material Epoxy => Plastic(0x1A1A1D, 0.30, 35);
        public static Material Rubber => Plastic(0x1B1B1C, 0.03, 8);
        public static Material WhitePlastic => Plastic(0xEDEDE8, 0.15, 20);
    }

    /// <summary>The pictures of markings, labels and printed surfaces, one of each.</summary>
    public static class Tex
    {
        private static readonly Dictionary<string, ModelPicture> Cache = new Dictionary<string, ModelPicture>();
        private static readonly object Gate = new object();

        public static ModelPicture Get(string key, Func<ModelPicture> make)
        {
            lock (Gate)
            {
                if (!Cache.TryGetValue(key, out var b)) Cache[key] = b = make();
                return b;
            }
        }

        public static ModelPicture Render(int w, int h, Action<DrawingContext> draw)
        {
            var dc = new DrawingContext();
            draw(dc);
            return new ModelPicture(Math.Max(1, w), Math.Max(1, h), dc.Marks);
        }

        public static FormattedText Text(string text, double size, Color color, bool bold = false, string font = "Segoe UI") =>
            new FormattedText(text, size, new SolidColorBrush(color), bold, font);

        /// <summary>
        /// A label of the given aspect ratio (width / height); lines split on '\n', centred, scaled to fit. The background may
        /// be transparent.
        /// </summary>
        public static ModelPicture Label(string text, double aspect, Color fg, Color bg, bool bold = false, string font = "Segoe UI", int height = 128)
        {
            string key = FormattableString.Invariant($"lbl|{text}|{aspect:0.###}|{fg}|{bg}|{bold}|{font}|{height}");
            return Get(key, () =>
            {
                int h = height, w = Math.Max(4, (int)Math.Round(h * aspect));
                var lines = text.Split('\n');
                return Render(w, h, dc =>
                {
                    dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, 0, w, h));
                    double lineH = h / (double)lines.Length;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Length == 0) continue;
                        var ft = Text(lines[i], lineH * 0.78, fg, bold, font);
                        double scale = Math.Min(1.0, (w * 0.94) / Math.Max(1, ft.WidthIncludingTrailingWhitespace));
                        dc.PushTransform(new TranslateTransform(w / 2.0, lineH * i + lineH / 2));
                        dc.PushTransform(new ScaleTransform(scale, scale));
                        dc.DrawText(ft, new Point(-ft.WidthIncludingTrailingWhitespace / 2, -ft.Height / 2));
                        dc.Pop();
                        dc.Pop();
                    }
                });
            });
        }

        /// <summary>Material showing a text label (laser-etched marking, silkscreen, sticker).</summary>
        public static Material LabelMat(string text, double aspect, Color fg, Color bg, bool bold = false, string font = "Segoe UI", int height = 128)
        {
            string key = FormattableString.Invariant($"{text}|{aspect:0.###}|{fg}|{bg}|{bold}|{font}|{height}");
            return Mat.Image(key, () => Label(text, aspect, fg, bg, bold, font, height), 0, bg.A < 255);
        }
    }
}
