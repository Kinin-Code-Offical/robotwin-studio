using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ekli-firil] Two small parts that hang together by a joint, thrown about in empty space with nothing near them, keep their energy and their angular momentum however fast they turn:
    /// from some 1000 rad/s on they had gone faster and faster, until there was no number left.
    /// </summary>
    public class JointedTumbleTests
    {
        private readonly ITestOutputHelper _out;

        public JointedTumbleTests(ITestOutputHelper output) => _out = output;

        /// <param name="together">Both turn as one about their common middle, else the light one alone about its hinge.</param>
        [Theory]
        [InlineData(JointKind.Hinge, true, 600)]
        [InlineData(JointKind.Hinge, true, 2000)]
        [InlineData(JointKind.Hinge, true, 4000)]
        [InlineData(JointKind.Ball, true, 2000)]
        [InlineData(JointKind.Fixed, true, 4000)]
        [InlineData(JointKind.Hinge, false, 600)]
        [InlineData(JointKind.Hinge, false, 2000)]
        [InlineData(JointKind.Hinge, false, 4000)]
        public void TwoPartsOnAJointKeepWhatTheyHaveHoweverFastTheyTurn(JointKind kind, bool together, double spin)
        {
            double worstE = 0, worstL = 0;
            for (int seed = 0; seed < 20; seed++)
            {
                var random = new Random(300 + seed);
                double Any(double most) => (2 * random.NextDouble() - 1) * most;
                Vec3 Way() => new Vec3(Any(1), Any(1), Any(1) + 1e-6).Normalized();
                var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MultiRate = true };
                var a = s.AddBody(SceneBody.Box("plate", new Vec3(0.012, 0.008, 0.004), 2.5e-4, Vec3.Zero, "PLA"));
                var b = s.AddBody(SceneBody.Box("splinter", new Vec3(0.006, 0.004, 0.003), 1e-5, new Vec3(0.0095, Any(0.002), Any(0.0005)), "PLA"));
                var at = new Vec3(0.0062, 0, 0);
                var axis = together ? Way() : Vec3.UnitZ;
                s.AddJoint(kind, a, b, at, axis, "holds");
                foreach (var x in s.Bodies) x.LinearDrag = x.AngularDrag = 0;
                if (together)
                {
                    var w = Way() * spin;
                    var middle = (a.Position * a.Mass + b.Position * b.Mass) / (a.Mass + b.Mass);
                    foreach (var x in s.Bodies) (x.AngularVelocity, x.Velocity) = (w, w.Cross(x.Position - middle));
                }
                else (b.AngularVelocity, b.Velocity) = (axis * spin, (axis * spin).Cross(b.Position - at));

                Vec3 Momentum() => s.Bodies.Aggregate(Vec3.Zero, (sum, x) => sum + x.Position.Cross(x.LinearMomentum) + x.SpinMomentum);
                double began = s.KineticEnergy();
                var l0 = Momentum();
                for (int i = 0; i < 200; i++)
                {
                    s.Step(1e-3);
                    double off = Math.Abs(s.KineticEnergy() / began - 1);
                    Assert.True(off < 0.02, $"seed {seed}, step {i}: energy off by {off:P2}");   // NaN too
                    worstE = Math.Max(worstE, off);
                }

                worstL = Math.Max(worstL, (Momentum() - l0).Length / l0.Length);
            }

            _out.WriteLine($"{kind} {(together ? "together" : "alone")} at {spin} rad/s: energy off by {worstE:P3} at most, angular momentum by {worstL:E1}");
            Assert.True(worstL < 1e-9, $"angular momentum off by {worstL:E1}");
        }

        /// <summary>
        /// Two strings of one to four parts each, on joints of every kind, fly at each other in empty space: they keep both momenta to the last digits, and no step gives them energy. One in thirty
        /// of these had come to no number, more than half of the fast ones among them.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(100)]
        [InlineData(3000)]
        public void StringsOfPartsThatMeetInSpaceKeepTheirMomentaAndGainNothing(double spin)
        {
            double worstE = 0, worstL = 0, worstP = 0;
            int met = 0;
            for (int seed = 0; seed < 150; seed++)
            {
                var random = new Random(4000 + seed);
                double Between(double a, double b) => a + (b - a) * random.NextDouble();
                Vec3 Way() => new Vec3(Between(-1, 1), Between(-1, 1), Between(-1, 1) + 1e-6).Normalized();
                var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MultiRate = true };
                foreach (int side in new[] { -1, 1 })
                {
                    int parts = 1 + random.Next(4), first = s.Bodies.Count;
                    double along = 0, half = 0, z = Between(-0.004, 0.004);
                    const double gap = 0.003;
                    for (int i = 0; i < parts; i++)
                    {
                        double length = Between(0.004, 0.02), mass = Math.Exp(Between(Math.Log(1e-5), Math.Log(1e-3)));
                        if (i > 0) along += half + gap + length / 2;
                        var part = s.AddBody(SceneBody.Box($"part{side}{i}", new Vec3(Between(0.003, 0.01), length, Between(0.002, 0.008)), mass, new Vec3(side * 0.02, along, z),
                            new[] { "PLA", "glass", "steel", "wood" }[random.Next(4)]));
                        part.LinearDrag = part.AngularDrag = 0;
                        if (i > 0)
                            s.AddJoint(new[] { JointKind.Hinge, JointKind.Ball, JointKind.Fixed, JointKind.Slider }[random.Next(4)], s.Bodies[s.Bodies.Count - 2], part,
                                new Vec3(side * 0.02, along - length / 2 - gap / 2, z), Way(), $"joint{side}{i}");
                        half = length / 2;
                    }

                    var own = s.Bodies.Skip(first).ToList();
                    var middle = own.Aggregate(Vec3.Zero, (sum, x) => sum + x.Position * x.Mass) / own.Sum(x => x.Mass);
                    var w = Way() * spin;
                    var v = new Vec3(-side * Between(0.5, 5), 0, 0);
                    foreach (var x in own)
                    {
                        x.Position -= new Vec3(0, middle.Y, 0);
                        (x.AngularVelocity, x.Velocity) = (w, v + w.Cross(x.Position - new Vec3(middle.X, 0, middle.Z)));
                    }
                }

                Vec3 Turning(SceneBody x) => x.Position.Cross(x.LinearMomentum) + x.SpinMomentum;
                Vec3 L() => s.Bodies.Aggregate(Vec3.Zero, (sum, x) => sum + Turning(x));
                Vec3 P() => s.Bodies.Aggregate(Vec3.Zero, (sum, x) => sum + x.LinearMomentum);
                double lAll = s.Bodies.Sum(x => Turning(x).Length) + 1e-12, pAll = s.Bodies.Sum(x => x.LinearMomentum.Length);
                double began = s.KineticEnergy(), now = began;
                Vec3 l0 = L(), p0 = P();
                bool touched = false;
                for (int i = 0; i < 60; i++)
                {
                    s.Step(1e-3);
                    touched |= s.PeakContactForce > 0;
                    // [eklem-yuku] a corner the joints about it hold is pushed by those alone: held rigidly against them as a heavy load is, milligrams were pushed with 3 MN
                    Assert.True(s.PeakContactForce < 1000, $"seed {seed}, step {i}: {s.PeakContactForce:G4} N");
                    double next = s.KineticEnergy();
                    Assert.True(next - now < 0.01 * began, $"seed {seed}, step {i}: {now * 1e3:G5} mJ became {next * 1e3:G5}");   // NaN too
                    worstE = Math.Max(worstE, (next - now) / began);
                    now = next;
                }

                if (touched) met++;
                worstL = Math.Max(worstL, (L() - l0).Length / lAll);
                worstP = Math.Max(worstP, (P() - p0).Length / pAll);
            }

            _out.WriteLine($"{spin} rad/s: {met} of 150 met; a step gave {worstE:P2} at most; momentum off by {worstP:E1}, angular momentum by {worstL:E1}");
            Assert.True(met > 90, $"{met} met");
            Assert.True(worstP < 1e-10 && worstL < 1e-9, $"momentum off by {worstP:E1}, angular momentum by {worstL:E1}");
        }

        /// <summary>
        /// [kirbac-geri] Two weights fly apart and snap the two light links between them straight: the links come round at hundreds of rad/s within a millisecond, and what the weights had goes on,
        /// through them, into the weights' way back. With links of 5 g a step gave up to twelve times what there was at 2 m/s, and at 5 m/s some went on to a thousand million times as much.
        /// </summary>
        [Theory]
        [InlineData(JointKind.Ball, 2, 0.005)]
        [InlineData(JointKind.Ball, 5, 0.02)]
        [InlineData(JointKind.Ball, 5, 0.005)]
        [InlineData(JointKind.Hinge, 2, 0.005)]
        [InlineData(JointKind.Hinge, 5, 0.02)]
        [InlineData(JointKind.Hinge, 5, 0.005)]
        public void LinksSnappedStraightBetweenTwoWeightsGiveBackWhatTheyTook(JointKind kind, double speed, double link)
        {
            double worst = 0, worstP = 0, worstL = 0, open = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var (s, _) = Snapped(seed, kind, speed, link);
                Vec3 P() => s.Bodies.Aggregate(Vec3.Zero, (sum, x) => sum + x.LinearMomentum);
                Vec3 L() => s.Bodies.Aggregate(Vec3.Zero, (sum, x) => sum + x.Position.Cross(x.LinearMomentum) + x.SpinMomentum);
                for (int i = 0; i < 20; i++) s.Step(1e-3);   // (the weights' first jerk on links that stand still is a blow)
                double began = s.KineticEnergy(), scale = s.Bodies.Sum(x => x.LinearMomentum.Length);
                Vec3 p0 = P(), l0 = L();
                for (int i = 20; i < 400; i++)
                {
                    s.Step(1e-3);
                    double off = Math.Abs(s.KineticEnergy() / began - 1);
                    Assert.True(off < 0.05, $"seed {seed}, step {i}: energy off by {off:P1}");   // NaN too
                    worst = Math.Max(worst, off);
                    foreach (var j in s.Joints) open = Math.Max(open, (j.ChildBody.ToWorld(j.AnchorC) - j.ParentBody!.ToWorld(j.AnchorP)).Length);
                }

                worstP = Math.Max(worstP, (P() - p0).Length / scale);
                worstL = Math.Max(worstL, (L() - l0).Length / (0.1 * scale));
            }

            _out.WriteLine($"{kind}, {speed} m/s, {link * 1e3} g: energy off by {worst:P2} at most, joints open by {open * 1e6:G3} µm, momentum by {worstP:E1}, angular momentum by {worstL:E1}");
            Assert.True(open < 1e-5, $"a joint open by {open * 1e6:G3} µm");
            Assert.True(worstP < 1e-10 && worstL < 1e-9, $"momentum off by {worstP:E1}, angular momentum by {worstL:E1}");
        }

        /// <summary>[kirbac-geri] What the air (on a sail each weight carries) or the weights' damping takes is booked once, though the step was taken back and lived again: the motion's loss is theirs.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WhatTheAirTakesIsBookedOnceThoughTheStepComesAgain(bool damped)
        {
            double worst = 0, most = 0;
            int again = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var (s, parts) = Snapped(seed, JointKind.Ball, 5, 0.005);
                s.AirDensity = damped ? 0 : 1.2;
                foreach (var x in new[] { parts[0], parts[3] })
                {
                    if (damped) x.LinearDamping = 10;
                    else x.DragArea = new Vec3(1, 1, 1);
                }

                for (int i = 0; i < 2; i++) s.Step(1e-3);   // (the jerk on links that stand still is a blow)
                s.TakeAirWork();
                s.TakeDampingWork();
                int before = s.StepsTakenBack;
                double began = s.KineticEnergy(), given = 0;
                for (int i = 0; i < 200; i++)
                {
                    s.Step(1e-3);
                    given += s.TakeAirWork() - s.TakeDampingWork();
                }

                worst = Math.Max(worst, Math.Abs(s.KineticEnergy() - began - given) / began);
                most = Math.Max(most, -given / began);
                again += s.StepsTakenBack - before;
            }

            _out.WriteLine($"{(damped ? "the damping" : "the air")} took {most:P0} at most, {again} steps came again; the books are off by {worst:P2} at most");
            Assert.True(again > 40, $"{again} steps came again");
            Assert.True(worst < 0.02, $"the books are off by {worst:P2}");
        }

        /// <summary>Two weights of 200 to 600 g going apart, and two links of 100 mm folded any way between them; in a hinge all turn in one plane. No part meets another.</summary>
        private static (PhysicsScene Scene, SceneBody[] Parts) Snapped(int seed, JointKind kind, double speed, double link)
        {
            var random = new Random(900 + seed);
            double Between(double a, double b) => a + (b - a) * random.NextDouble();
            Vec3 Way() => new Vec3(Between(-1, 1), Between(-1, 1), Between(-1, 1) + 1e-6).Normalized();
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MultiRate = true };
            const double length = 0.1;
            Vec3 first = Way(), second = Way(), one = first * length, two = one + second * length;
            var axis = kind == JointKind.Hinge ? first.Cross(second).Normalized() : Vec3.UnitZ;
            SceneBody Add(string name, Vec3 at, Vec3 along, double mass, Vec3 size)
            {
                var b = s.AddBody(SceneBody.Box(name, size, mass, at + along * (length / 2), "steel"));
                var turn = Vec3.UnitX.Cross(along);
                b.Orientation = Quat.FromAxisAngle(turn.Normalized(), Math.Atan2(turn.Length, along.X));
                b.LinearDrag = b.AngularDrag = 0;
                return b;
            }

            var a = Add("link a", Vec3.Zero, first, link * Between(0.7, 1.4), new Vec3(0.09, 0.01, 0.012));
            var b = Add("link b", one, second, link * Between(0.7, 1.4), new Vec3(0.09, 0.012, 0.01));
            Vec3 Out() => kind == JointKind.Hinge ? axis.Cross(Way()).Normalized() : Way();
            var left = Add("left", Vec3.Zero, Out(), Between(0.2, 0.6), new Vec3(0.05, 0.04, 0.04));
            var right = Add("right", two, Out(), Between(0.2, 0.6), new Vec3(0.05, 0.04, 0.04));
            s.AddJoint(kind, a, left, Vec3.Zero, axis);
            s.AddJoint(kind, b, a, one, axis);
            s.AddJoint(kind, right, b, two, axis);
            for (int i = 0; i < 4; i++)
                for (int k = i + 1; k < 4; k++) s.NoCollide.Add((s.Bodies[i], s.Bodies[k]));
            var apart = two.Normalized();
            (left.Velocity, right.Velocity) = (apart * -speed, apart * speed);
            return (s, new[] { left, a, b, right });
        }

        /// <summary>A lopsided weight on a shaft that does not move (a vibration motor's) keeps its speed; at 4000 rad/s it had come to four times its energy in 0.2 s.</summary>
        [Theory]
        [InlineData(1000)]
        [InlineData(4000)]
        public void ALopsidedWeightOnAStillShaftKeepsItsSpeed(double spin)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MultiRate = true };
            var body = s.AddBody(SceneBody.Box("motor", new Vec3(0.012, 0.008, 0.004), 2.5e-4, Vec3.Zero, "PLA"));
            body.IsStatic = true;
            var weight = s.AddBody(SceneBody.Box("weight", new Vec3(0.006, 0.004, 0.003), 1e-5, new Vec3(0.0095, 0.001, 0), "PLA"));
            s.AddJoint(JointKind.Hinge, body, weight, new Vec3(0.0062, 0, 0), Vec3.UnitZ, "shaft");
            weight.LinearDrag = weight.AngularDrag = 0;
            weight.AngularVelocity = Vec3.UnitZ * spin;
            weight.Velocity = weight.AngularVelocity.Cross(weight.Position - new Vec3(0.0062, 0, 0));
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            Assert.Equal(1, weight.AngularVelocity.Z / spin, 3);
        }

        /// <summary>What turns about its own middle keeps the scene's substep: a propeller at 4000 rad/s, a wheel.</summary>
        [Fact]
        public void APropellerKeepsTheScenesSubstep()
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero, MultiRate = true };
            var frame = s.AddBody(SceneBody.Box("frame", new Vec3(0.05, 0.05, 0.01), 0.03, Vec3.Zero, "PLA"));
            var blade = s.AddBody(SceneBody.Box("blade", new Vec3(0.05, 0.006, 0.001), 1e-3, new Vec3(0, 0, 0.01), "PLA"));
            var other = s.AddBody(SceneBody.Box("other", new Vec3(0.01, 0.01, 0.01), 1e-3, new Vec3(1, 0, 0), "PLA"));   // (an island of its own, so that a finer one would show)
            s.AddJoint(JointKind.Hinge, frame, blade, new Vec3(0, 0, 0.008), Vec3.UnitZ, "shaft");
            blade.AngularVelocity = Vec3.UnitZ * 4000;
            s.Step(1e-3);
            Assert.Equal(1, s.MultiRateFactor);
            Assert.Equal(double.PositiveInfinity, blade.TurnLimit);
            Assert.False(other.IsStatic);
        }
    }
}
