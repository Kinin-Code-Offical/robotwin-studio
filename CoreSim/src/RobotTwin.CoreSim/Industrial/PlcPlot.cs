using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>
    /// [belge-goruntu-kalan] A PLC program as a printed drawing (IEC 61131-3's graphical symbols): a ladder's rungs between
    /// the power rails, each cell its symbol with its operand above (contacts, coils, timers, counters, comparisons, the
    /// vertical links of parallel branches); a function block diagram's networks, each block where the editor put it with
    /// its inputs on the left and outputs on the right, its links drawn square. Every symbol carries a class in the SVG
    /// ("cell contact", "block TON", "link", …).
    /// </summary>
    public static class PlcPlot
    {
        private const double Margin = 28, CellW = 84, RowH = 46, CommentH = 18, RungGap = 14;
        private const uint Grey = 0x57606A;

        public static VectorPlot Ladder(LdProgram program)
        {
            int columns = Math.Max(1, program.Rungs.Count == 0 ? 1 : program.Rungs.Max(r => r.Columns));
            double right = Margin + columns * CellW;
            double height = Margin + program.Rungs.Sum(r => CommentH + r.Rows * RowH + RungGap) + Margin;
            var plot = new VectorPlot(right + Margin, Math.Max(height, 2 * Margin + RowH));
            double top = Margin;
            for (int n = 0; n < program.Rungs.Count; n++)
            {
                var rung = program.Rungs[n];
                plot.Text(Margin - 6, top + 12, (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 9, "end", "rung-number");
                if (rung.Comment.Length > 0) plot.Text(Margin + 4, top + 12, rung.Comment, 8, "start", "comment", Grey);
                double y0 = top + CommentH;
                plot.Line(Margin, y0, Margin, y0 + rung.Rows * RowH, "rail");
                plot.Line(right, y0, right, y0 + rung.Rows * RowH, "rail");
                foreach (var cell in rung.Cells.OrderBy(c => c.Row).ThenBy(c => c.Col))
                {
                    double x0 = Margin + cell.Col * CellW, y = y0 + cell.Row * RowH + RowH / 2;
                    Cell(plot, cell, x0, y);
                    if (cell.LinkDown) plot.Line(x0 + CellW, y, x0 + CellW, y + RowH, "link-down");
                }

                // a row that ends in a coil reaches the right rail
                foreach (var row in rung.Cells.GroupBy(c => c.Row))
                {
                    var last = row.OrderBy(c => c.Col).Last();
                    if (last.Kind is LdKind.Coil or LdKind.CoilNot or LdKind.Set or LdKind.Reset && last.Col < columns - 1)
                        plot.Line(Margin + (last.Col + 1) * CellW, y0 + row.Key * RowH + RowH / 2, right, y0 + row.Key * RowH + RowH / 2, "wire");
                }

                top = y0 + rung.Rows * RowH + RungGap;
            }

            return plot;
        }

        private static string ClassOf(LdKind kind) => kind switch
        {
            LdKind.ContactNot => "contact-not",
            LdKind.ContactRise => "contact-rise",
            LdKind.ContactFall => "contact-fall",
            LdKind.CoilNot => "coil-not",
            _ => kind.ToString().ToLowerInvariant()
        };

        private static void Cell(VectorPlot plot, LdCell cell, double x0, double y)
        {
            double x1 = x0 + CellW, xm = x0 + CellW / 2;
            string cls = "cell " + ClassOf(cell.Kind);
            switch (cell.Kind)
            {
                case LdKind.Empty:
                    return;
                case LdKind.Wire:
                    plot.Line(x0, y, x1, y, cls);
                    return;
                case LdKind.Contact:
                case LdKind.ContactNot:
                case LdKind.ContactRise:
                case LdKind.ContactFall:
                    plot.Line(x0, y, xm - 8, y, cls);
                    plot.Line(xm - 8, y - 11, xm - 8, y + 11, cls);
                    plot.Line(xm + 8, y - 11, xm + 8, y + 11, cls);
                    plot.Line(xm + 8, y, x1, y, cls);
                    if (cell.Kind == LdKind.ContactNot) plot.Line(xm + 6, y - 9, xm - 6, y + 9, cls);
                    if (cell.Kind == LdKind.ContactRise) plot.Text(xm, y + 3.5, "P", 9, "middle", cls);
                    if (cell.Kind == LdKind.ContactFall) plot.Text(xm, y + 3.5, "N", 9, "middle", cls);
                    break;
                case LdKind.Coil:
                case LdKind.CoilNot:
                case LdKind.Set:
                case LdKind.Reset:
                    plot.Line(x0, y, xm - 10, y, cls);
                    plot.Circle(xm, y, 10, cls);
                    plot.Line(xm + 10, y, x1, y, cls);
                    if (cell.Kind == LdKind.CoilNot) plot.Line(xm + 6, y - 7, xm - 6, y + 7, cls);
                    if (cell.Kind == LdKind.Set) plot.Text(xm, y + 3.5, "S", 9, "middle", cls);
                    if (cell.Kind == LdKind.Reset) plot.Text(xm, y + 3.5, "R", 9, "middle", cls);
                    break;
                default:
                    plot.Line(x0, y, x0 + 10, y, cls);
                    plot.Rect(x0 + 10, y - 17, CellW - 20, 34, cls);
                    plot.Line(x1 - 10, y, x1, y, cls);
                    if (cell.Kind == LdKind.Compare)
                        plot.Text(xm, y + 3, cell.Param, 8, "middle", cls);
                    else
                    {
                        plot.Text(xm, y - 5, cell.Kind.ToString().ToUpperInvariant(), 8, "middle", cls);
                        string label = cell.Kind == LdKind.Ctu ? "PV " : "PT ";
                        if (cell.Param.Length > 0) plot.Text(xm, y + 6, label + cell.Param, 7, "middle", "param");
                        if (cell.Kind == LdKind.Ctu && cell.Reset.Length > 0) plot.Text(xm, y + 14, "R " + cell.Reset, 7, "middle", "param");
                    }

                    if (cell.Operand.Length > 0) plot.Text(xm, y - 21, cell.Operand, 8, "middle", "operand");
                    return;
            }

            if (cell.Operand.Length > 0) plot.Text(xm, y - 15, cell.Operand, 8, "middle", "operand");
        }

        private const double BlockW = 150, VarW = 110, Header = 22, PinRow = 18, NameH = 14, NetGap = 30, Stub = 8;

        /// <summary>A variable read or written, or a constant: one line, its pin at its middle.</summary>
        private static bool IsVariable(FbdKind k) => k.Key is "in" or "out" or "const";

        private static double WidthOf(FbdKind k) => IsVariable(k) ? VarW : BlockW;

        private static double PinY(FbdKind k, double y, int i) =>
            IsVariable(k) ? y + Header / 2 : y + Header + i * PinRow + PinRow / 2;

        /// <summary>The program's networks one under another (or only <paramref name="network"/>).</summary>
        public static VectorPlot Fbd(FbdProgram program, int? network = null)
        {
            var nets = network is int only ? new[] { (only, program.Networks[only]) } : program.Networks.Select((x, i) => (i, x)).ToArray();
            var plot = new VectorPlot(2 * Margin + BlockW, 2 * Margin);
            double top = Margin;
            foreach (var (index, net) in nets)
            {
                var blocks = net.Blocks.Select(b => (Block: b, Kind: FbdProgram.KindOf(b.Kind))).Where(x => x.Kind != null).ToList();
                plot.Text(Margin, top + 10, "Network " + (index + 1) + (net.Comment.Length > 0 ? ": " + net.Comment : ""), 9, "start", "network");
                top += CommentH;
                if (blocks.Count == 0)
                {
                    top += NetGap;
                    continue;
                }

                double minX = blocks.Min(x => x.Block.X), minY = blocks.Min(x => x.Block.Y);
                var place = new Dictionary<string, (double X, double Y, FbdBlock B, FbdKind K)>(StringComparer.Ordinal);
                double bottom = top;
                foreach (var (b, k) in blocks)
                {
                    double x = Margin + Stub + (b.X - minX), y = top + (b.Y - minY);
                    place[b.Id] = (x, y, b, k!);
                    double h = HeightOf(b, k!);
                    Block(plot, net, b, k!, x, y, h);
                    bottom = Math.Max(bottom, y + h);
                    plot.Grow(x + WidthOf(k!) + Stub + Margin, 0);
                }

                foreach (var l in net.Links)
                {
                    if (!place.TryGetValue(l.From, out var from) || !place.TryGetValue(l.To, out var to)) continue;
                    int oi = IndexOf(from.K.Outputs.Select(o => o.Key), l.Output), ii = IndexOf(to.K.Inputs.Select(i => i.Key), l.Input);
                    if (oi < 0 || ii < 0) continue;
                    double ox = from.X + WidthOf(from.K) + Stub, oy = PinY(from.K, from.Y, oi);
                    double ix = to.X - Stub, iy = PinY(to.K, to.Y, ii);
                    double mx = ix > ox + 2 * Stub ? (ox + ix) / 2 : ox + Stub;
                    plot.Line(ox, oy, mx, oy, "link");
                    plot.Line(mx, oy, mx, iy, "link");
                    plot.Line(mx, iy, ix, iy, "link");
                }

                top = bottom + NetGap;
            }

            plot.Grow(0, top + Margin - NetGap);
            return plot;
        }

        private static int IndexOf(IEnumerable<string> keys, string key)
        {
            int i = 0;
            foreach (var k in keys)
            {
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return i;
                i++;
            }

            return -1;
        }

        private static double HeightOf(FbdBlock b, FbdKind k) => IsVariable(k) ? Header : Header + Math.Max(1, Math.Max(k.Inputs.Count, k.Outputs.Count)) * PinRow + (k.Instance && b.Name.Length > 0 ? NameH : 0) + 4;

        private static string TitleOf(FbdBlock b, FbdKind k) => k.Key switch
        {
            "in" => b.Name.Length > 0 ? b.Name : "IN",
            "out" => b.Name.Length > 0 ? "→ " + b.Name : "OUT",
            "const" => b.Value.Length > 0 ? b.Value : "CONST",
            _ => k.Instance ? k.Key : k.Label
        };

        private static void Block(VectorPlot plot, FbdNetwork net, FbdBlock b, FbdKind k, double x, double y, double h)
        {
            string cls = "block " + k.Key;
            double w = WidthOf(k);
            plot.Rect(x, y, w, h, cls);
            if (!IsVariable(k)) plot.Line(x, y + Header, x + w, y + Header, cls);
            plot.Text(x + w / 2, y + 15, TitleOf(b, k), 9, "middle", "title");
            for (int i = 0; i < k.Outputs.Count; i++)
            {
                double py = PinY(k, y, i);
                plot.Line(x + w, py, x + w + Stub, py, "pin");
                string label = k.Outputs[i].Key == "OUT" && k.Key is "in" or "const" ? "" : k.Outputs[i].Key;
                if (label.Length > 0) plot.Text(x + w - 4, py + 3, label, 7, "end", "pin-name");
            }

            for (int i = 0; i < k.Inputs.Count; i++)
            {
                var (key, _, def) = k.Inputs[i];
                double py = PinY(k, y, i);
                plot.Line(x - Stub, py, x, py, "pin");
                bool linked = net.Links.Any(l => l.To == b.Id && string.Equals(l.Input, key, StringComparison.OrdinalIgnoreCase));
                string label = key == "IN" && k.Key == "out" ? "" : key;
                if (!linked && def == "VALUE" && b.Value.Length > 0) label += " = " + b.Value;
                if (label.Length > 0) plot.Text(x + 4, py + 3, label, 7, "start", "pin-name");
            }

            if (k.Instance && b.Name.Length > 0) plot.Text(x + w / 2, y + h - 6, b.Name, 8, "middle", "instance", Grey);
        }
    }
}
