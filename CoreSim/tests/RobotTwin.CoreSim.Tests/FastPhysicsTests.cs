using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [h13] The fast mode's physics and circuit: a PWM pin driven by its average gives a filter the same mean voltage with
    /// a ninth of the solver's steps, switched on while running; the world's fast solver keeps a pendulum's swing and a box's
    /// slide within a per cent of the accurate one's (a 1 ms substep did not: 25 mm of slide for 118).
    /// </summary>
    public class FastPhysicsTests
    {
        private readonly ITestOutputHelper _out;

        public FastPhysicsTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 976 Hz, 30 % PWM pin into 10 kΩ and 10 µF (τ 0.1 s), 1 s: the capacitor's voltage and the solver's steps.</summary>
        private static (double Volts, int Steps) Filter(bool average, double switchAt = double.NaN)
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), pin = c.Node("pin"), cap = c.Node("cap");
            c.Add(new VoltageSource("V", vcc, 0, new DcWaveform(5)));
            var p = c.Add(new DigitalPin("D5", pin, vcc, 0) { Mode = PinMode.OutputLow });
            c.Add(new Resistor("R", pin, cap, 10e3));
            c.Add(new Capacitor("C", cap, 0, 10e-6));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, AveragePwm = average });
            sim.Initialize();
            int steps = 0;
            sim.SubstepAccepted = _ => steps++;
            p.SetPwm(976.5625, 0.3, 0);
            for (int i = 0; i < 1000; i++)
            {
                if (!double.IsNaN(switchAt) && i == (int)Math.Round(switchAt * 1000)) sim.Options.AveragePwm = !sim.Options.AveragePwm;
                sim.Step(1e-3);
            }

            return (c.Devices.OfType<Capacitor>().Single().Voltage, steps);
        }

        [Fact]
        public void APwmPinDrivenByItsAverageGivesAFilterTheSameVoltage()
        {
            var edges = Filter(false);
            var mean = Filter(true);
            var switched = Filter(false, 0.5);
            _out.WriteLine($"edges: {edges.Volts:F4} V in {edges.Steps} steps; averaged: {mean.Volts:F4} V in {mean.Steps} steps; switched to averaged at 0.5 s: {switched.Volts:F4} V in {switched.Steps}");
            Assert.InRange(mean.Volts, 1.5 * 0.99, 1.5 * 1.01);   // 30 % of 5 V (the driver's 25 Ω against 10 kΩ: a quarter of a per cent)
            Assert.InRange(mean.Volts, edges.Volts - 0.02, edges.Volts + 0.02);   // the edges' ripple, 5 V·T/(4τ) ≈ 13 mV
            Assert.True(mean.Steps * 5 < edges.Steps, "no edges to stop at");
            Assert.InRange(switched.Volts, mean.Volts - 0.02, mean.Volts + 0.02);
        }

        /// <summary>A 20 cm pendulum swung 10° and a box sent down a 20° ramp at 0.3 m/s, 2 s, accurate and fast: within a per cent.</summary>
        [Fact]
        public void TheWorldsFastSolverKeepsAPendulumAndASlide()
        {
            (double Angle, double Slid) Run(bool fast)
            {
                var w = new WorldDocument();
                var post = w.AddBody("box", 0.02, 0.02, 0.4, new WorldPose { X = -0.5 }, "steel");
                post.IsStatic = true;
                var bob = w.AddBody("box", 0.02, 0.02, 0.2, new WorldPose { X = -0.5 + 0.2 * Math.Sin(10 * Math.PI / 180), Z = 0.4 - 0.1 * Math.Cos(10 * Math.PI / 180), Pitch = -10 }, "steel");
                w.Joints.Add(new WorldJoint { Id = "J", Kind = WorldJointKind.Hinge, ObjectA = bob.Id, ObjectB = post.Id, AnchorX = -0.5, AnchorZ = 0.4, AxisY = 1 });
                var ramp = w.AddBody("box", 1.0, 0.2, 0.02, new WorldPose { X = 0.5, Z = 0.3, Pitch = 20 }, "steel");
                ramp.IsStatic = true;
                var box = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.5 + 0.3 * Math.Cos(20 * Math.PI / 180), Z = 0.3 - 0.3 * Math.Sin(20 * Math.PI / 180) + 0.02129, Pitch = 20 }, "PLA");   // on the ramp: let fall on it, how it landed decided the rest
                var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.1, Shape = "box" }, null);
                p.Fast = fast;
                p.Scene.FindBody(box.Id)!.Velocity = new Vec3(0.3 * Math.Cos(20 * Math.PI / 180), 0, -0.3 * Math.Sin(20 * Math.PI / 180));
                var b0 = p.Scene.FindBody(box.Id)!.Position;
                for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
                var j = p.Scene.Joints.Single(x => x.Id == "J");
                return (j.Angle, (p.Scene.FindBody(box.Id)!.Position - b0).Length);
            }

            var acc = Run(false);
            var fast = Run(true);
            _out.WriteLine($"accurate: hinge {acc.Angle * 180 / Math.PI:F3}°, slid {acc.Slid * 1000:F2} mm; fast: {fast.Angle * 180 / Math.PI:F3}°, {fast.Slid * 1000:F2} mm");
            Assert.InRange(fast.Angle, acc.Angle - 0.01 * Math.Abs(10 * Math.PI / 180), acc.Angle + 0.01 * Math.Abs(10 * Math.PI / 180));
            Assert.InRange(fast.Slid, acc.Slid * 0.99 - 1e-4, acc.Slid * 1.01 + 1e-4);
        }
    }
}
