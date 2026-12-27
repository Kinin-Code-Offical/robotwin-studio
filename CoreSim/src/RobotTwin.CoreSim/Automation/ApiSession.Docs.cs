using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [belge-goruntu] The engineering documents as pictures without the app: the circuit draft's schematic (a sheet, a
    /// net highlighted, a part marked) as SVG; its board's layers as SVG or PDF (a side's set, or the layers named); a
    /// world's object in a standard view as PNG through the ray camera. Written to a file or given back as base64, with
    /// its SHA-256 digest.
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly string[] DocKinds = { "schematic", "pcb", "model", "scope", "material_curve", "ladder", "fbd", "drawing", "assembly", "pcb3d" };

        private void AddDocMethods()
        {
            Add("doc.render", "{kind: schematic|pcb|pcb3d|model|scope|material_curve|ladder|fbd|drawing|assembly, format?: svg|pdf|png|dxf, channels?[] (scope: the last analysis's), material? (material_curve), path?, page?: name | integer, net?, part?, board? (pcb, pcb3d: one of the draft's boards), layers?[], side?: top|bottom, object? (model, drawing; ladder|fbd: the PLC), network? (fbd), hidden? (drawing, assembly), objects?[] (assembly), title? (assembly), exploded? 0…1 (assembly), view?: front|back|left|right|top|iso (drawing as dxf: top|front|left), width?, height?, eye?[x,y,z], target?[x,y,z], distance?: number, fov_deg?: number, projection?: perspective|orthographic, ortho_height_m?: number, hide?[objects] (pcb3d, model: as render.frame)} → {kind, format, bytes, digest, path? | data, pages?, layers?, rungs?, networks?, scale?, sizes_mm?, holes?, tilted_holes?, items?}", DocRender);
        }

        private static readonly uint[] ScopeColours = { 0xBC4C00, 0x0969DA, 0x1A7F37, 0x8250DF, 0xBF3989, 0x57606A };

        /// <summary>[belge-goruntu-kalan] The last analysis's channels on one chart (the first four when none are named).</summary>
        private Analysis.Reports.OverlayChart ScopeChart(JsonObject? p, JsonObject extra)
        {
            var r = AnalysisOrThrow();
            var names = J.StrList(p, "channels");
            if (names.Count == 0) names = r.Channels.Channels.Take(4).Select(c => c.Name).ToList();
            var t = r.Channels.TimeArray();
            var chart = new Analysis.Reports.OverlayChart();
            var units = new List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                var ch = r.Channels.Find(names[i]) ?? throw ApiException.Missing("channel", names[i], r.Channels.Channels.Select(c => c.Name));
                chart.Lines.Add(new Analysis.Reports.OverlayChart.Series { Name = ch.Name, Time = t, Values = ch.ToArray(), Colour = ScopeColours[i % ScopeColours.Length] });
                units.Add(ch.UnitEnglish);
            }

            chart.Title = string.Join(", ", names);
            chart.Unit = units.Distinct().Count() == 1 ? units[0] : string.Empty;
            extra["channels"] = new JsonArray(names.Select((n, i) => (JsonNode)new JsonObject { ["name"] = n, ["unit"] = units[i], ["colour"] = "#" + ScopeColours[i % ScopeColours.Length].ToString("X6") }).ToArray());
            extra["samples"] = t.Length;
            return chart;
        }

        /// <summary>
        /// [belge-goruntu-kalan] A material's engineering stress–strain curve as the physics takes it: its measured points when
        /// it has them, else elastic to the yield and hardening in a line to the ultimate at the elongation at break.
        /// </summary>
        private static Analysis.Reports.OverlayChart MaterialChart(JsonObject? p, JsonObject extra)
        {
            string name = J.ReqStr(p, "material");
            if (!Mechanics.Materials.IsKnown(name) && Analysis.Fem.UserMaterials.Structural(name) == null)
                throw ApiException.Missing("material", name, Mechanics.Materials.Names);
            var m = Analysis.Fem.StructuralMaterial.For(name);
            var points = m.StressStrain is { Count: > 1 } measured ? measured.ToList()
                : new List<(double Strain, double Stress)> { (0, 0), (m.Yield / m.E, m.Yield), (m.Elongation, m.Ultimate) };
            var chart = new Analysis.Reports.OverlayChart
            {
                Title = m.Name + " — stress–strain", Unit = "MPa", XUnit = "%"
            };
            chart.Lines.Add(new Analysis.Reports.OverlayChart.Series
            {
                Name = m.Name, Time = points.Select(x => x.Strain * 100).ToArray(), Values = points.Select(x => x.Stress / 1e6).ToArray(),
                Colour = Analysis.Reports.OverlayChart.Simulated, Dots = m.StressStrain is { Count: > 1 }
            });
            extra["material"] = m.Name;
            extra["measured"] = m.StressStrain is { Count: > 1 };
            extra["e_gpa"] = J.N(m.E / 1e9);
            extra["yield_mpa"] = J.N(m.Yield / 1e6);
            extra["ultimate_mpa"] = J.N(m.Ultimate / 1e6);
            extra["elongation"] = J.N(m.Elongation);
            return chart;
        }

        /// <summary>[belge-goruntu-kalan] The world's PLC (the one named, or its only one) and its parameters.</summary>
        private WorldObject PlcOf(JsonObject? p)
        {
            var world = WorldOrThrow();
            var plcs = world.Objects.Where(o => o.PartId == CellParts.PlcId).ToList();
            if (J.Str(p, "object") is { } key)
            {
                var o = world.Find(key) ?? world.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("object", key, plcs.Select(x => x.Name));
                if (o.PartId != CellParts.PlcId) throw ApiException.BadParam("object", "'" + o.Name + "' is not a PLC");
                return o;
            }

            if (plcs.Count == 1) return plcs[0];
            if (plcs.Count == 0) throw new ApiException(ApiException.NotFound, "the world has no PLC", "not_found", "object");
            throw ApiException.BadParam("object", "the world has " + plcs.Count + " PLCs: name one (" + string.Join(", ", plcs.Select(x => x.Name)) + ")");
        }

        private JsonNode DocRender(JsonObject? p)
        {
            string kind = J.ReqStr(p, "kind");
            if (!DocKinds.Contains(kind)) throw ApiException.UnknownName("document kind", kind, DocKinds, "kind", "invalid_param");
            string format = J.Str(p, "format") ?? (kind is "model" or "pcb3d" ? "png" : "svg");
            var extra = new JsonObject();
            byte[] bytes;
            string Unsupported(string allowed) => throw new ApiException(ApiException.Unsupported, "'" + kind + "' is drawn as " + allowed + ", not " + format, "unsupported", "format") { Received = format };

            switch (kind)
            {
                case "schematic":
                {
                    if (format != "svg") Unsupported("svg");
                    var doc = Draft.Schematic;
                    var pages = SchematicPlot.Pages(doc);
                    string? sheet = null;
                    if (J.Get(p, "page") is { } page)
                    {
                        int index = page is JsonValue v && v.TryGetValue(out int n) ? n : -1;
                        string? name = page is JsonValue sv && sv.TryGetValue(out string? s) ? s : null;
                        var hit = index >= 0 && index < pages.Count ? pages[index]
                            : pages.FirstOrDefault(x => name != null && (string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) || x.Uid == name));
                        if (hit.Name == null) throw ApiException.Missing("page", page.ToJsonString().Trim('"'), pages.Select(x => x.Name));
                        sheet = hit.Uid;
                    }

                    string? part = J.Str(p, "part");
                    if (part != null && !doc.Parts.Any(x => string.Equals(x.RefDes, part, StringComparison.OrdinalIgnoreCase)))
                        throw ApiException.Missing("part", part, doc.Parts.Select(x => x.RefDes));
                    bytes = Encoding.UTF8.GetBytes(SchematicPlot.Svg(doc, _host.Library, sheet, J.Str(p, "net"), part));
                    extra["pages"] = new JsonArray(pages.Select((x, i) => (JsonNode)new JsonObject { ["index"] = i, ["name"] = x.Name, ["uid"] = x.Uid }).ToArray());
                    break;
                }

                case "pcb":
                {
                    if (format != "svg" && format != "pdf") Unsupported("svg or pdf");
                    var board = DraftBoard(p);
                    var all = BoardPlot.Layers(board);
                    var names = J.StrList(p, "layers");
                    string side = J.Str(p, "side") ?? "top";
                    if (side != "top" && side != "bottom") throw ApiException.BadParam("side", "top or bottom");
                    if (names.Count == 0)
                        names = side == "top" ? new List<string> { "F.Cu", "F.Mask", "F.Silkscreen", "Edge.Cuts" } : new List<string> { "B.Cu", "B.Mask", "B.Silkscreen", "Edge.Cuts" };
                    var layers = names.Select(n => all.FirstOrDefault(l => string.Equals(l.Id, n, StringComparison.OrdinalIgnoreCase))
                                                   ?? throw ApiException.Missing("layer", n, all.Select(l => l.Id))).ToList();
                    var options = new PlotOptions { Mirror = side == "bottom" };
                    bytes = format == "pdf" ? BoardPlot.Pdf(board, layers, options) : Encoding.UTF8.GetBytes(BoardPlot.Svg(board, layers, options));
                    extra["layers"] = new JsonArray(layers.Select(l => (JsonNode)l.Id).ToArray());
                    extra["available"] = new JsonArray(all.Select(l => (JsonNode)l.Id).ToArray());
                    break;
                }

                case "scope":
                case "material_curve":
                {
                    // [belge-goruntu-kalan] a chart: the last analysis's channels as a scope shows them, or a material's
                    // stress–strain curve as the physics uses it
                    if (format != "svg" && format != "png") Unsupported("svg or png");
                    var chart = kind == "scope" ? ScopeChart(p, extra) : MaterialChart(p, extra);
                    int cw = J.Int(p, "width") ?? 960, chh = J.Int(p, "height") ?? 400;
                    if (cw < 200 || chh < 120 || cw > 4096 || chh > 4096) throw ApiException.BadParam("width", "200 … 4096 × 120 … 4096");
                    bytes = format == "png" ? PngImage.Encode(chart.Pixels(cw, chh), cw, chh) : Encoding.UTF8.GetBytes(chart.Svg(cw, chh));
                    break;
                }

                case "pcb3d":
                {
                    // [belge-goruntu-kalan] the draft's board in 3D: laminate, mask, copper, holes, silkscreen and the parts' bodies
                    if (format != "png") Unsupported("png");
                    var board = DraftBoard(p);
                    int bw = J.Int(p, "width") ?? 960, bh = J.Int(p, "height") ?? 640;
                    if (bw < 64 || bh < 64 || bw > 4096 || bh > 4096) throw ApiException.BadParam("width", "64 … 4096 × 64 … 4096");
                    string v = J.Str(p, "view") ?? "iso";
                    var (dir, up) = v switch
                    {
                        "top" => (new Mechanics.Vec3(0, 0, -1), Mechanics.Vec3.UnitY),
                        "bottom" => (new Mechanics.Vec3(0, 0, 1), Mechanics.Vec3.UnitY),
                        "front" => (new Mechanics.Vec3(0, 1, 0), Mechanics.Vec3.UnitZ),
                        "iso" => (new Mechanics.Vec3(-1, 1.2, -1.1).Normalized(), Mechanics.Vec3.UnitZ),
                        _ => throw ApiException.BadParam("view", "top, bottom, front or iso")
                    };
                    var mesh = BoardMesh.Build(board, Variants.LeftOff(Draft.Schematic));
                    var picture = MeshPicture.Render(mesh.Mesh, mesh.Colours, dir, up, bw, bh);
                    bytes = PngImage.Encode(picture.Rgb, bw, bh);
                    extra["view"] = v;
                    extra["width"] = bw;
                    extra["height"] = bh;
                    extra["triangles"] = mesh.Mesh.TriangleCount;
                    extra["bodies"] = mesh.Bodies.Count;
                    break;
                }

                case "ladder":
                case "fbd":
                {
                    // [belge-goruntu-kalan] a PLC's program as its graphical language draws it
                    if (format != "svg" && format != "pdf") Unsupported("svg or pdf");
                    var plc = PlcOf(p);
                    plc.Parameters.TryGetValue(kind, out var text);
                    VectorPlot plot;
                    if (kind == "ladder")
                    {
                        var program = LdProgram.Load(text ?? string.Empty);
                        if (program.Unreadable is { } why) throw new ApiException(ApiException.Unsupported, plc.Name + ": " + why.English, "no_program", "object");
                        plot = PlcPlot.Ladder(program);
                        extra["rungs"] = program.Rungs.Count;
                    }
                    else
                    {
                        var program = FbdProgram.Load(text ?? string.Empty);
                        if (program.Unreadable is { } why) throw new ApiException(ApiException.Unsupported, plc.Name + ": " + why.English, "no_program", "object");
                        int? network = J.Int(p, "network");
                        if (network is int n && (n < 0 || n >= program.Networks.Count)) throw ApiException.BadParam("network", "0 … " + (program.Networks.Count - 1));
                        plot = PlcPlot.Fbd(program, network);
                        extra["networks"] = program.Networks.Count;
                    }

                    plc.Parameters.TryGetValue("language", out var language);
                    extra["object"] = plc.Name;
                    extra["language"] = language ?? CellParts.PlcStructuredText;
                    bytes = format == "pdf" ? plot.Pdf() : Encoding.UTF8.GetBytes(plot.Svg());
                    break;
                }

                case "drawing":
                case "assembly":
                {
                    // [belge-goruntu-kalan] a part in three views and an isometric one, or the parts as an exploded view with their list
                    if (format != "svg" && format != "pdf" && (format != "dxf" || kind != "drawing")) Unsupported(kind == "drawing" ? "svg, pdf or dxf" : "svg or pdf");
                    if (!(R is WorldRunner wr)) throw new ApiException(ApiException.Unsupported, "a drawing is made of a world: world.load one", "unsupported", "kind");
                    VectorPlot plot;
                    if (kind == "drawing")
                    {
                        var o = wr.ResolveObject(J.ReqStr(p, "object"));
                        var surface = WorldDrawing.SurfaceOf(o, wr.Geometry) ?? throw new ApiException(ApiException.Unsupported, "'" + o.Name + "' has no surface to draw", "no_solid", "object") { Received = o.Name };
                        if (format == "dxf")
                        {
                            // [teknik-resim] one view's visible lines at full size, for a cutter or another drawing program
                            string side = J.Str(p, "view") ?? "top";
                            if (!WorldDrawing.Views.Any(v => v.Name == side)) throw ApiException.UnknownName("view", side, WorldDrawing.Views.Select(v => v.Name), "view", "invalid_param");
                            var dxf = WorldDrawing.Dxf(surface, side);
                            bytes = dxf.Bytes();
                            extra["object"] = o.Name;
                            extra["view"] = side;
                            extra["scale"] = "1:1";
                            extra["lines"] = dxf.Lines;
                            extra["circles"] = dxf.Circles;
                            extra["arcs"] = dxf.Arcs;
                            break;
                        }

                        var d = WorldDrawing.Part(o, wr.Geometry, J.Bool(p, "hidden", true));
                        plot = d.Plot;
                        extra["object"] = o.Name;
                        extra["scale"] = WorldDrawing.ScaleText(d.Scale);
                        extra["sizes_mm"] = new JsonObject { ["x"] = J.N(d.WidthMm), ["y"] = J.N(d.DepthMm), ["z"] = J.N(d.HeightMm) };
                        extra["holes"] = new JsonArray(d.Holes.Select(h => (JsonNode)new JsonObject
                        {
                            ["name"] = h.Name, ["view"] = h.View, ["diameter_mm"] = J.N(h.DiameterMm), ["depth_mm"] = J.N(h.DepthMm), ["through"] = h.Through, ["far_side"] = h.FarSide,
                            ["x_mm"] = J.N(h.XMm), ["y_mm"] = J.N(h.YMm)
                        }).ToArray());
                        extra["tilted_holes"] = d.TiltedHoles;
                        extra["lines"] = d.Lines;
                    }
                    else
                    {
                        var names = J.StrList(p, "objects");
                        var objects = names.Count > 0 ? names.Select(wr.ResolveObject).ToList()
                            : wr.World.Objects.Where(o => o.Kind != WorldObjectKind.Empty && WorldDrawing.SurfaceOf(o, wr.Geometry) is { } m && (m.Bounds.Max - m.Bounds.Min).Length < 20).ToList();
                        if (objects.Count == 0) throw new ApiException(ApiException.Unsupported, "the world has no parts to draw", "no_solid", "objects");
                        double amount = J.Num(p, "exploded", 0, 1) ?? 1;
                        var offsets = amount > 0
                            ? ExplodedView.Offsets(wr.World, wr.World.Explode is { Count: > 0 } own ? own : ExplodedView.Auto(wr.World, wr.Geometry, ExplodeLayout.Radial, new Mechanics.Vec3(0, 0, 1), only: objects.Select(o => o.Id).ToList()), amount, wr.Geometry)
                            : new Dictionary<string, Mechanics.Vec3>();
                        var a = WorldDrawing.Assembly(J.Str(p, "title") ?? "Assembly", objects, wr.Geometry, offsets, J.Bool(p, "hidden", false));
                        plot = a.Plot;
                        extra["items"] = new JsonArray(a.Items.Select(x => (JsonNode)new JsonObject
                        {
                            ["item"] = x.Item, ["name"] = x.Name, ["quantity"] = x.Quantity, ["material"] = x.Material, ["mass_g"] = J.N(x.MassKg * 1000),
                            ["objects"] = new JsonArray(x.Objects.Select(id => (JsonNode)id).ToArray())
                        }).ToArray());
                        extra["lines"] = a.Lines;
                    }

                    bytes = format == "pdf" ? plot.Pdf() : Encoding.UTF8.GetBytes(plot.Svg());
                    break;
                }

                default:
                {
                    if (format != "png") Unsupported("png");
                    var view = new JsonObject { ["width"] = J.Int(p, "width") ?? 640, ["height"] = J.Int(p, "height") ?? 480, ["samples"] = 4, ["shadows"] = true };
                    foreach (var key in new[] { "object", "view", "distance", "projection", "ortho_height_m", "fov_deg", "eye", "target", "hide" })
                        if (J.Get(p, key) is { } n) view[key] = n.DeepClone();
                    if (!view.ContainsKey("view") && !view.ContainsKey("eye")) view["view"] = "iso";
                    if (J.Str(p, "object") is { } o && !view.ContainsKey("target") && R.TryGetBody(ObjectId(o), out var body)) view["target"] = J.V(body.Position);
                    var reading = (JsonObject)RenderFrame(view);
                    var rgb = Convert.FromBase64String((string)reading["data"]!);
                    bytes = PngImage.Encode(rgb, (int)reading["width"]!, (int)reading["height"]!);
                    extra["width"] = reading["width"]!.DeepClone();
                    extra["height"] = reading["height"]!.DeepClone();
                    break;
                }
            }

            string digest;
            using (var sha = SHA256.Create()) digest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
            var o2 = new JsonObject { ["kind"] = kind, ["format"] = format, ["bytes"] = bytes.Length, ["digest"] = digest };
            if (J.Str(p, "path") is { } path)
            {
                string full = SafePath(path, "." + format);
                if (Path.GetDirectoryName(full) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
                File.WriteAllBytes(full, bytes);
                o2["path"] = full;
            }
            else o2["data"] = Convert.ToBase64String(bytes);

            foreach (var kv in extra.ToList())
            {
                extra.Remove(kv.Key);
                o2[kv.Key] = kv.Value;
            }

            return o2;
        }
    }
}
