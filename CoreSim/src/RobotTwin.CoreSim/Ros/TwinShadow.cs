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
    /// [ikiz-golge] What a live shadow reads its robot from: the world, where its things stand (a run's, or a resting copy's), and
    /// where its events go. The headless runner is one (WorldRunner); the studio's world session is another, its state the
    /// run's while it runs and a still copy of the document's while it is stopped.
    /// </summary>
    public interface ITwinHost
    {
        WorldDocument World { get; }

        IWorldState? State { get; }

        void AddEvent(RunnerEvent e);
    }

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
        private readonly ITwinHost _host;
        private readonly RosBridgeClient? _ros;
        private readonly bool _ownsRos;
        private readonly List<WorldJoint> _joints;
        private readonly Dictionary<string, double> _real = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly string _root;
        private (Vec3 Position, Quat Orientation)? _realPose;
        private long _lastMessage = -1;
        private bool _diverged;

        public TwinShadow(ITwinHost host, string robot, RosBridgeClient? ros, string jointsTopic = "/joint_states", string? poseTopic = null,
            double thresholdRad = 0.05, double thresholdM = 0.05, bool ownsRos = true)
        {
            _host = host;
            _ros = ros;
            _ownsRos = ownsRos;   // [ikiz-golge] the studio keeps its link across runs: the shadow then leaves it open
            JointsTopic = jointsTopic;
            PoseTopic = poseTopic;
            ThresholdRad = thresholdRad;
            ThresholdM = thresholdM;
            var world = host.World;
            var named = world.Find(robot) ?? world.Objects.FirstOrDefault(o => string.Equals(o.Name, robot, StringComparison.OrdinalIgnoreCase));
            string? robotId = named?.Robot ?? world.Robots?.FirstOrDefault(r => r.Id == robot || string.Equals(r.Name, robot, StringComparison.OrdinalIgnoreCase))?.Id;
            if (robotId != null) ObjectIds = new HashSet<string>(world.Objects.Where(o => o.Robot == robotId).Select(o => o.Id), StringComparer.Ordinal);
            else if (named != null) ObjectIds = Articulation(world, named.Id);
            else throw new ArgumentException("no object or robot named " + robot);
            _joints = world.Joints.Where(j => j.Axial && ObjectIds.Contains(j.ObjectA) && (j.ObjectB == null || ObjectIds.Contains(j.ObjectB))).ToList();
            _root = State.ChainOf(ObjectIds).Base;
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
        public ITwinHost Host => _host;

        /// <summary>The headless runner it follows (null in the studio).</summary>
        public WorldRunner? Runner => _host as WorldRunner;

        public RosBridgeClient? Ros => _ros;

        /// <summary>The robot's joints the shadow turns (their ROS names are what the messages carry).</summary>
        public IReadOnlyList<WorldJoint> Joints => _joints;

        /// <summary>The object the robot stands on (its base), whose pose the real base pose sets.</summary>
        public string Root => _root;

        /// <summary>The time since the last message from the real robot (ms), null before any.</summary>
        public double? AgeMs => _lastMessage < 0 ? null : (Stopwatch.GetTimestamp() - _lastMessage) * 1000.0 / Stopwatch.Frequency;

        /// <summary>The largest difference now: a joint's (rad) and a slide's or the base's (m), and the joint it is at.</summary>
        public (double Rad, double M, string? Name) WorstNow => Messages == 0 ? (0, 0, null) : Worst();

        /// <summary>The ROS names of the joints past their threshold now.</summary>
        public IReadOnlyCollection<string> Apart()
        {
            var list = new List<string>();
            foreach (var j in _joints)
            {
                if (!_real.TryGetValue(j.RosName, out double real)) continue;
                double d = Math.Abs(real - SimValue(j));
                if (d > (j.Kind == WorldJointKind.Hinge ? ThresholdRad : ThresholdM)) list.Add(j.RosName);
            }

            return list;
        }
        public long Messages { get; private set; }
        public HashSet<string> UnknownNames { get; } = new HashSet<string>(StringComparer.Ordinal);

        private IWorldState State => _host.State!;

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

        /// <summary>
        /// A message from the real robot (from ROS, or given directly); false when it is neither the joints' nor the base's.
        /// A value that is no number leaves its joint, or the base, where it was: a real driver sends NaN for what it does not know.
        /// </summary>
        public bool Feed(string topic, JsonNode message)
        {
            if (topic == JointsTopic && RosJson.Field(message, "name") is JsonArray names && RosJson.Field(message, "position") is JsonArray positions)
            {
                for (int i = 0; i < names.Count && i < positions.Count; i++)
                {
                    string name = RosJson.Text(names[i]) ?? string.Empty;
                    double value = RosJson.Number(positions[i]);
                    if (double.IsNaN(value)) continue;
                    if (_joints.Any(j => j.RosName == name)) _real[name] = value;
                    else if (UnknownNames.Count < 1000) UnknownNames.Add(name);
                }
            }
            else if (topic == PoseTopic && (RosJson.Field(RosJson.Field(message, "pose"), "pose") ?? RosJson.Field(message, "pose")) is JsonObject pose && pose["position"] is JsonObject at)
            {
                var q = pose["orientation"] as JsonObject;
                var position = new Vec3(RosJson.Number(at, "x"), RosJson.Number(at, "y"), RosJson.Number(at, "z"));
                var turn = q == null ? Quat.Identity : new Quat(q.ContainsKey("w") ? RosJson.Number(q, "w") : 1, RosJson.Number(q, "x"), RosJson.Number(q, "y"), RosJson.Number(q, "z")).Normalized();
                double all = position.X + position.Y + position.Z + turn.W + turn.X + turn.Y + turn.Z;
                if (!double.IsNaN(all) && !double.IsInfinity(all)) _realPose = (position, turn);
            }
            else return false;

            Messages++;
            _lastMessage = Stopwatch.GetTimestamp();
            return true;
        }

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
            _host.AddEvent(over
                ? new RunnerEvent(simTime, "ikiz", RunnerEventKind.Warning, $"gerçek robot simülasyondan ayrıldı: {what}", Math.Max(worstRad, worstM))
                    { Code = EventCodes.TwinDiverged, English = $"the real robot has left the simulation: {what}" }
                : new RunnerEvent(simTime, "ikiz", RunnerEventKind.Info, "gerçek robot simülasyonla yeniden örtüşüyor")
                    { Code = EventCodes.TwinBack, English = "the real robot meets the simulation again" });
        }

        public bool Diverged => _diverged;

        private double SimValue(WorldJoint j) => State.JointValue(j.Id) ?? 0;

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

        private double? PoseDiff() => _realPose is { } real && _host.State?.PoseOf(_root) is { } sim ? (real.Position - sim.Position).Length : (double?)null;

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

            double? age = AgeMs;
            return new JsonObject
            {
                ["robot"] = _host.World.Find(_root)?.Name, ["source"] = _ros != null ? _ros.Address.ToString() : "feed", ["connected"] = _ros?.Connected,
                ["error"] = _ros?.Failure?.English, ["server_error"] = _ros?.ServerError, ["unreadable"] = _ros?.Unreadable ?? 0,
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
        public IReadOnlyList<(ChainBody Body, Vec3 Position, Quat Orientation)> Poses()
        {
            var chain = State.ChainOf(ObjectIds);
            var bodies = chain.Bodies;
            var start = (R: Quat.Identity, T: Vec3.Zero);
            if (_realPose is { } real && State.PoseOf(_root) is { } sim)
            {
                var r = (real.Orientation * sim.Orientation.Conjugate).Normalized();
                start = (r, real.Position - r.Rotate(sim.Position));
            }

            var move = new (Quat R, Vec3 T)?[bodies.Count];
            var byWorld = _joints.ToDictionary(j => j.Id, j => j, StringComparer.Ordinal);
            var childOf = new HashSet<int>(chain.Joints.Where(j => j.Parent >= 0).Select(j => j.Child));
            var queue = new Queue<int>();
            for (int i = 0; i < bodies.Count; i++)
            {
                if (childOf.Contains(i)) continue;
                move[i] = start;
                queue.Enqueue(i);
            }

            // joints held to the world turn their bodies about the world anchor (moved with the base)
            foreach (var j in chain.Joints.Where(j => j.Parent < 0))
            {
                move[j.Child] = Compose(Turn(j, start, j.Anchor, j.Axis), start);
            }

            while (queue.Count > 0)
            {
                int at = queue.Dequeue();
                var parent = bodies[at];
                var tp = move[at]!.Value;
                foreach (var j in chain.Joints.Where(j => j.Parent == at))
                {
                    if (move[j.Child] != null) continue;
                    var anchor = parent.Position + parent.Orientation.Rotate(j.Anchor);
                    var axis = parent.Orientation.Rotate(j.Axis);
                    move[j.Child] = Compose(Turn(j, tp, anchor, axis), tp);
                    queue.Enqueue(j.Child);
                }
            }

            return bodies.Select((b, i) =>
            {
                var m = move[i] ?? start;
                return (b, m.R.Rotate(b.Position) + m.T, (m.R * b.Orientation).Normalized());
            }).ToList();

            (Quat R, Vec3 T) Turn(ChainJoint j, (Quat R, Vec3 T) parentMove, Vec3 anchorNow, Vec3 axisNow)
            {
                if (!byWorld.TryGetValue(j.Id, out var wj) || !_real.TryGetValue(wj.RosName, out double realValue)) return (Quat.Identity, Vec3.Zero);
                double delta = realValue - j.Value;
                var a = parentMove.R.Rotate(anchorNow) + parentMove.T;
                var u = parentMove.R.Rotate(axisNow).Normalized();
                if (wj.Kind != WorldJointKind.Hinge) return (Quat.Identity, u * delta);
                var r = Quat.FromAxisAngle(u, delta);
                return (r, a - r.Rotate(a));
            }
        }

        private static (Quat R, Vec3 T) Compose((Quat R, Vec3 T) outer, (Quat R, Vec3 T) inner) =>
            ((outer.R * inner.R).Normalized(), outer.R.Rotate(inner.T) + outer.T);

        public void Dispose()
        {
            if (_ownsRos) _ros?.Dispose();
        }
    }
}
