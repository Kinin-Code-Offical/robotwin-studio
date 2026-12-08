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

        /// <summary>
        /// [hf-operator] Each state field has one writer, its owner, but for the named shared ones (each with its writers and
        /// why); every field an operator reads is written, added to or given from outside the step (the circuit); every law
        /// of physics writes or adds something; and what adds to the forces exchanges power in motion.
        /// </summary>
        [Fact]
        public void EachFieldHasOneWriterButTheNamedOnesAndEveryReadFieldIsGiven()
        {
            var ops = WorldPhysics.Operators;
            var shared = PhysicsOperator.SharedWrites.ToDictionary(s => s.Field);
            foreach (var op in ops)
                _out.WriteLine($"{op.Id,-16} reads {op.Reads}; writes {op.Writes}; adds {op.Adds}; ports {op.Ports}; property ports {op.PropertyPorts}");
            foreach (StateField f in Enum.GetValues(typeof(StateField)))
            {
                if (f == StateField.None) continue;
                var writers = ops.Where(o => (o.Writes & f) != 0).Select(o => o.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                if (shared.TryGetValue(f, out var s)) Assert.Equal(s.Writers.OrderBy(x => x, StringComparer.Ordinal), writers);
                else Assert.True(writers.Length <= 1, $"{f}: written by {string.Join(", ", writers)}");
                bool given = writers.Length > 0 || ops.Any(o => (o.Adds & f) != 0) || (PhysicsOperator.External & f) != 0;
                if (ops.Any(o => (o.Reads & f) != 0)) Assert.True(given, $"{f} is read but nothing gives it");
            }

            Assert.All(ops.Where(o => o.Kind == OperatorKind.Physics), o => Assert.True(o.Writes != StateField.None || o.Adds != StateField.None, o.Id));
            Assert.All(ops.Where(o => (o.Adds & StateField.Force) != 0), o => Assert.True((o.Ports & (EnergyPort.Translation | EnergyPort.Rotation)) != 0, o.Id));
            Assert.Equal(StateField.Temperature | StateField.Phase, ops.Single(o => o.Id == "thermal").Writes);
            Assert.Equal(StateField.Temperature, ops.Single(o => o.Id == "flex").PropertyPorts);   // its stiffness at its temperature
        }
    }
}
