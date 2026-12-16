using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[canli-kirilma] The parts that broke in this run, through the API: where, across what, under what, and their pieces now.</summary>
    public sealed partial class ApiSession
    {
        private void AddBreakMethods()
        {
            Add("breaks.list", "→ {enabled, breaks:[{object, name, time, point, normal, area_m2, tension_pa, used, energy_j, cause: knock|load|fatigue, cycles (fatigue), pieces}], pieces:[{object, mass_kg, position, orientation, velocity, temperature_c, parts (a broken board's components on that piece)}]} — the rigid parts that broke (environment.fracture turns it on)", p =>
            {
                var w = WorldOnly("breaks.list");
                var ph = w.Physics;
                return new JsonObject
                {
                    ["enabled"] = w.World.Environment.Fracture,
                    ["breaks"] = new JsonArray((ph?.Breaks ?? System.Array.Empty<Sandbox.WorldPhysics.PartBreak>()).Select(b => (JsonNode)new JsonObject
                    {
                        ["object"] = b.ObjectId, ["name"] = w.World.Find(b.ObjectId)?.Name, ["time"] = J.N(b.Time), ["point"] = J.V(b.Point), ["normal"] = J.V(b.Normal),
                        ["area_m2"] = J.N(b.Area), ["tension_pa"] = J.N(b.Stress), ["used"] = J.N(b.Used), ["energy_j"] = J.N(b.Energy), ["cause"] = b.Cycles > 0 ? "fatigue" : b.Knock ? "knock" : "load", ["cycles"] = b.Cycles > 0 ? J.N(b.Cycles) : null, ["pieces"] = b.Pieces,
                    }).ToArray()),
                    ["pieces"] = new JsonArray((ph?.Breaks ?? System.Array.Empty<Sandbox.WorldPhysics.PartBreak>()).Select(b => b.ObjectId).Distinct()
                        .SelectMany(id => ph!.PiecesOf(id)!.Select(x => (JsonNode)new JsonObject
                        {
                            ["parts"] = ph.BoardPartsOn(id) is { } on ? new JsonArray(on.Where(kv => ReferenceEquals(kv.Value, x.Body)).Select(kv => (JsonNode?)kv.Key).ToArray()) : null,
                            ["object"] = id, ["mass_kg"] = J.N(x.Body.Mass), ["position"] = J.V(x.Body.Position), ["orientation"] = J.Q(x.Body.Orientation), ["velocity"] = J.V(x.Body.Velocity), ["temperature_c"] = J.N(ph.PieceTemperature(x.Body)),
                        })).ToArray()),
                };
            });
        }
    }
}
