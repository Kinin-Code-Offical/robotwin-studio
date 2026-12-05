using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [bilimsel-iz] What a run was, for its result to be found and repeated: a time-ordered id (UUID v7), the build (version,
    /// commit, platform, runtime), the machine's processor count, the world's SHA-256 (its saved JSON) and each of its
    /// designs' and custom parts' (the circuits with their code, the generated geometry), the seed and the settings. The
    /// result's own SHA-256 is added when the run is done, so a replay can say whether it gave the same.
    /// </summary>
    public static class Provenance
    {
        private static readonly object Gate = new object();
        private static long _lastMs;
        private static int _sequence;

        /// <summary>A UUID v7: 48 bits of Unix milliseconds, then a sequence within the millisecond and random bits; ids made later sort later.</summary>
        public static string NewRunId()
        {
            long ms;
            int seq;
            lock (Gate)
            {
                ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (ms <= _lastMs)
                {
                    ms = _lastMs;
                    _sequence++;
                }
                else _sequence = 0;
                _lastMs = ms;
                seq = _sequence;
            }

            var b = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            for (int i = 0; i < 6; i++) b[i] = (byte)(ms >> (40 - 8 * i));
            b[6] = (byte)(0x70 | ((seq >> 8) & 0x0F));   // version 7, then 12 bits of sequence
            b[7] = (byte)seq;
            b[8] = (byte)(0x80 | (b[8] & 0x3F));   // the RFC 4122 variant
            var hex = string.Concat(b.Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
            return hex.Substring(0, 8) + "-" + hex.Substring(8, 4) + "-" + hex.Substring(12, 4) + "-" + hex.Substring(16, 4) + "-" + hex.Substring(20);
        }

        public static string Sha256(string text)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
        }

        /// <summary>The world's SHA-256: its saved JSON without the preview picture (a thumbnail, not the world).</summary>
        public static string WorldHash(WorldDocument world) => Sha256(Canonical(world));

        private static string Canonical(WorldDocument world)
        {
            var node = JsonNode.Parse(world.ToJson())!.AsObject();
            node.Remove("preview");
            node.Remove("Preview");
            return node.ToJsonString();
        }

        /// <summary>A run's record: kind ("analysis" | "experiment"), the world and its inputs, the seed and the settings as asked.</summary>
        public static JsonObject Make(string kind, WorldDocument world, long? seed, JsonNode? settings)
        {
            var node = JsonNode.Parse(world.ToJson())!.AsObject();
            var inputs = new JsonArray();
            foreach (var key in new[] { "designs", "parts" })
                if (node[key] is JsonArray items)
                    for (int i = 0; i < items.Count; i++)
                        inputs.Add(new JsonObject
                        {
                            ["kind"] = key == "designs" ? "design" : "part",
                            ["name"] = (string?)(items[i]?["title"] ?? items[i]?["name"] ?? items[i]?["id"]) ?? (key + "[" + i + "]"),
                            ["sha256"] = Sha256(items[i]?.ToJsonString() ?? string.Empty)
                        });
            var o = new JsonObject
            {
                ["run_id"] = NewRunId(),
                ["kind"] = kind,
                ["made_at"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                ["version"] = BuildInfo.Version,
                ["commit"] = BuildInfo.Commit,
                ["platform"] = BuildInfo.Platform,
                ["runtime"] = BuildInfo.Runtime,
                ["processors"] = Environment.ProcessorCount,
                ["world"] = new JsonObject { ["title"] = world.Title, ["sha256"] = WorldHash(world) },
                ["inputs"] = inputs,
                ["seed"] = seed,
                ["settings"] = settings?.DeepClone(),
            };
            return o;
        }
    }
}
