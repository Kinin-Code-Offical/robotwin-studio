using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[arac-yerlesim] Where a vehicle's parts sit: found for a part added later, moved and tilted through the API, and what the sensors make of it.</summary>
    public sealed class VehiclePlacesTests : IDisposable
    {
        private const double RoomX = 3.2, RoomY = 2.4;
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "robotwin-yer-" + Guid.NewGuid().ToString("N"))).FullName;

        public VehiclePlacesTests(ITestOutputHelper output) => _out = output;

        public void Dispose() => Directory.Delete(_dir, true);

        private static JsonNode? Call(ApiSession s, string method, string p) => s.Call(method, (JsonObject)JsonNode.Parse(p)!);

        private static ApiException Refused(ApiSession s, string ops) => Assert.Throws<ApiException>(() => Call(s, "circuit.edit", "{\"ops\": [" + ops + "]}"));

        /// <summary>The obstacle avoider with nothing on its board, at rest in the middle of a room, nothing driving it.</summary>
        private static Schematic Still(double wall = 0.3)
        {
            var sch = VehicleTemplates.ObstacleAvoider(Lib);
            foreach (var part in sch.Parts)
                foreach (var key in part.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => kv.Key).ToList()) part.Parameters.Remove(key);
            (sch.Assembly!.Arena, sch.Assembly.World) = ("custom", new WorldSpec { Width = RoomX, Depth = RoomY, WallHeight = wall });
            return sch;
        }

        private static SchematicPart Added(Schematic sch, string part)
        {
            var p = sch.AddPart(Lib, part, new GridPoint(120, 40 + 10 * sch.Parts.Count));
            VehicleTemplates.Tie(sch, Lib, p, "VCC", "5V");
            VehicleTemplates.Tie(sch, Lib, p, "GND", "GND");
            return p;
        }

        private static SensorLink Link(VehicleRunner r, SchematicPart p) => r.Mechanics!.Sensors.Single(s => s.Mount.RefDes == p.RefDes);

        [Theory]
        [InlineData("line-follower")]
        [InlineData("obstacle-avoider")]
        [InlineData("quadcopter")]
        public void AReadyVehicleStaysAsItIs(string name)
        {
            var sch = VehicleRunner.Template(name, Lib)!;
            Assert.Same(sch.Assembly, sch.Assembly!.Placed(sch, Lib));
        }

        [Fact]
        public void ARangerAddedToAVehicleMeasures()
        {
            var sch = Still();
            var (one, two) = (Added(sch, "hc-sr04"), Added(sch, "hc-sr04"));
            string before = System.Text.Json.JsonSerializer.Serialize(sch.Assembly);
            using var r = new VehicleRunner(sch);
            r.Step(0.3);
            Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(sch.Assembly));   // the project's own places stay as they were
            var all = r.Mechanics!.Sensors.Where(x => x.Mount.Kind == SensorKind.Ultrasonic).ToList();   // its own in the middle, the new ones beside it
            Assert.Equal(3, all.Count);
            Assert.Contains(all, x => x.Mount.RefDes == two.RefDes);
            foreach (var link in all)
            {
                double eye = r.Mechanics.FootOf(link.Mount.RefDes).Position.X;
                _out.WriteLine($"{link.Mount.RefDes} at {link.Mount.X:0.000}, {link.Mount.Y:0.000}: {link.Value:0.0000} m, the wall is {RoomX / 2 - eye:0.0000} m off");
                Assert.InRange(link.Value, RoomX / 2 - eye - 0.002, RoomX / 2 - eye + 0.002);
            }

            foreach (var x in all)
                foreach (var y in all)
                    Assert.True(x == y || Math.Abs(x.Mount.Y - y.Mount.Y) > 0.045, $"{x.Mount.RefDes} and {y.Mount.RefDes} stand in one another");
            var read = r.Sensors.All.Single(x => x.Name == one.RefDes).Read();
            Assert.InRange((double)read["range"]!, Link(r, one).Value - 1e-9, Link(r, one).Value + 1e-9);
        }

        [Fact]
        public void ATiltedRangerHearsWhatSendsItsSoundBack()
        {
            double Heard(double pitch, double yaw, double wall, out double height, out double far)
            {
                var sch = Still(wall);
                var ranger = Added(sch, "hc-sr04");
                sch.Assembly = sch.Assembly!.Placed(sch, Lib);
                var mount = sch.Assembly.Sensors.Single(m => m.RefDes == ranger.RefDes);
                (mount.Pitch, mount.Yaw) = (pitch, yaw);
                using var r = new VehicleRunner(sch);
                r.Step(0.3);
                var at = r.Mechanics!.FootOf(ranger.RefDes).Position;
                (height, far) = (at.Z, yaw == 90 ? RoomY / 2 - at.Y : RoomX / 2 - at.X);
                double said = Link(r, ranger).Value;
                _out.WriteLine($"pitch {pitch}, yaw {yaw}, walls {wall} m: {said:0.0000} m; {height:0.0000} m over the floor, {far:0.0000} m from the wall");
                return said;
            }

            double side = Heard(0, 90, 0.3, out _, out double wallY);
            Assert.InRange(side, wallY - 0.002, wallY + 0.002);
            double down = Heard(90, 0, 0.3, out double h, out _);
            Assert.InRange(down, h - 0.002, h + 0.002);
            double slant = Heard(60, 0, 0.3, out h, out _);   // the floor under it is 30° off its axis: still in the beam
            Assert.InRange(slant, h - 0.002, h + 0.002);
            double level = Heard(0, 0, 0.01, out _, out double foot);   // a kerb far under it sends nearly nothing back
            Assert.True(level > foot + 1, $"a 1 cm kerb at {foot:0.00} m was heard at {level:0.00} m");
        }

        /// <summary>Thrown spinning, a body's centre feels nothing; a chip off it the turn's pull, ω × (ω × r) + α × r, along its own axes.</summary>
        [Theory]
        [InlineData(0, 0)]
        [InlineData(90, 0)]
        [InlineData(0, 90)]
        public void AnImuFeelsTheTurnWhereItSits(double yaw, double pitch)
        {
            const double w = 12;
            var sch = Still();
            var chip = Added(sch, "gy-521");
            foreach (var (pin, net) in new[] { ("SDA", "A4"), ("SCL", "A5") }) VehicleTemplates.Tie(sch, Lib, chip, pin, "BUS_" + net);
            var board = sch.Parts.First(p => Lib.Get(p.PartId).Symbol == SymbolKind.Board);
            foreach (var net in new[] { "A4", "A5" }) VehicleTemplates.Tie(sch, Lib, board, net, "BUS_" + net);
            sch.Assembly = sch.Assembly!.Placed(sch, Lib);
            var mount = sch.Assembly.Sensors.Single(m => m.RefDes == chip.RefDes);
            (mount.X, mount.Y, mount.Yaw, mount.Pitch) = (0.08, 0, yaw, pitch);
            var package = new ProjectPackage { Schematic = sch };
            package.Firmware.Add(new FirmwareSource
            {
                BoardRefDes = board.RefDes, FileName = "I2cMpu6050.ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "I2cMpu6050.ino.hex"))
            });
            using var r = new VehicleRunner(sch, package, new RunnerOptions());
            r.Step(0.1);
            var mpu = Assert.IsType<Mpu6050>(r.I2cDevice(chip.RefDes));
            var body = r.Mechanics!.Body;
            body.Position += new Vec3(0, 0, 1);
            body.Velocity = Vec3.Zero;
            body.AngularVelocity = new Vec3(0, 0, w);
            r.Step(0.019);
            var before = body.AngularVelocity;
            r.Step(0.001);
            var turning = (body.AngularVelocity - before) * 1000;   // not about a principal axis: it wobbles
            var (at, turned) = r.Mechanics.FootOf(chip.RefDes);
            var arm = at - body.Position;
            var said = Assert.IsType<ImuReading>(r.Carried!.Latest(chip.RefDes));
            Assert.Equal((said.Accel.X, said.Gyro.Z), (mpu.AccelX, mpu.GyroZ));   // the chip has what is told, its zero off as a real one's
            Assert.InRange((said.Accel - said.TrueAccel).Length, 1e-3, 0.4 * 5);
            var felt = turned.Rotate(said.TrueAccel);
            var rates = turned.Rotate(said.TrueGyro);
            var pull = body.AngularVelocity.Cross(body.AngularVelocity.Cross(arm)) + turning.Cross(arm);
            _out.WriteLine($"arm {arm.X * 1000:0.0}, {arm.Y * 1000:0.0} mm; felt {felt.X:0.00}, {felt.Y:0.00}, {felt.Z:0.00} m/s²; the turn's pull {pull.X:0.00}, {pull.Y:0.00}, {pull.Z:0.00}; {rates.Z:0.00} rad/s");
            Assert.InRange((felt - pull).Length, 0, 0.35);   // the wheels' and the air's little pulls beside its 9 m/s²
            Assert.InRange((rates - body.AngularVelocity).Length, 0, 0.05);
        }

        [Fact]
        public void AVehicleIsMadeAndChangedThroughTheApi()
        {
            string path = Path.Combine(_dir, "arac.rwproj");
            new ProjectPackage { Schematic = VehicleTemplates.LineFollower(Lib) }.Save(path);
            using var s = new ApiSession();
            Call(s, "circuit.open", "{\"path\": " + JsonValue.Create(path)!.ToJsonString() + "}");
            var ready = Call(s, "circuit.vehicle", "{}")!;
            Assert.Equal("rover", (string)ready["kind"]!);
            Assert.Equal("oval", (string)ready["arena"]!);
            Assert.Empty(ready["missing"]!.AsArray());
            Assert.All(ready["sensors"]!.AsArray().Concat(ready["motors"]!.AsArray()).Concat(ready["modules"]!.AsArray()), m => Assert.False((bool)m!["automatic"]!));

            // taken off its wheels and put on them again it is the same vehicle, and drives the same way
            JsonNode Drive()
            {
                Call(s, "circuit.run", "{}");
                Call(s, "sim.step", "{\"dt\": 1.5}");
                return Call(s, "object.get_pose", "{\"id\": \"vehicle\"}")!;
            }

            string way = Drive()["position"]!.ToJsonString();
            Assert.Equal("none", (string)Edit("{\"op\": \"vehicle\", \"kind\": \"none\"}")["kind"]!);
            Assert.Equal("{\"kind\":\"none\"}", Call(s, "circuit.vehicle", "{}")!.ToJsonString());
            var again = Edit("{\"op\": \"vehicle\", \"kind\": \"rover\"}");
            Assert.All(again["sensors"]!.AsArray(), m => Assert.True((bool)m!["automatic"]!));
            Assert.Equal(way, Drive()["position"]!.ToJsonString());
            Assert.Equal(ready["sensors"]!.ToJsonString().Replace("\"automatic\":false", ""), again["sensors"]!.ToJsonString().Replace("\"automatic\":true", ""));

            // every field that is given is read back
            var v = Edit("{\"op\": \"vehicle\", \"arena\": \"Obstacles\", \"length\": 0.3, \"width\": 0.2, \"wheel_radius\": 0.04, \"wheel_width\": 0.03, \"axle_x\": -0.08, " +
                "\"tyre\": \"foam\", \"material\": \"PETG\", \"infill\": 1, \"breakable\": false, \"start\": {\"x\": 0.5, \"yaw_deg\": 90}}");
            Assert.Equal("obstacles", (string)v["arena"]!);
            foreach (var (name, value) in new[] { ("length", 0.3), ("width", 0.2), ("wheel_radius", 0.04), ("wheel_width", 0.03), ("axle_x", -0.08), ("infill", 1) }) Assert.Equal(value, (double)v[name]!, 9);
            Assert.False((bool)v["breakable"]!);
            Assert.Equal(0.5, (double)v["start"]!["x"]!);
            Assert.Equal(90, (double)v["start"]!["yaw_deg"]!);
            double petg = MechatronicSystem.DensityOf("PETG");
            Assert.InRange((double)v["mass_g"]!, 0.3 * 0.2 * 0.003 * petg * 1000 * 0.999, 0.3 * 0.2 * 0.003 * petg * 1000 * 1.001);   // a full plate of it
            Assert.Equal(150, (double)Edit("{\"op\": \"vehicle\", \"mass_g\": 150}")["mass_g"]!, 9);
            Assert.True((double)Edit("{\"op\": \"vehicle\", \"start\": null}")["start"]!["x"]! != 0.5);

            // a sensor added and put at the back in one request
            var m = Call(s, "circuit.edit", "{\"ops\": [{\"op\": \"add_part\", \"part\": \"hc-sr04\", \"ref\": \"U9\"}, {\"op\": \"mount\", \"ref\": \"u9\", \"x\": -0.15, \"y\": 0.01, \"z\": 0.03, \"yaw_deg\": 180, \"pitch_deg\": 5}]}")!["results"]![1]!;
            Assert.Equal("ultrasonic", (string)m["kind"]!);
            foreach (var (name, value) in new[] { ("x", -0.15), ("y", 0.01), ("z", 0.03), ("yaw_deg", 180), ("pitch_deg", 5) }) Assert.Equal(value, (double)m[name]!, 9);
            Assert.False((bool)Sensor("U9")["automatic"]!);
            Assert.Equal(0.09 + 0.05, (double)Edit("{\"op\": \"mount\", \"ref\": \"U9\", \"reset\": true}")["x"]!, 9);   // the front again, of the longer chassis
            Call(s, "edit.undo", "{}");
            Assert.Equal(-0.15, (double)Sensor("U9")["x"]!, 9);

            // the motors change places; a board has a weight and a hold
            string left = Motor("L"), right = Motor("R");
            Edit("{\"op\": \"mount\", \"ref\": \"" + left + "\", \"role\": \"r\", \"reverse\": true, \"efficiency\": 0.6, \"backlash\": 1.5}");
            Assert.Equal((right, left), (Motor("L"), Motor("R")));
            var turned = Call(s, "circuit.vehicle", "{}")!["motors"]!.AsArray().Single(x => (string)x!["ref"]! == left)!;
            Assert.Equal((true, 0.6, 1.5), ((bool)turned["reverse"]!, (double)turned["efficiency"]!, (double)turned["backlash"]!));
            string battery = (string)Call(s, "circuit.vehicle", "{}")!["modules"]![0]!["ref"]!;
            var held = Edit("{\"op\": \"mount\", \"ref\": \"" + battery + "\", \"x\": -0.02, \"y\": 0, \"yaw_deg\": 90, \"mass_g\": 210, \"break_force\": 300}");
            Assert.Equal((-0.02, 0.0, 90, 210.0, 300.0), ((double)held["x"]!, (double)held["y"]!, (int)held["yaw_deg"]!, (double)held["mass_g"]!, (double)held["break_force"]!));
            Assert.Null(Edit("{\"op\": \"mount\", \"ref\": \"" + battery + "\", \"mass_g\": null, \"break_force\": null}")["mass_g"]);

            JsonNode Edit(string op) => Call(s, "circuit.edit", "{\"ops\": [" + op + "]}")!["results"]![0]!;
            JsonNode Sensor(string name) => Call(s, "circuit.vehicle", "{}")!["sensors"]!.AsArray().Single(x => (string)x!["ref"]! == name)!;
            string Motor(string role) => (string)Call(s, "circuit.vehicle", "{}")!["motors"]!.AsArray().Single(x => (string)x!["role"]! == role)!["ref"]!;
        }

        [Fact]
        public void WhatDoesNotBelongIsToldByItsName()
        {
            using var s = new ApiSession();
            Call(s, "circuit.new", "{\"title\": \"Bos\"}");
            Assert.Equal("kind", Refused(s, "{\"op\": \"vehicle\"}").Param);
            Assert.Contains("vehicle", Refused(s, "{\"op\": \"add_part\", \"part\": \"hc-sr04\", \"ref\": \"U1\"}, {\"op\": \"mount\", \"ref\": \"U1\"}").Message);
            var empty = Call(s, "circuit.edit", "{\"ops\": [{\"op\": \"vehicle\", \"kind\": \"rover\"}]}")!["results"]![0]!;
            Assert.Equal("[\"L\",\"R\"]", empty["missing"]!.ToJsonString());

            string path = Path.Combine(_dir, "arac.rwproj");
            new ProjectPackage { Schematic = VehicleTemplates.LineFollower(Lib) }.Save(path);
            Call(s, "circuit.open", "{\"path\": " + JsonValue.Create(path)!.ToJsonString() + "}");
            var v = Call(s, "circuit.vehicle", "{}")!;
            string line = (string)v["sensors"]![0]!["ref"]!, motor = (string)v["motors"]![0]!["ref"]!, board = (string)v["modules"]![0]!["ref"]!;
            foreach (var (op, param) in new[]
            {
                ("{\"op\": \"vehicle\", \"kind\": \"boat\"}", "kind"), ("{\"op\": \"vehicle\", \"arm_length\": 0.1}", "arm_length"), ("{\"op\": \"vehicle\", \"arena\": \"moon\"}", "arena"),
                ("{\"op\": \"vehicle\", \"length\": 900}", "length"), ("{\"op\": \"vehicle\", \"axle_x\": 0.3}", "axle_x"), ("{\"op\": \"vehicle\", \"start\": 3}", "start"),
                ("{\"op\": \"mount\", \"ref\": \"" + line + "\", \"pitch_deg\": 10}", "pitch_deg"), ("{\"op\": \"mount\", \"ref\": \"" + line + "\", \"range\": 0.1}", "range"),
                ("{\"op\": \"mount\", \"ref\": \"" + motor + "\", \"x\": 0.1}", "x"), ("{\"op\": \"mount\", \"ref\": \"" + motor + "\", \"role\": \"M1\"}", "role"),
                ("{\"op\": \"mount\", \"ref\": \"" + board + "\", \"z\": 0.1}", "z"), ("{\"op\": \"mount\", \"ref\": \"" + board + "\", \"role\": \"L\"}", "role")
            })
            {
                var ex = Refused(s, op);
                _out.WriteLine(param + ": " + ex.Message);
                Assert.Equal(param, ex.Param);
            }

            Assert.Equal(v.ToJsonString(), Call(s, "circuit.vehicle", "{}")!.ToJsonString());   // nothing of a refused edit stays
        }

        /// <summary>Put into an assembly, a tilted sensor looks the way it looked on the vehicle.</summary>
        [Theory]
        [InlineData("hc-sr04", 30, 40)]
        [InlineData("rplidar-a1", 15, -20)]
        [InlineData("hc-sr04", -10, 180)]
        public void IntoAnAssemblyItIsTiltedTheSame(string part, double pitch, double yaw)
        {
            var sch = Still();
            string id = Lib.FindPreset(part) != null || Lib.Find(part) != null ? part : SensingParts.LidarId;
            var p = Added(sch, id);
            sch.Assembly = sch.Assembly!.Placed(sch, Lib);
            var mount = sch.Assembly.Sensors.Single(m => m.RefDes == p.RefDes);
            (mount.Pitch, mount.Yaw) = (pitch, yaw);
            var w = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
            var o = w.Objects.Single(x => x.PartUid == p.Uid);
            var axis = part == "hc-sr04" ? new ApproximateGeometry(w, Lib).GeometryOf(o).SensorAxis : Vec3.UnitX;
            var looks = o.Pose.Orientation.Rotate(axis);
            double a = pitch * Math.PI / 180, b = yaw * Math.PI / 180;
            var wanted = new Vec3(Math.Cos(a) * Math.Cos(b), Math.Cos(a) * Math.Sin(b), -Math.Sin(a));
            double turn = (w.Objects.Single(x => x.ProjectRef?.EndsWith("şase", StringComparison.Ordinal) == true).Pose.Orientation.Rotate(wanted) - looks).Length;
            _out.WriteLine($"{part}: looks {looks.X:0.000}, {looks.Y:0.000}, {looks.Z:0.000}; off by {turn:E1}");
            Assert.InRange(turn, 0, 1e-6);
        }
    }
}
