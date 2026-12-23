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
    /// [api-fis] The app's plug places and bodies for the core, for the parts it draws with models of its own (World/*Models.cs:
    /// a robot cell's machines, line sensors, a stepper, a router ...): every such part and preset standing on its own in the world,
    /// and every one the built-in worlds place with their own parameters. The core reads the tables (Sandbox/PinTable, HullTable);
    /// a self-test keeps them in step with the models. [govde-uretici] Every other part's come from its model in the core
    /// (Models3D/ModelBody), for the app and for a run without a window alike.
    /// </summary>
    public static class PinBake
    {
        /// <summary>Every part, preset and world part the tables have a line for, with its model (each key once).</summary>
        private static IEnumerable<(string Key, WorldObject Object, ObjectModel Model)> Models(PartLibrary library)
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

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var o in objects)
            {
                string key = PinTable.KeyOf(o);
                if (!RobotTwin.CoreSim.Models3D.ModelBody.HasOwnModel(o.PartId) || library.Find(o.PartId!) == null || !seen.Add(key)) continue;
                ObjectModel m;
                try
                {
                    m = ObjectModels.Build(o, world, library);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is KeyNotFoundException)
                {
                    continue;
                }

                yield return (key, o, m);
            }
        }

        /// <summary>
        /// [govde-uretici] Parts drawn elsewhere than their body in the core stands: the box, the output's shaft or a plug more than
        /// 2 µm apart, worked out here from the drawn scene and there from the same model.
        /// </summary>
        public static List<string> Apart(PartLibrary library)
        {
            var apart = new List<string>();
            var world = new WorldDocument();
            foreach (var o in library.Parts.Select(d => new WorldObject { Kind = WorldObjectKind.Component, PartId = d.Id })
                         .Concat(library.Presets.Select(p => new WorldObject { Kind = WorldObjectKind.Component, PartId = p.PartId, PresetId = p.Id })))
            {
                if (RobotTwin.CoreSim.Models3D.ModelBody.Of(o, library) is not { } core) continue;
                var drawn = ObjectModels.Build(o, world, library);
                var b = drawn.CollisionBounds.IsEmpty ? drawn.Bounds : drawn.CollisionBounds;
                bool Off(RobotTwin.CoreSim.Mechanics.Vec3 a, double x, double y, double z) => Math.Abs(a.X - x) > 2e-6 || Math.Abs(a.Y - y) > 2e-6 || Math.Abs(a.Z - z) > 2e-6;
                if (Off(core.Min, b.X, b.Y, b.Z) || Off(core.Max, b.X + b.SizeX, b.Y + b.SizeY, b.Z + b.SizeZ)) apart.Add(PinTable.KeyOf(o) + " box");
                bool machine = CellParts.IsCellPart(o.PartId);   // [hucre-model] an arm's flange is its last link's, no output of its body
                if (!machine && (core.Port == null) != (drawn.Port == null) || core.Port is { } port && drawn.Port is { } at && Off(port.Pivot, at.Pivot.X, at.Pivot.Y, at.Pivot.Z)) apart.Add(PinTable.KeyOf(o) + " output");
                if (drawn.Pins.Count != core.Pins.Count || drawn.Pins.Any(p => !core.Pins.TryGetValue(p.Pin, out var plug) || Off(plug, p.Local.X, p.Local.Y, p.Local.Z))) apart.Add(PinTable.KeyOf(o) + " pins");
            }

            return apart;
        }

        /// <summary>
        /// [govde-zarf] The bodies' table (part-hulls.txt, Sandbox/HullTable): the hull each part's model gives the physics
        /// (World/ModelHulls), its points in tenths of a millimetre.
        /// </summary>
        public static string ExportHulls(PartLibrary library)
        {
            var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, o, model) in Models(library))
                if (ReadyParts.Geometry(o) == null && DriveParts.Geometry(o) == null) lines[key] = HullTable.Line(key, ModelHulls.Of(model));
            return Text("# [govde-zarf] made by the app's model generators (Studio Automation/PinBake, RobotWinStudio --bake-pins); the self-test keeps it current\n", lines);
        }

        /// <summary>The table as the core reads it (pin-places.txt): one line a part, numbers in micrometres.</summary>
        public static string Export(PartLibrary library)
        {
            var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, _, m) in Models(library))
            {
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

            return Text("# [api-fis] made by the app's model generators (Studio Automation/PinBake, RobotWinStudio --bake-pins); the self-test keeps it current\n", lines);
        }

        private static string Text(string head, SortedDictionary<string, string> lines)
        {
            // a preset's or a world part's line the same as the one the core falls back to (PinTable.Find) is left out
            string? Payload(string key) => lines.TryGetValue(key, out var l) ? l.Substring(l.IndexOf('\t')) : null;
            var text = new StringBuilder(head);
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
