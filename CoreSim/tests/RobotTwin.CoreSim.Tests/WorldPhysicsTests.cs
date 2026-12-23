using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    public class WorldPhysicsTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public WorldPhysicsTests(ITestOutputHelper output)
        {
            _out = output;
        }

        /// <summary>Simple geometry: bodies from their size, TT motor 37×22.5×18.8 mm with a shaft along +Y.</summary>
        private static WorldBodyGeometry Geometry(WorldObject o)
        {
            if (o.Kind == WorldObjectKind.Body)
            {
                var g = new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = 0.05 };
                if (o.Shape == "wheel")
                {
                    g.Min = new Vec3(-o.SizeX / 2, -o.SizeZ / 2, 0);
                    g.Max = new Vec3(o.SizeX / 2, o.SizeZ / 2, o.SizeX);
                    g.Shape = "cylinder-y";
                    g.MassKg = 0.03;
                }

                return g;
            }

            if (o.PartId == "dc-motor")
            {
                return new WorldBodyGeometry
                {
                    Min = new Vec3(-0.0185, -0.01125, 0), Max = new Vec3(0.0185, 0.01125, 0.0188), MassKg = 0.03,
                    PortName = "shaft", PortPivot = new Vec3(-0.011, 0.0185, 0.0094), PortAxis = Vec3.UnitY
                };
            }

            if (o.PartId == "servo")
            {
                return new WorldBodyGeometry
                {
                    Min = new Vec3(-0.0114, -0.0061, 0), Max = new Vec3(0.0114, 0.0061, 0.0227), MassKg = 0.009,
                    PortName = "horn", PortPivot = new Vec3(-0.0054, 0, 0.031), PortAxis = Vec3.UnitZ
                };
            }

            if (o.PartId == "hc-sr04")
            {
                // Module standing up, transducers looking along -Y.
                return new WorldBodyGeometry
                {
                    Min = new Vec3(-0.0225, -0.008, 0), Max = new Vec3(0.0225, 0.004, 0.023), MassKg = 0.009,
                    SensorOrigin = new Vec3(0, -0.008, 0.014), SensorAxis = new Vec3(0, -1, 0)
                };
            }

            return new WorldBodyGeometry { Min = new Vec3(-0.03, -0.02, 0), Max = new Vec3(0.03, 0.02, 0.015), MassKg = 0.05 };
        }

        [Fact]
        public void DroppedBoxFallsAndRestsOnTheFloor()
        {
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.1, 0.1, 0.05, new WorldPose { Z = 0.3 });
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            var pose = p.PoseOf(box.Id)!.Value;
            _out.WriteLine($"box base z = {pose.Position.Z * 1000:F2} mm");
            Assert.InRange(pose.Position.Z, -0.002, 0.002);
        }

        [Fact]
        public void BatteryDrivenMotorTurnsTheWheelOnItsShaft()
        {
            var w = new WorldDocument();
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.2 });
            var stand = w.AddBody("box", 0.06, 0.04, 0.03, new WorldPose());
            stand.IsStatic = true;
            var motor = w.AddComponent(Lib, "motor-tt", new WorldPose { Z = 0.03 });
            var wheel = w.AddBody("wheel", 0.065, 0.026, 0.026, new WorldPose { X = -0.011, Y = 0.0335, Z = 0.0394 - 0.0325 });
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = stand.Id });
            w.Joints.Add(new WorldJoint { Id = "J2", ObjectA = wheel.Id, ObjectB = motor.Id, PortB = "shaft" });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 22);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, Geometry, wc);
            double start = p.PortAngle(motor.Id);
            for (int i = 0; i < 1000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var m = wc.Compiled.DevicesOf(wc.ComponentRef(motor.Id)!).OfType<DcMotor>().Single();
            double turns = (p.PortAngle(motor.Id) - start) / (2 * Math.PI);
            _out.WriteLine($"motor {m.OutputRpm:F0} rpm, {m.Current * 1000:F0} mA, load {m.LoadTorque * 1000:F2} mN·m, shaft turned {turns:F2} rev");
            Assert.True(Math.Abs(p.PortAngle(motor.Id) - start) > 1.0, "the shaft must turn");
            Assert.Equal(m.OutputTorque, p.ShaftTorque(motor.Id), 12);   // the scene's label and the inspector say the same
            Assert.True(p.ShaftTorque(motor.Id) * turns > 0, "its torque turns it the way it goes");
            Assert.Equal(0, p.ShaftTorque(wheel.Id));
            var wp = p.PoseOf(wheel.Id)!.Value;
            var hub = wp.Position + wp.Orientation.Rotate(new Vec3(0, 0, 0.0325));
            _out.WriteLine($"wheel hub at z = {hub.Z * 1000:F1} mm (shaft at 39.4 mm)");
            Assert.InRange(hub.Z, 0.036, 0.043);   // the wheel stays on the shaft (does not fall to the floor)

            // The electrical side must match the TT motor's datasheet (6 V: 200 rpm, 0.15 A unloaded) —
            // a free wheel is almost no load, so current ≈ no-load current and speed ≈ no-load speed
            // scaled to the voltage actually on the terminals (after battery, cable and contact drops).
            double vm = Math.Abs(wc.Compiled.PinVoltage(sim, wc.ComponentRef(motor.Id)!, "A") - wc.Compiled.PinVoltage(sim, wc.ComponentRef(motor.Id)!, "B"));
            double expectedRpm = 200 * vm / 6.0;
            _out.WriteLine($"terminal {vm:F2} V → datasheet no-load ≈ {expectedRpm:F0} rpm; model {Math.Abs(m.OutputRpm):F0} rpm, {Math.Abs(m.Current) * 1000:F0} mA");
            Assert.InRange(vm, 5.0, 6.6);                                     // 4×AA under 0.15 A, minus wiring
            Assert.InRange(Math.Abs(m.Current), 0.13, 0.22);                  // no-load 0.15 A + wheel bearing friction
            Assert.InRange(Math.Abs(m.OutputRpm), expectedRpm * 0.88, expectedRpm * 1.02);   // slightly below no-load, never above
            // The physics shaft and the electrical motor are the same machine: turns ≈ rpm × time minus spin-up.
            Assert.InRange(Math.Abs(turns), Math.Abs(m.OutputRpm) / 60 * 0.80, Math.Abs(m.OutputRpm) / 60 * 1.01);
            // Energy: electrical power in covers the shaft power out.
            Assert.True(vm * Math.Abs(m.Current) > Math.Abs(m.LoadTorque) * Math.Abs(m.OutputRpm) * 2 * Math.PI / 60);
        }

        [Fact]
        public void ServoHoldsItsArmAtTheCommandedAngle()
        {
            var w = new WorldDocument();
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.2 });
            var gen = w.AddComponent(Lib, "signal-generator", new WorldPose { X = -0.1 });
            // 50 Hz, 1.5 ms pulses = centre.
            gen.Parameters["shape"] = "square";
            var servo = w.AddComponent(Lib, "servo-sg90", new WorldPose());
            servo.IsStatic = true;
            var arm = w.AddBody("box", 0.08, 0.01, 0.003, new WorldPose { X = -0.0054 + 0.04, Z = 0.031 });
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = arm.Id, ObjectB = servo.Id, PortB = "horn" });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = servo.Id, Pin = "V+" });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = servo.Id, Pin = "GND" });
            var wc = WorldCompiler.Compile(w, Lib, c => 0.2);
            var s = wc.Compiled.DevicesOf(wc.ComponentRef(servo.Id)!).OfType<Servo>().Single();
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, Geometry, wc);
            // Drive the servo command directly (no pulse source needed for the mechanical check).
            typeof(Servo).GetProperty("TargetAngleDeg")!.SetValue(s, 135.0);
            for (int i = 0; i < 1500; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            double deg = p.PortAngle(servo.Id) * 180 / Math.PI;
            _out.WriteLine($"horn {deg:F1}° (target +45°), servo reports {s.AngleDeg:F1}°, current {s.SupplyCurrent * 1000:F0} mA");
            Assert.InRange(deg, 38, 52);
            Assert.InRange(s.AngleDeg, 128, 142);
        }
        [Fact]
        public void UltrasonicSensorMeasuresTheBoxInFrontOfIt()
        {
            var w = new WorldDocument();
            var sonar = w.AddComponent(Lib, "hc-sr04", new WorldPose());
            sonar.IsStatic = true;
            var wall = w.AddBody("box", 0.2, 0.02, 0.05, new WorldPose { Y = -0.31 });
            wall.IsStatic = true;
            var wc = WorldCompiler.Compile(w, Lib, c => 0.2);
            var dev = wc.Compiled.DevicesOf(wc.ComponentRef(sonar.Id)!).OfType<UltrasonicSensor>().Single();
            var p = WorldPhysics.Build(w, Geometry, wc);
            for (int i = 0; i < 50; i++) p.Advance(1e-3, null);
            _out.WriteLine($"sonar reads {dev.Distance * 1000:F1} mm (wall face at 292 mm from the sensor face)");
            Assert.InRange(dev.Distance, 0.285, 0.30);

            // Nothing in front: beyond the maximum range.
            wall.Pose = new WorldPose { Y = 0.5 };
            var p2 = WorldPhysics.Build(w, Geometry, wc);
            for (int i = 0; i < 50; i++) p2.Advance(1e-3, null);
            Assert.True(dev.Distance > dev.MaxRange);
        }

        [Fact]
        public void CarExampleStartsWithoutPartsInsideEachOther()
        {
            var w = WorldExamples.Car(Lib);
            var p = WorldPhysics.Build(w, Geometry, null);
            var overlaps = p.FindInterpenetrations();
            foreach (var (a, b, d) in overlaps) _out.WriteLine($"{w.Find(a)?.Name} ↔ {w.Find(b)?.Name}: {d * 1000:F1} mm");
            Assert.Empty(overlaps);
        }

        [Fact]
        public void TwoWheelCarDrivesAcrossTheFloor()
        {
            var w = WorldExamples.Car(Lib);
            var plate = w.Objects[0];
            var wc = WorldCompiler.Compile(w, Lib, c => 0.12);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, Geometry, wc);
            var start = p.PoseOf(plate.Id)!.Value.Position;
            for (int i = 0; i < 2000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var end = p.PoseOf(plate.Id)!.Value;
            var d = end.Position - start;
            var up = end.Orientation.Rotate(Vec3.UnitZ);
            var motors = w.Objects.Where(o => o.PartId == "dc-motor").Select(o => wc.Compiled.DevicesOf(wc.ComponentRef(o.Id)!).OfType<DcMotor>().Single()).ToList();
            _out.WriteLine($"moved ({d.X * 1000:F0}, {d.Y * 1000:F0}, {d.Z * 1000:F0}) mm, up.z {up.Z:F3}; motors {string.Join(", ", motors.Select(m => $"{m.OutputRpm:F0} rpm {m.Current * 1000:F0} mA"))}");
            Assert.True(new Vec3(d.X, d.Y, 0).Length > 0.25, "the car must drive (≥ 25 cm in 2 s)");
            Assert.True(up.Z > 0.9, "and stay upright");
        }

        /// <summary>
        /// [kilit] Two hinges holding the same two parts must share one axis line: a servo's horn 0.1 mm beside the hinge drawn for
        /// its arm locked a car's steering, with no word of why. Said for 0.1 mm and for axes leaning apart; not for one line.
        /// </summary>
        [Fact]
        public void HingesHoldingTheSamePartsOffOneLineAreToldAsLocked()
        {
            IReadOnlyList<ConsistencyIssue> Locked(double offX, double lean)
            {
                var w = new WorldDocument();
                var frame = w.AddBody("box", 0.1, 0.1, 0.01, new WorldPose { Z = 0.05 }, "PLA");
                frame.IsStatic = true;
                var servo = w.AddBody("box", 0.02, 0.01, 0.02, new WorldPose { Z = 0.07 }, "PLA");
                var arm = w.AddBody("box", 0.03, 0.004, 0.002, new WorldPose { Z = 0.1 }, "PLA");
                var horn = w.AddBody("box", 0.008, 0.008, 0.002, new WorldPose { Z = 0.095 }, "PLA");
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = servo.Id, ObjectB = frame.Id });
                w.Joints.Add(new WorldJoint { Id = "J2", Kind = WorldJointKind.Fixed, ObjectA = arm.Id, ObjectB = horn.Id });
                w.Joints.Add(new WorldJoint { Id = "J3", Name = "horn", Kind = WorldJointKind.Hinge, ObjectA = horn.Id, ObjectB = servo.Id, AnchorZ = 0.095, AxisZ = 1 });
                w.Joints.Add(new WorldJoint { Id = "J4", Name = "arm", Kind = WorldJointKind.Hinge, ObjectA = arm.Id, ObjectB = frame.Id, AnchorX = offX, AnchorZ = 0.1, AxisX = Math.Sin(lean), AxisZ = Math.Cos(lean) });
                return WorldPhysics.Build(w, Geometry, null).LockedJoints();
            }

            Assert.Empty(Locked(0, 0));
            var off = Assert.Single(Locked(1e-4, 0));
            var leaning = Assert.Single(Locked(0, 0.01));
            _out.WriteLine(off.Message + " / " + leaning.English);
            Assert.Equal(1e-4, off.Amount, 9);
            Assert.Contains("0.10 mm", off.English);
            Assert.Contains("horn", off.English);
            Assert.InRange(leaning.Amount, 0.0099, 0.0101);
        }

        /// <summary>
        /// [montaj-ici] An assembly told not to collide with itself (one part's switch is enough): none of its parts collide with
        /// one another, three hinges apart and a panel glued to the chassis included, while a part not joined to it still does;
        /// without the switch the two-joint rule stands.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnAssemblyToldNotToCollideWithItselfPassesThroughItsOwnParts(bool quiet)
        {
            var w = new WorldDocument();
            var chassis = w.AddBody("box", 0.2, 0.1, 0.02, new WorldPose { Z = 0.05 }, "PLA");
            var panel = w.AddBody("box", 0.2, 0.004, 0.05, new WorldPose { Y = 0.06, Z = 0.07 }, "PLA");
            var knuckle = w.AddBody("box", 0.006, 0.006, 0.006, new WorldPose { X = 0.08, Y = 0.07, Z = 0.03 }, "PLA");
            var wheel = w.AddBody("wheel", 0.03, 0.03, 0.013, new WorldPose { X = 0.08, Y = 0.085, Z = 0.015 }, "PLA");
            var arm = w.AddBody("box", 0.01, 0.01, 0.04, new WorldPose { X = -0.08, Z = 0.1 }, "PLA");
            var tip = w.AddBody("box", 0.01, 0.01, 0.04, new WorldPose { X = -0.08, Z = 0.15 }, "PLA");
            var end = w.AddBody("box", 0.01, 0.01, 0.04, new WorldPose { X = -0.08, Z = 0.2 }, "PLA");
            var stranger = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.3 }, "PLA");
            void Join(WorldJointKind kind, WorldObject a, WorldObject b) =>
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = kind, ObjectA = a.Id, ObjectB = b.Id, AnchorX = a.Pose.X, AnchorY = a.Pose.Y, AnchorZ = a.Pose.Z, AxisZ = 1 });
            Join(WorldJointKind.Fixed, panel, chassis);
            Join(WorldJointKind.Hinge, knuckle, chassis);
            Join(WorldJointKind.Hinge, wheel, knuckle);
            Join(WorldJointKind.Hinge, arm, chassis);
            Join(WorldJointKind.Hinge, tip, arm);
            Join(WorldJointKind.Hinge, end, tip);
            if (quiet) tip.Parameters[WorldPhysics.AssemblyCollisionKey] = "off";   // any one of its parts
            Assert.Equal(7, WorldPhysics.AssemblyOf(w, wheel).Count);
            var p = WorldPhysics.Build(w, Geometry, null);
            SceneBody Body(WorldObject o) => p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, o));
            bool Apart(WorldObject a, WorldObject b) => p.Scene.NoCollide.Contains((Body(a), Body(b))) || p.Scene.NoCollide.Contains((Body(b), Body(a)));
            Assert.Equal(quiet, Apart(wheel, panel));   // three joints apart
            Assert.Equal(quiet, Apart(end, chassis));
            Assert.Equal(quiet, Apart(end, wheel));
            Assert.True(Apart(knuckle, chassis));   // one joint: never collide
            Assert.False(Apart(stranger, chassis));
            Assert.False(Apart(stranger, wheel));
        }
    }
}
