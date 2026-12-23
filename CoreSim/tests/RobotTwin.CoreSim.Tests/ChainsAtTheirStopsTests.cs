using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dayama-zincir] Joints one behind the other, each pushed into its stop where it stands: nothing moves and each stop bears what
    /// statics says, whatever pushes them and however heavy the rotor behind it. And a stop lets go of a load as the push turns, no
    /// harder than the push.
    /// </summary>
    public class ChainsAtTheirStopsTests
    {
        private readonly ITestOutputHelper _out;

        public ChainsAtTheirStopsTests(ITestOutputHelper output) => _out = output;

        private static Vec3 Way(Random r)
        {
            double z = 2 * r.NextDouble() - 1, a = 2 * Math.PI * r.NextDouble(), q = Math.Sqrt(1 - z * z);
            return new Vec3(q * Math.Cos(a), q * Math.Sin(a), z);
        }

        private static void Bare(PhysicsScene s)
        {
            foreach (var b in s.Bodies)
            {
                b.Collides = false;
                b.LinearDamping = b.AngularDamping = 0;
            }
        }

        private static void Push(SceneJoint j, string drive, double push, double dt)
        {
            if (drive == "push") j.MotorTorque = push;
            else if (drive == "rotor") j.TargetSpeed = j.DriveRun + push / j.DriveInertia * dt;
            else j.MaxTorque = push;
        }

        /// <summary>Two 20 g links on a still base, their axes and offsets at random, the push on both growing for 0.3 s.</summary>
        [Theory]
        [InlineData("push", 0.03)]
        [InlineData("push", 1)]
        [InlineData("rotor", 0.03)]
        [InlineData("rotor", 1)]
        [InlineData("limited", 0.03)]
        [InlineData("limited", 1)]
        public void TwoSkewLinksStandAtTheirStops(string drive, double push)
        {
            double most = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var r = new Random(seed * 7 + 1);
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
                var parent = s.AddBody(SceneBody.Box("base", new Vec3(0.04, 0.04, 0.04), 1, new Vec3(0, 0, 1)));
                parent.IsStatic = true;
                var joints = new List<(SceneJoint J, double Push)>();
                for (int i = 0; i < 2; i++)
                {
                    Vec3 anchor = parent.Position + Way(r) * 0.03, axis = Way(r), at = anchor + Way(r) * 0.03;
                    bool slide = r.NextDouble() < 0.3;
                    var link = s.AddBody(SceneBody.Box("l" + i, new Vec3(0.04, 0.02, 0.02), 0.02, at));
                    var j = s.AddJoint(slide ? JointKind.Slider : JointKind.Hinge, parent, link, anchor, axis, "j" + i);
                    (j.Lower, j.Upper) = (-1, 0);
                    if (drive != "push") j.Drive = JointDrive.Velocity;
                    if (drive == "rotor") j.DriveInertia = slide ? 0.1 : 1e-4;
                    if (drive == "limited") j.TargetSpeed = 0.5;
                    joints.Add((j, slide ? push * 25 : push));
                    parent = link;
                }

                Bare(s);
                for (int k = 0; k < 600; k++)
                {
                    foreach (var (j, f) in joints) Push(j, drive, f * Math.Min(1, k / 300.0), 1e-3);
                    s.Step(1e-3);
                    most = Math.Max(most, joints.Max(x => double.IsFinite(x.J.Angle) ? Math.Abs(x.J.Angle) : double.PositiveInfinity));
                }
            }

            _out.WriteLine($"{drive} {push} N·m: the farthest any of 60 pairs moved from its stops {most:E1}");
            Assert.True(most < 1e-9, $"{drive} {push} N·m: {most:E1} off its stop");
        }

        /// <summary>One to four links from 2 g to half a kilogram, with weight or without, on a still base or a floating one.</summary>
        [Theory]
        [InlineData("rotor")]
        [InlineData("servo")]
        [InlineData("limited")]
        public void AChainStandsAtItsStopsAndEachBearsItsShare(string drive)
        {
            for (int seed = 0; seed < 60; seed++)
            {
                var r = new Random(seed * 211 + 13);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                double L(double a, double b) => Math.Exp(U(Math.Log(a), Math.Log(b)));
                bool gravity = r.NextDouble() < 0.5, floating = !gravity && r.NextDouble() < 0.5;
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                if (!gravity) s.Gravity = Vec3.Zero;
                var parent = s.AddBody(SceneBody.Box("base", new Vec3(0.1, 0.1, 0.1), L(0.1, 5), new Vec3(0, 0, 1)));
                parent.IsStatic = !floating;
                int n = 1 + r.Next(4);
                bool even = r.NextDouble() < 0.5;
                double typical = L(0.005, 0.3);
                var links = new List<SceneBody>();
                var joints = new List<(SceneJoint J, int Side)>();
                for (int i = 0; i < n; i++)
                {
                    double size = U(0.02, 0.06), mass = even ? typical * U(0.5, 2) : L(0.002, 0.5);
                    var anchor = parent.Position + Way(r) * 0.06;
                    var link = s.AddBody(SceneBody.Box("l" + i, new Vec3(size, size * U(0.5, 1), size * U(0.3, 1)), mass, anchor + Way(r) * U(0, 0.05)));
                    var j = s.AddJoint(r.NextDouble() < 0.35 ? JointKind.Slider : JointKind.Hinge, parent, link, anchor, Way(r), "j" + i);
                    int side = r.NextDouble() < 0.5 ? -1 : 1;
                    (j.Lower, j.Upper) = side > 0 ? (-1.0, 0.0) : (0.0, 1.0);
                    joints.Add((j, side));
                    links.Add(link);
                    parent = link;
                }

                Bare(s);
                double Load(int i)
                {
                    var j = joints[i].J;
                    return links.Skip(i).Sum(l => j.Kind == JointKind.Slider ? (s.Gravity * l.Mass).Dot(j.WorldAxis)
                        : (l.Position - j.WorldAnchor).Cross(s.Gravity * l.Mass).Dot(j.WorldAxis));
                }

                var pushes = new (double Hold, double More)[n];
                for (int i = 0; i < n; i++)
                {
                    var (j, side) = joints[i];
                    bool slide = j.Kind == JointKind.Slider;
                    double arm = links.Skip(i).Max(l => (l.Position - j.WorldAnchor).Length);
                    pushes[i] = (1.5 * links.Skip(i).Sum(l => l.Mass) * s.Gravity.Length * (slide ? 1 : arm) + (slide ? 0.01 : 1e-4), slide ? L(0.1, 20) : L(0.005, 1));
                    j.Drive = drive == "servo" ? JointDrive.Position : JointDrive.Velocity;
                    if (drive == "rotor") j.DriveInertia = L(1e-6, 1e-2);
                    if (drive == "servo") (j.TargetAngle, j.Stiffness, j.Damping) = (side * 0.2, (pushes[i].Hold + pushes[i].More) / 0.1, 0.2 * (pushes[i].Hold + pushes[i].More));
                    if (drive == "limited") j.TargetSpeed = side * 0.5;
                }

                double most = 0;
                for (int k = 0; k < 1500; k++)
                {
                    for (int i = 0; i < n; i++)
                    {
                        double push = pushes[i].Hold + pushes[i].More * Math.Min(1, k / 1000.0);
                        Push(joints[i].J, drive, drive == "rotor" ? joints[i].Side * push : push, 1e-3);
                    }

                    s.Step(1e-3);
                    most = Math.Max(most, joints.Max(x => double.IsFinite(x.J.Angle) ? Math.Abs(x.J.Angle) : double.PositiveInfinity));
                }

                Assert.True(most < 1e-6, $"{drive} seed {seed}: {most:E1} off its stop");
                for (int i = 0; i < n; i++)
                {
                    var (j, side) = joints[i];
                    double push = pushes[i].Hold + pushes[i].More, bears = (j.Kind == JointKind.Slider ? j.ReactionForce : j.ReactionTorque).Dot(j.WorldAxis);
                    // (what it bears is told with the drive's own push in it or without, as the drive is outside the joint or in it)
                    double off = Math.Min(Math.Abs(bears + side * push + Load(i)), Math.Abs(bears + Load(i))) / push;
                    Assert.True(off < 1e-3, $"{drive} seed {seed}, joint {i}: bears {bears:G5} under {side * push:G5} and {Load(i):G5}");
                }
            }
        }

        /// <summary>
        /// [dayama-iten] A single light link driven hard into a stop from where it stands: it goes there and stays, and its joint says so. Its
        /// whole turns were counted at the speed the coming push would give it with nothing holding it: 25 000 rad/s, two turns off.
        /// </summary>
        [Theory]
        [InlineData(1e-3)]
        [InlineData(4e-3)]
        public void ALightLinkDrivenHardIntoAStopIsReadWhereItStands(double step)
        {
            for (int seed = 0; seed < 40; seed++)
            {
                var r = new Random(seed * 29 + 5);
                double L(double a, double b) => Math.Exp(Math.Log(a) + (Math.Log(b) - Math.Log(a)) * r.NextDouble());
                double load = L(1e-8, 1e-4), torque = L(0.1, 10), stop = L(0.02, 3);
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
                var link = s.AddBody(SceneBody.Sphere("w", Math.Sqrt(2.5 * load / 0.003), 0.003, new Vec3(0, 0, 1)));
                Bare(s);
                var j = s.AddJoint(JointKind.Hinge, link, null, link.Position, Way(r), "j");
                (j.Lower, j.Upper, j.MotorTorque) = (-stop, stop, torque);
                double most = 0;
                for (int i = 0; i < (int)(0.2 / step); i++)
                {
                    s.Step(step);
                    most = Math.Max(most, Math.Abs(j.Angle));
                }

                // (a stop met at speed is passed by what its give takes)
                Assert.True(most < stop + 0.02, $"seed {seed}: {load:E1} kg·m², {torque:F2} N·m: read {most:F3} rad of a stop at {stop:F3}");
                Assert.True(Math.Abs(j.Angle - stop) < 1e-3 && Math.Abs(j.Speed) < 1e-3, $"seed {seed}: at {j.Angle - stop:E1} from its stop, {j.Speed:E1} rad/s");
            }
        }

        /// <summary>
        /// [dayama-iten] Chains pushed from the middle of their travel by far more than their links weigh: each goes to its stops and stays there,
        /// whatever the substep, and never holds more energy than the pushes gave it.
        /// </summary>
        [Theory]
        [InlineData(1e-3)]
        [InlineData(2.5e-4)]
        public void APushedChainGoesToItsStopsAndStays(double step)
        {
            for (int seed = 0; seed < 40; seed++)
            {
                var r = new Random(seed * 131 + 7);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                double L(double a, double b) => Math.Exp(U(Math.Log(a), Math.Log(b)));
                bool gravity = r.NextDouble() < 0.5, floating = !gravity && r.NextDouble() < 0.5;
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                if (!gravity) s.Gravity = Vec3.Zero;
                var parent = s.AddBody(SceneBody.Box("base", new Vec3(0.1, 0.1, 0.1), L(0.1, 5), new Vec3(0, 0, 1)));
                parent.IsStatic = !floating;
                int n = 1 + r.Next(4);
                var links = new List<SceneBody>();
                var joints = new List<(SceneJoint J, double Stop, int Side)>();
                for (int i = 0; i < n; i++)
                {
                    double size = U(0.02, 0.06), mass = L(0.002, 0.5);
                    var anchor = parent.Position + Way(r) * 0.06;
                    var link = s.AddBody(SceneBody.Box("l" + i, new Vec3(size, size * U(0.5, 1), size * U(0.3, 1)), mass, anchor + Way(r) * U(0, 0.05)));
                    var j = s.AddJoint(r.NextDouble() < 0.35 ? JointKind.Slider : JointKind.Hinge, parent, link, anchor, Way(r), "j" + i);
                    int side = r.NextDouble() < 0.5 ? -1 : 1;
                    double stop = j.Kind == JointKind.Slider ? U(0.002, 0.02) : U(0.02, 0.6);
                    (j.Lower, j.Upper) = (-stop, stop);
                    joints.Add((j, stop, side));
                    links.Add(link);
                    parent = link;
                }

                Bare(s);
                double weight = links.Sum(l => l.Mass) * s.Gravity.Length;
                foreach (var (j, _, side) in joints) j.MotorTorque = side * (j.Kind == JointKind.Slider ? 2 * weight + L(0.1, 20) : weight + L(0.005, 2));
                double Energy() => s.Bodies.Where(b => !b.IsStatic).Sum(b => b.KineticEnergy - b.Mass * s.Gravity.Dot(b.Position));
                double began = Energy();
                for (int k = 0; k * step < 1.5; k++)
                {
                    s.Step(step);
                    double given = joints.Sum(x => x.J.MotorTorque * x.J.Angle), has = Energy() - began, moved = joints.Sum(x => Math.Abs(x.J.MotorTorque * x.J.Angle));
                    Assert.True(has - given <= 1e-3 * moved + 1e-9, $"seed {seed} at {k * step * 1e3:F2} ms: {has:G4} J of the {given:G4} the pushes gave");
                    foreach (var (j, stop, _) in joints) Assert.True(Math.Abs(j.Angle) < stop + 5e-3, $"seed {seed} at {k * step * 1e3:F2} ms: {j.Id} at {j.Angle:F3} of {stop:F3}");
                }

                foreach (var (j, stop, side) in joints)
                    Assert.True(Math.Abs(j.Angle - side * stop) < 1e-3 && Math.Abs(j.Speed) < 1e-3, $"seed {seed}: {j.Id} {j.Angle - side * stop:E1} from its stop, {j.Speed:E1} a second");
            }
        }

        /// <summary>
        /// [dayama-birakis] A load from a hundred thousandth of its rotor to a thousand times it, held at its stop, and the push turned: it
        /// goes as the push over all that turns says, from the first step on. Light loads left with a step's push too much.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStopLetsGoNoHarderThanThePush(bool rotor)
        {
            for (int seed = 0; seed < 30; seed++)
            {
                var r = new Random(seed * 17 + 3);
                double L(double a, double b) => Math.Exp(Math.Log(a) + (Math.Log(b) - Math.Log(a)) * r.NextDouble());
                double load = L(1e-7, 1e-2), behind = L(1e-7, 1e-2), torque = L(1e-3, 1) * Math.Min(1, (load + behind) * 1e4), all = rotor ? load + behind : load;
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
                var wheel = s.AddBody(SceneBody.Sphere("w", Math.Sqrt(2.5 * load / 0.1), 0.1, new Vec3(0, 0, 1)));
                Bare(s);
                var j = s.AddJoint(JointKind.Hinge, wheel, null, wheel.Position, Way(r), "j");
                (j.Lower, j.Upper) = (-1e9, 0.1);
                if (rotor) (j.Drive, j.DriveInertia) = (JointDrive.Velocity, behind);
                for (int i = 0, n = (int)(2000 + Math.Sqrt(0.4 * all / torque) * 1000); i < n; i++)
                {
                    Push(j, rotor ? "rotor" : "push", torque, 1e-3);
                    s.Step(1e-3);
                }

                Assert.True(Math.Abs(j.Angle - 0.1) < 1e-9 && Math.Abs(j.Speed) < 1e-9, $"seed {seed}: at {j.Angle - 0.1:E1} from its stop, {j.Speed:E1} rad/s");
                double back = Math.Min(torque, 20 * all / 0.1), should = -back / all * 0.1;
                for (int i = 0; i < 100; i++)
                {
                    Push(j, rotor ? "rotor" : "push", -back, 1e-3);
                    s.Step(1e-3);
                }

                Assert.True(Math.Abs(j.Speed / should - 1) < 1e-3, $"seed {seed}: load {load:E1}, rotor {behind:E1}: {j.Speed:F4} rad/s of {should:F4} a tenth of a second on");
            }
        }
    }
}
