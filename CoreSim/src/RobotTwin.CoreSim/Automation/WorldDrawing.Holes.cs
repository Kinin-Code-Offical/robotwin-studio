using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[teknik-resim] A hole as a drawing gives it: its name, the view that looks into it, its place from that view's lower left corner.</summary>
    public sealed class DrawnHole
    {
        /// <summary>A1, A2, B1 …: one letter for one diameter and depth.</summary>
        public string Name { get; internal set; } = "";

        /// <summary>front, top or left.</summary>
        public string View { get; internal set; } = "";

        public double DiameterMm { get; internal set; }

        /// <summary>Its wall's length.</summary>
        public double DepthMm { get; internal set; }

        public bool Through { get; internal set; }

        /// <summary>A blind hole that opens on the side the view does not see.</summary>
        public bool FarSide { get; internal set; }

        public double XMm { get; internal set; }

        public double YMm { get; internal set; }
    }

    public static partial class WorldDrawing
    {
        private const double TableW = 172, TableRow = 9.5, TableTop = Border + 10;

        /// <summary>The views of a part's sheet: their names, which way the eye looks and what is up.</summary>
        public static readonly IReadOnlyList<(string Name, Vec3 View, Vec3 Up)> Views = new[] { ("top", Top, Vec3.UnitY), ("front", Front, Vec3.UnitZ), ("left", Left, Vec3.UnitZ) };

        /// <summary>How many rows fit over the title block.</summary>
        private static int TableRows(double sheetH) => (int)((sheetH - Border - 110 - TableTop) / TableRow);

        /// <summary>A part's round holes as its sheet lists them; <paramref name="tilted"/> of them are looked into by no view.</summary>
        public static List<DrawnHole> HolesOf(MeshModel mesh, out int tilted)
        {
            tilted = 0;
            var found = new List<DrawnHole>();
            foreach (var h in PartHoles.Of(mesh))
            {
                bool placed = false;
                foreach (var (name, view, up) in Views)
                {
                    double along = h.Axis.Dot(view);
                    if (Math.Abs(along) < 1 - 1e-6) continue;
                    var (r, u) = HiddenLines.Axes(view, up);
                    var (u0, v0, _, _) = Extent(mesh, view, up);
                    found.Add(new DrawnHole
                    {
                        View = name, DiameterMm = h.Diameter * 1000, DepthMm = h.Depth * 1000, Through = h.Through, FarSide = !h.Through && along > 0,
                        XMm = (h.At.Dot(r) - u0) * 1000, YMm = (h.At.Dot(u) - v0) * 1000
                    });
                    placed = true;
                    break;
                }

                if (!placed) tilted++;
            }

            // one letter for one drill: a mesh made lighter gives its holes back a few hundredths apart
            var kinds = new List<List<DrawnHole>>();
            foreach (var h in found.OrderBy(h => h.DiameterMm).ThenBy(h => h.DepthMm))
            {
                var kind = kinds.FirstOrDefault(k => k[0].Through == h.Through && Math.Abs(k[0].DiameterMm - h.DiameterMm) < Math.Max(0.02, 0.01 * h.DiameterMm) && Math.Abs(k[0].DepthMm - h.DepthMm) < 0.05);
                if (kind != null) kind.Add(h);
                else kinds.Add(new List<DrawnHole> { h });
            }

            var named = new List<DrawnHole>();
            int letter = 0;
            foreach (var same in kinds)
            {
                (double wide, double deep) = (same.Average(h => h.DiameterMm), same.Average(h => h.DepthMm));
                foreach (var h in same) (h.DiameterMm, h.DepthMm) = (wide, deep);
                string head = letter < 26 ? ((char)('A' + letter)).ToString() : (char)('A' + letter / 26 - 1) + ((char)('A' + letter % 26)).ToString();
                letter++;
                int number = 1;
                foreach (var h in same.OrderBy(h => h.View, StringComparer.Ordinal).ThenBy(h => Math.Round(h.XMm, 2)).ThenBy(h => Math.Round(h.YMm, 2)))
                {
                    h.Name = head + (number++).ToString(CultureInfo.InvariantCulture);
                    named.Add(h);
                }
            }

            return named;
        }

        /// <summary>A cross on each hole of a view and its name beside it; the view's lower left corner is at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        private static void MarkHoles(VectorPlot plot, IEnumerable<DrawnHole> holes, double x, double y, double s, IReadOnlyList<(double X1, double Y1, double X2, double Y2)> drawn)
        {
            const double size = 7;
            var places = new List<List<DrawnHole>>();   // a hole and its seat share a place
            foreach (var h in holes)
            {
                var here = places.FirstOrDefault(p => Math.Abs(p[0].XMm - h.XMm) < 0.02 && Math.Abs(p[0].YMm - h.YMm) < 0.02);
                if (here != null) here.Add(h);
                else places.Add(new List<DrawnHole> { h });
            }

            if (places.Count == 0) return;
            var taken = new List<(double L, double T, double R, double B)>();
            foreach (var place in places)
            {
                double cx = x + place[0].XMm / 1000 * s, cy = y - place[0].YMm / 1000 * s, r = place.Max(h => h.DiameterMm) / 2000 * s;
                plot.Line(cx - r - 3, cy, cx + r + 3, cy, "hole-axis", false, Dim);
                plot.Line(cx, cy - r - 3, cx, cy + r + 3, "hole-axis", false, Dim);
                taken.Add((cx - r - 1, cy - r - 1, cx + r + 1, cy + r + 1));
            }

            foreach (var place in places)
            {
                double cx = x + place[0].XMm / 1000 * s, cy = y - place[0].YMm / 1000 * s, r = place.Max(h => h.DiameterMm) / 2000 * s;
                string text = string.Join("/", place.Select(h => h.Name));
                double w = 0.56 * size * text.Length, off = 0.71 * r + 2;
                (double L, double T, double R, double B) best = default;
                double least = double.MaxValue;
                foreach (double far in new[] { 0.0, 4, 9 })
                foreach (var (dx, dy) in new[] { (1, -1), (-1, -1), (1, 1), (-1, 1) })
                {
                    double l = dx > 0 ? cx + off + far : cx - off - far - w, t = dy < 0 ? cy - off - far - size * 0.75 : cy + off + far;
                    var box = (L: l, T: t, R: l + w, B: t + size * 0.75);
                    // on another hole or name, then on lines, then away from its own hole
                    double over = 10 * taken.Sum(o => Math.Max(0, Math.Min(o.R, box.R) - Math.Max(o.L, box.L)) * Math.Max(0, Math.Min(o.B, box.B) - Math.Max(o.T, box.T)))
                        + drawn.Sum(q => Inside(q, box)) + 0.2 * far;
                    if (over >= least - 1e-9) continue;
                    (least, best) = (over, box);
                }

                taken.Add(best);
                plot.Text(best.L, best.B, text, size, "start", "hole-name", Dim);
            }

            // the length of a line that lies in a box
            static double Inside((double X1, double Y1, double X2, double Y2) q, (double L, double T, double R, double B) box)
            {
                if (Math.Max(q.X1, q.X2) < box.L || Math.Min(q.X1, q.X2) > box.R || Math.Max(q.Y1, q.Y2) < box.T || Math.Min(q.Y1, q.Y2) > box.B) return 0;
                double from = 0, to = 1, dx = q.X2 - q.X1, dy = q.Y2 - q.Y1;
                foreach (var (d, low, high) in new[] { (dx, box.L - q.X1, box.R - q.X1), (dy, box.T - q.Y1, box.B - q.Y1) })
                {
                    if (Math.Abs(d) < 1e-9) continue;
                    double a = low / d, b = high / d;
                    (from, to) = (Math.Max(from, Math.Min(a, b)), Math.Min(to, Math.Max(a, b)));
                }

                return to > from ? (to - from) * Math.Sqrt(dx * dx + dy * dy) : 0;
            }

            // where X and Y are counted from
            plot.Circle(x, y, 2, "hole-origin", Dim);
            plot.Text(x - 4, y + 9, "0,0", 6, "end", "hole-origin", Dim);
        }

        private static void HoleTable(VectorPlot plot, IReadOnlyList<DrawnHole> holes, int tilted, int tables)
        {
            string[] heads = { "Hole", "View", "Dia", "Depth", "X", "Y" };
            double[] cols = { 0, 24, 48, 76, 112, 142 };
            int rows = TableRows(plot.Height), room = tables * (rows - 1) - (tilted > 0 ? 1 : 0), shown = Math.Min(holes.Count, room), next = 0;
            if (shown < holes.Count) shown = room - 1;   // a row for how many more there are
            var rest = new List<string>();
            if (shown < holes.Count) rest.Add("and " + (holes.Count - shown).ToString(CultureInfo.InvariantCulture) + " more");
            if (tilted > 0) rest.Add(tilted.ToString(CultureInfo.InvariantCulture) + (tilted == 1 ? " tilted hole" : " tilted holes") + " not listed");
            for (int k = 0; k < tables; k++)
            {
                double tx = plot.Width - Border - 10 - (tables - k) * (TableW + 6) + 6;
                int mine = Math.Min(rows - 1, shown + rest.Count - next);
                if (mine <= 0) break;
                plot.Rect(tx, TableTop, TableW, TableRow * (mine + 1), "holes");
                for (int c = 0; c < heads.Length; c++) plot.Text(tx + cols[c] + 3, TableTop + 7, heads[c], 6.5, "start", "hole-head", Grey);
                for (int i = 0; i < mine; i++, next++)
                {
                    double top = TableTop + TableRow * (i + 1);
                    plot.Line(tx, top, tx + TableW, top, "holes", false, 0xD0D7DE);
                    if (next >= shown)
                    {
                        plot.Text(tx + 3, top + 7, rest[next - shown], 6.5, "start", "hole-rest", Grey);
                        continue;
                    }

                    var h = holes[next];
                    string[] cells = { h.Name, h.View, N(Math.Round(h.DiameterMm, 2)), h.Through ? "through" : N(Math.Round(h.DepthMm, 2)) + (h.FarSide ? " far" : ""), N(Math.Round(h.XMm, 2)), N(Math.Round(h.YMm, 2)) };
                    for (int c = 0; c < cells.Length; c++) plot.Text(tx + cols[c] + 3, top + 7, cells[c], 6.5, "start", "hole-cell");
                }
            }
        }

        /// <summary>
        /// A view's visible lines at full size: millimetres from the view's lower left corner. Pieces of one straight line are one line again,
        /// and the facets of a round edge the view looks straight at are its circle, or its arc.
        /// </summary>
        public static DxfDrawing Dxf(MeshModel mesh, string view)
        {
            var (_, way, up) = Views.First(v => v.Name == view);
            var (r, u) = HiddenLines.Axes(way, up);
            var (u0, v0, u1, v1) = Extent(mesh, way, up);
            double eps = Math.Max(1e-9, 2e-6 * Math.Max(u1 - u0, v1 - v0));
            var rims = new List<(double X, double Y, double R, double Facet)>();
            foreach (var e in SurfaceMap.Of(mesh).Edges())
            {
                if (e.Kind != SurfaceSpotKind.Rim || e.Line.Count < 3 || Math.Abs(e.Direction.Dot(way)) < 1 - 1e-7) continue;
                double x = e.At.Dot(r), y = e.At.Dot(u), widest = 0;
                for (int i = 1; i < e.Line.Count; i++) widest = Math.Max(widest, (e.Line[i] - e.Line[i - 1]).Length);
                double facet = 2 * Math.Asin(Math.Min(1, widest / (2 * e.Radius)));
                if (!rims.Any(o => Math.Abs(o.X - x) < eps && Math.Abs(o.Y - y) < eps && Math.Abs(o.R - e.Radius) < eps && o.Facet >= facet)) rims.Add((x, y, e.Radius, facet));
            }

            var arcs = rims.Select(_ => new List<(double From, double To)>()).ToList();
            var straight = new List<(double X1, double Y1, double X2, double Y2)>();
            foreach (var l in HiddenLines.Project(mesh, way, up, 30, hidden: false, every: true))
            {
                int on = rims.FindIndex(c =>
                {
                    double least = c.R * Math.Cos(c.Facet / 2) - 2 * eps, most = c.R + 2 * eps;
                    double a = Far(l.U1, l.V1, c), b = Far(l.U2, l.V2, c);
                    return a >= least && a <= most && b >= least && b <= most && Far((l.U1 + l.U2) / 2, (l.V1 + l.V2) / 2, c) >= least
                        && Math.Abs(Turn(At(l.U1, l.V1, c), At(l.U2, l.V2, c))) <= c.Facet * 1.001 + 1e-9;
                });
                if (on < 0)
                {
                    straight.Add((l.U1, l.V1, l.U2, l.V2));
                    continue;
                }

                double from = At(l.U1, l.V1, rims[on]), turn = Turn(from, At(l.U2, l.V2, rims[on]));
                arcs[on].Add(turn < 0 ? (from + turn, from) : (from, from + turn));
            }

            var drawing = new DxfDrawing();
            for (int k = 0; k < rims.Count; k++)
            {
                var c = rims[k];
                double near = Math.Max(1e-6, 2 * eps / c.R);
                foreach (var (from, to) in Round(arcs[k], near))
                {
                    if (to - from >= 2 * Math.PI - near) drawing.Circle(Mm(c.X - u0), Mm(c.Y - v0), Mm(c.R), "VISIBLE");
                    else if ((to - from) * c.R > eps) drawing.Arc(Mm(c.X - u0), Mm(c.Y - v0), Mm(c.R), Degrees(from), Degrees(to), "VISIBLE");
                }
            }

            foreach (var (x1, y1, x2, y2) in Joined(straight, eps)) drawing.Line(Mm(x1 - u0), Mm(y1 - v0), Mm(x2 - u0), Mm(y2 - v0), "VISIBLE");
            return drawing;

            static double Far(double x, double y, (double X, double Y, double R, double Facet) c) => Math.Sqrt((x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y));
            static double At(double x, double y, (double X, double Y, double R, double Facet) c) => Math.Atan2(y - c.Y, x - c.X);
            static double Turn(double from, double to) => Math.IEEERemainder(to - from, 2 * Math.PI);
            static double Mm(double v) => Math.Round(v * 1000, 6);
            static double Degrees(double a) => ((a * 180 / Math.PI) % 360 + 360) % 360;
        }

        /// <summary>Spans of a circle joined where they meet; a whole turn is one span of 2π.</summary>
        private static List<(double From, double To)> Round(List<(double From, double To)> spans, double near)
        {
            var list = new List<(double From, double To)>();
            if (spans.Count == 0) return list;
            const double all = 2 * Math.PI;
            foreach (var (from, to) in spans.Select(s => (From: ((s.From % all) + all) % all, Long: s.To - s.From)).OrderBy(s => s.From).Select(s => (s.From, s.From + s.Long)))
            {
                if (list.Count > 0 && from <= list[list.Count - 1].To + near) list[list.Count - 1] = (list[list.Count - 1].From, Math.Max(list[list.Count - 1].To, to));
                else list.Add((from, to));
            }

            // the last may run on into the first
            if (list.Count > 1 && list[list.Count - 1].To >= list[0].From + all - near)
            {
                list[0] = (list[list.Count - 1].From, Math.Max(list[0].To + all, list[list.Count - 1].To));
                list.RemoveAt(list.Count - 1);
            }

            return list;
        }

        /// <summary>Straight pieces that lie on one line and meet made one.</summary>
        private static List<(double X1, double Y1, double X2, double Y2)> Joined(List<(double X1, double Y1, double X2, double Y2)> pieces, double eps)
        {
            var result = new List<(double, double, double, double)>();
            var lines = new List<(double Dx, double Dy, double Off, List<(double From, double To)> Spans)>();
            foreach (var (x1, y1, x2, y2) in pieces.OrderByDescending(p => (p.X2 - p.X1) * (p.X2 - p.X1) + (p.Y2 - p.Y1) * (p.Y2 - p.Y1)))
            {
                double dx = x2 - x1, dy = y2 - y1, len = Math.Sqrt(dx * dx + dy * dy);
                if (len <= eps) continue;
                int on = lines.FindIndex(l => Math.Abs(x1 * l.Dy - y1 * l.Dx - l.Off) < 2 * eps && Math.Abs(x2 * l.Dy - y2 * l.Dx - l.Off) < 2 * eps);
                if (on < 0)
                {
                    (dx, dy) = (dx / len, dy / len);
                    lines.Add((dx, dy, x1 * dy - y1 * dx, new List<(double, double)>()));
                    on = lines.Count - 1;
                }

                double a = x1 * lines[on].Dx + y1 * lines[on].Dy, b = x2 * lines[on].Dx + y2 * lines[on].Dy;
                lines[on].Spans.Add((Math.Min(a, b), Math.Max(a, b)));
            }

            foreach (var (dx, dy, off, spans) in lines)
            {
                spans.Sort();
                var (from, to) = spans[0];
                for (int i = 1; i <= spans.Count; i++)
                {
                    if (i < spans.Count && spans[i].From <= to + eps)
                    {
                        to = Math.Max(to, spans[i].To);
                        continue;
                    }

                    result.Add((dx * from + dy * off, dy * from - dx * off, dx * to + dy * off, dy * to - dx * off));
                    if (i < spans.Count) (from, to) = spans[i];
                }
            }

            return result;
        }
    }
}
