using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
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
    }
}
