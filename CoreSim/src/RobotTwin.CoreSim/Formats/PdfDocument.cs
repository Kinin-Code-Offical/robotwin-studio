using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [otomatik-rapor] A small PDF writer for reports: A4 pages, the standard Helvetica (regular and bold, every letter and sign as
    /// <see cref="PdfText"/> has it), headings, paragraphs wrapped to the page, tables with their columns set by measure, and
    /// pictures (RGB, Flate-compressed) scaled to the width. Pages follow as the content fills them.
    /// </summary>
    public sealed class PdfDocument
    {
        private const double Width = 595.28, Height = 841.89, Margin = 50;
        private readonly List<StringBuilder> _pages = new List<StringBuilder>();
        private readonly List<List<int>> _pageImages = new List<List<int>>();
        private readonly List<(int W, int H, byte[] Rgb)> _images = new List<(int, int, byte[])>();
        private readonly List<(string Text, int Level)> _headings = new List<(string, int)>();   // not yet on a page: they go with what follows them
        private double _y;

        public PdfDocument() => NewPage();

        private StringBuilder Page => _pages[_pages.Count - 1];

        private void NewPage()
        {
            _pages.Add(new StringBuilder());
            _pageImages.Add(new List<int>());
            _y = Height - Margin;
        }

        /// <summary>Room for a line, a row or a picture, and for the headings over it: a heading is never left alone at a page's end.</summary>
        private void Need(double height)
        {
            foreach (var (_, level) in _headings) height += SizeOf(level) * (Above(level) + 0.4);
            if (_y - height < Margin) NewPage();
            WriteHeadings();
        }

        private static double SizeOf(int level) => level == 1 ? 18 : level == 2 ? 14 : 12;

        private static double Above(int level) => level == 1 ? 1.2 : 1.6;

        public void Heading(string text, int level = 1) => _headings.Add((text, level));

        private void WriteHeadings()
        {
            foreach (var (text, level) in _headings)
            {
                double size = SizeOf(level);
                _y -= size * Above(level);
                Text(Margin, _y, "F2", size, text);
                _y -= size * 0.4;
            }

            _headings.Clear();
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

        /// <summary>
        /// Rows in columns as wide as their widest cell, the head bold over a line; a table wider than the page is set smaller,
        /// and past that its widest columns are cut to fit.
        /// </summary>
        public void Table(IReadOnlyList<string[]> rows, double size = 8)
        {
            if (rows.Count == 0) return;
            int cols = 0;
            foreach (var r in rows) cols = Math.Max(cols, r.Length);
            var widths = new double[cols];   // in units of the size
            for (int i = 0; i < rows.Count; i++)
                for (int c = 0; c < rows[i].Length; c++) widths[c] = Math.Max(widths[c], PdfText.Width(rows[i][c] ?? string.Empty, i == 0));
            const double gap = 1.6;
            double room = Width - 2 * Margin, all = gap * (cols - 1);
            foreach (double w in widths) all += w;
            if (all * size > room) size = Math.Max(Math.Min(size, 6.5), room / all);
            if (all * size > room)
            {
                double left = room / size - gap * (cols - 1), lo = 0, hi = left;
                for (int k = 0; k < 40; k++)
                {
                    double cap = (lo + hi) / 2, sum = 0;
                    foreach (double w in widths) sum += Math.Min(w, cap);
                    if (sum > left) hi = cap;
                    else lo = cap;
                }

                for (int c = 0; c < cols; c++) widths[c] = Math.Min(widths[c], lo);
            }

            for (int i = 0; i < rows.Count; i++)
            {
                Need(size * 1.5);
                _y -= size * 1.5;
                double x = Margin;
                for (int c = 0; c < rows[i].Length; c++)
                {
                    if (rows[i][c] is { Length: > 0 } cell) Text(x, _y, i == 0 ? "F2" : "F1", size, PdfText.Fit(cell, widths[c] + 1e-6, i == 0));
                    x += (widths[c] + gap) * size;
                }

                if (i > 0) continue;
                Page.Append("0.5 w ").Append(N(Margin)).Append(' ').Append(N(_y - size * 0.4)).Append(" m ").Append(N(x - gap * size)).Append(' ').Append(N(_y - size * 0.4)).Append(" l S\n");
                _y -= size * 0.3;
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
            Page.Append("BT ").Append(N(x)).Append(' ').Append(N(y)).Append(" Td ").Append(PdfText.Show(text, font, "FS", size)).Append(" ET\n");

        private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Lines no wider than the page, broken at spaces; a word wider than a line alone is broken where it fills one.</summary>
        private static IEnumerable<string> Wrap(string text, double size, double width)
        {
            double most = width / size;
            foreach (var para in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = string.Empty;
                foreach (var next in para.Split(' '))
                {
                    string word = next;
                    if (line.Length > 0 && PdfText.Width(line + " " + word) > most)
                    {
                        yield return line;
                        line = string.Empty;
                    }

                    while (PdfText.Width(word) > most)
                    {
                        int n = 1;
                        while (n < word.Length && PdfText.Width(word.Substring(0, n + 1)) <= most) n++;
                        yield return word.Substring(0, n);
                        word = word.Substring(n);
                    }

                    line = line.Length > 0 ? line + " " + word : word;
                }

                yield return line;
            }
        }

        public byte[] ToBytes()
        {
            Need(0);   // a heading with nothing after it
            var objects = new List<byte[]>();
            int Add(byte[] body)
            {
                objects.Add(body);
                return objects.Count;   // 1-based object numbers
            }

            byte[] A(string s) => Encoding.GetEncoding(28591).GetBytes(s);
            int catalog = Add(Array.Empty<byte>());
            int pages = Add(Array.Empty<byte>());
            int letters = Add(A(PdfText.Encoding));
            int f1 = Add(A(PdfText.Font("Helvetica", letters)));
            int f2 = Add(A(PdfText.Font("Helvetica-Bold", letters)));
            int fs = Add(A(PdfText.Symbols));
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
                int page = Add(A("<< /Type /Page /Parent " + pages + " 0 R /MediaBox [0 0 " + N(Width) + " " + N(Height) + "] /Contents " + c + " 0 R /Resources << /Font << /F1 " + f1 + " 0 R /F2 " + f2 + " 0 R /FS " + fs + " 0 R >>" + (xo.Length > 0 ? " /XObject <<" + xo + " >>" : "") + " >> >>"));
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
