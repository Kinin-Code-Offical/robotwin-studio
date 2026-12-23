using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// [via-akim] The vias against the current their net carries. Vias that join the same two pieces of copper share it, so a row
    /// of them next to a connector counts together. A via is asked for no more than the copper it joins can bring: a thin branch
    /// to one part is the track's own finding, not the via's.
    /// </summary>
    internal static class ViaCurrents
    {
        public static IEnumerable<DrcViolation> Check(BoardDocument board, IReadOnlyDictionary<string, double> netCurrents)
        {
            var vias = board.Vias.Where(v => !string.IsNullOrEmpty(v.Net) && netCurrents.TryGetValue(v.Net, out double amps) && Math.Abs(amps) > board.CurrentCapacity(v)).ToList();
            if (vias.Count == 0) yield break;   // each carries the whole current alone

            // the vias of those nets, those large enough too: they share the current with the small ones
            var nets = new HashSet<string>(vias.Select(v => v.Net), StringComparer.OrdinalIgnoreCase);
            vias = board.Vias.Where(v => nets.Contains(v.Net)).ToList();
            var copper = BoardConnectivity.BuildWithoutVias(board);
            var meets = vias.Select(v => copper.Meeting(v).ToList()).ToList();

            var parent = Enumerable.Range(0, vias.Count).ToArray();
            int Find(int x)
            {
                while (parent[x] != x) x = parent[x] = parent[parent[x]];
                return x;
            }

            var joining = new Dictionary<(string Net, int A, int B), int>();
            for (int i = 0; i < vias.Count; i++)
            {
                var pieces = meets[i].Select(m => m.Piece).Distinct().OrderBy(p => p).ToList();
                for (int a = 0; a < pieces.Count; a++)
                    for (int b = a + 1; b < pieces.Count; b++)
                    {
                        var key = (vias[i].Net.ToUpperInvariant(), pieces[a], pieces[b]);
                        if (joining.TryGetValue(key, out int first)) parent[Find(i)] = Find(first);
                        else joining[key] = i;
                    }
            }

            foreach (var group in Enumerable.Range(0, vias.Count).GroupBy(Find).OrderBy(g => g.Min()))
            {
                var pieces = new Dictionary<int, double>();
                var met = new HashSet<object>();
                foreach (int i in group)
                    foreach (var (piece, conductor, layer) in meets[i])
                    {
                        pieces.TryGetValue(piece, out double brings);
                        pieces[piece] = met.Add(conductor) ? brings + Brings(board, vias[i], conductor, layer) : brings;
                    }

                if (pieces.Count < 2) continue;   // nothing to carry it to, or the same copper another way (a lead's own hole)
                double most = pieces.Values.Max(), rest = pieces.Values.OrderByDescending(x => x).Skip(1).Sum();
                double amps = Math.Abs(netCurrents[vias[group.First()].Net]), capacity = group.Sum(i => board.CurrentCapacity(vias[i]));
                if (Math.Min(amps, Math.Min(most, rest)) <= capacity) continue;
                var at = vias[group.Min()];
                double smallest = group.Min(i => vias[i].Drill);
                yield return new DrcViolation(DrcSeverity.Error, "Akım kapasitesi",
                    $"{at.Net}: {amps:0.00} A geçiyor, {group.Count()} via (en küçük delik {smallest:0.##} mm) en fazla {capacity:0.00} A taşır (ΔT {board.Rules.AllowedTempRiseC} °C)", at.X, at.Y);
            }
        }

        /// <summary>The most a conductor brings to a via (A): a track by its width, from both sides when the via sits on its middle; a pad by its narrower side; a pour or a hole's ring without a bound.</summary>
        private static double Brings(BoardDocument board, Via via, object conductor, CopperLayer layer)
        {
            switch (conductor)
            {
                case Track t:
                    double near = (via.Diameter + t.Width) / 2;
                    bool ends = Math.Sqrt((t.X1 - via.X) * (t.X1 - via.X) + (t.Y1 - via.Y) * (t.Y1 - via.Y)) <= near || Math.Sqrt((t.X2 - via.X) * (t.X2 - via.X) + (t.Y2 - via.Y) * (t.Y2 - via.Y)) <= near;
                    return board.CurrentCapacity(t.Width, layer) * (ends ? 1 : 2);
                case PlacedPad p:
                    return board.CurrentCapacity(Math.Min(p.Width, p.Height), layer);
                default:
                    return double.PositiveInfinity;
            }
        }
    }
}
