using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Ros;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d18-2] Against a real ROS 2 (CI's ros2 job: ROS 2 Jazzy's rosbridge_server and tools/ros/sim_time_probe.py with
    /// use_sim_time, in a container; ROBOTWIN_ROSBRIDGE gives its address): the world's /clock goes into the ROS graph, and a
    /// ROS node on simulated time reports the simulation's seconds, not the wall clock's, and stops while the world stops.
    /// Without ROBOTWIN_ROSBRIDGE it says so and checks nothing (the stand-in server's tests are RosBridgeTests).
    /// </summary>
    public class RealRosTests
    {
        private readonly ITestOutputHelper _out;

        public RealRosTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public async Task ARealRosNodeOnSimTimeKeepsTheWorldsClock()
        {
            string? address = Environment.GetEnvironmentVariable("ROBOTWIN_ROSBRIDGE");
            if (string.IsNullOrEmpty(address))
            {
                _out.WriteLine("ROBOTWIN_ROSBRIDGE is not set: no real ROS 2 here (CI's ros2 job runs it)");
                return;
            }

            var world = WorldCatalog.Build("sarkac", PartLibrary.Default)!;
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            using var ros = new RosBridgeClient(new Uri(address));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var link = new RosWorldLink(ros, world, runner.Physics!);
            // a second connection listens, as another ROS client would (the world's link takes every message on its own)
            using var listener = new RosBridgeClient(new Uri(address));
            await listener.ConnectAsync(TimeSpan.FromSeconds(60));
            listener.Subscribe("/sim_time_probe", "std_msgs/msg/Float64");
            listener.Subscribe(RosWorldLink.ClockTopic, "rosgraph_msgs/msg/Clock");

            var probe = new List<(double Sim, double Node)>();
            double clockBack = -1;
            void Drain()
            {
                while (listener.TryReceive(out string topic, out JsonNode msg))
                {
                    if (topic == "/sim_time_probe") probe.Add((runner.Time, (double)msg["data"]!));
                    else if (topic == RosWorldLink.ClockTopic) clockBack = (long)msg["clock"]!["sec"]! + (long)msg["clock"]!["nanosec"]! * 1e-9;
                }
            }

            // 3 simulated seconds, paced at about real time so the node's timer has its ticks to fire on
            var wall = System.Diagnostics.Stopwatch.StartNew();
            while (runner.Time < 3.0 && wall.Elapsed.TotalSeconds < 60)
            {
                runner.Step(0.01);
                link.Step(runner.Time);
                Drain();
                await Task.Delay(10);
            }

            // the world stops: the node's time must stop with it
            int before = probe.Count;
            await Task.Delay(1500);
            Drain();
            int whileStopped = probe.Count - before;

            _out.WriteLine($"{probe.Count} probe readings over {runner.Time:0.00} simulated s in {wall.Elapsed.TotalSeconds:0.0} wall s; /clock back through ROS {clockBack:0.000} s; readings while stopped {whileStopped}");
            foreach (var (sim, node) in probe.Take(5).Concat(probe.Skip(Math.Max(0, probe.Count - 3)))) _out.WriteLine($"  world {sim:0.000} s · node {node:0.000} s");
            Assert.True(clockBack > 2.5, "the world's /clock comes back through the ROS graph");
            Assert.True(probe.Count >= 10, "the node on sim time ticks with the world's clock");
            Assert.All(probe, x => Assert.InRange(x.Node, 0, 3.1));   // simulated seconds, not the wall clock's 1.7·10⁹
            Assert.All(probe, x => Assert.InRange(x.Sim - x.Node, -0.05, 0.5));   // behind the world by the network's delay at most
            Assert.True(whileStopped <= 1, "with the world stopped, sim time stands still and the node's timer does not fire");
        }

        /// <summary>
        /// [d18-5] What MoveIt does to a controller, from a real ROS 2 node (tools/ros/trajectory_client.py): a
        /// FollowJointTrajectory goal to the world's arm through rosbridge's action bridge runs, its feedback comes, it
        /// succeeds, and the shoulder and the elbow stand where it asked.
        /// </summary>
        [Fact]
        public async Task ARealRosActionClientMovesTheArmAsMoveItWould()
        {
            string? address = Environment.GetEnvironmentVariable("ROBOTWIN_ROSBRIDGE");
            if (string.IsNullOrEmpty(address))
            {
                _out.WriteLine("ROBOTWIN_ROSBRIDGE is not set: no real ROS 2 here (CI's ros2 job runs it)");
                return;
            }

            var world = new WorldDocument();
            UrdfImport.Import(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "rw_arm4.urdf.xacro"), world);
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            using var ros = new RosBridgeClient(new Uri(address));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var link = new RosWorldLink(ros, world, runner.Physics!);
            using var listener = new RosBridgeClient(new Uri(address));
            await listener.ConnectAsync(TimeSpan.FromSeconds(60));
            listener.Subscribe("/trajectory_client_result", "std_msgs/msg/String");
            listener.Subscribe(RosWorldLink.JointStatesTopic, "sensor_msgs/msg/JointState");

            JsonNode? report = null, states = null;
            var wall = System.Diagnostics.Stopwatch.StartNew();
            while (report == null && wall.Elapsed.TotalSeconds < 120)
            {
                runner.Step(0.01);
                link.Step(runner.Time);
                while (listener.TryReceive(out string topic, out JsonNode msg))
                    if (topic == "/trajectory_client_result") report = JsonNode.Parse((string)msg["data"]!);
                    else if (topic == RosWorldLink.JointStatesTopic) states = msg;
                await Task.Delay(5);
            }

            // where the joints stand, as ROS hears it on /joint_states
            var angles = new Dictionary<string, double>();
            if (states != null)
            {
                var names = ((JsonArray)states["name"]!).Select(n => (string)n!).ToList();
                foreach (var j in new[] { "j2_shoulder", "j3_elbow" })
                    if (names.IndexOf(j) is int k && k >= 0) angles[j] = (double)states["position"]![k]!;
            }

            _out.WriteLine($"client: {report?.ToJsonString()}; goals {link.Goals}, results {string.Join(", ", link.GoalResults)}; shoulder {angles.GetValueOrDefault("j2_shoulder"):0.000}, elbow {angles.GetValueOrDefault("j3_elbow"):0.000} rad at {runner.Time:0.00} s");
            Assert.NotNull(report);
            Assert.True((bool)report!["accepted"]!);
            Assert.Equal(4, (int)report["status"]!);   // SUCCEEDED
            Assert.Equal(0, (int)report["error_code"]!);
            Assert.True((int)report["feedback"]! >= 5, "feedback ten times a second while it ran");
            Assert.True(angles.ContainsKey("j2_shoulder") && angles.ContainsKey("j3_elbow"), "joint_states came through ROS");
            Assert.InRange(angles["j2_shoulder"], 0.38, 0.42);
            Assert.InRange(angles["j3_elbow"], -0.62, -0.58);
        }

        /// <summary>
        /// [d18-5] MoveIt itself (tools/ros/moveit_demo.py, CI's ros2 job): move_group plans a joint goal for the world's arm
        /// with OMPL and executes it through RobotWin's FollowJointTrajectory server; the plan succeeds and the four joints
        /// stand where the goal put them, as ROS hears it on /joint_states. Without ROBOTWIN_MOVEIT it says so.
        /// </summary>
        [Fact]
        public async Task MoveItPlansAndRunsAGoalOnTheWorldsArm()
        {
            string? address = Environment.GetEnvironmentVariable("ROBOTWIN_ROSBRIDGE");
            if (string.IsNullOrEmpty(address) || Environment.GetEnvironmentVariable("ROBOTWIN_MOVEIT") != "1")
            {
                _out.WriteLine("ROBOTWIN_ROSBRIDGE or ROBOTWIN_MOVEIT is not set: no MoveIt here (CI's ros2 job runs it)");
                return;
            }

            var world = new WorldDocument();
            UrdfImport.Import(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "rw_arm4.urdf.xacro"), world);
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            using var ros = new RosBridgeClient(new Uri(address));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var link = new RosWorldLink(ros, world, runner.Physics!);
            using var listener = new RosBridgeClient(new Uri(address));
            await listener.ConnectAsync(TimeSpan.FromSeconds(60));
            listener.Subscribe("/moveit_client_result", "std_msgs/msg/String");
            listener.Subscribe(RosWorldLink.JointStatesTopic, "sensor_msgs/msg/JointState");

            JsonNode? report = null, states = null;
            var wall = System.Diagnostics.Stopwatch.StartNew();
            while (report == null && wall.Elapsed.TotalSeconds < 300)
            {
                runner.Step(0.01);
                link.Step(runner.Time);
                while (listener.TryReceive(out string topic, out JsonNode msg))
                    if (topic == "/moveit_client_result") report = JsonNode.Parse((string)msg["data"]!);
                    else if (topic == RosWorldLink.JointStatesTopic) states = msg;
                await Task.Delay(5);
            }

            // a moment more for /joint_states after the last point
            for (int i = 0; i < 50; i++)
            {
                runner.Step(0.01);
                link.Step(runner.Time);
                while (listener.TryReceive(out string topic, out JsonNode msg))
                    if (topic == RosWorldLink.JointStatesTopic) states = msg;
                await Task.Delay(5);
            }

            var goal = new Dictionary<string, double> { ["j1_yaw"] = 0.5, ["j2_shoulder"] = 0.3, ["j3_elbow"] = -0.8, ["j4_wrist"] = 0.2 };
            var angles = new Dictionary<string, double>();
            if (states != null)
            {
                var names = ((JsonArray)states["name"]!).Select(n => (string)n!).ToList();
                foreach (var j in goal.Keys)
                    if (names.IndexOf(j) is int k && k >= 0) angles[j] = (double)states["position"]![k]!;
            }

            _out.WriteLine($"MoveIt: {report?.ToJsonString()}; goals {link.Goals}, results {string.Join(", ", link.GoalResults)}; "
                + string.Join(", ", angles.Select(a => $"{a.Key} {a.Value:0.000}")) + $" rad at {runner.Time:0.00} s");
            Assert.NotNull(report);
            Assert.Equal(1, (int)report!["error_code"]!);   // MoveItErrorCodes.SUCCESS: planned and executed
            Assert.True((int)report["points"]! >= 2, "a planned trajectory");
            foreach (var (j, target) in goal)
            {
                Assert.True(angles.ContainsKey(j), j + " in joint_states");
                Assert.InRange(angles[j], target - 0.03, target + 0.03);
            }
        }

        /// <summary>
        /// [d18-5] Nav2 itself (tools/ros/nav2_demo.py, CI's ros2 job): its planner and controller drive the world's rover
        /// (rw_rover.urdf: /cmd_vel, /odom, /tf, /scan) to a NavigateToPose goal 1.3 m away; the goal succeeds and /odom puts
        /// the rover there, within Nav2's goal tolerance. Without ROBOTWIN_NAV2 it says so.
        /// </summary>
        [Fact]
        public async Task Nav2DrivesTheWorldsRoverToAGoal()
        {
            string? address = Environment.GetEnvironmentVariable("ROBOTWIN_ROSBRIDGE");
            if (string.IsNullOrEmpty(address) || Environment.GetEnvironmentVariable("ROBOTWIN_NAV2") != "1")
            {
                _out.WriteLine("ROBOTWIN_ROSBRIDGE or ROBOTWIN_NAV2 is not set: no Nav2 here (CI's ros2 job runs it)");
                return;
            }

            var world = new WorldDocument();
            UrdfImport.Import(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "rw_rover.urdf"), world);
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            using var ros = new RosBridgeClient(new Uri(address));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var link = new RosWorldLink(ros, world, runner.Physics!);
            using var listener = new RosBridgeClient(new Uri(address));
            await listener.ConnectAsync(TimeSpan.FromSeconds(60));
            listener.Subscribe("/nav2_client_result", "std_msgs/msg/String");
            listener.Subscribe(RosWorldLink.OdomTopic, "nav_msgs/msg/Odometry");

            JsonNode? report = null, odom = null;
            var wall = System.Diagnostics.Stopwatch.StartNew();
            while (report == null && wall.Elapsed.TotalSeconds < 420)
            {
                runner.Step(0.01);
                link.Step(runner.Time);
                while (listener.TryReceive(out string topic, out JsonNode msg))
                    if (topic == "/nav2_client_result") report = JsonNode.Parse((string)msg["data"]!);
                    else if (topic == RosWorldLink.OdomTopic) odom = msg;
                await Task.Delay(8);   // about real time: Nav2's controller runs at its rate on the world's clock
            }

            double x = odom != null ? (double)odom["pose"]!["pose"]!["position"]!["x"]! : double.NaN;
            double y = odom != null ? (double)odom["pose"]!["pose"]!["position"]!["y"]! : double.NaN;
            _out.WriteLine($"Nav2: {report?.ToJsonString()}; rover at ({x:0.000}, {y:0.000}) m at {runner.Time:0.00} s, twists {link.Bases.Sum(b => b.Twists)}");
            Assert.NotNull(report);
            Assert.Equal(4, (int)report!["status"]!);   // SUCCEEDED
            Assert.True(Math.Sqrt((x - 1.2) * (x - 1.2) + (y - 0.4) * (y - 0.4)) < 0.35, "the rover stands at the goal");
        }
    }
}
