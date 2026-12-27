using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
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
            Add("pcb.layout", "{board?, width? mm, height? mm, layers?, place?=true} → pcb.get — brings the board in step with the schematic and places the new parts; board: one of the draft's boards, the main one when it is left out", p =>
            {
                var pkg = CopyOf(Draft);   // [kart-api] refused, the draft stays as it was
                var sch = pkg.Schematic;
                string? name = BoardParam(sch, p);
                var had = MultiBoard.Existing(sch, name);
                bool fresh = had == null;
                var board = BoardDocument.Synchronize(sch, _host.Library, had ?? (name == null ? null : new BoardDocument { Name = name }));
                board.Untouched = false;
                BoardEditing.Size(board, p);
                if (J.Int(p, "layers") is { } layers) BoardEditing.SetLayers(board, layers);

                if (J.Bool(p, "place", true))
                {
                    // what has no place yet is placed around what has one; a new board is placed whole and sized to its parts
                    var unplaced = board.Components.Where(c => c.X == 0 && c.Y == 0).ToList();
                    if (unplaced.Count > 0)
                    {
                        var held = new HashSet<BoardComponent>(board.Components.Where(c => c.Locked));
                        foreach (var c in board.Components) c.Locked = !fresh && !unplaced.Contains(c);
                        AutoPlacer.Place(board, allowResize: fresh && J.Num(p, "width") == null && J.Num(p, "height") == null);
                        foreach (var c in board.Components) c.Locked = held.Contains(c);
                    }
                }

                if (name == null) sch.Board = board;
                else if (sch.ExtraBoards.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)) is { } extra) extra.Document = board;
                else sch.ExtraBoards.Add(new ExtraBoard { Name = name, Document = board });
                if (!fresh && board.Zones.Count > 0) ZoneFiller.RefillOutdated(board);
                Remember(new EditState { Kind = "circuit", Package = Draft.ToBytes() });
                _draft = pkg;
                return PcbJson(sch, name, board);
            });
            Add("pcb.edit", "{ops:[{op: place|track|via|hole|pour|board|route|clear|rules|net_class|severity|accept|text|draw|dimension|keepout|pair|length_group|teardrops|enclosure|net_color|tune|route_pair|arrange|remove|group|ungroup, …}], board?, dry_run?} → pcb.get — all or nothing; the pours are filled again at its end", PcbEdit);
            Add("pcb.get", "{board?} → {name, width, height, layers, thickness, components[{ref, footprint, x, y, rotation, side, locked?, group?}], nets[{name, pads, routed}], tracks, vias, holes, pours, unrouted[]}", p => PcbJson(Draft.Schematic, BoardParam(Draft.Schematic, p), DraftBoard(p)));
            Add("pcb.items", "{board?, kinds?: [tracks|vias|pours|holes|texts|drawings|dimensions|keepouts]} → {tracks[{index, net, layer, from, to, width}], vias[], pours[], holes[], texts[], drawings[], dimensions[], keepouts[]} — what lies on the board, each with the index pcb.edit takes", p =>
            {
                var kinds = J.StrList(p, "kinds").Select(k => k.Trim().ToLowerInvariant()).ToList();
                foreach (var k in kinds)
                    if (!BoardEditing.ItemKinds.Contains(k)) throw ApiException.UnknownName("kind", k, BoardEditing.ItemKinds, "kinds", "invalid_param");
                return BoardEditing.Items(DraftBoard(p), kinds);
            });
            Add("pcb.settings", "{board?} → {board, stack[], thinnest_mm, rules, net_classes[], pairs[], length_groups[], teardrops, enclosure, net_colors, checks[{rule, about, default, severity}], accepted[{rule, x, y, comment}]} — what the board is made and checked by", p => BoardEditing.Settings(DraftBoard(p)));
            Add("pcb.report", "{board?} → {area_mm2, parts, pads, vias, track_mm, track_mm_by_layer, drills[], nets[{net, length_mm, delay_ps, net_class, target_mm?}], pairs[], length_groups[]} — the board counted and measured", p => BoardEditing.Report(DraftBoard(p)));
            Add("pcb.impedance", "{board?, layer?=top, width? mm, target_ohm?, gap? mm} → {layer, width, ohm, gap?, differential_ohm?, kind, effective_permittivity, delay_ps_per_mm} — a track's impedance on the board's stack, or the width that gives target_ohm; with gap a pair's; with width and target_ohm the pair's gap", p => BoardEditing.ImpedanceOf(DraftBoard(p), p));
            Add("pcb.drc", "{board?, currents?: {<net>: A}, refill?=true, dfm?=false} → {errors, warnings, violations[{severity, rule, message, x, y, net, layer}], accepted[{severity, rule, message, x, y, net, layer, comment}], ignored: {<rule>: n}} — the board's design rule check with its own severities and accepted markers; refill: the pours as they would be filled now; dfm: the fab's and the test's concerns too; with the nets' currents, the tracks and vias too thin for them too", p =>
            {
                var board = DraftBoard(p);
                var checkedNow = DrcPolicy.Apply(board, BoardEditing.Check(board, NetCurrents(p, board), J.Bool(p, "refill", true), J.Bool(p, "dfm", false)));
                var v = checkedNow.Shown;
                JsonObject Marker(DrcViolation x) => new JsonObject
                {
                    ["severity"] = x.Severity == DrcSeverity.Error ? "error" : "warning", ["rule"] = CatalogueEnglish.Say(x.Rule), ["message"] = CatalogueEnglish.Say(x.Message),
                    ["x"] = J.N(x.X), ["y"] = J.N(x.Y), ["net"] = x.Net, ["layer"] = x.Layer is { } l ? BoardEditing.LayerName(l) : null
                };
                return new JsonObject
                {
                    ["errors"] = checkedNow.Errors,
                    ["warnings"] = checkedNow.Warnings,
                    ["violations"] = new JsonArray(v.Select(x => (JsonNode)Marker(x)).ToArray()),
                    ["accepted"] = new JsonArray(checkedNow.Excluded.Select(x =>
                    {
                        var marker = Marker(x.Violation);
                        marker["comment"] = x.Exclusion.Comment;
                        return (JsonNode)marker;
                    }).ToArray()),
                    ["ignored"] = new JsonObject(checkedNow.Ignored.Select(kv => new KeyValuePair<string, JsonNode?>(CatalogueEnglish.Say(kv.Key), kv.Value)))
                };
            });
            Add("pcb.readiness", "{board?} → {ready, checks[{name, state: pass|warning|fail|not_checked, detail}]} — whether the board can go to the fab: size, stack, rules, connections, pours, drills, the files read back, parts list", p =>
            {
                var items = FabReadiness.Check(DraftBoard(p), FabName(p), Variants.FittingOf(Draft.Schematic, _host.Library));
                return new JsonObject
                {
                    ["ready"] = FabReadiness.Ready(items),
                    ["checks"] = new JsonArray(items.Select(i => (JsonNode)new JsonObject
                    {
                        ["name"] = CatalogueEnglish.Say(i.Name),
                        ["state"] = i.State switch { ReadinessState.Pass => "pass", ReadinessState.Warning => "warning", ReadinessState.Fail => "fail", _ => "not_checked" },
                        ["detail"] = CatalogueEnglish.Say(i.Detail)
                    }).ToArray())
                };
            });
            Add("pcb.gerber", "{path, board?} → {path, files[]} — writes the Gerber, drill and placement files as a .zip", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ".zip");
                var board = FabBoard(p);
                string name = FabName(p);
                var fitting = Variants.FittingOf(Draft.Schematic, _host.Library);   // [varyant-her-yerde] the chosen alternative's list and places
                GerberExporter.WriteZip(board, path, name, fitting);
                return new JsonObject { ["path"] = path, ["files"] = J.Strs(GerberExporter.Generate(board, name, fitting).Keys.OrderBy(k => k, StringComparer.Ordinal)) };
            });
            // [kicad-api] the draft and one of its boards as a KiCad project, and the board worked on there brought back
            Add("pcb.export_kicad", "{path, board?} → {path, files[]} — writes the circuit and its board as a KiCad 8 project in a .zip: schematic, board, netlist, libraries, SPICE and Gerber", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ".zip");
                var board = FabBoard(p);
                string name = FabName(p);
                KiCadExporter.WriteProjectZip(path, Draft.Schematic, _host.Library, board, name);
                return new JsonObject { ["path"] = path, ["files"] = J.Strs(KiCadExporter.GenerateProject(Draft.Schematic, _host.Library, board, name).Keys.OrderBy(k => k, StringComparer.Ordinal)) };
            });
            Add("pcb.import_kicad", "{path, board?, dry_run?} → {applied, changes[{what, text, x, y, applies}], warnings[]} — takes a .kicad_pcb worked on in KiCad: placement, tracks, vias, pours, rule areas, holes, texts, drawings, dimensions, groups, outline, layers, stackup and origins; footprints, values and pad nets are told, not taken; dry_run: only what would change", p =>
            {
                string path = SafePath(J.ReqStr(p, "path"), ".kicad_pcb");
                if (!File.Exists(path)) throw ApiException.Missing("file", path);
                var board = DraftBoard(p);
                KiCadLayout layout;
                try
                {
                    layout = KiCadBoardImport.Read(File.ReadAllText(path));
                }
                catch (FormatException ex)
                {
                    throw ApiException.BadParam("path", "is not a KiCad board: " + CatalogueEnglish.Say(ex.Message));
                }

                var changes = BoardDiff.Compare(board, layout);
                bool dry = J.Bool(p, "dry_run", false);
                int applied = dry ? 0 : changes.Count(c => c.Applies);
                if (applied > 0) BoardDiff.Apply(board, layout);
                return new JsonObject
                {
                    ["applied"] = applied,
                    ["changes"] = new JsonArray(changes.Select(c => (JsonNode)new JsonObject
                    {
                        ["what"] = c.What, ["text"] = CatalogueEnglish.Say(c.Text), ["x"] = J.N(c.X), ["y"] = J.N(c.Y), ["applies"] = c.Applies
                    }).ToArray()),
                    ["warnings"] = J.Strs(layout.Warnings.Select(CatalogueEnglish.Say)),
                };
            });
        }

        /// <summary>A board to be written for a fabricator or another program: one whose footprints are all known here.</summary>
        private BoardDocument FabBoard(JsonObject? p)
        {
            var board = DraftBoard(p);
            // [b57-ayak-izi-projede] the files would lack those parts' pads and holes, and nothing in them would say so
            if (board.WithoutFootprint() is { Count: > 0 } bare)
                throw new ApiException(ApiException.InvalidParams, "no footprint is known for " + string.Join(", ", bare.Select(c => c.RefDes + " ('" + c.FootprintId + "')")) + ": give them another one (circuit.edit set footprint)", "unknown_footprint", bare[0].RefDes);
            return board;
        }

        /// <summary>[via-akim] The currents the check holds the board's tracks and vias to, by net.</summary>
        internal static Dictionary<string, double>? NetCurrents(JsonObject? p, BoardDocument board)
        {
            var given = J.Get(p, "currents");
            if (given == null) return null;
            if (!(given is JsonObject byNet)) throw ApiException.BadParam("currents", "expected {net: amperes}");
            var nets = new HashSet<string>(board.NetNames(), StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in byNet)
            {
                if (!nets.Contains(kv.Key)) throw ApiException.Missing("net", kv.Key, nets);
                result[kv.Key] = J.ReqNum(byNet, kv.Key);
            }

            return result;
        }

        /// <summary>[kart-secimi] The board a pcb method is about, as the draft writes its name; null: the main one.</summary>
        private static string? BoardParam(Schematic sch, JsonObject? p) =>
            J.Str(p, "board") is { } name && KnownBoard(sch, name) is var known && !MultiBoard.IsMain(sch, known) ? known : null;

        private BoardDocument DraftBoard(JsonObject? p) => MultiBoard.Existing(Draft.Schematic, BoardParam(Draft.Schematic, p)) ??
            throw new ApiException(ApiException.NotLoaded, "The " + (BoardParam(Draft.Schematic, p) is { } name ? "board '" + name + "' is not laid out" : "draft has no board") + " yet: call pcb.layout first", "no_board");

        /// <summary>What the fabrication files are named after: the project, and which of its boards.</summary>
        private string FabName(JsonObject? p)
        {
            string title = string.IsNullOrWhiteSpace(Draft.Schematic.Title) ? "robotwin" : Draft.Schematic.Title;
            if (BoardParam(Draft.Schematic, p) is { } board) title += " " + board;
            return new string(title.Select(c => c < ' ' || "\\/:*?\"<>|".IndexOf(c) >= 0 ? '_' : c).ToArray());   // a file's name inside the .zip, on any system
        }

        private JsonNode PcbEdit(JsonObject? p)
        {
            DraftBoard(p);
            if (!(J.Get(p, "ops") is JsonArray ops) || ops.Count == 0) throw ApiException.BadParam("ops", "expected a list of edits");
            if (ops.Count > 500) throw ApiException.BadParam("ops", "at most 500 edits in one request");
            var pkg = CopyOf(Draft);
            string? name = BoardParam(pkg.Schematic, p);
            var board = MultiBoard.Existing(pkg.Schematic, name)!;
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
            if (board.Zones.Count > 0) ZoneFiller.RefillOutdated(board);   // [kart-api] the pours round what is there now, as the page fills them
            if (pkg.Schematic.Board is { } main) main.Untouched = false;   // [bos-kart]
            Remember(new EditState { Kind = "circuit", Package = Draft.ToBytes() });
            _draft = pkg;
            var json = (JsonObject)PcbJson(pkg.Schematic, name, board);
            json["results"] = results;
            return json;
        }

        private static readonly Dictionary<string, string[]> PcbFields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["place"] = new[] { "op", "ref", "refs", "x", "y", "rotation", "side", "locked", "tracks" },
            ["track"] = new[] { "op", "index", "net", "points", "layer", "width" },
            ["via"] = BoardEditing.ViaFields,
            ["hole"] = new[] { "op", "index", "x", "y", "drill", "diameter", "net" },
            ["pour"] = BoardEditing.PourFields,
            ["board"] = BoardEditing.BoardFields,
            ["route"] = new[] { "op", "nets", "attempts", "seconds" },
            ["clear"] = new[] { "op", "net" },
        };

        private JsonNode? PcbOp(BoardDocument board, JsonObject op)
        {
            string kind = J.ReqStr(op, "op");
            if (!PcbFields.TryGetValue(kind, out var fields) && !BoardEditing.Fields.TryGetValue(kind, out fields)) throw ApiException.Missing("op", kind, PcbFields.Keys.Concat(BoardEditing.Fields.Keys));
            ApiException.OnlyFields(op, "'" + kind + "'", fields);   // [api-fields]
            switch (kind)
            {
                case "place":
                {
                    // [parca-tablosu] one part or many, and only what is given changes
                    if (J.Has(op, "ref") == J.Has(op, "refs")) throw ApiException.BadParam("ref", "a part's name in 'ref', or several in 'refs'");
                    var names = J.Has(op, "refs") ? J.StrList(op, "refs") : new List<string> { J.ReqStr(op, "ref") };
                    if (names.Count == 0) throw ApiException.BadParam("refs", "at least one part");
                    var parts = names.Select(r => board.Find(r) ?? throw ApiException.Missing("part", r, board.Components.Select(x => x.RefDes))).Distinct().ToList();
                    double? x = J.Num(op, "x", -1000, 3000), y = J.Num(op, "y", -1000, 3000);
                    int? turn = J.Int(op, "rotation");
                    if (turn % 90 is { } odd && odd != 0) throw ApiException.BadParam("rotation", "a multiple of 90°");
                    CopperLayer? to = J.Str(op, "side") is { } side
                        ? side.Trim().ToLowerInvariant() switch
                        {
                            "top" => CopperLayer.Top,
                            "bottom" => CopperLayer.Bottom,
                            _ => throw ApiException.BadParam("side", "top or bottom")
                        }
                        : (CopperLayer?)null;
                    if (x == null && y == null && turn == null && to == null && !J.Has(op, "locked")) throw ApiException.BadParam("x", "at least one of x, y, rotation, side and locked");
                    void Place()
                    {
                        foreach (var c in parts)
                        {
                            (c.X, c.Y) = (x ?? c.X, y ?? c.Y);
                            if (turn is { } degrees) c.Rotation = ((degrees % 360) + 360) % 360;
                            c.Side = to ?? c.Side;
                            c.Locked = J.Bool(op, "locked", c.Locked);
                        }
                    }

                    if (J.Bool(op, "tracks", false)) PartsEdit.Apply(board, parts, Place);
                    else Place();
                    if (J.Has(op, "ref")) return parts[0].RefDes;
                    return new JsonArray(parts.Select(c => (JsonNode)c.RefDes).ToArray());
                }

                case "track":
                {
                    if (J.Has(op, "index")) return BoardEditing.Track(board, op);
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
                    BoardEditing.Via(board, op);
                    return board.Vias.Count;
                }

                case "hole":
                {
                    // a mounting hole; with a ring round it (diameter) it is plated and may carry a net
                    var h = BoardEditing.Taken(op, board.MountingHoles, "holes", () => new MountingHole { X = J.ReqNum(op, "x", -1000, 3000), Y = J.ReqNum(op, "y", -1000, 3000) }, out _);
                    if (J.Num(op, "x", -1000, 3000) is { } hx) h.X = hx;
                    if (J.Num(op, "y", -1000, 3000) is { } hy) h.Y = hy;
                    bool plated = h.Plated;
                    if (J.Num(op, "drill", 0.2, 50) is { } drill) h.Drill = drill;
                    if (J.Num(op, "diameter", 0, 80) is { } ring)
                    {
                        if (ring > 0 && ring <= h.Drill) throw ApiException.BadParam("diameter", "larger than the drill (0: no ring)");
                        h.PadDiameter = ring;
                        if (ring == 0) h.Net = string.Empty;
                    }
                    else if (plated && !h.Plated) throw ApiException.BadParam("drill", "smaller than the hole's ring");

                    if (J.Str(op, "net") is { } on)
                    {
                        if (!h.Plated) throw ApiException.BadParam("net", "needs a plated hole: give its ring's diameter");
                        h.Net = KnownNet(board, on);
                    }

                    return board.MountingHoles.Count;
                }

                case "pour":
                {
                    // the net's copper over the whole layer, filled round what is there now; all pours are filled again
                    BoardEditing.Pour(board, op);
                    return board.Zones.Count;
                }

                case "board": return BoardEditing.Board(board, op);

                case "route":
                {
                    // the PCB page's router: a grid maze over the copper layers, rip-up and retry
                    using var limit = new System.Threading.CancellationTokenSource();
                    var router = new AutoRouter(board) { Passes = J.Int(op, "attempts") ?? 4, Stop = limit.Token };
                    if (router.Passes < 1 || router.Passes > 50) throw ApiException.BadParam("attempts", "1 to 50");
                    if (J.Num(op, "seconds", 0.1, 3600) is { } seconds) limit.CancelAfter(TimeSpan.FromSeconds(seconds));
                    var nets = J.StrList(op, "nets");
                    foreach (var n in nets) KnownNet(board, n);
                    var result = nets.Count > 0 ? router.RouteNets(nets) : router.Route(clearExisting: false);
                    return new JsonObject
                    {
                        ["connections"] = result.Connections, ["routed"] = result.Routed, ["vias"] = result.ViasAdded,
                        ["length_mm"] = J.N(result.TotalLength), ["failed"] = J.Strs(result.Failed), ["attempt"] = result.Attempt, ["stopped"] = result.Stopped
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

            return BoardEditing.Apply(board, kind, op);   // [kart-api] rules, classes, drawings, pairs …
        }

        internal static string KnownNet(BoardDocument board, string net)
        {
            var names = board.NetNames().ToList();
            return names.FirstOrDefault(n => string.Equals(n, net, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("net", net, names);
        }

        internal static CopperLayer LayerOf(BoardDocument board, string name)
        {
            var layers = board.CopperLayers();
            var hit = layers.Where(l => string.Equals(l.ToString(), name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (hit.Count == 0) throw ApiException.Missing("layer", name, layers.Select(l => l.ToString().ToLowerInvariant()));
            return hit[0];
        }

        private static JsonNode PcbJson(Schematic sch, string? name, BoardDocument board)
        {
            var conn = BoardConnectivity.Build(board);
            var unrouted = conn.Unrouted();
            var pads = board.Pads().Where(x => !string.IsNullOrEmpty(x.Net)).GroupBy(x => x.Net, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var open = new HashSet<string>(unrouted.Select(u => u.Net), StringComparer.OrdinalIgnoreCase);
            return new JsonObject
            {
                ["name"] = name ?? MultiBoard.MainName(sch),
                ["width"] = J.N(board.Width), ["height"] = J.N(board.Height), ["layers"] = board.LayerCount, ["thickness"] = J.N(board.Stackup.Thickness),
                ["components"] = new JsonArray(board.Components.Select(c =>
                {
                    var o = new JsonObject
                    {
                        ["ref"] = c.RefDes, ["footprint"] = c.FootprintId, ["x"] = J.N(c.X), ["y"] = J.N(c.Y), ["rotation"] = c.Rotation,
                        ["side"] = c.Side == CopperLayer.Bottom ? "bottom" : "top"
                    };
                    if (c.Locked) o["locked"] = true;
                    if (c.Group != null) o["group"] = c.Group;
                    return (JsonNode)o;
                }).ToArray()),
                ["nets"] = new JsonArray(board.NetNames().OrderBy(n => n, StringComparer.Ordinal).Select(n => (JsonNode)new JsonObject
                {
                    ["name"] = n, ["pads"] = pads.TryGetValue(n, out int k) ? k : 0, ["routed"] = !open.Contains(n)
                }).ToArray()),
                ["tracks"] = board.Tracks.Count,
                ["vias"] = board.Vias.Count,
                ["holes"] = board.MountingHoles.Count,
                ["pours"] = board.Zones.Count,
                ["unrouted"] = J.Strs(open.OrderBy(n => n, StringComparer.Ordinal))
            };
        }
    }
}
