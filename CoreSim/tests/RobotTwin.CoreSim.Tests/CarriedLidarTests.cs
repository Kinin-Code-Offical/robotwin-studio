using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[arac-lidar] A LiDAR module on a vehicle or on a bare circuit is the one a world has: it turns, sees, and talks on its wires.</summary>
    public class CarriedLidarTests
    {
        private readonly ITestOutputHelper _out;

        public CarriedLidarTests(ITestOutputHelper output) => _out = output;

        private const double RoomX = 3.2, RoomY = 2.4;

        /// <summary>A rover standing still in a walled room of 3.2 × 2.4 m, its LiDAR on a 5 V supply of its own.</summary>
        private static (Schematic Sch, SchematicPart Lidar) Rover(string preset, bool asModule = false, double wallHeight = 0.3)
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            foreach (var key in sch.Parts.SelectMany(p => p.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => (p, kv.Key))).ToList()) key.p.Parameters.Remove(key.Key);
            var lidar = Powered(sch, lib, preset);
            var doc = new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" };
            if (asModule) doc.Modules.Add(new ModuleMount { RefDes = lidar.RefDes, X = 0.02, Y = -0.01, Rotation = 90 });
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, doc);
            sch.Assembly.World = new WorldSpec { Width = RoomX, Depth = RoomY, WallHeight = wallHeight };
            return (sch, lidar);
        }

        private static SchematicPart Powered(Schematic sch, PartLibrary lib, string preset)
        {
            var lidar = sch.AddPart(lib, preset, new GridPoint(200, 200));
            var v = sch.AddPart(lib, "dc-source", new GridPoint(240, 200));
            v.Parameters["voltage"] = preset == "lidar-16ch" ? "12" : "5";
            foreach (var pin in new[] { "VCC", "MOTOCTL" }) VehicleTemplates.Tie(sch, lib, lidar, pin, "LIDAR_V");
            VehicleTemplates.Tie(sch, lib, v, "+", "LIDAR_V");
            VehicleTemplates.Tie(sch, lib, lidar, "GND", "GND");
            VehicleTemplates.Tie(sch, lib, v, "-", "GND");
            return lidar;
        }

        /// <summary>From a point in the room along a bearing, to the wall it meets.</summary>
        private static double ToWall(Vec3 from, Vec3 dir)
        {
            double t = double.PositiveInfinity;
            if (dir.X > 1e-12) t = Math.Min(t, (RoomX / 2 - from.X) / dir.X);
            if (dir.X < -1e-12) t = Math.Min(t, (-RoomX / 2 - from.X) / dir.X);
            if (dir.Y > 1e-12) t = Math.Min(t, (RoomY / 2 - from.Y) / dir.Y);
            if (dir.Y < -1e-12) t = Math.Min(t, (-RoomY / 2 - from.Y) / dir.Y);
            return t;
        }

        /// <summary>Each range of the last turn against the room's: the mean and the spread of the difference, and how many came back.</summary>
        private (double Mean, double Sd, int Count, int Of) AgainstRoom(VehicleRunner r, LidarUnit unit)
        {
            var scan = r.Carried!.Scan(unit.RefDes)!.Scan;
            var (foot, q) = r.Mechanics!.FootOf(unit.RefDes);
            var from = foot + q.Rotate(unit.Centre);
            var off = new List<double>();
            for (int i = 0; i < scan.Ranges.Length; i++)
            {
                if (float.IsNaN(scan.Ranges[i])) continue;
                double a = -scan.AnglesDeg[i] * Math.PI / 180, e = scan.ElevationsDeg[i] * Math.PI / 180;
                var dir = q.Rotate(new Vec3(Math.Cos(e) * Math.Cos(a), Math.Cos(e) * Math.Sin(a), Math.Sin(e)));
                off.Add(scan.Ranges[i] / ToWall(from, dir) - 1);
            }

            double mean = off.DefaultIfEmpty(double.NaN).Average(), sd = Math.Sqrt(off.Sum(x => (x - mean) * (x - mean)) / Math.Max(1, off.Count - 1));
            _out.WriteLine($"{unit.Scanner.Spec.Id}: {off.Count}/{scan.Ranges.Length} came back, off by {mean * 100:F2} % ± {sd * 100:F2} %");
            return (mean, sd, off.Count, scan.Ranges.Length);
        }

        [Theory]
        [InlineData("lidar-a1", false)]
        [InlineData("lidar-ld06", false)]
        [InlineData("lidar-ld06", true)]
        public void ARoverMeasuresTheRoomItStandsIn(string preset, bool asModule)
        {
            var (sch, lidar) = Rover(preset, asModule);
            Assert.Equal(!asModule, sch.Assembly!.Sensors.Any(s => s.RefDes == lidar.RefDes && s.Kind == SensorKind.Lidar));
            using var r = new VehicleRunner(sch);
            var unit = Assert.Single(r.Carried!.Lidars);
            double noise = Math.Max(unit.Scanner.Spec.RangeNoiseFraction, unit.Scanner.Spec.RangeNoiseFloor / 1.2) + 0.002;
            r.Step(0.6);
            foreach (double yaw in new[] { 0, 30, 200 })
            {
                r.Mechanics!.Body.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, yaw * Math.PI / 180);
                r.Step(0.5);   // two whole turns in the new heading at least
                var (mean, sd, count, of) = AgainstRoom(r, unit);
                Assert.True(count > of * 0.97, $"{count} of {of} came back");
                Assert.InRange(mean, -0.003, 0.003);
                Assert.InRange(sd, 0, noise);
            }
        }

        /// <summary>The bytes a module sends on its TX pin, read off the pin's voltage as 8N1.</summary>
        private static List<byte> Listen(SimRunner r, string refDes, double baud, double seconds)
        {
            var line = new List<(double At, bool High)>();
            void Watch(double t) => line.Add((t, r.Compiled!.PinVoltage(r.Simulator!, refDes, "TX") > 1.5));
            r.Simulator!.Observe(Array.Empty<int>(), Watch);
            r.Step(seconds);
            r.Simulator.StopObserving(Watch);
            var bytes = new List<byte>();
            double bit = 1 / baud;
            int k = 0;
            bool At(double t)
            {
                while (k + 1 < line.Count && line[k + 1].At <= t) k++;
                return line[k].High;
            }

            for (int i = 1; i < line.Count; i++)
            {
                if (!line[i - 1].High || line[i].High) continue;   // a start bit's edge
                double start = line[i - 1].At;
                k = i;
                int value = 0;
                for (int b = 0; b < 8; b++)
                    if (At(start + (b + 1.5) * bit)) value |= 1 << b;
                if (!At(start + 9.5 * bit)) continue;   // it began listening in the middle of a byte
                bytes.Add((byte)value);
                while (i + 1 < line.Count && line[i + 1].At < start + 9.5 * bit) i++;
            }

            return bytes;
        }

        /// <summary>An LD06's whole packets among them: its points' bearings (°), distances (mm) and strengths.</summary>
        private static List<(double Deg, int Mm, int Strength)> Points(List<byte> bytes)
        {
            var points = new List<(double, int, int)>();
            var b = bytes.ToArray();
            for (int i = 0; i + 47 <= b.Length; i++)
            {
                if (b[i] != 0x54 || b[i + 1] != 0x2C || Ld06Encoder.Crc(b.Skip(i).Take(46).ToArray(), 46) != b[i + 46]) continue;
                int U(int at) => b[i + at] | b[i + at + 1] << 8;
                double from = U(4) / 100.0, to = U(42) / 100.0, span = (to - from + 360) % 360;
                for (int k = 0; k < 12; k++) points.Add(((from + span * k / 11) % 360, U(6 + 3 * k), b[i + 8 + 3 * k]));
                i += 46;
            }

            return points;
        }

        [Fact]
        public void AnLd06OnARoverSendsTheRoomDownItsWire()
        {
            var (sch, lidar) = Rover("lidar-ld06");
            using var r = new VehicleRunner(sch);
            r.Step(0.3);
            var points = Points(Listen(r, lidar.RefDes, Ld06Encoder.Baud, 0.21));
            var unit = Assert.Single(r.Carried!.Lidars);
            var (foot, q) = r.Mechanics!.FootOf(lidar.RefDes);
            var from = foot + q.Rotate(unit.Centre);
            var off = points.Select(p => p.Mm / 1000.0 / ToWall(from, q.Rotate(new Vec3(Math.Cos(-p.Deg * Math.PI / 180), Math.Sin(-p.Deg * Math.PI / 180), 0))) - 1).ToList();
            _out.WriteLine($"{points.Count} points in 0.21 s, off by {off.Average() * 100:F2} %, at most {off.Max(Math.Abs) * 100:F1} %");
            Assert.InRange(points.Count, 4500 * 0.21 - 30, 4500 * 0.21 + 12);
            Assert.InRange(off.Average(), -0.003, 0.003);
            Assert.All(off, o => Assert.InRange(o, -0.06, 0.06));
        }

        /// <summary>On the bench there is nothing around: it turns and talks all the same, each point without a return; and it stops with its supply.</summary>
        [Fact]
        public void OnTheBenchItTurnsAndStopsWithItsSupply()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            var lidar = Powered(sch, lib, "lidar-ld06");
            VehicleTemplates.Tie(sch, lib, sch.AddPart(lib, "gnd", new GridPoint(0, 60)), "GND", "GND");
            using var r = new CircuitRunner(sch);
            Assert.False(r.Sensors.Read(lidar.RefDes)["valid"]!.GetValue<bool>());   // not one turn yet
            r.Step(0.3);
            var points = Points(Listen(r, lidar.RefDes, Ld06Encoder.Baud, 0.1));
            Assert.InRange(points.Count, 400, 462);
            Assert.All(points, p => Assert.Equal((0, 0), (p.Mm, p.Strength)));
            var said = r.Sensors.Read(lidar.RefDes);
            Assert.True(said["valid"]!.GetValue<bool>());
            Assert.Equal((0, 450), (said["hits"]!.GetValue<int>(), said["ranges"]!.AsArray().Count));
            var source = r.Compiled!.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.VoltageSource>().Single();
            source.Waveform = new RobotTwin.CoreSim.Analog.DcWaveform(3);   // under what it turns on
            r.Step(0.05);
            Assert.Empty(Listen(r, lidar.RefDes, Ld06Encoder.Baud, 0.05));
            Assert.False(r.Sensors.Read(lidar.RefDes)["powered"]!.GetValue<bool>());
            source.Waveform = new RobotTwin.CoreSim.Analog.DcWaveform(5);
            r.Step(0.15);
            Assert.True(r.Sensors.Read(lidar.RefDes)["valid"]!.GetValue<bool>());
            Assert.NotEmpty(Points(Listen(r, lidar.RefDes, Ld06Encoder.Baud, 0.05)));
        }

        /// <summary>`sensor.list` has it as a LiDAR on the vehicle, and its reading is an added LiDAR's: the same names, the same bearings.</summary>
        [Theory]
        [InlineData("lidar-a1", 1)]
        [InlineData("lidar-16ch", 16)]
        public void ItReadsAsAnAddedLidarDoes(string preset, int layers)
        {
            var (sch, lidar) = Rover(preset);
            using var r = new VehicleRunner(sch);
            r.Step(0.5);
            var told = Assert.Single(r.Sensors.List(), s => (string?)s!["name"] == lidar.RefDes)!;
            Assert.Equal(("lidar", "vehicle", layers), ((string?)told["type"], (string?)told["object"], told["layers"]!.GetValue<int>()));
            var own = r.Sensors.Read(lidar.RefDes);
            int n = own["ranges"]!.AsArray().Count / layers;
            var unit = Assert.Single(r.Carried!.Lidars);
            var (foot, q) = r.Mechanics!.FootOf(lidar.RefDes);
            r.TryGetBody("vehicle", out var car);
            var at = q.InverseRotate(foot + q.Rotate(unit.Centre) - car.Position);
            r.Sensors.Add(new SensorSpec
            {
                Name = "added", Type = "lidar", Object = "vehicle", Offset = at,
                Params = new JsonObject
                {
                    ["samples"] = n, ["layers"] = layers, ["angle_min"] = -Math.PI, ["angle_max"] = -Math.PI + (n - 1) * 2 * Math.PI / n, ["range_max"] = 12,
                    ["vfov_deg"] = layers > 1 ? 30 : 0
                }
            });
            var added = r.Sensors.Read("added");
            foreach (var key in added.Select(kv => kv.Key)) Assert.True(own.ContainsKey(key), key);
            Assert.Equal(added["angle_increment"]!.GetValue<double>(), own["angle_increment"]!.GetValue<double>(), 6);
            var a = own["ranges"]!.AsArray();
            var b = added["ranges"]!.AsArray();
            Assert.Equal(b.Count, a.Count);
            var off = Enumerable.Range(0, a.Count).Where(i => a[i] is JsonValue && b[i] is JsonValue).Select(i => a[i]!.GetValue<double>() / b[i]!.GetValue<double>() - 1).ToList();
            int only = Enumerable.Range(0, a.Count).Count(i => a[i] is JsonValue != b[i] is JsonValue);
            _out.WriteLine($"{preset}: {off.Count} of {a.Count} both, {only} one of the two; mean {off.Average() * 100:F2} %, {off.Count(o => Math.Abs(o) > 0.06)} over 6 %");
            Assert.InRange(off.Average(), -0.005, 0.005);
            Assert.InRange(only, 0, a.Count * 0.03);
            Assert.InRange(off.Count(o => Math.Abs(o) > 0.06), 0, off.Count * 0.02);   // at an edge the two beams part
        }

        /// <summary>A crate pushed in front of it is seen where it stands now, the walls it hides are not; the vehicle's own body never is.</summary>
        [Fact]
        public void ItSeesWhatMoves()
        {
            var (sch, lidar) = Rover("lidar-ld06");
            sch.Assembly!.World!.Obstacles.Add(new WorldObstacle { Shape = "box", X = 0.8, Y = 0, SizeX = 0.2, SizeY = 0.2, Height = 0.3, Dynamic = true, Mass = 1, Material = "wood" });
            using var r = new VehicleRunner(sch);
            r.Step(0.4);
            double Ahead()
            {
                var o = r.Sensors.Read(lidar.RefDes);
                var ranges = o["ranges"]!.AsArray();
                return ranges[ranges.Count / 2]!.GetValue<double>();   // straight ahead
            }

            var unit = Assert.Single(r.Carried!.Lidars);
            double X() => r.Mechanics!.FootOf(unit.RefDes).Position.X;
            double first = Ahead();
            Assert.InRange(first - (0.7 - X()), -0.05, 0.05);
            r.SetPose("movable:0", new Vec3(1.2, 0, 0.15), null, true);
            r.Step(0.25);
            double then = Ahead();
            _out.WriteLine($"the crate at {first:F3} m, then at {then:F3} m");
            Assert.InRange(then - (1.1 - X()), -0.06, 0.06);
        }

        [Theory]
        [InlineData(0.08, true)]
        [InlineData(0.30, false)]
        public void ItSaysWhenItsBeamsPassOverTheWalls(double wall, bool over)
        {
            var (sch, lidar) = Rover("lidar-a1", wallHeight: wall);
            using var r = new VehicleRunner(sch);
            var told = r.DrainEvents().Where(e => e.Code == EventCodes.LidarOverWalls).ToList();
            foreach (var e in told) _out.WriteLine(e.Message + " | " + e.English);
            Assert.Equal(over ? 1 : 0, told.Count);
            r.Step(0.5);
            Assert.Equal(over, r.Sensors.Read(lidar.RefDes)["hits"]!.GetValue<int>() == 0);
        }

        /// <summary>The vehicle taken into a world: its LiDAR as high over the deck as its mount says, on a post, and its scan the room's again.</summary>
        [Fact]
        public void TakenIntoAWorldItStandsOnItsPost()
        {
            var lib = PartLibrary.Default;
            var (sch, lidar) = Rover("lidar-ld06");
            var w = ProjectAssembly.Build(new RobotTwin.CoreSim.Formats.ProjectPackage { Schematic = sch }, lib);
            var part = w.Objects.Single(o => o.PartId == SensingParts.LidarId);
            var post = w.Objects.Single(o => o.ProjectRef != null && o.ProjectRef.EndsWith("sensör-ayağı-" + lidar.RefDes, StringComparison.Ordinal));
            Assert.Equal(0.03, post.SizeZ, 6);
            Assert.Equal(part.Pose.Z, post.Pose.Z + 0.03, 6);
            using var r = new WorldRunner(w);
            Assert.Contains(r.Sensors.All, s => s.Name == part.Id + ".lidar" && s.Type == "lidar");
        }

        /// <summary>A model of three walls about a hollow: its hull would close the mouth, the beam goes in to the back wall.</summary>
        [Fact]
        public void ItLooksIntoAHollowModel()
        {
            var (sch, lidar) = Rover("lidar-ld06");
            // open towards the car: a back wall 0.4 m behind the mouth and a side on each hand, 0.3 m high
            var niche = VisualMeshes.Boxes(new[]
            {
                (new Vec3(0.2, 0, 0.15), Quat.Identity, new Vec3(0.02, 0.4, 0.3)), (new Vec3(0, 0.19, 0.15), Quat.Identity, new Vec3(0.4, 0.02, 0.3)),
                (new Vec3(0, -0.19, 0.15), Quat.Identity, new Vec3(0.4, 0.02, 0.3))
            });
            sch.Assembly!.World!.MeshObstacles.Add(new WorldMeshObstacle { Name = "Niche", Mesh = niche.ToEmbedded(), X = 1, Y = 0 });
            using var r = new VehicleRunner(sch);
            r.Step(0.4);
            var ranges = r.Sensors.Read(lidar.RefDes)["ranges"]!.AsArray();
            double ahead = ranges[ranges.Count / 2]!.GetValue<double>(), x = r.Mechanics!.FootOf(lidar.RefDes).Position.X;
            double back = r.Mechanics.Arena.MeshObstacles[0].Bounds.Max.X - 0.02;
            _out.WriteLine($"the back wall at {back - x:F3} m, seen at {ahead:F3} m");
            Assert.InRange(ahead - (back - x), -0.06, 0.06);
        }
    }
}
