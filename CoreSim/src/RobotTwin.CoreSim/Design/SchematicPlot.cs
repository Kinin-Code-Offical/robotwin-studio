using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [belge-goruntu] A schematic sheet as SVG without the app: each part's body (its library box, turned and mirrored as
    /// placed) with its pins, its reference and value; the wires, junctions, labels, sheet symbols, notes and shapes of
    /// that sheet. A net can be drawn highlighted and a part marked. One grid unit is <see cref="Scale"/> SVG units.
    /// </summary>
    public static class SchematicPlot
    {
        public const double Scale = 10;

        private static string F(double v) => (v * Scale).ToString("0.##", CultureInfo.InvariantCulture);

        private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        /// <summary>The sheets of a schematic in order: the root (null), then each sheet symbol's.</summary>
        public static List<(string? Uid, string Name)> Pages(Schematic doc)
        {
            var list = new List<(string?, string)> { (null, doc.Title) };
            foreach (var s in doc.Sheets ?? new List<SchematicSheet>()) list.Add((s.Uid, s.Name));
            return list;
        }

        public static string Svg(Schematic doc, PartLibrary library, string? sheet = null, string? highlightNet = null, string? markPart = null)
        {
            bool On(string? s) => string.Equals(s ?? string.Empty, sheet ?? string.Empty, StringComparison.Ordinal);
            var parts = doc.Parts.Where(p => On(p.Sheet)).ToList();
            var wires = doc.Wires.Where(w => On(w.Sheet)).ToList();
            var labels = doc.Labels.Where(l => On(l.Sheet)).ToList();
            var sheets = (doc.Sheets ?? new List<SchematicSheet>()).Where(s => On(s.Sheet)).ToList();
            Netlist? nets = null;
            try
            {
                nets = doc.BuildNetlist(library);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is KeyNotFoundException)
            {
                nets = null;   // drawn without the nets' colours
            }

            var body = new StringBuilder();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            void Grow(GridPoint p)
            {
                minX = Math.Min(minX, p.X);
                minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X);
                maxY = Math.Max(maxY, p.Y);
            }

            // the wires, a highlighted net's thicker and in colour
            for (int i = 0; i < doc.Wires.Count; i++)
            {
                var w = doc.Wires[i];
                if (!On(w.Sheet) || w.Points.Count < 2) continue;
                string? net = nets != null && i < nets.WireNets.Count ? nets.WireNets[i] : null;
                bool hot = highlightNet != null && string.Equals(net, highlightNet, StringComparison.OrdinalIgnoreCase);
                foreach (var p in w.Points) Grow(p);
                body.Append("<polyline class=\"wire").Append(w.Bus ? " bus" : string.Empty).Append(hot ? " hot" : string.Empty).Append("\"");
                if (net != null) body.Append(" data-net=\"").Append(Esc(net)).Append('"');
                body.Append(" points=\"").Append(string.Join(" ", w.Points.Select(p => F(p.X) + "," + F(p.Y)))).Append("\"/>\n");
            }

            if (nets != null)
                for (int i = 0; i < nets.Junctions.Count; i++)
                    if (On(i < nets.JunctionSheets.Count ? nets.JunctionSheets[i] : null))
                        body.Append("<circle class=\"junction\" cx=\"").Append(F(nets.Junctions[i].X)).Append("\" cy=\"").Append(F(nets.Junctions[i].Y)).Append("\" r=\"").Append(F(0.25)).Append("\"/>\n");

            // the parts: their body, pins, reference and value
            foreach (var part in parts)
            {
                var def = library.Find(part.PartId);
                if (def == null) continue;
                var corners = new[] { part.Transform(-def.HalfWidth, -def.HalfHeight), part.Transform(def.HalfWidth, -def.HalfHeight), part.Transform(def.HalfWidth, def.HalfHeight), part.Transform(-def.HalfWidth, def.HalfHeight) };
                foreach (var c in corners) Grow(c);
                bool marked = markPart != null && string.Equals(part.RefDes, markPart, StringComparison.OrdinalIgnoreCase);
                body.Append("<g class=\"part").Append(marked ? " marked" : string.Empty).Append("\" data-ref=\"").Append(Esc(part.RefDes)).Append("\" data-part=\"").Append(Esc(def.Id)).Append("\">\n");
                body.Append("<polygon class=\"body\" points=\"").Append(string.Join(" ", corners.Select(c => F(c.X) + "," + F(c.Y)))).Append("\"/>\n");
                var centre = part.Transform(0, 0);
                foreach (var pin in def.Pins)
                {
                    var tip = part.Transform(pin.X, pin.Y);
                    Grow(tip);
                    // from the tip to where it meets the body's box
                    double bx = Math.Max(-def.HalfWidth, Math.Min(def.HalfWidth, pin.X)), by = Math.Max(-def.HalfHeight, Math.Min(def.HalfHeight, pin.Y));
                    var root = part.Transform(bx, by);
                    body.Append("<line class=\"pin\" x1=\"").Append(F(tip.X)).Append("\" y1=\"").Append(F(tip.Y)).Append("\" x2=\"").Append(F(root.X)).Append("\" y2=\"").Append(F(root.Y)).Append("\"/>");
                    string? pinNet = nets?.NetOf(part.RefDes, pin.Name)?.Name;
                    bool hotPin = highlightNet != null && string.Equals(pinNet, highlightNet, StringComparison.OrdinalIgnoreCase);
                    body.Append("<circle class=\"pintip").Append(hotPin ? " hot" : string.Empty).Append("\"");
                    if (pinNet != null) body.Append(" data-net=\"").Append(Esc(pinNet)).Append('"');
                    body.Append(" cx=\"").Append(F(tip.X)).Append("\" cy=\"").Append(F(tip.Y)).Append("\" r=\"").Append(F(0.12)).Append("\"><title>").Append(Esc(part.RefDes + "." + pin.Name)).Append("</title></circle>\n");
                }

                double top = corners.Min(c => c.Y);
                string value = def.ValueKey.Length > 0 && part.Parameters.TryGetValue(def.ValueKey, out var v) ? v : def.NetName ?? def.Name;
                body.Append("<text class=\"ref\" x=\"").Append(F(centre.X)).Append("\" y=\"").Append(F(top - 0.4)).Append("\">").Append(Esc(part.RefDes)).Append("</text>\n");
                body.Append("<text class=\"value\" x=\"").Append(F(centre.X)).Append("\" y=\"").Append(F(centre.Y + 0.25)).Append("\">").Append(Esc(value)).Append("</text>\n");
                body.Append("</g>\n");
            }

            for (int i = 0; i < doc.Labels.Count; i++)
            {
                var l = doc.Labels[i];
                if (!On(l.Sheet)) continue;
                string? net = nets != null && i < nets.LabelNets.Count ? nets.LabelNets[i] : l.Name;
                bool hot = highlightNet != null && string.Equals(net, highlightNet, StringComparison.OrdinalIgnoreCase);
                Grow(l.Position);
                body.Append("<text class=\"label").Append(l.Global ? " global" : string.Empty).Append(hot ? " hot" : string.Empty).Append("\" x=\"").Append(F(l.Position.X)).Append("\" y=\"").Append(F(l.Position.Y - 0.2)).Append("\">")
                    .Append(Esc(l.IsDirective ? "[" + l.NetClass + "]" : l.Name)).Append("</text>\n");
            }

            foreach (var s in sheets)
            {
                Grow(s.Position);
                Grow(new GridPoint(s.Position.X + s.Width, s.Position.Y + s.Height));
                body.Append("<rect class=\"sheet\" x=\"").Append(F(s.Position.X)).Append("\" y=\"").Append(F(s.Position.Y)).Append("\" width=\"").Append(F(s.Width)).Append("\" height=\"").Append(F(s.Height)).Append("\"/>");
                body.Append("<text class=\"ref\" x=\"").Append(F(s.Position.X + s.Width / 2)).Append("\" y=\"").Append(F(s.Position.Y - 0.4)).Append("\">").Append(Esc(s.Name)).Append("</text>\n");
            }

            foreach (var n in (doc.Notes ?? new List<SchematicNote>()).Where(n => On(n.Sheet)))
            {
                Grow(n.Position);
                body.Append("<text class=\"note\" x=\"").Append(F(n.Position.X)).Append("\" y=\"").Append(F(n.Position.Y)).Append("\">").Append(Esc(n.Text)).Append("</text>\n");
            }

            foreach (var shape in (doc.Shapes ?? new List<SchematicShape>()).Where(s => On(s.Sheet) && s.Points.Count >= 2))
            {
                foreach (var p in shape.Points) Grow(p);
                body.Append("<polyline class=\"shape\" points=\"").Append(string.Join(" ", shape.Points.Select(p => F(p.X) + "," + F(p.Y)))).Append("\"/>\n");
            }

            if (minX > maxX)
            {
                minX = minY = 0;
                maxX = maxY = 10;
            }

            const double margin = 3;
            double x0 = minX - margin, y0 = minY - margin, sw = maxX - minX + 2 * margin, sh = maxY - minY + 2 * margin;
            var svg = new StringBuilder();
            svg.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"").Append(F(x0)).Append(' ').Append(F(y0)).Append(' ').Append(F(sw)).Append(" ").Append(F(sh))
               .Append("\" width=\"").Append(F(sw)).Append("\" height=\"").Append(F(sh)).Append("\">\n");
            svg.Append("<title>").Append(Esc(doc.Title)).Append("</title>\n");
            svg.Append("<style>.wire{fill:none;stroke:#2A6B2A;stroke-width:1.5}.bus{stroke-width:3.5}.hot{stroke:#D03030;stroke-width:3}.junction{fill:#2A6B2A}")
               .Append(".body{fill:#FFFDF2;stroke:#8A1F1F;stroke-width:1.5}.marked .body{stroke:#D07000;stroke-width:3}.pin{stroke:#8A1F1F;stroke-width:1.2}.pintip{fill:#8A1F1F}.pintip.hot{fill:#D03030}text.hot{fill:#D03030;font-weight:bold}")
               .Append(".sheet{fill:none;stroke:#7A4FB0;stroke-width:1.5}.shape{fill:none;stroke:#555;stroke-width:1}")
               .Append("text{font-family:'DejaVu Sans Mono',Consolas,monospace;font-size:9px;text-anchor:middle;fill:#1F3F7A}.label{text-anchor:start;fill:#2A6B2A}.note{text-anchor:start;fill:#555}.value{fill:#555}</style>\n");
            svg.Append("<rect x=\"").Append(F(x0)).Append("\" y=\"").Append(F(y0)).Append("\" width=\"").Append(F(sw)).Append("\" height=\"").Append(F(sh)).Append("\" fill=\"#FFFFFF\"/>\n");
            svg.Append(body);
            svg.Append("</svg>\n");
            return svg.ToString();
        }
    }
}
