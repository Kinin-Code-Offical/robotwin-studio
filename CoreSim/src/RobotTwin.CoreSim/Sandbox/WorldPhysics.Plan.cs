using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-derleyici] The compiler's second slice: an operator with nothing to apply to in this world (no gas vessel, no
    /// flexible part, no bearing, no fan) is skipped. Each condition is exactly its step's own emptiness, so a skipped step
    /// is one that would have done nothing; the step's time it took (a list made, the parts looked through) is saved.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private readonly Func<bool>?[] _work = new Func<bool>?[PhysicsOperator.All.Count];
        private readonly long[] _opSkipped = new long[PhysicsOperator.All.Count];

        /// <summary>[hf-derleyici] Whether an operator has anything to apply to in this world now (one without a condition always has).</summary>
        public bool HasWork(PhysicsOperator op) => _work[op.Index]?.Invoke() ?? true;

        /// <summary>[hf-derleyici] How many times an operator's turn came with nothing to apply to, and it was skipped.</summary>
        public long SkippedOf(PhysicsOperator op) => _opSkipped[op.Index];

        /// <summary>An operator's turn: true to run it, false (counted) when it has nothing to apply to.</summary>
        private bool Due(PhysicsOperator op)
        {
            var work = _work[op.Index];
            if (work == null || work()) return true;
            _opSkipped[op.Index]++;
            return false;
        }

        /// <summary>The conditions, once the world is built: each the emptiness its step would find.</summary>
        private void BuildWork()
        {
            bool flex = false, flexInfo = false, hinges = false;
            foreach (var it in _items.Values)
            {
                flexInfo |= it.FlexInfo != null;
                flex |= it.FlexInfo != null && it.Flex != null && it.FlexLengths != null;
                hinges |= it.Hinges != null;
            }

            void On(PhysicsOperator op, Func<bool> f) => _work[op.Index] = f;
            On(PhysicsOperator.ReadyParts, () => _props.Count > 0 || _rollers.Count > 0);
            On(PhysicsOperator.Machines, () => !(_arms.Count == 0 && _conveyors.Count == 0 && _curtains.Count == 0 && _modbus.Count == 0 && _photos.Count == 0
                                                 && _limits.Count == 0 && _cylinders.Count == 0 && _plcs.Count == 0 && _compressors.Count == 0
                                                 && _hydraulicCylinders.Count == 0 && _hydraulicUnits.Count == 0));
            On(PhysicsOperator.Liquids, () => _liquids.Count > 0);
            On(PhysicsOperator.Cables, () => _cables.Count > 0);
            On(PhysicsOperator.Fans, () => _fans.Count > 0);
            On(PhysicsOperator.Launches, () => _pendingLaunches.Count > 0);
            On(PhysicsOperator.Wings, () => _wings.Count > 0);
            On(PhysicsOperator.Air3D, () => _airBoxes != null);
            On(PhysicsOperator.Gas, () => _vessels.Count > 0);
            On(PhysicsOperator.Lids, () => _headspaces.Count > 0);
            On(PhysicsOperator.Chutes, () => _chutes != null);
            On(PhysicsOperator.ConstantForces, () => _constantPushes != null);
            On(PhysicsOperator.TimedLoads, () => _timedLoads.Count > 0 || Pull != null);
            On(PhysicsOperator.Magnets, () => _magnets != null && _steel != null);
            On(PhysicsOperator.MagnetPairs, () => _fieldSources != null);
            On(PhysicsOperator.Coils, () => _magnets != null && _steel != null);
            On(PhysicsOperator.Induction, () => _coils != null || _tubes != null);
            On(PhysicsOperator.FlexSubstep, () => _flexOmega > 0);
            On(PhysicsOperator.Valves, () => _valves.Count > 0);
            On(PhysicsOperator.Pumps, () => _pumps.Count > 0);
            On(PhysicsOperator.Soak, () => _terrainRun != null && _liquids.Count > 0);
            On(PhysicsOperator.LiquidSections, () => _sections.Count > 0 && _liquids.Count > 0);
            On(PhysicsOperator.Waters, () => _waters.Count > 0);
            On(PhysicsOperator.Flex, () => flex);
            On(PhysicsOperator.Hinges, () => hinges);
            On(PhysicsOperator.Life, () => flexInfo || _props.Count > 0 || _boltLives.Count > 0 || _bushLives.Count > 0 || _gearLives.Count > 0
                                           || _linearLives.Count > 0 || _bearingLives.Count > 0);
            On(PhysicsOperator.Triggers, () => _triggers != null);
            On(PhysicsOperator.Field, () => _cables.Count > 0);
            On(PhysicsOperator.Cloths, () => _cloths.Count > 0);
        }

        /// <summary>[hf-derleyici] The operators with nothing to apply to in this world now.</summary>
        public IReadOnlyList<PhysicsOperator> IdleOperators
        {
            get
            {
                var idle = new List<PhysicsOperator>();
                foreach (var op in PhysicsOperator.All)
                    if (!HasWork(op)) idle.Add(op);
                return idle;
            }
        }
    }
}
