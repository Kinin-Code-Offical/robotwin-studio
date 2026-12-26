using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [hf-guvenilirlik] Each result of the last analysis by itself: the method it comes from, how far it was seen to move in this run,
    /// what that method was checked against, and from those one class. What was not measured is said to be so; nothing is estimated.
    /// Only for the API: the app shows no class.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>The classes, the best first; a result has the worst that holds for it.</summary>
        internal static readonly (string Name, string Meaning)[] TrustClasses =
        {
            ("verified", "it converged in this run, and its method was checked against theory, a measurement or another program (validated)"),
            ("converged", "it converged in this run; its method has no such check"),
            ("unchecked", "its convergence was not looked at in this run: enable says what does"),
            ("unsettled", "a finer step, mesh or grid still moves it by uncertainty"),
            ("out_of_range", "the run went past the range a model was checked in"),
            ("unsupported", "something the engine does not compute decides it"),
            ("unstable", "its solver did not converge or stopped, or energy was lost"),
        };

        private static int ClassRank(string name) => Array.FindIndex(TrustClasses, c => c.Name == name);

        /// <summary>One kind of result: where it comes from and what bounds it.</summary>
        private sealed class ResultKind
        {
            public string Name = string.Empty, Solver = string.Empty;
            public string[] Operators = Array.Empty<string>(), Rows = Array.Empty<string>(), Ranges = Array.Empty<string>();
        }

        private static readonly ResultKind[] ResultKinds =
        {
            new ResultKind { Name = "motion", Solver = "rigid bodies: contacts, joints and friction as impulses, substep by substep", Operators = new[] { "bodies", "joint-drives", "actuators" },
                Rows = new[] { "mech", "mom", "fric", "rest", "scale", "step", "asm", "limit" }, Ranges = new[] { "contact_depth", "joint_gap", "step" } },
            new ResultKind { Name = "loads", Solver = "the impulses of the contacts and joints over each step; a blow by Hertz's contact", Operators = new[] { "bodies", "impacts" },
                Rows = new[] { "mech", "rest", "fracture" }, Ranges = new[] { "contact_depth", "joint_gap", "step" } },
            new ResultKind { Name = "flexible_bodies", Solver = "pieces on elastic-plastic springs solved as one system", Operators = new[] { "flex", "flex-substep", "hinges", "cloths" },
                Rows = new[] { "flex", "hinge", "cloth", "shell", "region" }, Ranges = new[] { "strain", "plate", "step" } },
            new ResultKind { Name = "stress", Solver = "quadratic tetrahedra or beams, one part at a time under the loads it had", Operators = new[] { "bodies" },
                Rows = new[] { "fem", "mat", "an", "cmp" }, Ranges = new[] { "contact_depth", "joint_gap" } },
            new ResultKind { Name = "fracture", Solver = "each section's load against its strength and the energy a break takes", Operators = new[] { "bodies" },
                Rows = new[] { "fracture" }, Ranges = new[] { "contact_depth" } },
            new ResultKind { Name = "temperature", Solver = "a network of the parts, their cells, the liquids and the room, implicit", Operators = new[] { "thermal" },
                Rows = new[] { "heat", "isi" }, Ranges = new[] { "table", "biot" } },
            new ResultKind { Name = "circuit", Solver = "modified nodal analysis, Newton's iteration, steps by their own error", Operators = new[] { "feedback", "switches", "coils" },
                Rows = new[] { "el", "em" }, Ranges = new[] { "self" } },
            new ResultKind { Name = "drag_and_lift", Solver = "drag by each shape's area, wings by their sections' data", Operators = new[] { "bodies", "wings" },
                Rows = new[] { "aero", "avl" }, Ranges = new[] { "mach", "reynolds" } },
            new ResultKind { Name = "air_flow", Solver = "lattice Boltzmann", Operators = Array.Empty<string>(), Rows = new[] { "cfd", "air3d" }, Ranges = new[] { "mach" } },
            new ResultKind { Name = "liquids", Solver = "divergence-free smoothed particles", Operators = new[] { "liquids", "waters", "soak" },
                Rows = new[] { "liq", "liquid", "water", "film", "pipe" }, Ranges = new[] { "liquid", "across", "spacing" } },
            new ResultKind { Name = "vapour_and_gas", Solver = "evaporation, condensation and vessels' gas by their own laws", Operators = new[] { "gas", "thermal", "lids" },
                Rows = new[] { "vap", "gas" }, Ranges = new[] { "table" } },
            new ResultKind { Name = "hydraulics", Solver = "oil through valves and cylinders by pressure and flow", Operators = new[] { "machines" }, Rows = new[] { "hyd" } },
            new ResultKind { Name = "magnets", Solver = "magnets as sheets of charge, the field integrated over them", Operators = new[] { "magnets", "magnet-pairs", "induction" },
                Rows = new[] { "mag", "em" } },
            new ResultKind { Name = "cables", Solver = "ropes of segments with tension, bending and wear", Operators = new[] { "cables" }, Rows = new[] { "cable" }, Ranges = new[] { "self" } },
        };

        private void AddTrustMethods()
        {
            Add("validation.list", "{subject?: the ids' first part (mech, fem, heat, cfd …), search?, id?} → [{id, subject, section, quantity, theory, simulation, error, relative, tolerance, deviation_pct}] — what the engine's methods were checked against (the validation page)", p =>
            {
                string? subject = J.Str(p, "subject"), search = J.Str(p, "search"), id = J.Str(p, "id");
                if (subject != null && !ValidationTable.Rows.Any(r => Subject(r.Id) == subject))
                    throw ApiException.UnknownName("subject", subject, ValidationTable.Rows.Select(r => Subject(r.Id)).Distinct().ToArray(), "subject", "invalid_param");
                if (id != null && ValidationTable.Rows.All(r => r.Id != id)) throw ApiException.Missing("row", id, ValidationTable.Rows.Select(r => r.Id));
                return new JsonArray(ValidationTable.Rows.Where(r => (subject == null || Subject(r.Id) == subject) && (id == null || r.Id == id)
                        && (search == null || (r.Id + " " + r.Section + " " + r.Quantity).Contains(search, StringComparison.OrdinalIgnoreCase)))
                    .Select(r => (JsonNode?)RowJson(r)).ToArray());
            });
            Add("analysis.trust", "{results?[]} → {classes:{name: meaning}, results:[{result, class, why, method:{solver, operators[]}, uncertainty?:{value, unit, of}, validated:{rows, worst?, ids[]}, enable?}]} — each result of the last analysis: where it comes from, how far it moves, what its method was checked against (validation.list), the classes best first", Trust);
        }

        private static string Subject(string id) => id.IndexOf('.') is var cut && cut > 0 ? id.Substring(0, cut) : id;

        private static JsonObject RowJson(ValidationTable.Row r)
        {
            var o = new JsonObject { ["id"] = r.Id, ["subject"] = Subject(r.Id), ["section"] = r.Section, ["quantity"] = r.Quantity };
            foreach (var kv in r.Cells) o[kv.Key] = kv.Value;
            if (double.IsFinite(r.Deviation)) o["deviation_pct"] = J.N(r.Deviation);
            return o;
        }

        private JsonNode Trust(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            var asked = J.Get(p, "results") is JsonArray a ? a.Select(x => x?.GetValue<string>() ?? string.Empty).ToList() : null;
            foreach (string name in asked ?? new List<string>())
                if (ResultKinds.All(k => k.Name != name)) throw ApiException.UnknownName("result", name, ResultKinds.Select(k => k.Name).ToArray(), "results", "invalid_param");
            var classes = new JsonObject();
            foreach (var (name, meaning) in TrustClasses) classes[name] = meaning;
            var results = new JsonArray();
            foreach (var kind in ResultKinds)
                if ((asked == null || asked.Contains(kind.Name)) && Has(r, kind.Name)) results.Add(TrustOf(r, kind));
            return new JsonObject { ["classes"] = classes, ["results"] = results };
        }

        private bool Any(Func<WorldObject, bool> what) => _analysisWorld?.Objects.Any(what) == true;

        /// <summary>Whether a recording holds such a result.</summary>
        private bool Has(AnalysisResult r, string result) => result switch
        {
            "motion" or "loads" => r.Channels.Channels.Any(c => c.Name.StartsWith("body/", StringComparison.Ordinal)),
            "flexible_bodies" => Any(o => WorldPhysics.IsFlexible(o) || WorldPhysics.IsCloth(o)),
            "stress" => r.Stress.Count > 0,
            "fracture" => _analysisWorld?.Environment.Fracture == true,
            "temperature" => r.Thermal.Count > 0,
            "circuit" => r.Channels.Channels.Any(c => c.Name.StartsWith("dev/", StringComparison.Ordinal) || c.Name.StartsWith("node/", StringComparison.Ordinal)),
            "drag_and_lift" => Any(o => !o.IsStatic) && _analysisWorld!.Sdk.Aero.Drag,
            "air_flow" => r.Aero != null || r.AeroFrames.Count > 0,
            "liquids" => r.Liquids.Count > 0,
            "vapour_and_gas" => Any(o => o.Parameters.Keys.Any(k => k.StartsWith("gas", StringComparison.Ordinal))) || r.Liquids.Count > 0 && r.Thermal.Count > 0,
            "hydraulics" => Any(o => o.PartId is RobotTwin.CoreSim.Design.CellParts.HydraulicCylinderId or RobotTwin.CoreSim.Design.CellParts.HydraulicUnitId),
            "magnets" => Any(o => o.Parameters.ContainsKey(WorldPhysics.MagnetKey)),
            "cables" => _analysisWorld?.Cables.Count > 0,
            _ => false,
        };

        private JsonObject TrustOf(AnalysisResult r, ResultKind kind)
        {
            string at = "unchecked";
            string why = "the run was not compared with a finer one";
            string? enable = "analysis.run {accuracy: auto} (or time_step_check: true)";
            (double Value, string Unit, string Of)? moves = null;

            // how far it moved against a finer run
            void Moved(double value, string unit, string of, double settled, bool chosen = true)
            {
                moves = (value, unit, of);
                enable = null;
                (at, why) = value <= settled && chosen ? ("converged", of) : ("unsettled", of);
            }

            string Number(double v, string format = "0.###") => v.ToString(format, CultureInfo.InvariantCulture);
            if (r.StepCheck is { } step)
            {
                if (step.Chosen && kind.Name is "motion" or "cables" or "drag_and_lift")
                    Moved(step.PositionM * 1000, "mm", "the farthest any object's position moves with half the step (" + (step.PositionObject ?? "?") + ")", double.PositiveInfinity, step.Settled || step.PositionShare <= 1);
                else if (step.Chosen && kind.Name is "loads" or "stress" or "fracture" or "flexible_bodies" or "liquids")
                    Moved(step.LoadRelative * 100, "%", "the most a part's hardest load moves with half the step (" + (step.LoadObject ?? "none") + ")", AnalysisRun.AutoLoad * 100, step.Settled || step.LoadRelative <= AnalysisRun.AutoLoad);
                else if (!step.Chosen)
                    Moved(step.WorstRelative * 100, "%", "the most any recorded quantity moves with half the step (" + (step.WorstChannel ?? "?") + "), of its range", 2);
            }

            switch (kind.Name)
            {
                case "stress":
                {
                    // a part's own mesh besides the loads it was given
                    var meshed = r.Stress.Where(s => double.IsFinite(s.MeshChange)).OrderByDescending(s => Math.Abs(s.MeshChange)).FirstOrDefault();
                    if (meshed != null)
                    {
                        double loads = moves?.Value ?? 0, mesh = Math.Abs(meshed.MeshChange) * 100;
                        bool known = moves != null;
                        Moved(Math.Max(loads, mesh), "%", mesh >= loads ? "the most a part's peak stress moves on a finer mesh (" + meshed.Name + ")" : moves!.Value.Of, 5, meshed.MeshSettled);
                        if (!known && at == "converged") (at, why, enable) = ("unchecked", "the mesh settled, but the loads it was solved under were not compared with a finer run", "analysis.run {accuracy: auto} (or time_step_check: true)");
                    }
                    else if (at == "converged" && r.StepCheck is not { Chosen: true })
                        (at, why, enable) = ("unchecked", "the loads settled, the mesh was not refined", "analysis.run {fem: {mesh_check: true}}");
                    break;
                }

                case "air_flow":
                {
                    var flows = r.AeroFrames.Count > 0 ? r.AeroFrames.ToList() : new List<CfdResult> { r.Aero! };
                    double grid = flows.Select(f => f.GridUncertainty).Where(double.IsFinite).Select(x => Math.Abs(x) * 100).DefaultIfEmpty(double.NaN).Max();
                    moves = null;
                    if (flows.Any(f => !f.Converged)) (at, why, enable) = ("unsettled", flows.Count(f => !f.Converged) + " of " + flows.Count + " flow frames were still changing", null);
                    else if (double.IsFinite(grid)) Moved(grid, "%", "the drag's grid uncertainty", 5);
                    else (at, why, enable) = ("unchecked", "the forces settled; no finer grid was solved", "analysis.run {cfd: {passes: 2}}");
                    break;
                }

                case "circuit":
                {
                    var failed = r.Events.Where(e => e.Code is EventCodes.SolverNotConverged or EventCodes.SolverStopped).ToList();
                    if (failed.Count > 0) (at, why, enable, moves) = ("unstable", failed.Count + " steps did not converge (" + failed[0].Code + ", first at " + Number(failed[0].Time) + " s)", null, null);
                    else (at, why, enable, moves) = ("converged", "every step converged within its own error limit", null, null);
                    break;
                }
            }

            void Worse(string name, string because)
            {
                if (ClassRank(name) <= ClassRank(at)) return;
                (at, why, enable) = (name, because, null);
            }

            // past a model's range
            var past = r.Events.Where(e => e.Code == EventCodes.ModelLimit && (e.Data == null || kind.Ranges.Any(e.Data.ContainsKey))).ToList();
            if (past.Count > 0 && (kind.Ranges.Length > 0 || past.Any(e => e.Data == null))) Worse("out_of_range", past[0].English.Length > 0 ? past[0].English : past[0].Message);
            if (kind.Name is "motion" or "loads" or "stress" && _analysisWorld?.Environment.Fracture != true
                && r.Stress.FirstOrDefault(s => s.Frames.Count > 0 && s.Yield > 0 && s.Frames.Max(f => s.Brittle ? f.Split * s.Yield : f.MaxVonMises) > s.Yield) is { } over)
                Worse("out_of_range", over.Name + " is past " + (over.Brittle ? "what it bears" : "its yield strength") + ", and the run goes on with it whole and unbent (environment.fracture lets parts break)");

            // what the engine does not compute
            if (kind.Name == "liquids" && Mixed() is { } pair) Worse("unsupported", pair + " can meet: they push each other, but one does not dissolve in the other");

            // the books
            if (kind.Name is "motion" or "loads" && r.EnergyAccounts.Count > 0)
            {
                var worst = r.EnergyAccounts.OrderByDescending(x => Math.Abs(x.Unaccounted)).First();
                double share = Math.Abs(worst.Unaccounted) / Math.Max(0.01, r.EnergySites.Sum(x => Math.Abs(x.Joules))) * 100;
                if (share > 5) Worse("unstable", Number(share) + " % of the energy that flowed is not explained (" + worst.Account + ")");
            }

            // what the method was checked against
            var rows = ValidationTable.Rows.Where(x => kind.Rows.Contains(Subject(x.Id))).ToList();
            if (at == "converged" && rows.Count > 0) at = "verified";
            var validated = new JsonObject { ["rows"] = rows.Count };
            if (rows.Where(x => double.IsFinite(x.Deviation)).OrderByDescending(x => x.Deviation).FirstOrDefault() is { } farthest) validated["worst"] = RowJson(farthest);
            validated["ids"] = new JsonArray(rows.Select(x => (JsonNode?)x.Id).ToArray());
            var o = new JsonObject
            {
                ["result"] = kind.Name, ["class"] = at, ["why"] = why,
                ["method"] = new JsonObject { ["solver"] = kind.Solver, ["operators"] = new JsonArray(kind.Operators.Select(x => (JsonNode?)x).ToArray()) },
            };
            if (moves is { } m && double.IsFinite(m.Value)) o["uncertainty"] = new JsonObject { ["value"] = J.N(m.Value), ["unit"] = m.Unit, ["of"] = m.Of };
            o["validated"] = validated;
            if (enable != null) o["enable"] = enable;
            return o;
        }

        /// <summary>Two liquids of different kinds that would dissolve in each other, standing within five centimetres of each other across; null when there are none.</summary>
        private string? Mixed()
        {
            var liquids = _analysisWorld?.Objects.Where(WorldPhysics.IsLiquid).ToList() ?? new List<WorldObject>();
            for (int i = 0; i < liquids.Count; i++)
                for (int k = i + 1; k < liquids.Count; k++)
                {
                    var (x, y) = (liquids[i], liquids[k]);
                    LiquidKind a = LiquidKind.Find(x.Parameters["liquid"]), b = LiquidKind.Find(y.Parameters["liquid"]);
                    if (a == b || LiquidKind.TensionBetween(a, b) > 0) continue;   // the same, or two that stay apart
                    if (WorldPhysics.MayMeet(x, y)) return x.Name + " and " + y.Name;
                }

            return null;
        }
    }
}
