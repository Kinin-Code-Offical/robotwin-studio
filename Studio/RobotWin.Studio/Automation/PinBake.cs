using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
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
                if (library.Find(o.PartId!) == null || !seen.Add(key)) continue;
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

        /// <summary>The library's connectors and modules a cable plugs into on a board, on the footprint each comes with, and those of the built-in worlds' boards.</summary>
        private static IEnumerable<(Footprint Footprint, PartDefinition Part, IReadOnlyDictionary<string, string>? Parameters)> OnBoards(PartLibrary library)
        {
            static bool Plugs(PartDefinition def) => def.Symbol is SymbolKind.Connector or SymbolKind.Board;
            foreach (var def in library.Parts.Where(Plugs))
                if (def.Footprint is { Length: > 0 } id && FootprintLibrary.Get(id) is { } fp) yield return (fp, def, null);
            foreach (var name in WorldCatalog.Names)
            {
                if (WorldCatalog.Build(name, library) is not { } w) continue;
                foreach (var design in w.Objects.Where(o => o.Kind == WorldObjectKind.Board).Select(o => w.FindDesign(o.DesignId)?.Package.Schematic))
                {
                    if (design == null || PinPlaces.BoardOf(design, library) is not { } board) continue;
                    foreach (var on in board.Components)
                        if (design.FindPart(on.RefDes) is { } part && library.Find(part.PartId) is { } def && Plugs(def) && FootprintLibrary.Get(on.FootprintId) is { } fp)
                            yield return (fp, def, design.ResolveParameters(library, part));
                }
            }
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

            // [govde-zarf] and a connector's or a module's as it sits on a design's board, by its pads
            foreach (var (footprint, def, p) in OnBoards(library))
            {
                string key = PinTable.BoardKey(footprint.Id, def.Id);
                if (lines.ContainsKey(key)) continue;
                var pads = Models3D.ComponentModels.CreateOnBoard(footprint, def, p, string.Empty, "X1").PadAnchors
                    .Where(a => a.Pad.Length > 0 && a.Pad.IndexOfAny(new[] { '\t', '=', ' ' }) < 0)
                    .Select(a => a.Pad + "=" + Um(a.Position.X * 1e-3) + " " + Um(a.Position.Y * 1e-3) + " " + Um(a.Position.Z * 1e-3)).ToList();
                if (pads.Count > 0) lines[key] = key + "\t0 0 0 0 0 0\t" + string.Join("\t", pads);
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
