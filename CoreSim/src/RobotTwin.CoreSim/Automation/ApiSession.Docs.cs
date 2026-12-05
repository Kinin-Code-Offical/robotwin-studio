using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Pcb;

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
        private static readonly string[] DocKinds = { "schematic", "pcb", "model" };

        private void AddDocMethods()
        {
            Add("doc.render", "{kind: schematic|pcb|model, format?: svg|pdf|png, path?, page?, net?, part?, layers?[], side?: top|bottom, object?, view?: front|back|left|right|top|iso, width?, height?} → {kind, format, bytes, digest, path? | data, pages?, layers?}", DocRender);
        }

        private JsonNode DocRender(JsonObject? p)
        {
            string kind = J.ReqStr(p, "kind");
            if (!DocKinds.Contains(kind)) throw ApiException.UnknownName("document kind", kind, DocKinds, "kind", "invalid_param");
            string format = J.Str(p, "format") ?? (kind == "model" ? "png" : "svg");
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
                    var board = DraftBoard();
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
