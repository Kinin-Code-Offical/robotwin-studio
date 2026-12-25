using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kart-api] What the PCB page sets and draws on a board besides its parts and tracks, for pcb.edit: the fab's limits, the net
    /// classes, a check's severity and the markers accepted, texts, drawings, dimensions, rule areas, pairs and length groups, teardrops,
    /// the box, groups, and a track lengthened to its partner's. And the same read back (pcb.items, pcb.settings).
    /// </summary>
    internal static class BoardEditing
    {
        private static readonly string[] Lists = { "tracks", "vias", "pours", "holes", "texts", "drawings", "dimensions" };

        /// <summary>The edits, each with the fields it takes.</summary>
        public static readonly Dictionary<string, string[]> Fields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["rules"] = new[] { "op", "min_track", "min_drill", "min_ring", "min_via_ring", "hole_to_hole", "via_hole_to_hole", "edge_clearance", "hole_clearance", "grid", "temp_rise_c", "from_fab" },
            ["net_class"] = new[] { "op", "name", "new_name", "clearance", "track_width", "via_diameter", "via_drill", "impedance", "nets", "remove" },
            ["severity"] = new[] { "op", "rule", "severity" },
            ["accept"] = new[] { "op", "rule", "x", "y", "comment", "currents", "remove" },
            ["text"] = new[] { "op", "index", "text", "x", "y", "layer", "size", "thickness", "rotation", "box_width", "border" },
            ["draw"] = new[] { "op", "index", "shape", "points", "layer", "width", "filled", "cells", "column_widths", "row_heights", "text_size" },
            ["dimension"] = new[] { "op", "index", "kind", "from", "to", "offset", "text_size", "layer", "text" },
            ["keepout"] = new[] { "op", "index", "name", "outline", "layers", "no_tracks", "no_vias", "no_pours", "no_parts" },
            ["pair"] = new[] { "op", "positive", "negative", "gap", "max_skew", "impedance", "remove" },
            ["length_group"] = new[] { "op", "name", "new_name", "nets", "tolerance", "remove" },
            ["teardrops"] = new[] { "op", "enabled", "length_ratio", "max_length", "width_ratio", "max_width", "curved", "on_vias", "on_pads" },
            ["enclosure"] = new[] { "op", "length", "width", "height", "offset_x", "offset_y", "standoff", "lead_length", "margin", "openings", "remove" },
            ["net_color"] = new[] { "op", "net", "color" },
            ["tune"] = new[] { "op", "net", "index", "length", "amplitude", "max_amplitude", "spacing", "corner" },
            ["route_pair"] = new[] { "op", "net", "from", "to", "points", "layer", "width" },
            ["arrange"] = new[] { "op", "resize" },
            ["remove"] = new[] { "op" }.Concat(Lists).Append("keepouts").ToArray(),
            ["group"] = new[] { "op", "name", "parts" }.Concat(Lists).ToArray(),
            ["ungroup"] = new[] { "op", "parts" }.Concat(Lists).ToArray(),
        };

        private static readonly (string Name, GraphicLayer Layer)[] GraphicLayers =
        {
            ("silk_top", GraphicLayer.SilkTop), ("silk_bottom", GraphicLayer.SilkBottom), ("fab_top", GraphicLayer.FabTop), ("fab_bottom", GraphicLayer.FabBottom), ("drawings", GraphicLayer.Drawings)
        };

        private static readonly (string Name, GraphicShape Shape, int Points)[] ShapeNames =
        {
            ("line", GraphicShape.Line, 2), ("rectangle", GraphicShape.Rectangle, 2), ("circle", GraphicShape.Circle, 2), ("arc", GraphicShape.Arc, 3),
            ("polygon", GraphicShape.Polygon, 0), ("curve", GraphicShape.Bezier, 4), ("table", GraphicShape.Table, 1)
        };

        private static readonly (string Name, DimensionKind Kind, bool Vertical)[] DimensionKinds =
        {
            ("aligned", DimensionKind.Aligned, false), ("horizontal", DimensionKind.Orthogonal, false), ("vertical", DimensionKind.Orthogonal, true),
            ("radius", DimensionKind.Radial, false), ("leader", DimensionKind.Leader, false), ("center", DimensionKind.Center, false)
        };

        /// <summary>One edit on the board; its answer goes into the request's results.</summary>
        public static JsonNode? Apply(BoardDocument board, string kind, JsonObject op)
        {
            switch (kind)
            {
                case "rules": return Rules(board, op);
                case "net_class": return Class(board, op);
                case "severity":
                {
                    string rule = RuleOf(J.ReqStr(op, "rule"));
                    DrcPolicy.SetSeverity(board, rule, Choice(op, "severity", J.ReqStr(op, "severity"),
                        ("default", DrcRuleSeverity.Default), ("error", DrcRuleSeverity.Error), ("warning", DrcRuleSeverity.Warning), ("ignore", DrcRuleSeverity.Ignore)));
                    return CatalogueEnglish.Say(rule);
                }

                case "accept": return Accept(board, op);
                case "text": return Text(board, op);
                case "draw": return Draw(board, op);
                case "dimension": return Dimension(board, op);
                case "keepout": return Keepout(board, op);
                case "pair": return Pair(board, op);
                case "length_group": return LengthGroupOf(board, op);
                case "teardrops":
                {
                    var t = board.Teardrops;
                    t.Enabled = J.Bool(op, "enabled", true);
                    if (J.Num(op, "length_ratio", 0, 5) is { } lr) t.LengthRatio = lr;
                    if (J.Num(op, "max_length", 0, 20) is { } ml) t.MaxLength = ml;
                    if (J.Num(op, "width_ratio", 0, 5) is { } wr) t.WidthRatio = wr;
                    if (J.Num(op, "max_width", 0, 20) is { } mw) t.MaxWidth = mw;
                    t.Curved = J.Bool(op, "curved", t.Curved);
                    t.OnVias = J.Bool(op, "on_vias", t.OnVias);
                    t.OnPads = J.Bool(op, "on_pads", t.OnPads);
                    return Teardrops.Of(board).Count;
                }

                case "enclosure": return Enclosure(board, op);
                case "net_color":
                {
                    string net = ApiSession.KnownNet(board, J.ReqStr(op, "net")), color = J.Str(op, "color") ?? string.Empty;
                    if (color.Length == 0) board.NetColors.Remove(net);
                    else if (System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$")) board.NetColors[net] = color.ToUpperInvariant();
                    else throw ApiException.BadParam("color", "expected \"#RRGGBB\", or empty for the layer's own colour");
                    return null;
                }

                case "tune": return Tune(board, op);
                case "route_pair": return RoutePair(board, op);
                case "arrange":
                {
                    var r = AutoPlacer.Place(board, allowResize: J.Bool(op, "resize", false));
                    return new JsonObject { ["placed"] = r.Placed, ["resized"] = r.BoardResized, ["unplaced"] = J.Strs(r.Unplaced) };
                }

                case "remove": return Remove(board, op);
                case "group":
                {
                    var items = Picked(board, op);
                    string name = BoardGroups.Group(board, items);
                    if (J.Str(op, "name") is { Length: > 0 } own)
                    {
                        if (BoardGroups.Members(board, own).Any(m => !items.Contains(m))) throw ApiException.BadParam("name", "another group has it already");
                        foreach (var i in items) BoardGroups.SetGroup(i, own);
                        name = own;
                    }

                    return name;
                }

                case "ungroup": return BoardGroups.Ungroup(board, Picked(board, op));
            }

            return null;
        }

        // ------------------------------------------------------------- the board itself

        public static readonly string[] BoardFields =
        {
            "op", "width", "height", "layers", "corner_radius", "thickness", "outline", "outer_copper_um", "inner_copper_um", "dielectric", "dielectric_constant", "loss_tangent",
            "prepreg", "finish", "mask_color", "blind_vias", "fab", "file_origin", "grid_origin"
        };

        private static readonly string[] Finishes = { "HAL SnPb", "HAL lead-free", "ENIG", "OSP", "None" };

        /// <summary>The board's size, shape and stack. Fewer layers take what lies on the lost ones with them, as the board setup does: told.</summary>
        public static JsonNode? Board(BoardDocument board, JsonObject op)
        {
            var st = board.Stackup;
            JsonObject? lost = null;
            if (J.Get(op, "outline") is JsonArray given)
            {
                if (given.Count == 0) board.Outline.Clear();   // a rectangle again, of the size it has
                else
                {
                    var corners = given.Select((n, i) => Corner(n, "outline[" + i + "]")).ToList();
                    Closed(corners.Select(c => new PcbPoint(c.X, c.Y)).ToList(), "outline");
                    board.Outline = corners;
                    board.FitSizeToOutline();
                }
            }
            else if (J.Has(op, "outline")) throw ApiException.BadParam("outline", "expected the corners [[x, y, radius?], …] in mm, or [] for a rectangle");

            Size(board, op);
            if (J.Num(op, "corner_radius", 0, 100) is { } cr)
            {
                board.CornerRadius = cr;
                if (!J.Has(op, "outline")) foreach (var c in board.Outline) c.Radius = cr;
            }

            // a sharp corner may lie outside once it is rounded; the edge itself does not
            if (J.Has(op, "outline") && board.Outline.Count >= 3 && board.OutlinePolygon().Any(q => q.X < -1e-6 || q.Y < -1e-6 || q.X > 2000 || q.Y > 2000))
                throw ApiException.BadParam("outline", "the board's edge lies from 0 to 2000 mm, its corner at 0, 0");

            if (J.Num(op, "thickness", 0.1, 10) is { } thick) st.Thickness = thick;
            if (J.Int(op, "layers") is { } layers) lost = SetLayers(board, layers);
            if (J.Num(op, "outer_copper_um", 5, 420) is { } outer) board.Rules.CopperThicknessUm = outer;
            if (J.Num(op, "inner_copper_um", 5, 420) is { } inner) st.InnerCopperUm = inner;
            if (J.Str(op, "dielectric") is { } d) st.Dielectric = d.Trim().Length > 0 ? d.Trim() : "FR4";
            if (J.Num(op, "dielectric_constant", 1, 20) is { } er) st.DielectricConstant = er;
            if (J.Num(op, "loss_tangent", 0, 1) is { } tan) st.LossTangent = tan;
            if (J.Num(op, "prepreg", 0.03, 2) is { } pre) st.PrepregThickness = pre;
            if (J.Str(op, "finish") is { } finish) st.Finish = Named("finish", finish, Finishes);
            if (J.Str(op, "mask_color") is { } mask) st.MaskColor = Named("mask_color", mask, BoardStackup.MaskColors);
            if (J.Has(op, "blind_vias"))
            {
                bool blind = J.Bool(op, "blind_vias", false);
                if (blind && board.LayerCount < 4) throw ApiException.BadParam("blind_vias", "a board of 2 layers has only through vias: give it 4 or more");
                st.AllowBlindBuriedVias = blind;
                if (!blind) foreach (var v in board.Vias) (v.StartLayer, v.EndLayer) = (CopperLayer.Top, CopperLayer.Bottom);
            }

            if (J.Str(op, "fab") is { } fab) board.Fab = fab.Length == 0 || fab == "none" ? string.Empty : Named("fab", fab, FabRules.Fabs.Select(f => f.Id));
            if (op.ContainsKey("file_origin")) board.AuxOrigin = J.Has(op, "file_origin") ? Spot(J.Get(op, "file_origin"), "file_origin") : (PcbPoint?)null;
            if (op.ContainsKey("grid_origin")) board.GridOrigin = J.Has(op, "grid_origin") ? Spot(J.Get(op, "grid_origin"), "grid_origin") : (PcbPoint?)null;
            return lost;
        }

        /// <summary>A rectangular board's width and height; one drawn as a polygon has its outline's.</summary>
        public static void Size(BoardDocument board, JsonObject? p)
        {
            double? w = J.Num(p, "width", 5, 2000), h = J.Num(p, "height", 5, 2000);
            if ((w ?? h) == null) return;
            if (board.Outline.Count >= 3) throw ApiException.BadParam(w != null ? "width" : "height", "the board has an outline of its own corners: change it (pcb.edit board outline), or make it a rectangle first (outline [])");
            board.Width = w ?? board.Width;
            board.Height = h ?? board.Height;
        }

        /// <summary>The number of copper layers. What lies on a layer that goes is taken off; a via into one becomes a through via.</summary>
        public static JsonObject? SetLayers(BoardDocument board, int layers)
        {
            if (!PcbLayers.LayerCounts.Contains(layers)) throw ApiException.BadParam("layers", "an even number of copper layers, 2 to " + PcbLayers.MaxCopperLayers);
            board.Stackup.CopperLayers = layers;
            if (layers < 4) board.Stackup.AllowBlindBuriedVias = false;
            int tracks = board.Tracks.RemoveAll(t => !board.HasLayer(t.Layer)), pours = board.Zones.RemoveAll(z => !board.HasLayer(z.Layer));
            foreach (var v in board.Vias)
                if (!board.HasLayer(v.StartLayer) || !board.HasLayer(v.EndLayer) || !board.Stackup.AllowBlindBuriedVias) (v.StartLayer, v.EndLayer) = (CopperLayer.Top, CopperLayer.Bottom);
            foreach (var a in board.RuleAreas.Where(a => a.Layers.Count > 0).ToList())
            {
                a.Layers.RemoveAll(l => !board.HasLayer(l));
                if (a.Layers.Count == 0) board.RuleAreas.Remove(a);   // with no layer named it would hold on every layer
            }

            return tracks + pours == 0 ? null : new JsonObject { ["tracks_removed"] = tracks, ["pours_removed"] = pours };
        }

        // ------------------------------------------------------------- rules

        private static JsonNode? Rules(BoardDocument board, JsonObject op)
        {
            var r = board.Rules;
            if (J.Bool(op, "from_fab", false))
            {
                var set = FabRules.For(board.Fab, board) ?? throw ApiException.BadParam("from_fab", "the board has no fab chosen (pcb.edit board fab: " + string.Join(", ", FabRules.Fabs.Select(f => f.Id)) + ")");
                (r.MinTrackWidth, r.MinDrill, r.MinAnnularRing, r.MinViaAnnularRing) = (set.MinTrackWidth, set.MinDrill, set.MinPadRing, set.MinViaRing);
                (r.MinHoleToHole, r.MinViaHoleToHole, r.EdgeClearance) = (set.MinHoleToHole, set.MinViaHoleToHole, set.EdgeClearance);
            }

            if (J.Num(op, "min_track", 0.05, 5) is { } track) r.MinTrackWidth = track;
            if (J.Num(op, "min_drill", 0.05, 6) is { } drill) r.MinDrill = drill;
            if (J.Num(op, "min_ring", 0, 2) is { } ring) r.MinAnnularRing = ring;
            if (J.Num(op, "min_via_ring", 0, 2) is { } viaRing) r.MinViaAnnularRing = viaRing;
            if (J.Num(op, "hole_to_hole", 0, 5) is { } holes) r.MinHoleToHole = holes;
            if (J.Num(op, "via_hole_to_hole", 0, 5) is { } vias) r.MinViaHoleToHole = vias;
            if (J.Num(op, "edge_clearance", 0, 10) is { } edge) r.EdgeClearance = edge;
            if (J.Num(op, "hole_clearance", 0, 10) is { } hole) r.HoleClearance = hole;
            if (J.Num(op, "grid", 0.05, 2) is { } grid) r.RoutingGrid = grid;
            if (J.Num(op, "temp_rise_c", 1, 100) is { } rise) r.AllowedTempRiseC = rise;
            return RulesJson(r);
        }

        private static JsonNode? Class(BoardDocument board, JsonObject op)
        {
            string name = J.ReqStr(op, "name").Trim();
            if (name.Length == 0) throw ApiException.BadParam("name", "a name");
            var c = board.FindClass(name);
            bool own = c != null && !Same(c.Name, NetClass.DefaultName) && !Same(c.Name, NetClass.PowerName);
            var assigned = board.NetClassAssignments;
            if (J.Bool(op, "remove", false))
            {
                if (c == null) throw ApiException.Missing("net_class", name, board.NetClasses.Select(x => x.Name));
                if (!own) throw ApiException.BadParam("name", "'" + c.Name + "' is every board's own: it stays");
                foreach (var k in assigned.Where(kv => Same(kv.Value, c.Name)).Select(kv => kv.Key).ToList()) assigned.Remove(k);
                board.NetClasses.Remove(c);
                return null;
            }

            var nets = J.StrList(op, "nets").Select(n => ApiSession.KnownNet(board, n)).ToList();
            if (c == null)
            {
                c = board.DefaultClass.Clone();   // a new one starts as the default is, as on the page
                c.Name = name;
                board.NetClasses.Add(c);
                own = true;
            }

            if (J.Str(op, "new_name")?.Trim() is { Length: > 0 } renamed && !Same(renamed, c.Name))
            {
                if (!own) throw ApiException.BadParam("new_name", "'" + c.Name + "' keeps its name");
                if (board.FindClass(renamed) != null) throw ApiException.BadParam("new_name", "there is a class '" + renamed + "' already");
                foreach (var k in assigned.Where(kv => Same(kv.Value, c.Name)).Select(kv => kv.Key).ToList()) assigned[k] = renamed;
                c.Name = renamed;
            }

            if (J.Num(op, "clearance", 0.05, 10) is { } clear) c.Clearance = clear;
            if (J.Num(op, "track_width", 0.05, 10) is { } width) c.TrackWidth = width;
            if (J.Num(op, "via_diameter", 0.1, 10) is { } via) c.ViaDiameter = via;
            if (J.Num(op, "via_drill", 0.05, 10) is { } drill) c.ViaDrill = drill;
            if (c.ViaDrill >= c.ViaDiameter) throw ApiException.BadParam("via_drill", "smaller than the via's diameter (" + Mm(c.ViaDiameter) + " mm)");
            if (J.Num(op, "impedance", 0, 500) is { } ohm) c.Impedance = ohm;
            foreach (var n in nets) board.AssignClass(n, c.Name);
            return ClassJson(board, c);
        }

        /// <summary>A rule by its name, English as the API says it or as the catalogue has it.</summary>
        private static string RuleOf(string name) =>
            DrcRuleCatalog.Rules.FirstOrDefault(r => Same(r.Rule, name.Trim()) || Same(CatalogueEnglish.Say(r.Rule), name.Trim()))?.Rule
            ?? throw ApiException.UnknownName("rule", name, DrcRuleCatalog.Rules.Select(r => CatalogueEnglish.Say(r.Rule)), "rule", "invalid_param");

        private static JsonNode? Accept(BoardDocument board, JsonObject op)
        {
            string rule = RuleOf(J.ReqStr(op, "rule"));
            double x = J.ReqNum(op, "x"), y = J.ReqNum(op, "y");
            bool Near(string of, double ax, double ay) => string.Equals(of, rule, StringComparison.Ordinal) && Math.Abs(ax - x) <= DrcPolicy.Reach && Math.Abs(ay - y) <= DrcPolicy.Reach;
            if (J.Bool(op, "remove", false))
            {
                int gone = board.DrcExclusions.RemoveAll(e => Near(e.Rule, e.X, e.Y));
                return gone > 0 ? gone : throw ApiException.BadParam("rule", "no marker of it is accepted there (pcb.settings lists them)");
            }

            var hits = Check(board, ApiSession.NetCurrents(op, board), refill: true, dfm: true).Where(v => Near(v.Rule, v.X, v.Y)).ToList();
            if (hits.Count == 0) throw ApiException.BadParam("rule", "the check gives no such marker there (pcb.drc lists them with their places)");
            foreach (var v in hits) DrcPolicy.Exclude(board, v, J.Str(op, "comment") ?? string.Empty);
            return hits.Count;
        }

        /// <summary>The board's check as the PCB page runs it: on a copy, its pours filled as they would be now; with the fab's and the test's concerns when asked.</summary>
        public static List<DrcViolation> Check(BoardDocument board, IReadOnlyDictionary<string, double>? currents, bool refill, bool dfm)
        {
            var copy = board;
            if (refill && board.Zones.Any(z => ZoneFiller.IsOutdated(board, z)))
            {
                copy = board.Clone();
                ZoneFiller.RefillOutdated(copy);
            }

            var found = DesignRuleChecker.Check(copy, currents);
            if (dfm) found.AddRange(DfmChecker.Check(copy).Issues);
            return found;
        }

        // ------------------------------------------------------------- copper

        /// <summary>A net's copper over a layer or inside an outline: a new one, or the one at an index changed.</summary>
        public static JsonNode? Pour(BoardDocument board, JsonObject op)
        {
            var z = Taken(op, board.Zones, "pours", () => new Zone { Net = ApiSession.KnownNet(board, J.ReqStr(op, "net")) }, out int at);
            if (J.Str(op, "net") is { } net) z.Net = ApiSession.KnownNet(board, net);
            if (J.Str(op, "layer") is { } layer) z.Layer = ApiSession.LayerOf(board, layer);
            if (J.Get(op, "outline") is JsonArray given && given.Count == 0) z.Outline = new List<PcbPoint>();
            else if (J.Has(op, "outline")) z.Outline = Closed(Spots(op, "outline", 3), "outline");
            if (J.Str(op, "name") is { } name) z.Name = name;
            if (J.Int(op, "priority", 0, 1000) is { } priority) z.Priority = priority;
            if (J.Num(op, "clearance", 0, 10) is { } clear) z.Clearance = clear;
            if (J.Num(op, "min_width", 0.05, 10) is { } width) z.MinWidth = width;
            if (J.Str(op, "pads") is { } pads) z.PadConnection = Choice(op, "pads", pads, ("thermal", ZonePadConnection.Thermal), ("solid", ZonePadConnection.Solid), ("none", ZonePadConnection.None));
            if (J.Num(op, "thermal_gap", 0, 10) is { } gap) z.ThermalGap = gap;
            if (J.Num(op, "spoke_width", 0.05, 10) is { } spoke) z.ThermalSpokeWidth = spoke;
            if (J.Str(op, "islands") is { } islands) z.IslandRemoval = Choice(op, "islands", islands, ("remove", IslandRemoval.Always), ("keep", IslandRemoval.Never), ("below_area", IslandRemoval.BelowArea));
            if (J.Num(op, "min_island_mm2", 0, 1e6) is { } area) z.MinIslandArea = area;
            ZoneFiller.FillAll(board);
            return at;
        }

        public static readonly string[] PourFields =
            { "op", "index", "net", "layer", "outline", "name", "priority", "clearance", "min_width", "pads", "thermal_gap", "spoke_width", "islands", "min_island_mm2" };

        /// <summary>A via: of its net class's size unless told, through the board unless it is to join two layers of a board that allows it.</summary>
        public static JsonNode? Via(BoardDocument board, JsonObject op)
        {
            var v = Taken(op, board.Vias, "vias", () =>
            {
                string net = ApiSession.KnownNet(board, J.ReqStr(op, "net"));
                var (d, dr) = board.ViaFor(net);
                return new Via { Net = net, X = J.ReqNum(op, "x", -1000, 3000), Y = J.ReqNum(op, "y", -1000, 3000), Diameter = d, Drill = dr };
            }, out int at);
            if (J.Str(op, "net") is { } on) v.Net = ApiSession.KnownNet(board, on);
            if (J.Num(op, "x", -1000, 3000) is { } x) v.X = x;
            if (J.Num(op, "y", -1000, 3000) is { } y) v.Y = y;
            if (J.Num(op, "diameter", 0.1, 10) is { } diameter) v.Diameter = diameter;
            if (J.Num(op, "drill", 0.05, 10) is { } drill) v.Drill = drill;
            if (v.Drill >= v.Diameter) throw ApiException.BadParam("drill", "smaller than the via's diameter");
            if (J.Str(op, "from_layer") is { } from) v.StartLayer = ApiSession.LayerOf(board, from);
            if (J.Str(op, "to_layer") is { } to) v.EndLayer = ApiSession.LayerOf(board, to);
            if (v.StartLayer == v.EndLayer) throw ApiException.BadParam("to_layer", "another layer than the via starts on");
            if (!v.IsThrough(board.LayerCount) && !board.Stackup.AllowBlindBuriedVias)
                throw ApiException.BadParam(J.Has(op, "from_layer") ? "from_layer" : "to_layer", "the board takes only through vias: allow blind and buried ones first (pcb.edit board blind_vias)");
            return at;
        }

        public static readonly string[] ViaFields = { "op", "index", "net", "x", "y", "diameter", "drill", "from_layer", "to_layer" };

        /// <summary>A track that is there: its width, its layer or its net.</summary>
        public static JsonNode? Track(BoardDocument board, JsonObject op)
        {
            var t = Taken(op, board.Tracks, "tracks", () => throw new InvalidOperationException(), out int at);
            if (J.Has(op, "points"))
            {
                var ends = Spots(op, "points", 2);
                if (ends.Count != 2) throw ApiException.BadParam("points", "one track has two ends");
                (t.X1, t.Y1, t.X2, t.Y2) = (ends[0].X, ends[0].Y, ends[1].X, ends[1].Y);
            }

            if (J.Str(op, "net") is { } net) t.Net = ApiSession.KnownNet(board, net);
            if (J.Str(op, "layer") is { } layer) t.Layer = ApiSession.LayerOf(board, layer);
            if (J.Num(op, "width", 0.05, 10) is { } width) t.Width = width;
            return at;
        }

        private static JsonNode? Pair(BoardDocument board, JsonObject op)
        {
            string p = ApiSession.KnownNet(board, J.ReqStr(op, "positive")), n = ApiSession.KnownNet(board, J.ReqStr(op, "negative"));
            if (Same(p, n)) throw ApiException.BadParam("negative", "another net than the positive one");
            var pair = board.DiffPairs.FirstOrDefault(x => Same(x.Positive, p) && Same(x.Negative, n));
            if (J.Bool(op, "remove", false))
            {
                if (pair == null) throw ApiException.Missing("pair", p + " / " + n, board.DiffPairs.Select(x => x.ToString()));
                board.DiffPairs.Remove(pair);
                return null;
            }

            if (pair == null)
            {
                if (board.DiffPairs.FirstOrDefault(x => new[] { x.Positive, x.Negative }.Any(e => Same(e, p) || Same(e, n))) is { } taken)
                    throw ApiException.BadParam("positive", "a net is half of one pair, and '" + taken + "' has one of these already");
                board.DiffPairs.Add(pair = new DiffPair { Positive = p, Negative = n });
            }

            if (J.Num(op, "gap", 0.05, 5) is { } gap) pair.Gap = gap;
            if (J.Num(op, "max_skew", 0.01, 100) is { } skew) pair.MaxSkew = skew;
            if (J.Num(op, "impedance", 0, 500) is { } ohm) pair.Impedance = ohm;
            return PairJson(board, pair, NetLengths.Measure(board));
        }

        private static JsonNode? LengthGroupOf(BoardDocument board, JsonObject op)
        {
            string name = J.ReqStr(op, "name").Trim();
            if (name.Length == 0) throw ApiException.BadParam("name", "a name");
            var g = board.LengthGroups.FirstOrDefault(x => Same(x.Name, name));
            if (J.Bool(op, "remove", false))
            {
                if (g == null) throw ApiException.Missing("length_group", name, board.LengthGroups.Select(x => x.Name));
                board.LengthGroups.Remove(g);
                return null;
            }

            var nets = J.StrList(op, "nets").Select(n => ApiSession.KnownNet(board, n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (g == null)
            {
                if (nets.Count < 2) throw ApiException.BadParam("nets", "at least two nets to hold together");
                board.LengthGroups.Add(g = new LengthGroup { Name = name });
            }

            if (J.Has(op, "nets")) g.Nets = nets.Count >= 2 ? nets : throw ApiException.BadParam("nets", "at least two nets to hold together");
            if (J.Str(op, "new_name")?.Trim() is { Length: > 0 } renamed) g.Name = renamed;
            if (J.Num(op, "tolerance", 0.01, 1000) is { } tolerance) g.Tolerance = tolerance;
            return GroupJson(g, NetLengths.Measure(board));
        }

        private static JsonNode? Tune(BoardDocument board, JsonObject op)
        {
            string net = ApiSession.KnownNet(board, J.ReqStr(op, "net"));
            var own = board.Tracks.Where(t => Same(t.Net, net)).ToList();
            if (own.Count == 0) throw ApiException.BadParam("net", "'" + net + "' has no track to lengthen yet");
            Track track;
            if (J.Has(op, "index"))
            {
                track = Taken(op, board.Tracks, "tracks", () => throw new InvalidOperationException(), out _);
                if (!own.Contains(track)) throw ApiException.BadParam("index", "that track is '" + track.Net + "', not '" + net + "'");
            }
            else track = own.OrderByDescending(t => t.Length).First();   // where the most meanders fit

            MeanderSettings? settings = null;
            if (new[] { "amplitude", "max_amplitude", "spacing", "corner" }.Any(k => J.Has(op, k)))
            {
                settings = new MeanderSettings();
                if (J.Num(op, "max_amplitude", 0.1, 50) is { } most) settings.MaxAmplitude = most;
                settings.Amplitude = J.Num(op, "amplitude", 0.1, 20) ?? Math.Min(settings.Amplitude, settings.MaxAmplitude);
                if (J.Num(op, "spacing", 0, 20) is { } spacing) settings.Spacing = spacing;
                if (J.Str(op, "corner") is { } corner)
                    settings.Corner = Choice(op, "corner", corner, Enum.GetValues(typeof(MeanderCorner)).Cast<MeanderCorner>().Select(c => (c.ToString().ToLowerInvariant(), c)).ToArray());
            }

            var r = LengthTuning.Tune(board, track, J.Num(op, "length", 0.1, 10000), settings);
            if (!r.Ok || r.Replacement == null) throw ApiException.BadParam(J.Has(op, "length") ? "length" : "net", CatalogueEnglish.Say(r.Message));
            LengthTuning.Apply(board, track, r);
            return new JsonObject { ["net"] = net, ["before_mm"] = J.N(r.Before), ["after_mm"] = J.N(r.After), ["target_mm"] = J.N(r.Target) };
        }

        private static JsonNode? RoutePair(BoardDocument board, JsonObject op)
        {
            string net = ApiSession.KnownNet(board, J.ReqStr(op, "net"));
            var pair = DiffPairRouting.PairOf(board, net) ?? throw ApiException.BadParam("net", "'" + net + "' is not half of a pair (pcb.edit pair)");
            var layer = ApiSession.LayerOf(board, J.Str(op, "layer") ?? "top");
            var from = Spot(J.Get(op, "from") ?? throw ApiException.BadParam("from", "where the pair starts, [x, y] in mm"), "from");
            var to = Spot(J.Get(op, "to") ?? throw ApiException.BadParam("to", "where it ends, [x, y] in mm"), "to");
            var start = DiffPairRouting.PadsNear(board, pair, from.X, from.Y);
            var end = DiffPairRouting.PadsNear(board, pair, to.X, to.Y);
            if (start == null || end == null) throw ApiException.BadParam("net", "the board has no pad of both halves");
            if (ReferenceEquals(start.Value.P.Pad, end.Value.P.Pad) && ReferenceEquals(start.Value.P.Component, end.Value.P.Component))
                throw ApiException.BadParam("to", "the same pads are nearest both ends (" + start.Value.P.Component.RefDes + ")");
            double width = J.Num(op, "width", 0.05, 10) ?? board.ClassFor(pair.Positive).TrackWidth;
            var r = DiffPairRouting.Route(board, pair, layer, width, (At(start.Value.P), At(start.Value.N)), J.Has(op, "points") ? Spots(op, "points", 1) : new List<PcbPoint>(), (At(end.Value.P), At(end.Value.N)));
            if (!r.Clear) throw ApiException.BadParam("points", CatalogueEnglish.Say(r.Problem ?? "Başka bir hattın bakırına çok yakın"));
            board.Tracks.AddRange(r.All);
            return new JsonObject
            {
                ["positive_mm"] = J.N(r.PositiveLength), ["negative_mm"] = J.N(r.NegativeLength), ["skew_mm"] = J.N(r.Skew),
                ["from"] = start.Value.P.Component.RefDes, ["to"] = end.Value.P.Component.RefDes
            };
        }

        private static PcbPoint At(PlacedPad p) => new PcbPoint(p.X, p.Y);

        // ------------------------------------------------------------- drawn on the board

        private static JsonNode? Text(BoardDocument board, JsonObject op)
        {
            var t = Taken(op, board.Texts, "texts", () => new BoardText { Text = J.ReqStr(op, "text"), X = J.ReqNum(op, "x"), Y = J.ReqNum(op, "y") }, out int at);
            if (J.Str(op, "text") is { } text) t.Text = text.Trim().Length > 0 ? text : throw ApiException.BadParam("text", "something to write");
            if (J.Num(op, "x", -1000, 3000) is { } x) t.X = x;
            if (J.Num(op, "y", -1000, 3000) is { } y) t.Y = y;
            if (J.Str(op, "layer") is { } layer) t.Layer = LayerNamed(layer);
            if (J.Num(op, "size", 0.3, 100) is { } size) t.Size = size;
            if (J.Num(op, "thickness", 0.01, 10) is { } thick) t.Thickness = thick;
            if (J.Int(op, "rotation") is { } turn) t.Rotation = turn % 90 == 0 ? ((turn % 360) + 360) % 360 : throw ApiException.BadParam("rotation", "a multiple of 90°");
            if (J.Num(op, "box_width", 0, 2000) is { } box) t.BoxWidth = box;
            t.Border = J.Bool(op, "border", t.Border);
            return at;
        }

        private static JsonNode? Draw(BoardDocument board, JsonObject op)
        {
            bool fresh = !J.Has(op, "index");
            var g = Taken(op, board.Graphics, "drawings", () => new BoardGraphic { Shape = ShapeNamed(op, J.ReqStr(op, "shape")) }, out int at);
            if (!fresh && J.Str(op, "shape") is { } other && ShapeNamed(op, other) != g.Shape) throw ApiException.BadParam("shape", "a drawing keeps its shape: remove it and draw another");
            var (name, shape, points) = ShapeNames.FirstOrDefault(s => s.Shape == g.Shape);
            if (J.Has(op, "points"))
            {
                var pts = Spots(op, "points", points == 0 ? 3 : points);
                if (points > 0 && pts.Count != points) throw ApiException.BadParam("points", "a " + name + " takes " + points);
                if (shape == GraphicShape.Table && g.Points.Count > 1) g.Translate(pts[0].X - g.Points[0].X, pts[0].Y - g.Points[0].Y);
                else g.Points = pts;
            }
            else if (fresh) throw ApiException.BadParam("points", "where it lies, [[x, y], …] in mm");

            if (J.Str(op, "layer") is { } layer) g.Layer = LayerNamed(layer);
            if (J.Num(op, "width", 0.01, 10) is { } width) g.Width = width;
            if (J.Has(op, "filled"))
            {
                g.Filled = J.Bool(op, "filled", false);
                if (g.Filled && !(shape is GraphicShape.Rectangle or GraphicShape.Circle or GraphicShape.Polygon)) throw ApiException.BadParam("filled", "a rectangle, a circle or a polygon can be filled");
            }

            if (shape == GraphicShape.Table) Table(g, op, fresh);
            else if (new[] { "cells", "column_widths", "row_heights", "text_size" }.FirstOrDefault(k => J.Has(op, k)) is { } stray) throw ApiException.BadParam(stray, "only a table has it");
            return at;
        }

        private static void Table(BoardGraphic g, JsonObject op, bool fresh)
        {
            if (J.Num(op, "text_size", 0, 20) is { } size) g.TextSize = size;   // 0: by the rows' height
            if (J.Has(op, "cells"))
            {
                if (!(J.Get(op, "cells") is JsonArray rows) || rows.Count == 0 || rows.Count > 200 || rows.Any(r => !(r is JsonArray)))
                    throw ApiException.BadParam("cells", "the rows, each a list of texts, 1 to 200 rows");
                int columns = rows.Max(r => ((JsonArray)r!).Count);
                if (columns < 1 || columns > 50) throw ApiException.BadParam("cells", "1 to 50 columns");
                if (g.ColumnWidths == null || g.RowHeights == null)
                {
                    var made = BoardGraphic.Table(g.Points[0].X, g.Points[0].Y, rows.Count, columns);
                    (g.ColumnWidths, g.RowHeights, g.Cells, g.Points) = (made.ColumnWidths, made.RowHeights, made.Cells, made.Points);
                }
                else g.ResizeTable(rows.Count, columns);
                for (int r = 0; r < rows.Count; r++)
                    for (int c = 0; c < columns; c++)
                    {
                        var cell = c < ((JsonArray)rows[r]!).Count ? ((JsonArray)rows[r]!)[c] : null;
                        g.SetCell(r, c, cell is JsonValue v && v.TryGetValue(out string? s) ? s! : cell == null ? string.Empty : cell.ToJsonString());
                    }
            }
            else if (fresh) throw ApiException.BadParam("cells", "a table's rows, each a list of texts");

            Widths("column_widths", g.ColumnWidths!);
            Widths("row_heights", g.RowHeights!);
            g.FitTable();

            void Widths(string name, List<double> into)
            {
                if (!J.Has(op, name)) return;
                if (!(J.Get(op, name) is JsonArray a) || a.Count != into.Count) throw ApiException.BadParam(name, "one for each, " + into.Count + " in all, in mm");
                for (int i = 0; i < a.Count; i++)
                {
                    double v = J.Item(a, i, name);
                    into[i] = v >= 0.5 && v <= 500 ? v : throw ApiException.BadParam(name + "[" + i + "]", "0.5 to 500 mm");
                }
            }
        }

        private static JsonNode? Dimension(BoardDocument board, JsonObject op)
        {
            var d = Taken(op, board.Dimensions, "dimensions", () => new BoardDimension(), out int at);
            bool fresh = !J.Has(op, "index");
            if (J.Str(op, "kind") is { } kind)
            {
                var hit = DimensionKinds.FirstOrDefault(k => Same(k.Name, kind));
                if (hit.Name == null) throw ApiException.UnknownName("kind", kind, DimensionKinds.Select(k => k.Name), "kind", "invalid_param");
                (d.Kind, d.Vertical) = (hit.Kind, hit.Vertical);
            }

            if (J.Get(op, "from") is { } a) (d.X1, d.Y1) = (Spot(a, "from").X, Spot(a, "from").Y);
            else if (fresh) throw ApiException.BadParam("from", "its first point, [x, y] in mm");
            if (J.Get(op, "to") is { } b) (d.X2, d.Y2) = (Spot(b, "to").X, Spot(b, "to").Y);
            else if (fresh) throw ApiException.BadParam("to", "its second point, [x, y] in mm");
            if (d.Span < 1e-6) throw ApiException.BadParam("to", "another point than the first");
            if (J.Num(op, "offset", -1000, 1000) is { } offset) d.Offset = offset;
            if (J.Num(op, "text_size", 0.3, 10) is { } size) d.TextSize = size;
            if (J.Str(op, "layer") is { } layer) d.Layer = LayerNamed(layer);
            if (J.Str(op, "text") is { } text) d.Text = text.Trim().Length == 0 ? null : text;
            if (d.Kind == DimensionKind.Leader && string.IsNullOrWhiteSpace(d.Text)) throw ApiException.BadParam("text", "a leader's note");
            return new JsonObject { ["index"] = at, ["measures_mm"] = d.Kind is DimensionKind.Leader or DimensionKind.Center ? null : J.N(d.Length) };
        }

        private static JsonNode? Keepout(BoardDocument board, JsonObject op)
        {
            var a = Taken(op, board.RuleAreas, "keepouts", () => new RuleArea { Outline = Closed(Spots(op, "outline", 3), "outline") }, out int at);
            if (J.Has(op, "outline")) a.Outline = Closed(Spots(op, "outline", 3), "outline");
            if (J.Str(op, "name") is { } name) a.Name = name.Trim();
            if (J.Has(op, "layers")) a.Layers = J.StrList(op, "layers").Select(l => ApiSession.LayerOf(board, l)).Distinct().ToList();
            a.NoTracks = J.Bool(op, "no_tracks", a.NoTracks);
            a.NoVias = J.Bool(op, "no_vias", a.NoVias);
            a.NoPour = J.Bool(op, "no_pours", a.NoPour);
            a.NoParts = J.Bool(op, "no_parts", a.NoParts);
            if (!(a.NoTracks || a.NoVias || a.NoPour || a.NoParts)) throw ApiException.BadParam("no_tracks", "it keeps nothing out: tracks, vias, pours or parts");
            return at;
        }

        private static readonly (string, EnclosureWall)[] Walls = { ("left", EnclosureWall.Left), ("right", EnclosureWall.Right), ("top", EnclosureWall.Top), ("bottom", EnclosureWall.Bottom) };

        private static JsonNode? Enclosure(BoardDocument board, JsonObject op)
        {
            if (J.Bool(op, "remove", false))
            {
                board.Enclosure = null;
                return null;
            }

            var e = board.Enclosure ??= BoardEnclosure.Around(board);   // as the page's: one the board and its parts fit in
            if (J.Num(op, "length", 5, 2000) is { } l) e.InnerLength = l;
            if (J.Num(op, "width", 5, 2000) is { } w) e.InnerWidth = w;
            if (J.Num(op, "height", 1, 2000) is { } h) e.InnerHeight = h;
            if (J.Num(op, "offset_x", 0, 2000) is { } x) e.OffsetX = x;
            if (J.Num(op, "offset_y", 0, 2000) is { } y) e.OffsetY = y;
            if (J.Num(op, "standoff", 0, 1000) is { } up) e.Standoff = up;
            if (J.Num(op, "lead_length", 0, 50) is { } lead) e.LeadLength = lead;
            if (J.Num(op, "margin", 0, 100) is { } margin) e.Margin = margin;
            if (J.Has(op, "openings"))
            {
                if (!(J.Get(op, "openings") is JsonArray list)) throw ApiException.BadParam("openings", "a list of {wall, position, width, bottom, height, name}");
                e.Openings = list.Select((n, i) =>
                {
                    string what = "openings[" + i + "]";
                    if (!(n is JsonObject o)) throw ApiException.BadParam(what, "expected {wall, position, width, bottom, height, name}");
                    ApiException.OnlyFields(o, what, "wall", "position", "width", "bottom", "height", "name");
                    return new EnclosureOpening
                    {
                        Wall = Choice(o, "wall", J.ReqStr(o, "wall"), Walls), Position = J.ReqNum(o, "position", -2000, 2000), Width = J.Num(o, "width", 0.1, 2000) ?? 10,
                        Bottom = J.Num(o, "bottom", 0, 2000) ?? 0, Height = J.Num(o, "height", 0.1, 2000) ?? 8, Name = J.Str(o, "name") ?? string.Empty
                    };
                }).ToList();
            }

            return EnclosureJson(e);
        }

        // ------------------------------------------------------------- picking

        private static JsonNode? Remove(BoardDocument board, JsonObject op)
        {
            var gone = new JsonObject();
            Take("tracks", board.Tracks);
            Take("vias", board.Vias);
            Take("pours", board.Zones);
            Take("holes", board.MountingHoles);
            Take("texts", board.Texts);
            Take("drawings", board.Graphics);
            Take("dimensions", board.Dimensions);
            Take("keepouts", board.RuleAreas);
            if (gone.Count == 0) throw ApiException.BadParam("op", "name what to take off: a list of indices (pcb.items) for tracks, vias, pours, holes, texts, drawings, dimensions or keepouts");
            return gone;

            void Take<T>(string name, List<T> list)
            {
                if (!J.Has(op, name)) return;
                var at = new HashSet<int>(Indices(op, name, list.Count));
                int i = 0;
                list.RemoveAll(_ => at.Contains(i++));
                gone[name] = at.Count;
            }
        }

        /// <summary>The items a group op names: parts by their designators, the rest by index.</summary>
        private static List<object> Picked(BoardDocument board, JsonObject op)
        {
            var items = J.StrList(op, "parts").Select(r => (object)(board.Find(r) ?? throw ApiException.Missing("part", r, board.Components.Select(c => c.RefDes)))).ToList();
            void Add<T>(string name, List<T> list) where T : class => items.AddRange(Indices(op, name, list.Count).Select(i => (object)list[i]));
            Add("tracks", board.Tracks);
            Add("vias", board.Vias);
            Add("pours", board.Zones);
            Add("holes", board.MountingHoles);
            Add("texts", board.Texts);
            Add("drawings", board.Graphics);
            Add("dimensions", board.Dimensions);
            return items.Count > 0 ? items : throw ApiException.BadParam("parts", "name at least one item: parts by designator, the others by index (pcb.items)");
        }

        private static List<int> Indices(JsonObject op, string name, int count)
        {
            var at = new List<int>();
            if (!J.Has(op, name)) return at;
            if (!(J.Get(op, name) is JsonArray a)) throw ApiException.BadParam(name, "a list of indices as pcb.items gives them");
            for (int i = 0; i < a.Count; i++)
            {
                double v = J.Item(a, i, name);
                if (v != Math.Floor(v) || v < 0 || v >= count) throw ApiException.BadParam(name + "[" + i + "]", count == 0 ? "the board has none" : "the board has them from 0 to " + (count - 1));
                at.Add((int)v);
            }

            return at;
        }

        /// <summary>A new item at the list's end, or the one an index names.</summary>
        public static T Taken<T>(JsonObject op, List<T> list, string what, Func<T> make, out int at)
        {
            if (J.Int(op, "index") is { } i)
            {
                if (i < 0 || i >= list.Count) throw ApiException.BadParam("index", list.Count == 0 ? "the board has no " + what : "the board's " + what + " are 0 to " + (list.Count - 1));
                at = i;
                return list[i];
            }

            var made = make();
            at = list.Count;
            list.Add(made);
            return made;
        }

        // ------------------------------------------------------------- reading

        /// <summary>What lies on the board, item by item, each with the index the edits take.</summary>
        public static JsonObject Items(BoardDocument board, ICollection<string> kinds)
        {
            var o = new JsonObject();
            void Put<T>(string kind, List<T> list, Func<T, JsonObject> say)
            {
                if (kinds.Count > 0 && !kinds.Contains(kind)) return;
                o[kind] = new JsonArray(list.Select((x, i) =>
                {
                    var j = new JsonObject { ["index"] = i };
                    foreach (var kv in say(x).ToList())
                    {
                        var v = kv.Value;
                        j[kv.Key] = v == null ? null : JsonNode.Parse(v.ToJsonString());
                    }

                    if (x != null && BoardGroups.GroupOf(x) is { } group) j["group"] = group;
                    return (JsonNode)j;
                }).ToArray());
            }

            Put("tracks", board.Tracks, t => new JsonObject { ["net"] = t.Net, ["layer"] = LayerName(t.Layer), ["from"] = P(t.X1, t.Y1), ["to"] = P(t.X2, t.Y2), ["width"] = J.N(t.Width) });
            Put("vias", board.Vias, v =>
            {
                var (from, to) = v.Span(board.LayerCount);
                return new JsonObject { ["net"] = v.Net, ["x"] = J.N(v.X), ["y"] = J.N(v.Y), ["diameter"] = J.N(v.Diameter), ["drill"] = J.N(v.Drill), ["from_layer"] = LayerName(from), ["to_layer"] = LayerName(to) };
            });
            Put("pours", board.Zones, z => new JsonObject
            {
                ["net"] = z.Net, ["layer"] = LayerName(z.Layer), ["name"] = z.Name, ["outline"] = Ps(z.IsWholeBoard ? new List<PcbPoint>() : z.Outline), ["priority"] = z.Priority, ["clearance"] = J.N(z.Clearance),
                ["min_width"] = J.N(z.MinWidth), ["pads"] = z.PadConnection.ToString().ToLowerInvariant(), ["thermal_gap"] = J.N(z.ThermalGap), ["spoke_width"] = J.N(z.ThermalSpokeWidth),
                ["islands"] = z.IslandRemoval switch { IslandRemoval.Never => "keep", IslandRemoval.BelowArea => "below_area", _ => "remove" }, ["min_island_mm2"] = J.N(z.MinIslandArea),
                ["filled_islands"] = z.FilledRegions.Count, ["copper_mm2"] = J.N(z.FilledRegions.Sum(r => Math.Abs(Polygon.Area(r.Outer)) - r.Holes.Sum(h => Math.Abs(Polygon.Area(h))))),
                ["up_to_date"] = !ZoneFiller.IsOutdated(board, z)
            });
            Put("holes", board.MountingHoles, h => new JsonObject { ["x"] = J.N(h.X), ["y"] = J.N(h.Y), ["drill"] = J.N(h.Drill), ["diameter"] = h.Plated ? J.N(h.PadDiameter) : null, ["net"] = h.Net.Length > 0 ? h.Net : null });
            Put("texts", board.Texts, t => new JsonObject
            {
                ["text"] = t.Text, ["x"] = J.N(t.X), ["y"] = J.N(t.Y), ["layer"] = LayerName(t.Layer), ["size"] = J.N(t.Size), ["thickness"] = J.N(t.Thickness), ["rotation"] = t.Rotation,
                ["box_width"] = J.N(t.BoxWidth), ["border"] = t.Border
            });
            Put("drawings", board.Graphics, g =>
            {
                var j = new JsonObject
                {
                    ["shape"] = ShapeNames.FirstOrDefault(s => s.Shape == g.Shape).Name ?? "picture", ["layer"] = LayerName(g.Layer),
                    ["points"] = Ps(g.Shape == GraphicShape.Table ? g.Points.Take(1).ToList() : g.Points), ["width"] = J.N(g.Width), ["filled"] = g.Filled
                };
                if (g.Shape != GraphicShape.Table) return j;
                j["cells"] = new JsonArray(Enumerable.Range(0, g.Rows).Select(r => (JsonNode)J.Strs(Enumerable.Range(0, g.Columns).Select(c => g.Cell(r, c)))).ToArray());
                j["column_widths"] = J.Arr(g.ColumnWidths!);
                j["row_heights"] = J.Arr(g.RowHeights!);
                j["text_size"] = J.N(g.TextSize);
                return j;
            });
            Put("dimensions", board.Dimensions, d => new JsonObject
            {
                ["kind"] = DimensionKinds.First(k => k.Kind == d.Kind && (d.Kind != DimensionKind.Orthogonal || k.Vertical == d.Vertical)).Name, ["from"] = P(d.X1, d.Y1), ["to"] = P(d.X2, d.Y2),
                ["offset"] = J.N(d.Offset), ["text_size"] = J.N(d.TextSize), ["layer"] = LayerName(d.Layer), ["text"] = d.Text, ["measures_mm"] = d.Kind is DimensionKind.Leader or DimensionKind.Center ? null : J.N(d.Length)
            });
            Put("keepouts", board.RuleAreas, a => new JsonObject
            {
                ["name"] = a.Name, ["outline"] = Ps(a.Outline), ["layers"] = J.Strs(a.Layers.Select(l => LayerName(l))), ["no_tracks"] = a.NoTracks, ["no_vias"] = a.NoVias, ["no_pours"] = a.NoPour, ["no_parts"] = a.NoParts
            });
            return o;
        }

        public static readonly string[] ItemKinds = Lists.Append("keepouts").ToArray();

        /// <summary>What the board is made and checked by: its shape and stack, the fab, the rules, the classes, pairs and groups, the checks' severities and the markers accepted.</summary>
        public static JsonObject Settings(BoardDocument board)
        {
            var st = board.Stackup;
            var lengths = NetLengths.Measure(board);
            return new JsonObject
            {
                ["board"] = new JsonObject
                {
                    ["width"] = J.N(board.Width), ["height"] = J.N(board.Height), ["corner_radius"] = J.N(board.CornerRadius),
                    ["outline"] = new JsonArray(board.Outline.Select(c => (JsonNode)new JsonArray(J.N(c.X), J.N(c.Y), J.N(c.Radius))).ToArray()),
                    ["layers"] = board.LayerCount, ["thickness"] = J.N(st.Thickness), ["outer_copper_um"] = J.N(board.Rules.CopperThicknessUm), ["inner_copper_um"] = J.N(st.InnerCopperUm),
                    ["dielectric"] = st.Dielectric, ["dielectric_constant"] = J.N(st.DielectricConstant), ["loss_tangent"] = J.N(st.LossTangent), ["prepreg"] = J.N(st.PrepregThickness),
                    ["finish"] = st.Finish, ["mask_color"] = st.MaskColor, ["blind_vias"] = st.AllowBlindBuriedVias, ["fab"] = board.Fab.Length > 0 ? board.Fab : null,
                    ["file_origin"] = board.AuxOrigin is { } f ? P(f.X, f.Y) : null, ["grid_origin"] = board.GridOrigin is { } g ? P(g.X, g.Y) : null
                },
                ["stack"] = new JsonArray(st.Build(board.Rules.CopperThicknessUm).Select(l => (JsonNode)new JsonObject { ["name"] = l.Name, ["type"] = l.Type, ["thickness"] = J.N(l.Thickness) }).ToArray()),
                ["thinnest_mm"] = J.N(st.MinimumThickness(board.Rules.CopperThicknessUm)),
                ["rules"] = RulesJson(board.Rules),
                ["net_classes"] = new JsonArray(board.NetClasses.Select(c => (JsonNode)ClassJson(board, c)).ToArray()),
                ["pairs"] = new JsonArray(board.DiffPairs.Select(p => (JsonNode)PairJson(board, p, lengths)).ToArray()),
                ["length_groups"] = new JsonArray(board.LengthGroups.Select(x => (JsonNode)GroupJson(x, lengths)).ToArray()),
                ["teardrops"] = new JsonObject
                {
                    ["enabled"] = board.Teardrops.Enabled, ["length_ratio"] = J.N(board.Teardrops.LengthRatio), ["max_length"] = J.N(board.Teardrops.MaxLength), ["width_ratio"] = J.N(board.Teardrops.WidthRatio),
                    ["max_width"] = J.N(board.Teardrops.MaxWidth), ["curved"] = board.Teardrops.Curved, ["on_vias"] = board.Teardrops.OnVias, ["on_pads"] = board.Teardrops.OnPads
                },
                ["enclosure"] = board.Enclosure == null ? null : EnclosureJson(board.Enclosure),
                ["net_colors"] = new JsonObject(board.NetColors.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, kv.Value))),
                ["checks"] = new JsonArray(DrcRuleCatalog.Rules.Select(r => (JsonNode)new JsonObject
                {
                    ["rule"] = CatalogueEnglish.Say(r.Rule), ["about"] = CatalogueEnglish.Say(r.Description),
                    ["default"] = r.Default switch { DrcSeverity.Error => "error", DrcSeverity.Warning => "warning", _ => "by_case" },
                    ["severity"] = DrcPolicy.SeverityOf(board, r.Rule).ToString().ToLowerInvariant()
                }).ToArray()),
                ["accepted"] = new JsonArray(board.DrcExclusions.Select(e => (JsonNode)new JsonObject
                {
                    ["rule"] = CatalogueEnglish.Say(e.Rule), ["x"] = J.N(e.X), ["y"] = J.N(e.Y), ["comment"] = e.Comment
                }).ToArray())
            };
        }

        /// <summary>[kart-api] The board counted and measured: its area, parts, pads, vias, drills, and every net's and pair's length and delay.</summary>
        public static JsonObject Report(BoardDocument board)
        {
            var s = BoardStatistics.Of(board);
            var lengths = NetLengths.Measure(board);
            return new JsonObject
            {
                ["area_mm2"] = J.N(s.Area),
                ["parts"] = new JsonObject { ["top"] = s.PartsTop, ["bottom"] = s.PartsBottom, ["through_hole"] = s.PartsThroughHole, ["smd"] = s.PartsSmd },
                ["pads"] = new JsonObject { ["through_hole"] = s.PadsThroughHole, ["smd"] = s.PadsSmd, ["non_plated"] = s.PadsNonPlated },
                ["vias"] = new JsonObject { ["through"] = s.ViasThrough, ["blind_or_buried"] = s.ViasBlindBuried },
                ["track_mm"] = J.N(s.TrackLength),
                ["track_mm_by_layer"] = new JsonObject(s.LengthByLayer.OrderBy(kv => PcbLayers.StackIndex(kv.Key, board.LayerCount)).Select(kv => new KeyValuePair<string, JsonNode?>(LayerName(kv.Key), J.N(kv.Value)))),
                ["drills"] = new JsonArray(s.Drills.Select(d => (JsonNode)new JsonObject
                {
                    ["diameter"] = J.N(d.Diameter), ["plated"] = d.Plated, ["for"] = d.Kind switch { "ped" => "pad", "via" => "via", _ => "mounting_hole" }, ["count"] = d.Count
                }).ToArray()),
                ["nets"] = new JsonArray(board.NetNames().OrderBy(n => n, StringComparer.Ordinal).Select(n =>
                {
                    double length = lengths.TryGetValue(n, out double l) ? l : 0;
                    var o = new JsonObject { ["net"] = n, ["length_mm"] = J.N(length), ["delay_ps"] = J.N(length > 0 ? LengthTuning.Delay(board, n) : 0), ["net_class"] = board.ClassNameFor(n) };
                    if (LengthTuning.TargetFor(board, n, lengths) is { } goal) o["target_mm"] = J.N(goal.Length);
                    return (JsonNode)o;
                }).ToArray()),
                ["pairs"] = new JsonArray(board.DiffPairs.Select(p => (JsonNode)PairJson(board, p, lengths)).ToArray()),
                ["length_groups"] = new JsonArray(board.LengthGroups.Select(g => (JsonNode)GroupJson(g, lengths)).ToArray()),
            };
        }

        /// <summary>[kart-api] A track's impedance on the board's own stack, or the width that gives a wanted one; with a gap, a pair's.</summary>
        public static JsonObject ImpedanceOf(BoardDocument board, JsonObject? p)
        {
            var layer = ApiSession.LayerOf(board, J.Str(p, "layer") ?? "top");
            double? width = J.Num(p, "width", 0.02, 20), target = J.Num(p, "target_ohm", 5, 500), gap = J.Num(p, "gap", 0.02, 50);
            if (width == null && target == null) throw ApiException.BadParam("width", "a track's width (mm), or target_ohm: the impedance to find it for");
            var o = new JsonObject { ["layer"] = LayerName(layer) };
            if (width == null)
            {
                width = gap is { } g ? Impedance.PairWidthFor(board, layer, g, target!.Value) : Impedance.WidthFor(board, layer, target!.Value);
                double got = Of(board, layer, width.Value, gap);
                if (Math.Abs(got - target.Value) > 0.005 * target.Value)
                    throw ApiException.BadParam("target_ohm", "no width from 0.02 to 20 mm gives it on this layer of this stack (the nearest is " + got.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " ohm)");
            }
            else if (target != null)
            {
                if (gap != null) throw ApiException.BadParam("gap", "with a width and a target the gap is what is found: leave it out");
                double found = Impedance.GapFor(board, layer, width.Value, target.Value);
                if (double.IsNaN(found)) throw ApiException.BadParam("target_ohm", "no gap gives a pair of this width that differential impedance on this layer");
                gap = found;
            }

            var z = Impedance.OfTrack(board, layer, width.Value);
            o["width"] = J.N(width.Value);
            o["ohm"] = J.N(z.Z0);
            if (gap != null)
            {
                o["gap"] = J.N(gap.Value);
                o["differential_ohm"] = J.N(Impedance.Differential(z.Z0, gap.Value, z));
            }

            o["kind"] = z.Stripline ? "stripline" : "microstrip";
            o["effective_permittivity"] = J.N(z.EpsEff);
            o["delay_ps_per_mm"] = J.N(LengthTuning.PsPerMm(board, layer, width.Value));
            return o;
        }

        private static double Of(BoardDocument board, CopperLayer layer, double width, double? gap)
        {
            var z = Impedance.OfTrack(board, layer, width);
            return gap is { } g ? Impedance.Differential(z.Z0, g, z) : z.Z0;
        }

        private static JsonObject RulesJson(DesignRules r) => new JsonObject
        {
            ["min_track"] = J.N(r.MinTrackWidth), ["min_drill"] = J.N(r.MinDrill), ["min_ring"] = J.N(r.MinAnnularRing), ["min_via_ring"] = r.MinViaAnnularRing > 0 ? J.N(r.MinViaAnnularRing) : null, ["hole_to_hole"] = J.N(r.MinHoleToHole),
            ["via_hole_to_hole"] = r.MinViaHoleToHole > 0 ? J.N(r.MinViaHoleToHole) : null, ["edge_clearance"] = J.N(r.EdgeClearance), ["hole_clearance"] = J.N(r.HoleClearance), ["grid"] = J.N(r.RoutingGrid), ["temp_rise_c"] = J.N(r.AllowedTempRiseC)
        };

        private static JsonObject ClassJson(BoardDocument board, NetClass c) => new JsonObject
        {
            ["name"] = c.Name, ["clearance"] = J.N(c.Clearance), ["track_width"] = J.N(c.TrackWidth), ["via_diameter"] = J.N(c.ViaDiameter), ["via_drill"] = J.N(c.ViaDrill), ["impedance"] = J.N(c.Impedance),
            ["nets"] = J.Strs(board.NetNames().Where(n => ReferenceEquals(board.ClassFor(n), c)).OrderBy(n => n, StringComparer.Ordinal))
        };

        private static JsonObject PairJson(BoardDocument board, DiffPair p, Dictionary<string, double> lengths)
        {
            var r = NetLengths.Analyze(board, p, lengths);
            return new JsonObject
            {
                ["positive"] = p.Positive, ["negative"] = p.Negative, ["gap"] = J.N(p.Gap), ["max_skew"] = J.N(p.MaxSkew), ["impedance"] = J.N(p.Impedance),
                ["positive_mm"] = J.N(r.PositiveLength), ["negative_mm"] = J.N(r.NegativeLength), ["skew_mm"] = J.N(r.Skew), ["coupled"] = J.N(r.Coupled), ["mean_gap"] = J.N(r.MeanGap)
            };
        }

        private static JsonObject GroupJson(LengthGroup g, Dictionary<string, double> lengths)
        {
            var known = g.Nets.Where(lengths.ContainsKey).Select(n => lengths[n]).ToList();
            return new JsonObject
            {
                ["name"] = g.Name, ["nets"] = J.Strs(g.Nets), ["tolerance"] = J.N(g.Tolerance), ["spread_mm"] = known.Count >= 2 ? J.N(known.Max() - known.Min()) : null
            };
        }

        private static JsonObject EnclosureJson(BoardEnclosure e) => new JsonObject
        {
            ["length"] = J.N(e.InnerLength), ["width"] = J.N(e.InnerWidth), ["height"] = J.N(e.InnerHeight), ["offset_x"] = J.N(e.OffsetX), ["offset_y"] = J.N(e.OffsetY), ["standoff"] = J.N(e.Standoff),
            ["lead_length"] = J.N(e.LeadLength), ["margin"] = J.N(e.Margin),
            ["openings"] = new JsonArray(e.Openings.Select(o => (JsonNode)new JsonObject
            {
                ["wall"] = o.Wall.ToString().ToLowerInvariant(), ["position"] = J.N(o.Position), ["width"] = J.N(o.Width), ["bottom"] = J.N(o.Bottom), ["height"] = J.N(o.Height), ["name"] = o.Name
            }).ToArray())
        };

        // ------------------------------------------------------------- small readers

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Mm(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        private static JsonArray P(double x, double y) => new JsonArray(J.N(x), J.N(y));

        private static JsonArray Ps(IEnumerable<PcbPoint> points) => new JsonArray(points.Select(p => (JsonNode)P(p.X, p.Y)).ToArray());

        public static string LayerName(CopperLayer l) => l.ToString().ToLowerInvariant();

        private static string LayerName(GraphicLayer l) => GraphicLayers.First(x => x.Layer == l).Name;

        private static GraphicLayer LayerNamed(string name)
        {
            var hit = GraphicLayers.Where(l => Same(l.Name, name.Trim())).ToList();
            return hit.Count > 0 ? hit[0].Layer : throw ApiException.UnknownName("layer", name, GraphicLayers.Select(l => l.Name), "layer", "invalid_param");
        }

        private static GraphicShape ShapeNamed(JsonObject op, string name)
        {
            var hit = ShapeNames.Where(s => Same(s.Name, name.Trim())).ToList();
            return hit.Count > 0 ? hit[0].Shape : throw ApiException.UnknownName("shape", name, ShapeNames.Select(s => s.Name), "shape", "invalid_param");
        }

        private static string Named(string param, string typed, IEnumerable<string> names) =>
            names.FirstOrDefault(n => Same(n, typed.Trim())) ?? throw ApiException.UnknownName(param.Replace('_', ' '), typed, names, param, "invalid_param");

        private static T Choice<T>(JsonObject op, string param, string typed, params (string Name, T Value)[] choices)
        {
            foreach (var c in choices)
                if (Same(c.Name, typed.Trim())) return c.Value;
            throw ApiException.UnknownName(param, typed, choices.Select(c => c.Name), param, "invalid_param");
        }

        private static OutlinePoint Corner(JsonNode? n, string what)
        {
            if (!(n is JsonArray a) || a.Count < 2 || a.Count > 3 || !J.TryNumber(a[0], out double x) || !J.TryNumber(a[1], out double y)) throw ApiException.BadParam(what, "expected [x, y] or [x, y, radius] in mm");
            double r = 0;
            if (a.Count == 3 && (!J.TryNumber(a[2], out r) || r < 0 || r > 100)) throw ApiException.BadParam(what, "a corner's radius is 0 to 100 mm");
            if (Math.Abs(x) > 3000 || Math.Abs(y) > 3000) throw ApiException.BadParam(what, "within 3000 mm of the board's corner");
            return new OutlinePoint(x, y, r);
        }

        private static PcbPoint Spot(JsonNode? n, string what)
        {
            if (!(n is JsonArray a) || a.Count != 2 || !J.TryNumber(a[0], out double x) || !J.TryNumber(a[1], out double y)) throw ApiException.BadParam(what, "expected [x, y] in mm");
            if (Math.Abs(x) > 3000 || Math.Abs(y) > 3000) throw ApiException.BadParam(what, "within 3000 mm of the board's corner");
            return new PcbPoint(x, y);
        }

        private static List<PcbPoint> Spots(JsonObject op, string name, int least)
        {
            if (!(J.Get(op, name) is JsonArray a) || a.Count < least || a.Count > 10000) throw ApiException.BadParam(name, "at least " + least + " points [[x, y], …] in mm");
            return a.Select((n, i) => Spot(n, name + "[" + i + "]")).ToList();
        }

        /// <summary>A closed outline that bounds something and does not cross itself.</summary>
        private static List<PcbPoint> Closed(List<PcbPoint> p, string name)
        {
            int n = p.Count;
            for (int i = 0; i < n; i++)
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;   // neighbours meet at their corner
                    if (Crosses(p[i], p[(i + 1) % n], p[j], p[(j + 1) % n])) throw ApiException.BadParam(name, "its sides " + i + " and " + j + " cross");
                }

            return n >= 3 && Math.Abs(Polygon.Area(p)) >= 1e-3 ? p : throw ApiException.BadParam(name, "at least three corners round an area");
        }

        private static bool Crosses(PcbPoint a, PcbPoint b, PcbPoint c, PcbPoint d)
        {
            static double Side(PcbPoint o, PcbPoint u, PcbPoint v) => (u.X - o.X) * (v.Y - o.Y) - (u.Y - o.Y) * (v.X - o.X);
            double s1 = Side(a, b, c), s2 = Side(a, b, d), s3 = Side(c, d, a), s4 = Side(c, d, b);
            return s1 * s2 < 0 && s3 * s4 < 0;
        }
    }
}
