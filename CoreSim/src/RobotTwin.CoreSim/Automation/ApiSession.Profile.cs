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
        private (double Sim, double Wall, Dictionary<string, double> Seconds, long Substeps, long Newton, Dictionary<string, double> Phases, long SceneSubsteps, Dictionary<string, long> Bytes)? _profileMark;

        /// <summary>
        /// [d13-1] Bytes each solver allocated on the managed heap, split as <see cref="SolverSeconds"/> splits the time: the
        /// garbage collector's work each one makes.
        /// </summary>
        private static Dictionary<string, long> SolverBytes(SimRunner r)
        {
            var b = new Dictionary<string, long>(StringComparer.Ordinal)
            {
                ["firmware"] = r.FirmwareBytes,
                ["circuit"] = r.CircuitBytes,
            };
            if (r is WorldRunner w && w.Physics is { } ph)
            {
                var t = ph.Times;
                b["rigid_bodies"] = t.BodiesBytes;
                b["flexible_bodies"] = t.FlexBytes;
                b["cables"] = t.CablesBytes;
                b["liquids"] = t.LiquidsBytes;
                b["heat"] = t.ThermalBytes;
                b["drives"] = t.DrivesBytes;
                b["air_and_gas"] = t.AirBytes;
                b["scripts"] = t.ScriptsBytes;
                b["ranging_sensors"] = t.SensorsBytes;
                long inside = t.BodiesBytes + t.FlexBytes + t.CablesBytes + t.LiquidsBytes + t.ThermalBytes + t.DrivesBytes + t.AirBytes + t.ScriptsBytes + t.SensorsBytes;
                b["mechanics_other"] = Math.Max(0, r.MechanicsBytes - inside);
            }
            else
            {
                b["mechanics"] = r.MechanicsBytes;
            }

            return b;
        }

        /// <summary>
        /// [profil] The rigid-body solver's own phases (Mechanics/PhysicsScene.Phases.cs): the collision's bounds and sort, its
        /// sweep and contacts, the constraints' setup, the solver's passes, integration, relaxation, the joints' loads, the rest.
        /// </summary>
        private static (Dictionary<string, double> Seconds, long Substeps) PhaseSeconds(SimRunner r)
        {
            var s = new Dictionary<string, double>(StringComparer.Ordinal);
            if (!(r is WorldRunner w && w.Physics is { } ph)) return (s, 0);
            var t = ph.Scene.PhaseTimes;
            s["collision_bounds"] = t.Bounds;
            s["collision_contacts"] = t.Contacts;
            s["constraint_setup"] = t.Setup;
            s["solve"] = t.Solve;
            s["integrate"] = t.Integrate;
            s["relax"] = t.Relax;
            s["joint_loads"] = t.Finish;
            s["other"] = t.Other;
            return (s, t.Substeps);
        }

        private void AddProfileMethods()
        {
            Add("sim.profile", "{reset?} → {simulated_s, wall_s, rtf, solvers:[{name, seconds, ms_per_sim_s, share}], circuit_substeps, newton_iterations, physics_steps, rigid_body_phases:[{name, seconds, ms_per_sim_s, share}], rigid_body_substeps, bodies, joints} — which solver holds the run back, and inside the rigid-body solver which phase", Profile);
        }

        /// <summary>[d13-1] The process's memory: managed heap, working set, peak, and the garbage collections so far.</summary>
        private static JsonObject Memory()
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            return new JsonObject
            {
                ["managed_bytes"] = GC.GetTotalMemory(false),
                ["working_set_bytes"] = me.WorkingSet64,
                ["peak_working_set_bytes"] = me.PeakWorkingSet64,
                ["collections"] = new JsonArray(GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)),
                ["gpu"] = null,
            };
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
                s["flexible_bodies"] = t.Flex;   // [profil] their own work; their pieces' joints are in rigid_bodies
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
            var bytesNow = SolverBytes(r);
            var allocated = bytesNow.ToDictionary(kv => kv.Key, kv => Math.Max(0, kv.Value - (mark != null && mark.Value.Bytes.TryGetValue(kv.Key, out long before) ? before : 0)));
            double total = spent.Values.Sum();
            var solvers = new JsonArray(spent.Where(kv => kv.Value > 0 || (allocated.TryGetValue(kv.Key, out long a0) && a0 > 0)).OrderByDescending(kv => kv.Value).Select(kv =>
            {
                long bytes = allocated.TryGetValue(kv.Key, out long a) ? a : 0;
                return (JsonNode)new JsonObject
                {
                    ["name"] = kv.Key,
                    ["seconds"] = J.N(kv.Value),
                    ["ms_per_sim_s"] = sim > 0 ? J.N(kv.Value * 1000 / sim) : null,
                    ["share"] = total > 0 ? J.N(kv.Value / total) : null,
                    ["allocated_bytes"] = bytes,   // [d13-1] on the managed heap over the stretch
                    ["allocated_mb_per_sim_s"] = sim > 0 ? J.N(bytes / 1048576.0 / sim) : null,
                };
            }).ToArray());
            // [profil] inside the rigid-body solver: where its time goes, and how many substeps it took
            var (phasesNow, sceneSubsteps) = PhaseSeconds(r);
            var phases = phasesNow.ToDictionary(kv => kv.Key, kv => Math.Max(0, kv.Value - (mark != null && mark.Value.Phases.TryGetValue(kv.Key, out double before) ? before : 0)));
            double inside = phases.Values.Sum();
            long sceneSteps = sceneSubsteps - (mark?.SceneSubsteps ?? 0);
            var result = new JsonObject
            {
                ["simulated_s"] = J.N(sim),
                ["wall_s"] = J.N(wall),
                ["rtf"] = wall > 0 ? J.N(sim / wall) : null,
                ["solvers"] = solvers,
                ["circuit_substeps"] = substeps,
                ["newton_iterations"] = newton,
                ["physics_steps"] = r is WorldRunner w && w.Physics != null ? w.Physics.Times.Steps : (long?)null,
                // [d13-1] the process's memory now: what the solvers hold together (the managed heap, the whole process),
                // and the collections they caused; the solvers run on the CPU (the GPU only draws, in the app and render.frame)
                ["memory"] = Memory(),
            };
            if (phases.Count > 0)
            {
                result["rigid_body_phases"] = new JsonArray(phases.OrderByDescending(kv => kv.Value).Select(kv => (JsonNode)new JsonObject
                {
                    ["name"] = kv.Key,
                    ["seconds"] = J.N(kv.Value),
                    ["ms_per_sim_s"] = sim > 0 ? J.N(kv.Value * 1000 / sim) : null,
                    ["share"] = inside > 0 ? J.N(kv.Value / inside) : null,
                }).ToArray());
                result["rigid_body_substeps"] = sceneSteps;
                if (r is WorldRunner wr && wr.Physics is { } physics)
                {
                    result["bodies"] = physics.Scene.Bodies.Count;
                    result["joints"] = physics.Scene.Joints.Count;
                }
            }

            if (J.Bool(p, "reset", false)) _profileMark = (r.TotalSim, r.TotalWall, now, r.CircuitSubsteps, r.NewtonIterations, phasesNow, sceneSubsteps, bytesNow);
            return result;
        }
    }
}
