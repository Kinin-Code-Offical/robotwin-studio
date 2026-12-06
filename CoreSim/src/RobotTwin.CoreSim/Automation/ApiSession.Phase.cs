using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    public sealed partial class ApiSession
    {
        /// <summary>[faz-degisim-izleme] world.phase and world.vessel: the phase changes booked so far and a closed vessel's gas (Sandbox/WorldPhysics.Phase.cs).</summary>
        private void AddPhaseMethods()
        {
            Add("world.phase", "{} → {species:[{species, boiled, evaporated, mist_formed, mist_evaporated, condensed_on_parts, dew, frost, dried, sublimated, frozen, melted: {kg, heat_j}, heat_taken_j, heat_given_j, vapour_in_kg, vapour_out_kg}]} — each species' phase changes since the world started, each with the mass that went and the latent heat it took or gave", _ =>
            {
                var list = new JsonArray();
                foreach (var b in (W.Physics?.PhaseBooks.Values ?? Enumerable.Empty<Sandbox.PhaseBook>()).OrderBy(b => b.Species, System.StringComparer.Ordinal))
                {
                    JsonObject Flow(Sandbox.PhaseFlow f) => new JsonObject { ["kg"] = Raw(f.Kg), ["heat_j"] = J.N(f.Heat) };
                    list.Add(new JsonObject
                    {
                        ["species"] = b.Species,
                        ["boiled"] = Flow(b.Boiled),
                        ["evaporated"] = Flow(b.Evaporated),
                        ["mist_formed"] = Flow(b.MistFormed),
                        ["mist_evaporated"] = Flow(b.MistEvaporated),
                        ["condensed_on_parts"] = Flow(b.CondensedOnParts),
                        ["dew"] = Flow(b.Dew),
                        ["frost"] = Flow(b.Frost),
                        ["dried"] = Flow(b.Dried),
                        ["sublimated"] = Flow(b.Sublimated),
                        ["frozen"] = Flow(b.Frozen),
                        ["melted"] = Flow(b.Melted),
                        ["heat_taken_j"] = J.N(b.HeatTaken),
                        ["heat_given_j"] = J.N(b.HeatGiven),
                        ["vapour_in_kg"] = Raw(b.VapourIn),
                        ["vapour_out_kg"] = Raw(b.VapourOut)
                    });
                }

                return new JsonObject { ["species"] = list };
            });

            Add("world.vessel", "{id} → {id, closed, pressure_pa, air_pa, vapour_pa, saturation_pa, relative_saturation, temperature_c, volume_l, boiling_point_c, vented} — a liquid's closed vessel now: its gas's pressure and its air and vapour parts, the vapour's saturation pressure and how near the headspace is to it, its temperature, volume and the liquid's boiling point at that pressure; closed false when the liquid is open to the room", p =>
            {
                var w = WorldOnly("world.vessel");
                string key = J.ReqStr(p, "id");
                var o = w.World.Find(key) ?? w.World.Objects.FirstOrDefault(x => string.Equals(x.Name, key, System.StringComparison.OrdinalIgnoreCase))
                        ?? throw ApiException.Missing("object", key, w.World.Objects.SelectMany(x => new[] { x.Id, x.Name }));
                string id = o.Id;
                var v = w.Physics?.VesselState(id);
                if (v is not { } r) return new JsonObject { ["id"] = id, ["closed"] = false };
                return new JsonObject
                {
                    ["id"] = id,
                    ["closed"] = true,
                    ["pressure_pa"] = J.N(r.Pressure),
                    ["air_pa"] = J.N(r.Air),
                    ["vapour_pa"] = J.N(r.Vapour),
                    ["saturation_pa"] = J.N(r.Saturation),
                    ["relative_saturation"] = J.N(r.RelativeSaturation),
                    ["temperature_c"] = J.N(r.TemperatureC),
                    ["volume_l"] = J.N(r.Volume * 1000),
                    ["boiling_point_c"] = J.N(r.BoilingPoint),
                    ["vented"] = r.Vented
                };
            });
        }
    }
}
