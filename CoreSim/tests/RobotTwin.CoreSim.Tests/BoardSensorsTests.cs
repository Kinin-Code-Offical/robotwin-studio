using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Sandbox.Sensing;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kart-algilayici] A sensor on a design's board measures its world from where its footprint is and as it is turned there, like the same
    /// part standing alone in its place. It kept the value its drawing gave it, and no hand could give it another.
    /// </summary>
    public class BoardSensorsTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public BoardSensorsTests(ITestOutputHelper output) => _out = output;

        /// <summary>A part with nothing on its pins.</summary>
        private static (string, string, string) Loose(string preset) => (preset, "", string.Join(" ", Lib.Get(Lib.FindPreset(preset)!.PartId)!.Pins.Select(_ => "-")));

        /// <summary>A 60 × 40 mm board, its first part 12 mm right of and 6 mm above its middle.</summary>
        private static Schematic Board(string preset, int rotation, bool under)
        {
            var sch = SpiceExportTests.Circuit("x", Loose(preset));
            var board = BoardDocument.Synchronize(sch, Lib);
            (board.Width, board.Height) = (60, 40);
            var on = board.Components.Single();
            (on.X, on.Y, on.Rotation, on.Side) = (42, 14, rotation, under ? CopperLayer.Bottom : CopperLayer.Top);
            sch.Board = board;
            return sch;
        }

        private static WorldObject Place(WorldDocument w, Schematic sch, WorldPose at)
        {
            w.Designs.Add(new WorldDesign { Id = "d1", Name = "Board", Package = new ProjectPackage { Schematic = sch } });
            var o = new WorldObject { Id = "O1", Name = "Board", Kind = WorldObjectKind.Board, DesignId = "d1", IsStatic = true, Pose = at };
            w.Objects.Insert(0, o);
            return o;
        }

        private static WorldRunner Run(WorldDocument w, double seconds = 0.12)
        {
            var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            for (double t = 0; t < seconds - 1e-9; t += 0.02) r.Step(0.02);
            return r;
        }

        /// <summary>A pose with its turn told as a roll, a pitch and a yaw.</summary>
        private static WorldPose Pose((Vec3 Position, Quat Orientation) at)
        {
            var (roll, pitch, yaw) = at.Orientation.ToEuler();
            return new WorldPose { X = at.Position.X, Y = at.Position.Y, Z = at.Position.Z, Roll = roll * 180 / Math.PI, Pitch = pitch * 180 / Math.PI, Yaw = yaw * 180 / Math.PI };
        }

        private static double Told(WorldRunner r, string part)
        {
            var devices = r.Compiled!.DevicesOf(part);
            return devices.OfType<Photoresistor>().FirstOrDefault()?.Lux ?? devices.OfType<ControlledSource>().First().Level;
        }

        private static readonly WorldPose Tilted = new WorldPose { X = 0.1, Y = -0.05, Z = 0.3, Yaw = 30, Roll = 20 };

        /// <summary>A sensor on the board and one alone in its place are told the same of what is before them.</summary>
        [Theory]
        [InlineData("ldr-gl5528", 0, false)]
        [InlineData("ldr-gl5528", 90, true)]
        [InlineData("ss49e", 0, false)]
        [InlineData("ss49e", 90, false)]
        [InlineData("ss49e", 270, true)]
        [InlineData("ir-obstacle", 0, false)]
        [InlineData("ir-obstacle", 180, false)]
        [InlineData("ir-obstacle", 90, true)]
        [InlineData("tcrt5000", 0, false)]
        [InlineData("tcrt5000", 270, true)]
        public void ItMeasuresAsTheSamePartAloneInItsPlace(string preset, int rotation, bool under)
        {
            (Vec3 Position, Quat Orientation) at;
            var bare = new WorldDocument();
            Place(bare, Board(preset, rotation, under), Tilted);
            using (var r = Run(bare, 0.02)) at = r.Sensing!.PoseOf(r.Sensing.Seated("O1/" + bare.Designs[0].Package.Schematic.Parts[0].RefDes)!);
            string part = "O1/" + bare.Designs[0].Package.Schematic.Parts[0].RefDes;

            // what it is to see, before its face: a lamp, a magnet, a sheet of paper
            void Set(WorldDocument w)
            {
                w.RoomLight = 0;
                Vec3 In(double x, double y, double z) => at.Position + at.Orientation.Rotate(new Vec3(x, y, z));
                switch (preset)
                {
                    case "ldr-gl5528":
                        var lamp = new WorldObject { Id = "O7", Name = "Lamp", Kind = WorldObjectKind.Empty, Shape = "empty", SizeX = 0.02, SizeY = 0.02, SizeZ = 0.02, Pose = Pose((In(0.03, 0.02, 0.15), Quat.Identity)) };
                        lamp.Parameters[WorldLights.LightKey] = "point";
                        lamp.Parameters[WorldLights.LumenKey] = "100";
                        w.Objects.Add(lamp);
                        break;
                    case "ss49e":
                        var magnet = w.AddBody("cylinder", 0.01, 0.01, 0.005, Pose((In(0.0025, 0.03, 0.0056), at.Orientation * Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2))), "PLA");
                        magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
                        magnet.IsStatic = true;
                        break;
                    default:
                        var paper = w.AddBody("box", 0.002, 0.05, 0.05, Pose((preset == "ir-obstacle" ? In(0.0346 + 0.06, -0.0025, -0.02) : In(0.027, -0.0025, 0.0111 + 0.013), at.Orientation)), "KAĞIT");
                        if (preset != "ir-obstacle") (paper.SizeX, paper.SizeZ) = (0.05, 0.002);
                        paper.IsStatic = true;
                        break;
                }
            }

            double On(bool there)
            {
                var w = new WorldDocument { RoomLight = 0 };
                Place(w, Board(preset, rotation, under), Tilted);
                if (there) Set(w);
                using var r = Run(w);
                return Told(r, part);
            }

            double Alone(bool there)
            {
                var w = new WorldDocument { RoomLight = 0 };
                var o = w.AddComponent(Lib, preset, Pose(at));
                o.IsStatic = true;
                if (there) Set(w);
                using var r = Run(w);
                return Told(r, r.Circuit!.ComponentRef(o.Id)!);
            }

            double seen = On(true), none = On(false), other = Alone(true), without = Alone(false);
            _out.WriteLine(FormattableString.Invariant($"{preset} at {rotation}°{(under ? " underneath" : "")}: {seen:0.####} before it ({none:0.####} without); alone in its place {other:0.####} ({without:0.####})"));
            Assert.InRange(seen, other - 0.01 * Math.Abs(other - without) - 1e-6, other + 0.01 * Math.Abs(other - without) + 1e-6);
            Assert.InRange(none, without - 1e-3, without + 1e-3);
            Assert.True(Math.Abs(seen - none) > 0.01, "it sees what is before it");
        }

        /// <summary>A part's legs stand on their pads, whichever way it is turned and on either side.</summary>
        [Theory]
        [InlineData(0, false)]
        [InlineData(90, false)]
        [InlineData(90, true)]
        [InlineData(180, true)]
        [InlineData(270, true)]
        public void ItsLegsStandOnItsPads(int rotation, bool under)
        {
            var sch = Board("ir-obstacle", rotation, under);
            var w = new WorldDocument();
            Place(w, sch, new WorldPose { Z = 0.3 });
            using var r = Run(w, 0.02);
            var (at, q) = r.Sensing!.PoseOf(r.Sensing.Seated("O1/" + sch.Parts[0].RefDes)!);
            var on = sch.Board!.Components.Single();
            var footprint = FootprintLibrary.Get(on.FootprintId)!;
            foreach (var pad in footprint.Pads)
            {
                var (x, y) = on.ToBoard(pad.X, pad.Y);
                var leg = at + q.Rotate(new Vec3(pad.X, -pad.Y, 0) * 1e-3);
                Assert.InRange(leg.X, (x - 30) * 1e-3 - 1e-5, (x - 30) * 1e-3 + 1e-5);
                Assert.InRange(leg.Y, (20 - y) * 1e-3 - 1e-5, (20 - y) * 1e-3 + 1e-5);
            }

            Assert.Equal(under ? 0.3 : 0.3016, at.Z, 1e-5);
            Assert.Equal(under ? -1 : 1, q.Rotate(Vec3.UnitZ).Z, 1e-6);
        }

        /// <summary>An IMU tells its own axes: lying crosswise or underneath, gravity is along another of them.</summary>
        [Theory]
        [InlineData(0, false)]
        [InlineData(90, false)]
        [InlineData(90, true)]
        public void AnImuTellsItsOwnAxes(int rotation, bool under)
        {
            var sch = Board("gy-521", rotation, under);
            var w = new WorldDocument();
            Place(w, sch, new WorldPose { Z = 0.3, Roll = 30 });
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            var chip = new Mpu6050();
            r.Sensing!.BindMpu6050("O1", chip, "O1/" + sch.Parts[0].RefDes);
            for (int i = 0; i < 10; i++) r.Step(0.02);
            // the board leans 30° about its X: gravity's push is up along its Z and Y
            var up = new Vec3(0, Math.Sin(Math.PI / 6), Math.Cos(Math.PI / 6));
            // its axes on the board as its pads lie there
            var on = sch.Board!.Components.Single();
            Vec3 Along(double x, double y)
            {
                var (ax, ay) = on.ToBoard(x, y);
                var (ox, oy) = on.ToBoard(0, 0);
                return new Vec3(ax - ox, oy - ay, 0);
            }

            Vec3 alongX = Along(1, 0), alongY = Along(0, -1);
            var expected = new Vec3(up.Dot(alongX), up.Dot(alongY), up.Dot(alongX.Cross(alongY)));
            double g = Math.Sqrt(chip.AccelX * chip.AccelX + chip.AccelY * chip.AccelY + chip.AccelZ * chip.AccelZ);
            _out.WriteLine(FormattableString.Invariant($"{rotation}°{(under ? " underneath" : "")}: ({chip.AccelX / g:0.000}, {chip.AccelY / g:0.000}, {chip.AccelZ / g:0.000}), due ({expected.X:0.000}, {expected.Y:0.000}, {expected.Z:0.000})"));
            // (each chip has its own offset from the factory, up to 50 mg an axis)
            Assert.InRange(chip.AccelX / g, expected.X - 0.06, expected.X + 0.06);
            Assert.InRange(chip.AccelY / g, expected.Y - 0.06, expected.Y + 0.06);
            Assert.InRange(chip.AccelZ / g, expected.Z - 0.06, expected.Z + 0.06);
            if (under) Assert.True(chip.AccelZ < 0, "it lies upside down");
        }

        /// <summary>A buzzer on a board is heard, by a microphone on another.</summary>
        [Fact]
        public void AMicrophoneOnABoardHearsABuzzerOnAnother()
        {
            double Heard(bool on)
            {
                var w = new WorldDocument();
                Place(w, Board("sound-sensor", 0, false), new WorldPose { Z = 0.3 });
                var loud = SpiceExportTests.Circuit("y", ("buzzer-5v", "", "P GND"), ("psu-5v", on ? "" : "voltage=0", "P GND"));
                w.Designs.Add(new WorldDesign { Id = "d2", Name = "Bell", Package = new ProjectPackage { Schematic = loud } });
                w.Objects.Add(new WorldObject { Id = "O2", Name = "Bell", Kind = WorldObjectKind.Board, DesignId = "d2", IsStatic = true, Pose = new WorldPose { X = 0.15, Z = 0.3 } });
                using var r = Run(w);
                string mic = "O1/" + w.Designs[0].Package.Schematic.Parts[0].RefDes;
                var source = r.Compiled!.DevicesOf(mic).OfType<ControlledSource>().First();
                double loudest = 0;
                if (source.Wave is { } wave)
                    for (int i = 0; i < 400; i++) loudest = Math.Max(loudest, Math.Abs(wave(r.Time + i * 5e-6)));
                return loudest;
            }

            double silent = Heard(false), heard = Heard(true);
            _out.WriteLine(FormattableString.Invariant($"{silent:0.######} without, {heard:0.######} with the buzzer"));
            Assert.Equal(0, silent);
            Assert.True(heard > 1e-3);
        }

        /// <summary>A board's motor, stepper, fan and buzzer are heard as the same part standing alone is, and the source told is their board.</summary>
        [Theory]
        [InlineData("motor-tt", "motor")]
        [InlineData("fan-4010-5v", "fan")]
        [InlineData("buzzer-5v", "buzzer")]
        [InlineData("nema17-17hs4401", "stepper")]
        public void WhatABoardDrivesIsHeard(string preset, string kind)
        {
            var sch = kind == "stepper"
                ? SpiceExportTests.Circuit("s", (preset, "", "AP AM BP BM"), ("a4988", "imax=1", "GND V12 GND GND GND BM GND BP V5 AP V5 AM STEP V5 V5 GND"), ("psu-12v", "", "V12 GND"), ("psu-5v", "", "V5 GND"),
                    ("siggen-square", "amplitude=5;frequency=300", "STEP GND"))
                : SpiceExportTests.Circuit("s", (preset, "", "P GND"), ("psu-5v", "", "P GND"));

            SoundSource Heard(Action<WorldDocument> stand)
            {
                var w = new WorldDocument();
                stand(w);
                using var r = Run(w, 1.0);
                return Assert.Single(r.Sensing!.SoundSources());
            }

            var here = Heard(w => Place(w, sch, new WorldPose { X = 0.2, Z = 0.3 }));
            _out.WriteLine(FormattableString.Invariant($"{preset}: {here.Kind} {here.Key} {20 * Math.Log10(here.Pascal / 20e-6):0.0} dB, {here.Tones[0].Hz:0} Hz at {here.At}"));
            Assert.Equal((kind, "O1"), (here.Kind, here.Object.Id));
            Assert.InRange((here.At - new Vec3(0.2, 0, 0.3)).Length, 0, 0.12);
            if (kind == "stepper")
            {
                Assert.InRange(here.Tones[0].Hz, 285, 315);
                return;
            }

            var alone = Heard(w =>
            {
                var part = w.AddComponent(Lib, preset, new WorldPose { Z = 0.3 });
                var psu = w.AddComponent(Lib, "psu-5v", new WorldPose { X = -0.3, Z = 0.3 });
                part.IsStatic = psu.IsStatic = true;
                var pins = Lib.Get(part.PartId!).Pins;
                w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = part.Id, Pin = pins[0].Name }, 8);
                w.Connect(new CableEnd { ObjectId = part.Id, Pin = pins[1].Name }, new CableEnd { ObjectId = psu.Id, Pin = "-" }, 8);
            });
            _out.WriteLine(FormattableString.Invariant($"alone: {20 * Math.Log10(alone.Pascal / 20e-6):0.0} dB, {alone.Tones[0].Hz:0} Hz"));
            Assert.InRange(20 * Math.Log10(here.Pascal / alone.Pascal), -0.5, 0.5);
            Assert.InRange(here.Tones[0].Hz / alone.Tones[0].Hz, 0.97, 1.03);
        }

        /// <summary>An ultrasonic module on a board measures to the wall before it, as one alone in its place, and the API lists it.</summary>
        [Theory]
        [InlineData(0, false)]
        [InlineData(90, false)]
        [InlineData(180, true)]
        public void AnUltrasonicModuleOnABoardHearsTheWall(int rotation, bool under)
        {
            var sch = Board("hc-sr04", rotation, under);
            string part = "O1/" + sch.Parts[0].RefDes;
            (Vec3 Position, Quat Orientation) at;
            var bare = new WorldDocument();
            Place(bare, sch, new WorldPose { Z = 1.5, Yaw = 20 });
            using (var first = Run(bare, 0.02)) at = first.Sensing!.PoseOf(first.Sensing.Seated(part)!);
            var look = at.Orientation.Rotate(Axis);

            double Heard(Action<WorldDocument> stand, string id)
            {
                var w = new WorldDocument();
                stand(w);
                w.AddBody("box", 0.04, 2, 2, Pose((at.Position + look * 0.7 - at.Orientation.Rotate(Vec3.UnitZ), Facing(look, at.Orientation.Rotate(Vec3.UnitZ))))).IsStatic = true;
                using var r = Run(w, 0.04);
                var beam = r.Physics!.SonarBeam(id)!.Value;
                Assert.Equal(beam.Range, r.Compiled!.DevicesOf(id.Contains('/') ? id : r.Circuit!.ComponentRef(id)!).OfType<UltrasonicSensor>().Single().Distance, 1e-9);
                if (id == part)
                {
                    var told = r.Sensors.List().Single(s => (string?)s!["name"] == part + ".range")!;
                    Assert.Equal("O1", (string?)told["object"]);
                    Assert.Equal(beam.Range, (double)r.Sensors.Read(part + ".range")["range"]!, 1e-6);
                }

                return beam.Range;
            }

            double on = Heard(w => Place(w, sch, new WorldPose { Z = 1.5, Yaw = 20 }), part);
            double alone = Heard(w => w.AddComponent(Lib, "hc-sr04", Pose(at)).IsStatic = true, "O1");
            _out.WriteLine(FormattableString.Invariant($"{rotation}°{(under ? " underneath" : "")}: {on:0.0000} m on the board, {alone:0.0000} m alone in its place"));
            Assert.InRange(on, 0.6, 0.72);
            Assert.InRange(on, alone - 1e-3, alone + 1e-3);
        }

        /// <summary>Which way an ultrasonic module looks, in its own frame.</summary>
        private static readonly Vec3 Axis = new ApproximateGeometry(new WorldDocument(), Lib)
            .GeometryOf(new WorldObject { Id = "X", Name = "X", Kind = WorldObjectKind.Component, PartId = "hc-sr04", PresetId = "hc-sr04" }).SensorAxis.Normalized();

        /// <summary>The turn that lays X along one way and Z along another across it.</summary>
        private static Quat Facing(Vec3 x, Vec3 z)
        {
            var first = Quat.FromYaw(Math.Atan2(x.Y, x.X)) * Quat.FromAxisAngle(Vec3.UnitY, -Math.Asin(Math.Max(-1, Math.Min(1, x.Z))));
            var up = first.InverseRotate(z);
            return (first * Quat.FromAxisAngle(Vec3.UnitX, Math.Atan2(-up.Y, up.Z))).Normalized();
        }

        /// <summary>A board's IMUs and its compass each tell their own: under one name the last to measure hid the others. A spinning board's IMU feels the pull outwards from the axis.</summary>
        [Fact]
        public void EachModuleOfABoardHasItsOwnReading()
        {
            var sch = SpiceExportTests.Circuit("x", Loose("gy-521"), Loose("gy-521"), Loose("gy-271"));
            var board = BoardDocument.Synchronize(sch, Lib);
            (board.Width, board.Height) = (100, 60);
            string[] refs = sch.Parts.Select(p => p.RefDes).ToArray();
            foreach (var c in board.Components) (c.X, c.Y) = c.RefDes == refs[0] ? (15, 30) : c.RefDes == refs[1] ? (80, 30) : (50, 10);
            sch.Board = board;
            var w = new WorldDocument();
            Place(w, sch, new WorldPose { Z = 5 }).IsStatic = false;
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            Assert.True(r.TryGetBody("O1", out _));
            var body = r.Physics!.Scene.FindBody("O1")!;
            body.AngularVelocity = new Vec3(0, 0, 20);
            for (int i = 0; i < 6; i++) r.Step(0.02);
            string[] names = r.Sensors.List().Where(s => (string?)s!["object"] == "O1").Select(s => (string)s!["name"]!).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            _out.WriteLine(string.Join(" ", names));
            foreach (string name in new[] { "O1/" + refs[0] + ".imu", "O1/" + refs[1] + ".imu", "O1/" + refs[2] + ".compass" }) Assert.Contains(name, names);
            foreach (string at in refs.Take(2))
            {
                var part = r.Sensing!.Seated("O1/" + at)!;
                var reading = r.Sensing.Sensors.Get<ImuReading>("O1/" + at)!;
                var bounds = r.Sensing.PoseOf(part);
                // it falls free: what it feels is the turning alone, ω²·r from the axis through the board's centre of mass to the module's middle
                double spin = body.AngularVelocity.Z, felt = reading.TrueAccel.Length;
                var box = new ApproximateGeometry(new WorldDocument(), Lib).GeometryOf(part);
                var middle = bounds.Position + bounds.Orientation.Rotate((box.Min + box.Max) * 0.5) - body.Position;
                double due = spin * spin * Math.Sqrt(middle.X * middle.X + middle.Y * middle.Y);
                _out.WriteLine(FormattableString.Invariant($"{at}: {felt:0.00} m/s², ω²r {due:0.00}"));
                Assert.InRange(felt, 0.95 * due - 0.1, 1.05 * due + 0.1);
                Assert.True(due > 5);
            }

            Assert.NotNull(r.Sensing!.Sensors.Get<CompassReading>("O1"));   // by its board's name: the first that tells of one
            Assert.NotNull(r.Sensing.Sensors.Get<ImuReading>("O1"));
        }

        /// <summary>A GPS module on a carrier board finds its place on the Earth; it never had a fix.</summary>
        [Fact]
        public void AGpsOnABoardHasAFix()
        {
            var w = new WorldDocument();
            var sch = SpiceExportTests.Circuit("x", ("gps-neo6m", "", string.Join(" ", Lib.Get("gps")!.Pins.Select(p => p.Name == "VCC" ? "P" : p.Name == "GND" ? "GND" : "-"))), ("psu-5v", "", "P GND"));
            Place(w, sch, new WorldPose { X = 3, Z = 0.3 });
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            string name = "O1/" + sch.Parts[0].RefDes + ".gps";
            for (int i = 0; i < 700 && !((bool?)r.Sensors.Read(name)["valid"] ?? false); i++) r.Step(0.05);
            var told = r.Sensors.Read(name);
            _out.WriteLine(FormattableString.Invariant($"{name} at {r.Time:0.0} s: {told.ToJsonString()}"));
            Assert.True((bool)told["valid"]!);
        }

        /// <summary>A LiDAR plugged into a header is beside the board, the drawing does not say where: it measures nothing, and that is told.</summary>
        [Theory]
        [InlineData("lidar-a1", true)]
        [InlineData("qtr-8a-array", true)]
        [InlineData("tcrt5000", false)]
        public void WhatStandsBesideTheBoardIsToldOf(string preset, bool told)
        {
            if (Lib.FindPreset(preset) == null) preset = Lib.Presets.First(p => p.PartId == SensingParts.LidarId).Id;
            var w = new WorldDocument();
            Place(w, Board(preset, 0, false), new WorldPose { Z = 0.3 });
            using var r = Run(w, 0.02);
            var said = r.Compiled!.WarningsTold.Where(x => x.English.Contains("only its header is on the board")).ToList();
            Assert.Equal(told ? 1 : 0, said.Count);
        }
    }
}
