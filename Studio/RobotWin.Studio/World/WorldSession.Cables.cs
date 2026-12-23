using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    // [phys] Cables of a running world are physical ropes in its physics scene.
    public sealed partial class WorldSession
    {
        /// <summary>
        /// Rope points of a cable while simulating, where its part is drawn (null when stopped or without physics).
        /// [tel-duraklama] Paused, a frame draws the parts between their last two steps: the wire with them.
        /// </summary>
        public IReadOnlyList<Vec3>? CablePoints(WorldCable cable) =>
            State == SimState.Stopped ? null : Physics?.DrawnCablePoints(cable.Id);

        /// <summary>Whether each plug of a cable is still in its pin.</summary>
        public (bool A, bool B) PlugState(WorldCable cable) =>
            State == SimState.Stopped || Physics == null ? (true, true) : Physics.PlugState(cable.Id);
    }
}
