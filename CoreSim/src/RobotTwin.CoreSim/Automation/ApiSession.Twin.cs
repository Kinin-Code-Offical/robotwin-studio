using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Ros;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ikiz-ros-canli] A real robot's live shadow: what the real robot publishes on ROS 2 (joint states, base pose) poses a
    /// see-through copy of the world's robot, beside the simulated one; the differences are kept and a parting is an event.
    /// </summary>
    public sealed partial class ApiSession
    {
        private TwinShadow? _twin;
        private Action<double>? _twinPump;

        /// <summary>The live shadow of this world (a reload ends it).</summary>
        private TwinShadow? Twin
        {
            get
            {
                if (_twin != null && !ReferenceEquals(_twin.Runner, Runner)) StopTwin();
                return _twin;
            }
        }

        private void AddTwinMethods()
        {
            Add("twin.shadow", "{object (the robot, or one of its parts), url? (rosbridge, ws://host:9090; without it the messages come by twin.feed), timeout_s=10 (the connection's), joints_topic=/joint_states, pose_topic? (PoseStamped, or Odometry when the name has odom), threshold_rad=0.05, threshold_m=0.05} → twin.status — the real robot's joint states and base pose pose a see-through copy of the world's robot (no physics, it touches nothing); render.frame draws it with shadow: true; a parting past the thresholds is the event twin_diverged, twin_back when they meet again (errors: connect_failed, not_found)", TwinStart);
            Add("twin.feed", "{message: {…} (a sensor_msgs/JointState, or a pose message), topic?=the joints topic} → twin.status — a message from the real robot given directly (a recording, or a robot without ROS)", TwinFeed);
            Add("twin.status", "{} → {robot, source, connected, joints_topic, pose_topic, messages, joints[{name, kind, real, sim, diff}], pose_diff_m, age_ms, error (why the ROS link was lost), server_error (what rosbridge last complained of), unreadable (messages passed over), diverged, threshold_rad, threshold_m, unknown[]} — the real robot beside the simulated one", _ => (Twin ?? throw NoTwin()).Status());
            Add("twin.stop", "{} → {stopped} — the shadow ends and its ROS link closes", _ => new JsonObject { ["stopped"] = StopTwin() });
        }

        private static ApiException NoTwin() => new ApiException(ApiException.NotFound, "no live shadow: twin.shadow first", "no_shadow");

        private JsonNode TwinStart(JsonObject? p)
        {
            var w = W;
            if (w.Physics == null) throw new ApiException(ApiException.Unsupported, "a live shadow needs the world's physics", "unsupported");
            string robot = J.ReqStr(p, "object");
            string? url = J.Str(p, "url");
            string joints = J.Str(p, "joints_topic") ?? RosWorldLink.JointStatesTopic;
            string? pose = J.Str(p, "pose_topic");
            double rad = J.Num(p, "threshold_rad", 1e-6, 10) ?? 0.05, m = J.Num(p, "threshold_m", 1e-6, 100) ?? 0.05;
            StopTwin();
            RosBridgeClient? ros = null;
            if (url != null)
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || (address.Scheme != "ws" && address.Scheme != "wss"))
                    throw ApiException.BadParam("url", "a rosbridge address, ws://host:9090");
                ros = new RosBridgeClient(address);
                try
                {
                    ros.ConnectAsync(TimeSpan.FromSeconds(J.Num(p, "timeout_s", 0.1, 120) ?? 10)).GetAwaiter().GetResult();
                }
                catch (Exception ex) when (ex is not ApiException)
                {
                    ros.Dispose();
                    throw new ApiException(ApiException.NotFound, url + " did not answer: " + Told.Of(ex).English, "connect_failed", "url");
                }
            }

            try
            {
                _twin = new TwinShadow(w, robot, ros, joints, pose, rad, m);
            }
            catch (ArgumentException ex)
            {
                ros?.Dispose();
                throw new ApiException(ApiException.NotFound, Told.Of(ex).English, "not_found", "object");
            }

            var twin = _twin;
            _twinPump = t => twin.Pump(t);
            w.AddPump(_twinPump);
            return twin.Status();
        }

        private JsonNode TwinFeed(JsonObject? p)
        {
            var twin = Twin ?? throw NoTwin();
            var message = J.Get(p, "message") as JsonObject ?? throw ApiException.BadParam("message", "a JointState {name[], position[]} or a pose message");
            string topic = J.Str(p, "topic") ?? twin.JointsTopic;
            if (!twin.Feed(topic, message.DeepClone()))
                throw ApiException.BadParam("message", topic == twin.JointsTopic || topic == twin.PoseTopic
                    ? "a JointState {name[], position[]} or a pose message" : $"a message on {twin.JointsTopic}" + (twin.PoseTopic != null ? " or " + twin.PoseTopic : string.Empty) + $", not on {topic}");
            twin.Pump(R.Time);
            return twin.Status();
        }

        private bool StopTwin()
        {
            if (_twin == null) return false;
            if (_twinPump != null) _twin.Runner?.RemovePump(_twinPump);
            _twin.Dispose();
            _twin = null;
            _twinPump = null;
            return true;
        }

        /// <summary>
        /// [ikiz-ros-canli] The real robot drawn over a colour picture, see-through: its bodies moved for a moment to where the
        /// real robot has them, pictured alone, then put back.
        /// </summary>
        private void DrawShadow(JsonObject reading, SimRunner r, Vec3 eye, Quat look, int w, int h, double fov, double max, Vec3? light, double exposure,
            double orthoHeight, (Vec3 Point, Vec3 Normal)? section, double alpha)
        {
            var twin = Twin ?? throw NoTwin();
            if (!(r is WorldRunner world)) throw NoTwin();
            var others = new HashSet<string>(world.World.Objects.Where(o => !twin.ObjectIds.Contains(o.Id)).Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            var poses = twin.Poses();
            var bodies = world.Physics!.ChainBodies(twin.ObjectIds);   // (the same bodies in the same order)
            JsonObject colour, ids;
            try
            {
                for (int i = 0; i < poses.Count; i++) (bodies[i].Body.Position, bodies[i].Body.Orientation) = (poses[i].Position, poses[i].Orientation);
                colour = RayCamera.Render(r, eye, look, w, h, fov, max, CameraOutput.Rgb, null, "render", null, false, light, exposure, default, orthoHeight, others, section, gpu: true);
                ids = RayCamera.Render(r, eye, look, w, h, fov, max, CameraOutput.Instance, null, "render", null, false, null, 1, default, orthoHeight, others, section, gpu: true);
            }
            finally
            {
                for (int i = 0; i < poses.Count; i++) (bodies[i].Body.Position, bodies[i].Body.Orientation) = (poses[i].Body.Position, poses[i].Body.Orientation);
            }

            var front = Convert.FromBase64String((string)reading["data"]!);
            var ghost = Convert.FromBase64String((string)colour["data"]!);
            var id = Convert.FromBase64String((string)ids["data"]!);
            int covered = 0;
            for (int i = 0; i < w * h && 3 * i + 2 < front.Length && 3 * i + 2 < ghost.Length && 2 * i + 1 < id.Length; i++)
            {
                if (id[2 * i] == 0 && id[2 * i + 1] == 0) continue;
                covered++;
                for (int c = 0; c < 3; c++) front[3 * i + c] = (byte)Math.Round(alpha * ghost[3 * i + c] + (1 - alpha) * front[3 * i + c]);
            }

            reading["data"] = Convert.ToBase64String(front);
            reading["shadow"] = new JsonObject { ["pixels"] = covered, ["alpha"] = J.N(alpha) };
        }
    }
}
