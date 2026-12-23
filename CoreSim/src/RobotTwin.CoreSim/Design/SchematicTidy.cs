using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [ui-sema-hiyerarsi] A schematic drawn with net labels alone made readable: a supply or ground label on a pin becomes
    /// its own symbol (ground below, a rail above) on a short stub going out of the pin, and a signal that only joins two
    /// pins facing each other a few steps apart becomes a short wire. Every change is checked: the netlist (which pins are
    /// joined, and the names of the nets) is built again, and a change that alters it is taken back (the label stays).
    /// </summary>
    public static class SchematicTidy
    {
        private static readonly Dictionary<string, string> Rails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["5V"] = "rail-5v", ["+5V"] = "rail-5v", ["3V3"] = "rail-3v3", ["3.3V"] = "rail-3v3", ["12V"] = "rail-12v", ["+12V"] = "rail-12v",
            ["VBAT"] = "rail-vin", ["VIN"] = "rail-vin", ["VCC"] = "rail-vin", ["VMOT"] = "rail-vin", ["VM"] = "rail-vin",
        };

        /// <summary>What the tidy did: labels turned into symbols, into wires, and the ones kept.</summary>
        public sealed class Result
        {
            public int Symbols { get; set; }
            public int Wires { get; set; }
            public int Kept { get; set; }
        }

        public static Result Apply(Schematic s, PartLibrary lib)
        {
            var result = new Result();
            var before = Signature(s, lib, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pins = PinTips(s, lib);

            // 1. supplies and ground: a symbol on a stub out of the pin
            var supplies = new List<(NetLabel Label, PinTip Pin, bool Ground)>();
            foreach (var label in s.Labels.Where(l => !l.IsDirective && l.Sheet == null))
            {
                bool ground = label.Name.Equals("GND", StringComparison.OrdinalIgnoreCase) || label.Name == "0V";
                if ((ground || Rails.ContainsKey(label.Name)) && pins.TryGetValue(Key(label.Position), out var pin)) supplies.Add((label, pin, ground));
            }

            InHalves(supplies, some =>
            {
                foreach (int stub in some.Count == 1 ? new[] { 2, 4, 6 } : new[] { 2 })
                {
                    var trial = Snapshot(s);
                    var symbols = some.Select(l => Place(s, lib, l.Label, l.Pin, l.Ground, stub)).ToList();
                    if (!symbols.Contains(null))
                    {
                        added.UnionWith(symbols!);
                        if (Same(before, Signature(s, lib, added)))
                        {
                            result.Symbols += some.Count;
                            return true;
                        }

                        added.ExceptWith(symbols!);
                    }

                    Restore(s, trial);
                }

                if (some.Count == 1) result.Kept++;
                return false;
            });

            // 2. a signal between two pins facing each other, a few steps apart: a wire
            var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // by a power symbol or on a sheet
            foreach (var part in s.Parts.Where(p => lib.Find(p.PartId)?.Symbol == SymbolKind.PowerRail))
                named.Add(s.ResolveParameters(lib, part).TryGetValue("net", out var net) && !string.IsNullOrWhiteSpace(net) ? net.Trim() : "VCC");
            named.UnionWith(s.Labels.Where(l => l.Sheet != null).Select(l => l.Name.Trim()));
            var labelNets = new Dictionary<NetLabel, string?>();
            var drawn = s.BuildNetlist(lib);
            for (int i = 0; i < s.Labels.Count; i++) labelNets[s.Labels[i]] = i < drawn.LabelNets.Count ? drawn.LabelNets[i] : null;
            var signals = new List<(List<NetLabel> Labels, SchematicWire Wire, bool NamedElsewhere)>();
            foreach (var group in s.Labels.Where(l => !l.IsDirective && l.Sheet == null).GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList())
            {
                var labels = group.ToList();
                if (labels.Count != 2 || Rails.ContainsKey(group.Key) || group.Key.Equals("GND", StringComparison.OrdinalIgnoreCase)) continue;
                if (!pins.TryGetValue(Key(labels[0].Position), out var a) || !pins.TryGetValue(Key(labels[1].Position), out var b)) continue;
                double dx = b.Tip.X - a.Tip.X, dy = b.Tip.Y - a.Tip.Y;
                bool facing = Math.Abs(dx) + Math.Abs(dy) <= 8 && (a.DX * dx + a.DY * dy) > 0 && (b.DX * -dx + b.DY * -dy) > 0;
                if (!facing) continue;
                var pts = new List<GridPoint> { a.Tip };
                if (dx != 0 && dy != 0) pts.Add(a.DX != 0 ? new GridPoint(b.Tip.X, a.Tip.Y) : new GridPoint(a.Tip.X, b.Tip.Y));
                pts.Add(b.Tip);
                signals.Add((labels, new SchematicWire { Points = pts }, s.Sheets.Count > 0 || named.Contains(group.Key.Trim()) ||
                    !string.Equals(labelNets[labels[0]], group.Key.Trim(), StringComparison.OrdinalIgnoreCase)));
            }

            InHalves(signals, some =>
            {
                // the net keeps its name only if something else names it; a two-pin signal named by its labels alone keeps
                // one, and the wire joins the other pin
                foreach (bool keepOne in new[] { false, true })
                {
                    if (!keepOne && some.Any(x => !x.NamedElsewhere)) continue;
                    var trial = Snapshot(s);
                    var gone = new HashSet<NetLabel>(some.SelectMany(x => keepOne ? x.Labels.Skip(1) : x.Labels));
                    s.Labels.RemoveAll(gone.Contains);
                    s.Wires.AddRange(some.Select(x => x.Wire));
                    if (Same(before, Signature(s, lib, added)))
                    {
                        result.Wires += some.Count;
                        return true;
                    }

                    Restore(s, trial);
                }

                if (some.Count == 1) result.Kept += 2;
                return false;
            }, x => x.NamedElsewhere);

            return result;
        }

        /// <summary>
        /// [ad-hiz] The changes tried together, in their order, and the ones that do not go together in halves: each trial
        /// reads the whole netlist again, so one for each change took the square of the drawing's size and more.
        /// </summary>
        private static void InHalves<T>(List<T> all, Func<List<T>, bool> apply, Func<T, bool>? alone = null)
        {
            if (all.Count == 0) return;
            if ((all.Count == 1 || alone == null || !all.Any(alone)) && apply(all)) return;
            if (all.Count == 1) return;
            int half = all.Count / 2;
            InHalves(all.GetRange(0, half), apply, alone);
            InHalves(all.GetRange(half, all.Count - half), apply, alone);
        }

        private sealed class PinTip
        {
            public GridPoint Tip;
            public double DX, DY;   // the way the pin points out of its part
        }

        private static string Key(GridPoint p) => Math.Round(p.X * 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + Math.Round(p.Y * 2).ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static Dictionary<string, PinTip> PinTips(Schematic s, PartLibrary lib)
        {
            var tips = new Dictionary<string, PinTip>();
            foreach (var part in s.Parts.Where(p => p.Sheet == null))
            {
                var def = lib.Find(part.PartId);
                if (def == null) continue;
                var mid = part.Transform(0, 0);
                foreach (var pin in def.Pins)
                {
                    var tip = part.Transform(pin.X, pin.Y);
                    double ox = tip.X - mid.X, oy = tip.Y - mid.Y;
                    var t = new PinTip { Tip = tip };
                    if (Math.Abs(ox) >= Math.Abs(oy)) t.DX = Math.Sign(ox);
                    else t.DY = Math.Sign(oy);
                    if (t.DX == 0 && t.DY == 0) t.DY = 1;
                    tips[Key(tip)] = t;
                }
            }

            return tips;
        }

        /// <summary>The label taken off and its symbol placed on a stub; the symbol's designator, or null.</summary>
        private static string? Place(Schematic s, PartLibrary lib, NetLabel label, PinTip pin, bool ground, int stub)
        {
            string preset = ground ? "gnd" : Rails[label.Name];
            var p = lib.FindPreset(preset);
            if (p == null) return null;
            var def = lib.Get(p.PartId);
            var symPin = def.FindPin(ground ? "GND" : "PWR") ?? def.Pins.FirstOrDefault();
            if (symPin == null) return null;
            var end = new GridPoint(pin.Tip.X + pin.DX * stub, pin.Tip.Y + pin.DY * stub);
            var at = ground ? new GridPoint(end.X, end.Y + 2) : new GridPoint(end.X, end.Y - 2);
            if (pin.DY != 0 && ((ground && pin.DY > 0) || (!ground && pin.DY < 0))) at = end;   // a pin already pointing that way: the symbol on its stub
            var part = s.AddPart(lib, preset, new GridPoint(at.X - symPin.X, at.Y - symPin.Y));
            if (!ground && preset == "rail-vin") part.Parameters["net"] = label.Name;
            else if (!ground) part.Parameters["net"] = label.Name.TrimStart('+').Replace("3.3V", "3V3");
            s.Labels.Remove(label);
            var pts = new List<GridPoint> { pin.Tip };
            if (!(end.X == pin.Tip.X && end.Y == pin.Tip.Y)) pts.Add(end);
            if (!(at.X == end.X && at.Y == end.Y)) pts.Add(at);
            if (pts.Count > 1) s.Wires.Add(new SchematicWire { Points = pts });
            return part.RefDes;
        }

        private static (List<SchematicPart>, List<SchematicWire>, List<NetLabel>) Snapshot(Schematic s) =>
            (s.Parts.ToList(), s.Wires.ToList(), s.Labels.ToList());

        private static void Restore(Schematic s, (List<SchematicPart> Parts, List<SchematicWire> Wires, List<NetLabel> Labels) t)
        {
            s.Parts.Clear();
            s.Parts.AddRange(t.Parts);
            s.Wires.Clear();
            s.Wires.AddRange(t.Wires);
            s.Labels.Clear();
            s.Labels.AddRange(t.Labels);
        }

        /// <summary>The nets as sets of pins (the symbols this tidy added left out), each named when a label or symbol names it.</summary>
        private static HashSet<string> Signature(Schematic s, PartLibrary lib, ISet<string> leaveOut)
        {
            var net = s.BuildNetlist(lib);
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in net.Nets)
            {
                var pins = n.Connections.Where(c => !leaveOut.Contains(c.RefDes)).Select(c => c.RefDes + "." + c.Pin).OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (pins.Count == 0) continue;
                set.Add((n.IsAutoNamed ? "" : n.Name.ToUpperInvariant()) + "|" + string.Join(",", pins));
            }

            return set;
        }

        private static bool Same(HashSet<string> a, HashSet<string> b) => a.SetEquals(b);
    }
}
