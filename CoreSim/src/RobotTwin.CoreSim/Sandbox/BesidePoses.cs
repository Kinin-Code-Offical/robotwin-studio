using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yan-yana] Where a few parts stood when the bodies' last whole step ended, for whoever asks while the next one runs
    /// beside the circuit (the radio's parts, asked every slice): a part asked for the first time is read once the step under
    /// way has ended and is kept from then on, afresh at every step's end (<see cref="Keep"/>, the physics' StepDone). With
    /// nothing running beside, a part is where it is.
    /// </summary>
    public sealed class BesidePoses
    {
        private readonly Func<WorldPhysics?> _physics;
        private readonly Dictionary<string, (Vec3 Position, Quat Orientation)> _kept = new Dictionary<string, (Vec3, Quat)>(StringComparer.OrdinalIgnoreCase);
        private readonly List<WorldObject> _parts = new List<WorldObject>();

        public BesidePoses(Func<WorldPhysics?> physics) => _physics = physics;

        public (Vec3 Position, Quat Orientation) Of(WorldObject o)
        {
            var physics = _physics();
            if (physics == null) return (o.Pose.Position, o.Pose.Orientation);
            if ((physics.BodiesRunning || physics.StepOwed) && _kept.TryGetValue(o.Id, out var kept)) return kept;
            physics.WaitBodies();
            var now = physics.PoseOf(o.Id) is { } pose ? (pose.Position, pose.Orientation) : (o.Pose.Position, o.Pose.Orientation);
            if (!physics.SideBySide) return now;
            if (!_kept.ContainsKey(o.Id)) _parts.Add(o);
            _kept[o.Id] = now;
            return now;
        }

        /// <summary>A whole step has ended and the next one's bodies have not started: the parts as they stand now.</summary>
        public void Keep()
        {
            var physics = _physics();
            if (physics == null) return;
            foreach (var o in _parts)
                if (physics.PoseOf(o.Id) is { } pose) _kept[o.Id] = (pose.Position, pose.Orientation);
        }

        public void Clear()
        {
            _kept.Clear();
            _parts.Clear();
        }
    }
}
