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
            Assert.True(force < 1e-6, $"{force:E2}");
            Assert.True(moment < 0.03, $"{moment:P2}");   // (about a middle that moves and turns within the step it lands in)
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

        /// <summary>
        /// [bag-yuku] Gears, belts and screws pass their load to the shafts and the slides they join, and to what carries those: a gearbox with
        /// its two or three joints, driven at one end and held back at the other, on the floor or falling.
        /// </summary>
        [Theory]
        [InlineData("gear", 0, 0, 1)]
        [InlineData("gear", 0, 0, 0.8)]
        [InlineData("gear", 0.02, 0, 1)]
        [InlineData("belt", 0, 40, 1)]
        [InlineData("screw", 0, 0, 1)]
        [InlineData("screw", 0, 0, 0.6)]
        [InlineData("screw", 1e-4, 0, 1)]
        [InlineData("train", 0, 0, 1)]
        [InlineData("welded", 0, 0, 1)]
        [InlineData("welded screw", 0, 0, 1)]
        public void ACouplingsLoadIsOnThePartsItJoins(string kind, double play, double stiffness, double efficiency)
        {
            double force = 0, moment = 0, passed = 0;
            for (int seed = 0; seed < 12; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = seed % 2 == 0 };
                var box = s.AddBody(SceneBody.Box("box", new Vec3(0.2, 0.08, 0.04), U(0.5, 2), new Vec3(0, 0, 0.0201), "steel"));
                SceneBody Wheel(string id, double x) => s.AddBody(SceneBody.Cylinder(id, U(0.01, 0.025), 0.01, U(0.05, 0.3), new Vec3(x, 0, 0.06), "steel"));
                var first = Wheel("first", -0.06);
                var a = s.AddJoint(JointKind.Hinge, first, box, first.Position, Vec3.UnitZ, "a");
                bool slides = kind.EndsWith("screw");
                var last = slides ? s.AddBody(SceneBody.Box("last", new Vec3(0.03, 0.03, 0.02), U(0.05, 0.3), new Vec3(0.05, 0, 0.07), "steel")) : Wheel("last", 0.06);
                var b = s.AddJoint(slides ? JointKind.Slider : JointKind.Hinge, last, box, last.Position, slides ? Vec3.UnitX : Vec3.UnitZ, "b");
                double ratio = slides ? U(0.002, 0.01) / (2 * Math.PI) : (rng.Next(2) == 0 ? 1 : -1) * U(0.3, 2);
                var couplings = new List<SceneCoupling>();
                if (kind == "train")
                {
                    var idler = Wheel("idler", 0);
                    var m = s.AddJoint(JointKind.Hinge, idler, box, idler.Position, Vec3.UnitZ, "m");
                    couplings.Add(s.AddCoupling(a, m, -U(0.5, 1.5)));
                    couplings.Add(s.AddCoupling(m, b, ratio));
                }
                else couplings.Add(s.AddCoupling(a, b, ratio));
                if (kind.StartsWith("welded"))
                {
                    // a part on the one the coupling moves, and one under the box that carries it
                    var on = s.AddBody(SceneBody.Box("on", new Vec3(0.02, 0.02, 0.02), U(0.05, 0.3), last.Position + new Vec3(0.005, 0, 0.02), "steel"));
                    s.AddJoint(JointKind.Fixed, on, last, last.Position + new Vec3(0, 0, 0.01), Vec3.UnitZ, "top").Weld = true;
                    var side = s.AddBody(SceneBody.Box("side", new Vec3(0.04, 0.04, 0.03), U(0.05, 0.3), new Vec3(0, 0.06, 0.0201), "steel"));
                    s.AddJoint(JointKind.Fixed, side, box, new Vec3(0, 0.04, 0.02), Vec3.UnitZ, "beside").Weld = true;
                }

                foreach (var c in couplings) (c.Backlash, c.Stiffness, c.Efficiency) = (play, stiffness, efficiency);
                foreach (var part in s.Bodies) (part.LinearDrag, part.AngularDrag, part.DragArea) = (0, 0, Vec3.Zero);
                a.MotorTorque = U(0.005, 0.02);
                b.MotorTorque = -Math.Sign(ratio) * a.MotorTorque / Math.Abs(ratio) * U(0.2, 0.8);
                var (f, t) = Gaps(s, 1500, 1e-4);
                (force, moment, passed) = (Math.Max(force, f), Math.Max(moment, t), Math.Max(passed, Math.Abs(couplings[0].Load)));
            }

            _out.WriteLine($" {kind}: the loads miss m·a by {force:P3} of them, the turning by {moment:P2}; it carried up to {passed:G3}");
            Assert.True(passed > 1e-3, $"{passed:G3}");
            // (a slide's way turns within the substep with what carries it)
            Assert.True(force < (kind.EndsWith("screw") ? 1e-3 : 1e-6), $"{kind}: force {force:E2}, moment {moment:P2}");
            Assert.True(moment < 0.03, $"{kind}: moment {moment:P2}, force {force:E2}");
        }

        /// <summary>
        /// [bag-yuku] A part with another welded on it and a third under that, pulled at the middle one: whatever pulls it is on it, and the welds pass
        /// on no more than what they hold. The weld's load comes from what its parts do less what pushes them, and what it leaves out it is given.
        /// </summary>
        [Theory]
        [InlineData("rope")]
        [InlineData("wrapped rope")]
        [InlineData("hold")]
        [InlineData("turning hold")]
        [InlineData("push")]
        [InlineData("spring")]
        [InlineData("ball")]
        [InlineData("servo")]
        public void AWeldPassesOnWhatItHoldsWhateverPullsItsPart(string by)
        {
            double force = 0, moment = 0;
            for (int seed = 0; seed < 8; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                SceneBody Box(string id, double x, double z) => s.AddBody(SceneBody.Box(id, new Vec3(U(0.03, 0.06), U(0.03, 0.06), 0.04), U(0.1, 0.6), new Vec3(x, 0, z), "steel"));
                SceneBody top = Box("top", 0, 1.04), middle = Box("middle", 0, 1), under = Box("under", 0, 0.96);
                s.AddJoint(JointKind.Fixed, top, middle, new Vec3(0, 0, 1.02), Vec3.UnitZ, "w1").Weld = true;
                s.AddJoint(JointKind.Fixed, under, middle, new Vec3(0, 0, 0.98), Vec3.UnitZ, "w2").Weld = true;
                foreach (var b in s.Bodies) b.AngularVelocity = new Vec3(0.3, 0.2, 0.1);
                var away = new Vec3(0.3, 0, 1.3);
                switch (by)
                {
                    case "rope":
                        s.Tethers.Add(new SceneTether(middle, new Vec3(0.02, 0, 0), null, away) { Stiffness = 2e4, Damping = 20, Length = (away - new Vec3(0.02, 0, 1)).Length });
                        break;
                    case "wrapped rope":
                        var pulley = SceneBody.Cylinder("pulley", 0.05, 0.02, 1, new Vec3(0.3, 0, 1.3), "steel");
                        pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                        s.AddBody(pulley);
                        s.AddJoint(JointKind.Hinge, pulley, null, pulley.Position, Vec3.UnitY, "bearing");
                        var other = s.AddBody(SceneBody.Box("other", new Vec3(0.04, 0.04, 0.04), 1.2, new Vec3(0.35, 0, 0.9), "steel"));
                        var rope = new SceneTether(middle, new Vec3(0.02, 0, 0), other, new Vec3(0, 0, 0.02)) { Stiffness = 2e5, Damping = 200 };
                        rope.Wraps.Add(new TetherWrap(pulley, Vec3.Zero, pulley.Orientation.InverseRotate(Vec3.UnitY), 0.05, 1, 0.2));
                        rope.Length = 0.93;
                        foreach (var swings in new[] { top, middle, under, other }) s.NoCollide.Add((pulley, swings));   // a blow is another matter (below)
                        s.NoCollide.Add((other, top));
                        s.NoCollide.Add((other, middle));
                        s.NoCollide.Add((other, under));
                        s.Tethers.Add(rope);
                        for (int i = 0; i < 400; i++) s.Step(1e-3);   // past the jerk that takes it up
                        break;
                    case "hold": s.Holds.Add(new SceneHold(middle, Vec3.UnitZ, false) { Local = new Vec3(0.01, 0, 0) }); break;
                    case "turning hold": s.Holds.Add(new SceneHold(middle, Vec3.UnitZ, true) { SpeedTo = 1 }); break;
                    case "push": break;
                    case "spring":
                    case "servo":
                        var arm = s.AddBody(SceneBody.Box("arm", new Vec3(0.04, 0.03, 0.03), 0.4, new Vec3(0.06, 0, 1), "steel"));
                        s.NoCollide.Add((arm, middle));
                        var j = s.AddJoint(JointKind.Hinge, arm, middle, new Vec3(0.03, 0, 1), Vec3.UnitY, "j");
                        if (by == "servo") (j.Drive, j.TargetSpeed, j.MaxTorque) = (JointDrive.Velocity, 3, 0.05);
                        else (j.SpringStiffness, j.SpringRest, j.Damping) = (0.5, 0.4, 0.002);
                        break;
                    default:
                        s.AddJoint(JointKind.Ball, middle, null, new Vec3(0.02, 0, 1), Vec3.UnitZ, "j");
                        break;
                }

                foreach (var part in s.Bodies) (part.LinearDrag, part.AngularDrag, part.DragArea) = (0, 0, Vec3.Zero);
                for (int i = 0; i < 100; i++) s.Step(1e-3);
                var (f, t) = Gaps(s, 400, 1e-4);
                (force, moment) = (Math.Max(force, f), Math.Max(moment, t));
            }

            _out.WriteLine($" {by}: the loads miss m·a by {force:P3} of them, the turning by {moment:P2}");
            Assert.True(force < 2e-3, $"{by}: force {force:E2}, moment {moment:P2}");
            Assert.True(moment < 0.03, $"{by}: moment {moment:P2}, force {force:E2}");
        }

        /// <summary>
        /// [bag-yuku] A part held by a joint and struck: the blow is on it, and what holds it takes the blow, however short it is. With the step
        /// a machine is run at and with a tenth of it.
        /// </summary>
        [Theory]
        [InlineData("hinge", 1e-3, false)]
        [InlineData("hinge", 1e-4, false)]
        [InlineData("slider", 1e-3, false)]
        [InlineData("slider", 1e-4, false)]
        [InlineData("fixed", 1e-3, false)]
        [InlineData("fixed", 1e-4, false)]
        [InlineData("hinge", 1e-3, true)]
        [InlineData("hinge", 1e-4, true)]
        [InlineData("slider", 1e-3, true)]
        [InlineData("slider", 1e-4, true)]
        [InlineData("fixed", 1e-3, true)]
        [InlineData("fixed", 1e-4, true)]
        [InlineData("hinge", 1e-3, false, true)]
        [InlineData("hinge", 1e-4, true, true)]
        [InlineData("slider", 1e-3, true, true)]
        [InlineData("fixed", 1e-3, false, true)]
        public void WhatHoldsAStruckPartTakesTheBlow(string held, double dt, bool welded, bool ropeElsewhere = false)
        {
            double force = 0;
            string worst = "";
            for (int seed = 0; seed < 12; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var part = s.AddBody(SceneBody.Box("part", new Vec3(0.1, 0.1, 0.04), U(0.3, 2), new Vec3(0, 0, 1), "steel"));
                var kind = held == "hinge" ? JointKind.Hinge : held == "slider" ? JointKind.Slider : JointKind.Fixed;
                s.AddJoint(kind, part, null, part.Position, Vec3.UnitY, "j");
                var ball = s.AddBody(SceneBody.Sphere("ball", 0.02, U(0.1, 1), new Vec3(U(-0.03, 0.03), U(-0.03, 0.03), 1.05), "steel"));
                if (welded)
                {
                    var on = s.AddBody(SceneBody.Box("on", new Vec3(0.03, 0.03, 0.04), 0.2, ball.Position + new Vec3(0, 0, 0.035), "steel"));
                    s.AddJoint(JointKind.Fixed, on, ball, ball.Position + new Vec3(0, 0, 0.018), Vec3.UnitZ, "w").Weld = true;
                }

                var struck = s.Bodies.ToArray();
                if (ropeElsewhere)   // a load on a rope over a pulley, nowhere near: it changes nothing of the blow
                {
                    var pulley = SceneBody.Cylinder("pulley", 0.05, 0.02, 1, new Vec3(2, 0, 1), "steel");
                    pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                    s.AddBody(pulley);
                    s.AddJoint(JointKind.Hinge, pulley, null, pulley.Position, Vec3.UnitY, "bearing");
                    var load = s.AddBody(SceneBody.Box("load", new Vec3(0.04, 0.04, 0.04), 1, new Vec3(2.05, 0, 0.5), "steel"));
                    var rope = new SceneTether(null, new Vec3(1.95, 0, 0.5), load, new Vec3(0, 0, 0.02)) { Stiffness = 2e5, Damping = 200 };
                    rope.Wraps.Add(new TetherWrap(pulley, Vec3.Zero, pulley.Orientation.InverseRotate(Vec3.UnitY), 0.05, 1, 0.2));
                    rope.Length = s.MeasureWrapped(rope);
                    s.Tethers.Add(rope);
                }

                foreach (var b in struck.Skip(1)) b.Velocity = new Vec3(0.3, -0.2, -2 - seed * 0.3);
                foreach (var b in s.Bodies) (b.LinearDrag, b.AngularDrag, b.DragArea) = (0, 0, Vec3.Zero);
                s.KeepStepContacts = true;
                var contacts = new List<ContactSample>();
                var loads = new List<BodyLoad>();
                for (int i = 0; i < (int)Math.Round(0.03 / dt); i++)
                {
                    s.Step(dt);
                    contacts.Clear();
                    s.CopyStepContacts(contacts);
                    foreach (var b in struck)
                    {
                        loads.Clear();
                        BodyLoads.On(s, b, contacts, loads);
                        var f = s.Gravity * b.Mass;
                        double size = f.Length;
                        foreach (var l in loads) (f, size) = (f + l.Force, size + l.Force.Length);
                        double df = (b.StepAcceleration * b.Mass - f).Length / size;
                        if (!(df > force)) continue;
                        force = df;
                        worst = $"seed {seed}, step {i}, {b.Id}: m·a {b.StepAcceleration * b.Mass}, " + string.Join("; ", loads.Select(l => $"{l.Source} {l.Force}"));
                    }
                }
            }

            Assert.True(force < 0.01, $"{held}, {dt}, welded {welded}, a rope elsewhere {ropeElsewhere}: {force:P2} of the blow is on nothing. {worst}");
        }

        /// <summary>
        /// [bag-yuku] The same where nothing turns: a motor that asks for no speed holds a load through its gears or its screw, solved and held
        /// with its frame alike, each part's loads adding up to nothing.
        /// </summary>
        [Theory]
        [InlineData(false, true, 1)]
        [InlineData(false, false, 1)]
        [InlineData(true, true, 1)]
        [InlineData(true, false, 1)]
        [InlineData(false, true, 0.8)]
        [InlineData(true, true, 0.8)]
        public void AHeldCouplingsLoadIsOnThePartsItJoins(bool slides, bool hold, double efficiency)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = true, HoldJoints = hold };
            var box = s.AddBody(SceneBody.Box("box", new Vec3(0.2, 0.08, 0.04), 2, new Vec3(0, 0, 0.02), "steel"));
            var first = s.AddBody(SceneBody.Cylinder("first", 0.02, 0.01, 0.1, new Vec3(-0.06, 0, 0.065), "steel"));
            var last = s.AddBody(SceneBody.Box("last", new Vec3(0.06, 0.02, 0.02), 0.2, new Vec3(0.05, 0, 0.09), "steel"));
            foreach (var part in new[] { first, last }) s.NoCollide.Add((box, part));
            var axis = slides ? Vec3.UnitZ : Vec3.UnitY;   // its weight along the slide, or on an arm about the hinge
            var a = s.AddJoint(JointKind.Hinge, box, first, first.Position, axis, "a");
            var b = s.AddJoint(slides ? JointKind.Slider : JointKind.Hinge, box, last, last.Position - Vec3.UnitX * 0.025, axis, "b");
            double ratio = slides ? 0.004 / (2 * Math.PI) : -0.5, load = 0.2 * 9.81 * (slides ? 1 : 0.025);
            var c = s.AddCoupling(a, b, ratio);
            c.Efficiency = efficiency;
            (a.Drive, a.TargetSpeed, a.MaxTorque) = (JointDrive.Velocity, 0, 0.5);
            foreach (var part in s.Bodies) (part.LinearDrag, part.AngularDrag, part.DragArea) = (0, 0, Vec3.Zero);
            for (int i = 0; i < 500; i++) s.Step(1e-3);
            var (force, moment) = Gaps(s, 50);
            _out.WriteLine($" slides {slides}, held {a.Held}/{b.Held}: force {force:P4}, turning {moment:P3}; the coupling carries {c.Load:F5} (asked {load:F5}), on a {c.PushOnA:G5}, on b {c.PushOnB:G5}");
            Assert.Equal(hold, a.Held && b.Held);
            Assert.InRange(Math.Abs(c.PushOnB) / load, 0.99, 1.01);
            Assert.True(force < 1e-3, $"force {force:E2}, moment {moment:P3}, held {a.Held}/{b.Held}");
            Assert.True(moment < 1e-2, $"moment {moment:P3}, force {force:E2}, held {a.Held}/{b.Held}");
        }

        /// <summary>[bag-yuku] A gear whose partner came off its shaft carries nothing and rubs on nothing.</summary>
        [Fact]
        public void AGearWhosePartnerIsGoneRubsNoMore()
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
            var first = s.AddBody(SceneBody.Cylinder("first", 0.02, 0.01, 0.1, new Vec3(-0.05, 0, 0), "steel"));
            var last = s.AddBody(SceneBody.Cylinder("last", 0.02, 0.01, 0.1, new Vec3(0.05, 0, 0), "steel"));
            var a = s.AddJoint(JointKind.Hinge, first, null, first.Position, Vec3.UnitZ, "a");
            var b = s.AddJoint(JointKind.Hinge, last, null, last.Position, Vec3.UnitZ, "b");
            var c = s.AddCoupling(a, b, -1);
            c.Efficiency = 0.6;
            foreach (var part in s.Bodies) (part.LinearDrag, part.AngularDrag, part.DragArea) = (0, 0, Vec3.Zero);
            a.MotorTorque = 0.01;
            b.MotorTorque = 0.004;
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            Assert.True(Math.Abs(c.Load) > 1e-3);
            b.Broken = true;
            a.MotorTorque = 0;
            s.Step(1e-3);
            double speed = a.Speed;
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            _out.WriteLine($" {speed:F4} rad/s, after 0.2 s alone {a.Speed:F4}; the coupling's load {c.Load:G3}");
            Assert.InRange(a.Speed / speed, 0.999, 1.001);
            Assert.Equal(0, c.Load);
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
