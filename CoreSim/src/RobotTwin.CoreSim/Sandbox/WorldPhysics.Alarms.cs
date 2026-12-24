using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Industrial;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [panel-api] The operator panel's alarms as the run itself has them: checked once after every scan of the PLC they watch,
    /// with the values the scan left. An alarm that lasts one scan is on record however seldom anybody looks, and how fast the
    /// run goes changes nothing. (A window that asked every 100 ms missed those that came and went between two looks, and a run
    /// without a window had none.)
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>What came, what went and what the operator has seen of <see cref="WorldDocument.HmiAlarms"/>.</summary>
        public HmiAlarmMonitor PanelAlarms { get; } = new HmiAlarmMonitor();

        /// <summary>The alarms this run watches (its own copy of the world's when parts of the world are switched off).</summary>
        public IReadOnlyList<HmiAlarm> PanelAlarmsWatched => _world.HmiAlarms ?? (IReadOnlyList<HmiAlarm>)Array.Empty<HmiAlarm>();

        /// <summary>The PLC an alarm or a panel element is bound to: the one it names, the world's first when it names none (as <see cref="HmiCheck"/> reads it).</summary>
        public MachinePlc? PanelPlc(string plcId) => plcId.Length == 0 ? _plcs.FirstOrDefault() : PlcOf(plcId);

        private void WatchAlarms(MachinePlc plc, StProgram program)
        {
            if (_world.HmiAlarms is not { Count: > 0 } all) return;
            foreach (var a in all)
                if (PanelPlc(a.Plc) == plc) PanelAlarms.Update(a, program.Read(a.Variable.Trim()), Scene.Time);
        }
    }
}
