using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ses] The world's sound through the API, the same the microphone module hears and the app plays
    /// (Sandbox/Sensing/WorldSensing.Sound.cs): the level and tones at a point or an object, and the sources sounding now.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddSoundMethods()
        {
            Add("sound.at", "{id | x, y, z, tones=8} → {db, pa, tones[{hz, pa}]} — the sound at an object or a point now: its level (dB SPL, free field) and its loudest tones (rms Pa)", p =>
            {
                var w = WorldOnly("sound.at");
                var sensing = w.Sensing ?? throw new ApiException(ApiException.Unsupported, "sound.at needs the world's physics", "unsupported", null);
                Vec3 at;
                if (J.Str(p, "id") is { } key)
                {
                    string id = ObjectId(key);
                    at = w.Physics?.PoseOf(id)?.Position ?? throw ApiException.Missing("object", key);
                }
                else
                {
                    at = new Vec3(J.ReqNum(p, "x"), J.ReqNum(p, "y"), J.ReqNum(p, "z"));
                }

                int count = J.Int(p, "tones") ?? 8;
                if (count < 0 || count > 256) throw ApiException.BadParam("tones", "must be within 0 … 256");
                var (db, tones) = sensing.SoundAt(at);
                double pa = Math.Sqrt(tones.Sum(t => t.Pascal * t.Pascal));
                return new JsonObject
                {
                    ["db"] = double.IsInfinity(db) ? null : J.N(db),
                    ["pa"] = J.N(pa),
                    ["tones"] = new JsonArray(tones.Take(count).Select(t => (JsonNode)new JsonObject { ["hz"] = J.N(t.Hz), ["pa"] = J.N(t.Pascal) }).ToArray()),
                };
            });
            Add("sound.sources", "→ [{key, object, kind, position, db_1m, tones[{hz, pa_1m}]}] — every source sounding now (motors, steppers, fans, propellers, gear pairs, buzzers) and the impacts still ringing", p =>
            {
                var w = WorldOnly("sound.sources");
                var a = new JsonArray();
                if (w.Sensing is not { } sensing) return a;
                foreach (var s in sensing.SoundSources())
                {
                    a.Add(new JsonObject
                    {
                        ["key"] = s.Key, ["object"] = s.Object.Id, ["kind"] = s.Kind, ["position"] = J.V(s.At),
                        ["db_1m"] = J.N(20 * Math.Log10(Math.Max(1e-12, s.Pascal) / 20e-6)),
                        ["tones"] = new JsonArray(s.Tones.Select(t => (JsonNode)new JsonObject { ["hz"] = J.N(t.Hz), ["pa_1m"] = J.N(t.Pascal) }).ToArray()),
                    });
                }

                foreach (var r in sensing.ImpactRings)
                {
                    double pa = r.PascalAt(w.Time);
                    if (pa <= 0) continue;
                    a.Add(new JsonObject
                    {
                        ["key"] = "ring:" + r.Object.Id, ["object"] = r.Object.Id, ["kind"] = "impact", ["position"] = J.V(r.At),
                        ["db_1m"] = J.N(20 * Math.Log10(Math.Max(1e-12, pa) / 20e-6)),
                        ["tones"] = new JsonArray(new JsonObject { ["hz"] = J.N(r.Hz), ["pa_1m"] = J.N(pa) }),
                    });
                }

                return a;
            });
        }
    }
}
