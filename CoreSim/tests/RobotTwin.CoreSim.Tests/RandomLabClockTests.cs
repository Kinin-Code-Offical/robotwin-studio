using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lab-mekanizma] [lab-saat] Pendulum clocks of random sizes: a weight's steady torque on an escape wheel of pins, an anchor with two
    /// pallets on the pendulum, and nothing between them but their contacts. Judged by what a clock is: the wheel goes on by
    /// half a pitch at every swing, never more nor less; the swings take the pendulum's own period; it goes on as long as the
    /// torque does; and the torque's work is the pendulum's damping and the heat of the pallets.
    /// </summary>
    public class RandomLabClockTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabClockTests(ITestOutputHelper output) => _out = output;

        internal sealed record Clock(PhysicsScene Scene, SceneBody Wheel, SceneBody Anchor, SceneJoint Axle, SceneJoint Pivot, Vec3 At, double Radius, double Pitch, double Torque, double Period, double Amplitude);

        internal static Clock Build(int seed)
        {
            var rng = new Random(seed * 7919 + 17);
            double In(double a, double b) => a + (b - a) * rng.NextDouble();
            // the wheel: n pins of radius rho on a circle of radius wheel; the pallets: w wide, so that a pin leaves one as another has
            // the drop left to the other
            int n = rng.Next(12, 31);
            double wheel = In(0.02, 0.06), pitch = 2 * Math.PI / n, rho = In(0.0004, 0.0008), drop = In(0.06, 0.12) * pitch / 2;
            double w = wheel * (pitch / 2 - drop) - 2 * rho;
            if (w < 0.0012)
            {
                n = 12;
                pitch = 2 * Math.PI / n;
                drop = 0.08 * pitch / 2;
                w = wheel * (pitch / 2 - drop) - 2 * rho;
            }

            // the pallets stand (m + ½) pitches apart, where the lines from the pivot touch the wheel
            int m = (int)Math.Round(2 * In(0.6, 0.9) / pitch - 0.5);
            double beta = (m + 0.5) * pitch / 2, r = wheel * Math.Tan(beta);
            var pivotAt = new Vec3(0, 0, wheel / Math.Cos(beta));
            // each pallet locks on an arc round the pivot and is lifted by lift over its slanted face; a pin drops on the other's arc
            // half a degree or more past its corner
            double lift = In(2, 4) * Math.PI / 180, lockBy = In(0.5, 1) * Math.PI / 180;
            double slope = Math.Atan(lift * r / w), corner = (lift - lockBy) / 2 + rho / Math.Cos(slope) / r;
            double amplitude = (lift + lockBy) / 2 * In(1.6, 2.4), length = In(0.08, 0.5), mass = In(0.1, 1.5), quality = In(15, 60);

            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = new Vec3(0, 0, -9.80665), MultiRate = true, ContactHeatShare = (_, _) => 0.5 };
            var pins = new List<CollisionShape>();
            for (int k = 0; k < n; k++)
            {
                var at = new Vec3(wheel * Math.Sin(k * pitch), 0, wheel * Math.Cos(k * pitch));
                pins.Add(CollisionShape.ConvexHull(Enumerable.Range(0, 16).SelectMany(j => new[] { -0.003, 0.003 }.Select(y => at + new Vec3(rho * Math.Cos(j * Math.PI / 8), y, rho * Math.Sin(j * Math.PI / 8)))).ToList(), 64));
            }

            double wheelMass = In(0.005, 0.05);
            var escape = SceneBody.Cylinder("wheel", wheel, 0.002, wheelMass, Vec3.Zero, "steel");
            escape.Orientation = escape.PrincipalAxes = Quat.Identity;
            escape.Inertia = new Vec3(0.25, 0.5, 0.25) * (wheelMass * wheel * wheel);
            escape.Shape = CollisionShape.ConvexHull(pins.SelectMany(p => p.Vertices).ToList(), 128);
            escape.Pieces = pins.ToArray();
            escape.LinearDrag = escape.AngularDrag = 0;
            s.AddBody(escape);

            var com = new Vec3(0, 0, -length);
            var pallets = new List<CollisionShape>();
            double inner = r - w / 2, outer = r + w / 2;
            int slices = (int)Math.Ceiling((amplitude * 1.6 + 0.03) / 0.03);
            foreach (int side in new[] { 1, -1 })
            {
                var towards = new Vec3(-side * Math.Cos(beta), 0, -Math.Sin(beta));
                double faceIn = side > 0 ? corner - lift : corner, faceOut = side > 0 ? corner : corner - lift;
                for (int k = 0; k < slices; k++)
                {
                    double from = corner + (k - 0.5) * 0.03, to = corner + (k + 0.5) * 0.03;
                    var points = new List<Vec3>();
                    foreach (double y in new[] { -0.002, 0.002 })
                        foreach (var (radius, psi) in new[] { (inner, k == 0 ? faceIn : from), (outer, k == 0 ? faceOut : from), (inner, to), (outer, to) })
                            points.Add(Quat.FromAxisAngle(Vec3.UnitY, side * psi).Rotate(towards) * radius - com + new Vec3(0, y, 0));
                    pallets.Add(CollisionShape.ConvexHull(points, 16));
                }
            }

            double bob = In(0.1, 0.3) * length, own = 0.4 * mass * bob * bob;
            var anchor = SceneBody.Sphere("anchor", bob, mass, pivotAt + com, "ptfe");
            anchor.Inertia = new Vec3(own, own, own);
            anchor.Shape = CollisionShape.ConvexHull(pallets.SelectMany(p => p.Vertices).ToList(), 128);
            anchor.Pieces = pallets.ToArray();
            anchor.LinearDrag = anchor.AngularDrag = 0;
            s.AddBody(anchor);

            var axle = s.AddJoint(JointKind.Hinge, escape, null, Vec3.Zero, Vec3.UnitY, "axle");
            var pivot = s.AddJoint(JointKind.Hinge, anchor, null, pivotAt, Vec3.UnitY, "pivot");
            double about = own + mass * length * length, omega = Math.Sqrt(mass * 9.80665 * length / about);
            pivot.SpringDamping = about * omega / quality;
            // the torque whose work over a pallet's face is what the damping takes from a swing of this amplitude
            double torque = mass * 9.80665 * length * amplitude * amplitude / 2 * Math.PI / quality / (w / wheel);
            s.Step(1e-6);
            axle.MotorTorque = torque;

            // from the end of a swing, a pin just before the first pallet's arc
            anchor.Orientation = Quat.FromAxisAngle(Vec3.UnitY, -amplitude);
            anchor.Position = pivotAt + anchor.Orientation.Rotate(com);
            double meets = -beta - (w / 2 + rho) / wheel;
            escape.Orientation = Quat.FromAxisAngle(Vec3.UnitY, meets - Math.Floor(meets / pitch) * pitch - 0.002);
            escape.Velocity = anchor.Velocity = escape.AngularVelocity = anchor.AngularVelocity = Vec3.Zero;
            return new Clock(s, escape, anchor, axle, pivot, pivotAt, wheel, pitch, torque, 2 * Math.PI / omega * (1 + amplitude * amplitude / 16), amplitude);
        }

        [Fact]
        public void AClockGoesOnByATooth()
        {
            double worstBeat = 0, worstPeriod = 0, worstBook = 0, deepest = 0;
            for (int seed = 0; seed < 8; seed++)
            {
                var c = Build(seed);
                var s = c.Scene;
                double Swing() => Math.Atan2(-(c.Anchor.Position.X - c.At.X), -(c.Anchor.Position.Z - c.At.Z));
                double Turn()
                {
                    var up = c.Wheel.Orientation.Rotate(Vec3.UnitZ);
                    return Math.Atan2(up.X, up.Z);
                }

                var beats = new List<(double At, double Turned)>();
                var touching = new List<ContactSample>();
                double turned = 0, was = Turn(), swing = Swing(), t = 0, start = s.KineticEnergy() + s.PotentialEnergy();
                foreach (var j in s.Joints)
                {
                    j.TakeConstraintWork();
                    j.TakeFrictionHeat();
                }

                c.Axle.TakeDriveWork();
                while (beats.Count < 25 && t < 20 * c.Period)
                {
                    s.Step(1e-3);
                    t += 1e-3;
                    double now = Turn(), on = now - was;
                    turned += on - 2 * Math.PI * Math.Round(on / (2 * Math.PI));
                    was = now;
                    touching.Clear();
                    s.CopyContacts(touching);
                    foreach (var p in touching) deepest = Math.Max(deepest, p.Penetration);
                    double at = Swing();
                    if (at * swing < 0) beats.Add((t - 1e-3 * Math.Abs(at) / Math.Abs(at - swing), turned));
                    swing = at;
                }

                Assert.True(beats.Count == 25, $"clock {seed} stopped after {beats.Count} beats");
                double steps = (beats[24].Turned - beats[4].Turned) / (c.Pitch / 2), period = (beats[24].At - beats[4].At) / 10;
                double work = c.Axle.TakeDriveWork(), stored = s.KineticEnergy() + s.PotentialEnergy() - start, joints = 0;
                foreach (var j in s.Joints)
                {
                    var (spring, limits, hold) = j.TakeConstraintWork();
                    joints += spring + limits + hold - j.TakeFrictionHeat();   // [sonum-isi] (the pendulum's damping)
                }

                double open = (work + joints - stored - s.ContactHeatTotal) / work;
                _out.WriteLine($"clock {seed}: {2 * Math.PI / c.Pitch:F0} pins round {c.Radius * 1000:F1} mm, {steps:F3} half pitches in 20 swings, {period:F4} s a period (the pendulum's {c.Period:F4} s), the books open by {open:P2}");
                worstBeat = Math.Max(worstBeat, Math.Abs(steps - 20));
                worstPeriod = Math.Max(worstPeriod, Math.Abs(period / c.Period - 1));
                worstBook = Math.Max(worstBook, Math.Abs(open));
            }

            _out.WriteLine($"a beat off by {worstBeat / 20:P2} of half a pitch, the period by {worstPeriod:P2}, the books by {worstBook:P2}; a pin {deepest * 1e6:F0} µm into a pallet at most");
            Assert.True(worstBeat < 0.2, $"{worstBeat:F3} half pitches in 20 swings");   // (a tooth lost or jumped is two; a swing's middle falls somewhere on the pallet's face)
            Assert.True(worstPeriod < 0.015, $"{worstPeriod:P2}");
            Assert.True(worstBook < 0.003, $"{worstBook:P2}");
            Assert.True(deepest < 4e-5, $"{deepest * 1e6:F0} µm");
        }
    }

    /// <summary>What a clock's step costs in time: alone, as other tests beside it in one process are its noise.</summary>
    [Collection("Alone")]
    public class LabClockSpeedTests
    {
        private readonly ITestOutputHelper _out;

        public LabClockSpeedTests(ITestOutputHelper output) => _out = output;

        /// <summary>[tek-komsu] Two light parts and a heavy one cost no more for the heavy one's weight: it took four times real time.</summary>
        [Fact]
        public void AClocksContactsAreNoStack()
        {
            var c = RandomLabClockTests.Build(3);
            for (int i = 0; i < 50; i++) c.Scene.Step(1e-3);
            var before = c.Scene.PhaseTimes.Copy();
            for (int i = 0; i < 1000; i++) c.Scene.Step(1e-3);
            double solving = c.Scene.PhaseTimes.Solve + c.Scene.PhaseTimes.Relax - before.Solve - before.Relax;
            _out.WriteLine($"a second of the clock solved in {solving * 1000:F0} ms");
            Assert.True(solving < 1, $"{solving:F2} s");
        }
    }
}
