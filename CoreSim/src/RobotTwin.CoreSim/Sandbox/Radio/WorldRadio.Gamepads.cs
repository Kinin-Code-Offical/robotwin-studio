using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    public static partial class WorldRadio
    {
        /// <summary>The model a game controller part is when its parameters do not say.</summary>
        public const string GamepadDefaultModel = "DualSense";

        /// <summary>[bp32-hci] The models of the world's game controllers ("DualSense", "DualShock 4", "Xbox …"), as the radio builds them.</summary>
        public static List<string> GamepadModels(WorldDocument world, PartLibrary library)
        {
            var models = new List<string>();
            foreach (var o in world.Objects.Where(o => o.Kind == WorldObjectKind.Component && o.PartId == WirelessParts.GamepadId))
            {
                var def = library.Find(o.PartId!);
                if (def == null) continue;
                var preset = o.PresetId != null ? library.FindPreset(o.PresetId) : null;
                var p = library.ResolveParameters(def, preset, o.Parameters);
                models.Add(p.TryGetValue("model", out var m) && !string.IsNullOrWhiteSpace(m) ? m.Trim() : GamepadDefaultModel);
            }

            return models;
        }
    }
}
