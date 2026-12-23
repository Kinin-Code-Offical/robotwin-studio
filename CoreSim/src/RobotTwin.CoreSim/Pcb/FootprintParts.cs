using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Pcb
{
    public sealed partial class Footprint
    {
        /// <summary>[b50-kucuk-duzenleyiciler] The upper left corner of its pads', lines' and texts' centres and ends.</summary>
        public (double X, double Y) Corner()
        {
            var xs = Pads.Select(p => p.X).Concat(Texts.Select(t => t.X)).Concat(SilkCircles.Select(c => c.X)).Concat(Silkscreen.Concat(FabLines).Select(s => Math.Min(s.X1, s.X2))).ToList();
            var ys = Pads.Select(p => p.Y).Concat(Texts.Select(t => t.Y)).Concat(SilkCircles.Select(c => c.Y)).Concat(Silkscreen.Concat(FabLines).Select(s => Math.Min(s.Y1, s.Y2))).ToList();
            return xs.Count == 0 ? (0, 0) : (xs.Min(), ys.Min());
        }

        /// <summary>
        /// Puts a copied part in, its <see cref="Corner"/> at (<paramref name="x"/>, <paramref name="y"/>): numbered pads whose
        /// number is taken get the next free ones, in the order they had. The items follow the ones already there in each list.
        /// </summary>
        public void Insert(Footprint part, double x, double y)
        {
            var from = part.Clone(part.Id);
            var (cx, cy) = from.Corner();
            double dx = x - cx, dy = y - cy;
            double R(double v) => Math.Round(v, 6);
            var taken = new HashSet<string>(Pads.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            int next = 0;   // none of their numbers taken: they keep them
            if (from.Pads.Any(p => p.Name.Length > 0 && taken.Contains(p.Name)))
                next = Pads.Select(p => int.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
            foreach (var p in from.Pads)
            {
                p.X = R(p.X + dx);
                p.Y = R(p.Y + dy);
                if (next > 0 && p.Name.Length > 0) p.Name = (next++).ToString(CultureInfo.InvariantCulture);
                Pads.Add(p);
            }

            Segment2 Moved(Segment2 s) => new Segment2(R(s.X1 + dx), R(s.Y1 + dy), R(s.X2 + dx), R(s.Y2 + dy));
            Silkscreen.AddRange(from.Silkscreen.Select(Moved));
            FabLines.AddRange(from.FabLines.Select(Moved));
            SilkCircles.AddRange(from.SilkCircles.Select(c => (R(c.X + dx), R(c.Y + dy), c.R)));
            foreach (var t in from.Texts)
            {
                t.X = R(t.X + dx);
                t.Y = R(t.Y + dy);
                Texts.Add(t);
            }
        }
    }
}
