using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [teknik-resim] Lines, circles and arcs written as an ASCII DXF of release 12, which every cutter's and drawing program reads: millimetres, y
    /// upward, each entity on its layer.
    /// </summary>
    public sealed class DxfDrawing
    {
        private readonly List<(string Kind, string Layer, double[] V)> _items = new List<(string, string, double[])>();

        public int Lines => _items.Count(i => i.Kind == "LINE");
        public int Circles => _items.Count(i => i.Kind == "CIRCLE");
        public int Arcs => _items.Count(i => i.Kind == "ARC");

        public void Line(double x1, double y1, double x2, double y2, string layer = "0") => _items.Add(("LINE", layer, new[] { x1, y1, x2, y2 }));

        public void Circle(double x, double y, double r, string layer = "0") => _items.Add(("CIRCLE", layer, new[] { x, y, r }));

        /// <summary>Counterclockwise from one angle to the other (degrees).</summary>
        public void Arc(double x, double y, double r, double from, double to, string layer = "0") => _items.Add(("ARC", layer, new[] { x, y, r, from, to }));

        private static string N(double v)
        {
            string s = v.ToString("0.######", CultureInfo.InvariantCulture);
            return s == "-0" ? "0" : s;
        }

        public string Text()
        {
            var s = new StringBuilder();
            void Put(int code, string value) => s.Append(code.ToString(CultureInfo.InvariantCulture).PadLeft(3)).Append("\r\n").Append(value).Append("\r\n");
            Put(0, "SECTION");
            Put(2, "HEADER");
            Put(9, "$ACADVER");
            Put(1, "AC1009");
            Put(9, "$INSUNITS");   // millimetres, for the readers that look
            Put(70, "4");
            Put(0, "ENDSEC");
            Put(0, "SECTION");
            Put(2, "TABLES");
            Put(0, "TABLE");
            Put(2, "LAYER");
            var layers = _items.Select(i => i.Layer).Append("0").Distinct().OrderBy(l => l, StringComparer.Ordinal).ToList();
            Put(70, layers.Count.ToString(CultureInfo.InvariantCulture));
            foreach (string layer in layers)
            {
                Put(0, "LAYER");
                Put(2, layer);
                Put(70, "0");
                Put(62, layer == "HIDDEN" ? "8" : "7");
                Put(6, "CONTINUOUS");
            }

            Put(0, "ENDTAB");
            Put(0, "ENDSEC");
            Put(0, "SECTION");
            Put(2, "ENTITIES");
            foreach (var (kind, layer, v) in _items)
            {
                Put(0, kind);
                Put(8, layer);
                Put(10, N(v[0]));
                Put(20, N(v[1]));
                Put(30, "0");
                if (kind == "LINE")
                {
                    Put(11, N(v[2]));
                    Put(21, N(v[3]));
                    Put(31, "0");
                    continue;
                }

                Put(40, N(v[2]));
                if (kind != "ARC") continue;
                Put(50, N(v[3]));
                Put(51, N(v[4]));
            }

            Put(0, "ENDSEC");
            Put(0, "EOF");
            return s.ToString();
        }

        public byte[] Bytes() => Encoding.ASCII.GetBytes(Text());

        public void Save(string path) => File.WriteAllBytes(path, Bytes());
    }
}
