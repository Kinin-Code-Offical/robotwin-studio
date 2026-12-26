using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    // [baglantilar] The heat paths between parts, read out for the inspector and the API.
    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// [baglantilar] The paths heat takes between an object and the parts it is joined or fastened to: the other part
        /// (and which of its pieces, a motor's can or gearbox), the path's conductance (W/K) and the heat flowing through it
        /// now (W, positive out of this object); the largest flow first. Paths inside the object itself (a motor's winding
        /// to its can) are left out. Empty when the object has no heat model.
        /// </summary>
        public IReadOnlyList<(string OtherId, string OtherPart, double ConductanceWK, double FlowW)> HeatLinksOf(string objectId)
        {
            var list = new List<(string, string, double, double)>();
            var ways = new List<string?>();   // each path's joint; "" for a touching face's
            if (!_thermal.TryGetValue(objectId, out var node)) return list;
            foreach (var mine in _thermalNodes.Where(n => string.Equals(n.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var (link, atA) in mine.Links)
                {
                    if (link.Radiation) continue;   // [d4-11] its radiation: RadiationBetween
                    var other = atA ? link.B : link.A;
                    if (string.Equals(other.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)) continue;
                    double flow = atA ? FlowOf(link) : -FlowOf(link);
                    // [temas-isi] a face's path is one, however many cells it lies on
                    string? way = link.Touch ? "" : link.Joint;
                    int same = way == null ? -1 : list.FindIndex(x => x.Item1 == other.Item.Object.Id && x.Item2 == other.Label);
                    while (same >= 0 && ways[same] != way) same = list.FindIndex(same + 1, x => x.Item1 == other.Item.Object.Id && x.Item2 == other.Label);
                    if (same >= 0) list[same] = (list[same].Item1, list[same].Item2, list[same].Item3 + link.G, list[same].Item4 + flow);
                    else
                    {
                        list.Add((other.Item.Object.Id, other.Label, link.G, flow));
                        ways.Add(way);
                    }
                }
            }

            return list.OrderByDescending(x => Math.Abs(x.Item4)).ToList();
        }

        /// <summary>
        /// [isi-yolu] The heat a path carries (W, from A to B): between the places it joins, the cells at a joint's anchor in a
        /// part with a temperature field, as the step itself moves it. By the parts' means a thick rubber block, its face long
        /// at the steel's temperature, was shown to take 8.6 W it did not.
        /// </summary>
        private static double FlowOf(ThermalLink l) => l.G * (TempOf(l.A, l.CellA) - TempOf(l.B, l.CellB) + l.Through);

        /// <summary>
        /// [isil-temas] Every path heat takes between two objects now, the paths between the same two summed: the hotter object,
        /// the colder one and the heat flowing (W, from the first to the second). Radiation and paths inside one object are left out.
        /// </summary>
        public IReadOnlyList<(string From, string To, double FlowW)> HeatPaths()
        {
            var flows = new Dictionary<(string, string), double>();
            foreach (var link in _thermalLinks)
            {
                if (link.Radiation) continue;
                string a = link.A.Item.Object.Id, b = link.B.Item.Object.Id;
                if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) continue;
                double q = FlowOf(link);
                var key = string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);
                if (!ReferenceEquals(key.Item1, a)) q = -q;
                flows[key] = (flows.TryGetValue(key, out double f) ? f : 0) + q;
            }

            return flows.Select(kv => kv.Value >= 0 ? (kv.Key.Item1, kv.Key.Item2, kv.Value) : (kv.Key.Item2, kv.Key.Item1, -kv.Value))
                .OrderByDescending(x => x.Item3).ToList();
        }
    }
}
