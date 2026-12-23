using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [buyuk-veri] The last analysis's results as files other tools read, at the level asked: each channel's summary (min, max,
    /// final), its statistics, the series reduced to a number of points, a time window of it, or all of it; as CSV, JSON or
    /// Parquet; a solved part's field at a moment as a VTK grid (.vtu); the world's geometry at a moment as STL or glTF (.glb).
    /// Every file carries its units, its frame, its sampling and the run's id.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddDataExportMethods()
        {
            Add("analysis.data", "{path (.csv | .json | .parquet | .arrow | .h5 | .vtu | .xdmf | .stl | .glb | .step), level: summary|stats|reduced|region|raw = raw, channels?[] (names or prefixes), from?, to?, points=2000, time? (.vtu .xdmf .stl .glb .step: the moment), object? (.vtu .xdmf: the solved part)} → {path, format, level, rows, columns, bytes, metadata{}} — the last analysis's results as a data file", AnalysisData);
        }

        private JsonNode AnalysisData(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            string path = SafePath(J.ReqStr(p, "path"), ".csv", ".json", ".parquet", ".arrow", ".feather", ".h5", ".hdf5", ".vtu", ".xdmf", ".stl", ".glb", ".step", ".stp");
            string format = Path.GetExtension(path).TrimStart('.').ToLowerInvariant() switch
            {
                "feather" => "arrow",
                "h5" => "hdf5",
                "stp" => "step",
                var e => e
            };
            string level = (J.Str(p, "level") ?? "raw").ToLowerInvariant();
            if (!new[] { "summary", "stats", "reduced", "region", "raw" }.Contains(level)) throw ApiException.BadParam("level", "one of summary | stats | reduced | region | raw");
            var inv = CultureInfo.InvariantCulture;
            var t = r.Channels.TimeArray();
            double t0 = t.Length > 0 ? t[0] : 0;
            var metadata = new Dictionary<string, string>
            {
                ["run_id"] = _lastRun ?? "",
                ["world"] = r.WorldTitle,
                ["frame"] = "world: x east, y north, z up; metres, seconds",
                ["sampling_hz"] = r.Settings.OutputRate.ToString("R", inv),
                ["level"] = level,
                ["made_with"] = BuildInfo.Line
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var result = new JsonObject { ["path"] = path, ["format"] = format, ["level"] = level };

            if (format is "vtu" or "xdmf" or "stl" or "glb" or "step")
            {
                double at = J.Num(p, "time", 0, 1e9) ?? (t.Length > 0 ? t[t.Length - 1] - t0 : 0);
                metadata["time_s"] = at.ToString("R", inv);
                if (format is "vtu" or "xdmf") WriteVtu(r, path, at + t0, J.Str(p, "object"), metadata, result, format == "xdmf");
                else WriteGeometry(r, path, format, at + t0, metadata, result);
                result["bytes"] = new FileInfo(path).Length;
                result["metadata"] = Meta(metadata);
                return result;
            }

            // the channels: by name or by the start of their name; every recorded one by default
            var asked = J.StrList(p, "channels");
            var chosen = r.Channels.Channels.Where(c => !c.Derived && (asked.Count == 0 || asked.Any(a => c.Name == a || c.Name.StartsWith(a, StringComparison.Ordinal)))).ToList();
            // [api-secenek] each of them: one that is not there was left out of the file as long as another was
            string? missing = asked.FirstOrDefault(a => !chosen.Any(c => c.Name.StartsWith(a, StringComparison.Ordinal)));
            if (missing != null || chosen.Count == 0) throw ApiException.Missing("channel", missing ?? "", r.Channels.Channels.Select(c => c.Name));
            foreach (var c in chosen) metadata["unit:" + c.Name] = c.UnitEnglish;

            double from = J.Num(p, "from", 0, 1e9) ?? 0, to = J.Num(p, "to", 0, 1e9) ?? double.PositiveInfinity;
            if (level == "region" && J.Get(p, "from") == null && J.Get(p, "to") == null) throw ApiException.BadParam("from", "a region needs from and/or to (s)");
            var rows = Enumerable.Range(0, t.Length).Where(i => t[i] - t0 >= from - 1e-12 && t[i] - t0 <= to + 1e-12).ToList();
            if (level == "reduced")
            {
                int points = (int)(J.Num(p, "points", 2, 10_000_000) ?? 2000);
                if (rows.Count > points) rows = Enumerable.Range(0, points).Select(k => rows[(int)Math.Round(k * (rows.Count - 1) / (double)(points - 1))]).Distinct().ToList();
                metadata["reduced_to"] = rows.Count.ToString(inv);
            }

            List<(string Name, double[] Values)> columns;
            if (level is "summary" or "stats")
            {
                string[] stats = level == "summary" ? new[] { "min", "max", "final" } : new[] { "mean", "sd", "min", "max", "rms", "p5", "p50", "p95", "final" };
                metadata["rows"] = string.Join(",", stats);
                columns = chosen.Select(c =>
                {
                    var v = rows.Select(i => c[i]).Where(double.IsFinite).ToList();
                    var sorted = v.OrderBy(x => x).ToList();
                    double mean = v.Count > 0 ? v.Average() : double.NaN;
                    double Stat(string s) => v.Count == 0 ? double.NaN : s switch
                    {
                        "mean" => mean,
                        "sd" => v.Count > 1 ? Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Count - 1)) : 0,
                        "min" => sorted[0],
                        "max" => sorted[sorted.Count - 1],
                        "rms" => Math.Sqrt(v.Sum(x => x * x) / v.Count),
                        "p5" => ExperimentSampling.Percentile(sorted, 0.05),
                        "p50" => ExperimentSampling.Percentile(sorted, 0.5),
                        "p95" => ExperimentSampling.Percentile(sorted, 0.95),
                        _ => v[v.Count - 1]
                    };
                    return (c.Name, stats.Select(Stat).ToArray());
                }).ToList();
                if (format is not ("parquet" or "arrow" or "hdf5")) columns.Insert(0, ("stat", stats.Select((_, k) => (double)k).ToArray()));
            }
            else
            {
                columns = new List<(string, double[])> { ("time", rows.Select(i => t[i] - t0).ToArray()) };
                columns.AddRange(chosen.Select(c => (c.Name, rows.Select(i => c[i]).ToArray())));
            }

            switch (format)
            {
                case "parquet":
                    File.WriteAllBytes(path, ScienceFiles.Parquet(columns, metadata));
                    break;
                case "arrow":
                    File.WriteAllBytes(path, ScienceFiles.Arrow(columns, metadata));
                    break;
                case "hdf5":
                    File.WriteAllBytes(path, ScienceFiles.Hdf5(columns, metadata));
                    break;
                case "json":
                {
                    var o = new JsonObject { ["metadata"] = Meta(metadata) };
                    var cols = new JsonObject();
                    foreach (var (name, values) in columns) cols[name] = new JsonArray(values.Select(v => J.N(v)).ToArray());
                    o["columns"] = cols;
                    File.WriteAllText(path, o.ToJsonString());
                    break;
                }
                default:
                {
                    var sb = new StringBuilder();
                    foreach (var kv in metadata) sb.Append("# ").Append(kv.Key).Append(": ").Append(kv.Value).Append('\n');
                    string[] statNames = metadata.TryGetValue("rows", out var rn) ? rn.Split(',') : Array.Empty<string>();
                    sb.Append(string.Join(",", columns.Select(c => c.Name.Contains(',') ? "\"" + c.Name + "\"" : c.Name))).Append('\n');
                    int n = columns[0].Values.Length;
                    for (int i = 0; i < n; i++)
                        sb.Append(string.Join(",", columns.Select((c, k) => k == 0 && statNames.Length > 0 ? statNames[i] : double.IsFinite(c.Values[i]) ? c.Values[i].ToString("R", inv) : ""))).Append('\n');
                    File.WriteAllText(path, sb.ToString());
                    break;
                }
            }

            result["rows"] = columns[0].Values.Length;
            result["columns"] = columns.Count;
            result["bytes"] = new FileInfo(path).Length;
            result["metadata"] = Meta(metadata);
            return result;
        }

        private static JsonObject Meta(Dictionary<string, string> m)
        {
            var o = new JsonObject();
            foreach (var kv in m) o[kv.Key] = kv.Value;
            return o;
        }

        /// <summary>A solved part's stress field at a moment (or a part's temperature field) as a VTK grid, or as XDMF.</summary>
        private void WriteVtu(AnalysisResult r, string path, double time, string? objectKey, Dictionary<string, string> metadata, JsonObject result, bool xdmf = false)
        {
            string? id = objectKey != null ? ObjectId(objectKey) : null;
            var s = r.Stress.FirstOrDefault(x => x.Frames.Count > 0 && x.Method != "beam" && (id == null || x.ObjectId == id));
            if (s != null)
            {
                var f = s.Frames.OrderBy(x => Math.Abs(x.Time - time)).First();
                var points = Enumerable.Range(0, s.NodeCount).Select(i => s.BodyOffset + s.BodyTurn.Rotate(s.Node(i))).ToList();
                int per = s.NodesPerElement;
                var cells = new List<(int, int[])>();
                for (int e = 0; e + per <= s.Elements.Length; e += per) cells.Add((10, new[] { s.Elements[e], s.Elements[e + 1], s.Elements[e + 2], s.Elements[e + 3] }));   // VTK_TETRA: the corners
                var fields = NodalFields.Of(s, f);
                metadata["object"] = s.ObjectId;
                metadata["frame_time_s"] = f.Time.ToString("R", CultureInfo.InvariantCulture);
                var data = new List<(string, int, double[])>
                {
                    ("von_mises_pa", 1, f.VonMises.Select(x => (double)x).Take(s.NodeCount).ToArray()),
                    ("displacement_m", 3, f.Displacement.Select(x => (double)x).Take(3 * s.NodeCount).ToArray()),
                    ("equivalent_strain", 1, fields.EquivalentStrain),
                    ("principal_stress_1_pa", 1, fields.Principal1)
                };
                File.WriteAllText(path, xdmf ? ScienceFiles.Xdmf(points, cells, data, metadata, s.ObjectId) : ScienceFiles.Vtu(points, cells, data, metadata));
                result["rows"] = points.Count;
                result["columns"] = 4;
                return;
            }

            var h = r.HeatFields.FirstOrDefault(x => x.Frames.Count > 0 && (id == null || x.ObjectId == id));
            if (h == null) throw new ApiException(ApiException.NotFound, "no solved part with a field: analysis.run {stress: [...]} or {thermal: true}", "no_field", "object");
            var centres = Enumerable.Range(0, h.Grid.Count).Select(c => h.Grid.Centre(c)).ToList();
            metadata["object"] = h.ObjectId;
            var vertices = centres.Select((_, i) => (1, new[] { i })).ToList();   // VTK_VERTEX: a cell's centre
            var temperature = new List<(string, int, double[])> { ("temperature_c", 1, Enumerable.Range(0, h.Grid.Count).Select(c => h.Cell(c, time)).ToArray()) };
            File.WriteAllText(path, xdmf ? ScienceFiles.Xdmf(centres, vertices, temperature, metadata, h.ObjectId) : ScienceFiles.Vtu(centres, vertices, temperature, metadata));
            result["rows"] = centres.Count;
            result["columns"] = 1;
        }

        /// <summary>The world's solids at a moment of the replay as STL or glTF.</summary>
        private void WriteGeometry(AnalysisResult r, string path, string format, double time, Dictionary<string, string> metadata, JsonObject result)
        {
            int i = r.Channels.Count > 0 ? AnalysisRun.SampleAt(r.Channels, time) : 0;
            var replay = ReplayAt(r, i);
            var meshes = new List<(string, List<Vec3>, List<int>)>();
            foreach (var o in replay.World.Objects)
            {
                var verts = new List<Vec3>();
                var idx = new List<int>();
                foreach (var b in replay.Physics == null ? Array.Empty<SceneBody>() : replay.Physics.BodiesOf(o.Id).Concat(replay.Physics.MachinePieces(o.Id).Select(p => p.Body)))   // [hucre-model] an arm's links too
                {
                    var shapes = b.Pieces is { Length: > 0 } pieces ? pieces.Select(x => (x, b.Position, b.Orientation)) : b.EffectiveShape != null ? new[] { (b.EffectiveShape, b.Position, b.Orientation) } : Array.Empty<(CollisionShape, Vec3, Quat)>();
                    foreach (var (shape, pos, rot) in shapes)
                    {
                        var (v, ix) = ScienceFiles.Tessellate(shape, pos, rot);
                        int baseIndex = verts.Count;
                        verts.AddRange(v);
                        idx.AddRange(ix.Select(k => k + baseIndex));
                    }
                }

                if (verts.Count > 0) meshes.Add((o.Name.Length > 0 ? o.Name : o.Id, verts, idx));
            }

            if (format == "step")
            {
                File.WriteAllText(path, ScienceFiles.Step(meshes, "RobotWin " + r.WorldTitle + " t=" + metadata["time_s"]));
                result["rows"] = meshes.Sum(m => m.Item3.Count / 3);
            }
            else if (format == "stl")
            {
                var allV = new List<Vec3>();
                var allI = new List<int>();
                foreach (var (_, v, ix) in meshes)
                {
                    int b = allV.Count;
                    allV.AddRange(v);
                    allI.AddRange(ix.Select(k => k + b));
                }

                File.WriteAllBytes(path, ScienceFiles.Stl(allV, allI, "RobotWin " + r.WorldTitle + " t=" + metadata["time_s"]));
                result["rows"] = allI.Count / 3;
            }
            else
            {
                File.WriteAllBytes(path, ScienceFiles.Glb(meshes, metadata));
                result["rows"] = meshes.Count;
            }

            result["columns"] = meshes.Count;
        }
    }
}
