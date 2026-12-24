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

        private HmiAlarm[] _panelAlarms = Array.Empty<HmiAlarm>();

        /// <summary>
        /// The alarms this run watches: its own copy of the world's. (It went through the world's list itself, which the designer's
        /// window changes meanwhile: an alarm added at the wrong moment ended the step in an error.)
        /// </summary>
        public IReadOnlyList<HmiAlarm> PanelAlarmsWatched => _panelAlarms;

        /// <summary>[panel-pencere] The panel's alarms from here on, what came of those that stay with them (<see cref="HmiAlarmMonitor.Follow"/>). From any thread.</summary>
        public void WatchPanelAlarms(IReadOnlyList<PanelAlarm> alarms)
        {
            lock (PanelAlarms.Gate)
            {
                if (_panelAlarms.Select(a => a.Told()).SequenceEqual(alarms)) return;
                var now = alarms.Select(HmiAlarm.From).ToArray();
                PanelAlarms.Follow(_panelAlarms, now);
                _panelAlarms = now;
            }
        }

        /// <summary>The PLC an alarm or a panel element is bound to: the one it names, the world's first when it names none (as <see cref="HmiCheck"/> reads it).</summary>
        public MachinePlc? PanelPlc(string plcId) => plcId.Length == 0 ? _plcs.FirstOrDefault() : PlcOf(plcId);

        private void WatchAlarms(MachinePlc plc, StProgram program)
        {
            if (_panelAlarms.Length == 0) return;
            lock (PanelAlarms.Gate)
                foreach (var a in _panelAlarms)
                    if (PanelPlc(a.Plc) == plc) PanelAlarms.Update(a, program.Read(a.Variable.Trim()), Scene.Time);
        }
    }
}
