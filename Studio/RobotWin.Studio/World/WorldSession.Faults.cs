using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>[u8] One failure of the run as the app keeps it: when, what it hit, its area and why.</summary>
    public sealed class FaultRecord
    {
        public FaultRecord(double time, string objectId, string name, FaultArea area, string message)
        {
            Time = time;
            ObjectId = objectId;
            Name = name;
            Area = area;
            Message = message;
        }

        public double Time { get; }

        /// <summary>The object it marks ("" for the solver; "cable:…" for a cable).</summary>
        public string ObjectId { get; }

        public string Name { get; }
        public FaultArea Area { get; }
        public string Message { get; }
        public string AreaName => FaultAreas.Name(Area);
    }

    /// <summary>
    /// [u8] The run's one fault model: a part of the circuit that burnt, a cable, a machine or a PLC, a joint or a part that
    /// broke, the solver that stopped all enter the run here (<see cref="RaiseFault"/>), as the headless runner does
    /// (SimRunner.AddFault): each is a failure in the log, marks its object until the next run (the scene, the scene
    /// tree, the inspector, Problems), and pauses the run when "pause on failure" is on, whatever its kind. A machine's
    /// fault used to be only a warning here and a broken joint never marked its object or paused the run.
    /// </summary>
    public sealed partial class WorldSession
    {
        private readonly Dictionary<string, FaultRecord> _faultOf = new Dictionary<string, FaultRecord>(StringComparer.OrdinalIgnoreCase);
        private readonly List<FaultRecord> _faults = new List<FaultRecord>();

        /// <summary>The solver's stop met on the simulation thread, raised as a fault at the UI's next frame.</summary>
        private string? _solverStopOnThread;

        /// <summary>Every failure of this run, in order (kept until the next run starts).</summary>
        public IReadOnlyList<FaultRecord> Faults => _faults;

        /// <summary>The faults changed (a failure, or a new run cleared them); on the UI thread.</summary>
        public event Action? FaultsChanged;

        /// <summary>The first failure that hit an object (or a cable, "cable:…") in this run.</summary>
        public FaultRecord? FaultOf(string objectId) => _faultOf.TryGetValue(objectId, out var f) ? f : null;

        /// <summary>An object of the circuit that burnt (drawn charred).</summary>
        public bool IsBurnt(string objectId) => _failedObjects.Contains(objectId);

        private void ClearFaults()
        {
            _failedObjects.Clear();
            _faultOf.Clear();
            _faults.Clear();
            FaultsChanged?.Invoke();
        }

        /// <summary>A failure enters the run (on the UI thread): the log, the mark, the page, the pause.</summary>
        private void RaiseFault(double time, string objectId, string name, FaultArea area, string message, bool burnt)
        {
            var record = new FaultRecord(time, objectId, name, area, message);
            if (_faults.Count < 1000) _faults.Add(record);
            if (objectId.Length > 0)
            {
                if (!_faultOf.ContainsKey(objectId)) _faultOf[objectId] = record;
                if (burnt) _failedObjects.Add(objectId);
            }

            AddLog(new SimLogEntry(time, name, message, AnalogEventKind.Failure) { ObjectId = objectId });
            // [per-kilit] the pages' answer (the fault list, a notice, the part drawn charred) after the frame's gate
            if (objectId.Length > 0) AfterGate(() => Failure?.Invoke(objectId, message));
            AfterGate(() => FaultsChanged?.Invoke());
            if (AppSettings.Current.PauseOnFailure && State == SimState.Running) Pause();
        }
    }
}
