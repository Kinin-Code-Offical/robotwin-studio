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
            Add("world.life", "{} → {bearings:[{joint, part, name, c_n, c0_n, revolutions, load_n, mean_load_n, damage, life_revolutions, life_h, static_safety, peak_static_n}], gears:[{coupling, part, name, teeth, module_mm, material, form_factor, root_stress_mpa, peak_root_stress_mpa, revolutions, damage, life_h}]} — the life the world's wearing parts used: rolling bearings' L10 (ISO 281, Palmgren–Miner over the loads they carried), gear teeth's bending fatigue (Lewis's root stress on the material's S-N line, Miner)", _ =>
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
                var gears = new JsonArray();
                foreach (var g in physics?.GearLives ?? Array.Empty<Sandbox.GearToothLife>())
                    gears.Add(new JsonObject
                    {
                        ["coupling"] = g.Coupling,
                        ["part"] = g.Part,
                        ["name"] = g.Name,
                        ["teeth"] = g.Teeth,
                        ["module_mm"] = J.N(g.Module * 1000),
                        ["material"] = g.Material.Name,
                        ["form_factor"] = J.N(g.FormFactor),
                        ["root_stress_mpa"] = J.N(g.RootStress / 1e6),
                        ["peak_root_stress_mpa"] = J.N(g.PeakRootStress / 1e6),
                        ["revolutions"] = J.N(g.Revolutions),
                        ["damage"] = Raw(g.Damage),
                        ["life_h"] = J.N(g.LifeHours)
                    });
                return new JsonObject { ["bearings"] = bearings, ["gears"] = gears };
            });
        }

        /// <summary>A small share (a bearing's damage after a short run is 10⁻⁹ and less) kept whole, not rounded to nine places.</summary>
        private static JsonNode? Raw(double v) => double.IsFinite(v) ? JsonValue.Create(v) : null;
    }
}
