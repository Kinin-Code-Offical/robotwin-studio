using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[tolerans-zinciri] A chain written out: its dimensions with their tolerances and shares, and the gap they leave, as a table (CSV) or a page (PDF).</summary>
    public static class ToleranceReport
    {
        /// <summary>A dimension's name: its part, the mate whose distance it is, or whose play.</summary>
        public static string NameOf(WorldDocument w, ToleranceLink link, Func<string, string> say)
        {
            if (link.Part != null) return w.Find(link.Part)?.Name ?? link.Part;
            var mate = w.Mates?.FirstOrDefault(m => m.Id == link.Mate);
            string between = mate == null ? link.Mate ?? string.Empty : (w.Find(mate.A.Object)?.Name ?? mate.A.Object) + " ↔ " + (w.Find(mate.B.Object)?.Name ?? mate.B.Object);
            return say(link.Play ? "Mil boşluğu" : "Bağ aralığı") + ": " + between;
        }

        /// <summary>Deviations as they are written: ±0.1, +0.1 / −0.05 (mm).</summary>
        public static string Deviations(double lower, double upper, CultureInfo culture)
        {
            string N(double v) => (v < 0 ? "−" : v > 0 ? "+" : string.Empty) + Math.Abs(v * 1000).ToString("0.####", culture);
            return Math.Abs(lower + upper) < 5e-8 ? "±" + (upper * 1000).ToString("0.####", culture) : N(upper) + " / " + N(lower);
        }

        /// <summary>The table's rows, its head first: the dimension, its nominal with its sign, its tolerance, its deviations and its share of the gap's spread (%).</summary>
        public static List<string[]> Rows(WorldDocument w, ToleranceChain chain, ToleranceLoop loop, ToleranceStack stack, Func<string, string> say, CultureInfo culture)
        {
            var rows = new List<string[]> { new[] { say("Ölçü"), say("Anma") + " (mm)", say("Tolerans"), say("Sapma") + " (mm)", say("Pay") + " (%)" } };
            for (int i = 0; i < loop.Links.Count; i++)
            {
                var (link, d) = (loop.Links[i], stack.Dimensions[i]);
                rows.Add(new[]
                {
                    NameOf(w, link, say), (link.Direction < 0 ? "−" : "+") + (link.Length * 1000).ToString("0.###", culture),
                    chain.Own.TryGetValue(link.Key, out string? own) ? own : link.Fixed != null ? string.Empty : chain.Grade, Deviations(d.Lower, d.Upper, culture),
                    (stack.ShareOf(d) * 100).ToString("0.#", culture)
                });
            }

            return rows;
        }

        /// <summary>The gap's figures: name and value.</summary>
        public static List<string[]> Figures(ToleranceChain chain, ToleranceStack stack, Func<string, string> say, CultureInfo culture)
        {
            string N(double m) => (m * 1000).ToString("0.###", culture);
            string Mm(double m) => N(m) + " mm";
            var worst = stack.WorstCase;
            var rows = new List<string[]>
            {
                new[] { say("Anma"), Mm(stack.Nominal) }, new[] { say("En kötü"), N(worst.Min) + " … " + Mm(worst.Max) },
                new[] { "±3σ", N(stack.Mean - 3 * stack.Sigma) + " … " + Mm(stack.Mean + 3 * stack.Sigma) }
            };
            if (chain.Least is { } least) rows.Add(new[] { say("Alt sınır"), Mm(least) });
            if (chain.Most is { } most) rows.Add(new[] { say("Üst sınır"), Mm(most) });
            if (chain.Least != null || chain.Most != null) rows.Add(new[] { say("Sınır dışı"), Percent(stack.ShareOutside(chain.Least, chain.Most), culture) });
            if (chain.TemperatureC is { } t) rows.Add(new[] { say("Sıcaklık"), t.ToString("0.#", culture) + " °C" });
            return rows;
        }

        /// <summary>A share in per cent, none as 0 while there is any: 12.3 %, 0.004 %, &lt; 0.001 %.</summary>
        public static string Percent(double share, CultureInfo culture)
        {
            double p = share * 100;
            return p <= 0 ? "0 %" : p < 0.001 ? "< " + 0.001.ToString("0.###", culture) + " %" : p.ToString(p < 0.1 ? "0.###" : p < 10 ? "0.##" : "0.#", culture) + " %";
        }

        public static string Csv(WorldDocument w, ToleranceChain chain, ToleranceLoop loop, ToleranceStack stack, Func<string, string> say)
        {
            static string Cell(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
            var sb = new StringBuilder();
            foreach (var row in Rows(w, chain, loop, stack, say, CultureInfo.InvariantCulture)) sb.Append(string.Join(",", row.Select(Cell))).Append("\r\n");
            sb.Append("\r\n");
            foreach (var row in Figures(chain, stack, say, CultureInfo.InvariantCulture)) sb.Append(string.Join(",", row.Select(Cell))).Append("\r\n");
            return sb.ToString();
        }

        public static byte[] Pdf(WorldDocument w, ToleranceChain chain, ToleranceLoop loop, ToleranceStack stack, Func<string, string> say, CultureInfo culture)
        {
            var pdf = new PdfDocument();
            pdf.Heading(say("Tolerans zinciri") + ": " + chain.Name);
            if (w.Title.Length > 0) pdf.Paragraph(w.Title);
            pdf.Table(Figures(chain, stack, say, culture).Prepend(new[] { say("Sonuç"), string.Empty }).ToList(), 9);
            pdf.Table(Rows(w, chain, loop, stack, say, culture), 9);
            return pdf.ToBytes();
        }
    }
}
