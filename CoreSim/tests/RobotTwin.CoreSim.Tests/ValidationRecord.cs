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
        /// <paramref name="digits"/> decimals (the relative error with <paramref name="relDigits"/>).
        /// </summary>
        public static void Row(string id, double theory, double simulated, string unit, int digits, int relDigits = 2)
        {
            string f = "0." + new string('0', digits), rf = relDigits > 0 ? "+0." + new string('0', relDigits) : "+0";
            if (digits == 0) f = "0";
            Cells(id, new Cell(theory, f, unit), new Cell(simulated, f, unit), new Cell(simulated - theory, "+" + f, unit),
                new Cell(theory != 0 ? (simulated - theory) / Math.Abs(theory) * 100 : double.NaN, rf, "", true));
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
