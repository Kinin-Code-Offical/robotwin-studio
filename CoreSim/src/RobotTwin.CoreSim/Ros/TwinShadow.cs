using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Ros
{
    /// <summary>
    /// [ikiz-ros-canli] A real robot's live shadow: the joint states (sensor_msgs/JointState) and the base pose
    /// (geometry_msgs/PoseStamped or nav_msgs/Odometry) a real robot publishes on ROS 2 pose a see-through copy of the world's
    /// robot. The copy is no physics and touches nothing: its bodies are the world's, moved by forward kinematics from where
    /// the simulation has them — each joint turned (or slid) by the real value less the simulated one, about the joint's own
    /// axis, outward from the base. Each joint's difference and the base's are kept; past a threshold the event twin_diverged
    /// is raised, and twin_back when they meet again.
    /// </summary>
    public sealed class TwinShadow : IDisposable
    {
        private readonly WorldRunner _runner;
        private readonly RosBridgeClient? _ros;
        private readonly List<WorldJoint> _joints;
        private readonly Dictionary<string, double> _real = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly string _root;
        private (Vec3 Position, Quat Orientation)? _realPose;
        private long _lastMessage = -1;
        private bool _diverged;

        public TwinShadow(WorldRunner runner, string robot, RosBridgeClient? ros, string jointsTopic = "/joint_states", string? poseTopic = null,
            double thresholdRad = 0.05, double thresholdM = 0.05)
        {
            _runner = runner;
            _ros = ros;
            JointsTopic = jointsTopic;
            PoseTopic = poseTopic;
            ThresholdRad = thresholdRad;
            ThresholdM = thresholdM;
            var world = runner.World;
            var named = world.Find(robot) ?? world.Objects.FirstOrDefault(o => string.Equals(o.Name, robot, StringComparison.OrdinalIgnoreCase));
            string? robotId = named?.Robot ?? world.Robots?.FirstOrDefault(r => r.Id == robot || string.Equals(r.Name, robot, StringComparison.OrdinalIgnoreCase))?.Id;
            if (robotId != null) ObjectIds = new HashSet<string>(world.Objects.Where(o => o.Robot == robotId).Select(o => o.Id), StringComparer.Ordinal);
            else if (named != null) ObjectIds = Articulation(world, named.Id);
            else throw new ArgumentException("no object or robot named " + robot);
            _joints = world.Joints.Where(j => j.Axial && ObjectIds.Contains(j.ObjectA) && (j.ObjectB == null || ObjectIds.Contains(j.ObjectB))).ToList();
            // the base: the object no joint of the robot hangs from another of its objects
            var children = new HashSet<SceneBody>(Scene.Joints.Where(j => j.ParentBody != null && InRobot(j.ParentBody) && InRobot(j.ChildBody)).Select(j => j.ChildBody));
            _root = ObjectIds.FirstOrDefault(id => _runner.Physics!.BodiesOf(id).Any(b => !children.Contains(b))) ?? ObjectIds.First();
            if (ros != null)
            {
                ros.Subscribe(jointsTopic, "sensor_msgs/msg/JointState");
                if (poseTopic != null) ros.Subscribe(poseTopic, poseTopic.Contains("odom") ? "nav_msgs/msg/Odometry" : "geometry_msgs/msg/PoseStamped");
            }
        }

        public string JointsTopic { get; }
        public string? PoseTopic { get; }
        public double ThresholdRad { get; }
        public double ThresholdM { get; }
        public HashSet<string> ObjectIds { get; }
        public WorldRunner Runner => _runner;
        public RosBridgeClient? Ros => _ros;
        public long Messages { get; private set; }
        public HashSet<string> UnknownNames { get; } = new HashSet<string>(StringComparer.Ordinal);

        private PhysicsScene Scene => _runner.Physics!.Scene;

        private bool InRobot(SceneBody b) => _runner.ObjectOf(b) is { } o && ObjectIds.Contains(o.Id);

        private static HashSet<string> Articulation(WorldDocument world, string start)
        {
            var set = new HashSet<string>(StringComparer.Ordinal) { start };
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var j in world.Joints)
                {
                    if (j.ObjectB == null) continue;
                    if (set.Contains(j.ObjectA) && set.Add(j.ObjectB)) grew = true;
                    if (set.Contains(j.ObjectB) && set.Add(j.ObjectA)) grew = true;
                }
            }

            return set;
        }

        /// <summary>A message from the real robot (from ROS, or given directly).</summary>
        public void Feed(string topic, JsonNode message)
        {
            if (topic == JointsTopic && message["name"] is JsonArray names && message["position"] is JsonArray positions)
            {
                for (int i = 0; i < names.Count && i < positions.Count; i++)
                {
                    string name = (string?)names[i] ?? string.Empty;
                    if (positions[i] is null) continue;
                    if (_joints.Any(j => j.RosName == name)) _real[name] = (double)positions[i]!;
                    else UnknownNames.Add(name);
                }
            }
            else if (topic == PoseTopic && (message["pose"]?["pose"] ?? message["pose"]) is JsonObject pose && pose["position"] is JsonObject at)
            {
                var q = pose["orientation"] as JsonObject;
                _realPose = (new Vec3(Num(at, "x"), Num(at, "y"), Num(at, "z")),
                    q == null ? Quat.Identity : new Quat(Num(q, "w", 1), Num(q, "x"), Num(q, "y"), Num(q, "z")).Normalized());
            }
            else return;

            Messages++;
            _lastMessage = Stopwatch.GetTimestamp();
        }

        private static double Num(JsonObject o, string key, double fallback = 0) => o[key] is JsonValue v && v.TryGetValue(out double d) ? d : fallback;

        /// <summary>Takes what ROS sent and checks the difference (with each step slice of the run).</summary>
        public void Pump(double simTime)
        {
            if (_ros != null)
                while (_ros.TryReceive(out string topic, out var msg)) Feed(topic, msg);
            if (Messages == 0) return;
            var (worstRad, worstM, worst) = Worst();
            bool over = worstRad > ThresholdRad || worstM > ThresholdM;
            if (over == _diverged) return;
            _diverged = over;
            string what = worst ?? "taban";
            _runner.AddEvent(over
                ? new RunnerEvent(simTime, "ikiz", RunnerEventKind.Warning, $"gerçek robot simülasyondan ayrıldı: {what}", Math.Max(worstRad, worstM))
                    { Code = EventCodes.TwinDiverged, English = $"the real robot has left the simulation: {what}" }
                : new RunnerEvent(simTime, "ikiz", RunnerEventKind.Info, "gerçek robot simülasyonla yeniden örtüşüyor")
                    { Code = EventCodes.TwinBack, English = "the real robot meets the simulation again" });
        }

        public bool Diverged => _diverged;

        private double SimValue(WorldJoint j) => Scene.Joints.FirstOrDefault(s => s.Id == j.Id)?.Angle ?? 0;

        private (double Rad, double M, string? Name) Worst()
        {
            double rad = 0, m = 0;
            string? name = null;
            foreach (var j in _joints)
            {
                if (!_real.TryGetValue(j.RosName, out double real)) continue;
                double d = Math.Abs(real - SimValue(j));
                bool hinge = j.Kind == WorldJointKind.Hinge;
                if (hinge ? d > rad : d > m) name = j.RosName;
                if (hinge) rad = Math.Max(rad, d);
                else m = Math.Max(m, d);
            }

            if (PoseDiff() is double p && p > m)
            {
                m = p;
                name = null;
            }

            return (rad, m, name);
        }

        private double? PoseDiff() => _realPose is { } real && _runner.TryGetBody(_root, out var sim) ? (real.Position - sim.Position).Length : (double?)null;

        public JsonObject Status()
        {
            var joints = new JsonArray();
            foreach (var j in _joints)
            {
                double sim = SimValue(j);
                bool has = _real.TryGetValue(j.RosName, out double real);
                joints.Add(new JsonObject
                {
                    ["name"] = j.RosName, ["kind"] = j.Kind == WorldJointKind.Hinge ? "hinge" : "slider",
                    ["real"] = has ? J.N(real) : null, ["sim"] = J.N(sim), ["diff"] = has ? J.N(real - sim) : null
                });
            }

            double? age = _lastMessage < 0 ? null : (Stopwatch.GetTimestamp() - _lastMessage) * 1000.0 / Stopwatch.Frequency;
            return new JsonObject
            {
                ["robot"] = _runner.World.Find(_root)?.Name, ["source"] = _ros != null ? _ros.Address.ToString() : "feed", ["connected"] = _ros?.Connected,
                ["joints_topic"] = JointsTopic, ["pose_topic"] = PoseTopic, ["messages"] = Messages, ["joints"] = joints,
                ["pose_diff_m"] = PoseDiff() is double pd ? J.N(pd) : null, ["age_ms"] = age is double a ? J.N(a) : null,
                ["diverged"] = _diverged, ["threshold_rad"] = J.N(ThresholdRad), ["threshold_m"] = J.N(ThresholdM),
                ["unknown"] = J.Strs(UnknownNames.OrderBy(x => x, StringComparer.Ordinal))
            };
        }

        /// <summary>
        /// Where the real robot's bodies are: the world's own bodies moved by forward kinematics — the base to the real pose
        /// (when one came), then each joint, outward, turned by real − simulated about its axis through its anchor.
        /// </summary>
        public Dictionary<SceneBody, (Vec3 Position, Quat Orientation)> Poses()
        {
            var bodies = Scene.Bodies.Where(InRobot).ToList();
            var start = (R: Quat.Identity, T: Vec3.Zero);
            if (_realPose is { } real && _runner.TryGetBody(_root, out var sim))
            {
                var r = (real.Orientation * sim.Orientation.Conjugate).Normalized();
                start = (r, real.Position - r.Rotate(sim.Position));
            }

            var move = new Dictionary<SceneBody, (Quat R, Vec3 T)>();
            var byWorld = _joints.ToDictionary(j => j.Id, j => j, StringComparer.Ordinal);
            var sceneJoints = Scene.Joints.Where(j => InRobot(j.ChildBody) && (j.ParentBody == null || InRobot(j.ParentBody))).ToList();
            var childOf = new HashSet<SceneBody>(sceneJoints.Where(j => j.ParentBody != null).Select(j => j.ChildBody));
            var queue = new Queue<SceneBody>();
            foreach (var b in bodies.Where(b => !childOf.Contains(b)))
            {
                move[b] = start;
                queue.Enqueue(b);
            }

            // joints held to the world turn their bodies about the world anchor (moved with the base)
            foreach (var j in sceneJoints.Where(j => j.ParentBody == null))
            {
                move[j.ChildBody] = Compose(Turn(j, start, j.AnchorP, j.AxisP), start);
            }

            while (queue.Count > 0)
            {
                var parent = queue.Dequeue();
                var tp = move[parent];
                foreach (var j in sceneJoints.Where(j => j.ParentBody == parent))
                {
                    if (move.ContainsKey(j.ChildBody)) continue;
                    var anchor = parent.Position + parent.Orientation.Rotate(j.AnchorP);
                    var axis = parent.Orientation.Rotate(j.AxisP);
                    move[j.ChildBody] = Compose(Turn(j, tp, anchor, axis), tp);
                    queue.Enqueue(j.ChildBody);
                }
            }

            var poses = new Dictionary<SceneBody, (Vec3, Quat)>();
            foreach (var b in bodies)
            {
                var m = move.TryGetValue(b, out var x) ? x : start;
                poses[b] = (m.R.Rotate(b.Position) + m.T, (m.R * b.Orientation).Normalized());
            }

            return poses;

            (Quat R, Vec3 T) Turn(SceneJoint j, (Quat R, Vec3 T) parentMove, Vec3 anchorNow, Vec3 axisNow)
            {
                if (!byWorld.TryGetValue(j.Id, out var wj) || !_real.TryGetValue(wj.RosName, out double realValue)) return (Quat.Identity, Vec3.Zero);
                double delta = realValue - j.Angle;
                var a = parentMove.R.Rotate(anchorNow) + parentMove.T;
                var u = parentMove.R.Rotate(axisNow).Normalized();
                if (wj.Kind != WorldJointKind.Hinge) return (Quat.Identity, u * delta);
                var r = Quat.FromAxisAngle(u, delta);
                return (r, a - r.Rotate(a));
            }
        }

        private static (Quat R, Vec3 T) Compose((Quat R, Vec3 T) outer, (Quat R, Vec3 T) inner) =>
            ((outer.R * inner.R).Normalized(), outer.R.Rotate(inner.T) + outer.T);

        public void Dispose() => _ros?.Dispose();
    }
}
