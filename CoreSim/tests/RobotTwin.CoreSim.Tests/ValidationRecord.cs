using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d21-1b] A validation table's row as the test measured it. With ROBOTWIN_VALIDATION_DIR set (CI's test step), each call
    /// writes its numbers to &lt;dir&gt;/&lt;id&gt;.json; tools/scripts/validation_tables.py puts them into the validation page's rows
    /// marked &lt;!--v:id--&gt; (both languages) and, in CI, fails when the page says something else. The page's numbers are the
    /// tests' own: a test whose number changes changes the page.
    /// </summary>
    public static class ValidationRecord
    {
        /// <summary>One cell: a number, its format ("0.000", "+0.00" for a sign, "e2" for a power of ten), its unit; or text.</summary>
        public readonly struct Cell
        {
            public Cell(double value, string format, string unit = "", bool percent = false, bool percentFirst = false)
            {
                Value = value;
                Format = format;
                Unit = unit;
                Percent = percent || percentFirst;
                PercentFirst = percentFirst;
                Text = null;
                English = null;
            }

            private Cell(string text, string? english)
            {
                Value = double.NaN;
                Format = "";
                Unit = "";
                Percent = false;
                PercentFirst = false;
                Text = text;
                English = english;
            }

            /// <summary>Text, the same in both pages, or the Turkish page's and the English one's.</summary>
            public static Cell Of(string text, string? english = null) => new Cell(text, english);

            public double Value { get; }
            public string Format { get; }
            public string Unit { get; }
            public bool Percent { get; }

            /// <summary>The Turkish page's "%0,155" (the sign before the number), the English one's "0.155 %".</summary>
            public bool PercentFirst { get; }
            public string? Text { get; }
            public string? English { get; }
        }

        /// <summary>
        /// The usual row: theory, simulation, the absolute error and the relative one (in %), in <paramref name="unit"/> with
        /// <paramref name="digits"/> decimals (the relative error with <paramref name="relDigits"/>). A unit that is a word is
        /// given in both languages (<paramref name="english"/>).
        /// </summary>
        public static void Row(string id, double theory, double simulated, string unit, int digits, int relDigits = 2, string? english = null)
        {
            string f = "0." + new string('0', digits), rf = relDigits > 0 ? "+0." + new string('0', relDigits) : "+0";
            if (digits == 0) f = "0";
            Cell In(double value, string format) => english == null ? new Cell(value, format, unit) : Text("{0} " + unit, "{0} " + english, Num(value, format));
            Cells(id, In(theory, f), In(simulated, f), In(simulated - theory, "+" + f),
                new Cell(theory != 0 ? (simulated - theory) / Math.Abs(theory) * 100 : double.NaN, rf, "", true));
        }

        /// <summary>
        /// A number in the page's style for both languages (as validation_tables.py writes a plain cell): <paramref name="format"/>
        /// "0.00" or "+0.00" for a sign, a true minus, a decimal comma in Turkish; a signed zero is "0".
        /// </summary>
        public static (string Tr, string En) Num(double value, string format)
        {
            bool signed = format.StartsWith("+", StringComparison.Ordinal);
            string body = format.TrimStart('+');
            double r = Math.Round(value, body.Contains('.') ? body.Length - body.IndexOf('.') - 1 : 0, MidpointRounding.AwayFromZero);
            string text = Math.Abs(r).ToString(body, CultureInfo.InvariantCulture);
            if (r == 0) return signed ? ("0", "0") : (text.Replace('.', ','), text);
            string sign = r < 0 ? "−" : signed ? "+" : "";
            return (sign + text.Replace('.', ','), sign + text);
        }

        /// <summary>A number as the page writes a small one: "3,1·10⁻⁵" ("3.1·10⁻⁵"), <paramref name="decimals"/> after the point; 0 as "0".</summary>
        public static (string Tr, string En) Sci(double value, int decimals = 0)
        {
            if (value == 0 || !double.IsFinite(value)) return ("0", "0");
            int e = (int)Math.Floor(Math.Log10(Math.Abs(value)));
            double m = Math.Round(value / Math.Pow(10, e), decimals, MidpointRounding.AwayFromZero);
            if (Math.Abs(m) >= 10)
            {
                m /= 10;
                e++;
            }

            const string sup = "⁰¹²³⁴⁵⁶⁷⁸⁹";
            string exp = (e < 0 ? "⁻" : "") + string.Concat(Math.Abs(e).ToString(CultureInfo.InvariantCulture).Select(c => sup[c - '0']));
            var (tr, en) = Num(m, decimals == 0 ? "0" : "0." + new string('0', decimals));
            return (tr + "·10" + exp, en + "·10" + exp);
        }

        /// <summary>A percentage as the pages write it: the Turkish "−%0,4" (the sign, then %, then the number), the English "−0.4 %".</summary>
        public static (string Tr, string En) Pct(double percent, string format)
        {
            var (tr, en) = Num(percent, format);
            string sign = tr.StartsWith("−", StringComparison.Ordinal) || tr.StartsWith("+", StringComparison.Ordinal) ? tr.Substring(0, 1) : "";
            return (sign + "%" + tr.Substring(sign.Length), en + " %");
        }

        private static readonly Dictionary<string, SortedDictionary<double, object?>> Gathered = new Dictionary<string, SortedDictionary<double, object?>>();

        /// <summary>
        /// A row made of several runs of a test (a [Theory]'s cases): each run leaves its numbers under <paramref name="order"/>;
        /// when all <paramref name="count"/> are in, <paramref name="write"/> gets them in that order and records the row.
        /// </summary>
        public static void Gather<T>(string id, double order, int count, T value, Action<T[]> write)
        {
            T[]? all = null;
            lock (Gathered)
            {
                if (!Gathered.TryGetValue(id, out var runs)) Gathered[id] = runs = new SortedDictionary<double, object?>();
                runs[order] = value;
                if (runs.Count == count) all = runs.Values.Select(v => (T)v!).ToArray();
            }

            if (all != null) write(all);
        }

        /// <summary>A text cell of both languages from a Turkish and an English template with {0} for a number (from <see cref="Num"/> or <see cref="Sci"/>).</summary>
        public static Cell Text(string tr, string en, params (string Tr, string En)[] numbers) =>
            Cell.Of(string.Format(CultureInfo.InvariantCulture, tr, numbers.Select(n => (object)n.Tr).ToArray()),
                string.Format(CultureInfo.InvariantCulture, en, numbers.Select(n => (object)n.En).ToArray()));

        /// <summary>A cell of several numbers (several runs, several quantities) joined by <paramref name="separator"/>, a unit after the last.</summary>
        public static Cell Nums(string format, string unit, string separator, params double[] values)
        {
            var parts = values.Select(v => Num(v, format)).ToList();
            string u = unit.Length == 0 ? "" : unit is "%" or "°" ? (unit == "%" ? " %" : "°") : " " + unit;
            return Cell.Of(string.Join(separator, parts.Select(p => p.Tr)) + u, string.Join(separator, parts.Select(p => p.En)) + u);
        }

        /// <summary>Any row: its cells from the second column on, in order.</summary>
        public static void Cells(string id, params Cell[] cells) => At(id, 2, cells);

        /// <summary>
        /// Part of a row from column <paramref name="column"/> on (2 is the one after the measurement's name): a row whose
        /// columns come from several runs of a test (0.5 ms and 2 ms) is marked with each run's id.
        /// </summary>
        public static void At(string id, int column, params Cell[] cells)
        {
            string? dir = Environment.GetEnvironmentVariable("ROBOTWIN_VALIDATION_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            var arr = new JsonArray(cells.Select(c => (JsonNode)(c.Text != null
                ? new JsonObject { ["text"] = c.Text, ["en"] = c.English }
                : new JsonObject { ["v"] = double.IsFinite(c.Value) ? c.Value : null, ["f"] = c.Format, ["u"] = c.Unit, ["pct"] = c.PercentFirst ? "prefix" : (JsonNode)c.Percent })).ToArray());
            var record = new JsonObject { ["id"] = id, ["col"] = column, ["cells"] = arr };
            File.WriteAllText(Path.Combine(dir, id + ".json"), record.ToJsonString(), new UTF8Encoding(false));
        }
    }
}
