using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [sdk] Environment, force fields, plugins and scripts of a running world. WorldSession.cs
    /// only calls PrepareSdk (before the run is built), StopSdk and DrainSdkEvents.
    /// </summary>
    public sealed partial class WorldSession
    {
        /// <summary>Wind, drag, fields and behaviours of the running world (null when stopped or physics-less).</summary>
        public WorldSdkRuntime? Sdk => Physics?.Sdk;

        private void PrepareSdk(WorldDocument world)
        {
            SdkServices.Init();
            SdkServices.LoadWorldPlugins(Workspace.Current.FilePath);
            var scripts = world.Sdk.Scripts.Where(s => s.Enabled).ToList();
            if (scripts.Count == 0 || SdkServices.ScriptsUpToDate(world)) return;
            if (!SdkServices.Settings.AutoCompileScripts)
            {
                AddLog(new SimLogEntry(0, "betikler", "Betikler değişti, otomatik derleme kapalı", AnalogEventKind.Warning));
                return;
            }

            var info = ScriptCompiler.Detect();
            if (!info.Available)
            {
                AddLog(new SimLogEntry(0, "betikler", "C# betikleri derlenemiyor: " + info.Explanation, AnalogEventKind.Warning));
                return;
            }

            var r = SdkServices.CompileScripts(world);
            AddLog(new SimLogEntry(0, "betikler", r.Summary, r.Success ? AnalogEventKind.StateChange : AnalogEventKind.Failure));
            foreach (var d in r.Diagnostics.Where(d => d.IsError).Take(10)) AddLog(new SimLogEntry(0, "betikler", d.ToString(), AnalogEventKind.Failure));
        }

        private void StopSdk()
        {
            var sdk = Physics?.Sdk;
            if (sdk == null) return;
            sdk.Stop();
            DrainSdkEvents();
        }

        private void DrainSdkEvents()
        {
            var sdk = Physics?.Sdk;
            if (sdk == null) return;
            foreach (var e in sdk.DrainEvents())
            {
                var kind = e.Level == SdkEventLevel.Error ? AnalogEventKind.Failure : e.Level == SdkEventLevel.Warning ? AnalogEventKind.Warning : AnalogEventKind.StateChange;
                if (e.Code == RobotTwin.CoreSim.EventCodes.ScriptIsolationFailed)
                {
                    // [e-ayri-surec] the scripts could not have their own process and do not run: the run's fault list says so
                    RaiseFault(e.Time, string.Empty, "betikler", RobotTwin.CoreSim.Automation.FaultArea.Solver, Lang.Event(e.Message, e.English), false);
                    continue;
                }

                AddLog(new SimLogEntry(e.Time, e.Source, Lang.Event(e.Message, e.English), kind));
            }
        }
    }
}
