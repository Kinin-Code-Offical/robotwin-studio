using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [rotor-girdap] A fast rotor on a hinge and the frame it rides on are a gyrostat (Mechanics/PhysicsScene.Rotors.cs). In
    /// free space, with no air: a 1 kg frame tumbling with a 0.3 kg disc at 2000 rad/s nutates at h/√(I₁I₂) and keeps the
    /// size of its nutation, its energy and its angular momentum; a steady torque turns its axis at τ/h; a drone's roll
    /// survives its props turning; and a motor spinning a disc up turns the frame the other way, the energy what it did.
    /// </summary>
    public class GyrostatTests
    {
        private readonly ITestOutputHelper _out;

        public GyrostatTests(ITestOutputHelper output) => _out = output;

        private const double FrameMass = 1.0, DiscMass = 0.3, DiscRadius = 0.06, DiscThick = 0.01, Spin = 2000;
        private static readonly Vec3 FrameSize = new Vec3(0.2, 0.12, 0.04);

        private static (PhysicsScene S, RigidBody Frame, RigidBody Disc, SceneJoint Hinge) Pair(double substep, Vec3 tumble, double spin)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MaxSubstep = substep };
            var frame = s.AddBody(SceneBody.Box("frame", FrameSize, FrameMass, new Vec3(0, 0, 1), "aluminium"));
            var disc = s.AddBody(SceneBody.Cylinder("disc", DiscRadius, DiscThick, DiscMass, new Vec3(0, 0, 1.03), "steel"));
            frame.DragArea = Vec3.Zero;
            disc.DragArea = Vec3.Zero;
            var hinge = s.AddJoint(JointKind.Hinge, frame, disc, new Vec3(0, 0, 1.03), Vec3.UnitZ, "h");
            var com = (frame.Position * frame.Mass + disc.Position * disc.Mass) / (frame.Mass + disc.Mass);
            frame.AngularVelocity = tumble;
            disc.AngularVelocity = tumble + new Vec3(0, 0, spin);
            frame.Velocity = tumble.Cross(frame.Position - com);   // turning together about their centre of mass
            disc.Velocity = tumble.Cross(disc.Position - com);
            return (s, frame, disc, hinge);
        }

        private static Vec3 Momentum(params RigidBody[] bodies)
        {
            Vec3 c = Vec3.Zero;
            double m = 0;
            foreach (var b in bodies)
            {
                c += b.Position * b.Mass;
                m += b.Mass;
            }

            c /= m;
            var l = Vec3.Zero;
            foreach (var b in bodies)
            {
                var R = b.Orientation * b.PrincipalAxes;
                var wl = R.InverseRotate(b.AngularVelocity);
                l += R.Rotate(new Vec3(b.Inertia.X * wl.X, b.Inertia.Y * wl.Y, b.Inertia.Z * wl.Z)) + (b.Position - c).Cross(b.Velocity * b.Mass);
            }

            return l;
        }

        private static double Energy(params RigidBody[] bodies)
        {
            double e = 0;
            foreach (var b in bodies)
            {
                var wl = (b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity);
                e += 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * (b.Inertia.X * wl.X * wl.X + b.Inertia.Y * wl.Y * wl.Y + b.Inertia.Z * wl.Z * wl.Z);
            }

            return e;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<double, (double F, double Nu, double Least, double Most, double Lo, double Hi, double Moved, double DE, double Spin)> Runs = new();

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<double, (double Roll, double DE)> Drones = new();

        /// <summary>[d21-1b] A relative change as the Turkish page writes it, "−%0,4", and the English "−0.4" (its " %" in the template).</summary>
        private static (string Tr, string En) PctTr(double ratio, string format)
        {
            var (tr, en) = ValidationRecord.Num(ratio * 100, format);
            string sign = tr.StartsWith("−") || tr.StartsWith("+") ? tr.Substring(0, 1) : "";
            return (sign + "%" + tr.Substring(sign.Length), en);
        }

        [Theory]
        [InlineData(5e-4)]
        [InlineData(1e-4)]
        public void TumblingGyrostatNutatesAtItsFrequencyAndKeepsItsSize(double substep)
        {
            var tumble = new Vec3(3, 1, 0.5);
            var (s, frame, disc, _) = Pair(substep, tumble, Spin);
            // across the disc's axis: the frame's own inertia, the disc's across its axis, both about their centre of mass
            double dz = 0.03 * DiscMass / (FrameMass + DiscMass);
            double carried = FrameMass * dz * dz + DiscMass * (0.03 - dz) * (0.03 - dz);
            double discAcross = DiscMass * (3 * DiscRadius * DiscRadius + DiscThick * DiscThick) / 12;
            double i1 = FrameMass * (FrameSize.Y * FrameSize.Y + FrameSize.Z * FrameSize.Z) / 12 + discAcross + carried;
            double i2 = FrameMass * (FrameSize.X * FrameSize.X + FrameSize.Z * FrameSize.Z) / 12 + discAcross + carried;
            double h = 0.5 * DiscMass * DiscRadius * DiscRadius * (Spin + tumble.Z);
            double nu = h / Math.Sqrt(i1 * i2) / (2 * Math.PI);
            // I₁ω₁² + I₂ω₂² is kept: the frame's turning across the axis stays between √(c/I₂) and √(c/I₁)
            double c = i1 * tumble.X * tumble.X + i2 * tumble.Y * tumble.Y;
            double lo = Math.Sqrt(c / i2), hi = Math.Sqrt(c / i1);

            var l0 = Momentum(frame, disc);
            double e0 = Energy(frame, disc);
            double least = double.MaxValue, most = 0, tilt = 0, last = 0;
            int crossings = 0;
            for (int i = 0; i < 1000; i++)
            {
                s.Step(1e-3);
                var w = frame.Orientation.InverseRotate(frame.AngularVelocity);
                double across = Math.Sqrt(w.X * w.X + w.Y * w.Y);
                least = Math.Min(least, across);
                most = Math.Max(most, across);
                if (i > 0 && Math.Sign(w.X) != Math.Sign(last)) crossings++;
                last = w.X;
                var fz = frame.Orientation.Rotate(Vec3.UnitZ);
                tilt = Math.Max(tilt, Math.Acos(Math.Min(1, fz.Dot(disc.Orientation.Rotate(Vec3.UnitZ)))));
            }

            var l1 = Momentum(frame, disc);
            double e1 = Energy(frame, disc);
            double spin = disc.AngularVelocity.Dot(disc.Orientation.Rotate(Vec3.UnitZ));   // its own, which nothing turns
            double moved = (l1 - l0).Length / l0.Length;
            _out.WriteLine($"substep {substep * 1e3} ms: nutation {crossings / 2.0:F1} Hz (h/√(I₁I₂) {nu:F2} Hz); across {least:F3}–{most:F3} rad/s (theory {lo:F3}–{hi:F3})");
            _out.WriteLine($"angular momentum moved {moved * 100:F3} %, energy {(e1 / e0 - 1) * 100:F5} %, spin {spin:F4} rad/s, shaft off its hinge {tilt * 1e3:F4} mrad");
            // [d21-1b] the rows take both substeps: each run leaves its numbers, the second writes the rows
            Runs[substep] = (crossings / 2.0, nu, least, most, lo, hi, moved, e1 / e0 - 1, spin);
            if (Runs.Count == 2)
            {
                var r = Runs.OrderByDescending(x => x.Key).Select(x => x.Value).ToArray();
                ValidationRecord.Cells("mech.gyro-nutation", new ValidationRecord.Cell(nu, "0.00", "Hz"), ValidationRecord.Nums("0.0", "Hz", " / ", r[0].F, r[1].F),
                    ValidationRecord.Nums("+0.00", "Hz", " / ", r[0].F - nu, r[1].F - nu),
                    ValidationRecord.Text("{0} / {1}", "{0} % / {1} %", PctTr(r[0].F / nu - 1, "+0.0"), PctTr(r[1].F / nu - 1, "+0.0")));
                double worst = r.Max(x => Math.Max(x.Most / x.Hi - 1, x.Lo / x.Least - 1)) * 100;
                ValidationRecord.Cells("mech.gyro-across", ValidationRecord.Text("{0} … {1} rad/s", "{0} … {1} rad/s", ValidationRecord.Num(lo, "0.000"), ValidationRecord.Num(hi, "0.000")),
                    ValidationRecord.Text("{0} … {1} / {2} … {3} rad/s", "{0} … {1} / {2} … {3} rad/s", ValidationRecord.Num(r[0].Least, "0.000"), ValidationRecord.Num(r[0].Most, "0.000"),
                        ValidationRecord.Num(r[1].Least, "0.000"), ValidationRecord.Num(r[1].Most, "0.000")),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Text("en çok {0}", "at most {0} %", PctTr(worst / 100, "+0.0")));
                ValidationRecord.Cells("mech.gyro-kept", ValidationRecord.Cell.Of("korunur", "conserved"),
                    ValidationRecord.Text("%{0} / %{1} kaydı; {2} / {3}; {4} rad/s", "moved {0} / {1} %; {2} / {3} %; {4} rad/s",
                        ValidationRecord.Num(r[0].Moved * 100, "0.00"), ValidationRecord.Num(r[1].Moved * 100, "0.00"),
                        PctTr(r[0].DE, "+0.00000"), PctTr(r[1].DE, "+0.00000"), ValidationRecord.Num(r[1].Spin, "0.0000")),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            }

            Assert.InRange(crossings / 2.0, nu * 0.98, nu * 1.02);
            Assert.InRange(least, lo * 0.97, lo * 1.05);   // neither dying away (it did, to 0.06 rad/s) ...
            Assert.InRange(most, hi * 0.95, hi * 1.01);   // ... nor growing (past 150 rad/s)
            Assert.True(moved < 0.005, $"angular momentum moved {moved * 100:F3} %");
            Assert.True(Math.Abs(e1 / e0 - 1) < 1e-5, $"energy {(e1 / e0 - 1) * 100:F5} %");
            Assert.InRange(spin, Spin + tumble.Z - 0.01, Spin + tumble.Z + 0.01);
            Assert.True(tilt < 1e-5, $"the shaft {tilt * 1e3:F4} mrad off its hinge");
        }

        [Fact]
        public void SteadyTorqueTurnsTheAxisAtTorqueOverMomentum()
        {
            const double Torque = 0.05, T = 1;
            var (s, frame, disc, _) = Pair(5e-4, Vec3.Zero, Spin);
            double h = 0.5 * DiscMass * DiscRadius * DiscRadius * Spin;
            for (int i = 0; i < 1000 * T; i++)
            {
                frame.AddTorque(new Vec3(Torque, 0, 0));
                s.Step(1e-3);
            }

            var axis = disc.Orientation.Rotate(Vec3.UnitZ);
            double turned = Math.Atan2(axis.X, axis.Z), theory = Math.Atan(Torque * T / h);
            _out.WriteLine($"axis turned {turned * 1e3:F3} mrad toward the torque's turn (τT/h: {theory * 1e3:F3} mrad), {axis.Y * 1e3:F4} mrad aside");
            ValidationRecord.Cells("mech.gyro-precession", new ValidationRecord.Cell(theory * 1e3, "0.000", "mrad"),   // [d21-1b]
                ValidationRecord.Text("{0} mrad ({1} mrad yana)", "{0} mrad ({1} mrad aside)", ValidationRecord.Num(turned * 1e3, "0.000"), ValidationRecord.Num(Math.Abs(axis.Y) * 1e3, "0.000")),
                new ValidationRecord.Cell((turned - theory) * 1e3, "+0.000", "mrad"), new ValidationRecord.Cell((turned / theory - 1) * 100, "+0.00", "", percentFirst: true));
            Assert.InRange(turned, theory * 0.99, theory * 1.01);
            Assert.True(Math.Abs(axis.Y) < 1e-3, "it precesses, not tips over the torque's axis");
        }

        [Theory]
        [InlineData(5e-4)]
        [InlineData(1e-4)]
        public void DroneKeepsItsRollWithItsPropsTurning(double substep)
        {
            const double PropSpin = 2500, Roll = 5;
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MaxSubstep = substep };
            var at = new Vec3(0, 0, 1);
            var frame = s.AddBody(SceneBody.Box("frame", new Vec3(0.1, 0.1, 0.02), 0.03, at));
            frame.DragArea = Vec3.Zero;
            var props = new RigidBody[4];
            int k = 0;
            foreach (var (x, y) in new[] { (0.04, 0.04), (-0.04, -0.04), (0.04, -0.04), (-0.04, 0.04) })
            {
                var c = at + new Vec3(x, y, 0.015);
                var p = s.AddBody(SceneBody.Box("prop" + k, new Vec3(0.055, 0.006, 0.001), 0.001, c));
                p.DragArea = Vec3.Zero;
                s.AddJoint(JointKind.Hinge, frame, p, c, Vec3.UnitZ, "h" + k);
                props[k++] = p;
            }

            var w0 = new Vec3(Roll, 0, 0);
            var com = frame.Position * frame.Mass;
            double m = frame.Mass;
            foreach (var p in props)
            {
                com += p.Position * p.Mass;
                m += p.Mass;
            }

            com /= m;
            frame.AngularVelocity = w0;
            frame.Velocity = w0.Cross(frame.Position - com);
            for (int i = 0; i < 4; i++)
            {
                props[i].AngularVelocity = w0 + new Vec3(0, 0, i < 2 ? PropSpin : -PropSpin);   // two each way
                props[i].Velocity = w0.Cross(props[i].Position - com);
            }

            var all = new[] { frame, props[0], props[1], props[2], props[3] };
            double e0 = Energy(all);
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            var fz = frame.Orientation.Rotate(Vec3.UnitZ);
            double roll = (frame.AngularVelocity - fz * frame.AngularVelocity.Dot(fz)).Length;
            double spin = (props[0].AngularVelocity - frame.AngularVelocity).Dot(props[0].Orientation.Rotate(Vec3.UnitZ));
            double e1 = Energy(all);
            _out.WriteLine($"substep {substep * 1e3} ms: roll {roll:F4} rad/s after 1 s, prop {spin:F3} rad/s, energy {(e1 / e0 - 1) * 100:F5} %");
            Drones[substep] = (roll, e1 / e0 - 1);   // [d21-1b] the row takes the worse of both substeps
            if (Drones.Count == 2)
            {
                double r = Drones.Values.OrderByDescending(x => Math.Abs(x.Roll - Roll)).First().Roll, de = Drones.Values.OrderByDescending(x => Math.Abs(x.DE)).First().DE;
                ValidationRecord.Cells("mech.gyro-drone", ValidationRecord.Cell.Of("5 rad/s; korunur", "5 rad/s; conserved"),
                    ValidationRecord.Text("{0} rad/s; {1}", "{0} rad/s; {1} %", ValidationRecord.Num(r, "0.0000"), PctTr(de, "+0.00000")),
                    new ValidationRecord.Cell(r - Roll, "+0.0000"), new ValidationRecord.Cell((r / Roll - 1) * 100, "+0", "", percentFirst: true));
            }

            Assert.InRange(roll, Roll * 0.998, Roll * 1.002);   // it was 0.06 rad/s
            Assert.InRange(spin, PropSpin - 0.01, PropSpin + 0.01);
            Assert.True(Math.Abs(e1 / e0 - 1) < 1e-5, $"energy {(e1 / e0 - 1) * 100:F5} %");
        }

        [Fact]
        public void MotorSpinningADiscUpTurnsTheFrameTheOtherWay()
        {
            const double Torque = 0.1, T = 0.5;
            var (s, frame, disc, hinge) = Pair(5e-4, Vec3.Zero, 0);
            hinge.MotorTorque = Torque;
            double work = 0, rel0 = 0;
            for (int i = 0; i < 1000 * T; i++)
            {
                s.Step(1e-3);
                double rel = (disc.AngularVelocity - frame.AngularVelocity).Dot(disc.Orientation.Rotate(Vec3.UnitZ));
                work += Torque * 0.5 * (rel + rel0) * 1e-3;   // τ·Δθ: the relative speed climbs evenly
                rel0 = rel;
            }

            var l = Momentum(frame, disc);
            double e = Energy(frame, disc), discL = 0.5 * DiscMass * DiscRadius * DiscRadius * disc.AngularVelocity.Z;
            _out.WriteLine($"disc {disc.AngularVelocity.Z:F2} rad/s, frame {frame.AngularVelocity.Z:F3} rad/s the other way; angular momentum {l.Length:E2} (the disc's {discL:F4}); energy {e:F4} J for {work:F4} J of work");
            Assert.True(rel0 > 2 * PhysicsScene.FastRotorAngle / 5e-4, "spun past where it is stepped as a gyrostat");
            ValidationRecord.Cells("mech.gyro-motor", ValidationRecord.Cell.Of("0; eşit", "0; equal"),   // [d21-1b]
                ValidationRecord.Text("{0} N·m·s (diskinki {1}); {2} / {3} J", "{0} N·m·s (the disc's {1}); {2} / {3} J", ValidationRecord.Sci(l.Length),
                    ValidationRecord.Num(discL, "0.000"), ValidationRecord.Num(e, "0.0000"), ValidationRecord.Num(work, "0.0000")),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell((e / work - 1) * 100, "+0", "", percentFirst: true));
            Assert.True(frame.AngularVelocity.Z < 0, "the frame turns the other way");
            Assert.True(l.Length < 1e-3 * discL, "the pair's angular momentum stays nothing");
            Assert.InRange(e, work * 0.995, work * 1.005);
        }
    }
}
