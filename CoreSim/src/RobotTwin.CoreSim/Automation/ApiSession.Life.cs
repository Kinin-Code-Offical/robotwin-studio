using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    public sealed partial class ApiSession
    {
        /// <summary>[rulman-asinma] world.life: how much of their life the world's wearing parts used so far (Sandbox/WorldPhysics.Life.cs).</summary>
        private void AddLifeMethods()
        {
            Add("world.life", "{} → {bearings:[{joint, part, name, c_n, c0_n, revolutions, load_n, mean_load_n, damage, life_revolutions, life_h, static_safety, peak_static_n}]} — the life the world's wearing parts used: rolling bearings' L10 (ISO 281, Palmgren–Miner over the loads they carried)", _ =>
            {
                var physics = W.Physics;
                var bearings = new JsonArray();
                foreach (var b in physics?.BearingLives ?? Array.Empty<Sandbox.BearingLife>())
                    bearings.Add(new JsonObject
                    {
                        ["joint"] = b.Joint,
                        ["part"] = b.Part,
                        ["name"] = b.Name,
                        ["c_n"] = b.DynamicRating,
                        ["c0_n"] = b.StaticRating,
                        ["revolutions"] = J.N(b.Revolutions),
                        ["load_n"] = J.N(b.Load),
                        ["mean_load_n"] = J.N(b.MeanLoad),
                        ["damage"] = Raw(b.Damage),
                        ["life_revolutions"] = J.N(b.LifeRevolutions),
                        ["life_h"] = J.N(b.LifeHours),
                        ["static_safety"] = J.N(b.StaticSafety),
                        ["peak_static_n"] = J.N(b.PeakStaticLoad)
                    });
                return new JsonObject { ["bearings"] = bearings };
            });
        }

        /// <summary>A small share (a bearing's damage after a short run is 10⁻⁹ and less) kept whole, not rounded to nine places.</summary>
        private static JsonNode? Raw(double v) => double.IsFinite(v) ? JsonValue.Create(v) : null;
    }
}
