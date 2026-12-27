using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Formats;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[pdf-harf] The letters and signs of the PDFs written with a PDF's own fonts, and the tables set by their widths.</summary>
    public class PdfTextTests
    {
        [Fact]
        public void TurkishLettersAndSignsAreWrittenAsTheyAre()
        {
            // ı 134, ğ 129, ş 136, İ 135, Ş 138, Ğ 131, − 139 of the encoding's differences; Latin-1 as itself
            Assert.Equal("/F1 8 Tf (S\\206n\\206r d\\206\\210\\206, a\\201, \\207\\212\\203, \\2132.5, \\261\\3042 \\\\ \\(\\)) Tj", PdfText.Show("Sınır dışı, ağ, İŞĞ, −2.5, ±Ä2 \\ ()", "F1", "FS", 8));
            // Greek and arrows come from Symbol, and the text goes on in its own font
            Assert.Equal("/F2 10 Tf (\\2613) Tj /FS 10 Tf (s) Tj /F2 10 Tf ( A ) Tj /FS 10 Tf (\\253) Tj /F2 10 Tf ( B) Tj", PdfText.Show("±3σ A ↔ B", "F2", "FS", 10));
            // a letter neither has is its base, a sign neither has a question mark
            Assert.Equal("/F1 8 Tf (Cap ? ok) Tj", PdfText.Show("Čăp 火 ok", "F1", "FS", 8));
            Assert.All(PdfText.Show("ışğİŞĞçöüÇÖÜ−≤≥≠σΩ→°²µØ€…–", "F1", "FS", 8), c => Assert.InRange(c, ' ', '~'));
            // the differences name the glyph each code is written for
            foreach (var (letter, glyph) in new[] { ('ğ', "gbreve"), ('Ğ', "Gbreve"), ('ı', "dotlessi"), ('İ', "Idotaccent"), ('ş', "scedilla"), ('Ş', "Scedilla"), ('−', "minus"), ('≤', "lessequal"), ('≥', "greaterequal"), ('≠', "notequal") })
            {
                int code = Convert.ToInt32(Regex.Match(PdfText.Show(letter.ToString(), "F1", "FS", 8), @"\\(\d{3})").Groups[1].Value, 8);
                Assert.Equal(glyph, Glyph(code));
            }
        }

        private static string? Glyph(int code)
        {
            string inside = Regex.Match(PdfText.Encoding, @"\[(.*)\]").Groups[1].Value;
            int at = 0;
            foreach (string word in inside.Split(' '))
                if (word[0] != '/') at = int.Parse(word, CultureInfo.InvariantCulture);
                else if (at++ == code) return word.Substring(1);
            return null;
        }

        [Fact]
        public void WidthsAreTheFontsOwn()
        {
            Assert.Equal(0.278, PdfText.Width(" "), 12);
            Assert.Equal((667 + 278 + 556 + 278 + 333) / 1000.0, PdfText.Width("Sınır"), 12);
            Assert.Equal((667 + 278 + 611 + 278 + 389) / 1000.0, PdfText.Width("Sınır", bold: true), 12);
            Assert.Equal(PdfText.Width("cousgIIGS"), PdfText.Width("çöüşğİIĞŞ"), 12);
            Assert.Equal((584 + 556 + 603) / 1000.0, PdfText.Width("±3σ"), 12);
            Assert.Equal("Sı…", PdfText.Fit("Sınırlar", 2.1));
            Assert.Equal("Sınır", PdfText.Fit("Sınır", PdfText.Width("Sınır")));
        }

        /// <summary>The page's text pieces: where each stands, its size and font.</summary>
        private static List<(double X, double Y, double Size, string Text)> Pieces(byte[] pdf) =>
            Regex.Matches(Encoding.Latin1.GetString(pdf), @"BT (\S+) (\S+) Td /F\d (\S+) Tf \((.*?)\) Tj.*? ET")
                .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                    double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), m.Groups[4].Value)).ToList();

        [Fact]
        public void ColumnsStandOneUnderAnotherAndTheTableStaysOnThePage()
        {
            var random = new Random(4);
            const double right = 595.28 - 50;
            for (int k = 0; k < 200; k++)
            {
                int cols = random.Next(1, 9);
                var rows = Enumerable.Range(0, random.Next(2, 90)).Select(i => Enumerable.Range(0, cols).Select(c => "c" + new string("mWiı"[random.Next(4)], random.Next(0, 30))).ToArray()).ToList();
                var pdf = new PdfDocument();
                pdf.Table(rows, 9);
                var pieces = Pieces(pdf.ToBytes());
                Assert.Equal(rows.Count * cols, pieces.Count);
                var starts = pieces.Take(cols).Select(p => p.X).ToArray();
                for (int i = 0; i < pieces.Count; i++)
                {
                    var p = pieces[i];
                    Assert.Equal(starts[i % cols], p.X, 9);
                    string text = Regex.Replace(p.Text, @"\\(\d{3})", m => m.Groups[1].Value == "205" ? "…" : m.Groups[1].Value == "206" ? "ı" : "?");
                    double end = p.X + p.Size * PdfText.Width(text, i < cols), wall = i % cols == cols - 1 ? right : starts[i % cols + 1];
                    Assert.True(end <= wall + 0.05, $"table {k}, cell {i}: {end} past {wall}");
                    Assert.InRange(p.Y, 49.9, 842);
                }
            }
        }

        [Fact]
        public void AHeadingStandsOverWhatItNames()
        {
            // at whatever height the page has come to, the heading and the picture (or the row) after it are on one page
            for (int lines = 0; lines < 60; lines++)
            {
                var pdf = new PdfDocument();
                for (int i = 0; i < lines; i++) pdf.Paragraph("line");
                pdf.Heading("Above", 2);
                pdf.Heading("Below", 3);
                if (lines % 2 == 0) pdf.Image(new byte[3 * 4 * 3], 4, 3);
                else pdf.Table(new[] { new[] { "head" }, new[] { "row" } });
                string text = Encoding.Latin1.GetString(pdf.ToBytes());
                var pages = Regex.Matches(text, @"stream\n(.*?)endstream", RegexOptions.Singleline).Select(m => m.Groups[1].Value).Where(s => s.Contains("(Above) Tj")).ToList();
                Assert.Single(pages);
                Assert.Contains("(Below) Tj", pages[0]);
                Assert.Contains(lines % 2 == 0 ? "/Im0 Do" : "(head) Tj", pages[0]);
            }

            var alone = new PdfDocument();
            alone.Heading("Alone");
            Assert.Contains("(Alone) Tj", Encoding.Latin1.GetString(alone.ToBytes()));
        }

        [Fact]
        public void ParagraphsWrapAtThePageByTheirWidth()
        {
            var pdf = new PdfDocument();
            string words = string.Join(" ", Enumerable.Repeat("Sınır dışı kalan montajların payı", 40)), one = new string('W', 400);
            pdf.Paragraph(words + "\n" + one);
            var pieces = Pieces(pdf.ToBytes());
            string Said(string t) => t.Replace("\\206", "ı").Replace("\\210", "ş");
            Assert.All(pieces, p => Assert.True(p.Size * PdfText.Width(Said(p.Text)) <= 595.28 - 100 + 0.01));
            Assert.Equal(words, string.Join(" ", pieces.Where(p => !p.Text.StartsWith("W", StringComparison.Ordinal)).Select(p => Said(p.Text))));
            Assert.Equal(one, string.Concat(pieces.Where(p => p.Text.StartsWith("W", StringComparison.Ordinal)).Select(p => p.Text)));
            // a full line, not half a one: the next word would not have fitted
            Assert.All(pieces.TakeWhile(p => !p.Text.StartsWith("W", StringComparison.Ordinal)).SkipLast(1), p => Assert.True(p.Size * PdfText.Width(Said(p.Text)) > 595.28 - 100 - 60));
        }
    }
}
