using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [makine-okuma] Which objects have a reading of their own besides the machines: propellers (<see cref="PropReadout"/>),
    /// fans (<see cref="FanReadout"/>), pumps (<see cref="PumpReadout"/>), magnets and cored coils
    /// (<see cref="MagneticPull"/>) and conductive tubes braking a magnet (<see cref="EddyState"/>), for the one list
    /// everything reads them from (<see cref="MachineQuantities"/>).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public IEnumerable<string> PropellerObjectIds => _props.Select(p => p.It.Object.Id).ToList();

        public IEnumerable<string> FanObjectIds => _fans.Select(f => f.ObjectId).ToList();

        public IEnumerable<string> PumpObjectIds => _pumps.Select(p => p.ObjectId).ToList();

        /// <summary>The magnets, and the coils with a core: an air coil pulls no steel.</summary>
        public IEnumerable<string> MagnetObjectIds =>
            _magnets == null ? Array.Empty<string>() : _magnets.Where(m => m.Permanent || m.Circuit != null).Select(m => m.Item.Object.Id).ToList();

        public IEnumerable<string> EddyTubeObjectIds => _tubes == null ? Array.Empty<string>() : _tubes.Select(t => t.Item.Object.Id).ToList();
    }
}
