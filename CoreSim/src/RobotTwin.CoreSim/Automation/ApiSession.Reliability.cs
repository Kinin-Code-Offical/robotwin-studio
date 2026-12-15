using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [guvenilirlik-raporu] How far the last analysis' numbers can be trusted, check by check: the result against half the
    /// step and against the other order of the coupled solvers, the energy the books could not explain, the deepest contact
    /// and the widest joint gap, the circuit solver's failures, the stress against a finer mesh, the air flow's settling and
    /// grid uncertainty, and two short runs from the same seed alike to the bit. A check not run says what turns it on.
    /// </summary>
    public sealed partial class ApiSession
    {
        private const string Fine = "ok", Caution = "caution", Unreliable = "unreliable", Skipped = "skipped";

        private void AddReliabilityMethods()
        {
            Add("analysis.reliability", "{determinism=false, determinism_s=0.2} → {verdict: ok|caution|unreliable, reasons[], checks{time_step, order, energy, contacts, circuit, fem, cfd, determinism: {status, value, unit, threshold, note, enable?}}}", Reliability);
        }

        private static int Severity(string status) => status == Unreliable ? 2 : status == Caution ? 1 : 0;

        private static JsonObject Check(string status, double value, string unit, double okBelow, double cautionBelow, string note, string? enable = null)
        {
            var o = new JsonObject
            {
                ["status"] = status, ["value"] = J.N(value), ["unit"] = unit,
                ["threshold"] = new JsonObject { ["ok_below"] = J.N(okBelow), ["caution_below"] = J.N(cautionBelow) },
                ["note"] = note,
            };
            if (enable != null) o["enable"] = enable;
            return o;
        }

        private static string Grade(double v, double okBelow, double cautionBelow) =>
            !double.IsFinite(v) ? Caution : v < okBelow ? Fine : v < cautionBelow ? Caution : Unreliable;

        private static string Pct(double v) => v.ToString("0.###", CultureInfo.InvariantCulture) + " %";

        private JsonNode Reliability(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            var checks = new JsonObject();

            JsonObject Comparison(RunComparison? c, string what, string enable)
            {
                if (c == null) return Check(Skipped, double.NaN, "%", 2, 10, "not run: it repeats the run's start " + what, enable);
                double v = c.WorstRelative * 100;
                return Check(Grade(v, 2, 10), v, "%", 2, 10,
                    "the quantity that moved most, " + (c.WorstChannel ?? "?") + ", differs by " + Pct(v) + " of its range " + what + "; positions by up to "
                    + (c.PositionM * 1000).ToString("0.###", CultureInfo.InvariantCulture) + " mm (" + (c.PositionObject ?? "?") + ") over the first "
                    + c.Seconds.ToString("0.##", CultureInfo.InvariantCulture) + " s");
            }

            if (r.StepCheck is { Chosen: true } step)
            {
                // [hf-render] the step was chosen for the world: judged by what it was chosen by
                double v = step.Share * 100, ok = AnalysisRun.AutoLoad * 100;
                checks["time_step"] = Check(step.Settled ? Fine : v < 10 ? Caution : Unreliable, v, "%", ok, 10,
                    "the step was chosen for this world, " + (step.Step * 1e6).ToString("0.#", CultureInfo.InvariantCulture) + " µs: against " + (step.HalfStep * 1e6).ToString("0.#", CultureInfo.InvariantCulture)
                    + " µs the hardest load on a part differs by " + Pct(step.LoadRelative * 100) + " (" + (step.LoadObject ?? "none") + ") and positions by up to "
                    + (step.PositionM * 1000).ToString("0.###", CultureInfo.InvariantCulture) + " mm (" + (step.PositionObject ?? "?") + ")" + (step.Settled ? string.Empty : "; a finer step brings them no nearer"));
            }
            else checks["time_step"] = Comparison(r.StepCheck, "with half the step", "analysis.run {time_step_check: true}");
            checks["order"] = Comparison(r.OrderCheck, "with the mechanics solved first", "analysis.run {order_check: true}");

            // the energy the ledger could not explain, against all that flowed
            if (r.EnergyAccounts.Count == 0) checks["energy"] = Check(Skipped, double.NaN, "%", 1, 5, "no energy ledger in this run (no physics)");
            else
            {
                var worst = r.EnergyAccounts.OrderByDescending(a => Math.Abs(a.Unaccounted)).First();
                double flow = Math.Max(0.01, r.EnergySites.Sum(x => Math.Abs(x.Joules)));
                double share = Math.Abs(worst.Unaccounted) / flow * 100;
                checks["energy"] = Check(Grade(share, 1, 5), share, "%", 1, 5,
                    worst.Account + " holds " + worst.Unaccounted.ToString("0.####", CultureInfo.InvariantCulture) + " J the books cannot explain, " + Pct(share) + " of the "
                    + flow.ToString("0.###", CultureInfo.InvariantCulture) + " J that flowed");
            }

            // the deepest contact and the widest joint gap over the run, and the model limits the run went past
            double Peak(string name) => r.Channels.Find(name) is { } c ? c.ToArray().Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max() : double.NaN;
            double pen = Peak("scene/penetration"), drift = Peak("scene/joint_drift");
            var limits = r.Events.Where(e => e.Code == EventCodes.ModelLimit).ToList();
            if (!double.IsFinite(pen) && limits.Count == 0) checks["contacts"] = Check(Skipped, double.NaN, "mm", 1, 1, "no contacts recorded");
            else
            {
                double mm = Math.Max(double.IsFinite(pen) ? pen : 0, double.IsFinite(drift) ? drift : 0) * 1000;
                string status = limits.Count > 0 ? Unreliable : mm < 1 ? Fine : Caution;
                var c = Check(status, mm, "mm", 1, 1, limits.Count > 0
                    ? string.Join("; ", limits.Select(e => e.English.Length > 0 ? e.English : e.Message))
                    : mm < 1 ? "the contacts stayed under a millimetre in and the joints under a millimetre open"
                        : "a contact went " + mm.ToString("0.##", CultureInfo.InvariantCulture) + " mm in (or a joint as far open) for a moment, pushed out within the model's 0.2 s");
                c["penetration_m"] = J.N(pen);
                c["joint_drift_m"] = J.N(drift);
                checks["contacts"] = c;
            }

            // the circuit solver: steps it could not converge, a stop, a floating node
            bool circuit = r.Channels.Channels.Any(c => c.Name.StartsWith("dev/", StringComparison.Ordinal) || c.Name.StartsWith("node/", StringComparison.Ordinal));
            var failures = r.Events.Where(e => e.Code == EventCodes.SolverNotConverged || e.Code == EventCodes.SolverStopped || e.Code == EventCodes.CircuitFloating).ToList();
            if (!circuit && failures.Count == 0) checks["circuit"] = Check(Skipped, double.NaN, "", 1, 1, "no circuit in this run");
            else
            {
                string status = failures.Any(e => e.Code == EventCodes.SolverStopped) ? Unreliable : failures.Count > 0 ? Caution : Fine;
                checks["circuit"] = Check(status, failures.Count, "", 1, 1, failures.Count == 0 ? "every step converged"
                    : string.Join("; ", failures.GroupBy(e => e.Code).Select(g => g.Key + " × " + g.Count())));
            }

            // the stress against a finer mesh
            var meshed = r.Stress.Where(s => double.IsFinite(s.MeshChange)).ToList();
            if (r.Stress.Count == 0) checks["fem"] = Check(Skipped, double.NaN, "%", 5, 15, "no solved part");
            else if (meshed.Count == 0 && r.StepCheck is { Chosen: true })
                checks["fem"] = Check(Fine, double.NaN, "%", 5, 15, "no part works between a twentieth of its strength and its strength: a finer mesh would not change which parts hold");
            else if (meshed.Count == 0) checks["fem"] = Check(Skipped, double.NaN, "%", 5, 15, "not run: it solves the critical instant again on a finer mesh", "analysis.run {fem: {mesh_check: true}}");
            else
            {
                var worst = meshed.OrderByDescending(s => Math.Abs(s.MeshChange)).First();
                double v = Math.Abs(worst.MeshChange) * 100;
                checks["fem"] = Check(Grade(v, 5, 15), v, "%", 5, 15, worst.Name + "'s peak stress changes " + Pct(v) + " on a finer mesh" + (worst.MeshSettled ? string.Empty : " and does not settle with it: an inside corner without a round"));
            }

            // the air flow: settled forces and the grid's uncertainty
            var flows = r.AeroFrames.Count > 0 ? r.AeroFrames.ToList() : r.Aero != null ? new List<CfdResult> { r.Aero } : new List<CfdResult>();
            if (flows.Count == 0) checks["cfd"] = Check(Skipped, double.NaN, "%", 5, 15, "no air flow solved");
            else
            {
                int unsettled = flows.Count(f => !f.Converged);
                double gci = flows.Select(f => f.GridUncertainty).Where(double.IsFinite).Select(x => Math.Abs(x) * 100).DefaultIfEmpty(double.NaN).Max();
                string status = double.IsFinite(gci) ? Grade(gci, 5, 15) : Fine;
                if (unsettled > 0 && status == Fine) status = Caution;
                checks["cfd"] = Check(status, gci, "%", 5, 15, (unsettled > 0 ? unsettled + " of " + flows.Count + " flow frames did not settle (force still changing)" : "every flow frame settled")
                    + (double.IsFinite(gci) ? "; grid uncertainty of the drag " + Pct(gci) : "; no grid study (cfd {passes} with a grid check gives one)"));
            }

            // two short runs from the same seed, alike to the bit
            if (!J.Bool(p, "determinism", false))
                checks["determinism"] = Check(Skipped, double.NaN, "", 1, 1, "not run: it runs the world's start twice from the same seed", "analysis.reliability {determinism: true}");
            else
            {
                if (_analysisWorld == null) throw new ApiException(ApiException.Unsupported, "the determinism check needs the analysis.run of a world in this session", "unsupported", null);
                double seconds = J.Num(p, "determinism_s", 0.01, 10) ?? 0.2;
                string Digest()
                {
                    var settings = r.Settings.Clone();
                    settings.Duration = Math.Min(seconds, Math.Max(0.01, r.SimulatedSeconds));
                    settings.Stress = settings.Thermal = settings.Aero = settings.TimeStepCheck = settings.OrderCheck = false;
                    settings.UncertaintyRuns = 0;
                    var run = AnalysisRun.Run(_analysisWorld!.Clone(), settings);
                    using var ms = new MemoryStream();
                    run.Channels.Write(ms);
                    using var sha = SHA256.Create();
                    return BitConverter.ToString(sha.ComputeHash(ms.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
                }

                string a = Digest(), b = Digest();
                var c = Check(a == b ? Fine : Unreliable, a == b ? 0 : 1, "", 1, 1, a == b
                    ? "two runs of the first " + seconds.ToString("0.##", CultureInfo.InvariantCulture) + " s from the same seed recorded the same bits"
                    : "two runs from the same seed recorded different numbers: the result depends on more than the world and its seed");
                c["digest_a"] = a;
                c["digest_b"] = b;
                checks["determinism"] = c;
            }

            var graded = checks.Select(kv => (kv.Key, Status: (string)kv.Value!["status"]!, Note: (string)kv.Value!["note"]!)).ToList();
            int worstSeverity = graded.Where(g => g.Status != Skipped).Select(g => Severity(g.Status)).DefaultIfEmpty(0).Max();
            return new JsonObject
            {
                ["verdict"] = worstSeverity == 2 ? Unreliable : worstSeverity == 1 ? Caution : Fine,
                ["reasons"] = new JsonArray(graded.Where(g => g.Status == Caution || g.Status == Unreliable).OrderByDescending(g => Severity(g.Status))
                    .Select(g => (JsonNode)(g.Key + " (" + g.Status + "): " + g.Note)).ToArray()),
                ["skipped"] = new JsonArray(graded.Where(g => g.Status == Skipped).Select(g => (JsonNode)g.Key).ToArray()),
                ["checks"] = checks,
            };
        }
    }
}
