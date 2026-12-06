using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tasarim-optimizasyon-2] NSGA-II on ZDT1, whose Pareto front is known (f₂ = 1 − √f₁): the final population lies on it
    /// and spreads along it. Through the API on a small world: a choice among values comes back by its value, a robust search
    /// runs each trial against its tolerances, a low-fidelity screen leaves its short runs out of the result, and the
    /// variables' sensitivities are given.
    /// </summary>
    public sealed class Nsga2Tests
    {
        private readonly ITestOutputHelper _out;

        public Nsga2Tests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheZdt1FrontIsFound()
        {
            var spec = new OptimizeSpec { Population = 40, Seed = 3 };
            for (int i = 0; i < 6; i++) spec.Variables.Add(new OptimizeVariable { Target = "x" + i, Min = 0, Max = 1 });
            var objectives = new List<OptimizeObjective> { new OptimizeObjective { Metric = "f1", Goal = "min" }, new OptimizeObjective { Metric = "f2", Goal = "min" } };
            var result = new OptimizeResult();
            OptimizeResult.Trial Evaluate(double[] u, int g, bool low)
            {
                double f1 = u[0], gg = 1 + 9 * u.Skip(1).Average(), f2 = gg * (1 - Math.Sqrt(f1 / gg));
                var t = new OptimizeResult.Trial { Index = result.Trials.Count + 1, Generation = g, X = (double[])u.Clone(), Objectives = new[] { f1, f2 }, Feasible = true, Values = new[] { f1, f2 } };
                result.Trials.Add(t);
                return t;
            }

            ExperimentOptimizer.Nsga2(spec, new Random(3), 6000, Evaluate, objectives, result, () => { });
            var last = result.Trials.Where(t => t.Generation >= result.Generations - 1).ToList();
            var front = ExperimentOptimizer.ParetoFront(last.Select(t => t.Objectives).ToList()).Select(i => last[i]).ToList();
            double gap = front.Average(t => Math.Abs(t.Objectives[1] - (1 - Math.Sqrt(t.Objectives[0]))));
            _out.WriteLine($"{result.Generations} generations, {front.Count} on the front, mean gap {gap:0.0000}");
            Assert.True(gap < 0.02, "on the known front: " + gap);
            Assert.True(front.Min(t => t.Objectives[0]) < 0.1 && front.Max(t => t.Objectives[0]) > 0.9, "and along all of it");
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ChoicesToleranceAndScreeningOnAWorld()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.3]}]}");
            var r = Ok(s, "experiment.optimize", "{\"spec\":{\"name\":\"drop\",\"duration\":0.3,\"firmware\":false,\"method\":\"nsga2\",\"population\":8,\"budget\":40,"
                + "\"variables\":[{\"target\":\"Kutu.z\",\"min\":0.05,\"max\":0.4},{\"target\":\"environment.Gravity\",\"choices\":[\"1.62\",\"9.81\"]}],"
                + "\"metrics\":[{\"name\":\"fast\",\"source\":\"Kutu.speed\",\"reduce\":\"max\"},{\"name\":\"low\",\"source\":\"Kutu.z\",\"reduce\":\"final\"}],"
                + "\"objectives\":[{\"metric\":\"fast\",\"goal\":\"min\"},{\"metric\":\"low\",\"goal\":\"min\"}],"
                + "\"robust\":{\"runs\":2,\"tolerances\":{\"Kutu.z\":0.01}},\"fidelity\":{\"duration\":0.1,\"keep\":0.5}}}");
            _out.WriteLine(r["pareto"]!.ToJsonString());
            Assert.Equal("nsga2", (string)r["method"]!);
            Assert.NotEmpty((JsonArray)r["pareto"]!);
            var gravities = ((JsonArray)r["trials"]!).Select(t => t!["levels"]!["environment.Gravity"]!.ToJsonString()).Distinct().ToList();
            Assert.All(gravities, g => Assert.Contains(g, new[] { "\"1.62\"", "\"9.81\"" }));   // a choice by its value
            Assert.Contains((JsonArray)r["trials"]!, t => (string)t!["fidelity"]! == "low");   // the screen's short runs
            Assert.All((JsonArray)r["pareto"]!, t => Assert.Equal("high", (string)t!["fidelity"]!));   // not a result
            Assert.NotEmpty((JsonArray)r["sensitivity"]!);
        }
    }
}
