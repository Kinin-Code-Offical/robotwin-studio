using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sayfa-api] A draft's sub-sheets: made, moved, renamed and taken off, their pins and what those lead to inside. A sheet's pin
    /// is named as a part's is, by the sheet and its own name ("Motor.IN"), and is joined, set free and moved as one.
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly string[] PortShapes = { "input", "output", "bidirectional", "tri_state", "passive" };   // LabelShape's order

        /// <summary>Where a net is taken up: a part's pin, or a sheet symbol's.</summary>
        private sealed class Joint
        {
            public string Text = string.Empty;
            public SchematicPart? Part;
            public PinDefinition? Pin;
            public SchematicSheet? Symbol;
            public SheetPin? Port;

            public string? Sheet => Part != null ? Part.Sheet : Symbol!.Sheet;
            public GridPoint At => Part != null ? Tip(Part, Pin!) : Port!.Position;

            /// <summary>The net it is on; null for a ground or power symbol's pin and for a sheet pin that leads nowhere.</summary>
            public Net? On(Netlist netlist) => Part != null ? netlist.NetOf(Part.RefDes, Pin!.Name) : netlist.SheetPinNets.TryGetValue(Port!, out var net) ? net : null;
        }

        private static Joint Of(SchematicPart part, PinDefinition pin) => new Joint { Part = part, Pin = pin, Text = part.RefDes + "." + pin.Name };

        private static Joint Of(Schematic doc, SchematicSheet symbol, SheetPin port) => new Joint { Symbol = symbol, Port = port, Text = SheetName(doc, symbol.Uid) + "." + port.Name };

        /// <summary>A pin as it is written: a part's "R1.A", or a sheet's "Motor.IN" where no part has that designator.</summary>
        private Joint JointOf(Schematic doc, string text, string param)
        {
            string said = text.Trim();
            int dot = said.IndexOf('.');
            if (dot <= 0 || doc.FindPart(said.Substring(0, dot).Trim()) == null)
            {
                var symbol = doc.Sheets.SelectMany(s => new[] { SheetName(doc, s.Uid), s.Uid }.Select(n => (Sheet: s, Name: n + ".")))
                    .Where(x => said.Length > x.Name.Length && said.StartsWith(x.Name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Name.Length).FirstOrDefault();
                if (symbol.Sheet is { } sheet)
                {
                    string name = said.Substring(symbol.Name.Length).Trim();
                    var port = PortOf(sheet, name) ?? throw new ApiException(ApiException.NotFound, "Pin '" + name + "' not found on the sheet " + sheet.Name + (sheet.Pins.Count == 0 ? ", which has none (the op sheet_pin makes one)"
                        : "; its pins: " + string.Join(", ", sheet.Pins.Select(p => p.Name))), "unknown_pin", param);
                    return Of(doc, sheet, port);
                }
            }

            var (part, pin) = PinOf(doc, text, param);
            return Of(part, pin);
        }

        private static SheetPin? PortOf(SchematicSheet sheet, string name) => sheet.Pins.FirstOrDefault(p => string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>A sheet by the name the API gives it, or by its identity; null when there is none.</summary>
        private static SchematicSheet? FindSheet(Schematic doc, string name)
        {
            string said = name.Trim();
            return doc.Sheets.FirstOrDefault(s => SheetName(doc, s.Uid) == said) ?? doc.Sheets.FirstOrDefault(s => string.Equals(SheetName(doc, s.Uid), said, StringComparison.OrdinalIgnoreCase)) ?? doc.FindSheet(said);
        }

        private static SchematicSheet KnownSheet(Schematic doc, string name, string param) => FindSheet(doc, name)
            ?? throw (doc.Sheets.Count == 0 ? ApiException.BadParam(param, "the design has one sheet, the root (null); the op sheet makes another") : ApiException.UnknownName("sheet", name, doc.Sheets.Select(s => SheetName(doc, s.Uid)), param, "unknown_sheet"));

        // ------------------------------------------------------------------ places

        /// <summary>What stands on a point of a sheet and would be joined to a pin put there; null when nothing does.</summary>
        private string? StandsAt(Schematic doc, string? sheet, GridPoint at, SchematicPart? part, SheetPin? port, HashSet<GridPoint>? tips = null)
        {
            if (tips == null || tips.Contains(at)) foreach (var (other, pin, tip) in doc.PinPositions(_host.Library))
                if (other != part && tip.Equals(at) && Schematic.SameSheet(other.Sheet, sheet)) return "the pin " + other.RefDes + "." + pin.Name;
            foreach (var h in doc.SheetsOn(sheet))
                foreach (var p in h.Pins)
                    if (p != port && p.Position.Equals(at)) return "the pin " + SheetName(doc, h.Uid) + "." + p.Name;
            return doc.Labels.FirstOrDefault(l => Schematic.SameSheet(l.Sheet, sheet) && l.Position.Equals(at)) is { } label ? "the label " + label.Name
                : SchematicEditing.WiresThrough(doc, at, sheet).Count > 0 ? "a wire" : null;
        }

        /// <summary>To the right of everything on a sheet, a gap between, on the grid: what is put there touches nothing by chance.</summary>
        private GridPoint FreeSpot(Schematic doc, string? sheet, double left, object? self)
        {
            bool Here(object o) => o != self && Schematic.SameSheet(Schematic.SheetOf(o), sheet);
            double right = double.MinValue;
            foreach (var other in doc.Parts.Where(Here)) right = Math.Max(right, SchematicEditing.PartBounds(other, _host.Library.Find(other.PartId)).MaxX);
            foreach (var l in doc.Labels.Where(Here)) right = Math.Max(right, l.Position.X + 4);   // a label's text runs to its right
            foreach (var w in doc.Wires.Where(Here))
                foreach (var pt in w.Points) right = Math.Max(right, pt.X);
            foreach (var h in doc.Sheets.Where(Here)) right = Math.Max(right, h.Bounds().MaxX);
            return right == double.MinValue ? new GridPoint(0, 0) : new GridPoint(Math.Ceiling(right + 6 - left), 0);
        }

        // ------------------------------------------------------------------ what is moved stays joined

        /// <summary>
        /// Pins let go of what they are on, moved by <paramref name="change"/> and put back on it by name. A sheet's pins are moved on the
        /// sheet they are drawn on: what they lead to inside stays. Refused where that would join or part anything else.
        /// </summary>
        private void Moved(Schematic doc, IReadOnlyList<Joint> own, Action change, string param, string what)
        {
            var lib = _host.Library;
            ApiException Refused() => ApiException.BadParam(param, what + " would leave a net it is on, or join another, there; disconnect it first or place it elsewhere");
            var was = WiredEditing.Members(doc, lib);
            var names = own.Select(j => j.Port?.Name).ToList();
            foreach (var j in own) if (j.Port != null) j.Port.Name = string.Empty;   // outside is judged by itself
            try
            {
                var netlist = doc.BuildNetlist(lib);
                var on = own.Select(j => (Joint: j, Name: NameOn(doc, netlist, j), Net: j.On(netlist))).ToList();
                var nets = on.Select(x => (x.Joint, Net: x.Net ?? (x.Name == null ? null : netlist.Nets.FirstOrDefault(n => n.Name == x.Name)))).Where(x => x.Net != null).GroupBy(x => x.Net!).ToList();
                var others = doc.Sheets.SelectMany(h => h.Pins.Where(p => own.All(j => j.Port != p)).Select(p => Of(doc, h, p))).ToList();
                var ports = nets.ToDictionary(g => g.Key, g => others.Where(o => ReferenceEquals(o.On(netlist), g.Key)).ToList());

                // the labels and flags of a pin nothing else is on go with it
                var along = own.SelectMany((j, i) => WiredEditing.PinAt(doc, lib, j.Sheet, j.At, j.Part, j.Port) || SchematicEditing.WiresThrough(doc, j.At, j.Sheet).Count > 0 ? Enumerable.Empty<(Joint, object)>()
                    : doc.NoConnects.Where(f => Schematic.SameSheet(f.Sheet, j.Sheet) && f.Position.Equals(j.At)).Cast<object>()
                        .Concat(on[i].Net is { } net && net.Connections.Count + ports[net].Count > (j.Part != null ? 1 : 0) ? Enumerable.Empty<object>() : doc.Labels.Where(l => Schematic.SameSheet(l.Sheet, j.Sheet) && l.Position.Equals(j.At) && !l.Hierarchical))
                        .Select(o => (j, o))).ToList();
                foreach (var (_, o) in along)
                    if (o is NetLabel l) doc.Labels.Remove(l);
                    else doc.NoConnects.Remove((NoConnectFlag)o);

                foreach (var j in own)
                    if (!WiredEditing.PinAt(doc, lib, j.Sheet, j.At, j.Part, j.Port) && (j.Part != null ? WiredEditing.Detach(doc, lib, j.Part, j.Pin!) : WiredEditing.Detach(doc, lib, j.Symbol!, j.Port!)) == null)
                        throw Refused();
                change();
                foreach (var j in own)
                    if (StandsAt(doc, j.Sheet, j.At, j.Part, j.Port) is { } hit)
                        throw ApiException.BadParam(param, j.Text + " would sit on " + hit + " at (" + J.N(j.At.X) + ", " + J.N(j.At.Y) + "); place it elsewhere");
                foreach (var (j, o) in along)
                    if (o is NetLabel l)
                    {
                        (l.Sheet, l.Position, l.Global) = (j.Sheet, j.At, l.Global || !l.IsDirective && j.Sheet != null && !Schematic.SameSheet(l.Sheet, j.Sheet));
                        doc.Labels.Add(l);
                    }
                    else
                    {
                        var f = (NoConnectFlag)o;
                        (f.Sheet, f.Position) = (j.Sheet, j.At);
                        doc.NoConnects.Add(f);
                    }

                foreach (var g in nets)
                {
                    // what is left of the net, a pin of each piece of it
                    var left = doc.BuildNetlist(lib);
                    var pieces = g.Key.Connections.Select(c => c.ToString()).Where(c => own.All(j => j.Text != c)).Select(c => JointOf(doc, c, param)).Concat(ports[g.Key])
                        .GroupBy(j => (object?)j.On(left) ?? j).Select(x => x.First()).ToList();
                    var all = g.Select(x => x.Joint).Concat(pieces).ToList();
                    if (all.Count > 1) Join(doc, all, null, param);
                }
            }
            catch (ApiException ex) when (ex.Reason == "net_conflict")
            {
                throw Refused();
            }
            finally
            {
                for (int i = 0; i < own.Count; i++) if (own[i].Port != null) own[i].Port!.Name = names[i]!;
            }

            if (!WiredEditing.Members(doc, lib).SequenceEqual(was, StringComparer.Ordinal)) throw Refused();
        }

        /// <summary>A part put on another sheet, on the nets it is on: by name from there.</summary>
        private void MoveToSheet(Schematic doc, SchematicPart part, PartDefinition def, string? sheet, JsonObject op)
        {
            int rotation = RotationOf(op, part.Rotation);
            Moved(doc, def.Pins.Select(pin => Of(part, pin)).ToList(), () =>
            {
                (part.Sheet, part.Rotation, part.Position) = (sheet, rotation, new GridPoint(0, 0));
                part.Position = J.Has(op, "x") || J.Has(op, "y") ? PlaceAt(op, new GridPoint(0, 0)) : FreeSpot(doc, sheet, SchematicEditing.PartBounds(part, def).MinX, part);
            }, "sheet", part.RefDes);
        }

        // ------------------------------------------------------------------ sheets

        private static string NewSheetName(Schematic doc, string name, SchematicSheet? self, string param)
        {
            string n = name.Trim();
            if (n.Length == 0 || n.Length > 60 || n.Any(c => char.IsControl(c) || c == '/' || c == '"')) throw ApiException.BadParam(param, "a sheet's name of 1 … 60 characters without / or quotes");
            if (doc.Sheets.Any(s => s != self && string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase))) throw ApiException.BadParam(param, "'" + n + "' is another sheet's name");
            return n;
        }

        /// <summary>A sheet made, or the one of that name moved, sized, renamed or drawn on another sheet; its pins stay on their nets.</summary>
        private JsonNode SetSheet(Schematic doc, JsonObject op)
        {
            string name = J.ReqStr(op, "name");
            var h = FindSheet(doc, name);
            string? on = SheetOf(doc, op, h?.Sheet);
            double width = Math.Round(J.Num(op, "width", 2, 1000) ?? h?.Width ?? 12), height = Math.Round(J.Num(op, "height", 2, 1000) ?? h?.Height ?? 8);
            bool placed = J.Has(op, "x") || J.Has(op, "y");
            if (h == null)
            {
                if (J.Has(op, "new_name")) throw ApiException.BadParam("new_name", "there is no sheet '" + name.Trim() + "' to rename");
                h = new SchematicSheet { Uid = Schematic.NewPartUid(), Name = NewSheetName(doc, name, null, "name"), Sheet = on, Width = width, Height = height };
                h.Position = placed ? PlaceAt(op, new GridPoint(0, 0)) : FreeSpot(doc, on, 0, h);
                doc.Sheets.Add(h);
                return h.Name;
            }

            if (J.Str(op, "new_name") is { } renamed) h.Name = NewSheetName(doc, renamed, h, "new_name");
            bool other = !Schematic.SameSheet(on, h.Sheet);
            if (other && on != null && doc.SheetSubtree(h.Uid).Contains(on)) throw ApiException.BadParam("sheet", "a sheet is not drawn on itself or on a sheet below it");
            if (!J.Has(op, "width")) width = h.Width;
            if (!J.Has(op, "height")) height = h.Height;
            var to = placed ? PlaceAt(op, h.Position) : other ? FreeSpot(doc, on, 0, h) : h.Position;
            bool sized = width != h.Width || height != h.Height;
            if (!other && !sized && (to.Equals(h.Position) || WiredEditing.Place(doc, _host.Library, h, to))) return h.Name;

            var pins = h.Pins.Select(p => (Pin: p, Edge: h.EdgeOf(p.Position), By: p.Position - h.Position)).ToList();
            foreach (var (pin, edge, by) in pins)
                if (edge < 2 ? by.Y > height : by.X > width) throw ApiException.BadParam(edge < 2 ? "height" : "width", "the pin " + pin.Name + " stands past that edge; move it first");
            Moved(doc, pins.Select(p => Of(doc, h, p.Pin)).ToList(), () =>
            {
                (h.Sheet, h.Position, h.Width, h.Height) = (on, to, width, height);
                foreach (var (pin, edge, by) in pins) pin.Position = to + new GridPoint(edge == 1 ? width : by.X, edge == 3 ? height : by.Y);
            }, other ? "sheet" : placed ? "x" : J.Has(op, "width") ? "width" : "height", h.Name);
            return h.Name;
        }

        /// <summary>A sheet and all there is on it and below it taken off; what its pins were on outside stays together.</summary>
        private JsonNode RemoveSheet(ProjectPackage pkg, JsonObject op)
        {
            var doc = pkg.Schematic;
            var h = KnownSheet(doc, J.ReqStr(op, "name"), "name");
            foreach (var pin in h.Pins) WiredEditing.Detach(doc, _host.Library, h, pin);
            var gone = doc.SheetSubtree(h.Uid);
            var parts = doc.Parts.Where(p => p.Sheet != null && gone.Contains(p.Sheet)).Select(p => p.RefDes).ToList();
            var sheets = doc.Sheets.Where(s => gone.Contains(s.Uid)).Select(s => SheetName(doc, s.Uid)).ToList();
            doc.RemoveSheet(h);
            pkg.Firmware.RemoveAll(f => parts.Contains(f.BoardRefDes, StringComparer.OrdinalIgnoreCase));
            return new JsonObject { ["parts"] = J.Strs(parts), ["sheets"] = J.Strs(sheets) };
        }

        // ------------------------------------------------------------------ their pins

        /// <summary>A pin on a sheet's edge: made, moved, renamed with what it leads to inside, or taken off.</summary>
        private JsonNode SetSheetPin(Schematic doc, JsonObject op)
        {
            var h = KnownSheet(doc, J.ReqStr(op, "sheet"), "sheet");
            string name = PortName(op, "name");
            var port = PortOf(h, name);
            if (J.Bool(op, "remove", false)) return RemovePort(doc, h, port ?? throw ApiException.Missing("pin", name, h.Pins.Select(p => p.Name)));

            var shape = (LabelShape)Named(op, "shape", PortShapes, (int)(port?.Shape ?? LabelShape.Input));
            bool placed = J.Has(op, "x") || J.Has(op, "y");
            if (port == null)
            {
                if (J.Has(op, "new_name")) throw ApiException.BadParam("new_name", h.Name + " has no pin '" + name + "' to rename");
                port = new SheetPin { Name = name, Shape = shape };
                port.Position = placed ? h.EdgePoint(PlaceAt(op, new GridPoint(h.Position.X, h.Position.Y + 1))) : FreeEdge(doc, h, shape);
                if (StandsAt(doc, h.Sheet, port.Position, null, port) is { } hit)
                    throw ApiException.BadParam("x", h.Name + "." + name + " would sit on " + hit + " at (" + J.N(port.Position.X) + ", " + J.N(port.Position.Y) + "); place it elsewhere or leave x and y out");
                h.Pins.Add(port);
            }
            else
            {
                if (J.Has(op, "new_name"))
                {
                    string renamed = PortName(op, "new_name");
                    bool taken = !string.Equals(renamed, port.Name.Trim(), StringComparison.OrdinalIgnoreCase) && (PortOf(h, renamed) != null || Leading(doc, h, renamed).Any());
                    if (taken) throw ApiException.BadParam("new_name", "'" + renamed + "' is another pin of " + h.Name + ", or of its labels");
                    foreach (var l in Leading(doc, h, port.Name).ToList()) l.Name = renamed;
                    port.Name = renamed;
                }

                if (placed && h.EdgePoint(PlaceAt(op, port.Position)) is var to && !to.Equals(port.Position))
                    Moved(doc, new[] { Of(doc, h, port) }, () => port.Position = to, "x", h.Name + "." + port.Name);
            }

            port.Shape = shape;
            foreach (var l in Leading(doc, h, port.Name)) l.Shape = shape;
            if (J.Has(op, "inside")) Lead(doc, h, port, J.StrList(op, "inside"));
            return h.Name + "." + port.Name;
        }

        private static string PortName(JsonObject op, string key)
        {
            string name = NetName(op, key, true)!;
            return name.IndexOf('/') < 0 ? name : throw ApiException.BadParam(key, "a name without /");
        }

        /// <summary>The hierarchical labels inside a sheet that a pin of that name leads to.</summary>
        private static IEnumerable<NetLabel> Leading(Schematic doc, SchematicSheet h, string name) =>
            doc.Labels.Where(l => l.Hierarchical && Schematic.SameSheet(l.Sheet, h.Uid) && string.Equals(l.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>The next free step on a sheet's edge: an input's on its left, the others' on its right, then the other side, and the sheet grows where both are full.</summary>
        private GridPoint FreeEdge(Schematic doc, SchematicSheet h, LabelShape shape)
        {
            double left = h.Position.X, right = left + h.Width;
            foreach (double x in shape == LabelShape.Input ? new[] { left, right } : new[] { right, left })
                for (double y = h.Position.Y + 1; y <= h.Position.Y + h.Height - 1; y++)
                    if (StandsAt(doc, h.Sheet, new GridPoint(x, y), null, null) == null) return new GridPoint(x, y);
            if (h.Pins.Any(p => h.EdgeOf(p.Position) == 3)) throw ApiException.BadParam("x", h.Name + " has no room left for a pin; give it a height, or x and y");
            for (int k = 0; k < 1000; k++)
            {
                h.Height++;
                var at = new GridPoint(shape == LabelShape.Input ? left : right, h.Position.Y + h.Height - 1);
                if (StandsAt(doc, h.Sheet, at, null, null) == null) return at;
            }

            throw ApiException.BadParam("x", h.Name + " has no room left for a pin");
        }

        /// <summary>The pins inside a sheet that its pin leads to: each carries its hierarchical label.</summary>
        private void Lead(Schematic doc, SchematicSheet h, SheetPin port, List<string> inside)
        {
            if (inside.Count == 0 || inside.Count > 200) throw ApiException.BadParam("inside", "1 … 200 pins of the sheet's own parts (\"R1.A\")");
            var joints = inside.Select((x, i) => JointOf(doc, x, "inside[" + i + "]")).ToList();
            foreach (var j in joints)
                if (!Schematic.SameSheet(j.Sheet, h.Uid)) throw ApiException.BadParam("inside", j.Text + " is not on the sheet " + h.Name);
            var netlist = doc.BuildNetlist(_host.Library);
            var on = Joined(doc, netlist, joints.Prepend(Of(doc, h, port)));
            Shorts(on, null, "inside");
            var want = Merged(netlist, on, null);
            foreach (var j in joints)
            {
                var now = doc.BuildNetlist(_host.Library);
                if (j.On(now) is { } net && ReferenceEquals(net, now.SheetPinNets[port])) continue;   // led to already
                doc.Labels.Add(new NetLabel { Name = port.Name, Position = j.At, Sheet = h.Uid, Hierarchical = true, Shape = port.Shape });
            }

            if (!WiredEditing.Nets(doc, _host.Library, names: false).SequenceEqual(want, StringComparer.Ordinal)) throw ApiException.BadParam("inside", "it would join something else too, or not all of them");
            foreach (var j in joints) doc.NoConnects.RemoveAll(f => Schematic.SameSheet(f.Sheet, j.Sheet) && f.Position.Equals(j.At));
        }

        /// <summary>A sheet's pin taken off: what it was on outside stays together, and so does what it led to inside, under its name.</summary>
        private JsonNode RemovePort(Schematic doc, SchematicSheet h, SheetPin port)
        {
            var lib = _host.Library;
            WiredEditing.Detach(doc, lib, h, port);   // (a part's pin that stands on it stays as it is)
            string name = port.Name;
            h.Pins.Remove(port);
            if (PortOf(h, name) != null) return h.Name + "." + name;   // another of the same name leads there still
            var labels = Leading(doc, h, name).ToList();
            bool taken = doc.Labels.Any(l => !l.Hierarchical && !l.Global && !l.IsDirective && Schematic.SameSheet(l.Sheet, h.Uid) && string.Equals(l.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
            string own = taken ? WiredEditing.FreeName(doc) : name;
            foreach (var l in labels) (l.Hierarchical, l.Name) = (false, own);
            return h.Name + "." + name;
        }

        // ------------------------------------------------------------------ as JSON

        private JsonArray SheetsJson(Schematic doc, Netlist netlist) => new JsonArray(doc.Sheets.Select(h =>
        {
            var row = new JsonObject { ["name"] = SheetName(doc, h.Uid), ["path"] = doc.SheetPath(h.Uid) };
            if (h.Sheet != null) row["sheet"] = SheetName(doc, h.Sheet);
            row["x"] = J.N(h.Position.X);
            row["y"] = J.N(h.Position.Y);
            row["width"] = J.N(h.Width);
            row["height"] = J.N(h.Height);
            row["parts"] = J.Strs(doc.Parts.Where(p => p.Sheet == h.Uid).Select(p => p.RefDes));
            row["pins"] = new JsonArray(h.Pins.Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name, ["shape"] = PortShapes[(int)p.Shape], ["x"] = J.N(p.Position.X), ["y"] = J.N(p.Position.Y),
                ["net"] = netlist.SheetPinNets[p] is { } net && (net.Connections.Count > 0 || !net.IsPortNamed) ? net.Name : null
            }).ToArray());
            return (JsonNode)row;
        }).ToArray());
    }
}
