using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [baglanti-noktalari] The electrical points of one sheet (wire corners, labels, sheet pins, part pins), gathered once:
    /// whether a pin's end touches anything but its own part is then looked up instead of read from the whole drawing.
    /// </summary>
    public sealed class ConnectionPoints
    {
        private const double Cell = 0.05;   // well over the tolerance, well under the grid

        private readonly Dictionary<(long, long), List<(GridPoint P, SchematicPart? Of)>> _at = new Dictionary<(long, long), List<(GridPoint, SchematicPart?)>>();

        public ConnectionPoints(Schematic doc, PartLibrary library, string? sheet)
        {
            foreach (var w in doc.Wires)
                if (Schematic.SameSheet(w.Sheet, sheet))
                    foreach (var p in w.Points) Add(p, null);
            foreach (var l in doc.Labels)
                if (Schematic.SameSheet(l.Sheet, sheet)) Add(l.Position, null);
            foreach (var h in doc.SheetsOn(sheet))
                foreach (var pin in h.Pins) Add(pin.Position, null);
            foreach (var part in doc.Parts)
            {
                if (!Schematic.SameSheet(part.Sheet, sheet)) continue;
                var def = library.Find(part.PartId);
                if (def == null) continue;
                foreach (var pin in def.Pins) Add(part.Transform(pin.X, pin.Y), part);
            }
        }

        private static long At(double v) => (long)Math.Floor(v / Cell);

        private void Add(GridPoint p, SchematicPart? of)
        {
            var key = (At(p.X), At(p.Y));
            if (!_at.TryGetValue(key, out var list)) _at[key] = list = new List<(GridPoint, SchematicPart?)>(2);
            list.Add((p, of));
        }

        /// <summary>Whether something other than <paramref name="owner"/>'s own pins is at this point.</summary>
        public bool Touches(GridPoint p, SchematicPart? owner)
        {
            long x0 = At(p.X - GridPoint.Tolerance), x1 = At(p.X + GridPoint.Tolerance), y0 = At(p.Y - GridPoint.Tolerance), y1 = At(p.Y + GridPoint.Tolerance);
            for (long x = x0; x <= x1; x++)
                for (long y = y0; y <= y1; y++)
                    if (_at.TryGetValue((x, y), out var list))
                        foreach (var (q, of) in list)
                            if ((of == null || !ReferenceEquals(of, owner)) && q.Equals(p)) return true;
            return false;
        }
    }
}
