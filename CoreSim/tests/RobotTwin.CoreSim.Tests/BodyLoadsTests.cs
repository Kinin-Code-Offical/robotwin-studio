using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-katman] The list of what acts on a body is whole: where there is no air, its weight and its contacts', joints' and
    /// ropes' loads make up its mass times its acceleration, and their moments the change of its angular momentum.
    /// </summary>
    public class BodyLoadsTests
    {
        private readonly ITestOutputHelper _out;

        public BodyLoadsTests(ITestOutputHelper output) => _out = output;

        private static Vec3 Spin(SceneBody b) => Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) * b.AngularVelocity;

        /// <summary>The worst gap of force and of moment over the steps, each against the largest load of its own step.</summary>
        private (double Force, double Moment) Gaps(PhysicsScene s, int steps, double dt = 1e-3)
        {
            s.KeepStepContacts = true;
            double force = 0, moment = 0;
            var contacts = new List<ContactSample>();
            var loads = new List<BodyLoad>();
            for (int i = 0; i < steps; i++)
            {
                var before = s.Bodies.Select(b => (Spin(b), b.Position)).ToArray();
                s.Step(dt);
                contacts.Clear();
                s.CopyStepContacts(contacts);
                for (int k = 0; k < s.Bodies.Count; k++)
                {
                    var b = s.Bodies[k];
                    if (b.IsStatic || s.IsSleeping(b)) continue;
                    loads.Clear();
                    BodyLoads.On(s, b, contacts, loads);
                    var f = s.Gravity * b.Mass;
                    var t = Vec3.Zero;
                    double size = f.Length, turning = size * 0.05;
                    var middle = (before[k].Position + b.Position) * 0.5;
                    foreach (var l in loads)
                    {
                        var m = (l.Point - middle).Cross(l.Force) + l.Torque;
                        f += l.Force;
                        t += m;
                        size += l.Force.Length;
                        turning += l.Force.Length * 0.05 + l.Torque.Length;   // the forces on an arm of a part's size
                    }

                    double df = (b.StepAcceleration * b.Mass - f).Length / size, dm = ((Spin(b) - before[k].Item1) / dt - t).Length / turning;
                    if (df > force) force = df;
                    if (dm > moment && turning > 1e-6) moment = dm;
                }
            }

            return (force, moment);
        }

        [Theory]
        [InlineData(JointKind.Hinge, 0)]
        [InlineData(JointKind.Hinge, 0.02)]
        [InlineData(JointKind.Slider, 0)]
        [InlineData(JointKind.Slider, 12)]
        [InlineData(JointKind.Ball, 0)]
        [InlineData(JointKind.Fixed, 0)]
        public void AJointsLoadsAreTheWholeOfWhatMovesItsParts(JointKind kind, double push)
        {
            double force = 0, moment = 0;
            for (int seed = 0; seed < 20; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = seed % 2 == 0 };
                var a = s.AddBody(SceneBody.Box("a", new Vec3(U(0.02, 0.06), U(0.02, 0.06), U(0.02, 0.06)), U(0.1, 0.5), new Vec3(0, 0, 0.05), "steel"));
                var b = s.AddBody(SceneBody.Box("b", new Vec3(U(0.02, 0.06), U(0.02, 0.06), U(0.02, 0.06)), U(0.1, 0.5), new Vec3(0, 0, 0.12), "steel"));
                foreach (var part in new[] { a, b })
                {
                    part.LinearDrag = 0;
                    part.AngularDrag = 0;
                    part.DragArea = Vec3.Zero;
                    part.AngularVelocity = new Vec3(U(-2, 2), U(-2, 2), U(-2, 2));
                }

                var j = s.AddJoint(kind, b, a, new Vec3(0, 0, 0.085), rng.Next(2) == 0 ? Vec3.UnitZ : Vec3.UnitX, "j");
                if (kind == JointKind.Slider) (j.Lower, j.Upper) = (-0.02, 0.03);
                j.MotorTorque = push;
                var (f, m) = Gaps(s, 3000, 1e-4);
                (force, moment) = (Math.Max(force, f), Math.Max(moment, m));
            }

            _out.WriteLine($" {kind}, pushed {push}: the loads miss m·a by {force:P3} of them, the turning by {moment:P2}");
            Assert.True(force < (kind == JointKind.Slider ? 0.01 : 1e-6), $"{force:E2}");   // (a slide's rails turn with its parts within the step)
            Assert.True(moment < 0.02, $"{moment:P2}");
        }

        /// <summary>
        /// A disc spinning at 1000 rad/s on a heavy frame that turns across its shaft at 2 rad/s: its bearing carries the
        /// gyroscopic moment I·ω·Ω, which the hinge's reaction had none of.
        /// </summary>
        [Fact]
        public void ABearingCarriesItsRotorsGyroscopicMoment()
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
            var frame = s.AddBody(SceneBody.Box("frame", new Vec3(0.5, 0.5, 0.5), 200, Vec3.Zero, "steel"));
            var disc = s.AddBody(SceneBody.Cylinder("disc", 0.05, 0.01, 0.2, new Vec3(0, 0, 0.3), "steel"));
            foreach (var b in s.Bodies) (b.LinearDrag, b.AngularDrag, b.DragArea) = (0, 0, Vec3.Zero);
            var j = s.AddJoint(JointKind.Hinge, disc, frame, new Vec3(0, 0, 0.3), Vec3.UnitZ, "shaft");
            const double spin = 1000, turn = 2;
            frame.AngularVelocity = new Vec3(turn, 0, 0);
            disc.AngularVelocity = new Vec3(turn, 0, spin);
            disc.Velocity = frame.AngularVelocity.Cross(disc.Position);
            double expected = 0.5 * 0.2 * 0.05 * 0.05 * spin * turn, most = 0, least = double.MaxValue, pull = 0;
            for (int i = 0; i < 200; i++)
            {
                s.Step(1e-3);
                if (i < 10) continue;
                double moment = (j.ReactionTorque - j.WorldAxis * j.ReactionTorque.Dot(j.WorldAxis)).Length;
                (most, least) = (Math.Max(most, moment), Math.Min(least, moment));
                pull += j.ReactionForce.Length / 190;
            }

            _out.WriteLine($" the shaft's moment {least:F4} … {most:F4} N·m (I·ω·Ω = {expected:F4}); it takes the disc round with {pull:F4} N (m·Ω²·r = {0.2 * turn * turn * 0.3:F4})");
            Assert.InRange(least / expected, 0.98, 1.02);
            Assert.InRange(most / expected, 0.98, 1.02);
            Assert.InRange(pull / (0.2 * turn * turn * 0.3), 0.97, 1.03);
        }

        /// <summary>A weight on each side of a pulley that hangs on its bearing: the rope's pulls at its ends and its press all round the rim.</summary>
        [Theory]
        [InlineData(double.PositiveInfinity)]
        [InlineData(0.2)]
        [InlineData(0)]
        public void ARopePressesOnThePulleyItRunsOver(double friction)
        {
            const double r = 0.1, box = 0.04;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var pulley = SceneBody.Cylinder("pulley", r, 0.02, 2, new Vec3(0, 0, 1), "steel");
            pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            s.AddBody(pulley);
            s.AddJoint(JointKind.Hinge, pulley, null, new Vec3(0, 0, 1), Vec3.UnitY, "bearing");
            var left = s.AddBody(SceneBody.Box("left", new Vec3(box, box, box), 1, new Vec3(-r, 0, 0.5), "steel"));
            var right = s.AddBody(SceneBody.Box("right", new Vec3(box, box, box), 3, new Vec3(r, 0, 0.5), "steel"));
            foreach (var b in s.Bodies)
            {
                b.LinearDrag = 0;
                b.AngularDrag = 0;
                b.DragArea = Vec3.Zero;
            }

            var rope = new SceneTether(left, new Vec3(0, 0, box / 2), right, new Vec3(0, 0, box / 2)) { Stiffness = 2e6, Damping = 2e3 };
            rope.Wraps.Add(new TetherWrap(pulley, Vec3.Zero, pulley.Orientation.InverseRotate(Vec3.UnitY), r, 1, friction));
            rope.Length = 2 * (1 - 0.5 - box / 2) + Math.PI * r;
            s.Tethers.Add(rope);
            for (int i = 0; i < 100; i++) s.Step(1e-3);   // past the jerk that takes it up
            var (force, moment) = Gaps(s, 200);
            var loads = new List<BodyLoad>();
            BodyLoads.On(s, pulley, Array.Empty<ContactSample>(), loads);
            var press = loads.Where(l => l.Source == LoadSource.Rope).Aggregate(Vec3.Zero, (sum, l) => sum + l.Force);
            _out.WriteLine($" friction {friction}: force {force:P3}, turning {moment:P2}; the rope presses {press.Z:F2} N on the pulley ({rope.Wraps[0].TensionA:F2} + {rope.Wraps[0].TensionB:F2})");
            Assert.True(force < 1e-3, $"{force:P3}");
            Assert.True(moment < 0.02, $"{moment:P2}");
        }
    }
}
