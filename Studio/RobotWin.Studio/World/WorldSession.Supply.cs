using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    public sealed partial class WorldSession
    {
        /// <summary>
        /// [supply] When the run stops the log gets its power report (CoreSim Sandbox/SupplyMonitor.cs): the power-up order,
        /// each part's brown-outs and the parts that never got enough.
        /// </summary>
        private void TellSupply()
        {
            if (Supply is not { } monitor) return;
            monitor.Finish(Time);
            var lines = monitor.Report();
            if (lines.Count == 0) return;
            bool trouble = monitor.Watches.Any(w => !w.Ready || w.BrownOuts > 0 || w.MaxSeen > w.Rating.Max);
            AddLog(new SimLogEntry(Time, "besleme", "Besleme raporu:\n" + string.Join("\n", lines), trouble ? AnalogEventKind.Warning : AnalogEventKind.StateChange));
        }
    }
}
