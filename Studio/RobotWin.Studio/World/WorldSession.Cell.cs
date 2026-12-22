using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Analog;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [arm] Robot cell messages (program start/stop, safety stops, faults, vacuum losses,
    /// pallet changes) into the world log. WorldSession.cs only calls <see cref="DrainCellMessages"/>.
    /// </summary>
    public sealed partial class WorldSession
    {
        private int _cellLogged;

        private void DrainCellMessages()
        {
            if (Physics == null) return;
            if (Log.Count == 0) _cellLogged = 0;
            foreach (var message in Physics.DrainMachineMessages())
            {
                var (time, objectId, text, fault) = message;
                // Repeating notices (pallet changes, curtain clear) are capped; faults always show.
                if (!fault && !message.Warning && _cellLogged++ > 400) continue;
                // [plc-dil] a PLC's error is made of its program's own names: no pack holds it
                if (Shell.Lang.Current != "tr" && message.Code is EventCodes.PlcStop or EventCodes.PlcBuildFailed) text = message.English;
                var o = World?.Find(objectId);
                // [u8] a machine's or a PLC's fault (STOP, a fault, a program that did not build) is a failure, as headless
                if (fault) RaiseFault(time, o?.Id ?? string.Empty, o?.Name ?? objectId, RobotTwin.CoreSim.Automation.FaultArea.Machine, text, false);
                else AddLog(new SimLogEntry(time, o?.Name ?? objectId, text, message.Warning ? AnalogEventKind.Warning : AnalogEventKind.StateChange));
            }
        }
    }
}
