using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-operator] The world's step as its operators: the catalogue in the order <see cref="Advance"/> runs them, each one's
    /// cost measured where it ends (a mark after its call), and whether every step ran them in that order.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>[hf-operator] Every operator of the world's step, in the order it runs them.</summary>
        public static IReadOnlyList<PhysicsOperator> Operators => PhysicsOperator.All;

        private readonly long[] _opCalls = new long[PhysicsOperator.All.Count];
        private readonly double[] _opSeconds = new double[PhysicsOperator.All.Count];
        private readonly long[] _opBytes = new long[PhysicsOperator.All.Count];
        private long _opStamp, _opAllocated;
        private int _opLast = -1;

        /// <summary>[hf-operator] Whether every step so far ran its operators in the catalogue's order (each after the one before it).</summary>
        public bool OperatorOrderKept { get; private set; } = true;

        /// <summary>[hf-operator] What an operator cost in this world since it was built.</summary>
        public OperatorCost CostOf(PhysicsOperator op) => new OperatorCost(op, _opCalls[op.Index], _opSeconds[op.Index], _opBytes[op.Index]);

        /// <summary>[hf-operator] Every operator's cost in this world, in the step's order.</summary>
        public IReadOnlyList<OperatorCost> OperatorCosts
        {
            get
            {
                var all = new OperatorCost[_opCalls.Length];
                foreach (var op in PhysicsOperator.All) all[op.Index] = CostOf(op);
                return all;
            }
        }

        /// <summary>A step's operators start: the first one's cost from here.</summary>
        private void StartOperators()
        {
            _opStamp = Stopwatch.GetTimestamp();
            _opAllocated = GC.GetAllocatedBytesForCurrentThread();
            _opLast = -1;
        }

        /// <summary>An operator ends: its cost since the last mark, and whether it came after the one before it.</summary>
        private void Mark(PhysicsOperator op)
        {
            long now = Stopwatch.GetTimestamp(), allocated = GC.GetAllocatedBytesForCurrentThread();
            int i = op.Index;
            _opCalls[i]++;
            _opSeconds[i] += (now - _opStamp) / (double)Stopwatch.Frequency;
            _opBytes[i] += allocated - _opAllocated;
            if (i <= _opLast) OperatorOrderKept = false;
            _opLast = i;
            _opStamp = now;
            _opAllocated = allocated;
        }
    }
}
