using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [ai-gorev-kalan] A task file followed on the open world as it runs: the world's own controller (its boards' code, its
    /// scripts) is the agent. Every dt × frame_skip of simulated time is a step, judged by the core's <see cref="TaskTracker"/>
    /// from the readings the API gives (Automation/Observations.cs): "pose:" an object's pose, "pin:" a board pin, a name a
    /// world sensor's latest reading. A rewind starts the next episode.
    /// </summary>
    internal sealed class WorldTask
    {
        private double _next;

        public WorldTask(TaskSpec spec, string path)
        {
            Tracker = new TaskTracker(spec);
            Path = path;
            _next = StepLength;
        }

        public TaskTracker Tracker { get; }
        public string Path { get; }

        /// <summary>
        /// The task's sources that read nothing in this world (a sensor of the task file the world has not got, an object
        /// id that is not in it): their values are missing, so the reward and the ends that use them never count.
        /// </summary>
        public SortedSet<string> Unread { get; } = new SortedSet<string>(StringComparer.Ordinal);
        public TaskSpec Spec => Tracker.Spec;
        private double StepLength => Math.Max(1e-4, Spec.Dt * Math.Max(1, Spec.FrameSkip));

        /// <summary>
        /// The run's frame: one judged step for each step length the simulated time passed (several in one frame at a high
        /// speed, each with the readings of now). True when anything changed.
        /// </summary>
        public bool Frame(WorldSession s)
        {
            if (s.State != SimState.Running || Tracker.End != null) return false;
            bool changed = false;
            double now = s.Time;
            while (_next <= now + 1e-9 && Tracker.End == null)
            {
                Tracker.AfterStep(name =>
                {
                    var reading = Read(s, name);
                    if (reading == null) Unread.Add(name);
                    return reading;
                }, now, s.Faults.Count > 0, false);
                _next += StepLength;
                changed = true;
            }

            return changed;
        }

        /// <summary>The world went back to its start: the next episode.</summary>
        public void Rewound()
        {
            Tracker.NewEpisode();
            _next = StepLength;
        }

        private static JsonNode? Read(WorldSession s, string name)
        {
            var world = s.World;
            if (world == null) return null;
            if (name.StartsWith("pose:", StringComparison.Ordinal))
            {
                string key = name.Substring(5);
                var o = world.Find(key) ?? world.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
                if (o == null || s.Physics == null || !Observations.TryGetBody(s.Physics, o.Id, out var state)) return null;
                return Observations.Pose(o.Id, state);
            }

            if (name.StartsWith("pin:", StringComparison.Ordinal))
            {
                var circuit = s.Circuit;
                if (circuit == null) return null;
                string rest = name.Substring(4);
                int dot = rest.LastIndexOf('.');
                string? board = dot > 0 ? rest.Substring(0, dot) : null;
                string pin = dot > 0 ? rest.Substring(dot + 1) : rest;
                var boards = circuit.Programmables;
                var b = board == null
                    ? (boards.Count == 1 ? boards[0] : null)
                    : boards.FirstOrDefault(p => string.Equals(p.RefDes, board, StringComparison.OrdinalIgnoreCase) || string.Equals(p.ObjectId, board, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(world.Find(p.ObjectId)?.Name, board, StringComparison.OrdinalIgnoreCase) || p.RefDes.EndsWith("/" + board, StringComparison.OrdinalIgnoreCase));
                if (b == null) return null;
                var dev = circuit.Compiled.Device<DigitalPin>(b.RefDes + "." + pin) ?? circuit.Compiled.Device<DigitalPin>(b.RefDes + "." + pin.ToUpperInvariant());
                return dev == null ? null : Observations.Pin(dev);
            }

            // a world sensor by its object's name or id
            var sensors = s.Sensing?.Sensors;
            if (sensors == null) return null;
            var reading = sensors[name] ?? sensors.All.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)
                                                                          || string.Equals(world.Find(r.ObjectId)?.Name, name, StringComparison.OrdinalIgnoreCase));
            return reading == null ? null : Observations.Reading(reading);
        }
    }
}
