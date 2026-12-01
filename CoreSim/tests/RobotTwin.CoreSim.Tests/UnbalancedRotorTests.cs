using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [phys] An unbalanced rotor shakes the frame it turns in (YOL_HARITASI d20-4): a 0.5 kg disc with 10 g stuck 50 mm off
    /// its axis turns at a fixed speed in a 2 kg frame that slides on a spring and a damper (10 Hz, 5 % of critical).
    /// The frame moves as a forced oscillator does, X = m·e·ω² / √((k − M·ω²)² + (c·ω)²), at the rotor's speed; at
    /// resonance the damper alone holds it, far above it the frame swings so that the whole stays put (m·e/M). The motor's
    /// work goes into the damper: what it gives over a second of the steady swing is what the damper turns to heat, at and
    /// below resonance to 0.05 % and 6 %. The test found the slider's spring damping by itself (fully implicit: ω·h/2 more,
    /// 16 % over the 5 % damper here), the swing at resonance 14 % short; it is symplectic now. What the motor gives beyond
    /// the damper at twice the natural frequency (47 %, a few milliwatts, growing as ω⁶) is the soft joints' own damping
    /// under the rotating load (YOL_HARITASI f-eklem-sonum).
    /// </summary>
    public class UnbalancedRotorTests
    {
        private readonly ITestOutputHelper _out;

        public UnbalancedRotorTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(2.0)]
        public void AnUnbalancedRotorShakesItsFrameAsAForcedOscillatorAndItsMotorFeedsTheDamper(double ratio)
        {
            const double frameMass = 2, discMass = 0.5, m = 0.01, e = 0.05, fn = 10, zeta = 0.05;
            double total = frameMass + discMass + m, wn = 2 * Math.PI * fn;
            double k = total * wn * wn, c = 2 * zeta * total * wn, w = ratio * wn;

            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            var at = new Vec3(0, 0, 1);
            var frame = s.AddBody(SceneBody.Box("frame", new Vec3(0.2, 0.2, 0.02), frameMass, at));
            var disc = s.AddBody(SceneBody.Cylinder("disc", 0.08, 0.01, discMass, at + new Vec3(0, 0, 0.03), "steel"));
            var lump = s.AddBody(SceneBody.Sphere("lump", 0.006, m, at + new Vec3(e, 0, 0.03), "steel"));
            var slide = s.AddJoint(JointKind.Slider, frame, null, at, Vec3.UnitX, "slide");
            slide.SpringStiffness = k;
            slide.SpringDamping = c;
            var shaft = s.AddJoint(JointKind.Hinge, disc, frame, at + new Vec3(0, 0, 0.03), Vec3.UnitZ, "shaft");
            s.AddJoint(JointKind.Fixed, disc, lump, at + new Vec3(e, 0, 0.03), Vec3.UnitZ, "glue").Weld = true;
            shaft.Drive = JointDrive.Velocity;
            shaft.TargetSpeed = w;
            shaft.MaxTorque = 100;

            const double dt = 2.5e-4;
            double settle = 3.5, window = 1.0;   // the swing settles in 1/(ζ·ωn) = 0.32 s spans: 3.5 s is eleven of them
            double lo = double.MaxValue, hi = double.MinValue, motor = 0, damper = 0;
            double lastUp = double.NaN, firstUp = double.NaN, prevX = 0;
            int ups = 0;
            int n = (int)Math.Round((settle + window) / dt);
            for (int i = 1; i <= n; i++)
            {
                s.Step(dt);
                if (i * dt <= settle) continue;
                double x = frame.Position.X, v = frame.Velocity.X;
                lo = Math.Min(lo, x);
                hi = Math.Max(hi, x);
                motor += shaft.DriveTorque * shaft.Speed * dt;
                damper += c * v * v * dt;
                if (prevX < 0 && x >= 0)
                {
                    if (ups == 0) firstUp = i * dt;
                    lastUp = i * dt;
                    ups++;
                }

                prevX = x;
            }

            double amplitude = (hi - lo) / 2;
            double theory = m * e * w * w / Math.Sqrt(Math.Pow(k - total * w * w, 2) + Math.Pow(c * w, 2));
            double frequency = (ups - 1) / (lastUp - firstUp);
            _out.WriteLine($"ω/ωn {ratio}: swing ±{amplitude * 1000:F4} mm (theory {theory * 1000:F4}, {(amplitude / theory - 1) * 100:+0.00;-0.00} %), at {frequency:F3} Hz (the rotor {w / (2 * Math.PI):F3}); "
                + $"in the last second the motor gave {motor * 1000:F3} mJ, the damper took {damper * 1000:F3} mJ ({(motor / damper - 1) * 100:+0.00;-0.00} %); the rotor at {shaft.Speed:F3} rad/s");
            Assert.InRange(amplitude / theory, 0.99, 1.01);
            Assert.InRange(frequency / (w / (2 * Math.PI)), 0.999, 1.001);
            Assert.InRange(motor / damper, 0.999, ratio <= 1 ? 1.1 : 1.6);   // never more out than in; the soft joints' share above
        }
    }
}
