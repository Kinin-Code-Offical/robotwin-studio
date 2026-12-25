using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [arazi-api] A world's ground made and shaped through world.edit (its <c>terrain</c> op): laid flat or from heights, raised, smoothed,
    /// cut by a ramp, stamped, painted, crossed by a road, made larger. The same operations the World page's terrain tools call.
    /// </summary>
    internal static class TerrainEditing
    {
        private static readonly string[] Dab = { "op", "tool", "points", "radius", "hardness", "shape", "angle_deg", "amount" };

        /// <summary>The tools, each with the fields it takes.</summary>
        private static readonly Dictionary<string, string[]> Tools = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["create"] = new[] { "op", "tool", "width", "depth", "cell", "layer", "uneven", "heights" },
            ["resample"] = new[] { "op", "tool", "width", "depth", "cell" },
            ["extend"] = new[] { "op", "tool", "west", "east", "south", "north" },
            ["remove"] = new[] { "op", "tool" },
            ["raise"] = Dab,
            ["noise"] = Dab.Append("scale").ToArray(),
            ["smooth"] = Dab,
            ["flatten"] = Dab.Append("height").ToArray(),
            ["terrace"] = Dab.Append("step").ToArray(),
            ["erode"] = Dab.Concat(new[] { "passes", "repose_deg" }).ToArray(),
            ["pinch"] = Dab,
            ["smudge"] = Dab,
            ["paint"] = Dab.Append("layer").ToArray(),
            ["fill"] = new[] { "op", "tool", "layer" },
            ["ramp"] = new[] { "op", "tool", "from", "to", "width", "hardness" },
            ["stamp"] = new[] { "op", "tool", "kind", "points", "angle_deg", "height", "length", "width" },
            ["road"] = new[] { "op", "tool", "points", "width", "layer", "flatten" },
        };

        private static readonly (string Name, TerrainStamp Kind, double Height, double Length, double Width)[] Stamps =
        {
            ("bump", TerrainStamp.Bump, 0.03, 0.3, 0.3), ("pothole", TerrainStamp.Pothole, 0.04, 0.3, 0.3), ("speed_bump", TerrainStamp.SpeedBump, 0.015, 0.12, 0.8),
            ("kerb", TerrainStamp.Kerb, 0.04, 0.1, 1.0), ("step", TerrainStamp.Step, 0.03, 0.4, 0.6)
        };

        /// <summary>The largest ground a side (m), as on the World page: 2049 points at 1 m cells.</summary>
        private const double MaxGround = 2000, MaxCell = 5;

        /// <summary>One terrain op on the world; what it says besides goes to <paramref name="note"/>.</summary>
        public static void Apply(WorldDocument doc, JsonObject op, Action<string> note)
        {
            string tool = J.ReqStr(op, "tool");
            if (!Tools.TryGetValue(tool, out var fields)) throw ApiException.UnknownName("tool", tool, Tools.Keys, "tool", "invalid_param");
            ApiException.OnlyFields(op, "terrain '" + tool + "'", fields);
            if (tool == "create")
            {
                Lay(doc, Create(doc, op, note));
                doc.Environment.Walls = false;
                // what stood on the floor stands on the ground
                foreach (var o in doc.Objects.Where(o => o.Pose.Z < 0.002)) o.Pose.Z = doc.Terrain!.Height(o.Pose.X, o.Pose.Y);
                return;
            }

            var map = doc.Terrain ?? throw ApiException.BadParam("tool", "the world has no terrain yet (tool: create)");
            switch (tool)
            {
                case "remove":
                    doc.Terrain = null;
                    return;
                case "resample":
                {
                    double cell = J.Num(op, "cell", TerrainMap.MinCell, MaxCell) ?? map.CellSize;
                    var next = map.Resampled(J.Num(op, "width", 0.1, MaxGround) ?? map.Width, J.Num(op, "depth", 0.1, MaxGround) ?? map.Depth, cell);
                    Coarser(next, cell, note);
                    Lay(doc, next);
                    return;
                }

                case "extend":
                {
                    double Side(string name) => J.Num(op, name, 0, MaxGround) ?? 0;
                    double west = Side("west"), east = Side("east"), south = Side("south"), north = Side("north");
                    if (Math.Max(Math.Max(west, east), Math.Max(south, north)) < map.CellSize / 2) throw ApiException.BadParam("west", "how much ground to add on a side (m): west, east, south or north, a cell (" + Text(map.CellSize) + " m) at least");
                    Lay(doc, map.Extended(west, east, south, north) ?? throw ApiException.BadParam("west", "a terrain has at most 2049 × 2049 points: resample it to a larger cell first"));
                    return;
                }

                case "fill":
                    map.FillLayer(LayerOf(op, null));
                    return;
                case "ramp":
                {
                    var (x0, y0, h0) = End(map, op, "from");
                    var (x1, y1, h1) = End(map, op, "to");
                    if ((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) < map.CellSize * map.CellSize) throw ApiException.BadParam("to", "a cell (" + Text(map.CellSize) + " m) or more from 'from'");
                    double width = J.Num(op, "width", 1e-3, MaxGround) ?? 0.6;
                    Reaches(map, new List<(double, double)> { (x0, y0), (x1, y1) }, width / 2, "from");
                    TerrainSculpt.Ramp(map, x0, y0, h0, x1, y1, h1, width, J.Num(op, "hardness", 0, 1) ?? 0.35);
                    return;
                }

                case "stamp":
                {
                    string kind = J.ReqStr(op, "kind");
                    var s = Stamps.FirstOrDefault(k => k.Name == kind);
                    if (s.Name == null) throw ApiException.UnknownName("kind", kind, Stamps.Select(k => k.Name), "kind", "invalid_param");
                    double height = J.Num(op, "height", -100, 100) ?? s.Height, length = J.Num(op, "length", 1e-3, MaxGround) ?? s.Length, width = J.Num(op, "width", 1e-3, MaxGround) ?? s.Width;
                    var at = Places(op, 1);
                    Reaches(map, at, Math.Max(length, width) / 2, "points");
                    foreach (var (x, y) in at) TerrainSculpt.Stamp(map, s.Kind, x, y, J.Num(op, "angle_deg", -36000, 36000) ?? 0, height, length, width);
                    return;
                }

                case "road":
                {
                    double width = J.Num(op, "width", 1e-2, MaxGround) ?? 0.6;
                    var along = Places(op, 2);
                    Reaches(map, along, width / 2, "points");
                    TerrainSculpt.Road(map, along, width, LayerOf(op, "asphalt"), J.Bool(op, "flatten", true));
                    return;
                }

                default:
                    Brush(map, tool, op);
                    return;
            }
        }

        /// <summary>A brush put down at each point in turn, at its full weight inside the hard part of its radius.</summary>
        private static void Brush(TerrainMap map, string tool, JsonObject op)
        {
            var b = new TerrainBrush { Radius = J.Num(op, "radius", 1e-3, MaxGround) ?? 0.3, Hardness = J.Num(op, "hardness", 0, 1) ?? 0.35, Rotation = J.Num(op, "angle_deg", -36000, 36000) ?? 0 };
            if (J.Str(op, "shape") is { } shape)
            {
                var shapes = Enum.GetNames(typeof(TerrainBrushShape)).Select(n => n.ToLowerInvariant()).ToArray();
                int k = Array.IndexOf(shapes, shape);
                if (k < 0) throw ApiException.UnknownName("shape", shape, shapes, "shape", "invalid_param");
                b.Shape = (TerrainBrushShape)k;
            }

            var at = Places(op, tool == "smudge" ? 2 : 1);
            Reaches(map, at, b.Reach, "points");
            double Metres() => J.ReqNum(op, "amount", -1000, 1000);
            double Share(double least = 0) => J.Num(op, "amount", least, 1) ?? 1;
            Action<double, double> dab;
            switch (tool)
            {
                case "raise":
                {
                    double by = Metres();
                    dab = (x, y) => TerrainSculpt.Raise(map, b, x, y, by);
                    break;
                }

                case "noise":
                {
                    double by = Metres();
                    b.NoiseScale = J.Num(op, "scale", 1e-3, MaxGround) ?? b.NoiseScale;
                    dab = (x, y) => TerrainSculpt.Noise(map, b, x, y, by);
                    break;
                }

                case "smooth":
                {
                    double share = Share();
                    dab = (x, y) => TerrainSculpt.Smooth(map, b, x, y, share);
                    break;
                }

                case "flatten":
                {
                    double share = Share(), to = J.Num(op, "height", -1000, 1000) ?? map.Height(at[0].X, at[0].Y);
                    dab = (x, y) => TerrainSculpt.Flatten(map, b, x, y, to, share);
                    break;
                }

                case "terrace":
                {
                    double share = Share(), step = J.Num(op, "step", 1e-3, 100) ?? b.TerraceStep;
                    dab = (x, y) => TerrainSculpt.Terrace(map, b, x, y, step, share);
                    break;
                }

                case "erode":
                {
                    double share = J.Num(op, "amount", 0, 1) ?? 0.5;
                    int passes = J.Int(op, "passes", 1, 1000) ?? 30;
                    double? repose = J.Num(op, "repose_deg", 0.1, 89);
                    dab = (x, y) => TerrainSculpt.Erode(map, b, x, y, passes, share, repose);
                    break;
                }

                case "pinch":
                {
                    double share = Share(-1);
                    dab = (x, y) => TerrainSculpt.Pinch(map, b, x, y, share);
                    break;
                }

                case "smudge":
                {
                    double share = Share();
                    for (int i = 1; i < at.Count; i++) TerrainSculpt.Smudge(map, b, at[i].X, at[i].Y, at[i].X - at[i - 1].X, at[i].Y - at[i - 1].Y, share);
                    return;
                }

                default:   // paint
                {
                    double share = Share();
                    b.Layer = LayerOf(op, null);
                    dab = (x, y) => TerrainSculpt.Paint(map, b, x, y, share);
                    break;
                }
            }

            foreach (var (x, y) in at) dab(x, y);
        }

        private static TerrainMap Create(WorldDocument doc, JsonObject op, Action<string> note)
        {
            string layer = TerrainLayers.Get(LayerOf(op, "grass")).Id;
            if (J.Get(op, "heights") is { } raw)
            {
                foreach (string side in new[] { "width", "depth" })
                    if (J.Has(op, side)) throw ApiException.BadParam(side, "the heights have it: their columns and rows, a 'cell' apart");
                if (J.Has(op, "uneven")) throw ApiException.BadParam("uneven", "the heights say how the ground goes");
                double cell = J.ReqNum(op, "cell", TerrainMap.MinCell, MaxCell);
                if (!(raw is JsonArray rows) || rows.Count < 2 || !(rows[0] is JsonArray first) || first.Count < 2)
                    throw ApiException.BadParam("heights", "expected rows of heights (m), from −Y to +Y, each from −X to +X, two or more of each");
                if ((long)rows.Count * first.Count > TerrainMap.MaxSamples) throw ApiException.BadParam("heights", "a terrain has at most 2049 × 2049 points");
                var made = new TerrainMap((first.Count - 1) * cell, (rows.Count - 1) * cell, cell, 0, 0, layer);
                for (int r = 0; r < rows.Count; r++)
                {
                    if (!(rows[r] is JsonArray row) || row.Count != first.Count) throw ApiException.BadParam("heights[" + r + "]", "expected " + first.Count + " heights, as in the first row");
                    for (int c = 0; c < row.Count; c++)
                    {
                        if (!J.TryNumber(row[c], out double h) || !(Math.Abs(h) <= 1000)) throw ApiException.BadParam("heights[" + r + "][" + c + "]", "expected a height within ±1000 m");
                        made.Heights[made.Index(c, r)] = (float)h;
                    }
                }

                made.NotifyAll();
                return made;
            }

            double width = J.Num(op, "width", 0.1, MaxGround) ?? Math.Max(2, doc.Environment.Width), depth = J.Num(op, "depth", 0.1, MaxGround) ?? Math.Max(2, doc.Environment.Depth);
            double fine = J.Num(op, "cell", TerrainMap.MinCell, MaxCell) ?? Math.Max(0.02, Math.Round(Math.Max(width, depth) / 300, 2));   // about 300 points a side
            var map = new TerrainMap(width, depth, fine, 0, 0, layer);
            Coarser(map, fine, note);
            if (J.Bool(op, "uneven", false)) TerrainSculpt.Uneven(map);
            return map;
        }

        private static void Coarser(TerrainMap map, double asked, Action<string> note)
        {
            if (map.CellSize > asked * 1.0001) note("terrain: a cell of " + Text(asked) + " m would pass 2049 × 2049 points: it is " + Text(map.CellSize) + " m");
        }

        private static void Lay(WorldDocument doc, TerrainMap map)
        {
            doc.Terrain = map;
            doc.Environment.Width = map.Width;
            doc.Environment.Depth = map.Depth;
        }

        private static int LayerOf(JsonObject op, string? fallback)
        {
            string id = J.Str(op, "layer") ?? fallback ?? J.ReqStr(op, "layer");
            return TerrainLayers.Find(id)?.Index ?? throw ApiException.UnknownName("layer", id, TerrainLayers.All.Select(l => l.Id), "layer", "invalid_param");
        }

        internal static List<(double X, double Y)> Places(JsonObject op, int least)
        {
            if (!(J.Get(op, "points") is JsonArray list) || list.Count < least || list.Count > 10000) throw ApiException.BadParam("points", "expected " + least + " … 10000 points [x, y] in m");
            return list.Select((q, i) => Point(q, "points[" + i + "]")).ToList();
        }

        /// <summary>[x, y] on the ground plane (m).</summary>
        internal static (double X, double Y) Point(JsonNode? q, string at) =>
            q is JsonArray { Count: 2 } xy && J.TryNumber(xy[0], out double x) && J.TryNumber(xy[1], out double y) && Math.Abs(x) <= 1e4 && Math.Abs(y) <= 1e4
                ? (x, y) : throw ApiException.BadParam(at, "expected [x, y] in m, within ±10000");

        /// <summary>A ramp's end: [x, y] at the ground's height there, or [x, y, height].</summary>
        private static (double X, double Y, double H) End(TerrainMap map, JsonObject op, string name)
        {
            if (J.Get(op, name) is JsonArray { Count: 2 } two)
            {
                var (x, y) = Point(two, name);
                return (x, y, map.Height(x, y));
            }

            if (!(J.Get(op, name) is JsonArray { Count: 3 })) throw ApiException.BadParam(name, "expected [x, y] (at the ground's height there) or [x, y, height] in m");
            var v = J.Vec(op, name, 1e4)!.Value;
            return (v.X, v.Y, v.Z);
        }

        /// <summary>A tool put down wholly beside the ground did nothing, and said nothing: it is refused, with the ground's extent.</summary>
        private static void Reaches(TerrainMap map, List<(double X, double Y)> at, double reach, string param)
        {
            if (at.Any(p => p.X + reach >= map.OriginX && p.X - reach <= map.OriginX + map.Width && p.Y + reach >= map.OriginY && p.Y - reach <= map.OriginY + map.Depth)) return;
            throw ApiException.BadParam(param, "not on the terrain, which goes from (" + Text(map.OriginX) + ", " + Text(map.OriginY) + ") to (" + Text(map.OriginX + map.Width) + ", " + Text(map.OriginY + map.Depth) + ") m");
        }

        internal static string Text(double v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The ground's size, its lowest and highest point, and the layers on it with their share of its points.</summary>
        public static JsonObject Describe(TerrainMap map)
        {
            var share = new double[TerrainLayers.Count];
            foreach (int l in map.ActiveLayers)
                if (map.LayerWeights(l) is { } w)
                    foreach (byte b in w) share[l] += b;
            double all = Math.Max(1, share.Sum());
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (float h in map.Heights) (lo, hi) = (Math.Min(lo, h), Math.Max(hi, h));
            return new JsonObject
            {
                ["width"] = J.N(map.Width), ["depth"] = J.N(map.Depth), ["cell"] = J.N(map.CellSize), ["columns"] = map.Columns, ["rows"] = map.Rows,
                ["center"] = new JsonArray(J.N(map.CenterX), J.N(map.CenterY)), ["min"] = J.N(lo), ["max"] = J.N(hi),
                ["layers"] = new JsonArray(Enumerable.Range(0, share.Length).Where(l => share[l] > 0).OrderByDescending(l => share[l])
                    .Select(l => (JsonNode)new JsonObject { ["id"] = TerrainLayers.Get(l).Id, ["share"] = J.N(share[l] / all) }).ToArray())
            };
        }

        /// <summary>The ground's heights as <c>create</c> takes them: rows from −Y to +Y, each from −X to +X.</summary>
        public static JsonArray HeightsOf(TerrainMap map)
        {
            var rows = new JsonArray();
            for (int r = 0; r < map.Rows; r++)
            {
                var row = new JsonArray();
                for (int c = 0; c < map.Columns; c++) row.Add(J.N(map.Heights[map.Index(c, r)]));
                rows.Add(row);
            }

            return rows;
        }
    }
}
