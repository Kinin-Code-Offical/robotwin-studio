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
            Add("world.life", "{} → {parts:[{object, name, material, damage, cycles, peak_mpa, floor_mpa, point, normal, area_mm2, life_h, seconds}] (the rigid parts a load that comes and goes wears, while environment.fracture is on; at a damage of one they part), flex:[{object, name, material, damage, section (0 the clamp), corner, cycles, life_h, seconds}], linear_bearings:[{joint, part, name, c_n, c0_n, travel_m, load_n, mean_load_n, damage, life_km, life_h, static_safety}], bearings:[{joint, part, name, c_n, c0_n, revolutions, load_n, mean_load_n, damage, life_revolutions, life_h, static_safety, peak_static_n}], gears:[{coupling, part, name, teeth, module_mm, material, form_factor, root_stress_mpa, peak_root_stress_mpa, revolutions, damage, life_h}], bushes:[{joint, kind, bore_mm, load_n, sliding_m, worn_mm3, worn_um, temperature_c, oil_cst, hersey, petroff_mu}], bolts:[{joint, screws, torque_nm, assembly_preload_n, preload_n, axial_n, shear_n, holding_shear_n, temperature_c, load_n, slip_n, separating_n, grip_mm}]} — the life the world's wearing parts used: rolling bearings' L10 (ISO 281, Palmgren–Miner over the loads they carried), gear teeth's bending fatigue (Lewis's root stress on the material's S-N line, Miner), plain bushes' wear (V = k·F·s) and oil film (Petroff, Hersey), screwed joints' preload (VDI 2230) as their temperature moves it", _ =>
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
                var linear = new JsonArray();   // [rulman-asinma] ISO 14728-1
                foreach (var b in physics?.LinearBearingLives ?? Array.Empty<Sandbox.LinearBearingLife>())
                    linear.Add(new JsonObject
                    {
                        ["joint"] = b.Joint, ["part"] = b.Part, ["name"] = b.Name, ["c_n"] = b.DynamicRating, ["c0_n"] = b.StaticRating,
                        ["travel_m"] = J.N(b.Travel), ["load_n"] = J.N(b.Load), ["mean_load_n"] = J.N(b.MeanLoad), ["damage"] = Raw(b.Damage),
                        ["life_km"] = J.N(b.LifeTravel / 1000), ["life_h"] = J.N(b.LifeHours), ["static_safety"] = J.N(b.StaticSafety)
                    });
                var flex = new JsonArray();   // [yorulma-omur] Sandbox/WorldPhysics.FlexLife.cs
                foreach (var f in physics?.FlexLives ?? (IReadOnlyCollection<Sandbox.FlexFatigueLife>)Array.Empty<Sandbox.FlexFatigueLife>())
                {
                    var worst = f.Worst;
                    flex.Add(new JsonObject
                    {
                        ["object"] = f.Part, ["name"] = f.Name, ["material"] = f.Material.Name, ["damage"] = Raw(worst.Damage), ["section"] = worst.Section, ["corner"] = worst.Corner,
                        ["cycles"] = J.N(f.Cycles), ["life_h"] = J.N(f.LifeHours), ["seconds"] = J.N(f.Seconds)
                    });
                }

                var parts = new JsonArray();   // [canli-hasar] Sandbox/WorldPhysics.Fatigue.cs
                foreach (var f in physics?.PartLives ?? Array.Empty<Sandbox.PartFatigue>())
                {
                    var body = f.Body;
                    parts.Add(new JsonObject
                    {
                        ["object"] = f.Part, ["name"] = f.Name, ["material"] = f.Material.Name, ["damage"] = Raw(f.Damage), ["cycles"] = J.N(f.Cycles),
                        ["peak_mpa"] = J.N(f.PeakStress / 1e6), ["floor_mpa"] = J.N(f.Floor / 1e6),
                        ["point"] = f.Section is { } s ? J.V(body.Position + body.Orientation.Rotate(s.Centre)) : null,
                        ["normal"] = f.Section is { } n ? J.V(body.Orientation.Rotate(n.Normal)) : null,
                        ["area_mm2"] = f.Section is { } x ? J.N(x.Area * 1e6) : null, ["life_h"] = J.N(f.LifeHours), ["seconds"] = J.N(f.Seconds)
                    });
                }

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
                var bushes = new JsonArray();
                foreach (var b in physics?.BushLives ?? Array.Empty<Sandbox.BushLife>())
                    bushes.Add(new JsonObject
                    {
                        ["joint"] = b.Joint,
                        ["kind"] = b.Kind,
                        ["bore_mm"] = J.N(b.Bore * 1000),
                        ["load_n"] = J.N(b.Load),
                        ["sliding_m"] = J.N(b.SlidingDistance),
                        ["worn_mm3"] = Raw(b.WornVolume * 1e9),
                        ["worn_um"] = Raw(b.WornDepth * 1e6),
                        ["temperature_c"] = J.N(b.TemperatureC),
                        ["oil_cst"] = J.N(b.OilViscosity * 1e6),
                        ["hersey"] = Raw(b.Hersey),
                        ["petroff_mu"] = J.N(b.PetroffFriction)
                    });
                var bolts = new JsonArray();
                foreach (var b in physics?.BoltLives ?? Array.Empty<Sandbox.BoltLife>())
                    bolts.Add(new JsonObject
                    {
                        ["joint"] = b.Joint,
                        ["screws"] = b.Screws,
                        ["torque_nm"] = J.N(b.Torque),
                        ["assembly_preload_n"] = J.N(b.Assembly),
                        ["preload_n"] = J.N(b.Preload),
                        ["axial_n"] = J.N(b.Axial),
                        ["shear_n"] = J.N(b.Shear),
                        ["holding_shear_n"] = J.N(b.HoldingShear),
                        ["temperature_c"] = J.N(b.TemperatureC),
                        ["load_n"] = J.N(b.Load),
                        ["slip_n"] = J.N(b.SlipLoad),
                        ["separating_n"] = J.N(b.SeparatingLoad),
                        ["grip_mm"] = J.N(b.Bolt.Grip * 1000)
                    });
                return new JsonObject { ["bearings"] = bearings, ["linear_bearings"] = linear, ["parts"] = parts, ["flex"] = flex, ["gears"] = gears, ["bushes"] = bushes, ["bolts"] = bolts };
            });
        }

        /// <summary>A small share (a bearing's damage after a short run is 10⁻⁹ and less) kept whole, not rounded to nine places.</summary>
        private static JsonNode? Raw(double v) => double.IsFinite(v) ? JsonValue.Create(v) : null;
    }
}
