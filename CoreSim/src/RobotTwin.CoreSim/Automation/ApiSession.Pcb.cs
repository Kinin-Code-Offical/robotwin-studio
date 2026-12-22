using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d12-6] The circuit draft's board built through the API, as the PCB page builds it: pcb.layout brings the board up to
    /// date with the schematic (a footprint for every part, the nets) and places what is new; pcb.edit places parts, draws
    /// tracks and vias, sizes the board and routes nets, all or none; pcb.get reads it back with what is still unrouted;
    /// pcb.drc checks it as the page does; pcb.gerber writes the fabrication files. circuit.save keeps the board in the .rwproj.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPcbMethods()
        {
            Add("pcb.layout", "{width? mm, height? mm, layers?, place?=true} → pcb.get — brings the board in step with the schematic and places the new parts", p =>
            {
                var sch = Draft.Schematic;
                bool fresh = sch.Board == null;
                var board = BoardDocument.Synchronize(sch, _host.Library, sch.Board);
                if (J.Num(p, "width", 5, 2000) is { } w) board.Width = w;
                if (J.Num(p, "height", 5, 2000) is { } h) board.Height = h;
                if (J.Int(p, "layers") is { } layers)
                {
                    if (layers != 2 && layers != 4 && layers != 6) throw ApiException.BadParam("layers", "2, 4 or 6 copper layers");
                    board.Stackup.CopperLayers = layers;
                }

                if (J.Bool(p, "place", true))
                {
                    // what has no place yet is placed around what has one; a new board is placed whole and sized to its parts
                    var unplaced = board.Components.Where(c => c.X == 0 && c.Y == 0).ToList();
                    if (unplaced.Count > 0)
                    {
                        foreach (var c in board.Components) c.Locked = !fresh && !unplaced.Contains(c);
                        AutoPlacer.Place(board, allowResize: fresh && J.Num(p, "width") == null && J.Num(p, "height") == null);
                        foreach (var c in board.Components) c.Locked = false;
                    }
                }

                sch.Board = board;
                return PcbJson(board);
            });
            Add("pcb.edit", "{ops:[{op: place|track|via|board|route|clear, …}], dry_run?} → pcb.get — all or nothing", PcbEdit);
            Add("pcb.get", "→ {width, height, layers, components[{ref, footprint, x, y, rotation, side}], nets[{name, pads, routed}], tracks, vias, unrouted[]}", p => PcbJson(DraftBoard()));
            Add("pcb.drc", "→ {errors, warnings, violations[{severity, rule, message, x, y, net}]} — the board's design rule check", p =>
            {
                var v = DesignRuleChecker.Check(DraftBoard());
                return new JsonObject
                {
                    ["errors"] = v.Count(x => x.Severity == DrcSeverity.Error),
                    ["warnings"] = v.Count(x => x.Severity == DrcSeverity.Warning),
                    ["violations"] = new JsonArray(v.Select(x => (JsonNode)new JsonObject
                    {
                        ["severity"] = x.Severity == DrcSeverity.Error ? "error" : "warning", ["rule"] = x.Rule, ["message"] = x.Message,
                        ["x"] = J.N(x.X), ["y"] = J.N(x.Y), ["net"] = x.Net
                    }).ToArray())
                };
            });
            Add("pcb.gerber", "{path} → {path, files[]} — writes the Gerber, drill and placement files as a .zip", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ".zip");
                var board = DraftBoard();
                string name = string.IsNullOrWhiteSpace(Draft.Schematic.Title) ? "robotwin" : Draft.Schematic.Title;
                GerberExporter.WriteZip(board, path, name);
                return new JsonObject { ["path"] = path, ["files"] = J.Strs(GerberExporter.Generate(board, name).Keys.OrderBy(k => k, StringComparer.Ordinal)) };
            });
        }

        private BoardDocument DraftBoard() =>
            Draft.Schematic.Board ?? throw new ApiException(ApiException.NotLoaded, "The draft has no board yet: call pcb.layout first", "no_board");

        private JsonNode PcbEdit(JsonObject? p)
        {
            DraftBoard();
            if (!(J.Get(p, "ops") is JsonArray ops) || ops.Count == 0) throw ApiException.BadParam("ops", "expected a list of edits");
            if (ops.Count > 500) throw ApiException.BadParam("ops", "at most 500 edits in one request");
            var pkg = CopyOf(Draft);
            var board = pkg.Schematic.Board!;
            var results = new JsonArray();
            for (int i = 0; i < ops.Count; i++)
            {
                if (!(ops[i] is JsonObject op)) throw ApiException.BadParam("ops[" + i + "]", "expected an edit (an object)");
                try
                {
                    results.Add(PcbOp(board, op));
                }
                catch (ApiException ex)
                {
                    throw ex.Prefixed("ops[" + i + "]: ");
                }
            }

            if (J.Bool(p, "dry_run", false)) return new JsonObject { ["dry_run"] = true, ["results"] = results };   // [api-atomik] checked, not applied
            Remember(new EditState { Kind = "circuit", Package = Draft.ToBytes() });
            _draft = pkg;
            var json = (JsonObject)PcbJson(board);
            json["results"] = results;
            return json;
        }

        private static readonly Dictionary<string, string[]> PcbFields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["place"] = new[] { "op", "ref", "x", "y", "rotation", "side", "locked" },
            ["track"] = new[] { "op", "net", "points", "layer", "width" },
            ["via"] = new[] { "op", "net", "x", "y", "diameter", "drill" },
            ["board"] = new[] { "op", "width", "height", "layers", "corner_radius" },
            ["route"] = new[] { "op", "nets" },
            ["clear"] = new[] { "op", "net" },
        };

        private JsonNode? PcbOp(BoardDocument board, JsonObject op)
        {
            string kind = J.ReqStr(op, "op");
            if (!PcbFields.TryGetValue(kind, out var fields)) throw ApiException.Missing("op", kind, PcbFields.Keys);
            ApiException.OnlyFields(op, "'" + kind + "'", fields);   // [api-fields]
            switch (kind)
            {
                case "place":
                {
                    string r = J.ReqStr(op, "ref");
                    var c = board.Find(r) ?? throw ApiException.Missing("part", r, board.Components.Select(x => x.RefDes));
                    c.X = J.ReqNum(op, "x", -1000, 3000);
                    c.Y = J.ReqNum(op, "y", -1000, 3000);
                    if (J.Int(op, "rotation") is { } rot)
                    {
                        if (rot % 90 != 0) throw ApiException.BadParam("rotation", "a multiple of 90°");
                        c.Rotation = ((rot % 360) + 360) % 360;
                    }

                    if (J.Str(op, "side") is { } side)
                        c.Side = side.Trim().ToLowerInvariant() switch
                        {
                            "top" => CopperLayer.Top,
                            "bottom" => CopperLayer.Bottom,
                            _ => throw ApiException.BadParam("side", "top or bottom")
                        };
                    c.Locked = J.Bool(op, "locked", c.Locked);
                    return c.RefDes;
                }

                case "track":
                {
                    string net = KnownNet(board, J.ReqStr(op, "net"));
                    var layer = LayerOf(board, J.Str(op, "layer") ?? "top");
                    double width = J.Num(op, "width", 0.05, 10) ?? board.ClassFor(net).TrackWidth;
                    if (!(J.Get(op, "points") is JsonArray pts) || pts.Count < 2) throw ApiException.BadParam("points", "at least two points [[x, y], …] in mm");
                    var xy = pts.Select((n, i) => n is JsonArray a && a.Count == 2 && a[0] is JsonValue vx && a[1] is JsonValue vy && vx.TryGetValue(out double x) && vy.TryGetValue(out double y)
                        ? (x, y) : throw ApiException.BadParam("points[" + i + "]", "expected [x, y] in mm")).ToList();
                    for (int i = 0; i + 1 < xy.Count; i++)
                        board.Tracks.Add(new Track { Net = net, Layer = layer, X1 = xy[i].x, Y1 = xy[i].y, X2 = xy[i + 1].x, Y2 = xy[i + 1].y, Width = width });
                    return xy.Count - 1;
                }

                case "via":
                {
                    var v = new Via { Net = KnownNet(board, J.ReqStr(op, "net")), X = J.ReqNum(op, "x"), Y = J.ReqNum(op, "y") };
                    if (J.Num(op, "diameter", 0.2, 5) is { } d) v.Diameter = d;
                    if (J.Num(op, "drill", 0.1, 4) is { } dr) v.Drill = dr;
                    if (v.Drill >= v.Diameter) throw ApiException.BadParam("drill", "smaller than the via's diameter");
                    board.Vias.Add(v);
                    return board.Vias.Count;
                }

                case "board":
                {
                    if (J.Num(op, "width", 5, 2000) is { } w) board.Width = w;
                    if (J.Num(op, "height", 5, 2000) is { } h) board.Height = h;
                    if (J.Num(op, "corner_radius", 0, 100) is { } cr) board.CornerRadius = cr;
                    if (J.Int(op, "layers") is { } l)
                    {
                        if (l != 2 && l != 4 && l != 6) throw ApiException.BadParam("layers", "2, 4 or 6 copper layers");
                        board.Stackup.CopperLayers = l;
                    }

                    return null;
                }

                case "route":
                {
                    // the PCB page's router: a grid maze over the copper layers, rip-up and retry
                    var router = new AutoRouter(board);
                    var nets = J.StrList(op, "nets");
                    foreach (var n in nets) KnownNet(board, n);
                    var result = nets.Count > 0 ? router.RouteNets(nets) : router.Route(clearExisting: false);
                    return new JsonObject
                    {
                        ["connections"] = result.Connections, ["routed"] = result.Routed, ["vias"] = result.ViasAdded,
                        ["length_mm"] = J.N(result.TotalLength), ["failed"] = J.Strs(result.Failed)
                    };
                }

                case "clear":
                {
                    string? net = J.Str(op, "net");
                    if (net != null) KnownNet(board, net);
                    int before = board.Tracks.Count + board.Vias.Count;
                    board.Tracks.RemoveAll(t => net == null || string.Equals(t.Net, net, StringComparison.OrdinalIgnoreCase));
                    board.Vias.RemoveAll(v => net == null || string.Equals(v.Net, net, StringComparison.OrdinalIgnoreCase));
                    return before - board.Tracks.Count - board.Vias.Count;
                }
            }

            return null;
        }

        private static string KnownNet(BoardDocument board, string net)
        {
            var names = board.NetNames().ToList();
            return names.FirstOrDefault(n => string.Equals(n, net, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("net", net, names);
        }

        private static CopperLayer LayerOf(BoardDocument board, string name)
        {
            var layers = board.CopperLayers();
            var hit = layers.Where(l => string.Equals(l.ToString(), name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (hit.Count == 0) throw ApiException.Missing("layer", name, layers.Select(l => l.ToString().ToLowerInvariant()));
            return hit[0];
        }

        private static JsonNode PcbJson(BoardDocument board)
        {
            var conn = BoardConnectivity.Build(board);
            var unrouted = conn.Unrouted();
            var pads = board.Pads().Where(x => !string.IsNullOrEmpty(x.Net)).GroupBy(x => x.Net, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var open = new HashSet<string>(unrouted.Select(u => u.Net), StringComparer.OrdinalIgnoreCase);
            return new JsonObject
            {
                ["width"] = J.N(board.Width), ["height"] = J.N(board.Height), ["layers"] = board.LayerCount,
                ["components"] = new JsonArray(board.Components.Select(c => (JsonNode)new JsonObject
                {
                    ["ref"] = c.RefDes, ["footprint"] = c.FootprintId, ["x"] = J.N(c.X), ["y"] = J.N(c.Y), ["rotation"] = c.Rotation,
                    ["side"] = c.Side == CopperLayer.Bottom ? "bottom" : "top"
                }).ToArray()),
                ["nets"] = new JsonArray(board.NetNames().OrderBy(n => n, StringComparer.Ordinal).Select(n => (JsonNode)new JsonObject
                {
                    ["name"] = n, ["pads"] = pads.TryGetValue(n, out int k) ? k : 0, ["routed"] = !open.Contains(n)
                }).ToArray()),
                ["tracks"] = board.Tracks.Count,
                ["vias"] = board.Vias.Count,
                ["unrouted"] = J.Strs(open.OrderBy(n => n, StringComparer.Ordinal))
            };
        }
    }
}
