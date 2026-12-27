using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[kesit-gorunus] A view as it stands on the sheet (points, y downward).</summary>
    public sealed class SheetView
    {
        /// <summary>front, left, top, iso, or a section's or a detail's letter.</summary>
        public string Name { get; internal set; } = "";

        /// <summary>view, section or detail.</summary>
        public string Kind { get; internal set; } = "view";

        /// <summary>Its box on the sheet, without its title.</summary>
        public double X { get; internal set; }

        public double Y { get; internal set; }

        public double Width { get; internal set; }

        public double Height { get; internal set; }

        /// <summary>Its scale: 2 is 2:1.</summary>
        public double Scale { get; internal set; }

        /// <summary>The part's place at its box's lower left corner, millimetres from the lower left corner of the view it shows.</summary>
        public double FromX { get; internal set; }

        public double FromY { get; internal set; }

        /// <summary>A section's cut area; 0 for the rest.</summary>
        public double AreaMm2 { get; internal set; }

        /// <summary>Points on the sheet a millimetre of the part takes.</summary>
        public double PerMm => Scale * 72 / 25.4;

        /// <summary>A place on the sheet as millimetres in the view, from its lower left corner.</summary>
        public (double X, double Y) At(double x, double y) => (FromX + (x - X) / PerMm, FromY + (Y + Height - y) / PerMm);
    }

    /// <summary>
    /// [kesit-gorunus] A part's sheet with sections and details beside its three views. The scale is the one the part has
    /// without them: they go on a larger sheet of the A row rather than make the part smaller.
    /// </summary>
    public static partial class WorldDrawing
    {
        /// <summary>The A row, landscape, points.</summary>
        private static readonly (string Name, double W, double H)[] Sheets = { ("A4", SheetW, SheetH), ("A3", WideW, WideH), ("A2", 1683.78, 1190.55), ("A1", 2383.94, 1683.78), ("A0", 3370.39, 2383.94) };

        private const double Clear = 16, TitleH = 18, CutOver = 20, DetailSpan = 60 * 72 / 25.4;

        /// <summary>A view's lines and, of a section, the pieces its plane cuts through: metres from the view's lower left corner.</summary>
        internal sealed class Look
        {
            public string Name = "";
            public string Kind = "view";
            public double W, H;
            public List<(double X1, double Y1, double X2, double Y2, bool Visible)> Lines = new List<(double, double, double, double, bool)>();
            public List<(double X, double Y)[]> Cut = new List<(double, double)[]>();
            public List<(double X1, double Y1, double X2, double Y2)> CutEdges = new List<(double, double, double, double)>();

            // a detail's circle
            public Look? Of;
            public double Cx, Cy, R;
            public double Scale;

            public Look Named(string name)
            {
                var look = (Look)MemberwiseClone();
                look.Name = name;
                return look;
            }

            public double Area => Cut.Sum(p => Math.Abs(Signed(p)));

            private static double Signed((double X, double Y)[] p)
            {
                double a = 0;
                for (int i = 0; i < p.Length; i++) a += p[i].X * p[(i + 1) % p.Length].Y - p[(i + 1) % p.Length].X * p[i].Y;
                return a / 2;
            }
        }

        /// <summary>What a part's sheets have in common from one setup to the next.</summary>
        internal sealed class Kept
        {
            private readonly Dictionary<(Vec3 View, Vec3 Up, bool Hidden), IReadOnlyList<HiddenLines.Segment>> _lines = new Dictionary<(Vec3, Vec3, bool), IReadOnlyList<HiddenLines.Segment>>();
            private readonly Dictionary<(string Axis, double At, bool Flip), Look?> _sections = new Dictionary<(string, double, bool), Look?>();
            private (IReadOnlyList<DrawnHole> Holes, int Tilted)? _holes;

            public (IReadOnlyList<DrawnHole> Holes, int Tilted) HolesIn(MeshModel mesh)
            {
                if (_holes == null)
                {
                    var holes = HolesOf(mesh, out int tilted);
                    _holes = (holes, tilted);
                }

                return _holes.Value;
            }

            public IReadOnlyList<HiddenLines.Segment> Lines(MeshModel mesh, Vec3 view, Vec3 up, bool hidden) =>
                _lines.TryGetValue((view, up, hidden), out var made) ? made : _lines[(view, up, hidden)] = HiddenLines.Project(mesh, view, up, 30, hidden);

            public Look? Section(string letter, MeshModel mesh, SheetSection s)
            {
                if (_sections.Count > 64) _sections.Clear();   // one dragged along leaves one at every stop
                if (!_sections.TryGetValue((s.Axis, s.AtMm, s.Flip), out var made)) _sections[(s.Axis, s.AtMm, s.Flip)] = made = SectionOf(letter, mesh, s);
                return made?.Named(letter);
            }
        }

        private static Look LookOf(string name, MeshModel mesh, MeshModel whole, Vec3 view, Vec3 up, bool hidden, Kept? kept = null)
        {
            var (u0, v0, u1, v1) = Extent(whole, view, up);
            var look = new Look { Name = name, W = u1 - u0, H = v1 - v0 };
            foreach (var l in kept?.Lines(mesh, view, up, hidden) ?? HiddenLines.Project(mesh, view, up, 30, hidden)) look.Lines.Add((l.U1 - u0, l.V1 - v0, l.U2 - u0, l.V2 - v0, l.Visible));
            return look;
        }

        /// <summary>Which way a section looks and what is up in it.</summary>
        internal static (Vec3 View, Vec3 Up) Way(SheetSection s)
        {
            var (view, up) = s.Axis switch { "x" => (Left, Vec3.UnitZ), "z" => (Top, Vec3.UnitY), _ => (Front, Vec3.UnitZ) };
            return (s.Flip ? -view : view, up);
        }

        /// <summary>The part's size along a section's axis (mm).</summary>
        internal static double Along(MeshModel mesh, string axis)
        {
            var size = mesh.Bounds.Size * 1000;
            return axis == "x" ? size.X : axis == "z" ? size.Z : size.Y;
        }

        /// <summary>The half that stays of a part cut as asked, its cut face filled; null where the plane passes it by.</summary>
        private static Look? SectionOf(string letter, MeshModel mesh, SheetSection s)
        {
            double size = Along(mesh, s.Axis);
            if (!(s.AtMm > 0) || !(s.AtMm < size)) return null;
            var axis = s.Axis == "x" ? SectionAxis.X : s.Axis == "z" ? SectionAxis.Z : SectionAxis.Y;
            var (view, up) = Way(s);
            var plane = new SectionPlane { Axis = axis };
            // what is between the eye and the plane goes
            plane.Flip = view.Dot(plane.AxisVector) > 0;
            var low = mesh.Bounds.Min * 1000;
            double at = low.Dot(plane.AxisVector) + s.AtMm, whole = mesh.Bounds.Size.Length * 1000;
            var solid = PolyMesh.FromMeshModel(mesh, 1000, Math.Max(1e-6, whole * 1e-7));
            // a face lying in the plane belongs to what stays behind it: the plane passes just in front of it
            if (solid.Vertices.Any(v => Math.Abs(v.Dot(plane.AxisVector) - at) < whole * 1e-6)) at += plane.Normal.Dot(plane.AxisVector) * whole * 1e-5;
            plane.Offset = at;
            var (cut, caps) = SectionView.Cut(solid, Affine.Identity, plane);
            if (cut.IsEmpty) return null;
            var look = LookOf(letter, cut.ToMeshModel(), mesh, view, up, false);
            look.Kind = "section";
            var (r, u) = HiddenLines.Axes(view, up);
            var (u0, v0, _, _) = Extent(mesh, view, up);
            var sides = new Dictionary<(int, int), int>();
            foreach (int f in caps)
            {
                var face = cut.Faces[f];
                look.Cut.Add(face.Select(i => (cut.Vertices[i].Dot(r) / 1000 - u0, cut.Vertices[i].Dot(u) / 1000 - v0)).ToArray());
                for (int i = 0; i < face.Length; i++)
                {
                    var key = (Math.Min(face[i], face[(i + 1) % face.Length]), Math.Max(face[i], face[(i + 1) % face.Length]));
                    sides[key] = sides.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            }

            foreach (var ((a, b), n) in sides.Where(k => k.Value == 1).Select(k => (k.Key, k.Value)))
            {
                Vec3 p = cut.Vertices[a] / 1000, q = cut.Vertices[b] / 1000;
                look.CutEdges.Add((p.Dot(r) - u0, p.Dot(u) - v0, q.Dot(r) - u0, q.Dot(u) - v0));
            }

            return look;
        }

        /// <summary>The cut's hatching: lines at 45°, <paramref name="pitch"/> apart, each as long as the material it crosses.</summary>
        private static IEnumerable<(double X1, double Y1, double X2, double Y2)> Hatch(IReadOnlyList<(double X, double Y)[]> cut, double pitch)
        {
            double h = Math.Sqrt(0.5);
            var rows = new Dictionary<long, List<(double From, double To)>>();
            var at = new List<double>();
            foreach (var face in cut)
            {
                var turned = face.Select(p => (U: (p.X + p.Y) * h, V: (p.Y - p.X) * h)).ToArray();
                double lo = turned.Min(p => p.V), hi = turned.Max(p => p.V);
                for (long k = (long)Math.Ceiling(lo / pitch); k * pitch < hi; k++)
                {
                    double v = k * pitch;
                    at.Clear();
                    for (int i = 0; i < turned.Length; i++)
                    {
                        var (a, b) = (turned[i], turned[(i + 1) % turned.Length]);
                        if (a.V <= v != b.V <= v) at.Add(a.U + (b.U - a.U) * (v - a.V) / (b.V - a.V));
                    }

                    at.Sort();
                    if (!rows.TryGetValue(k, out var row)) rows[k] = row = new List<(double, double)>();
                    for (int i = 0; i + 1 < at.Count; i += 2) row.Add((at[i], at[i + 1]));
                }
            }

            foreach (var kv in rows)
            {
                double v = kv.Key * pitch;
                kv.Value.Sort();
                for (int i = 0; i < kv.Value.Count;)
                {
                    var (from, to) = kv.Value[i++];
                    while (i < kv.Value.Count && kv.Value[i].From <= to + pitch * 1e-3) to = Math.Max(to, kv.Value[i++].To);
                    if (to - from > pitch * 1e-3) yield return ((from - v) * h, (from + v) * h, (to - v) * h, (to + v) * h);
                }
            }
        }

        /// <summary>The part of a line inside a circle, or null.</summary>
        private static (double X1, double Y1, double X2, double Y2)? Within(double x1, double y1, double x2, double y2, double cx, double cy, double r)
        {
            double dx = x2 - x1, dy = y2 - y1, fx = x1 - cx, fy = y1 - cy;
            double a = dx * dx + dy * dy, b = fx * dx + fy * dy, c = fx * fx + fy * fy - r * r;
            if (a <= 0) return null;
            double d = b * b - a * c;
            if (d <= 0) return null;
            d = Math.Sqrt(d);
            double from = Math.Max(0, (-b - d) / a), to = Math.Min(1, (-b + d) / a);
            return to > from ? (x1 + dx * from, y1 + dy * from, x1 + dx * to, y1 + dy * to) : ((double, double, double, double)?)null;
        }

        /// <summary>A look drawn with its lower left corner at (<paramref name="x"/>, <paramref name="y"/>), <paramref name="s"/> points a metre; a detail only what its circle holds.</summary>
        private static int DrawLook(VectorPlot plot, Look look, double x, double y, double s, List<(double X1, double Y1, double X2, double Y2)>? drawn = null)
        {
            var of = look.Of ?? look;
            double ox = look.Of == null ? 0 : look.Cx - look.R, oy = look.Of == null ? 0 : look.Cy - look.R;
            int lines = 0;
            void One((double X1, double Y1, double X2, double Y2) l, string cls, bool dashed, uint colour, double width)
            {
                if (look.Of != null)
                {
                    if (Within(l.X1, l.Y1, l.X2, l.Y2, look.Cx, look.Cy, look.R) is not { } inside) return;
                    l = inside;
                }

                var (x1, y1, x2, y2) = (x + (l.X1 - ox) * s, y - (l.Y1 - oy) * s, x + (l.X2 - ox) * s, y - (l.Y2 - oy) * s);
                plot.Line(x1, y1, x2, y2, cls + " " + look.Name, dashed, colour, width);
                if (cls != "hatch") drawn?.Add((x1, y1, x2, y2));
                lines++;
            }

            if (of.Cut.Count > 0)
            {
                // nearer lines on a small cut, so that it still reads as one
                double paper = Math.Sqrt(of.Area) * s, pitch = Math.Max(3, Math.Min(8.5, paper / 12)) / s;
                foreach (var l in Hatch(of.Cut, pitch)) One(l, "hatch", false, Grey, 0.5);
            }

            foreach (var l in of.Lines) One((l.X1, l.Y1, l.X2, l.Y2), l.Visible ? "visible" : "hidden", !l.Visible, l.Visible ? 0x1F2328 : Grey, 1);
            foreach (var l in of.CutEdges) One(l, "cut", false, 0x1F2328, 1.4);
            if (look.Of != null) plot.Circle(x + look.R * s, y - look.R * s, look.R * s, "detail " + look.Name, Dim, 0.7);
            return lines;
        }

        /// <summary>Where the plane of a section stands in the view it is seen edge-on in: the top view, the left view for a z section (the two without sizes on their sides).</summary>
        private static void CutLine(VectorPlot plot, SheetSection s, string letter, SheetView on, List<(double X1, double Y1, double X2, double Y2)> drawn)
        {
            bool upright = s.Axis == "x";
            double at = s.AtMm * on.PerMm;
            // an x plane is an upright line across the top view, a y plane lies across it; a z plane lies across the left view
            double c = upright ? on.X + at : on.Y + on.Height - at, a = upright ? on.Y - CutOver : on.X - CutOver, b = upright ? on.Y + on.Height + CutOver : on.X + on.Width + CutOver;
            void Along(double from, double to, double width)
            {
                if (upright) plot.Line(c, from, c, to, "cut-line " + letter, false, Dim, width);
                else plot.Line(from, c, to, c, "cut-line " + letter, false, Dim, width);
            }

            Along(a, a + 10, 1.6);
            Along(b - 10, b, 1.6);
            for (double p = a + 13; p < b - 13;)
            {
                double dash = Math.Min(p + 12, b - 13);
                Along(p, dash, 0.7);
                if (dash + 4 < b - 13) Along(dash + 3, dash + 4, 0.7);
                p = dash + 7;
            }

            drawn.Add(upright ? (c, a, c, b) : (a, c, b, c));
            // which way it looks on the sheet: an x section to the right, a y section up the top view, a z section down
            var (view, _) = Way(s);
            double way = upright ? view.X : s.Axis == "y" ? -view.Y : -view.Z;
            foreach (double end in new[] { a + 5, b - 5 })
            {
                double tail = c - way * 15, tip = c - way * 1.2;
                void Leg(double p1, double q1, double p2, double q2)   // p along the look, q along the plane
                {
                    if (upright) plot.Line(p1, q1, p2, q2, "cut-arrow " + letter, false, Dim, 1);
                    else plot.Line(q1, p1, q2, p2, "cut-arrow " + letter, false, Dim, 1);
                }

                Leg(tail, end, tip, end);
                Leg(tip, end, tip - way * 6, end - 1.8);
                Leg(tip, end, tip - way * 6, end + 1.8);
                Leg(tip - way * 6, end - 1.8, tip - way * 6, end + 1.8);
                double far = tail - way * 6;
                if (upright) plot.Text(far, end + 3.5, letter, 10, "middle", "cut-letter", Dim);
                else plot.Text(end, far + 3.5, letter, 10, "middle", "cut-letter", Dim);
            }
        }

        private readonly struct Room
        {
            public Room(double l, double t, double r, double b) => (L, T, R, B) = (l, t, r, b);

            public double L { get; }
            public double T { get; }
            public double R { get; }
            public double B { get; }

            public bool Meets(Room o) => L < o.R - 1e-6 && o.L < R - 1e-6 && T < o.B - 1e-6 && o.T < B - 1e-6;
        }

        /// <summary>The first free place of a box on the sheet: at <paramref name="row"/>'s height if one is given and it goes there, else the highest, then the leftmost.</summary>
        private static (double X, double Y)? Free(IReadOnlyList<Room> taken, Room sheet, double w, double h, double? row)
        {
            var xs = taken.Select(t => t.R + Clear).Append(sheet.L).Distinct().OrderBy(x => x).ToList();
            var ys = taken.Select(t => t.B + Clear).Append(sheet.T).Distinct().OrderBy(y => y).ToList();
            if (row is double at)
                foreach (double x in xs)
                    if (Fits(x, at)) return (x, at);
            foreach (double y in ys)
            foreach (double x in xs)
                if (Fits(x, y)) return (x, y);
            return null;

            bool Fits(double x, double y)
            {
                if (x < sheet.L - 1e-6 || y < sheet.T - 1e-6 || x + w > sheet.R + 1e-6 || y + h > sheet.B + 1e-6) return false;
                var box = new Room(x - Clear + 1e-3, y - Clear + 1e-3, x + w + Clear - 1e-3, y + h + Clear - 1e-3);
                foreach (var t in taken)
                    if (t.Meets(box)) return false;
                return true;
            }
        }

        /// <summary>The sheet of a part with what its setup asks for; what no longer meets the part is left out and named in <see cref="PartDrawing.LeftOut"/>.</summary>
        private static PartDrawing Sheet(string name, MeshModel mesh, string material, double massKg, SheetSetup setup, IReadOnlyList<DrawnHole> holes, int tilted, double scale, double startW, Kept kept)
        {
            var b = mesh.Bounds;
            double W = b.Max.X - b.Min.X, D = b.Max.Y - b.Min.Y, H = b.Max.Z - b.Min.Z;
            var mains = new Dictionary<string, Look>
            {
                ["front"] = LookOf("front", mesh, mesh, Front, Vec3.UnitZ, setup.Hidden, kept), ["left"] = LookOf("left", mesh, mesh, Left, Vec3.UnitZ, setup.Hidden, kept), ["top"] = LookOf("top", mesh, mesh, Top, Vec3.UnitY, setup.Hidden, kept)
            };
            var iso = LookOf("iso", mesh, mesh, Iso, Vec3.UnitZ, false, kept);
            var leftOut = new List<string>();
            var sections = new List<(SheetSection S, Look Look)>();
            for (int k = 0; k < setup.Sections.Count; k++)
            {
                string letter = SheetSetup.Letter(k);
                if (kept.Section(letter, mesh, setup.Sections[k]) is { } look) sections.Add((setup.Sections[k], look));
                else leftOut.Add(letter);
            }

            var details = new List<Look>();
            for (int k = 0; k < setup.Details.Count; k++)
            {
                var d = setup.Details[k];
                string letter = SheetSetup.Letter(setup.Sections.Count + k);
                var of = mains.TryGetValue(d.View, out var main) ? main : sections.Select(s => s.Look).FirstOrDefault(l => l.Name == d.View);
                if (of == null || !(d.RadiusMm > 0) || d.XMm + d.RadiusMm <= 0 || d.YMm + d.RadiusMm <= 0 || d.XMm - d.RadiusMm >= of.W * 1000 || d.YMm - d.RadiusMm >= of.H * 1000)
                {
                    leftOut.Add(letter);
                    continue;
                }

                double r = d.RadiusMm / 1000, own = d.Scale ?? 0;
                if (!(own > 0)) own = Math.Max(StandardScale(DetailSpan / (2 * r * PtPerM)), Scales.LastOrDefault(x => x > scale * (1 + 1e-9)) is var up && up > 0 ? up : scale);
                details.Add(new Look { Name = letter, Kind = "detail", Of = of, Cx = d.XMm / 1000, Cy = d.YMm / 1000, R = r, W = 2 * r, H = 2 * r, Scale = own });
            }

            PartDrawing? made = null;
            for (int i = Array.FindIndex(Sheets, x => x.W >= startW - 1); i < Sheets.Length && made == null; i++) made = Lay(Sheets[i].Name, Sheets[i].W, Sheets[i].H, scale, false);
            while (made == null)
            {
                // on the largest sheet the scales give way at last: the largest thing on the paper first
                var sheet = Sheets[Sheets.Length - 1];
                var widest = details.OrderByDescending(d => d.R * d.Scale).FirstOrDefault();
                bool part = widest == null || Math.Max(W + D, H + D) * scale >= 2 * widest.R * widest.Scale;
                double now = part ? scale : widest!.Scale, less = Scales.FirstOrDefault(x => x < now * (1 - 1e-9));
                if (less > 0 && part) scale = less;
                else if (less > 0) widest!.Scale = less;
                made = Lay(sheet.Name, sheet.W, sheet.H, scale, !(less > 0));
            }

            made.LeftOut = leftOut;
            return made;

            PartDrawing? Lay(string sheetName, double sheetW, double sheetH, double main, bool anyhow)
            {
                double s = main * PtPerM, x0 = Border + 2 * Gap, y0 = Border + 2 * Gap;
                int rows = holes.Count == 0 ? 0 : holes.Count + 1 + (tilted > 0 ? 1 : 0), tables = Math.Min(3, (rows + TableRows(sheetH) - 1) / TableRows(sheetH));
                double lx = x0 + W * s + 2 * Gap, ty = y0 + H * s + 2 * Gap, over = CutOver + 4;
                bool across = sections.Any(x => x.S.Axis == "x"), level = sections.Any(x => x.S.Axis != "x" && x.S.Axis != "z"), flat = sections.Any(x => x.S.Axis == "z");
                var sheet = new Room(Border + 10, Border + 10, sheetW - Border - 10, sheetH - Border - 10);
                var taken = new List<Room>
                {
                    new Room(x0 - 2 * Gap + 12, y0 - 40, x0 + W * s, y0 + H * s), new Room(lx - (flat ? over : 0), y0 - 40, lx + D * s + (flat ? over : 0), y0 + H * s),
                    new Room(x0 - over, ty - (across ? over : 0), x0 + W * s + (level ? over : 0), ty + D * s + (across ? over : 12)),
                    new Room(sheetW - Border - 230, sheetH - Border - 22 - 5 * 15, sheetW, sheetH)   // the title block
                };
                if (taken.Take(3).Any(t => t.R > sheet.R || t.B > sheet.B || t.Meets(taken[3])) && !anyhow) return null;
                if (tables > 0) taken.Add(new Room(sheetW - Border - 10 - tables * (TableW + 6), 0, sheetW, TableTop + TableRow * Math.Min(rows, TableRows(sheetH)) - 6));
                if (tables > 0 && taken.Take(3).Any(t => t.Meets(taken[4])) && !anyhow) return null;
                var spots = new List<(Look Look, double X, double Y, double S)>();
                foreach (var (section, look) in sections)
                {
                    // beside the view it is like: on the front view's row, or on the top view's
                    double w = Math.Max(look.W * s, 30), h = look.H * s + TitleH;
                    if (Free(taken, sheet, w, h, (section.Axis == "z" ? ty : y0) - TitleH) is not { } at)
                    {
                        if (!anyhow) return null;
                        if (!leftOut.Contains(look.Name)) leftOut.Add(look.Name);
                        continue;
                    }

                    taken.Add(new Room(at.X, at.Y, at.X + w, at.Y + h));
                    spots.Add((look, at.X + (w - look.W * s) / 2, at.Y + h, s));
                }

                foreach (var look in details)
                {
                    double ds = look.Scale * PtPerM, w = Math.Max(look.W * ds, 48), h = look.H * ds + TitleH;
                    if (Free(taken, sheet, w, h, null) is not { } at)
                    {
                        if (!anyhow) return null;
                        if (!leftOut.Contains(look.Name)) leftOut.Add(look.Name);
                        continue;
                    }

                    taken.Add(new Room(at.X, at.Y, at.X + w, at.Y + h));
                    spots.Add((look, at.X + (w - look.W * ds) / 2, at.Y + h, ds));
                }

                // the isometric view in the largest room left, no larger than the part's own scale and no smaller than a third of it
                (double X, double Y, double S)? iv = null;
                double most = s, least = Math.Max(0.35 * s, 60 / Math.Max(Math.Min(iso.W, iso.H), 1e-9));
                for (double si = most; si >= Math.Min(least, most) * 0.999 && iv == null; si *= 0.9)
                    if (Free(taken, sheet, iso.W * si, iso.H * si, null) is { } at) iv = (at.X, at.Y + iso.H * si, si);
                if (iv == null && !anyhow) return null;

                var plot = new VectorPlot(sheetW, sheetH);
                var d = new PartDrawing { Plot = plot, SheetName = sheetName, Scale = main, WidthMm = W * 1000, DepthMm = D * 1000, HeightMm = H * 1000, Holes = holes, TiltedHoles = tilted };
                var views = new List<SheetView>();
                var drawn = new List<(double X1, double Y1, double X2, double Y2)>();
                foreach (var (look, x, y) in new[] { (mains["front"], x0, y0 + H * s), (mains["left"], lx, y0 + H * s), (mains["top"], x0, ty + D * s) })
                {
                    d.Lines += DrawLook(plot, look, x, y, s, drawn);
                    views.Add(new SheetView { Name = look.Name, X = x, Y = y - look.H * s, Width = look.W * s, Height = look.H * s, Scale = main });
                }

                foreach (var (section, look) in sections.Where(x => spots.Any(p => p.Look == x.Look))) CutLine(plot, section, look.Name, views[section.Axis == "z" ? 1 : 2], drawn);
                Dimension(plot, x0, y0, x0 + W * s, y0, true, -1, 16, W * 1000);
                Dimension(plot, x0, y0, x0, y0 + H * s, false, -1, 16, H * 1000);
                Dimension(plot, lx, y0, lx + D * s, y0, true, -1, 16, D * 1000);
                foreach (var (look, x, y, ls) in spots)
                {
                    d.Lines += DrawLook(plot, look, x, y, ls, look.Of == null ? drawn : null);
                    double own = look.Of == null ? main : look.Scale;
                    var place = new SheetView
                    {
                        Name = look.Name, Kind = look.Kind, X = x, Y = y - look.H * ls, Width = look.W * ls, Height = look.H * ls, Scale = own, AreaMm2 = look.Area * 1e6,
                        FromX = look.Of == null ? 0 : (look.Cx - look.R) * 1000, FromY = look.Of == null ? 0 : (look.Cy - look.R) * 1000
                    };
                    views.Add(place);
                    plot.Text(place.X + place.Width / 2, place.Y - 7, look.Kind == "section" ? look.Name + "–" + look.Name : look.Name + " (" + ScaleText(own) + ")", 10, "middle", look.Kind + "-title");
                }

                foreach (var look in details.Where(d => spots.Any(p => p.Look == d) && views.Any(v => v.Name == d.Of!.Name)))
                {
                    // the circle where it was taken from, its letter outside it
                    var on = views.First(v => v.Name == look.Of!.Name);
                    double cx = on.X + look.Cx * 1000 * on.PerMm, cy = on.Y + on.Height - look.Cy * 1000 * on.PerMm, r = look.R * 1000 * on.PerMm;
                    plot.Circle(cx, cy, r, "detail-circle " + look.Name, Dim, 0.7);
                    double side = cx > on.X + on.Width / 2 ? 1 : -1, h = Math.Sqrt(0.5);
                    plot.Text(cx + side * (h * r + 3), cy - h * r - 2, look.Name, 10, side > 0 ? "start" : "end", "detail-letter", Dim);
                    drawn.Add((cx + side * (h * r + 3), cy - h * r - 5, cx + side * (h * r + 10), cy - h * r - 5));
                }

                foreach (var v in views.Take(3)) MarkHoles(plot, holes.Where(h => h.View == v.Name), v.X, v.Y + v.Height, s, drawn);
                foreach (var (look, x, y, ls) in spots.Where(p => p.Look.Of != null))
                {
                    // the holes wholly in the circle, by their names again
                    foreach (var h in holes.Where(h => h.View == look.Of!.Name && Math.Sqrt(Math.Pow(h.XMm / 1000 - look.Cx, 2) + Math.Pow(h.YMm / 1000 - look.Cy, 2)) + h.DiameterMm / 2000 < look.R))
                    {
                        double cx = x + (h.XMm / 1000 - look.Cx + look.R) * ls, cy = y - (h.YMm / 1000 - look.Cy + look.R) * ls, r = h.DiameterMm / 2000 * ls;
                        plot.Line(cx - r - 3, cy, cx + r + 3, cy, "hole-axis " + look.Name, false, Dim, 0.7);
                        plot.Line(cx, cy - r - 3, cx, cy + r + 3, "hole-axis " + look.Name, false, Dim, 0.7);
                        plot.Text(cx + 2, cy - 3, h.Name, 7, "start", "hole-name", Dim);
                    }
                }

                if (holes.Count > 0) HoleTable(plot, holes, tilted, tables);
                if (iv is { } i)
                {
                    d.Lines += DrawLook(plot, iso, i.X, i.Y, i.S);
                    views.Add(new SheetView { Name = "iso", X = i.X, Y = i.Y - iso.H * i.S, Width = iso.W * i.S, Height = iso.H * i.S, Scale = i.S / PtPerM });
                }

                d.Views = views;
                Titles(plot, name, material, massKg, main);
                return d;
            }
        }
    }
}
