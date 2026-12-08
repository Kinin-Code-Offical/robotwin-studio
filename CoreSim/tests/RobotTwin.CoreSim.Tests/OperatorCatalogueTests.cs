using System;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-operator] The world's step as a catalogue of operators: the catalogue is the step's own order (every step runs them
    /// one after another as it lists them), an operator of every step runs once a step, the ultrasonic rangers once every five,
    /// and the operators' measured costs add up to the step's own time.
    /// </summary>
    public class OperatorCatalogueTests
    {
        private readonly ITestOutputHelper _out;

        public OperatorCatalogueTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheCatalogueIsTheStepsOwnOrderAndItsCostsAddUpToTheStep()
        {
            var ops = WorldPhysics.Operators;
            Assert.Equal(ops.Count, ops.Select(o => o.Id).Distinct().Count());
            for (int i = 0; i < ops.Count; i++) Assert.Equal(i, ops[i].Index);

            var w = new WorldDocument();
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.2 }, "PLA");
            w.AddBody("cylinder", 0.03, 0.03, 0.06, new WorldPose { X = 0.1, Z = 0.1 }, "ÇELİK");
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            const int steps = 503;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < steps; i++) p.Advance(p.Step, null);
            double wall = watch.Elapsed.TotalSeconds;

            var costs = p.OperatorCosts;
            double sum = costs.Sum(c => c.Seconds);
            foreach (var c in costs.OrderByDescending(c => c.Seconds).Take(8))
                _out.WriteLine($"{c.Operator.Id,-16} {c.Calls,5} calls  {c.Seconds * 1e6 / Math.Max(1, c.Calls),8:F2} µs a call  {c.Bytes / Math.Max(1, c.Calls),7} B a call");
            _out.WriteLine($"{steps} steps: operators {sum * 1000:F2} ms of {wall * 1000:F2} ms around Advance");

            Assert.True(p.OperatorOrderKept);
            foreach (var op in ops.Where(o => o.TimeScale == OperatorTimeScale.EveryStep)) Assert.Equal(steps, p.CostOf(op).Calls);
            Assert.Equal(steps / 5, p.CostOf(ops.Single(o => o.Id == "ranging")).Calls);
            Assert.All(costs, c => Assert.True(c.Calls <= steps && c.Seconds >= 0));
            Assert.InRange(sum, 0.5 * wall, wall);
        }
    }
}
