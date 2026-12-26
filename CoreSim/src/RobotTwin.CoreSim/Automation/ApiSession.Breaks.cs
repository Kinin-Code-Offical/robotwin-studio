using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[canli-kirilma] The parts that broke in this run, through the API: where, across what, under what, and their pieces now.</summary>
    public sealed partial class ApiSession
    {
        private void AddBreakMethods()
        {
            Add("breaks.list", "→ {enabled, breaks:[{object, name, part (the electronic part that came off this board; else null), time, point, normal, area_m2, tension_pa, used, energy_j, cause: knock|load|fatigue, along: layers|grain (it came apart between two layers or along its fibres; else null), cycles (fatigue), pieces}], bends:[{object, name, time, kind: bend|twist, point, axis, angle_deg, holds_nm (the moment that bends it further), strain (at its outside), energy_j, parted}] (a ductile part that flowed stays bent; its sides are pieces held together), cracks:[{object, name, time (when it last went on), point (the middle of its mouth), normal, share (of the section's depth), depth_m, holds (the share of a whole section's strength it bears bent open), energy_j, split (between layers or along the fibres)}] (a blow strong enough but short of the energy to part the section leaves a crack that stops; the next goes on from there), pieces:[{object, mass_kg, position, orientation, velocity, temperature_c, parts (a broken board's components on that piece), part (the electronic part this piece is, come off its board; else null)}]} — the rigid parts that broke (environment.fracture turns it on)", p =>
            {
                var w = WorldOnly("breaks.list");
                var ph = w.Physics;
                return new JsonObject
                {
                    ["enabled"] = w.World.Environment.Fracture,
                    ["breaks"] = new JsonArray((ph?.Breaks ?? System.Array.Empty<Sandbox.WorldPhysics.PartBreak>()).Select(b => (JsonNode)new JsonObject
                    {
                        ["object"] = b.ObjectId, ["name"] = w.World.Find(b.ObjectId)?.Name, ["part"] = b.Part, ["time"] = J.N(b.Time), ["point"] = J.V(b.Point), ["normal"] = J.V(b.Normal),
                        ["area_m2"] = J.N(b.Area), ["tension_pa"] = J.N(b.Stress), ["used"] = J.N(b.Used), ["energy_j"] = J.N(b.Energy), ["cause"] = b.Cycles > 0 ? "fatigue" : b.Knock ? "knock" : "load", ["along"] = b.Along switch { Analysis.Fem.MaterialGrain.Layers => "layers", Analysis.Fem.MaterialGrain.Fibres => "grain", _ => null }, ["cycles"] = b.Cycles > 0 ? J.N(b.Cycles) : null, ["pieces"] = b.Pieces,
                    }).ToArray()),
                    ["bends"] = new JsonArray((ph?.Bends ?? System.Array.Empty<Sandbox.WorldPhysics.PartBend>()).Select(b => (JsonNode)new JsonObject   // [canli-hasar]
                    {
                        ["object"] = b.ObjectId, ["name"] = w.World.Find(b.ObjectId)?.Name, ["time"] = J.N(b.Time), ["kind"] = b.Twisted ? "twist" : "bend", ["point"] = J.V(b.Point), ["axis"] = J.V(b.Axis),
                        ["angle_deg"] = J.N(b.Angle * 180 / System.Math.PI), ["holds_nm"] = J.N(b.Holds), ["strain"] = J.N(b.Strain), ["energy_j"] = J.N(b.Energy), ["parted"] = b.Parted,
                    }).ToArray()),
                    ["cracks"] = new JsonArray((ph?.StoppedCracks ?? System.Array.Empty<Sandbox.WorldPhysics.StoppedCrack>()).Select(c => (JsonNode)new JsonObject   // [yarim-catlak]
                    {
                        ["object"] = c.ObjectId, ["name"] = w.World.Find(c.ObjectId)?.Name, ["time"] = J.N(c.Time), ["point"] = J.V(c.In.Position + c.In.Orientation.Rotate(c.Mouth)), ["normal"] = J.V(c.In.Orientation.Rotate(c.Normal)),
                        ["share"] = J.N(c.Share), ["depth_m"] = J.N(c.Share * c.Depth), ["holds"] = J.N(c.Holds), ["energy_j"] = J.N(c.Energy), ["split"] = c.Split,
                    }).ToArray()),
                    ["pieces"] = new JsonArray((ph?.PartedIds ?? System.Array.Empty<string>())
                        .SelectMany(id => ph!.PiecesOf(id)!.Select(x => (JsonNode)new JsonObject
                        {
                            ["parts"] = ph.BoardPartsOn(id) is { } on ? new JsonArray(on.Where(kv => ReferenceEquals(kv.Value, x.Body)).Select(kv => (JsonNode?)kv.Key).ToArray()) : null,
                            ["object"] = id, ["part"] = x.Part, ["mass_kg"] = J.N(x.Body.Mass), ["position"] = J.V(x.Body.Position), ["orientation"] = J.Q(x.Body.Orientation), ["velocity"] = J.V(x.Body.Velocity), ["temperature_c"] = J.N(ph.PieceTemperature(x.Body)),
                        })).ToArray()),
                };
            });
        }
    }
}
