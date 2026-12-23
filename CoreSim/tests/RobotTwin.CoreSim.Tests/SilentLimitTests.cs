using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sessiz-sinir] A number a body is given is the one the physics runs with. A wall under 0.5 mm was built 0.5 mm (a 0.1 mm drink
    /// can five times as heavy), a hole under 2 mm was 2 mm, a servo's arm under 2 mm the same and its rod 20 mm at least, and the API
    /// and the panels took the number without a word. One table says what each takes: the API and the panels refuse by it, the world's
    /// check names what an older file has outside it.
    /// </summary>
    public class SilentLimitTests
    {
        private readonly ITestOutputHelper _out;

        public SilentLimitTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.02 };

        private static WorldObject Can(WorldDocument w, double wall)
        {
            var s = w.AddBody("box", 0.06, 0.06, 0.12, new WorldPose(), "Aluminum 6061");
            s.Parameters["shell"] = "true";
            s.Parameters["wall"] = wall.ToString("R", CultureInfo.InvariantCulture);
            return s;
        }

        /// <summary>A 60 × 60 × 120 mm can: its floor and four sides of the wall asked for, and nothing more.</summary>
        [Theory]
        [InlineData(0.0001)]
        [InlineData(0.0003)]
        [InlineData(0.002)]
        public void AWallIsAsThickAsAsked(double t)
        {
            var w = new WorldDocument();
            var can = Can(w, t);
            Assert.Equal(t, WorldPhysics.WallOf(can));
            double closed = 0.06 * 0.06 * t + (0.06 * 0.06 - (0.06 - 2 * t) * (0.06 - 2 * t)) * (0.12 - t);
            Assert.Equal(closed, WorldPhysics.MaterialVolume(can), closed * 1e-9);
        }

        /// <summary>What falls into a thin can stays in it: a 20 mm steel ball from 0.3 m, 2.4 m/s on a floor thinner than what it moves in a step.</summary>
        [Theory]
        [InlineData(0.0001, true)]
        [InlineData(0.0001, false)]
        [InlineData(0.0003, false)]
        public void WhatFallsIntoAThinCanStaysInIt(double t, bool fixedCan)
        {
            var w = new WorldDocument();
            var can = Can(w, t);
            can.IsStatic = fixedCan;
            var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { X = 0.012, Z = 0.3 }, "Steel");
            ball.MassKg = 0.0329;
            var p = WorldPhysics.Build(w, Geometry, null);
            double low = 1, wide = 0;
            for (int i = 0; i < 1500; i++)
            {
                p.Advance(0.001, null);
                var at = p.PoseOf(ball.Id)!.Value.Position - p.PoseOf(can.Id)!.Value.Position;
                if (i < 260) continue;
                low = Math.Min(low, at.Z);
                wide = Math.Max(wide, Math.Max(Math.Abs(at.X), Math.Abs(at.Y)));
            }

            _out.WriteLine($"{t * 1000} mm: the ball's underside at least {(low - t) * 1000:0.000} mm over the floor, {wide * 1000:0.00} mm off the middle at most");
            Assert.True(low > t / 2, $"the ball went into the floor: {(low - t) * 1000:0.000} mm");
            Assert.True(wide < 0.021, $"the ball went through a wall: {wide * 1000:0.0} mm");
        }

        /// <summary>A 1.5 mm hole is 1.5 mm: a servo's arm and rod are as long as asked too.</summary>
        [Fact]
        public void AHoleAndAServosArmAreAsAsked()
        {
            var w = new WorldDocument();
            var can = Can(w, 0.001);
            can.Parameters["holes"] = "+x,-y";
            can.Parameters["hole"] = "0.0015";
            can.Parameters["hole.-y.size"] = "0.0008";
            var size = new Vec3(can.SizeX, can.SizeY, can.SizeZ);
            Assert.Equal(0.0015, WorldPhysics.Hole(can, size, 0).Size);
            Assert.Equal(0.0008, WorldPhysics.Hole(can, size, 3).Size);

            var wing = w.AddBody("wing", 0.02, 0.1, 0.002, new WorldPose { Z = 1 }, "Balsa");
            wing.IsStatic = true;
            foreach (var (key, value) in new[] { ("control", "elevator"), ("control.linkage", "pushrod"), ("control.horn", "0.0015"), ("control.arm", "0.0018"), ("control.rod", "0.012"), ("control.torque", "0.004") })
                wing.Parameters[key] = value;
            var link = WorldPhysics.Build(w, Geometry, null).LinkageOf(wing.Id)!;
            Assert.Equal((0.0015, 0.0018, 0.012, 0.004), (link.HornRadius, link.ControlArm, link.RodLength, link.StallTorque));
        }

        /// <summary>Every key with a range: what lies outside is refused through the API with its range, what lies on its ends is taken.</summary>
        [Fact]
        public void WhatIsOutsideARangeIsRefusedAndItsEndsAreTaken()
        {
            using var s = new ApiSession();
            JsonObject Send(string method, JsonObject args) => JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!.AsObject();
            Send("world.load", new JsonObject { ["example"] = "empty", ["world"] = true });
            JsonObject Add(string key, double value) => Send("world.edit", new JsonObject
            {
                ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_body", ["shape"] = "box", ["size"] = new JsonArray(0.05, 0.05, 0.05), ["params"] = new JsonObject { [key] = value } })
            });
            foreach (var (key, range) in BodyParameters.Ranges.Select(r => (r.Key, r.Value)).Append(("hole.-x.size", BodyParameters.Ranges["hole"])))
            {
                double off = Math.Max(1e-7, 0.01 * (range.Max - range.Min));
                foreach (double value in new[] { range.Min - Math.Max(1e-7, Math.Abs(range.Min) * 0.1), range.Max + off })
                    Assert.True((string?)Add(key, value)["error"]?["data"]?["reason"] == "out_of_range", $"{key} = {value} was taken");
                foreach (double value in new[] { range.Min, range.Max })
                    Assert.True(Add(key, value)["error"] == null, $"{key} = {value} was refused");
            }
        }

        /// <summary>A number outside its range in an older file runs as the nearest end, and the world's check says so.</summary>
        [Fact]
        public void AFilesNumberOutsideItsRangeIsSaid()
        {
            var w = new WorldDocument();
            var can = Can(w, 0.000001);
            can.Name = "Kutu";
            can.Parameters["hole.+x.size"] = "0.004";   // within
            var warned = WorldCompiler.Compile(w, PartLibrary.Default, _ => 0.2).Compiled.Warnings.Where(x => x.Contains("aralık dışında")).ToList();
            Assert.Equal(new[] { "Kutu: 'wall' için 1E-06 aralık dışında; benzetim 1E-05 kullanıyor." }, warned);
            Assert.Equal(1e-5, WorldPhysics.WallOf(can));
        }

        /// <summary>No number of a body is held within limits of its own where it is read: the limits are the table's.</summary>
        [Fact]
        public void ThePhysicsKeepsNoLimitsOfItsOwn()
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "CoreSim", "src", "RobotTwin.CoreSim", "Sandbox"))) dir = Path.GetDirectoryName(dir);
            var own = new Regex(@"Math\.(?:Max|Min)\([-\d.e]+, (?:Math\.(?:Max|Min)\([-\d.e]+, )?(?:\(int\))?(?:Math\.Round\()?Param\(");
            var found = Directory.GetFiles(Path.Combine(dir!, "CoreSim", "src", "RobotTwin.CoreSim", "Sandbox"), "*.cs", SearchOption.AllDirectories)
                .SelectMany(f => File.ReadAllLines(f).Select((l, i) => (Line: l, At: Path.GetFileName(f) + ":" + (i + 1)))).Where(x => own.IsMatch(x.Line)).Select(x => x.At + " " + x.Line.Trim()).ToList();
            Assert.True(found.Count == 0, string.Join("\n", found));
        }
    }
}
