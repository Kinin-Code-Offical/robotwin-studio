using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [rezonans-uyari] A mechanism's natural frequencies (Mechanics/NaturalModes.cs) against closed forms: a mass on a
    /// spring, √(k/m)/2π; a double pendulum of two equal point masses on equal rods, ω² = (g/l)(2 ∓ √2); and the same
    /// pendulum stepped by the solver swings at the frequency it gives.
    /// </summary>
    public class NaturalModeTests
    {
        private readonly ITestOutputHelper _out;

        public NaturalModeTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void AMassOnASpringRingsAtRootKOverM()
        {
            var s = new PhysicsScene { GroundEnabled = false, Gravity = Vec3.Zero };
            var wall = s.AddBody(SceneBody.Box("wall", new Vec3(0.02, 0.1, 0.1), 1, new Vec3(0, 0, 0.5)));
            wall.IsStatic = true;
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.04, 0.04, 0.04), 0.5, new Vec3(0.1, 0, 0.5)));
            var j = s.AddJoint(JointKind.Slider, wall, block, new Vec3(0.1, 0, 0.5), Vec3.UnitX, "spring");
            j.SpringStiffness = 200;
            var modes = NaturalModes.Of(s);
            double f = Math.Sqrt(200 / 0.5) / (2 * Math.PI);
            _out.WriteLine($"{modes.Count} mode: {modes[0].Frequency:F4} Hz (√(k/m)/2π {f:F4} Hz)");
            ValidationRecord.Row("mech.mode-spring", f, modes[0].Frequency, "Hz", 4, 3);
            Assert.Single(modes);
            Assert.InRange(modes[0].Frequency, f * 0.9999, f * 1.0001);
        }

        private static (PhysicsScene Scene, SceneJoint Upper, SceneBody Lower) DoublePendulum(double angle = 0)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            var top = s.AddBody(SceneBody.Box("top", new Vec3(0.02, 0.02, 0.02), 1, new Vec3(0, 0, 2.01)));
            top.IsStatic = true;
            var a = s.AddBody(SceneBody.Sphere("a", 0.001, 1, new Vec3(Math.Sin(angle), 0, 2 - Math.Cos(angle))));
            var b = s.AddBody(SceneBody.Sphere("b", 0.001, 1, new Vec3(Math.Sin(angle) + Math.Sin(angle), 0, 2 - 2 * Math.Cos(angle))));
            a.AngularDrag = b.AngularDrag = 0;
            var upper = s.AddJoint(JointKind.Hinge, top, a, new Vec3(0, 0, 2), Vec3.UnitY, "upper");
            s.AddJoint(JointKind.Hinge, a, b, a.Position, Vec3.UnitY, "lower");
            return (s, upper, b);
        }

        [Fact]
        public void ADoublePendulumsTwoModesAreTheClosedForms()
        {
            var (s, _, _) = DoublePendulum();
            var modes = NaturalModes.Of(s);
            double g = 9.81, w1 = Math.Sqrt(g * (2 - Math.Sqrt(2))), w2 = Math.Sqrt(g * (2 + Math.Sqrt(2)));
            double f1 = w1 / (2 * Math.PI), f2 = w2 / (2 * Math.PI);
            _out.WriteLine($"modes {string.Join(", ", modes.Select(m => $"{m.Frequency:F4} Hz [{string.Join(" ", m.Shape.Select(x => x.ToString("F3")))}]"))}; closed form {f1:F4} and {f2:F4} Hz");
            ValidationRecord.Row("mech.mode-pendulum2", f2, modes[1].Frequency, "Hz", 4, 3);
            Assert.Equal(2, modes.Count);
            Assert.InRange(modes[0].Frequency, f1 * 0.999, f1 * 1.001);
            Assert.InRange(modes[1].Frequency, f2 * 0.999, f2 * 1.001);
            // the slow mode swings both rods the same way (the lower 1/(√2 − 1)… as far), the fast one against each other
            Assert.True(modes[0].Shape[0] * modes[0].Shape[1] > 0);
            Assert.True(modes[1].Shape[0] * modes[1].Shape[1] < 0);
        }

        [Fact]
        public void TheSolverSwingsAtTheModesFrequency()
        {
            // started in the slow mode's shape (the lower rod at √2 times the upper's angle), small: the solver swings
            // it at that mode's frequency
            var (s, _, _) = DoublePendulum();
            double f1 = NaturalModes.Of(s)[0].Frequency;
            double e = 0.02, e2 = e * Math.Sqrt(2);
            var run2 = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            var top = run2.AddBody(SceneBody.Box("top", new Vec3(0.02, 0.02, 0.02), 1, new Vec3(0, 0, 2.01)));
            top.IsStatic = true;
            var at = new Vec3(Math.Sin(e), 0, 2 - Math.Cos(e));
            var pa = run2.AddBody(SceneBody.Sphere("a", 0.001, 1, at));
            var pb = run2.AddBody(SceneBody.Sphere("b", 0.001, 1, at + new Vec3(Math.Sin(e2), 0, -Math.Cos(e2))));
            pa.AngularDrag = pb.AngularDrag = 0;
            run2.AddJoint(JointKind.Hinge, top, pa, new Vec3(0, 0, 2), Vec3.UnitY, "upper");
            run2.AddJoint(JointKind.Hinge, pa, pb, pa.Position, Vec3.UnitY, "lower");
            double last = pa.Position.X, firstCross = double.NaN, lastCross = double.NaN;
            int crossings = 0;
            for (int i = 0; i < 20000; i++)
            {
                run2.Step(1e-3);
                double x = pa.Position.X;
                if (last > 0 && x <= 0)
                {
                    double t = run2.Time - 1e-3 * x / (x - last);
                    if (crossings == 0) firstCross = t;
                    lastCross = t;
                    crossings++;
                }

                last = x;
            }

            double measured = (crossings - 1) / (lastCross - firstCross);
            _out.WriteLine($"stepped: {crossings} swings, {measured:F4} Hz; the mode {f1:F4} Hz");
            Assert.InRange(measured, f1 * 0.99, f1 * 1.01);
        }

        /// <summary>
        /// A motor screwed to a carrier on a spring, switched on: as it spins up its shaft passes the carrier's natural
        /// frequency, √(k/m) over the carrier, the motor and its rotor, and the run reports it (resonance_near) right then.
        /// </summary>
        [Fact]
        public void AMotorSpinningUpThroughItsCarriersFrequencyIsReported()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var post = w.AddBody("box", 0.02, 0.02, 0.4, new WorldPose { X = -0.1 }, "AHŞAP");
            post.IsStatic = true;
            var carrier = w.AddBody("box", 0.06, 0.06, 0.01, new WorldPose { X = -0.03, Y = -0.03, Z = 0.3 }, "AHŞAP");
            carrier.MassKg = 0.2;
            w.Joints.Add(new WorldJoint { Id = "yay", Kind = WorldJointKind.Slider, ObjectA = post.Id, ObjectB = carrier.Id, AnchorZ = 0.305, AxisX = 1, AxisZ = 0, SpringStiffness = 2000 });
            var motor = w.AddComponent(lib, "motor-8520", new WorldPose { X = -0.01, Y = -0.005, Z = 0.31 });
            w.Joints.Add(new WorldJoint { Id = "vida", Kind = WorldJointKind.Fixed, ObjectA = carrier.Id, ObjectB = motor.Id });
            var bat = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { X = 0.3 });
            bat.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 24);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 24);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var p = r.Physics!;
            double moving = p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass);   // the carrier, the motor and its rotor
            var modes = p.NaturalFrequencies;
            double f = Math.Sqrt(2000 / moving) / (2 * Math.PI);
            _out.WriteLine($"carrier, motor and rotor {moving * 1000:F1} g on 2000 N/m: √(k/m)/2π {f:F3} Hz; modes {string.Join(", ", modes.Select(m => $"{m.Frequency:F3} Hz ({m.Joint.Id})"))}");
            Assert.Contains(modes, m => Math.Abs(m.Frequency / f - 1) < 1e-3);
            RunnerEvent? near = null;
            double at = 0;
            for (int i = 0; i < 1000 && near == null; i++)
            {
                r.Step(1e-3);
                near = r.DrainEvents().FirstOrDefault(e => e.Code == EventCodes.ResonanceNear);
                at = r.Time;
            }

            _out.WriteLine(near == null ? "no warning" : $"at {at * 1000:F0} ms: {near.Message} / {near.English}");
            Assert.NotNull(near);
            Assert.Contains(f.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " Hz", near!.English);
        }
    }
}
