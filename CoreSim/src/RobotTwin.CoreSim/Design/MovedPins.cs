using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [sembol-govde] Pins that stand elsewhere on their symbol than they once did (they lay inside its body). A circuit drawn before is
    /// brought along as it is read: what met the pin where it was meets it where it is. Read again, nothing is left to do; an older
    /// version reads the file as before, its pin being on the same wire.
    /// </summary>
    internal static class MovedPins
    {
        private static readonly Dictionary<string, (string Pin, double X, double Y)[]> Before = new Dictionary<string, (string, double, double)[]>(StringComparer.OrdinalIgnoreCase)
        {
            [CellParts.CompressorId] = new[] { (CellParts.SupplyLine, -2.0, -5.0), (CellParts.SupplyNeutral, 2.0, -5.0) },
            [CellParts.HydraulicUnitId] = new[] { (CellParts.SupplyLine, -2.0, -5.0), (CellParts.SupplyNeutral, 2.0, -5.0) },
            [CellParts.PlcId] = new[] { ("GND", 0.0, 8.0) },
            [CellParts.ModbusIoId] = new[] { ("GND", 0.0, 8.0), ("RX", -2.0, 8.0), ("TX", 2.0, 8.0) },
        };

        public static void Follow(Schematic doc)
        {
            foreach (var part in doc.Parts.ToList())
            {
                if (part.PartId == null || !Before.TryGetValue(part.PartId, out var moved) || PartLibrary.Default.Find(part.PartId) is not { } def) continue;
                foreach (var (name, x, y) in moved)
                    if (def.Pins.FirstOrDefault(p => p.Name == name) is { } pin)
                        Follow(doc, part, part.Transform(x, y), part.Transform(pin.X, pin.Y));
            }
        }

        private static void Follow(Schematic doc, SchematicPart part, GridPoint was, GridPoint now)
        {
            bool Here(string? sheet) => string.Equals(sheet ?? string.Empty, part.Sheet ?? string.Empty, StringComparison.Ordinal);
            var wires = doc.Wires.Where(w => !w.Bus && Here(w.Sheet) && w.Points.Count >= 2).ToList();
            foreach (var flag in doc.NoConnects.Where(f => Here(f.Sheet) && f.Position.Equals(was))) flag.Position = now;
            var labels = doc.Labels.Where(l => Here(l.Sheet) && l.Position.Equals(was)).ToList();
            var ends = wires.Where(w => w.Points[0].Equals(was) || w.Points[w.Points.Count - 1].Equals(was)).ToList();
            var touching = doc.Parts.Where(p => !ReferenceEquals(p, part) && Here(p.Sheet) && PartLibrary.Default.Find(p.PartId) is { } d && d.Pins.Any(q => p.Transform(q.X, q.Y).Equals(was))).ToList();
            if (wires.FirstOrDefault(w => w.Points.Zip(w.Points.Skip(1), (a, b) => Meets(was, a, b) && Meets(now, a, b)).Any(x => x)) is { } both)
            {
                // it met both places all along; alone and ending at the old one, it came from beyond and stops at the new one
                if (ends.Count != 1 || !ReferenceEquals(ends[0], both) || labels.Count > 0 || touching.Count > 0) return;
                int last = both.Points.Count - 1, end = both.Points[last].Equals(was) ? last : 0;
                if (!both.Points[last - end].Equals(now)) both.Points[end] = now;
                return;
            }

            if (ends.Count == 0)
            {
                // a label or a supply sign that stood on the pin itself goes with it
                foreach (var l in labels) l.Position = now;
                foreach (var p in touching)
                    if (PartLibrary.Default.Find(p.PartId)!.Pins.Count == 1) p.Position = new GridPoint(p.Position.X + now.X - was.X, p.Position.Y + now.Y - was.Y);
                    else doc.Wires.Add(new SchematicWire { Sheet = part.Sheet, Points = { was, now } });
                return;
            }

            // a wire that comes to the old place reaches on to the new one
            var first = ends[0];
            if (first.Points[first.Points.Count - 1].Equals(was)) first.Points.Add(now);
            else first.Points.Insert(0, now);
        }

        private static bool Meets(GridPoint p, GridPoint a, GridPoint b)
        {
            if (p.Equals(a) || p.Equals(b)) return true;
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < GridPoint.Tolerance || Math.Abs(dx * (p.Y - a.Y) - dy * (p.X - a.X)) / len > GridPoint.Tolerance) return false;
            double along = (p.X - a.X) * dx + (p.Y - a.Y) * dy;
            return along > 0 && along < len * len;
        }
    }
}
