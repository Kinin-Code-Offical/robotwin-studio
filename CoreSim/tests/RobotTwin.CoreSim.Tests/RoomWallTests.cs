using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[oda-duvari] The walls round a bounded floor are things of the world: what is drawn stops a ball, holds water and sends a ray back, all at the same place.</summary>
    public class RoomWallTests
    {
        private readonly ITestOutputHelper _out;

        public RoomWallTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Room(double width, double depth, double height, bool endless)
        {
            var w = new WorldDocument();
            (w.Environment.Walls, w.Environment.Endless, w.Environment.Width, w.Environment.Depth, w.Environment.WallHeight) = (true, endless, width, depth, height);
            return w;
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(-1, 0)]
        [InlineData(0, 1)]
        [InlineData(0, -1)]
        public void ABallStopsAtTheWall(double x, double y)
        {
            const double r = 0.02;
            var w = Room(1.2, 0.8, 0.1, false);
            var ball = w.AddBody("sphere", 2 * r, 2 * r, 2 * r, new WorldPose(), "PLA");
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.Single(b => b.Tag == ball);
            body.Velocity = new Vec3(x, y, 0);
            double far = 0;
            for (int i = 0; i < 2000; i++)
            {
                p.Advance(1e-3, null);
                far = Math.Max(far, body.Position.X * x + body.Position.Y * y);
            }

            double wall = x != 0 ? 0.6 : 0.4;
            _out.WriteLine($"the ball's middle came to {far * 1000:F2} mm; the wall stands at {wall * 1000:F0}");
            Assert.InRange(far, wall - r - 1e-3, wall - r + 1e-3);
        }

        /// <summary>A floor without an end keeps nothing in, whatever its walls were set to before.</summary>
        [Fact]
        public void AnEndlessFloorStopsNothing()
        {
            var w = Room(1.2, 0.8, 0.1, true);
            var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose(), "PLA");
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.Single(b => b.Tag == ball);
            body.Velocity = new Vec3(1, 0, 0);
            for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
            Assert.True(body.Position.X > 1, $"{body.Position.X}");
        }

        /// <summary>Water poured on a floor with walls stands between them; without walls it runs on.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WaterStandsBetweenTheWalls(bool endless)
        {
            var w = Room(0.2, 0.2, 0.2, endless);   // higher than the splash of an 8 cm column let go
            w.Environment.AmbientC = 20;
            var lump = w.AddBody("box", 0.08, 0.08, 0.08, new WorldPose { Z = 0.002 }, "PLA");
            lump.Parameters["liquid"] = "water";
            lump.Parameters["liquid.spacing"] = "0.008";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var water = p.Liquids.Single().Body;
            int poured = water.Count;
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            double far = Enumerable.Range(0, water.Count).Max(i => Math.Max(Math.Abs(water.Position(i).X), Math.Abs(water.Position(i).Y)));
            _out.WriteLine($"{water.Count} of {poured} particles, the farthest {far * 1000:F0} mm from the middle");
            Assert.Equal(poured, water.Count);
            if (endless) Assert.True(far > 0.12, $"{far}");
            else Assert.True(far < 0.1, $"{far}");
        }

        /// <summary>A sensor of the API reads the wall where it stands, and over it nothing.</summary>
        [Theory]
        [InlineData(0, 0.1, 1.3)]
        [InlineData(90, 0.1, 1.1)]
        [InlineData(180, 0.1, 1.7)]
        [InlineData(270, 0.1, 0.9)]
        [InlineData(0, 0.35, double.NaN)]
        public void ARayMeetsTheWall(double yaw, double height, double distance)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true,\"environment\":{\"walls\":true,\"width\":3,\"depth\":2,\"wall_height\":0.3}}");
            string C(double v) => v.ToString(CultureInfo.InvariantCulture);
            Ok(s, "sensor.add", $"{{\"type\":\"lidar\",\"name\":\"l\",\"offset\":[0.2,-0.1,{C(height)}],\"rpy_deg\":[0,0,{C(yaw)}],\"samples\":3,\"angle_min\":-0.1,\"angle_max\":0.1,\"range_max\":5,\"noise\":0}}");
            var ranges = Ok(s, "sensor.read", "{\"name\":\"l\"}")["ranges"]!.AsArray().Select(x => (double?)x).ToList();
            _out.WriteLine(string.Join(" ", ranges));
            if (double.IsNaN(distance)) Assert.DoesNotContain(ranges, x => x is > 0 and < 4.9);
            else Assert.Contains(ranges, x => x is { } v && Math.Abs(v - distance) < 1e-3);
        }

        private static JsonNode Ok(ApiSession s, string method, string args)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }
    }
}
