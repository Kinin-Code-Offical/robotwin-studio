using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [belge-goruntu-kalan] A drawing made of lines, rectangles, circles and text (y downward, units of a point), written as
    /// SVG or as a one-page vector PDF (Helvetica, WinAnsi: Turkish letters as their Latin bases); each primitive may carry a
    /// class, kept in the SVG for readers and tests. The ladder, FBD and technical drawings of doc.render are made of it.
    /// </summary>
    public sealed class VectorPlot
    {
        private readonly List<(string Kind, double[] V, string Text, string Class, bool Dashed, uint Colour)> _items = new List<(string, double[], string, string, bool, uint)>();

        public VectorPlot(double width, double height)
        {
            Width = width;
            Height = height;
        }

        public double Width { get; private set; }

        public double Height { get; private set; }

        public int Count => _items.Count;

        public void Grow(double width, double height)
        {
            Width = Math.Max(Width, width);
            Height = Math.Max(Height, height);
        }

        public void Line(double x1, double y1, double x2, double y2, string cls = "", bool dashed = false, uint colour = 0x1F2328) =>
            _items.Add(("line", new[] { x1, y1, x2, y2 }, "", cls, dashed, colour));

        public void Rect(double x, double y, double w, double h, string cls = "", uint colour = 0x1F2328) => _items.Add(("rect", new[] { x, y, w, h }, "", cls, false, colour));

        public void Circle(double cx, double cy, double r, string cls = "", uint colour = 0x1F2328) => _items.Add(("circle", new[] { cx, cy, r }, "", cls, false, colour));

        /// <summary>Text with its baseline's start (anchor "start"), middle or end at (x, y).</summary>
        public void Text(double x, double y, string text, double size = 9, string anchor = "start", string cls = "", uint colour = 0x1F2328) =>
            _items.Add(("text", new[] { x, y, size, anchor == "middle" ? 1 : anchor == "end" ? 2 : 0 }, text, cls, false, colour));

        private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        public string Svg()
        {
            var sb = new StringBuilder();
            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Append(N(Width)).Append("\" height=\"").Append(N(Height))
              .Append("\" viewBox=\"0 0 ").Append(N(Width)).Append(' ').Append(N(Height)).Append("\" font-family=\"Helvetica, Arial, sans-serif\">\n");
            sb.Append("<rect width=\"100%\" height=\"100%\" fill=\"#FFFFFF\"/>\n");
            foreach (var (kind, v, text, cls, dashed, colour) in _items)
            {
                string c = "#" + colour.ToString("X6"), cl = cls.Length > 0 ? " class=\"" + SecurityElement.Escape(cls) + "\"" : "";
                switch (kind)
                {
                    case "line":
                        sb.Append("<line").Append(cl).Append(" x1=\"").Append(N(v[0])).Append("\" y1=\"").Append(N(v[1])).Append("\" x2=\"").Append(N(v[2])).Append("\" y2=\"").Append(N(v[3]))
                          .Append("\" stroke=\"").Append(c).Append("\" stroke-width=\"1\"").Append(dashed ? " stroke-dasharray=\"4 3\"" : "").Append("/>\n");
                        break;
                    case "rect":
                        sb.Append("<rect").Append(cl).Append(" x=\"").Append(N(v[0])).Append("\" y=\"").Append(N(v[1])).Append("\" width=\"").Append(N(v[2])).Append("\" height=\"").Append(N(v[3]))
                          .Append("\" fill=\"none\" stroke=\"").Append(c).Append("\" stroke-width=\"1\"/>\n");
                        break;
                    case "circle":
                        sb.Append("<circle").Append(cl).Append(" cx=\"").Append(N(v[0])).Append("\" cy=\"").Append(N(v[1])).Append("\" r=\"").Append(N(v[2]))
                          .Append("\" fill=\"none\" stroke=\"").Append(c).Append("\" stroke-width=\"1\"/>\n");
                        break;
                    default:
                        string anchor = v[3] == 1 ? "middle" : v[3] == 2 ? "end" : "start";
                        sb.Append("<text").Append(cl).Append(" x=\"").Append(N(v[0])).Append("\" y=\"").Append(N(v[1])).Append("\" font-size=\"").Append(N(v[2]))
                          .Append("\" text-anchor=\"").Append(anchor).Append("\" fill=\"").Append(c).Append("\">").Append(SecurityElement.Escape(text)).Append("</text>\n");
                        break;
                }
            }

            sb.Append("</svg>\n");
            return sb.ToString();
        }

        /// <summary>One page as large as the drawing: its strokes and its text in Helvetica (PDF's y upward).</summary>
        public byte[] Pdf()
        {
            var s = new StringBuilder();
            string P(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            double H(double y) => Height - y;
            string Rgb(uint c) => P(((c >> 16) & 0xFF) / 255.0) + " " + P(((c >> 8) & 0xFF) / 255.0) + " " + P((c & 0xFF) / 255.0);
            s.Append("1 w\n");
            foreach (var (kind, v, text, _, dashed, colour) in _items)
            {
                switch (kind)
                {
                    case "line":
                        s.Append(Rgb(colour)).Append(" RG ").Append(dashed ? "[4 3] 0 d " : "[] 0 d ").Append(P(v[0])).Append(' ').Append(P(H(v[1]))).Append(" m ")
                         .Append(P(v[2])).Append(' ').Append(P(H(v[3]))).Append(" l S\n");
                        break;
                    case "rect":
                        s.Append(Rgb(colour)).Append(" RG [] 0 d ").Append(P(v[0])).Append(' ').Append(P(H(v[1] + v[3]))).Append(' ').Append(P(v[2])).Append(' ').Append(P(v[3])).Append(" re S\n");
                        break;
                    case "circle":
                    {
                        // four Bézier quarters
                        double cx = v[0], cy = H(v[1]), r = v[2], k = 0.5523 * r;
                        s.Append(Rgb(colour)).Append(" RG [] 0 d ").Append(P(cx + r)).Append(' ').Append(P(cy)).Append(" m ")
                         .Append($"{P(cx + r)} {P(cy + k)} {P(cx + k)} {P(cy + r)} {P(cx)} {P(cy + r)} c ")
                         .Append($"{P(cx - k)} {P(cy + r)} {P(cx - r)} {P(cy + k)} {P(cx - r)} {P(cy)} c ")
                         .Append($"{P(cx - r)} {P(cy - k)} {P(cx - k)} {P(cy - r)} {P(cx)} {P(cy - r)} c ")
                         .Append($"{P(cx + k)} {P(cy - r)} {P(cx + r)} {P(cy - k)} {P(cx + r)} {P(cy)} c S\n");
                        break;
                    }
                    default:
                    {
                        string t = Latin(text);
                        double width = 0.5 * v[2] * t.Length, x = v[3] == 1 ? v[0] - width / 2 : v[3] == 2 ? v[0] - width : v[0];
                        s.Append(Rgb(colour)).Append(" rg BT /F1 ").Append(P(v[2])).Append(" Tf ").Append(P(x)).Append(' ').Append(P(H(v[1]))).Append(" Td (")
                         .Append(t.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj ET\n");
                        break;
                    }
                }
            }

            var content = Encoding.ASCII.GetBytes(s.ToString());
            var objects = new List<string>
            {
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {P(Width)} {P(Height)}] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
                null!,
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"
            };
            var ms = new MemoryStream();
            void W(string text)
            {
                var b = Encoding.ASCII.GetBytes(text);
                ms.Write(b, 0, b.Length);
            }

            W("%PDF-1.4\n");
            var offsets = new long[objects.Count];
            for (int i = 0; i < objects.Count; i++)
            {
                offsets[i] = ms.Position;
                if (i == 3)
                {
                    W($"4 0 obj\n<< /Length {content.Length} >>\nstream\n");
                    ms.Write(content, 0, content.Length);
                    W("\nendstream\nendobj\n");
                }
                else W($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
            }

            long xref = ms.Position;
            W($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
            foreach (long o in offsets) W(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            W($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            return ms.ToArray();
        }

        /// <summary>Text as WinAnsi takes it: the Turkish letters it lacks as their Latin bases, anything else outside ASCII as '?'.</summary>
        private static string Latin(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                sb.Append(ch switch
                {
                    'ı' => "i", 'İ' => "I", 'ş' => "s", 'Ş' => "S", 'ğ' => "g", 'Ğ' => "G", 'ç' => "c", 'Ç' => "C", 'ö' => "o", 'Ö' => "O", 'ü' => "u", 'Ü' => "U",
                    '≥' => ">=", '≤' => "<=", '≠' => "<>", '→' => "->", '·' => ".", '—' => "-", '–' => "-", '−' => "-", '×' => "x", '÷' => "/", '°' => "deg",
                    _ => ch < 128 ? ch.ToString() : "?"
                });
            }

            return sb.ToString();
        }
    }
}
