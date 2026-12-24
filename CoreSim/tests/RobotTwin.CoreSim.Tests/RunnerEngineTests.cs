using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[per-surec] What the app sees of a running world (Automation/Engine): values of one moment and commands, never an object of the engine's.</summary>
    public class RunnerEngineTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        private static (WorldRunner Run, IEngine Engine, string Arm, string Plc) Cell()
        {
            var world = new WorldDocument();
            var arm = world.AddComponent(Lib, "arm-rw6-850", new WorldPose());
            arm.IsStatic = true;
            var plc = world.AddComponent(Lib, CellParts.PlcId, new WorldPose { X = 1 });
            plc.Parameters["program"] = "VAR Sayac : INT; Hiz : INT := 5; END_VAR\nSayac := Sayac + 1;";
            var run = new WorldRunner(world, new RunnerOptions { Firmware = false });
            return (run, new RunnerEngine(run), arm.Id, plc.Id);
        }

        [Fact]
        public void AnArmIsDrivenAndReadThroughTheBoundary()
        {
            var (run, engine, arm, _) = Cell();
            using (run)
            {
                var before = engine.Arms.Of(arm)!;
                var target = before.Reference.Select((q, i) => i == 0 ? q + 0.3 : q).ToArray();
                engine.Arms.SetOverride(arm, 0.5);
                engine.Arms.MoveJ(arm, target, 1.0);
                run.Step(0.1);
                Assert.Equal(ArmState.Moving, engine.Arms.Of(arm)!.State);
                for (int i = 0; i < 40 && engine.Arms.Of(arm)!.State != ArmState.Idle; i++) run.Step(0.1);
                run.Step(0.2);
                var after = engine.Arms.Of(arm)!;
                Assert.Equal(target[0], after.Measured[0], 3);
                Assert.Equal(0.5, after.Override);
                Assert.Equal(run.Physics!.ArmOf(arm)!.Controller.TcpMeasured.P, after.Tcp.P);

                // What was read stays as it was: nothing in it follows the run.
                Assert.Equal(target[0] - 0.3, before.Reference[0], 12);
                Assert.Equal(ArmState.Idle, before.State);

                engine.Arms.JogJoint(arm, 1, 0.05);
                run.Step(1);
                Assert.Equal(after.Reference[1] + 0.05, engine.Arms.Of(arm)!.Reference[1], 6);
            }
        }

        [Fact]
        public void APlcIsReadWrittenAndLoadedThroughTheBoundary()
        {
            var (run, engine, _, plc) = Cell();
            using (run)
            {
                run.Step(0.2);
                var reading = engine.Plcs.Of(plc)!;
                Assert.True(reading.Running);
                Assert.True(reading.Scans > 10, $"{reading.Scans} scans in 0.2 s");
                Assert.Contains(reading.Watch, w => w.Name.Equals("Sayac", StringComparison.OrdinalIgnoreCase));
                Assert.Equal(8, reading.Inputs.Count);

                Assert.True(engine.Plcs.Write(plc, "Hiz", 42));
                Assert.Equal(42, engine.Plcs.Read(plc, "Hiz"));
                Assert.False(engine.Plcs.Write(plc, "Yok", 1));
                Assert.True(double.IsNaN(engine.Plcs.Read(plc, "Yok")));

                // A program that does not build is refused and the one that runs goes on.
                Assert.NotEmpty(engine.Plcs.Load(plc, "bu bir program degil"));
                run.Step(0.1);
                Assert.True(engine.Plcs.Of(plc)!.Scans > reading.Scans);

                Assert.Empty(engine.Plcs.Load(plc, "VAR Baska : INT := 7; END_VAR\nBaska := Baska;"));
                run.Step(0.05);
                Assert.Equal(7, engine.Plcs.Read(plc, "Baska"));
            }
        }

        [Fact]
        public void WhatIsNotThereIsNull()
        {
            var (run, engine, arm, plc) = Cell();
            using (run)
            {
                Assert.Null(engine.Arms.Of(plc));
                Assert.Null(engine.Plcs.Of(arm));
                Assert.Null(engine.Plcs.Write(arm, "x", 1));
                Assert.Null(engine.CableOf("yok"));
                Assert.Null(engine.ConveyorOf(arm));
                Assert.Null(engine.HeatOf("yok"));
                Assert.Null(engine.PoseOf("yok"));
                Assert.Null(engine.MotionOf("yok"));
                Assert.Null(engine.JointValue("yok"));
                Assert.Empty(engine.LivingHingesOf(arm));
                engine.Arms.Start("yok");   // a key on nothing does nothing
                engine.Arms.Load(plc, string.Empty, string.Empty);
                Assert.Equal(run.Physics!.TemperatureOf(arm), engine.HeatOf(arm)!.TemperatureC);
            }
        }

        /// <summary>A rover's sensors, its camera's pictures (asked for, drawn elsewhere, handed in), its motors and its sound.</summary>
        [Fact]
        public void SensorsAndCamerasAreReadThroughTheBoundary()
        {
            var world = WorldCatalog.Build("sensor-rover", Lib)!;
            using var run = new WorldRunner(world, new RunnerOptions { Firmware = false, DrawsCameras = false });
            IEngine engine = new RunnerEngine(run);
            var sensing = engine.Sensing!;
            string camera = world.Objects.Single(o => o.Name == "Ön kamera").Id, motor = world.Objects.First(o => o.Name == "Sol enkoderli motor").Id;
            sensing.Keeps = true;
            run.Step(0.3);

            var kept = sensing.TakeKept();
            Assert.Contains(kept, r => r is ImuReading);
            Assert.Contains(kept, r => r is LidarReading);
            Assert.Contains(kept, r => r is EncoderReading);
            Assert.DoesNotContain(kept, r => r is CameraReading);
            foreach (var one in kept.GroupBy(r => r.ObjectId)) Assert.True(one.Zip(one.Skip(1), (a, b) => a.Time <= b.Time).All(ordered => ordered), one.First().Name);
            Assert.Same(kept.Last(r => r is ImuReading), sensing.Readings.Single(r => r is ImuReading));
            Assert.Empty(sensing.TakeKept());

            Assert.True(sensing.PictureDue);
            var shot = Assert.Single(sensing.DuePictures());
            var view = Assert.Single(sensing.Cameras);
            Assert.Equal((camera, 320, 240), (view.Id, view.Width, view.Height));
            Assert.Equal(view, shot.View);
            Assert.InRange((view.Eye - engine.PoseOf(camera)!.Value.Position).Length, 0.001, 0.05);
            sensing.Submit(shot, Enumerable.Repeat((byte)90, 320 * 240 * 4).ToArray());
            var picture = Assert.IsType<CameraReading>(sensing.Of(camera));
            Assert.Equal((1L, shot.Time), (picture.FrameIndex, picture.Time));
            Assert.False(sensing.PictureDue);
            Assert.Empty(sensing.DuePictures());
            Assert.Single(sensing.DuePictures(all: true));

            var drive = engine.Circuit.MotorOf(motor)!;
            Assert.True(Math.Abs(drive.Rpm) > 20 && drive.Current != 0 && drive.WindingC > 0, drive.ToString());
            Assert.Contains(sensing.Sounds, s => s.ObjectId == motor && s.Pascal > 0 && s.Tones.Count > 0);
            Assert.All(sensing.RingsAfter(0.2), r => Assert.True(r.Time > 0.2));

            sensing.Keeps = false;
            run.Step(0.05);
            Assert.Empty(sensing.TakeKept());
        }

        /// <summary>A part's own display and one on a board show the same sketch's picture, told once each time it changes.</summary>
        [Fact]
        public void DisplaysPinsAndLampsAreReadThroughTheBoundary()
        {
            var design = new Schematic();
            var onBoard = new Dictionary<string, string>();
            foreach (var (preset, x) in new[] { ("arduino-uno", 0), ("lcd1602-i2c", 60), ("oled-128x64", 120) })
            {
                var part = design.AddPart(Lib, preset, new GridPoint(x, 0));
                onBoard[preset] = part.RefDes;
                if (preset == "arduino-uno") part.Parameters["firmware"] = "builtin:i2c-displays.hex";
                foreach (var pin in Lib.Find(part.PartId)!.Pins)
                {
                    string? net = preset == "arduino-uno"
                        ? pin.Name switch { "5V" => "VCC", "GND2" => "GND", "A4" => "SDA", "A5" => "SCL", _ => null }
                        : pin.Name is "VCC" or "GND" or "SDA" or "SCL" ? pin.Name : null;
                    if (net != null) design.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pin.X, pin.Y) });
                }
            }

            var world = WorldCatalog.Build("displays", Lib)!;
            var board = world.AddBoard(world.AddDesign(new ProjectPackage { Schematic = design }), new WorldPose { X = 0.4 });
            var options = new RunnerOptions();
            options.FirmwareSearchPath.Add(AvrHeadlessBuildTests.FirmwareFolder());
            using var run = new WorldRunner(world, options);
            var circuit = new RunnerEngine(run).Circuit;
            string lcd = world.Objects.Single(o => o.PresetId == "lcd1602-i2c").Id, oled = world.Objects.Single(o => o.PresetId == "oled-128x64").Id, uno = world.Objects.Single(o => o.PresetId == "arduino-uno").Id;
            Assert.Equal(2, circuit.ProgrammedBoards);
            run.Step(1.0);

            var text = circuit.DisplayOf(lcd, string.Empty, -1)!;
            Assert.Equal((DisplayKind.Character, 16 * DisplayFrame.CellWidth, 2 * DisplayFrame.CellHeight, 1.0), (text.Kind, text.Width, text.Height, text.Light));
            Assert.InRange(text.Dots.Count(d => d != 0), 40, text.Dots.Length / 2);
            var pixels = circuit.DisplayOf(oled, string.Empty, -1)!;
            Assert.Equal((DisplayKind.Graphic, 128, 64), (pixels.Kind, pixels.Width, pixels.Height));
            Assert.Contains((byte)1, pixels.Dots);
            Assert.Null(circuit.DisplayOf(lcd, string.Empty, text.Version));
            Assert.Null(circuit.DisplayOf(uno, string.Empty, -1));
            Assert.Null(circuit.DisplayOf(board.Id, "YOK", -1));

            var boardText = circuit.DisplayOf(board.Id, onBoard["lcd1602-i2c"], -1)!;
            Assert.Equal(text.Dots.Take(16 * DisplayFrame.CellWidth), boardText.Dots.Take(16 * DisplayFrame.CellWidth));   // (its first line stands still, the second counts)
            Assert.Equal(DisplayKind.Graphic, circuit.DisplayOf(board.Id, onBoard["oled-128x64"], -1)!.Kind);

            var clock = circuit.PinOf(uno, "A5")!;
            Assert.InRange(clock.Voltage, 0, 5.5);
            Assert.False(clock.Overridden);
            Assert.Null(circuit.PinOf(null, "A5"));   // two boards: which one is asked
            Assert.Null(circuit.PinOf(uno, "Z9"));
            Assert.Null(circuit.ServoOf(uno));
            var colours = new[] { ((byte)1, (byte)2, (byte)3) };
            Assert.False(circuit.LampsOf("yok", new[] { "power" }, colours));
            Assert.Equal(((byte)0, (byte)0, (byte)0), colours[0]);
            Assert.NotNull(circuit.SupplyReport());
        }

        /// <summary>Parts of the design that cross as they are, and plain structures of the engine's (nothing in them follows a run).</summary>
        private static readonly HashSet<Type> Plain = new HashSet<Type>
        {
            typeof(string), typeof(Vec3), typeof(Quat), typeof(Transform3), typeof(FlexReading), typeof(ArmModel), typeof(StError),
            typeof(TimedLoad), typeof(LdProgram), typeof(FbdProgram), typeof(MeshModel), typeof(PhysicsTimes),
            typeof(CellState),               // a machine at one moment, never written again
            typeof(SensorReading),           // published whole, a new one in its place (IEngineSensing)
            typeof(CameraMotion), typeof(SoundTone), typeof(ToleranceDraw), typeof(Sdk.SdkRunnerStatus),
            typeof(WaterBody),               // a copy (WaterBody.Snapshot)
            typeof(WorldFrame),              // the caller's own, written into
            typeof(WorldPhysics.SteamView)   // written again four heat steps later (IEngineView.Steam says so): too big to copy each time
        };

        /// <summary>A run tells what it has done without changing it: the same two runs give the same digest, asked in between or not.</summary>
        [Fact]
        public void TellingOfItsWorkDoesNotChangeARun()
        {
            WorldDocument World()
            {
                var w = new WorldDocument();
                w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.3, Pitch = 20 });
                w.AddBody("cylinder", 0.04, 0.04, 0.08, new WorldPose { X = 0.02, Z = 0.5 });
                return w;
            }

            using var quiet = new WorldRunner(World(), new RunnerOptions { Firmware = false });
            using var asked = new WorldRunner(World(), new RunnerOptions { Firmware = false });
            IEngineTelemetry told = new RunnerEngine(asked).Telemetry;
            var before = told.Times;
            for (int i = 0; i < 25; i++)
            {
                quiet.Step(0.02);
                asked.Step(0.02);
                told.Digest();
                Assert.Contains("gövdeler", told.Report());
            }

            Assert.Equal(new RunnerEngine(quiet).Telemetry.Digest(), told.Digest());
            Assert.Equal(0, before.Steps);   // a copy
            Assert.True(told.Times.Steps > 100 && told.Times.Bodies > 0);
            Assert.True(told.TopSpeed >= 0 && told.Step.Step > 0);
            Assert.False(told.StepUnderWay);
        }

        /// <summary>What a scene draws, taken at one moment, stays as it was while the world goes on; a pull goes through the boundary both ways.</summary>
        [Fact]
        public void WhatIsDrawnIsTakenAtOneMoment()
        {
            var world = new WorldDocument();
            var glass = world.AddBody("cylinder", 0.08, 0.08, 0.1, new WorldPose { Z = 0.05 });
            glass.Parameters["liquid"] = "ethanol";
            var box = world.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.4, Z = 1 });
            using var run = new WorldRunner(world, new RunnerOptions { Firmware = false });
            IEngine engine = new RunnerEngine(run);
            var view = engine.View;

            var liquid = Assert.Single(view.Liquids());
            var place = view.DrawnPoseOf(box.Id)!.Value;
            var shapes = view.CollisionShapes();
            var (particles, height) = (liquid.Positions.ToArray(), shapes.Single(s => s.BodyId == box.Id).Position.Z);
            Assert.Equal((glass.Id, "ethanol", 1), (liquid.ObjectId, liquid.Kind, view.LiquidCount));
            Assert.Equal(liquid.Positions.Length, liquid.Velocities.Length);
            Assert.Equal(shapes.Select(s => s.BodyId), view.CollisionPoses().Select(p => p.BodyId));

            Assert.True(engine.BeginPull(box.Id, place.Position));
            engine.MovePull(place.Position + new Vec3(0.2, 0, 0));
            run.Step(0.2);
            Assert.True(engine.Pull!.Force.Length > 0);
            var given = engine.EndPull();
            Assert.Equal(box.Id, given!.Target);
            Assert.Null(engine.Pull);

            Assert.Equal(particles, liquid.Positions);   // what was taken is not the engine's own
            Assert.Equal(height, shapes.Single(s => s.BodyId == box.Id).Position.Z);
            Assert.True(view.DrawnPoseOf(box.Id)!.Value.Position.X > place.Position.X + 0.05);
            Assert.True(view.BodyOf(box.Id)!.Moves);
            Assert.InRange(view.Time, 0.19, 0.21);
            Assert.False(view.IsParted(box.Id));
            Assert.Null(view.SheetOf(box.Id));
            Assert.Null(view.JetOf(box.Id));
            Assert.Null(view.CellOf(box.Id));
        }

        /// <summary>
        /// A rope, a machine or a body handed out of the engine would tie the app to its process: every type that crosses is a
        /// number, a list, an array of numbers, a tuple, or a record or read-only structure of these.
        /// </summary>
        [Fact]
        public void OnlyValuesCross()
        {
            var wrong = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<Type>();
            void Look(Type type, string where)
            {
                if (type.IsByRef || type.IsPointer) wrong.Add($"{where}: {type}");
                type = Nullable.GetUnderlyingType(type) ?? type;
                if (type.IsPrimitive || type.IsEnum || type == typeof(void) || Plain.Contains(type) || !seen.Add(type)) return;
                if (type.IsArray)
                {
                    var each = type.GetElementType()!;
                    if (!each.IsPrimitive && !each.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal)) wrong.Add($"{where}: {type}");
                    Look(each, where);
                    return;
                }

                if (type.IsGenericType)
                {
                    var open = type.GetGenericTypeDefinition();
                    bool list = open == typeof(IReadOnlyList<>) || open == typeof(IEnumerable<>) || open == typeof(IReadOnlyCollection<>) || open == typeof(SortedDictionary<,>), tuple = type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal);
                    if (!list && !tuple) wrong.Add($"{where}: {type}");
                    foreach (var inner in type.GetGenericArguments()) Look(inner, where);
                    return;
                }

                bool record = type.GetMethod("<Clone>$") != null || type.IsValueType && type.IsDefined(typeof(System.Runtime.CompilerServices.IsReadOnlyAttribute), false);
                if (!record) wrong.Add($"{where}: {type.Name}");
                foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)) Look(p.PropertyType, type.Name + "." + p.Name);
            }

            var faces = new[] { typeof(IWorldState), typeof(IEngine), typeof(IEngineArms), typeof(IEnginePlcs), typeof(IEngineView), typeof(IEngineTelemetry),
                typeof(IEngineCircuit), typeof(IEngineRadio), typeof(IEngineScripts), typeof(IEngineSensing) };
            foreach (var face in faces)
                foreach (var m in face.GetMethods().Where(m => !faces.Contains(m.ReturnType)))
                    Cross(m);

            void Cross(MethodInfo m)
            {
                Look(m.ReturnType, m.DeclaringType!.Name + "." + m.Name);
                foreach (var p in m.GetParameters()) Look(p.ParameterType, m.DeclaringType!.Name + "." + m.Name + "(" + p.Name + ")");
            }

            Assert.True(seen.Count > 20, $"{seen.Count} types looked at");
            Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        }
    }
}
