using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [otomatik-rapor] An engineering report of the last analysis, written from what the session holds: the purpose (given),
    /// the project and its parts, the boundary conditions, the models and the solver's settings, a picture of the end, the
    /// measurements, plots, the faults, the reliability report and the comparison with theory (an experiment's metrics with a
    /// theory value). The same content as HTML (pictures inline), Markdown (pictures beside it), PDF or JSON.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddReportBuildMethods()
        {
            Add("report.build", "{path (.html | .md | .pdf | .json), purpose?, plots?: [channel], sections?: [purpose, project, boundary, models, picture, measurements, plots, faults, reliability, theory] = all} → {path, format, sections[], bytes, files[]} — an engineering report of the last analysis", ReportBuild);
        }

        private static readonly string[] ReportSections = { "purpose", "project", "boundary", "models", "picture", "measurements", "plots", "faults", "reliability", "theory" };

        private sealed class ReportPart
        {
            public string Key = string.Empty;
            public string Title = string.Empty;
            public List<string> Paragraphs = new List<string>();
            public List<string[]> Table = new List<string[]>();
            public List<(string Caption, byte[] Rgb, int W, int H, string? Svg)> Pictures = new List<(string, byte[], int, int, string?)>();
            public JsonObject Data = new JsonObject();
        }

        private JsonNode ReportBuild(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            string path = SafePath(J.ReqStr(p, "path"), ".html", ".md", ".pdf", ".json");
            string format = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            var wanted = J.StrList(p, "sections");
            foreach (var s in wanted)
                if (!ReportSections.Contains(s)) throw ApiException.BadParam("sections", "of " + string.Join(", ", ReportSections));
            if (wanted.Count == 0) wanted = ReportSections.ToList();
            var inv = CultureInfo.InvariantCulture;
            string G(double v) => double.IsFinite(v) ? v.ToString("G4", inv) : "—";
            static string Listed(IEnumerable<string> names) => string.Join(", ", names) is { Length: > 0 } all ? all : "none";
            var parts = new List<ReportPart>();
            var world = (R as WorldRunner)?.World;

            if (wanted.Contains("purpose"))
            {
                var part = new ReportPart { Key = "purpose", Title = "Purpose" };
                part.Paragraphs.Add(J.Str(p, "purpose") ?? "Not given.");
                parts.Add(part);
            }

            if (wanted.Contains("project"))
            {
                var part = new ReportPart { Key = "project", Title = "Project and parts" };
                part.Paragraphs.Add("World: " + (r.WorldTitle.Length > 0 ? r.WorldTitle : world?.Title ?? "—") + ".");
                part.Table.Add(new[] { "Part", "Kind", "Material", "Mass (kg)", "Fixed" });
                var physics = (R as WorldRunner)?.Physics;
                double? MassOf(Sandbox.WorldObject o) => o.MassKg ?? (physics?.MassesOf(o.Id).Sum(b => b.Mass) is { } sum && sum > 0 && double.IsFinite(sum) ? sum : (double?)null);   // as the run has it, where the part was not given one
                foreach (var o in world?.Objects ?? new List<Sandbox.WorldObject>())
                    part.Table.Add(new[] { o.Name.Length > 0 ? o.Name : o.Id, o.Kind.ToString().ToLowerInvariant(), o.Material ?? "", MassOf(o) is double m ? G(m) : "", o.IsStatic ? "yes" : "" });
                parts.Add(part);
            }

            if (wanted.Contains("boundary") && world != null)
            {
                var e = world.Environment;
                var part = new ReportPart { Key = "boundary", Title = "Boundary conditions" };
                part.Table.Add(new[] { "Condition", "Value" });
                part.Table.Add(new[] { "Gravity", G(e.Gravity) + " m/s²" });
                part.Table.Add(new[] { "Ambient temperature", G(e.AmbientC) + " °C" });
                part.Table.Add(new[] { "Floor friction", G(e.Friction) });
                part.Table.Add(new[] { "Fixed parts", Listed(world.Objects.Where(o => o.IsStatic).Select(o => o.Name)) });
                part.Table.Add(new[] { "Joints", Listed(world.Joints.GroupBy(j => j.Kind.ToString().ToLowerInvariant()).Select(g => g.Count() + " " + g.Key)) });
                part.Table.Add(new[] { "Cables", world.Cables.Count.ToString(inv) });
                parts.Add(part);
            }

            if (wanted.Contains("models"))
            {
                var s = r.Settings;
                var part = new ReportPart { Key = "models", Title = "Models and solver settings" };
                part.Table.Add(new[] { "Setting", "Value" });
                part.Table.Add(new[] { "Simulated time", G(r.SimulatedSeconds) + " s" });
                part.Table.Add(new[] { "Accuracy", s.Accuracy.ToString().ToLowerInvariant() });
                part.Table.Add(new[] { "Output rate", G(s.OutputRate) + " Hz" });
                part.Table.Add(new[] { "Seed", s.Seed.ToString(inv) });
                part.Table.Add(new[] { "Firmware", s.Firmware ? "on" : "off" });
                part.Table.Add(new[] { "Structural (FEM)", s.Stress ? "solved" + (r.Stress.Count > 0 ? ": " + string.Join(", ", r.Stress.Select(x => x.Name + " (" + x.Method + ")")) : "") : "off" });
                part.Table.Add(new[] { "Thermal", s.Thermal ? "solved" : "off" });
                part.Table.Add(new[] { "Aerodynamics (CFD)", s.Aero ? "solved" : "off" });
                part.Table.Add(new[] { "Run took", G(r.WallSeconds) + " s" });
                parts.Add(part);
            }

            if (wanted.Contains("picture") && R is WorldRunner)
            {
                var part = new ReportPart { Key = "picture", Title = "Picture" };
                try
                {
                    var frame = (JsonObject)RenderFrame(new JsonObject { ["width"] = 480, ["height"] = 320, ["view"] = "iso", ["shadows"] = true });
                    part.Pictures.Add(("The world at the end of the run, from the side.", Convert.FromBase64String((string)frame["data"]!), 480, 320, null));
                }
                catch (ApiException ex)
                {
                    part.Paragraphs.Add("No picture: " + Told.Of(ex).English);
                }

                parts.Add(part);
            }

            var channels = r.Channels.Channels.Where(c => !c.Derived && c.Count > 0).ToList();
            var english = ChannelEnglish.Of(r, world);   // [kanal-dili] the report is in English, its channels too
            string Named(Channel c) => c.Label.Length > 0 ? english.Label(c.Label) : c.Name;
            if (wanted.Contains("measurements"))
            {
                var part = new ReportPart { Key = "measurements", Title = "Measurements" };
                part.Table.Add(new[] { "Channel", "Unit", "Min", "Max", "Final" });
                foreach (var c in channels.Take(40))
                {
                    var v = c.ToArray().Where(double.IsFinite).ToList();
                    if (v.Count == 0) continue;
                    part.Table.Add(new[] { Named(c), c.UnitEnglish, G(v.Min()), G(v.Max()), G(v[v.Count - 1]) });
                }

                if (channels.Count > 40) part.Paragraphs.Add(channels.Count - 40 + " more channels are in the recording (analysis.channels).");
                parts.Add(part);
            }

            if (wanted.Contains("plots"))
            {
                var part = new ReportPart { Key = "plots", Title = "Plots" };
                var asked = J.StrList(p, "plots");
                var chosen = asked.Count > 0 ? asked.Select(n => r.Channels.Find(n) ?? throw ApiException.Missing("channel", n, channels.Select(c => c.Name))).ToList()
                    : channels.Where(c => c.Name.EndsWith("/pz", StringComparison.Ordinal) || c.Name.EndsWith("/speed", StringComparison.Ordinal)).Take(3).ToList();
                var t = r.Channels.TimeArray();
                foreach (var c in chosen)
                {
                    var chart = new OverlayChart { Title = c.Name, Unit = c.UnitEnglish };
                    chart.Lines.Add(new OverlayChart.Series { Name = Named(c), Time = t, Values = c.ToArray(), Colour = OverlayChart.Simulated });
                    part.Pictures.Add((c.Label.Length > 0 ? Named(c) + " (" + c.UnitEnglish + ")" : c.Name, chart.Pixels(640, 260), 640, 260, chart.Svg(640, 260)));
                }

                if (chosen.Count == 0) part.Paragraphs.Add("No channel chosen (plots: [channel]).");
                parts.Add(part);
            }

            if (wanted.Contains("faults"))
            {
                var part = new ReportPart { Key = "faults", Title = "Faults and warnings" };
                var faults = r.Events.Where(e => e.Kind is "failure" or "Failure" or "warning" or "Warning").ToList();
                if (faults.Count == 0) part.Paragraphs.Add("None.");
                else
                {
                    part.Table.Add(new[] { "Time (s)", "Code", "Source", "What" });
                    foreach (var e in faults.Take(60)) part.Table.Add(new[] { G(e.Time), e.Code, e.Source, e.English.Length > 0 ? e.English : e.Message });
                }

                parts.Add(part);
            }

            if (wanted.Contains("reliability"))
            {
                var part = new ReportPart { Key = "reliability", Title = "How far the result can be trusted" };
                try
                {
                    var rel = (JsonObject)_methods["analysis.reliability"].Run(new JsonObject())!;
                    part.Data = rel;
                    part.Paragraphs.Add("Verdict: " + (string?)rel["verdict"] + ".");
                    part.Table.Add(new[] { "Check", "Status", "Note" });
                    if (rel["checks"] is JsonObject checks)
                        foreach (var kv in checks) part.Table.Add(new[] { kv.Key, (string?)kv.Value?["status"] ?? "", (string?)kv.Value?["note"] ?? "" });
                }
                catch (ApiException ex)
                {
                    part.Paragraphs.Add("Not checked: " + Told.Of(ex).English);
                }

                parts.Add(part);
            }

            if (wanted.Contains("theory"))
            {
                var part = new ReportPart { Key = "theory", Title = "Comparison with theory" };
                if (_experiment == null || !_experiment.Spec.Metrics.Any(m => m.Theory != null))
                    part.Paragraphs.Add("No experiment with a theory value in this session (experiment metrics take theory: a number).");
                else
                {
                    part.Table.Add(new[] { "Metric", "Mean", "Theory", "Difference" });
                    for (int m = 0; m < _experiment.Spec.Metrics.Count; m++)
                    {
                        var metric = _experiment.Spec.Metrics[m];
                        if (metric.Theory is not double th) continue;
                        var v = _experiment.Runs.Where(x => m < x.Values.Length && double.IsFinite(x.Values[m])).Select(x => x.Values[m]).ToList();
                        double mean = v.Count > 0 ? v.Average() : double.NaN;
                        part.Table.Add(new[] { metric.Name, G(mean), G(th), th != 0 ? G((mean - th) / Math.Abs(th) * 100) + " %" : G(mean - th) });
                    }
                }

                parts.Add(part);
            }

            var files = new List<string>();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string title = "Engineering report" + (r.WorldTitle.Length > 0 ? ": " + r.WorldTitle : "");
            switch (format)
            {
                case "json":
                    File.WriteAllText(path, new JsonObject
                    {
                        ["title"] = title,
                        ["sections"] = new JsonArray(parts.Select(x => (JsonNode)new JsonObject
                        {
                            ["key"] = x.Key, ["title"] = x.Title, ["paragraphs"] = new JsonArray(x.Paragraphs.Select(s => (JsonNode)s).ToArray()),
                            ["table"] = new JsonArray(x.Table.Select(row => (JsonNode)new JsonArray(row.Select(c => (JsonNode)(c ?? "")).ToArray())).ToArray()),
                            ["pictures"] = new JsonArray(x.Pictures.Select(pic => (JsonNode)pic.Caption).ToArray()), ["data"] = x.Data.DeepClone()
                        }).ToArray())
                    }.ToJsonString());
                    break;
                case "md":
                {
                    string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileNameWithoutExtension(path) + "_files");
                    Directory.CreateDirectory(dir);
                    var md = new StringBuilder("# " + title + "\n");
                    int n = 0;
                    foreach (var x in parts)
                    {
                        md.Append("\n## ").Append(x.Title).Append("\n\n");
                        foreach (var para in x.Paragraphs) md.Append(para).Append("\n\n");
                        if (x.Table.Count > 0)
                        {
                            md.Append("| ").Append(string.Join(" | ", x.Table[0])).Append(" |\n|").Append(string.Concat(x.Table[0].Select(_ => "---|"))).Append('\n');
                            foreach (var row in x.Table.Skip(1)) md.Append("| ").Append(string.Join(" | ", row.Select(c => (c ?? "").Replace("|", "\\|")))).Append(" |\n");
                            md.Append('\n');
                        }

                        foreach (var pic in x.Pictures)
                        {
                            string file = Path.Combine(dir, "picture" + (++n) + ".png");
                            File.WriteAllBytes(file, PngImage.Encode(pic.Rgb, pic.W, pic.H));
                            files.Add(file);
                            md.Append("![").Append(pic.Caption).Append("](").Append(Path.GetFileName(dir)).Append('/').Append(Path.GetFileName(file)).Append(")\n\n");
                        }
                    }

                    File.WriteAllText(path, md.ToString());
                    break;
                }
                case "html":
                {
                    string E(string s) => System.Security.SecurityElement.Escape(s) ?? string.Empty;
                    var h = new StringBuilder("<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>").Append(E(title)).Append("</title><style>")
                        .Append("body{font-family:system-ui,sans-serif;margin:32px;max-width:960px;color:#1f2328;background:#fff}table{border-collapse:collapse;margin:8px 0 16px}")
                        .Append("td,th{border:1px solid #d0d7de;padding:4px 8px;text-align:left;font-size:13px}th{background:#f6f8fa}figure{margin:12px 0}figcaption{color:#57606a;font-size:13px}")
                        .Append("</style></head><body>\n<h1>").Append(E(title)).Append("</h1>\n");
                    foreach (var x in parts)
                    {
                        h.Append("<h2>").Append(E(x.Title)).Append("</h2>\n");
                        foreach (var para in x.Paragraphs) h.Append("<p>").Append(E(para)).Append("</p>\n");
                        if (x.Table.Count > 0)
                        {
                            h.Append("<table><tr>").Append(string.Concat(x.Table[0].Select(c => "<th>" + E(c) + "</th>"))).Append("</tr>\n");
                            foreach (var row in x.Table.Skip(1)) h.Append("<tr>").Append(string.Concat(row.Select(c => "<td>" + E(c ?? "") + "</td>"))).Append("</tr>\n");
                            h.Append("</table>\n");
                        }

                        foreach (var pic in x.Pictures)
                            h.Append("<figure>").Append(pic.Svg ?? "<img alt=\"" + E(pic.Caption) + "\" src=\"data:image/png;base64," + Convert.ToBase64String(PngImage.Encode(pic.Rgb, pic.W, pic.H)) + "\">")
                             .Append("<figcaption>").Append(E(pic.Caption)).Append("</figcaption></figure>\n");
                    }

                    File.WriteAllText(path, h.Append("</body></html>\n").ToString());
                    break;
                }
                default:
                {
                    var pdf = new PdfDocument();
                    pdf.Heading(title);
                    foreach (var x in parts)
                    {
                        pdf.Heading(x.Title, 2);
                        foreach (var para in x.Paragraphs) pdf.Paragraph(para);
                        if (x.Table.Count > 0) pdf.Table(x.Table);
                        foreach (var pic in x.Pictures)
                        {
                            pdf.Image(pic.Rgb, pic.W, pic.H, 420);
                            pdf.Paragraph(pic.Caption, 9);
                        }
                    }

                    File.WriteAllBytes(path, pdf.ToBytes());
                    break;
                }
            }

            files.Insert(0, path);
            return new JsonObject
            {
                ["path"] = path, ["format"] = format, ["sections"] = new JsonArray(parts.Select(x => (JsonNode)x.Key).ToArray()),
                ["bytes"] = new FileInfo(path).Length, ["files"] = new JsonArray(files.Select(f => (JsonNode)f).ToArray())
            };
        }
    }
}
