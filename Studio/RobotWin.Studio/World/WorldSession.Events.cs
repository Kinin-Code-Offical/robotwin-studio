using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox.Radio;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>[per-surec] What the run says (<see cref="RunnerEvent"/>), as the page shows it: the log, the faults, the sounds.</summary>
    public sealed partial class WorldSession
    {
        private const int KnocksLogged = 20, NoticesLogged = 400;   // of a kind, in a run: the log stays readable

        private readonly Dictionary<string, int> _logged = new Dictionary<string, int>(StringComparer.Ordinal);

        private void ResetEvents()
        {
            _logged.Clear();
            _invalidState = null;
        }

        private bool Logged(string kind, int most)
        {
            _logged.TryGetValue(kind, out int n);
            _logged[kind] = n + 1;
            return n < most;
        }

        /// <summary>The run's events since the last look (on the UI's thread, the run held).</summary>
        private void TakeEvents()
        {
            if (_run is not { } run) return;
            DrainSdkEvents();   // [sdk] World/WorldSession.Sdk.cs
            if (run.PendingEvents > 0)
                foreach (var e in run.DrainEvents())
                    Take(e);
            if (_invalidState is not { } why) return;
            _invalidState = null;
            RaiseFault(Time, string.Empty, "fizik", FaultArea.Solver, why, false);
            if (State == SimState.Running) Pause();
        }

        private void Take(RunnerEvent e)
        {
            var (id, name) = SubjectOf(e);
            string text = TextOf(e);
            if (e.Kind == RunnerEventKind.Failure)
            {
                if (e.OfCircuit)
                {
                    var part = Simulator?.Circuit.Devices.FirstOrDefault(d => d.Id == e.ObjectId);
                    AfterGate(() => _sounds.OnEvent(AnalogEventKind.Failure, e.ObjectId, e.Message, part));
                }
                else if (e.Area is not (FaultArea.Machine or FaultArea.Solver)) AfterGate(() => _sounds.OnEvent(AnalogEventKind.Failure, e.ObjectId, e.Message));
                RaiseFault(e.Time, id, name, e.Area ?? FaultArea.Mechanics, text, e.OfCircuit, e);   // [u8] of the circuit: burnt, drawn charred
                return;
            }

            if (e.Code == EventCodes.ScriptIsolationFailed)
            {
                // [e-ayri-surec] the scripts could not have their own process and do not run: the run's fault list says so
                RaiseFault(e.Time, string.Empty, "betikler", FaultArea.Solver, text, false, e);
                return;
            }

            if (e.Kind == RunnerEventKind.Impact)
            {
                // Knocks are information; only something that actually breaks or comes off is a failure.
                if (Sensing == null) AfterGate(() => _sounds.Impact(e.Value, e.ObjectId));   // [objs] heard where it hit; [ses] a world rings instead
                if (!Logged("impact", KnocksLogged)) return;
            }
            else if (e.Kind == RunnerEventKind.Info && e.ObjectId.Length > 0 && !Logged(e.Code, NoticesLogged)) return;   // [arm] pallet changes, a curtain clear again

            AddLog(new SimLogEntry(e.Time, name, text, e.Kind == RunnerEventKind.Warning ? AnalogEventKind.Warning : AnalogEventKind.StateChange), e);
            if (e.Code == EventCodes.RadioConnected && Radio?.Find(e.ObjectId) is GamepadNode { Host: { } host } pad && e.Message.StartsWith("Eşleştirildi", StringComparison.Ordinal))
                GamepadPaired?.Invoke(pad.Id, host);
        }

        /// <summary>What an event is about, as the page names it: the object's id (empty when it is none's) and its name.</summary>
        private (string Id, string Name) SubjectOf(RunnerEvent e)
        {
            string id = e.ObjectId;
            if (id.StartsWith("cable:", StringComparison.Ordinal)) return (id, "Kablo " + (World?.Cables.FirstOrDefault(c => "cable:" + c.Id == id)?.Name ?? id.Substring(6)));
            if (World?.Find(id) is { } o) return (o.Id, o.Name);
            int slash = id.IndexOf('/');
            if (slash > 0 && World?.Find(id.Substring(0, slash)) is { } owner) return (owner.Id, e.OfCircuit ? owner.Name + " · " + id.Substring(slash + 1) : e.Source);
            return (string.Empty, e.Source is "cables" or "inputs" or "joints" or "geometry" ? "fizik" : e.Source);
        }

        /// <summary>
        /// An event's text for the log, which shows it in the language in use: the Turkish one where the language's pack reads
        /// it, else the core's own English ([plc-dil] a PLC's error is made of its program's names: no pack holds it).
        /// </summary>
        private static string TextOf(RunnerEvent e) =>
            Lang.Current == "tr" || e.English.Length == 0 || (e.Code is not (EventCodes.PlcStop or EventCodes.PlcBuildFailed) && Lang.T(e.Message) != e.Message) ? e.Message : e.English;
    }
}
