using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [api-fis] Where the app's model generators put a part's pins: a table the app writes (Studio Automation/PinBake, kept
    /// current by its self-test) for every library part and preset standing on its own and every part the built-in worlds
    /// place, with the body the app hands the physics. A headless run plugs its cables at these places, carried onto the body
    /// it has for the part (the same, for the parts the core models as the app does), not at places guessed from a footprint.
    /// </summary>
    public static class PinTable
    {
        /// <summary>One part's entry: the app's body (metres, object frame) and its pins there.</summary>
        public sealed class Entry
        {
            public Vec3 Min { get; set; }
            public Vec3 Max { get; set; }
            public Dictionary<string, Vec3> Pins { get; } = new Dictionary<string, Vec3>(StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<string, Entry>? _table;

        /// <summary>The table's key for an object: its part, its preset and its parameters (sorted, case-blind).</summary>
        public static string KeyOf(WorldObject o)
        {
            var key = (o.PartId ?? string.Empty) + "|" + (o.PresetId ?? string.Empty);
            if (o.Parameters.Count == 0) return key;
            var parts = o.Parameters
                .Where(kv => !string.IsNullOrEmpty(kv.Value))
                .Select(kv => kv.Key.ToLowerInvariant() + "=" + kv.Value.Replace('\t', ' ').Replace('|', '/'))
                .OrderBy(s => s, StringComparer.Ordinal);
            return key + "|" + string.Join(";", parts);
        }

        /// <summary>The entries, read once from the table built into the core.</summary>
        public static IReadOnlyDictionary<string, Entry> All => _table ??= Load();

        /// <summary>
        /// The app's entry for this object: its own parameters' when the table has them, else its preset's, else its part's
        /// (the generator's pins of the part as it comes, the nearest the app has); null for a part the app gives no pins.
        /// </summary>
        public static Entry? Find(WorldObject o)
        {
            var all = All;
            if (all.TryGetValue(KeyOf(o), out var e)) return e;
            if (o.PresetId != null && all.TryGetValue((o.PartId ?? string.Empty) + "|" + o.PresetId, out e)) return e;
            return all.TryGetValue((o.PartId ?? string.Empty) + "|", out e) ? e : null;
        }

        /// <summary>[govde-zarf] The table's key for a part soldered on a board: its footprint and its part.</summary>
        public static string BoardKey(string footprint, string part) => "@" + footprint + "|" + part;

        /// <summary>
        /// [govde-zarf] Where a wire goes into a connector or a module on a board, by its pad (metres from its footprint's origin:
        /// x as the footprint's, y against it, z over the board's face); null when the app has no such part.
        /// </summary>
        public static Vec3? OnBoard(string footprint, string part, string pad) =>
            All.TryGetValue(BoardKey(footprint, part), out var e) && e.Pins.TryGetValue(pad, out var at) ? at : null;

        /// <summary>
        /// A pin's place on the body the core has for the part (metres): the app's place, at the same spot of the body each way
        /// (the same place when the bodies agree; a lead's tip under the body stays under it). Null when the app has no such pin.
        /// </summary>
        public static Vec3? PlaceOn(WorldObject o, string pin, WorldBodyGeometry body, Design.PartLibrary? library = null)
        {
            var e = Find(o);
            if (e == null || !e.Pins.TryGetValue(pin, out var p)) return null;
            // [servo-kablo] a servo whose own lead is set and whose line here is its part's as it comes: the plug stands that
            // much further out along the lead (nearer for a shorter one), where the app's model draws it
            if (library != null && !All.ContainsKey(KeyOf(o)) && ServoLeads.Shift(o, library) is var longer && longer != 0)
                p = new Vec3(p.X + Math.Sign(p.X) * longer, p.Y, p.Z);
            static double Map(double v, double a0, double a1, double b0, double b1)
            {
                double size = a1 - a0;
                if (size < 1e-6) return v - (a0 + a1) / 2 + (b0 + b1) / 2;
                return b0 + (v - a0) / size * (b1 - b0);
            }

            return new Vec3(Map(p.X, e.Min.X, e.Max.X, body.Min.X, body.Max.X), Map(p.Y, e.Min.Y, e.Max.Y, body.Min.Y, body.Max.Y), Map(p.Z, e.Min.Z, e.Max.Z, body.Min.Z, body.Max.Z));
        }

        /// <summary>Reads a table in the app's format (one line a part; numbers in micrometres).</summary>
        public static Dictionary<string, Entry> Parse(TextReader reader)
        {
            var table = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var cells = line.Split('\t');
                if (cells.Length < 3) continue;
                var box = Numbers(cells[1]);
                if (box.Length != 6) continue;
                var e = new Entry { Min = new Vec3(box[0], box[1], box[2]), Max = new Vec3(box[3], box[4], box[5]) };
                for (int i = 2; i < cells.Length; i++)
                {
                    int eq = cells[i].IndexOf('=');
                    if (eq <= 0) continue;
                    var v = Numbers(cells[i].Substring(eq + 1));
                    if (v.Length == 3) e.Pins[cells[i].Substring(0, eq)] = new Vec3(v[0], v[1], v[2]);
                }

                table[cells[0]] = e;
            }

            return table;
        }

        private static double[] Numbers(string s) =>
            s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, NumberStyles.Float, CultureInfo.InvariantCulture) * 1e-6).ToArray();

        /// <summary>The table as built into the core (its text; empty when missing).</summary>
        public static string Source()
        {
            using var stream = typeof(PinTable).Assembly.GetManifestResourceStream("pin-places.txt");
            if (stream == null) return string.Empty;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Replace("\r\n", "\n");
        }

        private static Dictionary<string, Entry> Load() => Parse(new StringReader(Source()));
    }
}
