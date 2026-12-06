using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Automation
{
    /// <summary>
    /// [api-fis] The app's plug places for the core: every library part and preset standing on its own in the world, and every
    /// part the built-in worlds place with their own parameters, built by the app's model generators (World/ObjectModels), with
    /// the body the physics gets and each pin's place in the object's frame. The core reads the table (Sandbox/PinTable), so a
    /// headless run plugs its cables where the app does; a Studio test keeps it in step with the generators.
    /// </summary>
    public static class PinBake
    {
        /// <summary>The table as the core reads it (pin-places.txt): one line a part, numbers in micrometres.</summary>
        public static string Export(PartLibrary library)
        {
            var objects = new List<WorldObject>();
            var world = new WorldDocument();
            foreach (var def in library.Parts.OrderBy(d => d.Id, StringComparer.Ordinal))
                objects.Add(new WorldObject { Kind = WorldObjectKind.Component, PartId = def.Id });
            foreach (var preset in library.Presets.OrderBy(p => p.Id, StringComparer.Ordinal))
                objects.Add(new WorldObject { Kind = WorldObjectKind.Component, PartId = preset.PartId, PresetId = preset.Id });
            foreach (var name in WorldCatalog.Names)
            {
                var w = WorldCatalog.Build(name, library);
                if (w == null) continue;
                foreach (var o in w.Objects)
                    if (o.Kind == WorldObjectKind.Component && o.PartId != null) objects.Add(o);
            }

            var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var o in objects)
            {
                string key = PinTable.KeyOf(o);
                if (lines.ContainsKey(key) || library.Find(o.PartId!) == null) continue;
                ObjectModel m;
                try
                {
                    m = ObjectModels.Build(o, world, library);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is KeyNotFoundException)
                {
                    continue;
                }

                if (m.Pins.Count == 0) continue;
                var b = m.CollisionBounds.IsEmpty ? m.Bounds : m.CollisionBounds;
                if (b.IsEmpty) continue;
                var sb = new StringBuilder(key);
                sb.Append('\t').Append(Um(b.X)).Append(' ').Append(Um(b.Y)).Append(' ').Append(Um(b.Z))
                  .Append(' ').Append(Um(b.X + b.SizeX)).Append(' ').Append(Um(b.Y + b.SizeY)).Append(' ').Append(Um(b.Z + b.SizeZ));
                foreach (var p in m.Pins)
                {
                    if (p.Pin.IndexOfAny(new[] { '\t', '=', ' ' }) >= 0) continue;
                    sb.Append('\t').Append(p.Pin).Append('=').Append(Um(p.Local.X)).Append(' ').Append(Um(p.Local.Y)).Append(' ').Append(Um(p.Local.Z));
                }

                lines[key] = sb.ToString();
            }

            // a preset's or a world part's line the same as the one the core falls back to (PinTable.Find) is left out
            string? Payload(string key) => lines.TryGetValue(key, out var l) ? l.Substring(l.IndexOf('\t')) : null;
            var text = new StringBuilder("# [api-fis] made by the app's model generators (Studio Automation/PinBake, RobotWinStudio --bake-pins); the self-test keeps it current\n");
            foreach (var (key, line) in lines)
            {
                var cells = key.Split('|');
                string part = cells[0] + "|";
                string? fallback = cells.Length > 2 ? Payload(cells[0] + "|" + cells[1]) ?? Payload(part) : cells[1].Length > 0 ? Payload(part) : null;
                if (fallback != null && fallback == line.Substring(line.IndexOf('\t'))) continue;
                text.Append(line).Append('\n');
            }
            return text.ToString();
        }

        // [kurulum-arm64] + 0.0 makes a negative zero plain zero: x64 and ARM64 reach the same place as -0 and +0, and the
        // table is compared as text
        private static string Um(double metres) => (Math.Round(metres * 1e6) + 0.0).ToString("0", CultureInfo.InvariantCulture);
    }
}
