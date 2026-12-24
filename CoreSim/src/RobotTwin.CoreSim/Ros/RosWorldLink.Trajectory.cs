using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Ros
{
    /// <summary>
    /// [ros] <c>/joint_trajectory</c> (<c>trajectory_msgs/JointTrajectory</c>), as ros2_control's joint trajectory controller
    /// takes it on its topic: the named joints follow the points in time — between two points a cubic through both
    /// positions and velocities (or a straight line when the points give no velocities), after the last one they hold it.
    /// The joints' motors track the moving target with their own torque and speed limits, so a trajectory faster than the
    /// robot can go lags as the real one would. A new trajectory replaces the one running (from now, as an empty stamp asks).
    /// As the controller does, one with a point that cannot be followed (too few values, a value that is no number, a time that
    /// does not go forward) is refused whole: following the rest would cut through where the bad point stood.
    /// </summary>
    public sealed partial class RosWorldLink
    {
        public const string JointTrajectoryTopic = "/joint_trajectory";

        private sealed class Trajectory
        {
            public double Start;
            public List<(Sandbox.WorldJoint Joint, bool Hinge, int Column)> Joints = new List<(Sandbox.WorldJoint, bool, int)>();
            public List<(double Time, double[] Positions, double[]? Velocities)> Points = new List<(double, double[], double[]?)>();
            public double[] From = Array.Empty<double>();   // where the joints were when it came (the segment before the first point)
        }

        private Trajectory? _trajectory;

        /// <summary>Trajectories taken from <c>/joint_trajectory</c>, and whether one is still moving.</summary>
        public long Trajectories { get; private set; }

        public bool Following => _trajectory != null;

        /// <summary>Takes the trajectory; else why not (also kept as <see cref="Refusal"/>).</summary>
        private Told? FollowTrajectory(JsonNode? msg, double time)
        {
            Told? why = TakeTrajectory(msg, time);
            if (why is { } w) Refuse(w.Turkish, w.English);
            return why;
        }

        private Told? TakeTrajectory(JsonNode? msg, double time)
        {
            if (!(RosJson.Field(msg, "joint_names") is JsonArray names) || !(RosJson.Field(msg, "points") is JsonArray points)) return new Told("Yörüngede eklem adları ya da noktalar yok.", "The trajectory has no joint names or no points.");
            if (points.Count == 0) return new Told("Yörüngede nokta yok.", "The trajectory has no points.");
            var t = new Trajectory { Start = time };
            for (int c = 0; c < names.Count; c++)
            {
                string name = RosJson.Text(names[c]) ?? string.Empty;
                if (_byName.TryGetValue(name, out var x) && x.Joint.Drive == Sandbox.WorldJoint.DrivePosition)
                {
                    if (x.Joint.MimicOf == null) t.Joints.Add((x.Joint, x.Hinge, c));   // a mimic follows its master
                }
                else
                {
                    Unknown(name);
                }
            }

            if (t.Joints.Count == 0) return new Told("Yörüngenin eklemlerinden hiçbiri bu dünyada yok.", "None of the trajectory's joints is in this world.");
            for (int i = 0; i < points.Count; i++)
            {
                if (!(RosJson.Field(points[i], "positions") is JsonArray q) || q.Count < names.Count) return new Told($"Yörüngenin {i + 1}. noktasında her eklem için konum yok.", $"Point {i + 1} of the trajectory does not give a position for every joint.");
                var positions = t.Joints.Select(j => RosJson.Number(q[j.Column])).ToArray();
                if (positions.Any(x => double.IsNaN(x) || double.IsInfinity(x * 180 / Math.PI))) return new Told($"Yörüngenin {i + 1}. noktasında sayı olmayan bir konum var.", $"Point {i + 1} of the trajectory has a position that is not a number.");
                double at = Seconds(RosJson.Field(points[i], "time_from_start"));
                if (double.IsNaN(at) || t.Points.Count > 0 && at <= t.Points[t.Points.Count - 1].Time) return new Told($"Yörüngenin {i + 1}. noktasının süresi ileri gitmiyor.", $"The time of point {i + 1} of the trajectory does not go forward.");
                double[]? velocities = RosJson.Field(points[i], "velocities") is JsonArray v && v.Count >= names.Count ? t.Joints.Select(j => RosJson.Number(v[j.Column])).ToArray() : null;
                if (velocities != null && velocities.Any(double.IsNaN)) velocities = null;
                t.Points.Add((at, positions, velocities));
            }

            t.From = t.Joints.Select(j => JointPosition(j.Joint)).ToArray();
            _trajectory = t;
            Trajectories++;
            return null;
        }

        /// <summary>Sets the joints' targets where the running trajectory is at simulated <paramref name="time"/>.</summary>
        private void StepTrajectory(double time)
        {
            var t = _trajectory;
            if (t == null) return;
            double s = time - t.Start;
            var last = t.Points[t.Points.Count - 1];
            bool done = s >= last.Time;
            for (int j = 0; j < t.Joints.Count; j++)
            {
                double q = done ? last.Positions[j] : At(t, j, s);
                var (joint, hinge, _) = t.Joints[j];
                _physics.SetJointTarget(joint.Id, hinge ? q * 180 / Math.PI : q);
            }

            if (done) _trajectory = null;   // the targets stay at the last point
        }

        /// <summary>Joint <paramref name="j"/> at <paramref name="s"/> s from the start: cubic Hermite between the points around it.</summary>
        private static double At(Trajectory t, int j, double s)
        {
            double t0 = 0, q0 = t.From[j], v0 = 0;
            foreach (var p in t.Points)
            {
                if (s <= p.Time)
                {
                    double h = p.Time - t0, u = h > 0 ? (s - t0) / h : 1;
                    double q1 = p.Positions[j];
                    if (p.Velocities == null) return q0 + (q1 - q0) * u;
                    double v1 = p.Velocities[j];
                    double u2 = u * u, u3 = u2 * u;
                    return (2 * u3 - 3 * u2 + 1) * q0 + (u3 - 2 * u2 + u) * h * v0 + (-2 * u3 + 3 * u2) * q1 + (u3 - u2) * h * v1;
                }

                t0 = p.Time;
                q0 = p.Positions[j];
                v0 = p.Velocities?[j] ?? 0;
            }

            return q0;
        }

        private double JointPosition(Sandbox.WorldJoint joint)
        {
            var scene = _physics.Scene.Joints.FirstOrDefault(s => s.Id == joint.Id);
            return scene?.Angle ?? 0;
        }

        private static double Seconds(JsonNode? duration)
        {
            if (duration == null) return double.NaN;
            return RosJson.Number(duration, "sec") + RosJson.Number(duration, "nanosec") * 1e-9;
        }
    }
}
