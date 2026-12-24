using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [robot-algilayici] The sensors a robot description declares (<see cref="RobotSensor"/>) as sensors of the run: by the
    /// names they have there, where the description puts them, with its resolution, reach and noise. The ROS link publishes the
    /// same ones (<see cref="Ros.RosWorldLink"/>), so a program and a robot's nodes read one picture.
    /// </summary>
    internal static class RobotSensors
    {
        public static IEnumerable<ISimSensor> Of(WorldRunner runner)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in runner.World.Objects.Where(o => o.RobotSensors is { Count: > 0 }))
            {
                foreach (var s in part.RobotSensors!)
                {
                    // two robots of one kind bring the same names twice
                    string given = string.IsNullOrWhiteSpace(s.Name) ? s.Kind : s.Name, name = given;
                    for (int n = 2; !taken.Add(name); n++) name = given + "_" + n;
                    var p = s.Pose is { Length: 6 } ? s.Pose : new double[6];
                    var spec = new SensorSpec
                    {
                        Name = name, Type = s.Kind, Object = part.Id, Offset = new Vec3(p[0], p[1], p[2]), Rotation = Transform3.Rpy(p[3], p[4], p[5]),
                        Params = Settings(s), Declared = s
                    };
                    ISimSensor? sensor = s.Kind switch
                    {
                        "imu" => new ImuSensor(runner, spec),
                        "lidar" => new LidarSensor(runner, spec),
                        "camera" => new RayCamera(runner, spec, false),
                        "depth" => new RayCamera(runner, spec, true),
                        "range" => new RangeSensor(runner, spec),
                        "contact" => new ContactSensor(runner, spec),
                        _ => null
                    };
                    if (sensor != null) yield return sensor;
                }
            }
        }

        private static JsonObject Settings(RobotSensor s)
        {
            var p = new JsonObject { ["rate_hz"] = s.Rate };
            switch (s.Kind)
            {
                case "imu":
                    p["gyro_noise"] = s.Noise;
                    p["accel_noise"] = s.AccelNoise;
                    break;
                case "lidar":
                case "range":
                    if (s.Kind == "range") p["sound"] = s.Sound;
                    p["samples"] = s.Samples;
                    p["angle_min"] = s.MinAngle;
                    p["angle_max"] = s.MaxAngle;
                    p["range_min"] = s.MinRange;
                    p["range_max"] = s.MaxRange;
                    p["noise"] = s.Noise;
                    if (s.Layers > 1)
                    {
                        p["layers"] = s.Layers;
                        p["elevation_min"] = s.MinElevation;
                        p["elevation_max"] = s.MaxElevation;
                    }

                    break;
                case "camera":
                case "depth":
                    p["width"] = s.Width;
                    p["height"] = s.Height;
                    p["fov_deg"] = s.HorizontalFov * 180 / Math.PI;
                    p["range_min"] = s.MinRange;
                    p["range_max"] = s.MaxRange;
                    p["noise"] = s.Noise;
                    if (s.Lens is { Length: 4 } lens) (p["k1"], p["k2"], p["p1"], p["p2"]) = (lens[0], lens[1], lens[2], lens[3]);
                    break;
            }

            return p;
        }

        /// <summary>
        /// The objects a robot's camera is inside of (its housing, the head it sits in), at its pinhole or at the nearest it
        /// sees: they are not in its picture. The rest of its robot is: a wrist camera sees the fingers.
        /// </summary>
        internal static HashSet<string>? Around(SimRunner runner, Vec3 at, Vec3 nearest)
        {
            if (!(runner is WorldRunner { Physics: { } physics })) return null;
            HashSet<string>? around = null;
            foreach (var b in physics.Settled().Scene.Bodies)
            {
                var shape = b.EffectiveShape;
                if (shape == null || !shape.HasSolid) continue;
                if (!Holds(b, shape, at) && !Holds(b, shape, nearest)) continue;
                (around ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(runner.LabelOf(b).Id);
            }

            return around;
        }

        private static bool Holds(SceneBody b, CollisionShape shape, Vec3 p)
        {
            var local = b.Orientation.InverseRotate(p - b.Position);
            return local.LengthSquared <= shape.BoundingRadius * shape.BoundingRadius && b.SignedDistanceSolid(shape, local, 1e-6, out double d, out _) && d < 0;
        }
    }

    /// <summary>
    /// [robot-algilayici] What touches a part (a bumper, a fingertip): every surface that presses on it, where, which way and how
    /// hard, and all of it together. The forces are those on the part, in the world's axes, over the last step.
    /// </summary>
    public sealed class ContactSensor : MountedSensor
    {
        private readonly List<ContactSample> _samples = new List<ContactSample>();

        public ContactSensor(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        public override JsonObject Read()
        {
            if (!(Runner is WorldRunner { Physics: { } physics }) || Spec.Object == null || !TryPose(out _, out _, out _)) return new JsonObject { ["valid"] = false };
            _samples.Clear();
            physics.Settled();
            physics.LastStepContacts(_samples);
            double sigma = Spec.Num("noise", 0);
            var sum = Vec3.Zero;
            var rows = new JsonArray();
            foreach (var c in _samples)
            {
                bool first = string.Equals(Runner.LabelOf(c.A).Id, Spec.Object, StringComparison.OrdinalIgnoreCase);
                bool second = !first && c.B != null && string.Equals(Runner.LabelOf(c.B).Id, Spec.Object, StringComparison.OrdinalIgnoreCase);
                if (!first && !second || !(c.ForceOnA.LengthSquared > 1e-18)) continue;
                var force = first ? c.ForceOnA : -c.ForceOnA;
                sum += force;
                var other = first ? c.B : c.A;
                var (_, id, name) = other != null ? Runner.LabelOf(other) : ("floor", "floor", "floor");
                rows.Add(new JsonObject
                {
                    ["object"] = id, ["name"] = name, ["position"] = J.V(c.Point), ["normal"] = J.V(first ? c.Normal : -c.Normal), ["force"] = J.V(force), ["depth"] = J.N(Math.Max(0, c.Penetration))
                });
            }

            if (sigma > 0) sum += new Vec3(Noise.Gaussian(sigma), Noise.Gaussian(sigma), Noise.Gaussian(sigma));
            return new JsonObject
            {
                ["valid"] = true,
                ["frame"] = Name,
                ["touching"] = rows.Count > 0,
                ["force"] = J.V(sum),
                ["force_n"] = J.N(sum.Length),
                ["contacts"] = rows
            };
        }
    }
}
