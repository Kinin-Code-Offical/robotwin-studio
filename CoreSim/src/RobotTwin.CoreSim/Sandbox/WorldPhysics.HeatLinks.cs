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
            if (!_thermal.TryGetValue(objectId, out var node)) return list;
            foreach (var mine in _thermalNodes.Where(n => string.Equals(n.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var (link, atA) in mine.Links)
                {
                    if (link.Radiation) continue;   // [d4-11] its radiation: RadiationBetween
                    var other = atA ? link.B : link.A;
                    if (string.Equals(other.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add((other.Item.Object.Id, other.Label, link.G, link.G * (mine.T - other.T)));
                }
            }

            return list.OrderByDescending(x => Math.Abs(x.Item4)).ToList();
        }
    }
}
