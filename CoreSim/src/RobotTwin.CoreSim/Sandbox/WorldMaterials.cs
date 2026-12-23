using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[malzeme-api] The world's own materials under another name, or gone: everything that names one follows.</summary>
    public static class WorldMaterials
    {
        /// <summary>The world's own material of that name, null when it has none.</summary>
        public static ProjectMaterial? OwnMaterial(this WorldDocument world, string? name) =>
            string.IsNullOrWhiteSpace(name) ? null : world.Materials?.FirstOrDefault(m => string.Equals(m.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>The bodies, their flexible regions and second layers and the contact pairs that name a material name another one.</summary>
        public static void MaterialRenamed(this WorldDocument world, string was, string now)
        {
            bool Is(string? name) => name != null && string.Equals(name.Trim(), was, StringComparison.OrdinalIgnoreCase);
            foreach (var o in world.Objects)
            {
                if (Is(o.Material)) o.Material = now;
                if (o.Parameters.TryGetValue(WorldPhysics.FlexLayerKey, out var layer) && Is(layer)) o.Parameters[WorldPhysics.FlexLayerKey] = now;
                if (o.Regions == null) continue;
                foreach (var r in o.Regions)
                    if (Is(r.Material)) r.Material = now;
            }

            if (world.FrictionPairs == null) return;
            foreach (var p in world.FrictionPairs)
            {
                if (Is(p.A)) p.A = now;
                if (Is(p.B)) p.B = now;
            }
        }
    }
}
