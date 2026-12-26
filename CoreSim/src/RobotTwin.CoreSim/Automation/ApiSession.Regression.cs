using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [regresyon-uret] A test that brings a failed run back: its world with the run's factor levels set in it (world.rwworld),
    /// an experiment of one run with the run's seed and the same metrics and acceptance (experiment.json, as experiment.run
    /// reads it), and a pytest file that runs it through the headless server and asserts it passes. It fails while the fault is
    /// there and passes once the world is fixed.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddRegressionMethods()
        {
            Add("experiment.regression", "{run_id? (default: the last experiment), run? (the run's number among them, 1-based; default the first failed), out (a folder)} → {files[], run{combination, seed, levels{}, missed?, error?}, reproduces} — a regression test for a failed run: its world with the run's levels, an experiment of that one run with the same metrics, and a pytest that runs it", Regression);
        }

        private JsonNode Regression(JsonObject? p)
        {
            string? id = J.Str(p, "run_id") ?? _experimentRuns.Keys.LastOrDefault(k => string.Equals(k, _lastRun, StringComparison.OrdinalIgnoreCase)) ?? _experimentRuns.Keys.LastOrDefault();
            if (id == null) throw new ApiException(ApiException.NotLoaded, "no experiment yet: experiment.run first", "unknown_experiment");
            if (!_experimentRuns.TryGetValue(id, out var kept)) throw ApiException.Missing("experiment", id, _experimentRuns.Keys);
            var r = kept.Result;
            bool Failed(ExperimentResult.Run x) => x.Error.Length > 0 || x.Accepted == false;
            ExperimentResult.Run run;
            if (J.Num(p, "run", 1, 1_000_000) is double k)
            {
                int i = (int)k - 1;
                if (i >= r.Runs.Count) throw ApiException.BadParam("run", "one of 1 … " + r.Runs.Count);
                run = r.Runs[i];
            }
            else run = r.Runs.FirstOrDefault(Failed) ?? throw new ApiException(ApiException.NotFound, "every run of the experiment passed: name one with run", "no_failed_run", "run");

            string folder = SafePath(J.ReqStr(p, "out"));
            Directory.CreateDirectory(folder);
            var world = kept.World.Clone();
            var original = _runSpecs.TryGetValue(id, out var s) ? s : r.Spec;
            for (int f = 0; f < original.Factors.Count && f < run.Levels.Length; f++) ExperimentRunner.Apply(world, original.Factors[f].Target, run.Levels[f]);
            string worldPath = Path.Combine(folder, "world.rwworld");
            world.CarryParts(_host.Library);
            world.Save(worldPath);   // the app's own world file: it opens there too

            var spec = ExperimentSpec.FromJson(original.ToJson());
            spec.Name = "regression: " + (string.IsNullOrWhiteSpace(original.Name) ? "experiment" : original.Name) + ", run " + (r.Runs.IndexOf(run) + 1);
            spec.Factors.Clear();
            spec.Sampling = "grid";
            spec.Repeats = 1;
            spec.Seed = run.Seed;   // the run's own seed: repeat 0 of the new experiment
            spec.WorldFile = "world.rwworld";
            spec.Provenance = null;
            string specPath = Path.Combine(folder, "experiment.json");
            File.WriteAllText(specPath, spec.ToJson());

            var levels = new JsonObject();
            for (int f = 0; f < r.Factors.Count && f < run.Levels.Length; f++) levels[r.Factors[f]] = run.Levels[f];
            string why = run.Error.Length > 0 ? run.Error : run.Missed;
            var py = new StringBuilder();
            py.Append("\"\"\"Regression test made by experiment.regression: run ").Append(r.Runs.IndexOf(run) + 1).Append(" of '").Append(original.Name.Replace("'", "")).Append("' failed");
            if (why.Length > 0) py.Append(" (").Append(why.Replace("\"", "'").Replace("\n", " ")).Append(')');
            py.Append(".\nIt runs the same world with the same seed and the same acceptance; it passes once the fault is fixed.\n\"\"\"\n");
            py.Append("import os\n\nfrom robotwin import launch\n\nHERE = os.path.dirname(os.path.abspath(__file__))\n\n\n");
            py.Append("def test_regression():\n");
            py.Append("    with launch(world=os.path.join(HERE, \"world.rwworld\"), firmware=").Append(spec.Firmware ? "True" : "False").Append(") as server:\n");
            py.Append("        result = server.client().call(\"experiment.run\", file=os.path.join(HERE, \"experiment.json\"))\n");
            py.Append("    assert result[\"passed\"], result\n");
            string pyPath = Path.Combine(folder, "test_regression.py");
            File.WriteAllText(pyPath, py.ToString());

            var runJson = new JsonObject { ["combination"] = run.Combination + 1, ["seed"] = run.Seed, ["levels"] = levels };
            if (run.Missed.Length > 0) runJson["missed"] = run.Missed;
            if (run.Error.Length > 0) runJson["error"] = run.Error;
            return new JsonObject
            {
                ["files"] = new JsonArray((JsonNode)worldPath, specPath, pyPath),
                ["run"] = runJson,
                ["reproduces"] = Failed(run)
            };
        }
    }
}
