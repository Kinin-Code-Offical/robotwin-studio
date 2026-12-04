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
    /// 16 % over the 5 % damper here), the swing at resonance 14 % short; it is symplectic now. At twice the natural
    /// frequency the motor gave 47 % more than the damper took, the joints' own loss under the rotating load (YOL_HARITASI
    /// f-eklem-sonum): the shaft's anchor left the axis every substep and the soft joint gave under the rotor's own turning.
    /// The motor's work is the damper's to 1 % at every speed now (the 0.05 mJ a second left either way is the swing's own).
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
            ValidationRecord.Gather("mech.rotor-swing", ratio, 3, (A: amplitude, T: theory, M: motor, D: damper), r =>   // [d21-1b] ω/ωn 0.5, 1, 2
            {
                ValidationRecord.Cells("mech.rotor-swing", ValidationRecord.Nums("0.0000", "mm", " / ", r.Select(x => x.T * 1000).ToArray()),
                    ValidationRecord.Nums("0.0000", "mm", " / ", r.Select(x => x.A * 1000).ToArray()), ValidationRecord.Cell.Of("—"),
                    ValidationRecord.Nums("+0.00", "%", " / ", r.Select(x => (x.A / x.T - 1) * 100).ToArray()));
                ValidationRecord.Cells("mech.rotor-work", ValidationRecord.Cell.Of("1"), ValidationRecord.Nums("0.0000", "", " / ", r.Select(x => x.M / x.D).ToArray()),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            });
            Assert.InRange(amplitude / theory, 0.99, 1.01);
            Assert.InRange(frequency / (w / (2 * Math.PI)), 0.999, 1.001);
            Assert.InRange(motor / damper, 0.99, 1.01);
        }

        /// <summary>
        /// [f-eklem-sonum] A disc whose centre of mass is 1 mm off a frictionless hinge keeps its spin and its energy, as a real
        /// one does. The solver took the radial part of its speed back every substep (its anchor left the axis outward, the
        /// centre going straight where the arm turned on its arc) and let the joint give under its own turning: 18 % of its
        /// energy gone in a second at 500 rad/s, 81 % at 2000 (a 0.5 ms substep turns it 1 rad).
        /// </summary>
        [Theory]
        [InlineData(500.0)]
        [InlineData(2000.0)]
        public void AFreeUnbalancedRotorOnAFrictionlessHingeKeepsItsEnergy(double w0)
        {
            const double offset = 0.001;
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MaxSubstep = 5e-4 };
            var disc = s.AddBody(SceneBody.Cylinder("disc", 0.03, 0.004, 0.01, new Vec3(offset, 0, 1), "steel"));
            disc.DragArea = Vec3.Zero;
            s.AddJoint(JointKind.Hinge, disc, null, new Vec3(0, 0, 1), Vec3.UnitZ, "shaft");
            disc.AngularVelocity = new Vec3(0, 0, w0);
            disc.Velocity = new Vec3(0, w0 * offset, 0);
            double Energy()
            {
                var w = (disc.Orientation * disc.PrincipalAxes).InverseRotate(disc.AngularVelocity);
                return 0.5 * disc.Mass * disc.Velocity.LengthSquared + 0.5 * (disc.Inertia.X * w.X * w.X + disc.Inertia.Y * w.Y * w.Y + disc.Inertia.Z * w.Z * w.Z);
            }

            double e0 = Energy();
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            double e1 = Energy(), off = Math.Sqrt(Math.Pow(disc.Position.X, 2) + Math.Pow(disc.Position.Y, 2));
            _out.WriteLine($"{w0} rad/s: energy {e0:F5} -> {e1:F5} J ({(e1 / e0 - 1) * 100:F4} % in 1 s), spin {disc.AngularVelocity.Z:F3} rad/s, centre {off * 1000:F4} mm off the axis");
            ValidationRecord.Gather("mech.rotor-offset", w0, 2, (e1 / e0 - 1) * 100, r =>   // [d21-1b] 500, then 2000 rad/s
                ValidationRecord.Cells("mech.rotor-offset", ValidationRecord.Cell.Of("korunur", "conserved"), ValidationRecord.Nums("0.0000", "%", " / ", r),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—")));
            Assert.InRange(e1 / e0, 0.999, 1.001);
            Assert.InRange(disc.AngularVelocity.Z / w0, 0.9995, 1.0005);
            Assert.InRange(off, 0.99 * offset, 1.01 * offset);
        }

        /// <summary>
        /// [f-eklem-sonum] [rotor-girdap] A disc tilted 1° on its shaft (dynamically unbalanced: its principal axis off the
        /// hinge's) keeps its spin and its energy on a frictionless hinge, as a real one does, its bearing carrying the
        /// turning load. Its own gyroscopic step turned its spin off the shaft, and the hinge's rows took that back as a
        /// knock every substep: 1.4 % of its energy gone in a second at 500 rad/s, 3.5 % at 2000.
        /// </summary>
        [Theory]
        [InlineData(500.0)]
        [InlineData(2000.0)]
        public void ADiscTiltedOnItsShaftKeepsItsEnergy(double w0)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MaxSubstep = 5e-4 };
            var disc = s.AddBody(SceneBody.Cylinder("disc", 0.03, 0.004, 0.01, new Vec3(0, 0, 1), "steel"));
            disc.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 180);
            disc.DragArea = Vec3.Zero;
            s.AddJoint(JointKind.Hinge, disc, null, new Vec3(0, 0, 1), Vec3.UnitZ, "shaft");
            disc.AngularVelocity = new Vec3(0, 0, w0);
            double Energy()
            {
                var w = (disc.Orientation * disc.PrincipalAxes).InverseRotate(disc.AngularVelocity);
                return 0.5 * disc.Mass * disc.Velocity.LengthSquared + 0.5 * (disc.Inertia.X * w.X * w.X + disc.Inertia.Y * w.Y * w.Y + disc.Inertia.Z * w.Z * w.Z);
            }

            double e0 = Energy();
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            double e1 = Energy();
            _out.WriteLine($"{w0} rad/s, tilted 1°: energy {e0:F5} -> {e1:F5} J ({(e1 / e0 - 1) * 100:F4} % in 1 s), spin {disc.AngularVelocity.Z:F3} rad/s");
            ValidationRecord.Gather("mech.rotor-tilted", w0, 2, (E: (e1 / e0 - 1) * 100, W: disc.AngularVelocity.Z), r =>   // [d21-1b] 500, then 2000 rad/s
                ValidationRecord.Cells("mech.rotor-tilted", ValidationRecord.Cell.Of("korunur", "conserved"),
                    ValidationRecord.Text("{0} / {1} %; {2} / {3} rad/s", "{0} / {1} %; {2} / {3} rad/s", ValidationRecord.Num(r[0].E, "0.0000"), ValidationRecord.Num(r[1].E, "0.0000"),
                        ValidationRecord.Num(r[0].W, "0.000"), ValidationRecord.Num(r[1].W, "0.000")),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—")));
            Assert.InRange(e1 / e0, 0.9999, 1.0001);
            Assert.InRange(disc.AngularVelocity.Z / w0, 0.9999, 1.0001);
        }

        /// <summary>
        /// [f-eklem-sonum] A body turns by its spin × the time, however fast: the first-order quaternion step turned it
        /// 2·atan(ω·h/2), 0.93 rad where 1 rad was due at 2000 rad/s in a 0.5 ms substep, while its joints' arms, the rows'
        /// travel and the energy ledger took the whole turn.
        /// </summary>
        [Fact]
        public void AFastSpinTurnsABodyByItsSpinTimesTheTime()
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MaxSubstep = 5e-4 };
            var disc = s.AddBody(SceneBody.Cylinder("disc", 0.03, 0.004, 0.01, new Vec3(0, 0, 1), "steel"));
            disc.DragArea = Vec3.Zero;
            disc.AngularVelocity = new Vec3(0, 0, 2000);
            s.Step(1e-3);   // two substeps of 1 rad each
            var x = disc.Orientation.Rotate(Vec3.UnitX);
            double turned = Math.Atan2(x.Y, x.X);
            _out.WriteLine($"turned {turned:F6} rad in 1 ms at 2000 rad/s (2 rad due)");
            Assert.Equal(2.0, turned, 9);
        }
    }
}
