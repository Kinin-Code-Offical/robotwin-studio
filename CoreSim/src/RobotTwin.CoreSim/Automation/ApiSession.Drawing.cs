using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Automation
{
    public sealed partial class ApiSession
    {
        private static class SheetFields
        {
            public static readonly string[] Setup = { "sections", "details", "hidden" }, Section = { "axis", "at_mm", "flip" }, Detail = { "view", "x_mm", "y_mm", "radius_mm", "scale" };
        }

        /// <summary>
        /// [kesit-gorunus] What a sheet shows: the sections and details a call gives, those kept with the part for what it does not
        /// give. With <paramref name="mesh"/> a section that misses the part is refused.
        /// </summary>
        private static SheetSetup SheetOf(JsonObject? p, SheetSetup? own, MeshModel? mesh = null)
        {
            var setup = own?.Clone() ?? new SheetSetup();
            if (p == null) return setup;
            setup.Hidden = J.Bool(p, "hidden", setup.Hidden);
            if (Items(p, "sections", SheetFields.Section) is { } sections)
            {
                setup.Sections.Clear();
                foreach (var (at, s) in sections)
                {
                    string axis = J.ReqStr(s, "axis").Trim().ToLowerInvariant();
                    if (axis is not ("x" or "y" or "z")) throw ApiException.BadParam(at + ".axis", "x, y or z");
                    double place = J.ReqNum(s, "at_mm"), size = mesh == null ? double.MaxValue : WorldDrawing.Along(mesh, axis);
                    if (!(place > 0 && place < size)) throw ApiException.BadParam(at + ".at_mm", mesh == null ? "above zero, from the part's lower end" : "between 0 and " + size.ToString("0.###", CultureInfo.InvariantCulture) + ", the part's size along " + axis);
                    setup.Sections.Add(new SheetSection { Axis = axis, AtMm = place, Flip = J.Bool(s, "flip", false) });
                }
            }

            if (Items(p, "details", SheetFields.Detail) is { } details)
            {
                setup.Details.Clear();
                var views = WorldDrawing.Views.Select(v => v.Name).Concat(setup.Sections.Select((_, k) => SheetSetup.Letter(k))).ToList();
                foreach (var (at, d) in details)
                {
                    string view = J.ReqStr(d, "view");
                    if (!views.Contains(view)) throw ApiException.UnknownName("view", view, views, at + ".view", "invalid_param");
                    setup.Details.Add(new SheetDetail
                    {
                        View = view, XMm = J.ReqNum(d, "x_mm", -1e6, 1e6), YMm = J.ReqNum(d, "y_mm", -1e6, 1e6), RadiusMm = J.ReqNum(d, "radius_mm", 1e-3, 1e6), Scale = J.Num(d, "scale", 1e-3, 1e4)
                    });
                }
            }

            return setup;

            static List<(string At, JsonObject Item)>? Items(JsonObject p, string field, string[] fields)
            {
                if (J.Get(p, field) is not { } given) return null;
                if (given is not JsonArray list) throw ApiException.BadParam(field, "a list of objects");
                return list.Select((n, i) =>
                {
                    string at = field + "[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                    var item = n as JsonObject ?? throw ApiException.BadParam(at, "expected {" + string.Join(", ", fields) + "}");
                    ApiException.OnlyFields(item, at, fields);
                    return (at, item);
                }).ToList();
            }
        }

        /// <summary>An edit's "drawing": what the part keeps for its sheet; null takes it back to the plain one.</summary>
        private static SheetSetup? KeptSheet(JsonObject op, SheetSetup? own)
        {
            if (!op.TryGetPropertyValue("drawing", out var given)) return own;
            if (given == null) return null;
            var p = given as JsonObject ?? throw ApiException.BadParam("drawing", "expected {" + string.Join(", ", SheetFields.Setup) + "} or null");
            ApiException.OnlyFields(p, "drawing", SheetFields.Setup);
            var setup = SheetOf(p, own);
            return setup.IsPlain ? null : setup;
        }

        internal static JsonObject SheetJson(SheetSetup s) => new JsonObject
        {
            ["sections"] = new JsonArray(s.Sections.Select(x => (JsonNode)new JsonObject { ["axis"] = x.Axis, ["at_mm"] = J.N(x.AtMm), ["flip"] = x.Flip }).ToArray()),
            ["details"] = new JsonArray(s.Details.Select(x =>
            {
                var d = new JsonObject { ["view"] = x.View, ["x_mm"] = J.N(x.XMm), ["y_mm"] = J.N(x.YMm), ["radius_mm"] = J.N(x.RadiusMm) };
                if (x.Scale is double k) d["scale"] = J.N(k);
                return (JsonNode)d;
            }).ToArray()),
            ["hidden"] = s.Hidden
        };

        /// <summary>What a sheet holds, for the caller.</summary>
        private static void SheetSaid(JsonObject o, WorldDrawing.PartDrawing d)
        {
            double Mm(double points) => Math.Round(points * 25.4 / 72, 3);
            o["sheet"] = d.SheetName;
            o["scale"] = WorldDrawing.ScaleText(d.Scale);
            o["sizes_mm"] = new JsonObject { ["x"] = J.N(d.WidthMm), ["y"] = J.N(d.DepthMm), ["z"] = J.N(d.HeightMm) };
            o["views"] = new JsonArray(d.Views.Select(v =>
            {
                var j = new JsonObject
                {
                    ["name"] = v.Name, ["kind"] = v.Kind, ["scale"] = v.Name == "iso" ? null : WorldDrawing.ScaleText(v.Scale), ["x_mm"] = J.N(Mm(v.X)), ["y_mm"] = J.N(Mm(v.Y)), ["width_mm"] = J.N(Mm(v.Width)), ["height_mm"] = J.N(Mm(v.Height))
                };
                if (v.Kind == "section") j["area_mm2"] = J.N(v.AreaMm2);
                return (JsonNode)j;
            }).ToArray());
            if (d.LeftOut.Count > 0) o["left_out"] = J.Strs(d.LeftOut);
            o["holes"] = new JsonArray(d.Holes.Select(h => (JsonNode)new JsonObject
            {
                ["name"] = h.Name, ["view"] = h.View, ["diameter_mm"] = J.N(h.DiameterMm), ["depth_mm"] = J.N(h.DepthMm), ["through"] = h.Through, ["far_side"] = h.FarSide,
                ["x_mm"] = J.N(h.XMm), ["y_mm"] = J.N(h.YMm)
            }).ToArray());
            o["tilted_holes"] = d.TiltedHoles;
            o["lines"] = d.Lines;
        }

        private static string DrawnSide(JsonObject? p)
        {
            string side = J.Str(p, "view") ?? "top";
            return WorldDrawing.Views.Any(v => v.Name == side) ? side : throw ApiException.UnknownName("view", side, WorldDrawing.Views.Select(v => v.Name), "view", "invalid_param");
        }

        /// <summary>[kesit-gorunus] The draft's objects drawn as the Part page draws them: the sheet (.pdf, .svg) or one view at full size (.dxf).</summary>
        private static JsonObject ExportDrawing(JsonObject p, ModelDocument doc, List<ModelObject> objects, string path)
        {
            var solids = objects.Where(o => !o.IsReference).ToList();
            if (solids.Count == 0) throw ApiException.BadParam("objects", "nothing solid to draw");
            var mesh = ModelOps.ToMeshModel(doc, solids, doc.Title);
            var answer = new JsonObject { ["path"] = path };
            if (path.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase))
            {
                var dxf = WorldDrawing.Dxf(mesh, DrawnSide(p));
                File.WriteAllBytes(path, dxf.Bytes());
                (answer["lines"], answer["circles"], answer["arcs"]) = (dxf.Lines, dxf.Circles, dxf.Arcs);
                return answer;
            }

            string material = solids.Select(o => o.Material).Distinct().Count() == 1 ? solids[0].Material : "-";
            var d = WorldDrawing.Part(solids.Count == 1 ? solids[0].Name : doc.Title, mesh, material, ModelMeasure.Total(doc, solids).MassG / 1000,
                SheetOf(p, solids.Count == 1 ? solids[0].Drawing : doc.Drawing, mesh));
            File.WriteAllBytes(path, path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? d.Plot.Pdf() : Encoding.UTF8.GetBytes(d.Plot.Svg()));
            SheetSaid(answer, d);
            return answer;
        }
    }
}
