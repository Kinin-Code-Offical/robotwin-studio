using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>[kicad-in] Where a footprint stands on a KiCad board.</summary>
    public sealed class KiCadPlacement
    {
        public string RefDes { get; set; } = string.Empty;
        public string Footprint { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }

        /// <summary>Degrees, as this board's components count them (the bottom side's extra half turn taken off).</summary>
        public double Rotation { get; set; }

        public CopperLayer Side { get; set; } = CopperLayer.Top;

        /// <summary>[kart-donus] Locked in place.</summary>
        public bool Locked { get; set; }

        /// <summary>[group] The group it belongs to, or null.</summary>
        public string? Group { get; set; }

        /// <summary>[kart-donus] Each pad's net, by the pad's name (pads on no net left out).</summary>
        public Dictionary<string, string> PadNets { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>[kart-donus] What a <c>.kicad_pcb</c> says the board is made of; null where it says nothing.</summary>
    public sealed class KiCadStackup
    {
        public double? OuterCopperUm { get; set; }
        public double? InnerCopperUm { get; set; }
        public double? PrepregThickness { get; set; }
        public double? SolderMaskThickness { get; set; }
        public double? DielectricConstant { get; set; }
        public double? LossTangent { get; set; }
        public string? Dielectric { get; set; }
        public string? Finish { get; set; }
        public string? MaskColor { get; set; }
    }

    /// <summary>[kicad-in] The layout of a <c>.kicad_pcb</c>: placements, copper, holes and the outline's extent, in this board's frame.</summary>
    public sealed class KiCadLayout
    {
        public List<KiCadPlacement> Components { get; } = new List<KiCadPlacement>();
        public List<Track> Tracks { get; } = new List<Track>();
        public List<Via> Vias { get; } = new List<Via>();
        public List<Zone> Zones { get; } = new List<Zone>();
        public List<MountingHole> Holes { get; } = new List<MountingHole>();

        /// <summary>[kart-donus] Rule areas (KiCad's keepout zones), texts, drawings and dimensions on the graphic layers.</summary>
        public List<RuleArea> RuleAreas { get; } = new List<RuleArea>();
        public List<BoardText> Texts { get; } = new List<BoardText>();
        public List<BoardGraphic> Graphics { get; } = new List<BoardGraphic>();
        public List<BoardDimension> Dimensions { get; } = new List<BoardDimension>();

        /// <summary>[kart-donus] The board's shape as corners with their radii (after the shift); empty when Edge.Cuts does not close.</summary>
        public List<OutlinePoint> Outline { get; internal set; } = new List<OutlinePoint>();
        public KiCadStackup? Stackup { get; set; }
        public double? Thickness { get; set; }
        public int CopperLayers { get; set; } = 2;

        /// <summary>The Edge.Cuts extent (mm), after the shift that puts its corner at the origin; null without an outline.</summary>
        public (double Width, double Height)? Size { get; set; }

        /// <summary>What was moved to put the outline's corner at the origin (subtracted from every coordinate).</summary>
        public (double X, double Y) Shift { get; set; }

        /// <summary>[origins] The board's drill/place file origin and grid origin (after the shift); null where KiCad has none.</summary>
        public PcbPoint? AuxOrigin { get; set; }

        public PcbPoint? GridOrigin { get; set; }

        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>
    /// [kicad-in] Reads a KiCad 6–8 board (<c>.kicad_pcb</c>) for its layout: footprint placements by reference designator,
    /// tracks (arcs in short chords), vias, zones, mounting holes, the board thickness and outline. The footprints'
    /// own geometry is left to the library: this is how a board exported to KiCad, placed or routed there, comes back.
    /// Coordinates are shifted so the outline's corner is the origin, as this board's frame has it.
    /// </summary>
    public static class KiCadBoardImport
    {
        public static KiCadLayout Read(string text)
        {
            // half a board, or a file that is none, would take every track it does not have off the one it is brought to
            var root = SExpression.ParseWhole(text ?? string.Empty);
            if (root.Head != "kicad_pcb") throw new FormatException("Bir KiCad kartı değil (kicad_pcb bekleniyordu).");
            var layout = new KiCadLayout();

            layout.Thickness = root.Child("general")?.Child("thickness")?.Number(1, 0) is double th && th > 0 ? th : (double?)null;
            var layers = root.Child("layers");
            if (layers != null)
                layout.CopperLayers = Math.Max(2, layers.Items.Count(l => l.IsList && l.Count > 1 && (l.Items[1].Atom ?? string.Empty).EndsWith(".Cu", StringComparison.Ordinal)));

            var nets = new Dictionary<int, string>();
            foreach (var n in root.Children("net"))
                if (n.Count >= 3 && int.TryParse(n.Items[1].Atom, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code)) nets[code] = n.Items[2].Atom ?? string.Empty;
            string NetOf(SExpression node)
            {
                var net = node.Child("net");
                if (net == null || net.Count < 2) return string.Empty;
                if (net.Count >= 3 && !net.Items[1].IsQuoted && int.TryParse(net.Items[1].Atom, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return net.Items[2].Atom ?? string.Empty;
                if (int.TryParse(net.Items[1].Atom, NumberStyles.Integer, CultureInfo.InvariantCulture, out int c)) return nets.TryGetValue(c, out var name) ? name : string.Empty;
                return net.Items[1].Atom ?? string.Empty;   // KiCad 9 names the net itself
            }

            CopperLayer? Layer(SExpression node)
            {
                var l = node.Child("layer");
                return l != null && l.Count > 1 ? PcbLayers.FromKiCadName(l.Items[1].Atom ?? string.Empty) : null;
            }

            layout.Stackup = StackupOf(root.Child("setup")?.Child("stackup"));

            // [group] which group each item is in, by the item's id
            var groups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var groupNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in root.Children("group"))
            {
                string name = g.Text(1) ?? string.Empty;
                if (name.Length == 0 || !groupNames.Add(name))
                {
                    string stem = name.Length == 0 ? "G" : name + " ";
                    int k = 1;
                    while (!groupNames.Add(stem + k.ToString(CultureInfo.InvariantCulture))) k++;
                    name = stem + k.ToString(CultureInfo.InvariantCulture);
                }

                foreach (var m in g.Child("members")?.Atoms() ?? Enumerable.Empty<string>()) groups[m] = name;
            }

            string? GroupOf(SExpression node) => (node.ChildText("uuid") ?? node.ChildText("tstamp")) is { } id && groups.TryGetValue(id, out var name) ? name : null;

            // ---- the outline: everything drawn on Edge.Cuts, a footprint's own drawing (a panel's slot) included
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            void Grow(double x, double y)
            {
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }

            var edges = new List<KiCadOutline.Edge>();
            foreach (var g in root.Children("gr_line", "gr_arc", "gr_rect", "gr_circle", "gr_poly", "gr_curve"))
            {
                if (g.ChildText("layer") != "Edge.Cuts") continue;
                foreach (var e in EdgesOf(g))
                {
                    edges.Add(e);
                    foreach (var p in e.Reach()) Grow(p.X, p.Y);
                }
            }

            double ox = 0, oy = 0;
            if (minX <= maxX)
            {
                ox = minX;
                oy = minY;
                layout.Size = (maxX - minX, maxY - minY);
            }
            else
            {
                layout.Warnings.Add("Kartın dış hattı (Edge.Cuts) yok: koordinatlar olduğu gibi alındı.");
            }

            layout.Shift = (ox, oy);
            layout.Outline = KiCadOutline.Read(edges, out int cutouts, out int loose).Select(p => new OutlinePoint(p.X - ox, p.Y - oy, p.Radius)).ToList();
            if (cutouts > 0) layout.Warnings.Add($"Dış hattın içindeki {cutouts} kesik alınmadı.");
            if (loose > 0 && layout.Outline.Count == 0) layout.Warnings.Add("Kartın dış hattı (Edge.Cuts) kapanmıyor: yalnız eni ve boyu alındı.");
            PcbPoint? Origin(string name)
            {
                var n = root.Child("setup")?.Child(name);
                if (n == null || n.Count < 3) return null;
                double x = n.Number(1), y = n.Number(2);
                return x == 0 && y == 0 ? (PcbPoint?)null : new PcbPoint(x - ox, y - oy);   // KiCad writes (0, 0) for none
            }

            layout.AuxOrigin = Origin("aux_axis_origin");
            layout.GridOrigin = Origin("grid_origin");

            // ---- footprints: placements, and the mounting holes this board writes as footprints
            foreach (var f in root.Children("footprint", "module"))
            {
                string name = f.Count > 1 ? f.Items[1].Atom ?? string.Empty : string.Empty;
                var at = f.Child("at");
                double x = (at?.Number(1, 0) ?? 0) - ox, y = (at?.Number(2, 0) ?? 0) - oy, angle = at?.Number(3, 0) ?? 0;
                bool bottom = (f.Child("layer")?.Items.ElementAtOrDefault(1)?.Atom ?? "F.Cu").StartsWith("B.", StringComparison.Ordinal);
                string reference = Property(f, "Reference"), value = Property(f, "Value");
                if (name.IndexOf("MountingHole", StringComparison.OrdinalIgnoreCase) >= 0 && f.Children("pad").Any())
                {
                    var pad = f.Children("pad").First();
                    double drill = pad.Child("drill")?.Number(1, 0) ?? 0, size = pad.Child("size")?.Number(1, 0) ?? 0;
                    bool plated = (pad.Items.ElementAtOrDefault(2)?.Atom ?? string.Empty) == "thru_hole";
                    layout.Holes.Add(new MountingHole { X = x, Y = y, Drill = drill > 0 ? drill : 3.2, PadDiameter = plated && size > drill ? size : 0, Net = plated ? NetOf(pad) : string.Empty, Group = GroupOf(f) });
                    continue;
                }

                if (reference.Length == 0)
                {
                    layout.Warnings.Add($"Referansı olmayan bir ayak izi atlandı ({name}).");
                    continue;
                }

                double rotation = bottom ? angle - 180 : angle;
                rotation = ((rotation % 360) + 360) % 360;
                var placed = new KiCadPlacement
                {
                    RefDes = reference, Footprint = name, Value = value, X = x, Y = y, Rotation = rotation, Side = bottom ? CopperLayer.Bottom : CopperLayer.Top,
                    Locked = f.Flag("locked"), Group = GroupOf(f),
                };
                foreach (var pad in f.Children("pad"))
                {
                    string net = NetOf(pad), padName = pad.Text(1) ?? string.Empty;
                    if (padName.Length > 0 && net.Length > 0 && !net.StartsWith("unconnected-(", StringComparison.Ordinal)) placed.PadNets[padName] = net;
                }

                layout.Components.Add(placed);
            }

            // ---- copper
            foreach (var s in root.Children("segment"))
            {
                if (Layer(s) is not { } l || s.Child("start") is not { } a || s.Child("end") is not { } b) continue;
                layout.Tracks.Add(new Track { X1 = a.Number(1) - ox, Y1 = a.Number(2) - oy, X2 = b.Number(1) - ox, Y2 = b.Number(2) - oy, Width = s.Child("width")?.Number(1, 0.25) ?? 0.25, Layer = l, Net = NetOf(s), Group = GroupOf(s) });
            }

            foreach (var s in root.Children("arc"))
            {
                if (Layer(s) is not { } l) continue;
                var pts = ArcChords(s).ToList();
                double w = s.Child("width")?.Number(1, 0.25) ?? 0.25;
                for (int i = 0; i + 1 < pts.Count; i++)
                    layout.Tracks.Add(new Track { X1 = pts[i].X - ox, Y1 = pts[i].Y - oy, X2 = pts[i + 1].X - ox, Y2 = pts[i + 1].Y - oy, Width = w, Layer = l, Net = NetOf(s), Group = GroupOf(s) });
            }

            foreach (var v in root.Children("via"))
            {
                if (v.Child("at") is not { } at) continue;
                var spanNode = v.Child("layers");
                var from = spanNode != null && spanNode.Count > 1 ? PcbLayers.FromKiCadName(spanNode.Items[1].Atom ?? string.Empty) : null;
                var to = spanNode != null && spanNode.Count > 2 ? PcbLayers.FromKiCadName(spanNode.Items[2].Atom ?? string.Empty) : null;
                layout.Vias.Add(new Via
                {
                    X = at.Number(1) - ox, Y = at.Number(2) - oy,
                    Diameter = v.Child("size")?.Number(1, 0.9) ?? 0.9, Drill = v.Child("drill")?.Number(1, 0.45) ?? 0.45,
                    StartLayer = from ?? CopperLayer.Top, EndLayer = to ?? CopperLayer.Bottom, Net = NetOf(v), Group = GroupOf(v),
                });
            }

            var stack = PcbLayers.Stack(layout.CopperLayers);
            IEnumerable<CopperLayer> Coppers(string name) => name switch
            {
                "*.Cu" => stack,
                "F&B.Cu" => new[] { CopperLayer.Top, CopperLayer.Bottom },
                _ => PcbLayers.FromKiCadName(name) is { } l ? new[] { l } : Array.Empty<CopperLayer>()
            };

            foreach (var z in root.Children("zone"))
            {
                if (z.Child("polygon")?.Child("pts") is not { } poly || z.Child("attr")?.Child("teardrop") != null) continue;   // teardrops are made from the tracks
                var on = new[] { z.Child("layer"), z.Child("layers") }.Where(n => n != null).SelectMany(n => n!.Atoms()).SelectMany(Coppers).Distinct().ToList();
                var outline = Corners(poly).Select(p => new PcbPoint(p.X - ox, p.Y - oy)).ToList();
                if (on.Count == 0) continue;
                if (z.Child("keepout") is { } not)
                {
                    bool No(string what) => not.ChildText(what) == "not_allowed";
                    layout.RuleAreas.Add(new RuleArea
                    {
                        Name = z.ChildText("name") ?? string.Empty, Outline = outline, Layers = on.Count == stack.Count ? new List<CopperLayer>() : on,
                        NoTracks = No("tracks"), NoVias = No("vias"), NoPour = No("copperpour"), NoParts = No("footprints"),
                    });
                    continue;
                }

                string net = z.ChildText("net_name") ?? NetOf(z);
                foreach (var l in on)
                {
                    var zone = new Zone { Net = net, Layer = l, Name = z.ChildText("name") ?? string.Empty, Outline = new List<PcbPoint>(outline), Group = GroupOf(z) };
                    zone.Priority = (int)(z.Child("priority")?.Number(1, 0) ?? 0);
                    var connect = z.Child("connect_pads");
                    if (connect?.Child("clearance")?.Number(1, 0) is double c && c > 0) zone.Clearance = c;
                    zone.PadConnection = connect != null && connect.Atoms().Contains("yes") ? ZonePadConnection.Solid : connect != null && connect.Atoms().Contains("no") ? ZonePadConnection.None : ZonePadConnection.Thermal;
                    if (z.Child("min_thickness")?.Number(1, 0) is double mt && mt > 0) zone.MinWidth = mt;
                    if (z.Child("fill") is { } fill)
                    {
                        zone.ThermalGap = fill.Child("thermal_gap")?.Number(1, zone.ThermalGap) ?? zone.ThermalGap;
                        zone.ThermalSpokeWidth = fill.Child("thermal_bridge_width")?.Number(1, zone.ThermalSpokeWidth) ?? zone.ThermalSpokeWidth;
                        int mode = (int)(fill.Child("island_removal_mode")?.Number(1, 0) ?? 0);
                        zone.IslandRemoval = mode == 1 ? IslandRemoval.Never : mode == 2 ? IslandRemoval.BelowArea : IslandRemoval.Always;
                        zone.MinIslandArea = fill.Child("island_area_min")?.Number(1, zone.MinIslandArea) ?? zone.MinIslandArea;
                    }

                    layout.Zones.Add(zone);
                }
            }

            // ---- what is drawn: texts, shapes, dimensions
            var skipped = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var g in root.Items)
            {
                string head = g.Head;
                if (!head.StartsWith("gr_", StringComparison.Ordinal) && head != "dimension" && head != "table" && head != "image") continue;
                string layer = g.ChildText("layer") ?? string.Empty;
                if (layer == "Edge.Cuts" || head == "gr_bbox") continue;
                var on = Drawn(layer);
                object? item = on == null ? null : head switch
                {
                    "gr_text" or "gr_text_box" => TextOf(g, on.Value, ox, oy),
                    "dimension" => DimensionOf(g, on.Value, ox, oy),
                    _ => GraphicOf(g, on.Value, ox, oy)
                };
                switch (item)
                {
                    case BoardText written:
                        written.Group = GroupOf(g);
                        layout.Texts.Add(written);
                        break;
                    case BoardDimension dimension:
                        dimension.Group = GroupOf(g);
                        layout.Dimensions.Add(dimension);
                        break;
                    case BoardGraphic graphic:
                        graphic.Group = GroupOf(g);
                        layout.Graphics.Add(graphic);
                        break;
                    default:
                        skipped[layer] = skipped.TryGetValue(layer, out int n) ? n + 1 : 1;
                        break;
                }
            }

            foreach (var s in skipped) layout.Warnings.Add($"{s.Key} katmanındaki {s.Value} çizim alınmadı.");
            return layout;
        }

        private static string Property(SExpression footprint, string name)
        {
            foreach (var p in footprint.Children("property"))
                if (p.Count > 2 && p.Items[1].Atom == name) return p.Items[2].Atom ?? string.Empty;
            foreach (var t in footprint.Children("fp_text"))   // KiCad 6/7
                if (t.Count > 2 && string.Equals(t.Items[1].Atom, name, StringComparison.OrdinalIgnoreCase)) return t.Items[2].Atom ?? string.Empty;
            return string.Empty;
        }

        private static PcbPoint? At(SExpression node, string name) => node.Child(name) is { } p && p.Count >= 3 ? new PcbPoint(p.Number(1), p.Number(2)) : (PcbPoint?)null;

        /// <summary>[kart-donus] The corners of a polygon's <c>pts</c>, its arcs followed in short lines.</summary>
        private static IEnumerable<PcbPoint> Corners(SExpression pts)
        {
            foreach (var p in pts.Items.Skip(1))
            {
                if (p.Head == "xy") yield return new PcbPoint(p.Number(1), p.Number(2));
                else if (p.Head == "arc" && ArcOf(p) is { } arc)
                {
                    yield return arc.A;
                    foreach (var line in arc.IsArc ? arc.Lines() : new[] { arc }) yield return line.B;
                }
            }
        }

        /// <summary>[kart-donus] An arc given by its start, middle and end (a line when they lie on one).</summary>
        private static KiCadOutline.Edge? ArcOf(SExpression node)
        {
            if (At(node, "start") is not { } a || At(node, "end") is not { } b) return null;
            if (At(node, "mid") is not { } m) return new KiCadOutline.Edge(a, b);
            double d = 2 * (a.X * (m.Y - b.Y) + m.X * (b.Y - a.Y) + b.X * (a.Y - m.Y));
            if (Math.Abs(d) < 1e-12) return new KiCadOutline.Edge(a, b);
            double s1 = a.X * a.X + a.Y * a.Y, s2 = m.X * m.X + m.Y * m.Y, s3 = b.X * b.X + b.Y * b.Y;
            var c = new PcbPoint((s1 * (m.Y - b.Y) + s2 * (b.Y - a.Y) + s3 * (a.Y - m.Y)) / d, (s1 * (b.X - m.X) + s2 * (a.X - b.X) + s3 * (m.X - a.X)) / d);
            double from = Math.Atan2(a.Y - c.Y, a.X - c.X), sweep = Turn(Math.Atan2(b.Y - c.Y, b.X - c.X) - from), middle = Turn(Math.Atan2(m.Y - c.Y, m.X - c.X) - from);
            if (middle > sweep) sweep -= 2 * Math.PI;   // the middle point says which way round
            return new KiCadOutline.Edge(c, KiCadOutline.Far(a, c), from, sweep);
        }

        private static double Turn(double angle)
        {
            while (angle < 0) angle += 2 * Math.PI;
            while (angle >= 2 * Math.PI) angle -= 2 * Math.PI;
            return angle;
        }

        /// <summary>[kart-donus] A drawn shape's edges, as lines and arcs.</summary>
        private static IEnumerable<KiCadOutline.Edge> EdgesOf(SExpression g)
        {
            IEnumerable<KiCadOutline.Edge> Loop(IReadOnlyList<PcbPoint> p, bool closed) => Enumerable.Range(0, Math.Max(0, closed ? p.Count : p.Count - 1)).Select(i => new KiCadOutline.Edge(p[i], p[(i + 1) % p.Count]));
            switch (g.Head)
            {
                case "gr_arc":
                    return ArcOf(g) is { } arc ? new[] { arc } : Array.Empty<KiCadOutline.Edge>();
                case "gr_line":
                    return At(g, "start") is { } a && At(g, "end") is { } b ? new[] { new KiCadOutline.Edge(a, b) } : Array.Empty<KiCadOutline.Edge>();
                case "gr_circle":
                    return At(g, "center") is { } c && At(g, "end") is { } e ? KiCadOutline.Circle(c, KiCadOutline.Far(c, e)) : Array.Empty<KiCadOutline.Edge>();
                case "gr_rect":
                    return RoundedRectangle(g);
                case "gr_curve":
                    var q = g.Child("pts") is { } four ? Corners(four).ToList() : new List<PcbPoint>();
                    if (q.Count < 4) return Array.Empty<KiCadOutline.Edge>();
                    return Loop(RobotTwin.CoreSim.Design.CubicBezier.Flatten(q[0].X, q[0].Y, q[1].X, q[1].Y, q[2].X, q[2].Y, q[3].X, q[3].Y, 0.005).Select(p => new PcbPoint(p.X, p.Y)).ToList(), false);
                default:
                    return g.Child("pts") is { } pts ? Loop(Corners(pts).ToList(), true) : Array.Empty<KiCadOutline.Edge>();
            }
        }

        /// <summary>[kart-donus] A rectangle's edges; KiCad 10 gives one a corner radius.</summary>
        private static IEnumerable<KiCadOutline.Edge> RoundedRectangle(SExpression g)
        {
            if (At(g, "start") is not { } a || At(g, "end") is not { } b) yield break;
            double x1 = Math.Min(a.X, b.X), x2 = Math.Max(a.X, b.X), y1 = Math.Min(a.Y, b.Y), y2 = Math.Max(a.Y, b.Y);
            double r = Math.Max(0, Math.Min(g.Child("radius")?.Number(1, 0) ?? 0, Math.Min(x2 - x1, y2 - y1) / 2));
            var turns = new[] { (X: x2 - r, Y: y1 + r, From: -Math.PI / 2), (X: x2 - r, Y: y2 - r, From: 0.0), (X: x1 + r, Y: y2 - r, From: Math.PI / 2), (X: x1 + r, Y: y1 + r, From: Math.PI) };
            for (int i = 0; i < 4; i++)
            {
                var (cx, cy, from) = turns[i];
                var (nx, ny, next) = turns[(i + 1) % 4];
                if (r > 1e-6) yield return new KiCadOutline.Edge(new PcbPoint(cx, cy), r, from, Math.PI / 2);
                yield return new KiCadOutline.Edge(new PcbPoint(cx + r * Math.Cos(from + Math.PI / 2), cy + r * Math.Sin(from + Math.PI / 2)), new PcbPoint(nx + r * Math.Cos(next), ny + r * Math.Sin(next)));
            }
        }

        /// <summary>[kart-donus] The graphic layer a KiCad layer's drawing goes to; null for one this board draws nothing on.</summary>
        private static GraphicLayer? Drawn(string layer) => layer switch
        {
            "F.SilkS" or "F.Silkscreen" => GraphicLayer.SilkTop,
            "B.SilkS" or "B.Silkscreen" => GraphicLayer.SilkBottom,
            "F.Fab" => GraphicLayer.FabTop,
            "B.Fab" => GraphicLayer.FabBottom,
            "Dwgs.User" or "Cmts.User" or "Eco1.User" or "Eco2.User" => GraphicLayer.Drawings,
            _ => layer.StartsWith("User.", StringComparison.Ordinal) ? GraphicLayer.Drawings : (GraphicLayer?)null
        };

        private static int Quarter(double degrees) => (((int)Math.Round(degrees / 90) * 90) % 360 + 360) % 360;

        private static (double Size, double Thickness) FontOf(SExpression node, double size, double thickness)
        {
            var font = node.Child("effects")?.Child("font");
            return (font?.Child("size")?.Number(1, size) ?? size, font?.Child("thickness")?.Number(1, thickness) ?? thickness);
        }

        private static BoardText? TextOf(SExpression g, GraphicLayer layer, double ox, double oy)
        {
            var (size, thickness) = FontOf(g, 1.5, 0.15);
            var text = new BoardText { Text = g.Text(1) ?? string.Empty, Layer = layer, Size = size, Thickness = thickness };
            if (text.Text.Trim().Length == 0) return null;
            if (g.Head == "gr_text_box")
            {
                // its corners before it was turned, or the turned box's own
                double angle = g.Child("angle")?.Number(1, 0) ?? 0;
                double w, h;
                if (At(g, "start") is { } a && At(g, "end") is { } b)
                {
                    text.X = (a.X + b.X) / 2 - ox;
                    text.Y = (a.Y + b.Y) / 2 - oy;
                    (w, h) = (Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                }
                else
                {
                    var p = g.Child("pts") is { } pts ? Corners(pts).ToList() : new List<PcbPoint>();
                    if (p.Count < 4) return null;
                    text.X = p.Average(q => q.X) - ox;
                    text.Y = p.Average(q => q.Y) - oy;
                    (w, h) = (KiCadOutline.Far(p[0], p[1]), KiCadOutline.Far(p[1], p[2]));
                }

                text.Rotation = Quarter(-angle);
                text.Border = g.ChildText("border") != "no";
                text.BoxWidth = w;
                var free = new BoardText { Text = text.Text, Size = size, Border = text.Border };
                if (Math.Abs(Silk.TextBoxSize(free).Width - w) < 0.01) text.BoxWidth = 0;   // as wide as its longest line: not a width someone set
                return text;
            }

            var at = g.Child("at");
            if (at == null) return null;
            double turn = at.Number(3, 0);
            text.X = at.Number(1) - ox;
            text.Y = at.Number(2) - oy;
            text.Rotation = Quarter(-turn);

            // a text is held by its middle here; KiCad may hold it by a side
            var justify = g.Child("effects")?.Child("justify")?.Atoms().ToList();
            if (justify == null) return text;
            double across = text.Text.Split('\n').Max(l => StrokeFont.Measure(l, size)) / 2 * (justify.Contains("left") ? 1 : justify.Contains("right") ? -1 : 0) * (justify.Contains("mirror") ? -1 : 1);
            double down = size / 2 * (justify.Contains("top") ? 1 : justify.Contains("bottom") ? -1 : 0);
            double rad = -turn * Math.PI / 180;
            text.X += across * Math.Cos(rad) - down * Math.Sin(rad);
            text.Y += across * Math.Sin(rad) + down * Math.Cos(rad);
            return text;
        }

        private static BoardGraphic? GraphicOf(SExpression g, GraphicLayer layer, double ox, double oy)
        {
            var made = new BoardGraphic { Layer = layer, Width = g.Child("stroke")?.Child("width")?.Number(1, 0.15) ?? g.Child("width")?.Number(1, 0.15) ?? 0.15 };
            made.Filled = g.ChildText("fill") is "solid" or "yes";
            void Put(params PcbPoint?[] points)
            {
                foreach (var p in points) made.Points.Add(new PcbPoint(p!.Value.X - ox, p.Value.Y - oy));
            }

            PcbPoint? start = At(g, "start"), end = At(g, "end");
            var pts = g.Child("pts") is { } list ? Corners(list).ToList() : new List<PcbPoint>();
            switch (g.Head)
            {
                case "gr_line" when start != null && end != null:
                    Put(start, end);
                    return made;
                case "gr_rect" when start != null && end != null:
                    if ((g.Child("radius")?.Number(1, 0) ?? 0) > 1e-6)
                    {
                        made.Shape = GraphicShape.Polygon;
                        foreach (var e in RoundedRectangle(g).SelectMany(e => e.IsArc ? e.Lines() : new[] { e })) Put(e.A);
                        return made;
                    }

                    made.Shape = GraphicShape.Rectangle;
                    Put(start, end);
                    return made;
                case "gr_circle" when At(g, "center") is { } c && end != null:
                    made.Shape = GraphicShape.Circle;
                    Put(c, end);
                    return made;
                case "gr_arc" when ArcOf(g) is { } arc:
                    if (!arc.IsArc)
                    {
                        Put(arc.A, arc.B);
                        return made;
                    }

                    made.Shape = GraphicShape.Arc;
                    if (arc.Sweep > 0) Put(arc.C, arc.A, arc.B);
                    else Put(arc.C, arc.B, arc.A);
                    return made;
                case "gr_curve" when pts.Count >= 4:
                    made.Shape = GraphicShape.Bezier;
                    Put(pts[0], pts[1], pts[2], pts[3]);
                    return made;
                case "gr_poly" when pts.Count >= 3:
                    made.Shape = GraphicShape.Polygon;
                    foreach (var p in pts) Put(p);
                    return made;
                case "image" when At(g, "at") is { } at && g.Child("data") is { } data:
                {
                    made.Shape = GraphicShape.Image;
                    made.ImageData = string.Concat(data.Atoms());
                    var (w, h) = RobotTwin.CoreSim.Design.EmbeddedImage.SizeMm(made.ImageData, g.Child("scale")?.Number(1, 1) ?? 1);
                    if (w <= 0 || h <= 0) return null;
                    Put(new PcbPoint(at.X - w / 2, at.Y - h / 2), new PcbPoint(at.X + w / 2, at.Y + h / 2));
                    return made;
                }

                case "table":
                {
                    var cells = g.Child("cells")?.Children("table_cell").ToList();
                    if (cells == null || cells.Count == 0 || At(cells[0], "start") is not { } corner) return null;
                    made.Shape = GraphicShape.Table;
                    made.Width = g.Child("border")?.Child("stroke")?.Child("width")?.Number(1, 0.15) ?? g.Child("separators")?.Child("stroke")?.Child("width")?.Number(1, 0.15) ?? 0.15;
                    made.ColumnWidths = g.Child("column_widths")?.Numbers() ?? new List<double>();
                    made.RowHeights = g.Child("row_heights")?.Numbers() ?? new List<double>();
                    made.Cells = cells.Select(c => c.Text(1) ?? string.Empty).ToList();
                    double text = FontOf(cells[0], 1.2, 0.15).Size;
                    made.TextSize = Math.Abs(text - 1.2) < 1e-6 ? 0 : text;
                    if (made.ColumnWidths.Count == 0 || made.RowHeights.Count == 0) return null;
                    Put(corner);
                    made.FitTable();
                    return made;
                }

                default:
                    return null;
            }
        }

        private static BoardDimension? DimensionOf(SExpression g, GraphicLayer layer, double ox, double oy)
        {
            var pts = g.Child("pts") is { } list ? Corners(list).ToList() : new List<PcbPoint>();
            if (pts.Count < 2) return null;
            var label = g.Child("gr_text");
            var made = new BoardDimension { Layer = layer, X1 = pts[0].X - ox, Y1 = pts[0].Y - oy, X2 = pts[1].X - ox, Y2 = pts[1].Y - oy, Offset = g.Child("height")?.Number(1, 0) ?? 0 };
            if (label != null) made.TextSize = FontOf(label, 1, 0.15).Size;
            switch (g.ChildText("type"))
            {
                case "aligned":
                    break;
                case "orthogonal":
                    made.Kind = DimensionKind.Orthogonal;
                    made.Vertical = (g.Child("orientation")?.Number(1, 0) ?? 0) == 1;
                    break;
                case "radial":
                    made.Kind = DimensionKind.Radial;
                    made.Offset = g.Child("leader_length")?.Number(1, 3) ?? 3;
                    break;
                case "leader":
                    made.Kind = DimensionKind.Leader;
                    break;
                case "center":
                    made.Kind = DimensionKind.Center;
                    break;
                default:
                    return null;
            }

            var format = g.Child("format");
            string over = format?.ChildText("override_value") ?? string.Empty, before = format?.ChildText("prefix") ?? string.Empty, after = format?.ChildText("suffix") ?? string.Empty;
            if (made.Kind == DimensionKind.Leader) made.Text = over.Length > 0 ? before + over + after : label?.Text(1);
            else if (made.Kind != DimensionKind.Center && (over.Length > 0 || after.Length > 0 || before.Length > 0 && !(made.Kind == DimensionKind.Radial && before.Trim() == "R")))
                made.Text = over.Length > 0 ? before + over + after : label?.Text(1);
            return made;
        }

        private static KiCadStackup? StackupOf(SExpression? node)
        {
            if (node == null) return null;
            var layers = node.Children("layer").ToList();
            double? Positive(SExpression? layer, string what, double scale = 1) => layer?.Child(what)?.Number(1, 0) is double v && v > 0 ? v * scale : (double?)null;
            var copper = layers.Where(l => PcbLayers.FromKiCadName(l.Text(1) ?? string.Empty) != null).ToList();
            var between = layers.FirstOrDefault(l => (l.Text(1) ?? string.Empty).StartsWith("dielectric", StringComparison.OrdinalIgnoreCase));
            var mask = layers.FirstOrDefault(l => l.Text(1) == "F.Mask");
            string? colour = mask?.ChildText("color");
            return new KiCadStackup
            {
                OuterCopperUm = Positive(copper.FirstOrDefault(), "thickness", 1000), InnerCopperUm = copper.Count > 2 ? Positive(copper[1], "thickness", 1000) : null,
                PrepregThickness = copper.Count > 2 ? Positive(between, "thickness") : null, SolderMaskThickness = Positive(mask, "thickness"),
                DielectricConstant = Positive(between, "epsilon_r"), LossTangent = Positive(between, "loss_tangent"), Dielectric = between?.ChildText("material"),
                Finish = node.ChildText("copper_finish"), MaskColor = colour != null && BoardStackup.MaskColors.Contains(colour, StringComparer.Ordinal) ? colour : null,
            };
        }

        /// <summary>An arc track (start, mid, end) as chords of at most 10°.</summary>
        private static IEnumerable<(double X, double Y)> ArcChords(SExpression s)
        {
            var a = s.Child("start");
            var m = s.Child("mid");
            var b = s.Child("end");
            if (a == null || b == null) yield break;
            double x1 = a.Number(1), y1 = a.Number(2), x3 = b.Number(1), y3 = b.Number(2);
            if (m == null)
            {
                yield return (x1, y1);
                yield return (x3, y3);
                yield break;
            }

            double x2 = m.Number(1), y2 = m.Number(2);
            double d = 2 * (x1 * (y2 - y3) + x2 * (y3 - y1) + x3 * (y1 - y2));
            if (Math.Abs(d) < 1e-12)
            {
                yield return (x1, y1);
                yield return (x3, y3);
                yield break;
            }

            double s1 = x1 * x1 + y1 * y1, s2 = x2 * x2 + y2 * y2, s3 = x3 * x3 + y3 * y3;
            double cx = (s1 * (y2 - y3) + s2 * (y3 - y1) + s3 * (y1 - y2)) / d, cy = (s1 * (x3 - x2) + s2 * (x1 - x3) + s3 * (x2 - x1)) / d;
            double r = Math.Sqrt((x1 - cx) * (x1 - cx) + (y1 - cy) * (y1 - cy));
            double a1 = Math.Atan2(y1 - cy, x1 - cx), a2 = Math.Atan2(y2 - cy, x2 - cx), a3 = Math.Atan2(y3 - cy, x3 - cx);
            double sweep = a3 - a1, toMid = a2 - a1;
            while (sweep <= -Math.PI * 2) sweep += Math.PI * 2;
            while (toMid < 0) toMid += Math.PI * 2;
            while (sweep < 0) sweep += Math.PI * 2;
            if (toMid > sweep) sweep -= Math.PI * 2;   // the middle point says which way round
            int n = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 18)));
            for (int i = 0; i <= n; i++)
            {
                double ang = a1 + sweep * i / n;
                yield return (cx + r * Math.Cos(ang), cy + r * Math.Sin(ang));
            }
        }
    }
}
