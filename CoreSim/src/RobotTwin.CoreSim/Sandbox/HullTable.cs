using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [govde-zarf] The body the app hands the physics for a part: the convex hull of its own 3D model, from a table the app
    /// writes beside the pins' (Studio Automation/PinBake, RobotWinStudio --bake-pins; <see cref="PinTable"/>'s keys). A run
    /// without a window had every part as its bounding box: a gear motor's weight lay 1.5 mm and a display's 5 mm from where
    /// it is, and an encoder motor turned three times as hard.
    /// </summary>
    public static class HullTable
    {
        /// <summary>A line's numbers are tenths of a millimetre: the grid the app snaps a model's points to.</summary>
        public const double Unit = 1e-4;

        private static Dictionary<string, List<Vec3>>? _table;

        /// <summary>The hulls' points (metres, object frame) by <see cref="PinTable.KeyOf"/>; an empty one is a part the app has a box for.</summary>
        public static IReadOnlyDictionary<string, List<Vec3>> All => _table ??= Parse(new StringReader(Source()));

        /// <summary>The hull of this object's model: its own parameters' when the table has them, else its preset's, else its part's; null for none.</summary>
        public static IReadOnlyList<Vec3>? Find(WorldObject o)
        {
            var all = All;
            string part = (o.PartId ?? string.Empty) + "|";
            if (!all.TryGetValue(PinTable.KeyOf(o), out var hull) && (o.PresetId == null || !all.TryGetValue(part + o.PresetId, out hull)) && !all.TryGetValue(part, out hull)) return null;
            return hull.Count >= 4 ? hull : null;
        }

        /// <summary>
        /// The part's body with its model's hull for a shape, when the two are the same body: a part its parameters made
        /// another size than the model the table has keeps its box.
        /// </summary>
        public static WorldBodyGeometry Shape(WorldObject o, WorldBodyGeometry g)
        {
            if (g.Shape != "box" || Find(o) is not { } hull) return g;
            var app = PinTable.Find(o);
            var (min, max) = app != null ? (app.Min, app.Max) : Bounds(hull);
            if (!Near(min, g.Min, max - min) || !Near(max, g.Max, max - min)) return g;
            if (app != null) (g.Min, g.Max) = (min, max);   // (a data sheet's size, a few hundredths off the model's: its pins stood that much away)
            g.Shape = "hull";
            g.Hull = hull.ToList();
            return g;
        }

        /// <summary>Two corners of a box of this size are the same corner: within half a millimetre, or a twentieth of the box.</summary>
        private static bool Near(Vec3 a, Vec3 b, Vec3 size)
        {
            static bool One(double d, double s) => Math.Abs(d) <= Math.Max(5e-4, 0.05 * s);
            return One(a.X - b.X, size.X) && One(a.Y - b.Y, size.Y) && One(a.Z - b.Z, size.Z);
        }

        public static (Vec3 Min, Vec3 Max) Bounds(IReadOnlyList<Vec3> points)
        {
            var min = points[0];
            var max = points[0];
            foreach (var p in points)
            {
                min = new Vec3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new Vec3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }

            return (min, max);
        }

        /// <summary>A line of the table.</summary>
        public static string Line(string key, IReadOnlyList<Vec3>? hull) =>
            key + "\t" + string.Join(" ", (hull ?? Array.Empty<Vec3>()).SelectMany(p => new[] { p.X, p.Y, p.Z }).Select(v => (Math.Round(v / Unit) + 0.0).ToString("0", CultureInfo.InvariantCulture)));

        /// <summary>Reads a table in the app's format.</summary>
        public static Dictionary<string, List<Vec3>> Parse(TextReader reader)
        {
            var table = new Dictionary<string, List<Vec3>>(StringComparer.OrdinalIgnoreCase);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0 || line[0] == '#') continue;
                var v = line.Substring(tab + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, NumberStyles.Float, CultureInfo.InvariantCulture) * Unit).ToArray();
                var points = new List<Vec3>(v.Length / 3);
                for (int i = 0; i + 2 < v.Length; i += 3) points.Add(new Vec3(v[i], v[i + 1], v[i + 2]));
                table[line.Substring(0, tab)] = points;
            }

            return table;
        }

        /// <summary>The table as built into the core (its text; empty when missing).</summary>
        public static string Source()
        {
            using var stream = typeof(HullTable).Assembly.GetManifestResourceStream("part-hulls.txt");
            if (stream == null) return string.Empty;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Replace("\r\n", "\n");
        }

        /// <summary>
        /// The keys whose bodies in one table are not the other's: a point with none of the other's within the grid's step and a
        /// hundredth of the body (a model's points lie on the grid's halves too, and round either way from one processor to another).
        /// </summary>
        public static List<string> Differences(string fresh, string kept)
        {
            var a = Parse(new StringReader(fresh));
            var b = Parse(new StringReader(kept));
            var differ = a.Keys.Except(b.Keys, StringComparer.OrdinalIgnoreCase).Concat(b.Keys.Except(a.Keys, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (var (key, one) in a)
            {
                if (!b.TryGetValue(key, out var two)) continue;
                if (one.Count == 0 && two.Count == 0) continue;
                if (one.Count == 0 || two.Count == 0) { differ.Add(key); continue; }
                var (min, max) = Bounds(one);
                double near = 2.5 * Unit + 0.01 * (max - min).Length;
                if (one.Any(p => two.All(q => (p - q).Length > near)) || two.Any(p => one.All(q => (p - q).Length > near))) differ.Add(key);
            }

            return differ;
        }
    }
}
