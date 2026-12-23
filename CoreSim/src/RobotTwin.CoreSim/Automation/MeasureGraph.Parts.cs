using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Automation
{
    public sealed partial class MeasureGraph
    {
        /// <summary>[b50-kucuk-duzenleyiciler] The nodes given and the links between them, as a graph of their own (to copy).</summary>
        public MeasureGraph Part(IEnumerable<string> ids)
        {
            var kept = new HashSet<string>(ids, StringComparer.Ordinal);
            var part = Copy();
            part.Nodes.RemoveAll(n => !kept.Contains(n.Id));
            part.Links.RemoveAll(l => !kept.Contains(l.From) || !kept.Contains(l.To));
            return part;
        }

        /// <summary>
        /// Puts a copied part in, its upper left corner at (<paramref name="x"/>, <paramref name="y"/>): every node gets an id
        /// of its own, the links between them follow. The new nodes' ids.
        /// </summary>
        public List<string> Insert(MeasureGraph part, double x, double y)
        {
            var made = new Dictionary<string, string>(StringComparer.Ordinal);
            var nodes = part.Copy().Nodes.Where(n => KindOf(n.Kind) != null).ToList();
            if (nodes.Count == 0) return new List<string>();
            double dx = x - nodes.Min(n => n.X), dy = y - nodes.Min(n => n.Y);
            foreach (var n in nodes)
            {
                string id = NewId(KindOf(n.Kind)!.Key);
                made[n.Id] = id;
                n.Id = id;
                n.X += dx;
                n.Y += dy;
                Nodes.Add(n);
            }

            foreach (var l in part.Links)
                if (made.TryGetValue(l.From, out var from) && made.TryGetValue(l.To, out var to))
                    Links.Add(new MeasureLink { From = from, To = to, Input = l.Input });
            return nodes.Select(n => n.Id).ToList();
        }
    }
}
