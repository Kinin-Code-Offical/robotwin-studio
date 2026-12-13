using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-baglanti] The connection model's independent exam: worlds from a generator of their own, not the one it was trained
    /// on, scored through the API as an agent reads it (world.couplings) against the engine's own contacts once they rest
    /// (world.graph). Five kinds: bodies on the floor (what it was trained on), stacks, bodies on a fixed platform, on fixed
    /// ramps and against a fixed wall. An outside tester's 128 runs found stacks and platforms wrong (F1 0.71 against the
    /// card's 0.95); this is that exam, kept, so every model is measured on it.
    /// </summary>
    public class LinkModelExamTests
    {
        private readonly ITestOutputHelper _out;

        public LinkModelExamTests(ITestOutputHelper output) => _out = output;

        private static readonly string[] Surfaces = { "steel", "aluminium", "wood", "rubber", "pla", "brass", "abs" };

        /// <summary>A world of one kind from a seed: every body placed resting (its base on what holds it), let settle.</summary>
        internal static WorldDocument Make(string kind, int seed)
        {
            var rng = new Random(seed * 7919 + kind.Aggregate(0, (h, ch) => (h * 31 + ch) & 0xffff));   // string.GetHashCode changes from run to run
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            string M() => Surfaces[rng.Next(Surfaces.Length)];
            var w = new WorldDocument { Title = kind + " " + seed };
            WorldObject Box(double sx, double sy, double sz, double x, double y, double z, bool fixedBody, string name)
            {
                var o = w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z, Yaw = fixedBody ? 0 : U(0, 90) }, M());
                o.IsStatic = fixedBody;
                o.Name = name;
                return o;
            }

            switch (kind)
            {
                // many parts: a field of boxes, some of them 4 mm from the next (near, not touching)
                case "field":
                    for (int i = 0; i < 60; i++)
                    {
                        int row = i / 10, col = i % 10;
                        bool beside = col % 3 == 1;   // 4 mm from the one before it
                        Box(0.05, 0.05, U(0.02, 0.06), 0.14 * col - (beside ? 0.086 : 0), 0.14 * row, 0, false, "Body " + (i + 1));
                        var o = w.Objects[^1];
                        o.Pose = new WorldPose { X = o.Pose.X, Y = o.Pose.Y, Z = 0, Yaw = 0 };
                    }

                    break;
                // towers of ten, far apart or with one side 10 mm from the next
                case "towers":
                    for (int tower = 0; tower < 20; tower++)
                    {
                        double z = 0, x = 0.2 * (tower % 5), y = 0.2 * (tower / 5) + (tower % 4 == 1 ? -0.13 : 0);
                        for (int l = 0; l < 10; l++)
                        {
                            double h = U(0.02, 0.04);
                            Box(0.06, 0.06, h, x + U(-0.002, 0.002), y + U(-0.002, 0.002), z, false, $"T{tower + 1} L{l + 1}");
                            var o = w.Objects[^1];
                            o.Pose = new WorldPose { X = o.Pose.X, Y = o.Pose.Y, Z = z, Yaw = 0 };
                            z += h;
                        }
                    }

                    break;
                // two fixed decks full of parts and stacks, others on the floor round them
                case "decks":
                    for (int d = 0; d < 2; d++)
                    {
                        Box(0.5, 0.4, 0.08, 0.7 * d, 0, 0, true, "Deck " + (d + 1));
                        for (int i = 0; i < 20; i++)
                        {
                            double x = 0.7 * d - 0.2 + 0.1 * (i % 5), y = -0.15 + 0.1 * (i / 5), h = U(0.02, 0.04);
                            Box(U(0.03, 0.06), U(0.03, 0.06), h, x, y, 0.08, false, $"On {d + 1}.{i + 1}");
                            if (i % 4 == 0) Box(0.03, 0.03, 0.02, x, y, 0.08 + h, false, $"Top {d + 1}.{i + 1}");
                        }
                    }

                    for (int i = 0; i < 10; i++) Box(0.04, 0.04, U(0.02, 0.05), -0.4 + 0.15 * i, 0.4, 0, false, "Floor " + (i + 1));
                    break;
                case "floor":
                    for (int i = 0, n = 2 + rng.Next(4); i < n; i++)
                        Box(U(0.03, 0.08), U(0.03, 0.08), U(0.02, 0.06), -0.3 + 0.15 * i, U(-0.05, 0.05), 0, false, "Body " + (i + 1));
                    break;
                case "stack":
                {
                    double z = 0;
                    for (int i = 0, n = 2 + rng.Next(2); i < n; i++)
                    {
                        double s = U(0.05, 0.09) - 0.01 * i, h = U(0.02, 0.05);
                        Box(s, s, h, U(-0.005, 0.005), U(-0.005, 0.005), z, false, "Layer " + (i + 1));
                        z += h;
                    }

                    if (rng.NextDouble() < 0.5) Box(0.04, 0.04, 0.03, 0.25, 0, 0, false, "Loose");
                    break;
                }
                case "platform":
                {
                    double top = U(0.05, 0.2);
                    Box(0.4, 0.3, top, 0, 0, 0, true, "Platform");
                    for (int i = 0, n = 1 + rng.Next(3); i < n; i++)
                        Box(U(0.03, 0.07), U(0.03, 0.07), U(0.02, 0.05), -0.12 + 0.12 * i, U(-0.05, 0.05), top, false, "On " + (i + 1));
                    Box(0.04, 0.04, 0.03, 0.4, 0, 0, false, "Beside");
                    break;
                }
                case "ramp":
                {
                    double tilt = U(5, 15) * Math.PI / 180;   // below the bodies' grip: they rest on it
                    var ramp = w.AddBody("box", 0.6, 0.3, 0.02, new WorldPose { Z = 0.05, Pitch = tilt * 180 / Math.PI }, M());
                    ramp.IsStatic = true;
                    ramp.Name = "Ramp";
                    var s = new Mechanics.Vec3(Math.Cos(tilt), 0, -Math.Sin(tilt));
                    var nrm = new Mechanics.Vec3(Math.Sin(tilt), 0, Math.Cos(tilt));
                    for (int i = 0, n = 1 + rng.Next(2); i < n; i++)
                    {
                        var at = new Mechanics.Vec3(0, 0.05, 0.05) + s * (-0.15 + 0.15 * i) + nrm * 0.02 + new Mechanics.Vec3(0, -0.05 - 0.05 * i, 0);
                        var o = w.AddBody("box", U(0.03, 0.06), U(0.03, 0.06), U(0.02, 0.04), new WorldPose { X = at.X, Y = at.Y, Z = at.Z, Pitch = tilt * 180 / Math.PI }, "rubber");
                        o.Name = "Resting " + (i + 1);
                    }

                    break;
                }
                case "wall":
                {
                    Box(0.02, 0.4, 0.2, 0, 0, 0, true, "Wall");
                    for (int i = 0, n = 1 + rng.Next(2); i < n; i++)
                    {
                        double sx = U(0.03, 0.06);
                        var o = w.AddBody("box", sx, U(0.03, 0.06), U(0.03, 0.08), new WorldPose { X = 0.01 + sx / 2, Y = -0.1 + 0.15 * i }, M());
                        o.Name = "Against " + (i + 1);
                        o.Parameters["cforce"] = "-0.5,0,0";   // pressed to the wall
                    }

                    break;
                }
            }

            return w;
        }

        private sealed class Score
        {
            public int Tp, Fp, Fn, Tn, Uncovered, Declined, Worlds, Windows, LeftOut;
            public double Ms;
            public double Precision => Tp + Fp > 0 ? Tp / (double)(Tp + Fp) : double.NaN;
            public double Recall => Tp + Fn > 0 ? Tp / (double)(Tp + Fn) : double.NaN;
            public double F1 => Precision + Recall > 0 ? 2 * Precision * Recall / (Precision + Recall) : double.NaN;
        }

        private static string Pair(string a, string b) => string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a;

        [Fact]
        public void TheConnectionModelIsExaminedOnWorldsItWasNotTrainedOn() =>
            Examine(new[] { "floor", "stack", "platform", "ramp", "wall" }, 12);

        /// <summary>
        /// Worlds of many parts (60 in a field, 200 in towers of ten, 60 on and round two fixed decks), the model asked window
        /// by window of neighbours: a world of any size is in its scope, only a neighbourhood it has not seen is not.
        /// </summary>
        [Fact]
        public void TheConnectionModelIsExaminedOnWorldsOfManyParts() => Examine(new[] { "field", "towers", "decks" }, 2);

        private void Examine(string[] kinds, int seeds)
        {
            var scores = kinds.ToDictionary(k => k, _ => new Score());
            foreach (var kind in kinds)
            for (int seed = 1; seed <= seeds; seed++)
            {
                using var s = new ApiSession();
                JsonNode Ok(string method, JsonObject args)
                {
                    var r = JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!;
                    Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                    return r["result"]!;
                }

                Ok("world.load", new JsonObject { ["world_json"] = Make(kind, seed).ToJson(), ["firmware"] = false });
                Ok("sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 150 });   // 1.5 s: everything rests
                var truth = new HashSet<string>(((JsonArray)Ok("world.graph", new JsonObject())["edges"]!)
                    .Where(e => (string)e!["kind"]! == "contact").Select(e => Pair((string)e!["a"]!, (string)e["b"]!)));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var c = Ok("world.couplings", new JsonObject());
                scores[kind].Ms += sw.Elapsed.TotalMilliseconds;
                scores[kind].Windows += (int?)c["windows"] ?? 0;
                scores[kind].LeftOut += (c["declined"] as JsonArray)?.Count ?? 0;
                var sc = scores[kind];
                sc.Worlds++;
                if (c["model"] == null || c["pairs"] is not JsonArray pairs || pairs.Count == 0)
                {
                    sc.Declined++;
                    continue;
                }

                var seen = new HashSet<string>();
                foreach (var p in pairs)
                {
                    string key = Pair((string)p!["a"]!, (string)p["b"]!);
                    seen.Add(key);
                    bool said = (double)p["temas"]! > 0.5, real = truth.Contains(key) || (bool)p["contact_now"]!;
                    if (said && real) sc.Tp++;
                    else if (said) sc.Fp++;
                    else if (real) sc.Fn++;
                    else sc.Tn++;
                }

                sc.Uncovered += truth.Count(t => !seen.Contains(t));   // touching, and the model said nothing of it (out of its scope)
            }

            foreach (var kind in kinds)
            {
                var sc = scores[kind];
                _out.WriteLine($"{kind,-9} worlds {sc.Worlds}, declined {sc.Declined}: TP {sc.Tp} FP {sc.Fp} FN {sc.Fn} TN {sc.Tn}, contacts it said nothing of {sc.Uncovered}; {sc.Windows} windows, {sc.LeftOut} left to the engine, {sc.Ms / sc.Worlds:F0} ms a world; precision {sc.Precision:F3} recall {sc.Recall:F3} F1 {sc.F1:F3}");
            }

            var all = new Score
            {
                Tp = scores.Values.Sum(x => x.Tp), Fp = scores.Values.Sum(x => x.Fp), Fn = scores.Values.Sum(x => x.Fn), Tn = scores.Values.Sum(x => x.Tn)
            };
            _out.WriteLine($"all kinds: F1 {all.F1:F3}");
            // an exam, not yet a gate: every world got an answer, the model's or the classical twin's
            Assert.All(scores.Values, x => Assert.Equal(seeds, x.Worlds));
        }
    }
}
