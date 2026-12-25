using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [arac-okuma] [arac-mpu] A GPS, a compass, an IMU and the motors on a vehicle or on the bench are read by name as a world's
    /// are, each from its own place and by its own axes, and the IMU's zero is off, drifts and warms as the world's does.
    /// </summary>
    public sealed class CarriedReadingsTests : IDisposable
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "robotwin-okuma-" + Guid.NewGuid().ToString("N"))).FullName;

        public CarriedReadingsTests(ITestOutputHelper output) => _out = output;

        public void Dispose() => Directory.Delete(_dir, true);

        /// <summary>The Earth's field where a new world is, in Gauss.</summary>
        private static Vec3 Earth
        {
            get
            {
                var (x, y, z) = new SensingEnvironment().MagneticField();
                return new Vec3(x, y, z) * 0.01;
            }
        }

        /// <summary>The obstacle avoider in a wide room, its program taken off: it stands until something drives it.</summary>
        private static Schematic Car()
        {
            var sch = VehicleTemplates.ObstacleAvoider(Lib);
            foreach (var part in sch.Parts)
                foreach (var key in part.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => kv.Key).ToList()) part.Parameters.Remove(key);
            (sch.Assembly!.Arena, sch.Assembly.World) = ("custom", new WorldSpec { Width = 8, Depth = 8 });
            return sch;
        }

        private static SchematicPart Added(Schematic sch, string part, bool fed = true)
        {
            var p = sch.AddPart(Lib, part, new GridPoint(120, 40 + 10 * sch.Parts.Count));
            if (!fed) return p;
            VehicleTemplates.Tie(sch, Lib, p, "VCC", "5V");
            VehicleTemplates.Tie(sch, Lib, p, "GND", "GND");
            return p;
        }

        private static double[] Three(JsonNode? n) => n!.AsArray().Select(x => (double)x!).ToArray();

        private static Vec3 Vector(JsonNode? n) => new Vec3(Three(n)[0], Three(n)[1], Three(n)[2]);

        [Fact]
        public void AVehiclesOwnModulesAndMotorsAreReadByName()
        {
            var sch = Car();
            var gps = Added(sch, "gps-neo6m");
            var compass = Added(sch, "gy-271");
            var imu = Added(sch, "gy-521");
            var off = Added(sch, "gps-neo6m", fed: false);
            string path = Path.Combine(_dir, "arac.rwproj");
            new ProjectPackage { Schematic = sch }.Save(path);
            using var s = new ApiSession();
            JsonNode Call(string method, string p) => s.Call(method, (JsonObject)JsonNode.Parse(p)!)!;
            Call("circuit.open", "{\"path\": " + JsonValue.Create(path)!.ToJsonString() + "}");
            Call("circuit.run", "{}");
            var types = Call("sensor.list", "{}").AsArray().ToDictionary(x => (string)x!["name"]!, x => (string)x!["type"]!);
            _out.WriteLine(string.Join(", ", types.Select(t => t.Key + " " + t.Value)));
            Assert.Equal(("gps", "compass", "imu", "gps"), (types[gps.RefDes], types[compass.RefDes], types[imu.RefDes], types[off.RefDes]));
            var motors = types.Where(t => t.Value == "encoder").Select(t => t.Key).ToList();
            Assert.Equal(sch.Assembly!.Motors.Select(m => m.RefDes + ".encoder").OrderBy(x => x), motors.OrderBy(x => x));

            JsonNode Read(string name) => Call("sensor.read", "{\"name\": \"" + name + "\"}");
            Assert.False((bool)Read(gps.RefDes)["valid"]!);   // no fix the moment it is switched on
            Call("sim.step", "{\"dt\": 2.5}");
            var fix = Read(gps.RefDes);
            _out.WriteLine(fix.ToJsonString());
            Assert.True((bool)fix["valid"]!);
            var (east, north) = GpsReceiver.ToLocal(new SensingEnvironment(), (double)fix["latitude"]!, (double)fix["longitude"]!);
            Assert.InRange(Math.Sqrt(east * east + north * north), 0, 12);   // CEP 2.5 m
            Assert.False((bool)Read(off.RefDes)["valid"]!);   // no supply, no fix
            var needle = Read(compass.RefDes);
            _out.WriteLine(needle.ToJsonString());
            Assert.True((bool)needle["valid"]!);
            Assert.InRange(Vector(needle["field_gauss"]).Length, Earth.Length - 0.02, Earth.Length + 0.02);
            var felt = Read(imu.RefDes);
            _out.WriteLine(felt.ToJsonString());
            Assert.True((bool)felt["valid"]!);
            Assert.InRange(Vector(felt["linear_acceleration"]).Length, 9.81 - 2, 9.81 + 2);   // 40 mg an axis, 1σ
            Assert.True((double)felt["temperature_c"]! > 20);
        }

        /// <summary>Its axes are the module's: a quarter turn on the deck shows it a quarter turn of the field.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(90)]
        [InlineData(-37)]
        public void AVehiclesCompassPointsAsItIsMounted(int turn)
        {
            var sch = Car();
            var compass = Added(sch, "gy-271");
            sch.Assembly = sch.Assembly!.Placed(sch, Lib);
            sch.Assembly.Modules.RemoveAll(m => m.RefDes == compass.RefDes);
            sch.Assembly.Modules.Add(new ModuleMount { RefDes = compass.RefDes, X = 0.01, Y = 0, Rotation = turn });
            using var r = new VehicleRunner(sch, null, new RunnerOptions());
            r.Step(0.2);
            var sum = Vec3.Zero;
            for (int i = 0; i < 40; i++)
            {
                r.Step(0.07);   // 15 Hz
                sum += ((CompassReading)r.Carried!.Latest(compass.RefDes)!).Field;
            }

            var mean = sum * (1.0 / 40);
            var expected = (r.Mechanics!.Body.Orientation * Quat.FromAxisAngle(Vec3.UnitZ, turn * Math.PI / 180)).InverseRotate(Earth);
            _out.WriteLine($"turned {turn}°: {mean.X * 1000:0.0}, {mean.Y * 1000:0.0}, {mean.Z * 1000:0.0} mG; its axes have {expected.X * 1000:0.0}, {expected.Y * 1000:0.0}, {expected.Z * 1000:0.0}");
            Assert.InRange((mean - expected).Length, 0, 0.002);
        }

        /// <summary>An MPU-6050 on the bench: its offsets over many chips spread as the data sheet's do, and it warms by itself.</summary>
        [Fact]
        public void AnImuOnTheBenchHasItsOwnZero()
        {
            double accel = 0, gyro = 0;
            const int chips = 60;
            var warm = new List<double>();
            for (int seed = 1; seed <= chips; seed++)
            {
                var sch = new Schematic();
                var chip = sch.AddPart(Lib, "gy-521", new GridPoint(0, 0));
                using var r = new CircuitRunner(sch, null, new RunnerOptions { Seed = seed, AmbientC = 25 });
                r.Step(seed == 1 ? 60 : 0.05);
                var said = (ImuReading)r.Carried!.Latest(chip.RefDes)!;
                Assert.InRange((said.TrueAccel - new Vec3(0, 0, 9.80665)).Length, 0, 1e-9);
                Assert.Equal(0, said.TrueGyro.Length);
                Assert.False(said.Powered);   // nothing feeds it
                if (seed == 1)
                {
                    warm.Add(said.TemperatureC);
                    continue;
                }

                var a = said.Accel - said.TrueAccel;
                accel += a.Dot(a) / 3;
                gyro += said.Gyro.Dot(said.Gyro) / 3;
            }

            double mg = Math.Sqrt(accel / (chips - 1)) / 9.80665e-3, dps = Math.Sqrt(gyro / (chips - 1)) * 180 / Math.PI;
            _out.WriteLine($"zero off by {mg:0.0} mg and {dps:0.00} °/s (1σ); {warm[0]:0.00} °C after a minute at 25");
            Assert.InRange(mg, 40 * 0.8, 40 * 1.2);   // 177 draws: ±5 %, 1σ
            Assert.InRange(dps, 3 * 0.8, 3 * 1.2);
            Assert.InRange(warm[0], 25 + 3 * (1 - Math.Exp(-1)) - 0.01, 25 + 3 * (1 - Math.Exp(-1)) + 0.01);
        }

        /// <summary>Its supply switched off, a chip on the bus and a GPS have nothing to tell, in a world as on the bench; on again, they do.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AModuleWithoutItsSupplySaysNothing(bool world)
        {
            string[] parts = { "gps-neo6m", "gy-271", "gy-521" };
            var program = new FirmwareSource { FileName = "I2cMpu6050.ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "I2cMpu6050.ino.hex")) };
            SimRunner r;
            string[] names;
            if (world)
            {
                var w = new WorldDocument();
                var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { Z = 0.1 });
                uno.Firmware = program;
                var cut = w.AddComponent(Lib, "toggle-spst", new WorldPose { X = 0.1, Z = 0.1 });
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "5V" }, new CableEnd { ObjectId = cut.Id, Pin = "A" });
                var modules = parts.Select((p, i) => w.AddComponent(Lib, p, new WorldPose { X = 0.2 + 0.05 * i, Z = 0.1 })).ToList();
                foreach (var m in modules)
                {
                    w.Connect(new CableEnd { ObjectId = cut.Id, Pin = "B" }, new CableEnd { ObjectId = m.Id, Pin = "VCC" });
                    w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "GND1" }, new CableEnd { ObjectId = m.Id, Pin = "GND" });
                    if (m == modules[0]) continue;   // it speaks on its own line
                    w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "A4" }, new CableEnd { ObjectId = m.Id, Pin = "SDA" });
                    w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "A5" }, new CableEnd { ObjectId = m.Id, Pin = "SCL" });
                }

                foreach (var o in w.Objects) o.IsStatic = true;
                r = new WorldRunner(w);
                names = new[] { modules[0].Id + ".gps", modules[1].Id + ".compass", modules[2].Id + ".imu" };
            }
            else
            {
                var sch = new Schematic();
                var board = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
                var cut = sch.AddPart(Lib, "toggle-spst", new GridPoint(60, 0));
                foreach (var (pin, net) in new[] { ("5V", "V"), ("GND1", "GND"), ("A4", "SDA"), ("A5", "SCL") }) VehicleTemplates.Tie(sch, Lib, board, pin, net);
                VehicleTemplates.Tie(sch, Lib, cut, "A", "V");
                VehicleTemplates.Tie(sch, Lib, cut, "B", "ON");
                VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "GND");
                var modules = parts.Select((p, i) => sch.AddPart(Lib, p, new GridPoint(100, 40 * i))).ToList();
                foreach (var m in modules)
                {
                    VehicleTemplates.Tie(sch, Lib, m, "VCC", "ON");
                    VehicleTemplates.Tie(sch, Lib, m, "GND", "GND");
                    if (m == modules[0]) continue;   // it speaks on its own line
                    VehicleTemplates.Tie(sch, Lib, m, "SDA", "SDA");
                    VehicleTemplates.Tie(sch, Lib, m, "SCL", "SCL");
                }

                var package = new ProjectPackage { Schematic = sch };
                program.BoardRefDes = board.RefDes;
                package.Firmware.Add(program);
                r = new CircuitRunner(sch, package, new RunnerOptions());
                names = modules.Select(m => m.RefDes).ToArray();
            }

            using (r)
            {
                var way = Assert.Single(r.Compiled!.Circuit.Devices.OfType<Switch>());
                bool[] Told() => names.Select(n => (bool)r.Sensors.Read(n)["valid"]!).ToArray();
                way.Closed = true;
                r.Step(2.5);
                _out.WriteLine("on: " + string.Join(", ", Told()));
                Assert.All(Told(), Assert.True);
                way.Closed = false;
                r.Step(1.2);
                _out.WriteLine("off: " + string.Join(", ", names.Select(n => r.Sensors.Read(n).ToJsonString())));
                Assert.All(Told(), Assert.False);
                Assert.All(names, n => Assert.False((bool)r.Sensors.Read(n)["powered"]!));
                way.Closed = true;
                r.Step(2.5);
                Assert.All(Told(), Assert.True);
            }
        }

        /// <summary>A car rolling straight goes as far as its wheels turn times their radius, and its encoders say how far they turned.</summary>
        [Fact]
        public void AVehiclesEncodersTellHowFarItRolled()
        {
            var sch = Car();
            using var r = new VehicleRunner(sch, null, new RunnerOptions());
            r.Step(0.3);
            var names = r.Sensors.List().Where(s => (string)s!["type"]! == "encoder").Select(s => (string)s!["name"]!).ToList();
            var left = sch.Assembly!.Motors.Where(m => m.Role == "L").Select(m => m.RefDes + ".encoder").ToList();
            Assert.Equal(sch.Assembly.Motors.Count, names.Count);
            double Angle(string n) => (double)r.Sensors.Read(n)["angle"]!;
            var before = names.ToDictionary(n => n, Angle);
            var from = r.Mechanics!.Body.Position;
            r.DriveDifferential(0.15, 0, new JsonObject());
            r.Step(2);
            var way = r.Mechanics.Body.Position - from;
            double Rolled(IEnumerable<string> side) => side.Average(n => Math.Abs(Angle(n) - before[n])) * sch.Assembly.WheelRadius;
            double told = (Rolled(left) + Rolled(names.Except(left))) / 2, gone = Math.Sqrt(way.X * way.X + way.Y * way.Y);
            _out.WriteLine($"{gone:0.0000} m gone, {told:0.0000} m by its encoders; {r.Sensors.Read(names[0]).ToJsonString()}");
            Assert.InRange(gone, 0.2, 0.8);
            Assert.InRange(told, gone * 0.98, gone * 1.05);   // the tyres slip a little
            double speed = Math.Sqrt(r.Mechanics.Body.Velocity.X * r.Mechanics.Body.Velocity.X + r.Mechanics.Body.Velocity.Y * r.Mechanics.Body.Velocity.Y);
            foreach (string n in names) Assert.InRange(Math.Abs((double)r.Sensors.Read(n)["velocity"]!) * sch.Assembly.WheelRadius, speed * 0.95, speed * 1.08);
        }

        /// <summary>[arac-hiz] The speed asked for is the speed it goes, straight and in a turn, on a flat battery too; a share of a top speed stays a share.</summary>
        [Theory]
        [InlineData(0.15, 0, 1)]
        [InlineData(0.3, 0, 1)]
        [InlineData(0.25, 0.8, 1)]
        [InlineData(0.2, 0, 0.03)]
        public void AVehicleGoesAsFastAsAsked(double v, double w, double charge)
        {
            var sch = Car();
            sch.Parts.Single(p => p.PartId == "battery").Parameters["soc"] = charge.ToString(System.Globalization.CultureInfo.InvariantCulture);
            using var r = new VehicleRunner(sch, null, new RunnerOptions());
            r.Step(0.3);
            var said = r.DriveDifferential(v, w, new JsonObject());
            Assert.Null(said["max_speed"]);
            r.Step(1.5);
            double worst = 0, speed = 0, turn = 0;
            for (int i = 0; i < 100; i++)
            {
                r.Step(0.01);
                double now = r.Mechanics!.Body.Orientation.InverseRotate(r.Mechanics.Body.Velocity).X;   // ahead: in a turn its centre swings too
                worst = Math.Max(worst, Math.Abs(now - v));
                speed += now / 100;
                turn += r.Mechanics.Body.AngularVelocity.Z / 100;
            }

            _out.WriteLine($"asked {v} m/s, {w} rad/s: {speed:0.0000} m/s (at worst {worst:0.0000} off), {turn:0.000} rad/s; charge {charge}, duty {string.Join(", ", r.ListActuators().Select(a => a!["duty"]?.ToJsonString() ?? "-"))}");
            Assert.InRange(speed, v * 0.95, v * 1.03);   // the tyres slip a little
            Assert.InRange(turn, w - 0.08, w + 0.08);

            r.DriveDifferential(v, w, new JsonObject { ["max_speed"] = 1.0 });
            Assert.Contains(r.ListActuators(), a => a!["duty"] is { } d && Math.Abs((double)d - (v - w * 0.07)) < 0.05);
            r.DriveDifferential(0, 0, new JsonObject());
            r.Step(1.5);
            Assert.InRange(r.Mechanics!.Body.Velocity.Length, 0, 0.02);
        }

        [Fact]
        public void AWheelMotorIsHeldAtASpeed()
        {
            using var r = new VehicleRunner(Car(), null, new RunnerOptions());
            r.Step(0.3);
            var wheels = r.ListActuators().Where(a => (string)a!["type"]! == "wheel-motor").Select(a => (string)a!["name"]!).ToList();
            foreach (string m in wheels) r.SetActuator(m, new JsonObject { ["mode"] = "speed", ["value"] = 9 });
            r.Step(2);
            foreach (string m in wheels) Assert.InRange((double)r.Sensors.Read(m + ".encoder")["velocity"]!, 8.8, 9.2);
            r.SetActuator(wheels[0], new JsonObject { ["mode"] = "duty", ["value"] = 0.9 });   // a duty takes the hold's place
            r.Step(1);
            Assert.InRange((double)r.Sensors.Read(wheels[0] + ".encoder")["velocity"]!, 10, 40);
            Assert.Throws<ApiException>(() => r.SetActuator(wheels[0], new JsonObject { ["mode"] = "torque", ["value"] = 1 }));
        }

        /// <summary>The filter runs on the vehicle's own chips, their errors in them, and knows better than the GPS where it is.</summary>
        [Fact]
        public void AVehicleFindsItsPlaceWithItsOwnModules()
        {
            var sch = Car();
            var gps = Added(sch, "gps-neo6m");
            var compass = Added(sch, "gy-271");
            var imu = Added(sch, "gy-521");
            string path = Path.Combine(_dir, "yol.rwproj");
            new ProjectPackage { Schematic = sch }.Save(path);
            using var s = new ApiSession();
            JsonNode Call(string method, string p) => s.Call(method, (JsonObject)JsonNode.Parse(p)!)!;
            Call("circuit.open", "{\"path\": " + JsonValue.Create(path)!.ToJsonString() + "}");
            Call("circuit.run", "{}");
            Call("sim.step", "{\"dt\": 2}");
            var said = Call("fusion.ekf", $"{{\"imu\": \"{imu.RefDes}\", \"gps\": \"{gps.RefDes}\", \"compass\": \"{compass.RefDes}\", \"duration_s\": 6}}");
            _out.WriteLine(said.ToJsonString().Substring(0, 260));
            Assert.InRange((double)said["heading_rms_deg"]!, 0, 6);
            Assert.InRange((double)said["rms_m"]!, 0, 8);   // the GPS's own error wanders slowly: a filter cannot see it
        }
    }
}
