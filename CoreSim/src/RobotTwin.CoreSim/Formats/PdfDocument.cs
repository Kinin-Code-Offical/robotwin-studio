using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [otomatik-rapor] A small PDF writer for reports: A4 pages, the standard Helvetica (regular and bold, WinAnsi text: Turkish
    /// letters outside it are written as their nearest Latin letter), headings, paragraphs wrapped to the page, monospaced rows
    /// for tables, and pictures (RGB, Flate-compressed) scaled to the width. Pages follow as the content fills them.
    /// </summary>
    public sealed class PdfDocument
    {
        private const double Width = 595.28, Height = 841.89, Margin = 50;
        private readonly List<StringBuilder> _pages = new List<StringBuilder>();
        private readonly List<List<int>> _pageImages = new List<List<int>>();
        private readonly List<(int W, int H, byte[] Rgb)> _images = new List<(int, int, byte[])>();
        private double _y;

        public PdfDocument() => NewPage();

        private StringBuilder Page => _pages[_pages.Count - 1];

        private void NewPage()
        {
            _pages.Add(new StringBuilder());
            _pageImages.Add(new List<int>());
            _y = Height - Margin;
        }

        private void Need(double height)
        {
            if (_y - height < Margin) NewPage();
        }

        public void Heading(string text, int level = 1)
        {
            double size = level == 1 ? 18 : level == 2 ? 14 : 12;
            Need(size * 2);
            _y -= size * (level == 1 ? 1.2 : 1.6);
            Text(Margin, _y, "F2", size, text);
            _y -= size * 0.4;
        }

        public void Paragraph(string text, double size = 10)
        {
            double width = Width - 2 * Margin;
            foreach (var line in Wrap(text, size, width))
            {
                Need(size * 1.4);
                _y -= size * 1.4;
                Text(Margin, _y, "F1", size, line);
            }

            _y -= size * 0.5;
        }

        /// <summary>Rows in a monospaced font, the columns padded to their widest cell.</summary>
        public void Table(IReadOnlyList<string[]> rows, double size = 8)
        {
            if (rows.Count == 0) return;
            int cols = 0;
            foreach (var r in rows) cols = Math.Max(cols, r.Length);
            var widths = new int[cols];
            foreach (var r in rows)
                for (int c = 0; c < r.Length; c++) widths[c] = Math.Min(40, Math.Max(widths[c], (r[c] ?? string.Empty).Length));
            for (int i = 0; i < rows.Count; i++)
            {
                var sb = new StringBuilder();
                for (int c = 0; c < cols; c++)
                {
                    string cell = c < rows[i].Length ? rows[i][c] ?? string.Empty : string.Empty;
                    if (cell.Length > widths[c]) cell = cell.Substring(0, widths[c] - 1) + "…";
                    sb.Append(cell.PadRight(widths[c] + 2));
                }

                Need(size * 1.35);
                _y -= size * 1.35;
                Text(Margin, _y, i == 0 ? "F4" : "F3", size, sb.ToString().TrimEnd());
            }

            _y -= size;
        }

        /// <summary>A picture (RGB rows, top first) as wide as the text, or as given.</summary>
        public void Image(byte[] rgb, int w, int h, double? widthPt = null)
        {
            double dw = Math.Min(widthPt ?? Width - 2 * Margin, Width - 2 * Margin);
            double dh = dw * h / w;
            Need(dh + 8);
            _y -= dh;
            _images.Add((w, h, rgb));
            int index = _images.Count - 1;
            _pageImages[_pageImages.Count - 1].Add(index);
            Page.Append(F(q: true)).Append(' ').Append(N(dw)).Append(" 0 0 ").Append(N(dh)).Append(' ').Append(N(Margin)).Append(' ').Append(N(_y)).Append(" cm /Im").Append(index).Append(" Do Q\n");
            _y -= 8;
        }

        private static string F(bool q) => q ? "q" : "Q";

        private void Text(double x, double y, string font, double size, string text) =>
            Page.Append("BT /").Append(font).Append(' ').Append(N(size)).Append(" Tf ").Append(N(x)).Append(' ').Append(N(y)).Append(" Td (").Append(Escape(text)).Append(") Tj ET\n");

        private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Helvetica's average advance (~0.5 em) keeps a line inside the width.</summary>
        private static IEnumerable<string> Wrap(string text, double size, double width)
        {
            int max = Math.Max(10, (int)(width / (size * 0.5)));
            foreach (var para in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = new StringBuilder();
                foreach (var word in para.Split(' '))
                {
                    if (line.Length > 0 && line.Length + 1 + word.Length > max)
                    {
                        yield return line.ToString();
                        line.Clear();
                    }

                    if (line.Length > 0) line.Append(' ');
                    line.Append(word);
                }

                yield return line.ToString();
            }
        }

        /// <summary>WinAnsi text: the PDF's specials escaped, letters outside the code page written as their Latin base.</summary>
        private static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s)
            {
                char c = ch switch { 'ı' => 'i', 'İ' => 'I', 'ş' => 's', 'Ş' => 'S', 'ğ' => 'g', 'Ğ' => 'G', '–' => '-', '—' => '-', '…' => '.', '·' => '-', '→' => '>', '≥' => '>', '≤' => '<', '±' => '±', '°' => '°', '²' => '²', '³' => '³', _ => ch };
                if (c == '(' || c == ')' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append(' ');
                else if (c < 128 || (c >= 160 && c <= 255)) sb.Append(c);
                else sb.Append('?');
            }

            return sb.ToString();
        }

        public byte[] ToBytes()
        {
            var objects = new List<byte[]>();
            int Add(byte[] body)
            {
                objects.Add(body);
                return objects.Count;   // 1-based object numbers
            }

            byte[] A(string s) => Encoding.GetEncoding(28591).GetBytes(s);
            int catalog = Add(Array.Empty<byte>());
            int pages = Add(Array.Empty<byte>());
            int f1 = Add(A("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
            int f2 = Add(A("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));
            int f3 = Add(A("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"));
            int f4 = Add(A("<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Bold /Encoding /WinAnsiEncoding >>"));
            var imageObjects = new int[_images.Count];
            for (int i = 0; i < _images.Count; i++)
            {
                var (w, h, rgb) = _images[i];
                var packed = Deflate(rgb);
                var head = A("<< /Type /XObject /Subtype /Image /Width " + w + " /Height " + h + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length " + packed.Length + " >>\nstream\n");
                var body = new byte[head.Length + packed.Length + 10];
                Buffer.BlockCopy(head, 0, body, 0, head.Length);
                Buffer.BlockCopy(packed, 0, body, head.Length, packed.Length);
                var tail = A("\nendstream");
                Buffer.BlockCopy(tail, 0, body, head.Length + packed.Length, tail.Length);
                imageObjects[i] = Add(body);
            }

            var kids = new List<int>();
            for (int p = 0; p < _pages.Count; p++)
            {
                var content = Encoding.GetEncoding(28591).GetBytes(_pages[p].ToString());
                var stream = A("<< /Length " + content.Length + " >>\nstream\n");
                var cbody = new byte[stream.Length + content.Length + 10];
                Buffer.BlockCopy(stream, 0, cbody, 0, stream.Length);
                Buffer.BlockCopy(content, 0, cbody, stream.Length, content.Length);
                var end = A("\nendstream");
                Buffer.BlockCopy(end, 0, cbody, stream.Length + content.Length, end.Length);
                int c = Add(cbody);
                var xo = new StringBuilder();
                foreach (int i in _pageImages[p]) xo.Append(" /Im").Append(i).Append(' ').Append(imageObjects[i]).Append(" 0 R");
                int page = Add(A("<< /Type /Page /Parent " + pages + " 0 R /MediaBox [0 0 " + N(Width) + " " + N(Height) + "] /Contents " + c + " 0 R /Resources << /Font << /F1 " + f1 + " 0 R /F2 " + f2 + " 0 R /F3 " + f3 + " 0 R /F4 " + f4 + " 0 R >>" + (xo.Length > 0 ? " /XObject <<" + xo + " >>" : "") + " >> >>"));
                kids.Add(page);
            }

            objects[catalog - 1] = A("<< /Type /Catalog /Pages " + pages + " 0 R >>");
            var k = new StringBuilder();
            foreach (var id in kids) k.Append(id).Append(" 0 R ");
            objects[pages - 1] = A("<< /Type /Pages /Kids [" + k.ToString().TrimEnd() + "] /Count " + kids.Count + " >>");

            var file = new MemoryStream();
            void Put(byte[] b) => file.Write(b, 0, b.Length);
            Put(A("%PDF-1.4\n"));
            Put(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });
            var offsets = new long[objects.Count];
            for (int i = 0; i < objects.Count; i++)
            {
                offsets[i] = file.Position;
                Put(A((i + 1) + " 0 obj\n"));
                Put(objects[i]);
                Put(A("\nendobj\n"));
            }

            long xref = file.Position;
            var x = new StringBuilder("xref\n0 " + (objects.Count + 1) + "\n0000000000 65535 f \n");
            foreach (var o in offsets) x.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            x.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root ").Append(catalog).Append(" 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            Put(A(x.ToString()));
            return file.ToArray();
        }

        private static byte[] Deflate(byte[] data)
        {
            using var ms = new MemoryStream();
            ms.WriteByte(0x78);
            ms.WriteByte(0x9C);
            using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) z.Write(data, 0, data.Length);
            uint a = 1, b = 0;
            foreach (byte x in data)
            {
                a = (a + x) % 65521;
                b = (b + a) % 65521;
            }

            uint adler = b << 16 | a;
            ms.WriteByte((byte)(adler >> 24));
            ms.WriteByte((byte)(adler >> 16));
            ms.WriteByte((byte)(adler >> 8));
            ms.WriteByte((byte)adler);
            return ms.ToArray();
        }
    }
}
