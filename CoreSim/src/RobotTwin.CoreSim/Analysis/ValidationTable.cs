using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [hf-guvenilirlik] What the engine's methods were checked against: the validation page's rows, read from the page itself, which the
    /// engine carries. Each is one measurement beside its theory, a published result or another program, as the tests last measured it.
    /// </summary>
    public static class ValidationTable
    {
        public sealed class Row
        {
            public string Id { get; internal set; } = string.Empty;
            public string Section { get; internal set; } = string.Empty;
            public string Quantity { get; internal set; } = string.Empty;

            /// <summary>The row's cells after the first, by their column's name (theory, simulation, error, relative, tolerance …), as written.</summary>
            public IReadOnlyDictionary<string, string> Cells { get; internal set; } = new Dictionary<string, string>();

            /// <summary>The largest relative deviation the row names (%); NaN when it names none.</summary>
            public double Deviation { get; internal set; } = double.NaN;
        }

        private static readonly Lazy<IReadOnlyList<Row>> All = new Lazy<IReadOnlyList<Row>>(Read);

        /// <summary>The page's rows in its order; empty in a build made without the page.</summary>
        public static IReadOnlyList<Row> Rows => All.Value;

        private static readonly Regex Mark = new Regex("<!--v:([A-Za-z0-9_.-]+)-->", RegexOptions.Compiled);
        private static readonly Regex Percent = new Regex("([+−-]?[0-9]+(?:[.][0-9]+)?) %", RegexOptions.Compiled);

        private static string Plain(string cell) =>
            Regex.Replace(Regex.Replace(Mark.Replace(cell, string.Empty), "\\[([^\\]]*)\\]\\([^)]*\\)", "$1"), "[*`]", string.Empty).Trim();

        private static string Column(string head)
        {
            string h = head.Trim().ToLowerInvariant();
            return h.StartsWith("theory", StringComparison.Ordinal) || h.StartsWith("reference", StringComparison.Ordinal) || h.StartsWith("formula", StringComparison.Ordinal) ? "theory"
                : h is "simulation" or "robotwin" ? "simulation"
                : h.StartsWith("absolute", StringComparison.Ordinal) || h == "difference" ? "error"
                : h.StartsWith("relative", StringComparison.Ordinal) ? "relative"
                : h is "tolerance" or "acceptance" ? "tolerance" : h;
        }

        private static IReadOnlyList<Row> Read()
        {
            using var stream = typeof(ValidationTable).Assembly.GetManifestResourceStream("validation.md");
            if (stream == null) return Array.Empty<Row>();
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }

        internal static IReadOnlyList<Row> Parse(string page)
        {
            var rows = new List<Row>();
            string section = string.Empty;
            string[] heads = Array.Empty<string>();
            string before = string.Empty;
            foreach (string line in page.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.StartsWith("#", StringComparison.Ordinal)) section = line.TrimStart('#').Trim();
                if (Regex.IsMatch(line, "^\\|[ -:|]+\\|$") && before.StartsWith("|", StringComparison.Ordinal)) heads = Split(before).Select(Column).ToArray();
                if (line.StartsWith("|", StringComparison.Ordinal) && Mark.Match(line) is { Success: true } mark)
                {
                    var cells = Split(line);
                    var named = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (int i = 1; i < cells.Length && i < heads.Length; i++)
                        if (Plain(cells[i]) is { Length: > 0 } text && text != "—") named[heads[i]] = text;
                    double most = double.NaN;
                    // (with no column for it, beside the number in brackets: "2.2281 K (−0.07 %)"; a bare "97 %" is what was measured)
                    string from = named.TryGetValue("relative", out var r) ? r
                        : named.TryGetValue("simulation", out var sim) ? string.Join(" ", Regex.Matches(sim, "[(][+−-][0-9.]+ %").Cast<Match>().Select(m => m.Value)) : string.Empty;
                    foreach (Match m in Percent.Matches(from))
                        if (double.TryParse(m.Groups[1].Value.Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !(Math.Abs(v) <= most)) most = Math.Abs(v);
                    if (double.IsNaN(most) && from.Contains("≈0 %")) most = 0;
                    rows.Add(new Row { Id = mark.Groups[1].Value, Section = Regex.Replace(section, "^[0-9]+[.] ", string.Empty), Quantity = Plain(cells[0]), Cells = named, Deviation = most });
                }

                before = line;
            }

            return rows;
        }

        private static string[] Split(string line) => line.Trim().Trim('|').Split('|');
    }
}
