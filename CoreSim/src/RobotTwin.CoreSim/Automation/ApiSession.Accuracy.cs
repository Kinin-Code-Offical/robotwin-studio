using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d6-8] Each solver's own error in a live run, next to its cost (sim.profile): the circuit's step error as its step
    /// control measures it, the rigid bodies' contact penetration and joint drift, the cables' stretch and penetration, the
    /// liquids' compression, and how much energy the coupled solvers lost or made between them (the energy books). Since the
    /// run began, or since the last call with reset.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddAccuracyMethods()
        {
            Add("sim.accuracy", "{reset?} → {circuit{max_error_ratio, max_local_error_v, error_rel_tol, error_abs_tol_v, error_abs_tol_following, error_abs_tol_branch, error_on_states, error_states, unknowns, rejected_steps, forced_steps, held_by[{unknown, rejected, slowed}]}, rigid_bodies{deepest_penetration_m, between, worst_joint_drift_m, joint, joint_drift_now_m}, cables{count, max_stretch, cable, max_penetration_m, stepped[{cable, because, by, gap_m, along}]}, liquids[{id, max_compression, mean_density_error, compression_tolerance}], energy{unaccounted_share, worst_account, unaccounted_j}} — each solver's own error since the run began (or the last reset)", Accuracy);
        }

        private JsonNode Accuracy(JsonObject? p)
        {
            var r = R;
            var result = new JsonObject();
            var options = r.Simulator?.Options;
            result["circuit"] = new JsonObject
            {
                // the accepted steps' worst local truncation error over its tolerance: ≤ 1 where the step control held it
                ["max_error_ratio"] = J.N(r.CircuitMaxErrorRatio),
                ["max_local_error_v"] = J.N(r.CircuitMaxLocalError),
                ["error_rel_tol"] = options != null ? J.N(options.ErrorRelTol) : null,
                ["error_abs_tol_v"] = options != null ? J.N(options.ErrorAbsTol) : null,
                // [durum-hata] each unknown held by its kind: how many the devices integrate, and the two other absolute parts
                ["error_abs_tol_following"] = options != null ? J.N(options.ErrorAbsTolFollowing) : null,
                ["error_abs_tol_branch"] = options != null ? J.N(options.ErrorAbsTolBranch) : null,
                ["error_on_states"] = options?.ErrorOnStates,
                ["error_states"] = r.Simulator?.ErrorStates.Integrated,
                ["unknowns"] = r.Simulator?.ErrorStates.Unknowns,
                ["rejected_steps"] = r.CircuitRejectedSteps,
                ["forced_steps"] = r.CircuitForcedSteps,   // accepted at the smallest step without converging
            };
            // [adimi-tutan] which unknowns set the circuit's pace: the ones whose error had steps rejected or kept them from growing
            if (r.Simulator != null)
            {
                var held = new JsonArray();
                foreach (var (unknown, rejected, slowed) in r.Simulator.ErrorHeldBy())
                    held.Add(new JsonObject { ["unknown"] = unknown, ["rejected"] = rejected, ["slowed"] = slowed });
                result["circuit"]!["held_by"] = held;
            }


            if (r is WorldRunner w && w.Physics is { } ph)
            {
                var scene = ph.Scene;
                double driftNow = scene.Joints.Count > 0 ? scene.Joints.Max(PhysicsScene.JointDrift) : 0;
                result["rigid_bodies"] = new JsonObject
                {
                    ["deepest_penetration_m"] = J.N(scene.DeepestPenetration),
                    ["between"] = scene.DeepestPenetrationBodies.Length > 0 ? scene.DeepestPenetrationBodies : null,
                    ["worst_joint_drift_m"] = J.N(Math.Max(scene.WorstJointDrift, driftNow)),
                    ["joint"] = scene.WorstJointDriftJoint.Length > 0 ? scene.WorstJointDriftJoint : null,
                    ["joint_drift_now_m"] = J.N(driftNow),
                };

                // a cable's stretch: its particles' path over its length (a rope is stiff along itself, not rigid)
                double stretch = 0, penetration = 0;
                string? worstCable = null;
                int ropes = 0;
                foreach (var rope in ph.Ropes)
                {
                    ropes++;
                    var pts = rope.Points;
                    double path = 0;
                    for (int i = 1; i < pts.Count; i++) path += (pts[i] - pts[i - 1]).Length;
                    double s = rope.Length > 0 ? path / rope.Length - 1 : 0;
                    if (s > stretch)
                    {
                        stretch = s;
                        worstCable = rope.Id;
                    }

                    penetration = Math.Max(penetration, rope.MaxPenetration);
                }

                // [tel-neden] the wires that are stepped now and why each is not carried with its body (the ones that cost)
                var stepped = new JsonArray();
                foreach (var (cable, because, by, gap, along) in ph.CablesStepped())
                    stepped.Add(new JsonObject { ["cable"] = cable, ["because"] = because, ["by"] = by, ["gap_m"] = by != null ? J.N(gap) : null, ["along"] = by != null ? J.N(along) : null });
                result["cables"] = new JsonObject
                {
                    ["count"] = ropes, ["max_stretch"] = J.N(stretch), ["cable"] = worstCable, ["max_penetration_m"] = J.N(penetration),
                    ["stepped"] = stepped,
                };

                var liquids = new JsonArray();
                foreach (var l in ph.Liquids)
                {
                    var b = l.Body;
                    liquids.Add(new JsonObject
                    {
                        ["id"] = l.Object.Id,
                        ["max_compression"] = J.N(b.MaxCompression),   // ρ/ρ₀ − 1 at the most squeezed particle, last substep
                        ["mean_density_error"] = b.RestDensity > 0 && b.MeanInteriorDensity > 0 ? J.N(b.MeanInteriorDensity / b.RestDensity - 1) : null,
                        ["compression_tolerance"] = b.CompressionTolerance > 0 ? J.N(b.CompressionTolerance) : null,
                    });
                }

                result["liquids"] = liquids;

                double worst = 0;
                string? account = null;
                foreach (var (a, _, _, _, unaccounted) in ph.EnergyBalance())
                    if (Math.Abs(unaccounted) > Math.Abs(worst))
                    {
                        worst = unaccounted;
                        account = AccountName(a);
                    }

                result["energy"] = new JsonObject
                {
                    // as energy.balance reads it: the worst account's unbooked joules over what flowed (at least 10 mJ)
                    ["unaccounted_share"] = J.N(Math.Abs(worst) / Math.Max(ph.Energy.TotalFlow, 0.01)),
                    ["worst_account"] = account,
                    ["unaccounted_j"] = J.N(worst),
                };

                if (J.Bool(p, "reset", false)) scene.ResetAccuracy();
            }

            if (J.Bool(p, "reset", false)) r.ResetCircuitAccuracy();
            return result;
        }
    }
}
