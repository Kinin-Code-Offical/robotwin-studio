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
            var ways = new Dictionary<NetLabel, Way>();

            // 1. supplies and ground: a symbol on a stub out of the pin
            var supplies = new List<(NetLabel Label, PinTip Pin, bool Ground)>();
            foreach (var label in s.Labels.Where(l => !l.IsDirective && l.Sheet == null))
            {
                bool ground = label.Name.Equals("GND", StringComparison.OrdinalIgnoreCase) || label.Name == "0V";
                if ((ground || Rails.ContainsKey(label.Name)) && pins.TryGetValue(Key(label.Position), out var pin)) supplies.Add((label, pin, ground));
            }

            // [isaret-yeri] each where it covers nothing; one without such a place stays a label, and the others then keep clear of that
            var stays = new HashSet<NetLabel>();
            for (int pass = 0; pass < 4; pass++)
            {
                ways.Clear();
                var room = new Room(s, lib, pins, l => stays.Contains(l) || !supplies.Any(x => x.Label == l));
                int had = stays.Count;
                foreach (var (label, pin, ground) in supplies)
                {
                    if (stays.Contains(label)) continue;
                    if (Ways(pin, ground).FirstOrDefault(room.Free) is { } way) room.Take(ways[label] = way);
                    else stays.Add(label);
                }

                if (stays.Count == had) break;
            }

            result.Kept += stays.Count;
            supplies.RemoveAll(x => !ways.ContainsKey(x.Label));

            InHalves(supplies, some =>
            {
                var trial = Snapshot(s);
                var symbols = some.Select(l => Place(s, lib, l.Label, l.Ground, ways[l.Label])).ToList();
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
            public bool Left;   // its label is drawn leftwards
        }

        /// <summary>A symbol's way out of its pin: the wire's corners, the last at the symbol's own pin.</summary>
        private sealed class Way
        {
            public Way(bool ground, params GridPoint[] points) => (Ground, Points) = (ground, points);

            public bool Ground { get; }
            public GridPoint[] Points { get; }

            /// <summary>What it covers: its symbol, with a rail's name over it, and its wire but for where that leaves the pin.</summary>
            public IEnumerable<Box> Covers()
            {
                var at = Points[Points.Length - 1];
                yield return Ground ? new Box(at.X - 1.3, at.Y + 0.4, at.X + 1.3, at.Y + 1.9) : new Box(at.X - 1.3, at.Y - 3.1, at.X + 1.3, at.Y - 0.4);
                for (int i = 1; i < Points.Length; i++)
                {
                    GridPoint a = Points[i - 1], b = Points[i];
                    double from = i == 1 ? 0.5 / Math.Max(0.5, Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y)) : 0;
                    double ax = a.X + (b.X - a.X) * from, ay = a.Y + (b.Y - a.Y) * from;
                    yield return new Box(Math.Min(ax, b.X) - 0.1, Math.Min(ay, b.Y) - 0.1, Math.Max(ax, b.X) + 0.1, Math.Max(ay, b.Y) + 0.1);
                }
            }
        }

        /// <summary>The ways a symbol may stand on a pin, the nearest first: beside a pin of a side, on one that points its way, and round the corner from one that points the other way.</summary>
        private static IEnumerable<Way> Ways(PinTip pin, bool ground)
        {
            double down = ground ? 1 : -1;
            GridPoint tip = pin.Tip;
            if (pin.DX != 0)
            {
                for (int stub = 2; stub <= 10; stub++)
                    yield return new Way(ground, tip, new GridPoint(tip.X + pin.DX * stub, tip.Y), new GridPoint(tip.X + pin.DX * stub, tip.Y + 2 * down));
            }
            else if (pin.DY == down)
            {
                for (int stub = 2; stub <= 6; stub++) yield return new Way(ground, tip, new GridPoint(tip.X, tip.Y + stub * down));
            }
            else
            {
                for (int side = 3; side <= 8; side++)
                    foreach (int to in new[] { 1, -1 })
                        yield return new Way(ground, tip, new GridPoint(tip.X, tip.Y - down), new GridPoint(tip.X + to * side, tip.Y - down), new GridPoint(tip.X + to * side, tip.Y + down));
            }
        }

        private readonly struct Box
        {
            public Box(double x0, double y0, double x1, double y1) => (X0, Y0, X1, Y1) = (x0, y0, x1, y1);

            public double X0 { get; }
            public double Y0 { get; }
            public double X1 { get; }
            public double Y1 { get; }

            public bool Meets(Box o) => X0 < o.X1 && o.X0 < X1 && Y0 < o.Y1 && o.Y0 < Y1;
        }

        /// <summary>What the drawing covers so far, by squares of it: the parts, the labels that stay (as they are drawn at two thirds of full size), the wires and the symbols placed.</summary>
        private sealed class Room
        {
            private const double Cell = 8;
            private readonly Dictionary<(int, int), List<Box>> _at = new Dictionary<(int, int), List<Box>>();

            public Room(Schematic s, PartLibrary lib, Dictionary<string, PinTip> pins, Func<NetLabel, bool> stays)
            {
                foreach (var part in s.Parts.Where(p => p.Sheet == null))
                {
                    if (!(lib.Find(part.PartId) is { } def)) continue;
                    GridPoint a = part.Transform(-def.HalfWidth, -def.HalfHeight), b = part.Transform(def.HalfWidth, def.HalfHeight);
                    Take(new Box(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
                }

                foreach (var label in s.Labels.Where(l => !l.IsDirective && l.Sheet == null && stays(l)))
                {
                    double wide = 1.8 + 0.65 * label.Name.Length;
                    bool left = pins.TryGetValue(Key(label.Position), out var pin) && pin.Left;
                    Take(new Box(label.Position.X - (left ? wide : 0), label.Position.Y - 0.95, label.Position.X + (left ? 0 : wide), label.Position.Y + 0.95));
                }

                foreach (var wire in s.Wires.Where(w => w.Sheet == null))
                    for (int i = 1; i < wire.Points.Count; i++)
                    {
                        GridPoint a = wire.Points[i - 1], b = wire.Points[i];
                        Take(new Box(Math.Min(a.X, b.X) - 0.1, Math.Min(a.Y, b.Y) - 0.1, Math.Max(a.X, b.X) + 0.1, Math.Max(a.Y, b.Y) + 0.1));
                    }
            }

            public bool Free(Way way) => way.Covers().All(b => Cells(b).All(c => !_at.TryGetValue(c, out var there) || !there.Any(b.Meets)));

            public void Take(Way way)
            {
                foreach (var b in way.Covers()) Take(b);
            }

            private void Take(Box b)
            {
                foreach (var c in Cells(b))
                {
                    if (!_at.TryGetValue(c, out var there)) _at[c] = there = new List<Box>();
                    there.Add(b);
                }
            }

            private static IEnumerable<(int, int)> Cells(Box b)
            {
                for (int x = (int)Math.Floor(b.X0 / Cell); x <= (int)Math.Floor(b.X1 / Cell); x++)
                    for (int y = (int)Math.Floor(b.Y0 / Cell); y <= (int)Math.Floor(b.Y1 / Cell); y++) yield return (x, y);
            }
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
                var ends = def.Pins.Select(p => part.Transform(p.X, p.Y).X).Append(part.Transform(-def.HalfWidth, -def.HalfHeight).X).Append(part.Transform(def.HalfWidth, def.HalfHeight).X).ToList();
                double right = ends.Count > 0 ? ends.Max() : mid.X;
                foreach (var pin in def.Pins)
                {
                    var tip = part.Transform(pin.X, pin.Y);
                    double ox = tip.X - mid.X, oy = tip.Y - mid.Y;
                    var t = new PinTip { Tip = tip, Left = right > tip.X + 0.8 };
                    // [isaret-yeri] out of the side it stands off: on a tall board's corner a pin of its side is farther down than out
                    bool turned = Math.Abs(part.Transform(1, 0).X - mid.X) < 0.5;
                    double offX = Math.Abs(ox) - (turned ? def.HalfHeight : def.HalfWidth), offY = Math.Abs(oy) - (turned ? def.HalfWidth : def.HalfHeight);
                    if (offX != offY ? offX > offY : Math.Abs(ox) >= Math.Abs(oy)) t.DX = Math.Sign(ox);
                    else t.DY = Math.Sign(oy);
                    if (t.DX == 0 && t.DY == 0) t.DY = 1;
                    tips[Key(tip)] = t;
                }
            }

            return tips;
        }

        /// <summary>The label taken off and its symbol placed on a stub; the symbol's designator, or null.</summary>
        private static string? Place(Schematic s, PartLibrary lib, NetLabel label, bool ground, Way way)
        {
            string preset = ground ? "gnd" : Rails[label.Name];
            var p = lib.FindPreset(preset);
            if (p == null) return null;
            var def = lib.Get(p.PartId);
            var symPin = def.FindPin(ground ? "GND" : "PWR") ?? def.Pins.FirstOrDefault();
            if (symPin == null) return null;
            var at = way.Points[way.Points.Length - 1];
            var part = s.AddPart(lib, preset, new GridPoint(at.X - symPin.X, at.Y - symPin.Y));
            if (!ground && preset == "rail-vin") part.Parameters["net"] = label.Name;
            else if (!ground) part.Parameters["net"] = label.Name.TrimStart('+').Replace("3.3V", "3V3");
            s.Labels.Remove(label);
            s.Wires.Add(new SchematicWire { Points = way.Points.ToList() });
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
