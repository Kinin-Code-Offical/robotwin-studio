using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[sivi-kesit-sayimi] A disc anywhere and what of one liquid has gone through it along its normal (kg), what came back taken off.</summary>
    public sealed class LiquidGate
    {
        public LiquidGate(Vec3 centre, Vec3 normal, double radius) => (Centre, Normal, Radius) = (centre, normal, radius);

        public Vec3 Centre { get; }
        public Vec3 Normal { get; }
        public double Radius { get; }

        /// <summary>All of it so far (kg).</summary>
        public double Crossed { get; internal set; }

        /// <summary>What went through since this was last asked (kg).</summary>
        public double Take()
        {
            double since = Crossed - _taken;
            _taken = Crossed;
            return since;
        }

        private double _taken;
    }

    public sealed partial class LiquidBody
    {
        private readonly List<LiquidGate> _gates = new List<LiquidGate>();

        /// <summary>Counts what crosses a disc from now on.</summary>
        public void Watch(LiquidGate gate) => _gates.Add(gate);

        public void Unwatch(LiquidGate gate) => _gates.Remove(gate);

        /// <summary>
        /// [sivi-kesit-sayimi] Each substep from where every particle stood to where it stands: the next one begins there, so none goes through twice or
        /// unseen. Reckoned back from its last speed, which the substep's end had changed, a whole layer of a tap's stream was counted twice.
        /// </summary>
        private void PassGates(LiquidBody of, int n, int only)
        {
            foreach (var gate in of._gates)
            {
                Vec3 c = gate.Centre, d = gate.Normal;
                int net = 0;
                for (int i = 0; i < n; i++)
                {
                    if (only >= 0 && _of[i] != only) continue;
                    int k = 3 * i;
                    double before = (_x[k] - c.X) * d.X + (_x[k + 1] - c.Y) * d.Y + (_x[k + 2] - c.Z) * d.Z;
                    double after = (_p[k] - c.X) * d.X + (_p[k + 1] - c.Y) * d.Y + (_p[k + 2] - c.Z) * d.Z;
                    if ((before < 0) == (after < 0)) continue;
                    double t = before / (before - after);
                    var at = new Vec3(_x[k] + t * (_p[k] - _x[k]), _x[k + 1] + t * (_p[k + 1] - _x[k + 1]), _x[k + 2] + t * (_p[k + 2] - _x[k + 2])) - c;
                    if (at.LengthSquared <= gate.Radius * gate.Radius) net += after < 0 ? -1 : 1;
                }

                gate.Crossed += net * of.Mass;
            }
        }
    }
}
