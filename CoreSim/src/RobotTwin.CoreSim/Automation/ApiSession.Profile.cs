using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d6-8] Which solver holds a run back, through the API as in the app's indicator and --perf-check: each solver's
    /// wall-clock milliseconds per simulated second and its share since the run began (or since the last sim.profile with
    /// reset), the run's speed against the clock, and the circuit's substeps and Newton iterations. The world's physics is
    /// split as its own timers split it (rigid bodies, cables, liquids, heat, drives, air and gas, scripts, ranging sensors).
    /// </summary>
    public sealed partial class ApiSession
    {
        private (double Sim, double Wall, Dictionary<string, double> Seconds, long Substeps, long Newton)? _profileMark;

        private void AddProfileMethods()
        {
            Add("sim.profile", "{reset?} → {simulated_s, wall_s, rtf, solvers:[{name, seconds, ms_per_sim_s, share}], circuit_substeps, newton_iterations, physics_steps} — which solver holds the run back", Profile);
        }

        private static Dictionary<string, double> SolverSeconds(SimRunner r)
        {
            var s = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["firmware"] = r.FirmwareSeconds,
                ["circuit"] = r.CircuitSeconds,
            };
            if (r is WorldRunner w && w.Physics is { } ph)
            {
                var t = ph.Times;
                s["rigid_bodies"] = t.Bodies;
                s["cables"] = t.Cables;
                s["liquids"] = t.Liquids;
                s["heat"] = t.Thermal;
                s["drives"] = t.Drives;
                s["air_and_gas"] = t.Air;
                s["scripts"] = t.Scripts;
                s["ranging_sensors"] = t.Sensors;
                s["mechanics_other"] = Math.Max(0, r.MechanicsSeconds - t.Total);   // sensing, coupling, what no timer holds
            }
            else
            {
                s["mechanics"] = r.MechanicsSeconds;
            }

            return s;
        }

        private JsonNode Profile(JsonObject? p)
        {
            var r = R;
            var now = SolverSeconds(r);
            var mark = _profileMark;
            double sim = r.TotalSim - (mark?.Sim ?? 0), wall = r.TotalWall - (mark?.Wall ?? 0);
            long substeps = r.CircuitSubsteps - (mark?.Substeps ?? 0), newton = r.NewtonIterations - (mark?.Newton ?? 0);
            var spent = now.ToDictionary(kv => kv.Key, kv => Math.Max(0, kv.Value - (mark != null && mark.Value.Seconds.TryGetValue(kv.Key, out double before) ? before : 0)));
            double total = spent.Values.Sum();
            var solvers = new JsonArray(spent.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => (JsonNode)new JsonObject
            {
                ["name"] = kv.Key,
                ["seconds"] = J.N(kv.Value),
                ["ms_per_sim_s"] = sim > 0 ? J.N(kv.Value * 1000 / sim) : null,
                ["share"] = total > 0 ? J.N(kv.Value / total) : null,
            }).ToArray());
            var result = new JsonObject
            {
                ["simulated_s"] = J.N(sim),
                ["wall_s"] = J.N(wall),
                ["rtf"] = wall > 0 ? J.N(sim / wall) : null,
                ["solvers"] = solvers,
                ["circuit_substeps"] = substeps,
                ["newton_iterations"] = newton,
                ["physics_steps"] = r is WorldRunner w && w.Physics != null ? w.Physics.Times.Steps : (long?)null,
            };
            if (J.Bool(p, "reset", false)) _profileMark = (r.TotalSim, r.TotalWall, now, r.CircuitSubsteps, r.NewtonIterations);
            return result;
        }
    }
}
