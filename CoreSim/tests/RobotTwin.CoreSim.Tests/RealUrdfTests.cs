using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d10-11] The URDF fixtures as RobotWin reads them against ROS 2 itself (CI's ros2 job: ROS's xacro expands them,
    /// urdfdom's parser reads them, tools/ros/urdf_reference.py writes what it found; ROBOTWIN_URDF_REFERENCE is that folder):
    /// the same links and masses, the same joints with the same type, parent, child, origin, axis, limits and mimic, and the
    /// same geometry. Without the folder it says so and checks nothing.
    /// </summary>
    public class RealUrdfTests
    {
        private readonly ITestOutputHelper _out;

        public RealUrdfTests(ITestOutputHelper output) => _out = output;

        private static double[] Arr(JsonNode? n) => ((JsonArray)n!).Select(x => (double)x!).ToArray();

        private static void Near(double[] expected, Vec3 actual, string what) =>
            Assert.True(Math.Abs(expected[0] - actual.X) < 1e-9 && Math.Abs(expected[1] - actual.Y) < 1e-9 && Math.Abs(expected[2] - actual.Z) < 1e-9,
                $"{what}: ROS {string.Join(" ", expected)}, RobotWin {actual.X} {actual.Y} {actual.Z}");

        [Fact]
        public void TheFixturesReadAsRos2ReadsThem()
        {
            string? folder = Environment.GetEnvironmentVariable("ROBOTWIN_URDF_REFERENCE");
            if (string.IsNullOrEmpty(folder))
            {
                _out.WriteLine("ROBOTWIN_URDF_REFERENCE is not set: no ROS 2 reference here (CI's ros2 job makes it)");
                return;
            }

            var files = Directory.GetFiles(folder, "*.json");
            Assert.NotEmpty(files);
            foreach (var file in files)
            {
                var reference = JsonNode.Parse(File.ReadAllText(file))!;
                string name = (string)reference["file"]!;
                var robot = UrdfRobot.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
                var links = ((JsonArray)reference["links"]!).ToDictionary(l => (string)l!["name"]!, l => l!);
                var joints = ((JsonArray)reference["joints"]!).ToDictionary(j => (string)j!["name"]!, j => j!);
                Assert.Equal(links.Keys.OrderBy(x => x), robot.Links.Select(l => l.Name).OrderBy(x => x));
                Assert.Equal(joints.Keys.OrderBy(x => x), robot.Joints.Select(j => j.Name).OrderBy(x => x));
                foreach (var l in robot.Links)
                {
                    var r = links[l.Name];
                    Assert.True(Math.Abs((double)r["mass"]! - l.Mass) < 1e-9, $"{name} {l.Name} mass: ROS {r["mass"]}, RobotWin {l.Mass}");
                    var kinds = ((JsonArray)r["visuals"]!).Select(v => (string)v!["kind"]!).ToList();
                    Assert.Equal(kinds, l.Visuals.Select(v => v.Geometry.Kind.ToString().ToLowerInvariant()).ToList());
                }

                foreach (var j in robot.Joints)
                {
                    var r = joints[j.Name];
                    Assert.Equal((string)r["type"]!, j.Type);
                    Assert.Equal((string)r["parent"]!, j.Parent);
                    Assert.Equal((string)r["child"]!, j.Child);
                    Near(Arr(r["xyz"]), j.Origin.Xyz, $"{name} {j.Name} origin");
                    Near(Arr(r["rpy"]), j.Origin.Rpy, $"{name} {j.Name} rpy");
                    if (j.Type != "fixed") Near(Arr(r["axis"]), j.Axis, $"{name} {j.Name} axis");
                    if (r["lower"] is JsonValue lo && j.Type is "revolute" or "prismatic") Assert.True(Math.Abs((double)lo - (j.Lower ?? double.NaN)) < 1e-9, $"{name} {j.Name} lower");
                    if (r["upper"] is JsonValue hi && j.Type is "revolute" or "prismatic") Assert.True(Math.Abs((double)hi - (j.Upper ?? double.NaN)) < 1e-9, $"{name} {j.Name} upper");
                    Assert.Equal((string?)r["mimic"], j.Mimic);
                }

                _out.WriteLine($"{name}: {robot.Links.Count} links and {robot.Joints.Count} joints as ROS 2 reads them");
            }
        }
    }
}
