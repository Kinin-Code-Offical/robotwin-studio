using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [telli-sema] Edits of a drawn circuit that keep to what joins what: a part moved or turned takes its wires, labels and flags
    /// along, one taken out or a pin set free leaves the rest of its net together. Each edit is judged by the netlist before and after
    /// it; one that cannot be done without joining or parting something else is undone and says so.
    /// </summary>
    internal static class WiredEditing
    {
        /// <summary>The names the API gives a net when none is asked for: N1, N2 … They say no more than that its pins are joined.</summary>
        public static readonly Regex AutoNet = new Regex(@"^N\d+$", RegexOptions.CultureInvariant);

        /// <summary>A net's name as a label writes it: without the path of the sheet it is on.</summary>
        public static string Written(string net) => net.StartsWith("/", StringComparison.Ordinal) ? net.Substring(net.LastIndexOf('/') + 1) : net;

        /// <summary>The nets as the pins on them ("BT1.+ R1.A"), each with the name it was given; only the pins kept, only the nets that have one.</summary>
        public static List<string> Nets(Schematic doc, PartLibrary library, Func<string, bool>? keep = null, bool names = true) =>
            doc.BuildNetlist(library).Nets
                .Select(n => (Net: n, Pins: n.Connections.Select(c => c.ToString()).Where(p => keep == null || keep(p)).OrderBy(p => p, StringComparer.Ordinal).ToList()))
                .Where(x => x.Pins.Count > 0)
                .Select(x => string.Join(" ", x.Pins) + (names && !x.Net.IsAutoNamed && !AutoNet.IsMatch(Written(x.Net.Name)) ? " = " + x.Net.Name : string.Empty))
                .OrderBy(x => x, StringComparer.Ordinal).ToList();

        /// <summary>[sayfa-api] What is joined to what: the pins and the sheet pins of each net, in order.</summary>
        public static List<string> Members(Schematic doc, PartLibrary library)
        {
            var netlist = doc.BuildNetlist(library);
            var on = netlist.Nets.ToDictionary(n => n, n => n.Connections.Select(c => c.ToString()).ToList());
            var alone = new List<string>();
            foreach (var h in doc.Sheets)
                foreach (var pin in h.Pins)
                    if (netlist.SheetPinNets[pin] is { } net) on[net].Add(h.Uid + "/" + pin.Name);
                    else alone.Add(h.Uid + "/" + pin.Name);
            return on.Values.Where(m => m.Count > 0).Select(m => string.Join(" ", m.OrderBy(x => x, StringComparer.Ordinal))).Concat(alone).OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        /// <summary>The wires, labels, flags and one part as they were, to go back to when an edit does not hold.</summary>
        private sealed class Before
        {
            private readonly Schematic _doc;
            private readonly SchematicPart? _part;
            private readonly (GridPoint Position, int Rotation) _at;
            private readonly List<(SchematicWire Wire, List<GridPoint> Points)> _wires;
            private readonly List<(NetLabel Label, string Name, GridPoint At)> _labels;
            private readonly List<(NoConnectFlag Flag, GridPoint At)> _flags;

            public Before(Schematic doc, SchematicPart? part)
            {
                _doc = doc;
                _part = part;
                if (part != null) _at = (part.Position, part.Rotation);
                _wires = doc.Wires.Select(w => (w, w.Points.ToList())).ToList();
                _labels = doc.Labels.Select(l => (l, l.Name, l.Position)).ToList();
                _flags = doc.NoConnects.Select(f => (f, f.Position)).ToList();
            }

            public void Restore()
            {
                if (_part != null) (_part.Position, _part.Rotation) = _at;
                _doc.Wires.Clear();
                foreach (var (w, points) in _wires)
                {
                    w.Points = points.ToList();
                    _doc.Wires.Add(w);
                }

                _doc.Labels.Clear();
                foreach (var (l, name, at) in _labels)
                {
                    (l.Name, l.Position) = (name, at);
                    _doc.Labels.Add(l);
                }

                _doc.NoConnects.Clear();
                foreach (var (f, at) in _flags)
                {
                    f.Position = at;
                    _doc.NoConnects.Add(f);
                }
            }
        }

        /// <summary>The drawing as it is now, to go back to: call what comes back.</summary>
        public static Action Mark(Schematic doc) => new Before(doc, null).Restore;

        private static GridPoint Tip(SchematicPart part, PinDefinition pin) => part.Transform(pin.X, pin.Y);

        private static IEnumerable<NetLabel> LabelsAt(Schematic doc, string? sheet, GridPoint at) =>
            doc.Labels.Where(l => Schematic.SameSheet(l.Sheet, sheet) && l.Position.Equals(at));

        /// <summary>Whether another part's pin, or a sheet symbol's, stands on the point.</summary>
        private static bool OthersPin(Schematic doc, PartLibrary library, SchematicPart part, GridPoint at) => PinAt(doc, library, part.Sheet, at, part, null);

        /// <summary>Whether a pin of a part or of a sheet symbol, other than the ones given, stands on a point.</summary>
        public static bool PinAt(Schematic doc, PartLibrary library, string? sheet, GridPoint at, SchematicPart? part, SheetPin? port) =>
            doc.PinPositions(library).Any(x => x.Part != part && Schematic.SameSheet(x.Part.Sheet, sheet) && x.Position.Equals(at))
            || doc.SheetsOn(sheet).Any(h => h.Pins.Any(p => p != port && p.Position.Equals(at)));

        /// <summary>A net name of the API's own kind that nothing uses: N1, N2 …</summary>
        public static string FreeName(Schematic doc)
        {
            var used = new HashSet<string>(doc.Labels.Select(l => l.Name.Trim()), StringComparer.OrdinalIgnoreCase);
            for (int k = 1; ; k++)
            {
                string name = "N" + k.ToString(CultureInfo.InvariantCulture);
                if (!used.Contains(name)) return name;
            }
        }

        // ------------------------------------------------------------------ a part moved or turned

        /// <summary>
        /// Puts a part somewhere else, turned as asked, on the nets it is on: its wires are drawn along as the sheet's own drag draws
        /// them; where they cannot follow, the pin and what it leaves behind carry the net's name instead. False, and nothing changed,
        /// when neither holds (something else stands there).
        /// </summary>
        public static bool Place(Schematic doc, PartLibrary library, SchematicPart part, GridPoint to, int rotation)
        {
            if (part.Position.Equals(to) && part.Rotation == rotation) return true;
            var was = Nets(doc, library);
            var before = new Before(doc, part);
            foreach (var way in new Action[] { () => Drag(doc, library, part, to, rotation), () => ByName(doc, library, part, to, rotation) })
            {
                way();
                if (Nets(doc, library).SequenceEqual(was, StringComparer.Ordinal)) return true;
                before.Restore();
            }

            return false;
        }

        private static void Drag(Schematic doc, PartLibrary library, SchematicPart part, GridPoint to, int rotation)
        {
            if (!part.Position.Equals(to)) new SchematicDrag(doc, library, new object[] { part }, rubberBand: true).Apply(to - part.Position);
            if (part.Rotation == rotation) return;
            var pins = library.Find(part.PartId)?.Pins ?? new List<PinDefinition>();
            var labels = pins.Select(pin => LabelsAt(doc, part.Sheet, Tip(part, pin)).ToList()).ToList();
            var flags = pins.Select(pin => FlagsAt(doc, part.Sheet, Tip(part, pin)).ToList()).ToList();
            SchematicDrag.KeepWiresOnPins(doc, library, new object[] { part }, () =>
            {
                part.Rotation = rotation;
                for (int i = 0; i < pins.Count; i++)
                {
                    foreach (var l in labels[i]) l.Position = Tip(part, pins[i]);
                    foreach (var f in flags[i]) f.Position = Tip(part, pins[i]);
                }
            });
        }

        private static IEnumerable<NoConnectFlag> FlagsAt(Schematic doc, string? sheet, GridPoint at) =>
            doc.NoConnects.Where(f => Schematic.SameSheet(f.Sheet, sheet) && f.Position.Equals(at));

        /// <summary>The part goes by itself: a pin that stood on a wire or on another pin stays with it by name.</summary>
        private static void ByName(Schematic doc, PartLibrary library, SchematicPart part, GridPoint to, int rotation)
        {
            var pins = library.Find(part.PartId)?.Pins ?? new List<PinDefinition>();
            var netlist = doc.BuildNetlist(library);
            var left = pins.Select(pin =>
            {
                var at = Tip(part, pin);
                bool held = SchematicEditing.WiresThrough(doc, at, part.Sheet).Count > 0 || OthersPin(doc, library, part, at);
                return (Pin: pin, At: at, Held: held, Labels: LabelsAt(doc, part.Sheet, at).ToList(), Flags: FlagsAt(doc, part.Sheet, at).ToList());
            }).ToList();
            (part.Position, part.Rotation) = (to, rotation);
            foreach (var (pin, at, held, labels, flags) in left)
            {
                var now = Tip(part, pin);
                foreach (var f in flags) f.Position = now;
                if (!held)
                {
                    foreach (var l in labels) l.Position = now;
                    continue;
                }

                if (now.Equals(at)) continue;
                var net = netlist.NetOf(part.RefDes, pin.Name);
                bool named = net is { IsAutoNamed: false, IsPortNamed: false } && net.Name.IndexOf('/') < 0;
                string name = named ? net!.Name : FreeName(doc);
                if (!named) doc.Labels.Add(new NetLabel { Name = name, Position = at, Sheet = part.Sheet });
                doc.Labels.Add(new NetLabel { Name = name, Position = now, Sheet = part.Sheet, Global = named && part.Sheet != null });
            }
        }

        /// <summary>[sayfa-api] Puts a sheet symbol somewhere else on its sheet, its wires drawn along; false, and nothing changed, where one would join or leave something.</summary>
        public static bool Place(Schematic doc, PartLibrary library, SchematicSheet symbol, GridPoint to)
        {
            var was = Members(doc, library);
            var names = Nets(doc, library);
            var before = new Before(doc, null);
            var from = symbol.Position;
            new SchematicDrag(doc, library, new object[] { symbol }, rubberBand: true).Apply(to - from);
            if (Members(doc, library).SequenceEqual(was, StringComparer.Ordinal) && Nets(doc, library).SequenceEqual(names, StringComparer.Ordinal)) return true;
            before.Restore();
            foreach (var p in symbol.Pins) p.Position += from - to;
            symbol.Position = from;
            return false;
        }

        // ------------------------------------------------------------------ a part taken out

        /// <summary>Takes a part out with the labels and flags that stood on its pins alone; a label a wire or another pin also holds stays, and a net keeps the class it was given there.</summary>
        public static void Remove(Schematic doc, PartLibrary library, SchematicPart part)
        {
            foreach (var pin in library.Find(part.PartId)?.Pins ?? new List<PinDefinition>())
            {
                var at = Tip(part, pin);
                if (OthersPin(doc, library, part, at)) continue;
                foreach (var f in FlagsAt(doc, part.Sheet, at).ToList()) doc.NoConnects.Remove(f);
                var over = SchematicEditing.WiresThrough(doc, at, part.Sheet);
                if (over.Count == 0) LeavePoint(doc, library, part.Sheet, at, () => doc.BuildNetlist(library).NetOf(part.RefDes, pin.Name), c => c.RefDes != part.RefDes);
                else if (!over.Any(w => w.Points.Contains(at))) SchematicEditing.PlaceJunction(doc, at, part.Sheet);   // wires that crossed on the pin stay one
            }

            doc.Parts.Remove(part);
        }

        /// <summary>
        /// The labels at a point its net leaves are taken away. What only they say goes to another of its pins, one that
        /// <paramref name="stays"/>: the class it was given there, [sayfa-api] the sheet pin it leads to, two names that meet there.
        /// </summary>
        private static int LeavePoint(Schematic doc, PartLibrary library, string? sheet, GridPoint at, Func<Net?> net, Func<NetConnection, bool> stays)
        {
            var here = LabelsAt(doc, sheet, at).ToList();
            static string Said(NetLabel l) => (l.Hierarchical ? "/" : ":") + l.Name.Trim().ToUpperInvariant();
            var names = here.Where(l => !l.IsDirective).ToList();
            bool only = names.Any(l => l.Hierarchical) || names.Select(Said).Distinct().Count() > 1;
            if (only || names.Count < here.Count)
            {
                var others = (net()?.Connections ?? new List<NetConnection>()).Where(stays)
                    .Select(c => doc.FindPart(c.RefDes) is { } p && library.Find(p.PartId)?.FindPin(c.Pin) is { } q ? (p.Sheet, At: Tip(p, q)) : ((string? Sheet, GridPoint At)?)null).Where(x => x != null).ToList();
                foreach (var l in here.Where(l => l.IsDirective))
                    if (others.FirstOrDefault() is { } to) (l.Sheet, l.Position) = (to.Sheet, to.At);
                    else doc.Labels.Remove(l);
                if (only && (others.FirstOrDefault(x => Schematic.SameSheet(x!.Value.Sheet, sheet)) ?? (names.Any(l => l.Hierarchical) ? null : others.FirstOrDefault())) is { } next)
                {
                    foreach (var l in names)
                    {
                        if (LabelsAt(doc, next.Sheet, next.At).Any(x => !x.IsDirective && Said(x) == Said(l))) doc.Labels.Remove(l);
                        else (l.Sheet, l.Position, l.Global) = (next.Sheet, next.At, l.Global || !Schematic.SameSheet(next.Sheet, sheet));
                    }

                    return names.Count;
                }
            }

            foreach (var l in names) doc.Labels.Remove(l);
            return names.Count;
        }

        // ------------------------------------------------------------------ a pin set free

        /// <summary>
        /// Sets a pin free of its net: the labels on it go, a wire that ends on it is drawn back a little, one that runs over it is parted
        /// there, and what met at the pin stays one net. Returns how many labels and wires let go, or null, and nothing changed, when it
        /// cannot be: another part's pin stands on it. Pins its own part joins (a board's grounds) count as one.
        /// </summary>
        public static int? Detach(Schematic doc, PartLibrary library, SchematicPart part, PinDefinition pin)
        {
            var at = Tip(part, pin);
            if (OthersPin(doc, library, part, at)) return null;
            var def = library.Find(part.PartId);
            var tied = new HashSet<string>((def?.InternalConnections.Where(g => g.Contains(pin.Name)).SelectMany(g => g) ?? Enumerable.Empty<string>()).Append(pin.Name).Select(p => part.RefDes + "." + p));
            bool symbol = def?.Symbol is SymbolKind.Ground or SymbolKind.PowerRail;   // its own name goes with it
            var was = Nets(doc, library, p => !tied.Contains(p));
            foreach (double step in new[] { 1.0, 0.5 })
            {
                var before = new Before(doc, null);
                int freed = LetGo(doc, library, part.Sheet, at, doc.BuildNetlist(library).NetOf(part.RefDes, pin.Name), c => !tied.Contains(c.ToString()), step);
                bool alone = tied.Count > 1 || doc.BuildNetlist(library).NetOf(part.RefDes, pin.Name) is { IsAutoNamed: true } own && own.Connections.Count == 1;
                if (symbol || alone && Nets(doc, library, p => !tied.Contains(p)).SequenceEqual(was, StringComparer.Ordinal)) return freed;
                before.Restore();
            }

            return null;
        }

        /// <summary>
        /// [sayfa-api] Sets a sheet symbol's pin free of what it is joined to on the sheet it is drawn on, as <see cref="Detach(Schematic, PartLibrary, SchematicPart, PinDefinition)"/>
        /// does a part's; what it leads to inside stays on it.
        /// </summary>
        public static int? Detach(Schematic doc, PartLibrary library, SchematicSheet symbol, SheetPin port)
        {
            var at = port.Position;
            if (PinAt(doc, library, symbol.Sheet, at, null, port)) return null;
            string name = port.Name;
            port.Name = string.Empty;   // what is outside is judged by itself
            try
            {
                var was = Nets(doc, library);
                foreach (double step in new[] { 1.0, 0.5 })
                {
                    var before = new Before(doc, null);
                    int freed = LetGo(doc, library, symbol.Sheet, at, doc.BuildNetlist(library).SheetPinNets[port], _ => true, step);
                    if (!LabelsAt(doc, symbol.Sheet, at).Any() && SchematicEditing.WiresThrough(doc, at, symbol.Sheet).Count == 0 && Nets(doc, library).SequenceEqual(was, StringComparer.Ordinal)) return freed;
                    before.Restore();
                }

                return null;
            }
            finally
            {
                port.Name = name;
            }
        }

        private static int LetGo(Schematic doc, PartLibrary library, string? sheet, GridPoint at, Net? net, Func<NetConnection, bool> stays, double step)
        {
            // every wire that runs over the pin is parted there: what is left of each ends on it
            for (var w = Over(doc, sheet, at); w != null; w = Over(doc, sheet, at)) SchematicEditing.BreakWire(doc, w, at);
            var ends = doc.Wires.Where(w => !w.Bus && Schematic.SameSheet(w.Sheet, sheet) && w.Points.Count >= 2 && (w.Points[0].Equals(at) || w.Points[^1].Equals(at))).ToList();
            if (ends.Count == 0) return LeavePoint(doc, library, sheet, at, () => net, stays);

            var places = new List<GridPoint>();
            foreach (var w in ends) places.Add(DrawBack(doc, library, w, at, step));
            var here = LabelsAt(doc, sheet, at).ToList();
            if (!SchematicEditing.IsConnectionPoint(doc, library, places[0], null, sheet)) LeavePoint(doc, library, sheet, at, () => net, stays);   // the wire led nowhere
            else foreach (var l in here) l.Position = places[0];
            if (places.Distinct().Count() > 1)
            {
                // they met at the pin only: a name holds them together
                string? name = here.FirstOrDefault(l => !l.IsDirective && !l.Hierarchical)?.Name;
                bool global = sheet != null && here.Any(l => l.Global && l.Name == name);
                if (name == null)
                {
                    bool named = net is { IsAutoNamed: false, IsPortNamed: false } && net.Name.IndexOf('/') < 0;
                    (name, global) = named ? (net!.Name, sheet != null) : (FreeName(doc), false);
                    doc.Labels.Add(new NetLabel { Name = name, Position = places[0], Sheet = sheet, Global = global });
                }

                foreach (var p in places.Distinct().Skip(1)) doc.Labels.Add(new NetLabel { Name = name, Position = p, Sheet = sheet, Global = global });
            }

            return here.Count(l => !l.IsDirective) + ends.Count;
        }

        /// <summary>A wire that runs over the point without ending there.</summary>
        private static SchematicWire? Over(Schematic doc, string? sheet, GridPoint at) =>
            SchematicEditing.WiresThrough(doc, at, sheet).FirstOrDefault(w => !w.Bus && w.Points.Count >= 2 && Enumerable.Range(0, w.Points.Count - 1)
                .Any(i => i > 0 && w.Points[i].Equals(at) || SchematicEditing.OnSegmentInterior(at, w.Points[i], w.Points[i + 1])));

        /// <summary>Whether something already joined to the wire is at a point of it: a pin, a label or another wire's end or corner.</summary>
        private static bool Holds(Schematic doc, PartLibrary library, SchematicWire wire, GridPoint at) =>
            SchematicEditing.PinTips(doc, library, null, wire.Sheet).Contains(at) || LabelsAt(doc, wire.Sheet, at).Any()
            || doc.Wires.Any(w => !ReferenceEquals(w, wire) && !w.Bus && Schematic.SameSheet(w.Sheet, wire.Sheet) && w.Points.Contains(at));

        /// <summary>
        /// Draws the end of a wire back from a point, to the first place on its last leg where it joins nothing new, or to its last corner.
        /// A wire that is no longer than that goes. Returns where the wire, or what it led to, is now.
        /// </summary>
        private static GridPoint DrawBack(Schematic doc, PartLibrary library, SchematicWire wire, GridPoint at, double step)
        {
            var points = wire.Points[^1].Equals(at) ? wire.Points.ToList() : Enumerable.Reverse(wire.Points).ToList();
            var from = points[points.Count - 2];
            double dx = from.X - at.X, dy = from.Y - at.Y, length = Math.Sqrt(dx * dx + dy * dy);
            for (double s = step; s < length - GridPoint.Tolerance; s += step)
            {
                var end = new GridPoint(at.X + dx * s / length, at.Y + dy * s / length);
                if (!Holds(doc, library, wire, end) && SchematicEditing.IsConnectionPoint(doc, library, end, wire, wire.Sheet)) continue;   // a wire that only crosses there
                points[points.Count - 1] = end;
                wire.Points = points;
                return end;
            }

            points.RemoveAt(points.Count - 1);
            if (points.Count >= 2) wire.Points = points;
            else doc.Wires.Remove(wire);
            return from;
        }
    }
}
