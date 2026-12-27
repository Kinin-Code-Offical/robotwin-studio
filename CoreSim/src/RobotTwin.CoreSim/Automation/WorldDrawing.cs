using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [belge-goruntu-kalan] Technical drawings of a world's parts on an A4 sheet (landscape, mm): a part in three views by
    /// the first-angle method (ISO 5456-2: front; its top view below it, its left view to its right) and an isometric view,
    /// its hidden lines dashed, its overall sizes dimensioned, at a standard scale (ISO 5455), with a title block; an
    /// assembly as an exploded isometric view, each part's item number in a balloon, and its parts list (item, name,
    /// quantity, material, mass). The lines come from <see cref="HiddenLines"/>.
    /// </summary>
    public static partial class WorldDrawing
    {
        public const double SheetW = 841.89, SheetH = 595.28;   // A4 landscape, points
        private const double WideW = 1190.55, WideH = 841.89;   // A3 landscape: more holes than A4 has rows for
        private const double PtPerM = 72 / 0.0254, Border = 14, Gap = 34;
        private const uint Dim = 0x0969DA, Grey = 0x57606A;

        private static readonly double[] Scales = { 1000, 500, 200, 100, 50, 20, 10, 5, 2, 1, 0.5, 0.2, 0.1, 0.05, 0.02, 0.01, 0.005, 0.002, 0.001 };

        public static readonly Vec3 Front = new Vec3(0, 1, 0), Top = new Vec3(0, 0, -1), Left = new Vec3(1, 0, 0), Iso = new Vec3(-1, 1, -1).Normalized();

        /// <summary>The object's surface in its own frame (metres): its mesh, else the shape the physics gives it.</summary>
        public static MeshModel? SurfaceOf(WorldObject o, IWorldGeometry geometry)
        {
            if (o.Kind == WorldObjectKind.Empty) return null;
            WorldBodyGeometry g;
            try
            {
                g = geometry.GeometryOf(o);
            }
            catch (Exception)
            {
                return null;
            }

            if (geometry.MeshOf(o) is { TriangleCount: > 0 } mesh) return mesh;
            if (g.Mesh is { TriangleCount: > 0 } own) return own;
            if ((g.Max - g.Min).Length <= 1e-6) return null;
            if (g.Hull is { Count: >= 4 } hull)
            {
                var h = ConvexHull.Compute(hull);
                if (!h.IsDegenerate)
                {
                    var m = new MeshModel();
                    foreach (var v in h.Vertices) m.Vertices.Add(v);
                    m.Indices.AddRange(h.Indices);
                    return m;
                }
            }

            return g.Shape switch
            {
                "cylinder-z" or "cylinder" => Cylinder(g.Min, g.Max, 2),
                "cylinder-y" => Cylinder(g.Min, g.Max, 1),
                "sphere" => Sphere(g.Min, g.Max),
                _ => Box(g.Min, g.Max)
            };
        }

        public static MeshModel Box(Vec3 a, Vec3 b)
        {
            var m = new MeshModel();
            for (int i = 0; i < 8; i++) m.Vertices.Add(new Vec3((i & 1) == 0 ? a.X : b.X, (i & 2) == 0 ? a.Y : b.Y, (i & 4) == 0 ? a.Z : b.Z));
            int[] q = { 0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5 };   // −z, +z, −y, +y, −x, +x, outward
            for (int f = 0; f < 6; f++)
            {
                m.AddTriangle(q[4 * f], q[4 * f + 1], q[4 * f + 2]);
                m.AddTriangle(q[4 * f], q[4 * f + 2], q[4 * f + 3]);
            }

            return m;
        }

        /// <summary>A cylinder filling the box from <paramref name="a"/> to <paramref name="b"/> along axis 1 (y) or 2 (z).</summary>
        public static MeshModel Cylinder(Vec3 a, Vec3 b, int axis, int segments = 72)
        {
            var m = new MeshModel();
            var c = (a + b) / 2;
            double r = axis == 2 ? (b.X - a.X) / 2 : (b.X - a.X) / 2, lo = axis == 2 ? a.Z : a.Y, hi = axis == 2 ? b.Z : b.Y;
            double rz = axis == 2 ? (b.Y - a.Y) / 2 : (b.Z - a.Z) / 2;
            Vec3 P(double t, double s) => axis == 2 ? new Vec3(c.X + r * Math.Cos(t), c.Y + rz * Math.Sin(t), s) : new Vec3(c.X + r * Math.Cos(t), s, c.Z + rz * Math.Sin(t));
            for (int i = 0; i < segments; i++)
            {
                double t = 2 * Math.PI * i / segments;
                m.Vertices.Add(P(t, lo));
                m.Vertices.Add(P(t, hi));
            }

            int cl = m.AddVertex(axis == 2 ? new Vec3(c.X, c.Y, lo) : new Vec3(c.X, lo, c.Z)), ch = m.AddVertex(axis == 2 ? new Vec3(c.X, c.Y, hi) : new Vec3(c.X, hi, c.Z));
            bool flip = axis == 1;   // (x, z) turns the other way about +y
            for (int i = 0; i < segments; i++)
            {
                int j = (i + 1) % segments, a0 = 2 * i, a1 = 2 * i + 1, b0 = 2 * j, b1 = 2 * j + 1;
                if (!flip)
                {
                    m.AddTriangle(a0, b0, b1);
                    m.AddTriangle(a0, b1, a1);
                    m.AddTriangle(cl, b0, a0);
                    m.AddTriangle(ch, a1, b1);
                }
                else
                {
                    m.AddTriangle(a0, b1, b0);
                    m.AddTriangle(a0, a1, b1);
                    m.AddTriangle(cl, a0, b0);
                    m.AddTriangle(ch, b1, a1);
                }
            }

            return m;
        }

        public static MeshModel Sphere(Vec3 a, Vec3 b, int segments = 48, int rings = 24)
        {
            var m = new MeshModel();
            var c = (a + b) / 2;
            var r = (b - a) / 2;
            for (int j = 0; j <= rings; j++)
            {
                double phi = Math.PI * j / rings;
                for (int i = 0; i < segments; i++)
                {
                    double t = 2 * Math.PI * i / segments;
                    m.Vertices.Add(new Vec3(c.X + r.X * Math.Sin(phi) * Math.Cos(t), c.Y + r.Y * Math.Sin(phi) * Math.Sin(t), c.Z + r.Z * Math.Cos(phi)));
                }
            }

            for (int j = 0; j < rings; j++)
            for (int i = 0; i < segments; i++)
            {
                int i2 = (i + 1) % segments, p = j * segments + i, q = j * segments + i2, s = (j + 1) * segments + i, u = (j + 1) * segments + i2;
                if (j > 0) m.AddTriangle(p, s, q);
                if (j < rings - 1) m.AddTriangle(q, s, u);
            }

            return m;
        }

        /// <summary>The scale on the sheet: the largest standard one (ISO 5455) not above <paramref name="fit"/> (sheet length / true length).</summary>
        public static double StandardScale(double fit) => Scales.FirstOrDefault(s => s <= fit * (1 + 1e-9)) is var s && s > 0 ? s : Scales[Scales.Length - 1];

        public static string ScaleText(double s) => s >= 1 ? N(s) + ":1" : "1:" + N(1 / s);

        private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static (double U0, double V0, double U1, double V1) Extent(MeshModel mesh, Vec3 view, Vec3 up)
        {
            var (r, u) = HiddenLines.Axes(view, up);
            double u0 = double.MaxValue, v0 = double.MaxValue, u1 = double.MinValue, v1 = double.MinValue;
            foreach (var p in mesh.Vertices)
            {
                double x = p.Dot(r), y = p.Dot(u);
                u0 = Math.Min(u0, x);
                u1 = Math.Max(u1, x);
                v0 = Math.Min(v0, y);
                v1 = Math.Max(v1, y);
            }

            return (u0, v0, u1, v1);
        }

        /// <summary>A view's lines on the sheet: the view's middle at (<paramref name="cx"/>, <paramref name="cy"/>), <paramref name="s"/> points a metre.</summary>
        private static int DrawView(VectorPlot plot, MeshModel mesh, Vec3 view, Vec3 up, double cx, double cy, double s, bool hidden, string name, List<(double X1, double Y1, double X2, double Y2)>? drawn = null, Kept? kept = null)
        {
            var (u0, v0, u1, v1) = Extent(mesh, view, up);
            double um = (u0 + u1) / 2, vm = (v0 + v1) / 2;
            var lines = kept?.Lines(mesh, view, up, hidden) ?? HiddenLines.Project(mesh, view, up, 30, hidden);
            foreach (var l in lines)
            {
                var (x1, y1, x2, y2) = (cx + (l.U1 - um) * s, cy - (l.V1 - vm) * s, cx + (l.U2 - um) * s, cy - (l.V2 - vm) * s);
                plot.Line(x1, y1, x2, y2, (l.Visible ? "visible " : "hidden ") + name, !l.Visible, l.Visible ? 0x1F2328 : Grey);
                drawn?.Add((x1, y1, x2, y2));
            }

            return lines.Count;
        }

        /// <summary>A dimension between two points on the sheet, its line <paramref name="offset"/> away on the side given (+1 / −1).</summary>
        private static void Dimension(VectorPlot plot, double x1, double y1, double x2, double y2, bool horizontal, double side, double offset, double valueMm)
        {
            const double gap = 2, over = 3, arrow = 6;
            string text = N(Math.Round(valueMm, 2));
            if (horizontal)
            {
                double y = (side < 0 ? Math.Min(y1, y2) : Math.Max(y1, y2)) + side * offset;
                plot.Line(x1, y1 + side * gap, x1, y + side * over, "dim", false, Dim);
                plot.Line(x2, y2 + side * gap, x2, y + side * over, "dim", false, Dim);
                plot.Line(x1, y, x2, y, "dim", false, Dim);
                Arrow(plot, x1, y, 1, 0, arrow);
                Arrow(plot, x2, y, -1, 0, arrow);
                plot.Text((x1 + x2) / 2, y - 3, text, 8, "middle", "dim-value", Dim);
            }
            else
            {
                double x = (side < 0 ? Math.Min(x1, x2) : Math.Max(x1, x2)) + side * offset;
                plot.Line(x1 + side * gap, y1, x + side * over, y1, "dim", false, Dim);
                plot.Line(x2 + side * gap, y2, x + side * over, y2, "dim", false, Dim);
                plot.Line(x, y1, x, y2, "dim", false, Dim);
                Arrow(plot, x, y1, 0, Math.Sign(y2 - y1), arrow);
                Arrow(plot, x, y2, 0, Math.Sign(y1 - y2), arrow);
                plot.Text(x - 3 * Math.Sign(-side) + (side < 0 ? -1 : 1), (y1 + y2) / 2 + 3, text, 8, side < 0 ? "end" : "start", "dim-value", Dim);
            }
        }

        /// <summary>An arrowhead at (x, y) pointing along (dx, dy) into the dimension line's end.</summary>
        private static void Arrow(VectorPlot plot, double x, double y, double dx, double dy, double len)
        {
            // pointing back toward the end: the tip at (x, y), its wings along the line
            double c = Math.Cos(Math.PI / 12), s = Math.Sin(Math.PI / 12);
            plot.Line(x, y, x + len * (dx * c - dy * s), y + len * (dy * c + dx * s), "dim", false, Dim);
            plot.Line(x, y, x + len * (dx * c + dy * s), y + len * (dy * c - dx * s), "dim", false, Dim);
        }

        private static void Frame(VectorPlot plot, string title, IReadOnlyList<(string Label, string Value)> rows)
        {
            plot.Rect(Border, Border, plot.Width - 2 * Border, plot.Height - 2 * Border, "frame");
            double w = 230, rowH = 15, h = 22 + rows.Count * rowH, x = plot.Width - Border - w, y = plot.Height - Border - h;
            plot.Rect(x, y, w, h, "title-block");
            plot.Text(x + 6, y + 16, title, 11, "start", "title");
            plot.Line(x, y + 22, x + w, y + 22, "title-block");
            for (int i = 0; i < rows.Count; i++)
            {
                double ry = y + 22 + i * rowH;
                if (i > 0) plot.Line(x, ry, x + w, ry, "title-block");
                plot.Text(x + 6, ry + 11, rows[i].Label, 7, "start", "title-label", Grey);
                plot.Text(x + 70, ry + 11, rows[i].Value, 8, "start", "title-value");
            }
        }

        public sealed class PartDrawing
        {
            public VectorPlot Plot { get; set; } = new VectorPlot(SheetW, SheetH);
            public double Scale { get; set; }
            public double WidthMm { get; set; }
            public double DepthMm { get; set; }
            public double HeightMm { get; set; }
            public int Lines { get; set; }

            /// <summary>[teknik-resim] The holes a view looks straight into, as the sheet's table lists them.</summary>
            public IReadOnlyList<DrawnHole> Holes { get; set; } = Array.Empty<DrawnHole>();

            /// <summary>Holes no view looks straight into.</summary>
            public int TiltedHoles { get; set; }

            /// <summary>[kesit-gorunus] A4 … A0, landscape.</summary>
            public string SheetName { get; set; } = "A4";

            /// <summary>Where each view, section and detail stands.</summary>
            public IReadOnlyList<SheetView> Views { get; set; } = Array.Empty<SheetView>();

            /// <summary>The letters of the sections and details asked for that do not meet the part.</summary>
            public IReadOnlyList<string> LeftOut { get; set; } = Array.Empty<string>();
        }

        /// <summary>One part on a sheet: front, top, left and isometric views at a standard scale, its sizes, its title block.</summary>
        public static PartDrawing Part(WorldObject o, IWorldGeometry geometry, SheetSetup? setup = null) =>
            Part(o.Name, SurfaceOf(o, geometry) ?? throw new ArgumentException("'" + o.Name + "' has no surface to draw"),
                o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model ? o.Material : "-",
                o.MassKg ?? geometry.GeometryOf(o).MassKg, setup);

        /// <summary>[teknik-resim] The sheet of a part given by its surface (metres); its material by the library's name, "-" for none.</summary>
        public static PartDrawing Part(string name, MeshModel mesh, string material, double massKg, SheetSetup? setup = null) => Part(name, mesh, material, massKg, setup, new Kept());

        internal static PartDrawing Part(string name, MeshModel mesh, string material, double massKg, SheetSetup? setup, Kept kept)
        {
            bool hidden = setup?.Hidden ?? true;
            var b = mesh.Bounds;
            var (holes, tilted) = kept.HolesIn(mesh);
            // the holes' table stands on the right, over the title block
            int rows = holes.Count == 0 ? 0 : holes.Count + 1 + (tilted > 0 ? 1 : 0);
            bool wide = rows > TableRows(SheetH);
            double sheetW = wide ? WideW : SheetW, sheetH = wide ? WideH : SheetH;
            int tables = Math.Min(3, (rows + TableRows(sheetH) - 1) / TableRows(sheetH));
            double tableW = tables * (TableW + 6);
            double W = b.Max.X - b.Min.X, D = b.Max.Y - b.Min.Y, H = b.Max.Z - b.Min.Z;
            double x0 = Border + 2 * Gap, y0 = Border + 2 * Gap;   // room for the dimensions on the left and above
            double areaW = sheetW - x0 - Border - 10 - 2 * Gap - tableW, areaH = sheetH - y0 - Border - 10 - 2 * Gap;
            double fit = Math.Min(areaW / Math.Max(W + D, 1e-9), areaH / Math.Max(H + D, 1e-9)) / PtPerM;
            double scale = StandardScale(fit), s = scale * PtPerM;
            if (setup != null && setup.Sections.Count + setup.Details.Count > 0) return Sheet(name, mesh, material, massKg, setup, holes, tilted, scale, sheetW, kept);
            var plot = new VectorPlot(sheetW, sheetH);
            var d = new PartDrawing { Plot = plot, SheetName = wide ? "A3" : "A4", Scale = scale, WidthMm = W * 1000, DepthMm = D * 1000, HeightMm = H * 1000, Holes = holes, TiltedHoles = tilted };

            // first angle: front; its top view below; its left view to its right
            double fx = x0 + W * s / 2, fy = y0 + H * s / 2;
            double lx = x0 + W * s + Gap * 2 + D * s / 2, ty = y0 + H * s + Gap * 2 + D * s / 2;
            var drawn = new List<(double X1, double Y1, double X2, double Y2)>();
            var views = new List<SheetView>
            {
                new SheetView { Name = "front", X = x0, Y = y0, Width = W * s, Height = H * s, Scale = scale }, new SheetView { Name = "left", X = lx - D * s / 2, Y = y0, Width = D * s, Height = H * s, Scale = scale },
                new SheetView { Name = "top", X = x0, Y = ty - D * s / 2, Width = W * s, Height = D * s, Scale = scale }
            };
            d.Views = views;
            d.Lines += DrawView(plot, mesh, Front, Vec3.UnitZ, fx, fy, s, hidden, "front", drawn, kept);
            d.Lines += DrawView(plot, mesh, Left, Vec3.UnitZ, lx, fy, s, hidden, "left", drawn, kept);
            d.Lines += DrawView(plot, mesh, Top, Vec3.UnitY, fx, ty, s, hidden, "top", drawn, kept);
            Dimension(plot, x0, y0, x0 + W * s, y0, true, -1, 16, W * 1000);
            Dimension(plot, x0, y0, x0, y0 + H * s, false, -1, 16, H * 1000);
            Dimension(plot, lx - D * s / 2, y0, lx + D * s / 2, y0, true, -1, 16, D * 1000);
            MarkHoles(plot, holes.Where(h => h.View == "front"), fx - W * s / 2, fy + H * s / 2, s, drawn);
            MarkHoles(plot, holes.Where(h => h.View == "left"), lx - D * s / 2, fy + H * s / 2, s, drawn);
            MarkHoles(plot, holes.Where(h => h.View == "top"), fx - W * s / 2, ty + D * s / 2, s, drawn);
            if (holes.Count > 0) HoleTable(plot, holes, tilted, tables);

            // the isometric view in what is left on the right, above the title block: not to scale
            var (iu0, iv0, iu1, iv1) = Extent(mesh, Iso, Vec3.UnitZ);
            // below the left view and beside the top view, or else to the right of the left view: the larger room
            double bottom = sheetH - Border - 110, right = sheetW - Border - 10 - tableW;
            var below = (L: x0 + W * s + Gap, T: y0 + H * s + Gap, R: right, B: bottom);
            var beside = (L: lx + D * s / 2 + Gap, T: y0, R: right, B: bottom);
            double Room((double L, double T, double R, double B) r) => Math.Min(r.R - r.L, r.B - r.T);
            var room = Room(below) >= Room(beside) ? below : beside;
            double isoLeft = room.L, isoW = room.R - room.L, isoTop = room.T, isoH = room.B - room.T;
            if (isoW > 60 && isoH > 60)
            {
                double si = Math.Min(isoW / Math.Max(iu1 - iu0, 1e-9), isoH / Math.Max(iv1 - iv0, 1e-9)) * 0.9;
                d.Lines += DrawView(plot, mesh, Iso, Vec3.UnitZ, isoLeft + isoW / 2, isoTop + isoH / 2, si, false, "iso", null, kept);
                views.Add(new SheetView
                {
                    Name = "iso", X = isoLeft + isoW / 2 - (iu1 - iu0) * si / 2, Y = isoTop + isoH / 2 - (iv1 - iv0) * si / 2, Width = (iu1 - iu0) * si, Height = (iv1 - iv0) * si, Scale = si / PtPerM
                });
            }

            Titles(plot, name, material, massKg, scale);
            return d;
        }

        private static void Titles(VectorPlot plot, string name, string material, double massKg, double scale) => Frame(plot, name, new[]
        {
            ("Material", material == "-" ? material : CatalogueEnglish.Of(material)),   // [cizim-malzeme] the sheet is in English
            ("Mass", N(Math.Round(massKg * 1000, 2)) + " g"),
            ("Scale", ScaleText(scale)),
            ("Units", "mm"),
            ("Projection", "ISO 5456-2 first angle")
        });

        public sealed class BomItem
        {
            public int Item { get; set; }
            public string Name { get; set; } = "";
            public int Quantity { get; set; }
            public string Material { get; set; } = "";
            public double MassKg { get; set; }
            public List<string> Objects { get; } = new List<string>();
        }

        public sealed class AssemblyDrawing
        {
            public VectorPlot Plot { get; set; } = new VectorPlot(SheetW, SheetH);
            public List<BomItem> Items { get; } = new List<BomItem>();
            public int Lines { get; set; }
        }

        /// <summary>What makes two objects the same part in the list: their part, shape, size, material and mesh.</summary>
        private static string Signature(WorldObject o) =>
            string.Join("|", o.Kind, o.PartId ?? "", o.Shape, N(o.SizeX * 1e4), N(o.SizeY * 1e4), N(o.SizeZ * 1e4), o.Material, o.Mesh?.Positions?.Length ?? 0, o.Mesh?.Positions?.GetHashCode() ?? 0);

        /// <summary>
        /// The objects as an exploded isometric view (each moved by its offset), a balloon with its item number on each, and
        /// the parts list: one item for each kind of part, with how many there are.
        /// </summary>
        public static AssemblyDrawing Assembly(string title, IReadOnlyList<WorldObject> objects, IWorldGeometry geometry, IReadOnlyDictionary<string, Vec3> offsets, bool hidden = false)
        {
            var a = new AssemblyDrawing();
            var plot = a.Plot;
            var placed = new List<(WorldObject O, MeshModel Mesh)>();
            foreach (var o in objects)
            {
                if (SurfaceOf(o, geometry) is not { } local) continue;
                var at = o.Pose.Position + (offsets.TryGetValue(o.Id, out var off) ? off : Vec3.Zero);
                placed.Add((o, VisualMeshes.Placed(local, at, o.Pose.Orientation)));
            }

            foreach (var group in placed.GroupBy(x => Signature(x.O)))
            {
                var first = group.First().O;
                var item = new BomItem
                {
                    Item = a.Items.Count + 1, Name = first.Name, Quantity = group.Count(),
                    Material = first.Kind == WorldObjectKind.Body || first.Kind == WorldObjectKind.Model ? first.Material : "-",
                    MassKg = first.MassKg ?? geometry.GeometryOf(first).MassKg
                };
                item.Objects.AddRange(group.Select(x => x.O.Id));
                a.Items.Add(item);
            }

            // the parts list on the right, the view in the rest
            const double tableW = 300, rowH = 15;
            double tx = SheetW - Border - 10 - tableW, ty = Border + 10;
            string[] heads = { "Item", "Name", "Qty", "Material", "Mass (g)" };
            double[] cols = { 0, 34, 170, 200, 260 };
            plot.Rect(tx, ty, tableW, rowH * (a.Items.Count + 1), "bom");
            for (int c = 0; c < heads.Length; c++)
            {
                if (c > 0) plot.Line(tx + cols[c], ty, tx + cols[c], ty + rowH * (a.Items.Count + 1), "bom");
                plot.Text(tx + cols[c] + 4, ty + 11, heads[c], 7, "start", "bom-head", Grey);
            }

            foreach (var it in a.Items)
            {
                double ry = ty + rowH * it.Item;
                plot.Line(tx, ry, tx + tableW, ry, "bom");
                string[] cells = { it.Item.ToString(CultureInfo.InvariantCulture), it.Name, it.Quantity.ToString(CultureInfo.InvariantCulture), CatalogueEnglish.Of(it.Material), N(Math.Round(it.MassKg * 1000, 1)) };
                for (int c = 0; c < cells.Length; c++) plot.Text(tx + cols[c] + 4, ry + 11, cells[c], 8, "start", "bom-cell");
            }

            if (placed.Count > 0)
            {
                var all = new MeshModel();
                foreach (var (_, m) in placed)
                {
                    int baseIndex = all.Vertices.Count;
                    all.Vertices.AddRange(m.Vertices);
                    all.Indices.AddRange(m.Indices.Select(i => i + baseIndex));
                }

                var (u0, v0, u1, v1) = Extent(all, Iso, Vec3.UnitZ);
                double left = Border + 50, right = tx - 50, top = Border + 50, bottom = SheetH - Border - 110;
                double s = Math.Min((right - left) / Math.Max(u1 - u0, 1e-9), (bottom - top) / Math.Max(v1 - v0, 1e-9));
                double cx = (left + right) / 2, cy = (top + bottom) / 2, um = (u0 + u1) / 2, vm = (v0 + v1) / 2;
                a.Lines = DrawView(plot, all, Iso, Vec3.UnitZ, cx, cy, s, hidden, "iso");

                // balloons: from each item's first part, outward from the middle of the view
                var (r, up) = HiddenLines.Axes(Iso, Vec3.UnitZ);
                foreach (var it in a.Items)
                {
                    var mesh = placed.First(x => x.O.Id == it.Objects[0]).Mesh;
                    var mb = mesh.Bounds;
                    var mid = (mb.Min + mb.Max) / 2;
                    double px = cx + (mid.Dot(r) - um) * s, py = cy - (mid.Dot(up) - vm) * s;
                    double dx = px - cx, dy = py - cy, len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 1e-6)
                    {
                        dx = 1;
                        dy = -1;
                        len = Math.Sqrt(2);
                    }

                    // the balloon just outside the view, on the line from its middle through the part
                    double ex0 = cx - (um - u0) * s - 24, ex1 = cx + (u1 - um) * s + 24, ey0 = cy - (v1 - vm) * s - 24, ey1 = cy + (vm - v0) * s + 24;
                    double ux = dx / len, uy = dy / len, t = double.MaxValue;
                    if (ux > 1e-9) t = Math.Min(t, (ex1 - px) / ux);
                    if (ux < -1e-9) t = Math.Min(t, (ex0 - px) / ux);
                    if (uy > 1e-9) t = Math.Min(t, (ey1 - py) / uy);
                    if (uy < -1e-9) t = Math.Min(t, (ey0 - py) / uy);
                    t = Math.Max(t, 20);
                    double bx = px + ux * t, by = py + uy * t;
                    plot.Line(px, py, bx - dx / len * 9, by - dy / len * 9, "leader");
                    plot.Circle(px, py, 1.2, "leader");
                    plot.Circle(bx, by, 9, "balloon");
                    plot.Text(bx, by + 3.5, it.Item.ToString(CultureInfo.InvariantCulture), 9, "middle", "balloon-number");
                }
            }

            Frame(plot, title, new[] { ("Parts", a.Items.Sum(x => x.Quantity).ToString(CultureInfo.InvariantCulture)), ("Units", "mm"), ("View", "isometric, exploded") });
            return a;
        }
    }
}
