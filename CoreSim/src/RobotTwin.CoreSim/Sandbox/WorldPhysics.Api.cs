using System;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// [ai-rl-paralel] An object's mass as the run takes it (kg): every solid it is made of (a flexible body's pieces, a
        /// shell's walls), its own mass or the one its material and shape give; NaN when the object is not in the run.
        /// </summary>
        public double ObjectMass(string objectId) =>
            _items.TryGetValue(objectId, out var it) ? SolidsOf(it).Sum(b => Math.Max(0, b.OwnMass)) : double.NaN;
    }
}
