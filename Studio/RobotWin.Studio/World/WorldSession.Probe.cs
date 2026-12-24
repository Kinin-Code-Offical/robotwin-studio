using System;
using System.Collections.Generic;
using System.Text;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [unified-timeline] The live session as a probe's source: a recording made as the world runs (Kayıt), without a
    /// render, reads the same circuit, physics, boards (their chips' pin and interrupt traces), serial lines and log the
    /// headless runner gives a render. <see cref="Sliced"/> comes after each slice on the thread that steps the world, <see cref="Stepped"/>
    /// after each whole step of the bodies; the serial lines and log entries are kept only while something listens to the slices.
    /// </summary>
    public sealed partial class WorldSession : IProbeSource
    {
        // the recorder samples in the slice it is given, from the world itself
        WorldPhysics? IProbeSource.Physics => Physics;
        AnalogSimulator? IProbeSource.Simulator => Simulator;
        RobotTwin.CoreSim.Sandbox.Radio.RadioMedium? IProbeSource.Radio => Radio;
        RobotTwin.CoreSim.Sandbox.Sensing.WorldSensing? IProbeSource.Sensing => _run?.Sensing;

        private static readonly WorldDocument NoWorld = new WorldDocument();
        private readonly Dictionary<string, StringBuilder> _probeSerial = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        private readonly List<RunnerEvent> _probeEvents = new List<RunnerEvent>();
        private readonly object _probeGate = new object();

        /// <summary>After each slice of the running world (on the simulation's thread), with its length.</summary>
        public event Action<double>? Sliced;

        /// <summary>[ornek-serit] After each whole step of its bodies, with the simulated time it ends at and its length.</summary>
        public event Action<double, double>? Stepped;

        void IProbeSource.WhenWhole(Action look)
        {
            if (_run is { } run) run.WhenWhole(look);
            else look();
        }

        void IProbeSource.Settle()
        {
            if (_run is { } run) Guarded(run.Settle);
        }

        WorldDocument IProbeSource.World => World ?? NoWorld;

        CompiledCircuit? IProbeSource.Compiled => Circuit?.Compiled;

        IReadOnlyList<ProbeBoard> IProbeSource.ProbeBoards => (_run as IProbeSource)?.ProbeBoards ?? Array.Empty<ProbeBoard>();

        IReadOnlyDictionary<string, string> IProbeSource.TakeSerial()
        {
            var taken = new Dictionary<string, string>(StringComparer.Ordinal);
            lock (_probeGate)
            {
                foreach (var kv in _probeSerial)
                    if (kv.Value.Length > 0)
                    {
                        taken[kv.Key] = kv.Value.ToString();
                        kv.Value.Clear();
                    }
            }

            return taken;
        }

        IReadOnlyList<RunnerEvent> IProbeSource.TakeEvents()
        {
            lock (_probeGate)
            {
                var taken = _probeEvents.ToArray();
                _probeEvents.Clear();
                return taken;
            }
        }

        private void ProbeReset()
        {
            lock (_probeGate)
            {
                _probeSerial.Clear();
                _probeEvents.Clear();
            }
        }

        /// <summary>[uc-serit] The boards' serial text is kept without a recording that listens.</summary>
        internal bool KeepsSerial { get; set; }

        /// <summary>A board's serial text, for a recording listening.</summary>
        private void ProbeSerial(string source, string text)
        {
            if (Sliced == null && !KeepsSerial) return;
            lock (_probeGate)
            {
                if (!_probeSerial.TryGetValue(source, out var sb)) _probeSerial[source] = sb = new StringBuilder();
                sb.Append(text);
            }
        }

        /// <summary>A log entry, for a recording listening: the run's own event (its code, value and English with it) where it is one.</summary>
        private void ProbeLog(SimLogEntry e, RunnerEvent? told)
        {
            if (Sliced == null) return;
            var kind = e.Kind == AnalogEventKind.Failure ? RunnerEventKind.Failure : e.Kind == AnalogEventKind.Warning ? RunnerEventKind.Warning : RunnerEventKind.Info;
            lock (_probeGate) _probeEvents.Add(told ?? new RunnerEvent(e.Time, e.Device, kind, e.Message));
        }
    }
}
