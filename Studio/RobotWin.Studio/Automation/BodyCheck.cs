using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Automation
{
    /// <summary>
    /// [govde-uretici] The app draws every part where the core's body of it stands (Models3D/ModelBody): the self-test's comparison
    /// of the two.
    /// </summary>
    public static class BodyCheck
    {
        /// <summary>
        /// [govde-uretici] Parts drawn elsewhere than their body in the core stands: the box, the output's shaft or a plug more than
        /// 2 µm apart, worked out here from the drawn scene and there from the same model.
        /// </summary>
        public static List<string> Apart(PartLibrary library)
        {
            var apart = new List<string>();
            var world = new WorldDocument();
            foreach (var o in library.Parts.Select(d => new WorldObject { Kind = WorldObjectKind.Component, PartId = d.Id })
                         .Concat(library.Presets.Select(p => new WorldObject { Kind = WorldObjectKind.Component, PartId = p.PartId, PresetId = p.Id })))
            {
                if (RobotTwin.CoreSim.Models3D.ModelBody.Of(o, library) is not { } core) continue;
                var drawn = ObjectModels.Build(o, world, library);
                var b = drawn.CollisionBounds.IsEmpty ? drawn.Bounds : drawn.CollisionBounds;
                bool Off(RobotTwin.CoreSim.Mechanics.Vec3 a, double x, double y, double z) => Math.Abs(a.X - x) > 2e-6 || Math.Abs(a.Y - y) > 2e-6 || Math.Abs(a.Z - z) > 2e-6;
                if (Off(core.Min, b.X, b.Y, b.Z) || Off(core.Max, b.X + b.SizeX, b.Y + b.SizeY, b.Z + b.SizeZ)) apart.Add(o.PartId + "|" + o.PresetId + " box");
                bool machine = CellParts.IsCellPart(o.PartId);   // [hucre-model] an arm's flange is its last link's, no output of its body
                if (!machine && (core.Port == null) != (drawn.Port == null) || core.Port is { } port && drawn.Port is { } at && Off(port.Pivot, at.Pivot.X, at.Pivot.Y, at.Pivot.Z)) apart.Add(o.PartId + "|" + o.PresetId + " output");
                if (drawn.Pins.Count != core.Pins.Count || drawn.Pins.Any(p => !core.Pins.TryGetValue(p.Pin, out var plug) || Off(plug, p.Local.X, p.Local.Y, p.Local.Z))) apart.Add(o.PartId + "|" + o.PresetId + " pins");
            }

            return apart;
        }
    }
}
