using System.Diagnostics;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.World
{
    public sealed partial class WorldScene
    {
        // ================================================================ [kare-beklemez] a frame without the simulation's gate

        private bool _betweenReads;                              // the frame being built does not hold the gate: nothing in it may ask the run
        private double _techTorque;                              // what the technical view last read of the selected part,
        private (BodyReading? Body, Matrix3D Part) _techBody;    // and where the part was then
        private long _followedAt;

        /// <summary>
        /// What moves, drawn while the simulation is in the middle of a long step: the parts, their shafts and wings, the wires,
        /// what frames the selection and the camera that follows, all from the states the run published, which are read without
        /// its gate. Everything else (temperatures, liquids, what is bent or broken) stays as it was last read, one step ago.
        /// </summary>
        private void DrawPublished()
        {
            if (World == null || Playback != null || Session is not { State: Simulation.SimState.Running } session || session.DrawState() is not { } state) return;
            _betweenReads = true;
            try
            {
                foreach (var it in _items.Values)
                {
                    string id = it.Object.Id;
                    if (state.PortAngle(id) is { } port) it.PortAngle = port;
                    if (it.Model.Flaps.Count > 0 && state.WingDeflection(id) is { } wing) it.FlapAngle = wing;
                    if (state.PoseOf(id) is { } pose) it.Current = MatrixOf(pose);
                }

                ApplyKinematics();
                if (Follow) FollowTarget(SinceFollowed());
                if (CablesRead())
                {
                    _cablesTaken = true;   // their currents and heat as last read, their ways as published
                    RebuildCables();
                    _cablesTaken = false;
                }

                if (Selected != null || HighlightedJoint != null) RebuildOverlay();
            }
            finally
            {
                _betweenReads = false;
            }
        }

        /// <summary>Whether every wire of the world has been read from the run (one added since would be asked of it now).</summary>
        private bool CablesRead()
        {
            foreach (var c in World!.Cables)
                if (!_cableTakes.ContainsKey(c.Id)) return false;
            return true;
        }

        private static Matrix3D MatrixOf((Vec3 Position, Quat Orientation) pose)
        {
            var m = Matrix3D.Identity;
            m.Rotate(new Quaternion(pose.Orientation.X, pose.Orientation.Y, pose.Orientation.Z, pose.Orientation.W));
            m.Translate(new Vector3D(pose.Position.X, pose.Position.Y, pose.Position.Z));
            return m;
        }

        /// <summary>The wall clock's time since the camera last followed (s), at most a tenth.</summary>
        private double SinceFollowed()
        {
            long now = Stopwatch.GetTimestamp();
            double since = _followedAt == 0 ? 0 : (now - _followedAt) / (double)Stopwatch.Frequency;
            _followedAt = now;
            return since < 0.1 ? since : 0.1;
        }
    }
}
