using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [pdf-harf] Text for the PDFs this library writes with a PDF's own fonts (Helvetica and Symbol, none embedded): WinAnsi with the
    /// Turkish letters, the minus and ≤ ≥ ≠ in the places of signs no text here has (the fonts carry their glyphs, a page
    /// names them by an encoding's differences), Greek letters and arrows from Symbol. A reader draws them, finds them and
    /// copies them as they are. Widths are the fonts' own (Adobe's metrics), so text is centred, wrapped and set in columns by measure.
    /// </summary>
    internal static class PdfText
    {
        /// <summary>The encoding object the text fonts share.</summary>
        public const string Encoding =
            "<< /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [129 /gbreve 131 /Gbreve 134 /dotlessi /Idotaccent /scedilla 138 /Scedilla /minus /lessequal /greaterequal /notequal] >>";

        /// <summary>The Symbol font object, with its own encoding.</summary>
        public const string Symbols = "<< /Type /Font /Subtype /Type1 /BaseFont /Symbol >>";

        /// <summary>A text font object of <paramref name="name"/> (Helvetica, Helvetica-Bold) with the encoding object's number.</summary>
        public static string Font(string name, int encoding) => "<< /Type /Font /Subtype /Type1 /BaseFont /" + name + " /Encoding " + encoding.ToString(CultureInfo.InvariantCulture) + " 0 R >>";

        // where the text fonts have what WinAnsi does not, and WinAnsi's own signs above 127
        private static readonly Dictionary<char, int> Codes = new Dictionary<char, int>
        {
            ['ğ'] = 129, ['Ğ'] = 131, ['ı'] = 134, ['İ'] = 135, ['ş'] = 136, ['Ş'] = 138, ['−'] = 139, ['≤'] = 140, ['≥'] = 141, ['≠'] = 142,
            ['€'] = 128, ['„'] = 132, ['…'] = 133, ['‰'] = 137, ['‘'] = 145, ['’'] = 146, ['“'] = 147, ['”'] = 148, ['•'] = 149, ['–'] = 150, ['—'] = 151, ['™'] = 153,
            ['μ'] = 181, ['⌀'] = 216, ['\u202f'] = 32, ['\u2009'] = 32, ['\u2011'] = 45, ['\u200b'] = 32
        };

        // Symbol's code and width (thousandths of the size)
        private static readonly Dictionary<char, (int Code, int Width)> Signs = new Dictionary<char, (int, int)>
        {
            ['α'] = (97, 631), ['β'] = (98, 549), ['γ'] = (103, 411), ['δ'] = (100, 494), ['ε'] = (101, 439), ['ζ'] = (122, 494), ['η'] = (104, 603), ['θ'] = (113, 521), ['ι'] = (105, 329),
            ['κ'] = (107, 549), ['λ'] = (108, 549), ['ν'] = (110, 521), ['ξ'] = (120, 493), ['π'] = (112, 549), ['ρ'] = (114, 549), ['σ'] = (115, 603), ['τ'] = (116, 439), ['υ'] = (117, 576),
            ['φ'] = (102, 521), ['χ'] = (99, 549), ['ψ'] = (121, 686), ['ω'] = (119, 686),
            ['Γ'] = (71, 603), ['Δ'] = (68, 612), ['Θ'] = (81, 741), ['Λ'] = (76, 686), ['Ξ'] = (88, 645), ['Π'] = (80, 768), ['Σ'] = (83, 592), ['Φ'] = (70, 763), ['Ψ'] = (89, 795), ['Ω'] = (87, 768), ['\u2126'] = (87, 768),
            ['↔'] = (171, 1042), ['←'] = (172, 987), ['↑'] = (173, 603), ['→'] = (174, 987), ['↓'] = (175, 603), ['∞'] = (165, 713), ['∂'] = (182, 494), ['≈'] = (187, 549), ['√'] = (214, 549), ['∑'] = (229, 713), ['∫'] = (242, 274)
        };

        // Helvetica and Helvetica-Bold, 32 … 126
        private static readonly short[] Plain =
        {
            278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
            1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
            333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584
        };

        private static readonly short[] Bold =
        {
            278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
            975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
            333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611, 611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584
        };

        /// <summary>A character's byte in the text fonts, or null where they have none; an accented letter they lack as its base letter.</summary>
        private static int? Code(char c)
        {
            if (c < 32) return 32;
            if (c < 127 || c >= 160 && c <= 255) return c;
            if (Codes.TryGetValue(c, out int code)) return code;
            char bare = Bare(c);
            return bare < 127 && bare >= 32 ? bare : (int?)null;
        }

        private static char Bare(char c) => char.IsSurrogate(c) ? c : c.ToString().Normalize(NormalizationForm.FormD)[0];

        /// <summary>The operators that show <paramref name="text"/> from where the text matrix stands, in <paramref name="font"/> with the signs from <paramref name="symbols"/> (resource names); all ASCII.</summary>
        public static string Show(string text, string font, string symbols, double size)
        {
            var s = new StringBuilder();
            string at = string.Empty;
            foreach (char c in text)
            {
                int? plain = Code(c);
                bool sign = plain == null && Signs.ContainsKey(c);
                string wanted = sign ? symbols : font;
                if (wanted != at)
                {
                    if (at.Length > 0) s.Append(") Tj ");
                    s.Append('/').Append(wanted).Append(' ').Append(size.ToString("0.###", CultureInfo.InvariantCulture)).Append(" Tf (");
                    at = wanted;
                }

                int b = sign ? Signs[c].Code : plain ?? '?';
                if (b == '(' || b == ')' || b == '\\') s.Append('\\').Append((char)b);
                else if (b < 127) s.Append((char)b);
                else s.Append('\\').Append((char)('0' + (b >> 6))).Append((char)('0' + (b >> 3 & 7))).Append((char)('0' + (b & 7)));
            }

            if (at.Length > 0) s.Append(") Tj");
            return s.ToString();
        }

        /// <summary>The text's width in units of its size.</summary>
        public static double Width(string text, bool bold = false)
        {
            int sum = 0;
            foreach (char c in text) sum += WidthOf(c, bold ? Bold : Plain);
            return sum / 1000.0;
        }

        private static int WidthOf(char c, short[] of)
        {
            if (Code(c) is not { } code) return Signs.TryGetValue(c, out var sign) ? sign.Width : of['?' - 32];
            if (code < 127) return of[code - 32];
            bool bold = ReferenceEquals(of, Bold);
            switch (code)
            {
                case 134: return 278;   // ı
                case 139: case 177: case 215: case 247: case 172: return 584;   // − ± × ÷ ¬
                case 140: case 141: case 142: return 549;
                case 133: case 137: case 151: case 153: return 1000;
                case 145: case 146: return bold ? 278 : 222;
                case 132: case 147: case 148: return bold ? 500 : 333;
                case 149: return 350;
                case 176: return 400;   // °
                case 178: case 179: case 185: case 184: return 333;   // ² ³ ¹
                case 183: return 278;   // ·
                case 181: return bold ? 611 : 556;   // µ
                case 188: case 189: case 190: return 834;
                case 169: case 174: return 737;
                case 170: return 370;
                case 186: return 365;
                case 198: return 1000;   // Æ
                case 230: return 889;
                case 216: return 778;   // Ø
                case 248: case 223: case 240: case 254: return 611;
                case 160: return 278;
            }

            char bare = Bare(c);   // an accented letter is as wide as its base
            return bare >= 32 && bare < 127 ? of[bare - 32] : 556;
        }

        /// <summary>The text cut to a width (units of its size), an ellipsis at its end where something went.</summary>
        public static string Fit(string text, double width, bool bold = false)
        {
            if (Width(text, bold) <= width) return text;
            double room = width - 1.0;   // the ellipsis is one size wide
            int n = 0;
            for (double sum = 0; n < text.Length; n++)
            {
                sum += WidthOf(text[n], bold ? Bold : Plain) / 1000.0;
                if (sum > room) break;
            }

            return text.Substring(0, n).TrimEnd() + "…";
        }
    }
}
