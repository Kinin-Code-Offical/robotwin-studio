using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [rotor-satir] A DC motor's rotor takes part in the bodies' solve: the motor and what it turns are one inertia, whatever
    /// the share of each. The judge is the motor's own circuit model alone, given the load's inertia as a number.
    /// </summary>
    public class RotorInertiaTests
    {
        private readonly ITestOutputHelper _out;

        public RotorInertiaTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        internal sealed class Rig
        {
            public WorldDocument World = null!;
            public WorldObject Motor = null!, Ball = null!;
            public WorldCircuit Circuit = null!;
            public AnalogSimulator Sim = null!;
            public WorldPhysics Physics = null!;
            public DcMotor Device = null!;
            public SceneJoint Shaft = null!;

            public void Step(double dt = 1e-3)
            {
                Sim.Step(dt);
                Physics.Advance(dt, Sim);
            }
        }

        /// <summary>A motor on a fixed block with a ball on its shaft, <paramref name="off"/> metres off the axis (up): fed from a battery or left open.</summary>
        private static Rig Build(string preset, string? battery, double ballMass, double ballDiameter, double off, Action<WorldObject>? with = null,
            Action<WorldDocument, WorldObject, Vec3>? around = null)
        {
            WorldDocument Make(Vec3? at, out WorldObject motor, out WorldObject? ball)
            {
                var w = new WorldDocument();
                var block = w.AddBody("box", 0.04, 0.04, 0.02, new WorldPose { Z = 0 }, "ÇELİK");
                block.IsStatic = true;
                motor = w.AddComponent(Lib, preset, new WorldPose { Z = 0.2 });
                with?.Invoke(motor);
                w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = block.Id });
                ball = null;
                if (at is { } p)
                {
                    ball = w.AddBody("sphere", ballDiameter, ballDiameter, ballDiameter, new WorldPose { X = p.X, Y = p.Y, Z = p.Z - ballDiameter / 2 + off }, "ÇELİK");
                    ball.MassKg = ballMass;
                    w.Joints.Add(new WorldJoint { Id = "J2", ObjectA = ball.Id, ObjectB = motor.Id, PortB = "shaft" });
                }

                if (battery != null)
                {
                    var bat = w.AddComponent(Lib, battery, new WorldPose { X = -0.3 });
                    w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 22);
                    w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 22);
                }

                return w;
            }

            // where the shaft is and which way it points: from a first build without the ball, which then sits clear of the motor
            var probe = Make(null, out var m0, out _);
            var probePhysics = WorldPhysics.Build(probe, new ApproximateGeometry(probe, Lib).GeometryOf, WorldCompiler.Compile(probe, Lib, c => 0.25));
            var tip = probePhysics.Scene.FindBody(m0.Id + ":shaft")!.Position;
            var along = probePhysics.PortJoint(m0.Id)!.WorldAxis;
            if ((tip - probePhysics.Scene.FindBody(m0.Id)!.Position).Dot(along) < 0) along = along * -1;
            tip = tip + along * (ballDiameter / 2 + 0.004);

            var rig = new Rig();
            rig.World = Make(tip, out rig.Motor, out var b);
            rig.Ball = b!;
            around?.Invoke(rig.World, b!, along);
            rig.Circuit = WorldCompiler.Compile(rig.World, Lib, c => 0.25);
            rig.Sim = new AnalogSimulator(rig.Circuit.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            rig.Sim.Initialize(InitialState.OperatingPoint);
            rig.Physics = WorldPhysics.Build(rig.World, new ApproximateGeometry(rig.World, Lib).GeometryOf, rig.Circuit);
            rig.Device = rig.Circuit.Compiled.DevicesOf(rig.Circuit.ComponentRef(rig.Motor.Id)).OfType<DcMotor>().First();
            rig.Shaft = rig.Physics.PortJoint(rig.Motor.Id)!;
            return rig;
        }

        /// <summary>[disli-verim] The same rig with the ball hanging off the axis, an arm for the motor to lift (<see cref="GearLossTests"/>).</summary>
        internal static Rig Hang(string preset, string? battery, double ballMass, double ballDiameter, double off, Action<WorldObject> with,
            Action<WorldDocument, WorldObject, Vec3>? around = null) => Build(preset, battery, ballMass, ballDiameter, off, with, around);

        /// <summary>What turns with the shaft, about its axis (kg·m²): the shaft's own body and the ball.</summary>
        private static double Carried(Rig rig)
        {
            var axis = rig.Shaft.WorldAxis;
            var on = rig.Physics.Scene.FindBody(rig.Motor.Id + ":shaft")!;
            double sum = 0;
            foreach (var body in new[] { on, rig.Physics.Scene.FindBody(rig.Ball.Id)! }.Distinct())
            {
                var d = body.Position - on.Position;
                var across = d - axis * d.Dot(axis);
                sum += axis.Dot(body.InverseInertiaWorld().Inverse() * axis) + body.Mass * across.Dot(across);
            }

            return sum;
        }

        /// <summary>
        /// The motor's circuit model alone, the load's inertia given to it as a number, from rest: its output speed (rad/s) after
        /// each millisecond. (The world's model is set at rest after its first millisecond: the two run a step apart.)
        /// </summary>
        private static double[] Judge(Rig like, double carried, int steps)
        {
            var circuit = WorldCompiler.Compile(like.World, Lib, c => 0.25);
            var sim = new AnalogSimulator(circuit.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var motor = circuit.Compiled.DevicesOf(circuit.ComponentRef(like.Motor.Id)).OfType<DcMotor>().First();
            motor.LoadInertia = carried / Math.Max(motor.GearEfficiency, 0.05);   // what it turns pulls on it through its gears
            motor.Shaft(-motor.AngularVelocity / motor.GearRatio, 0);
            motor.TakeFreeGain();
            var speeds = new double[steps];
            for (int i = 0; i < steps; i++)
            {
                sim.Step(1e-3);
                speeds[i] = motor.AngularVelocity / motor.GearRatio;
            }

            return speeds;
        }

        private void SpinsUpAsOneInertia(string preset, string battery, double ballMass, double ballDiameter, int steps, double bodiesStep = 1e-3)
        {
            var rig = Build(preset, battery, ballMass, ballDiameter, 0);
            rig.Physics.Step = bodiesStep;   // the circuit still runs a millisecond at a time: several of the bodies' steps in each
            double carried = Carried(rig), rotor = rig.Device.Inertia * rig.Device.GearRatio * rig.Device.GearRatio;
            var judge = Judge(rig, carried, steps);
            double worst = 0, most = 0;
            for (int i = 0; i < steps; i++)
            {
                rig.Step();
                most = Math.Max(most, Math.Abs(rig.Device.LoadTorque));
                if (i < 1) continue;
                worst = Math.Max(worst, Math.Abs(rig.Shaft.Speed - judge[i - 1]) / Math.Max(1e-9, Math.Abs(judge[steps - 1])));
                Assert.True(Math.Abs(rig.Device.AngularVelocity / rig.Device.GearRatio - rig.Shaft.Speed) <= 1e-6 * (1 + Math.Abs(rig.Shaft.Speed)),
                    $"the model's speed is the shaft's (step {i}: {rig.Device.AngularVelocity / rig.Device.GearRatio:G6} against {rig.Shaft.Speed:G6} rad/s)");
            }

            _out.WriteLine($"{preset}: rotor {rotor:E2} kg·m² at the shaft, carried {carried:E2} ({carried / rotor:F1}x); after {steps} ms {rig.Shaft.Speed:F2} rad/s, " +
                $"the model alone {judge[steps - 2]:F2}; furthest apart {100 * worst:F2} % of the end speed; most load {1000 * most:F3} mN·m");
            Assert.True(judge[steps - 1] > 10, "the judge turns");
            Assert.True(worst < 0.02, $"the shaft follows the one-inertia model within 2 % of the end speed ({100 * worst:F2} %)");
        }

        [Fact]
        public void DirectDriveMotorAndAHeavierLoadSpinUpAsOne() => SpinsUpAsOneInertia("motor-130", "bat-2aa", 0.025, 0.02, 400);

        [Fact]
        public void GearedMotorAndItsLoadSpinUpAsOne() => SpinsUpAsOneInertia("motor-tt", "bat-4aa", 0.05, 0.04, 400);

        /// <summary>The bodies stepped four times in each of the circuit's milliseconds (an analysis's finer step): the run still begins at rest.</summary>
        [Theory]
        [InlineData("motor-130", "bat-2aa", 0.025, 0.02)]
        [InlineData("motor-tt", "bat-4aa", 0.05, 0.04)]
        public void WithTheBodiesStepFinerThanTheCircuitsSliceTheRunStillBeginsAtRest(string preset, string battery, double ballMass, double ballDiameter) =>
            SpinsUpAsOneInertia(preset, battery, ballMass, ballDiameter, 400, 2.5e-4);

        [Fact]
        public void AShaftAlreadyTurningWhenTheRunBeginsKeepsItsSpeed()
        {
            // a flywheel on a geared motor's shaft turning at 20 rad/s as the run begins: the model starts there, not at rest
            var rig = Build("motor-tt", "bat-4aa", 0.3, 0.06, 0);
            var axis = rig.Shaft.WorldAxis;
            foreach (var body in new[] { rig.Shaft.ChildBody, rig.Physics.Scene.FindBody(rig.Ball.Id)! }) body.AngularVelocity = axis * 20;
            rig.Step();
            double first = rig.Shaft.Speed, model = rig.Device.AngularVelocity / rig.Device.GearRatio;
            for (int i = 0; i < 4; i++) rig.Step();
            _out.WriteLine($"begun at 20 rad/s: {first:F3} rad/s after the first millisecond (the model {model:F3}), {rig.Shaft.Speed:F3} after five");
            Assert.InRange(first, 19, 21);
            Assert.InRange(model, 19, 21);
        }

        [Fact]
        public void UnpoweredDirectDriveMotorOnlyBrakesWhatSwingsOnIt()
        {
            // 10 g, 8 mm off the axis: about eight rotors' worth of inertia, 0.8 mN·m of weight at the level
            var rig = Build("motor-130", null, 0.010, 0.012, 0.008);
            double carried = Carried(rig), rotor = rig.Device.Inertia, weight = 0.010 * 9.81 * 0.008;
            var ball = rig.Physics.Scene.FindBody(rig.Ball.Id)!;
            double Energy() => 0.5 * (carried + rotor) * rig.Shaft.Speed * rig.Shaft.Speed + 0.010 * 9.81 * ball.Position.Z;
            // the weight starts straight above the axis, where the brushes' friction holds it within 12° of the top: a push past that sets it falling
            rig.Shaft.ChildBody.AngularVelocity = rig.Shaft.WorldAxis * 10;
            ball.AngularVelocity = rig.Shaft.WorldAxis * 10;
            ball.Velocity = ball.AngularVelocity.Cross(ball.Position - rig.Shaft.WorldAnchor);
            double start = Energy() + 0.5 * carried * 10 * 10, top = start, most = 0, apart = 0;
            for (int i = 0; i < 3000; i++)
            {
                rig.Step();
                top = Math.Max(top, Energy());
                most = Math.Max(most, Math.Abs(rig.Device.LoadTorque));
                apart = Math.Max(apart, Math.Abs(rig.Device.AngularVelocity - rig.Shaft.Speed));
            }

            double low = 0.010 * 9.81 * 2 * 0.008;
            _out.WriteLine($"carried {carried:E2} kg·m² on a rotor of {rotor:E2}; energy {1e6 * start:F1} µJ at the start, most {1e6 * top:F1}, {1e6 * Energy():F1} after 3 s " +
                $"(the fall is {1e6 * low:F1} µJ); most load {1000 * most:F3} mN·m (weight {1000 * weight:F3}); model and shaft at most {apart:E2} rad/s apart; speed {rig.Shaft.Speed:F3} rad/s");
            Assert.True(top <= start + 0.02 * low, "nothing gives the swing energy");
            Assert.True(most < 3 * weight, $"the motor is loaded with the weight's order of torque, not its drive's most ({1000 * most:F3} mN·m)");
            Assert.True(apart < 0.05, $"the model's speed is the shaft's, but for what the solver's passes leave between them ({apart:E2} rad/s)");
            Assert.True(Energy() < start - 0.5 * low, "the motor's friction has taken most of the fall");
        }
    }
}
