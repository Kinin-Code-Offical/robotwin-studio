using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuk-cizelgesi] Forces, torques, blows, speeds and accelerations at their times, each against the answer Newton gives for
    /// it: an impulse is a change of momentum however short, one at a bar's end turns it by I⁻¹·(r × J), a launch flies
    /// v²·sin 2θ/g, a held speed follows its shape and pushes as m·a needs, and the books have all its work.
    /// </summary>
    public class TimedLoadsTests
    {
        private readonly ITestOutputHelper _out;

        public TimedLoadsTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Space(double gravity = 0)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            return w;
        }

        private static WorldObject Box(WorldDocument w, double kg, double x = 0, double y = 0, double z = 1, double lx = 0.1, double ly = 0.1, double lz = 0.1)
        {
            var o = w.AddBody("box", lx, ly, lz, new WorldPose { X = x, Y = y, Z = z }, "ÇELİK");
            o.MassKg = kg;
            return o;
        }

        private static TimedLoad Put(WorldDocument w, WorldObject o, TimedLoadKind kind, Vec3 vector, double start, double duration = 0)
        {
            var l = new TimedLoad { Id = w.NextId("L"), Target = o.Id, Kind = kind, Vector = vector, Start = start, Duration = duration };
            (w.Loads ??= new List<TimedLoad>()).Add(l);
            return l;
        }

        private static WorldPhysics Run(WorldDocument w, double seconds, Action<WorldPhysics>? each = null, bool air = false)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            if (!air) p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            for (int i = 0, n = (int)Math.Round(seconds / p.Step); i < n; i++)
            {
                p.Advance(p.Step, null);
                each?.Invoke(p);
            }

            return p;
        }

        private static SceneBody Of(WorldPhysics p, WorldObject o) => p.Scene.Bodies.First(b => b.Tag == o);

        private (double In, double Short) Books(WorldPhysics p)
        {
            var m = p.EnergyBalance().Single(a => a.Account == EnergyAccount.Mechanical);
            _out.WriteLine($"books: in {m.In:G5} J, short {m.Unaccounted:G3} J");
            return (m.In, m.Unaccounted);
        }

        [Fact]
        public void ABlowIsAChangeOfMomentum()
        {
            var w = Space();
            var a = Box(w, 1);
            Put(w, a, TimedLoadKind.Impulse, new Vec3(2, 0, 0), 0.1);
            var p = Run(w, 0.3);
            Assert.Equal(2, Of(p, a).Velocity.X, 6);
            var (gave, left) = Books(p);
            Assert.Equal(2, gave, 4);   // ½·1·2²
            Assert.InRange(Math.Abs(left), 0, 1e-6);
            Assert.Contains(p.Energy.Sites, s => s.Site == "zamanlı yük" && Math.Abs(s.Joules - 2) < 1e-4);
        }

        [Fact]
        public void APushAndTheSameBlowSqueezedIntoAQuarterMillisecondGiveTheSameSpeed()
        {
            foreach (var (force, duration) in new[] { (10.0, 0.5), (20000.0, 0.00025) })
            {
                var w = Space();
                var a = Box(w, 2);
                Put(w, a, TimedLoadKind.Force, new Vec3(force, 0, 0), 0.1003, duration);
                var p = Run(w, 1);
                Assert.Equal(2.5, Of(p, a).Velocity.X, 6);
            }

            // whatever shape the blow has, and wherever between two steps it falls
            foreach (var shape in new[] { TimedLoadShape.Constant, TimedLoadShape.HalfSine })
            {
                var w = Space();
                var a = Box(w, 2);
                var l = Put(w, a, TimedLoadKind.Impulse, new Vec3(5, 0, 0), 0.12345, 0.0137);
                l.Shape = shape;
                l.Rise = 0.004;
                var p = Run(w, 0.5);
                Assert.Equal(2.5, Of(p, a).Velocity.X, 6);
            }
        }

        [Fact]
        public void ABlowAtABarsEndTurnsItToo()
        {
            var w = Space();
            var bar = Box(w, 0.8, lx: 0.4, ly: 0.02, lz: 0.02);
            var l = Put(w, bar, TimedLoadKind.Impulse, new Vec3(0, 0.6, 0), 0.05);
            l.At = new[] { 0.2, 0, 0.01 };   // its end, at its middle's height
            var p = Run(w, 0.052);
            var b = Of(p, bar);
            double i = 0.8 * (0.4 * 0.4 + 0.02 * 0.02) / 12;
            _out.WriteLine($"v {b.Velocity.Y:F5} m/s of {0.6 / 0.8:F5}; w {b.AngularVelocity.Z:F4} rad/s of {0.2 * 0.6 / i:F4}");
            Assert.Equal(0.6 / 0.8, b.Velocity.Y, 4);
            Assert.InRange(b.AngularVelocity.Z / (0.2 * 0.6 / i), 0.9995, 1.0005);
        }

        [Fact]
        public void ALaunchFliesItsRange()
        {
            const double v = 12, angle = 30 * Math.PI / 180;
            var w = Space(9.80665);
            var a = Box(w, 0.5, z: 0, lx: 0.02, ly: 0.02, lz: 0.02);
            Put(w, a, TimedLoadKind.Velocity, new Vec3(v * Math.Cos(angle), 0, v * Math.Sin(angle)), 0.2);
            double range = 0;
            Run(w, 2, p =>
            {
                // where it would come back to the height it left, from its last moment in the air
                var b = Of(p, a);
                double left = (0.01 - b.Position.Z) / b.Velocity.Z;
                if (p.Scene.Time > 0.4 && b.Velocity.Z < -5 && left < 0.02) range = b.Position.X + b.Velocity.X * left;
            });
            double expected = v * v * Math.Sin(2 * angle) / 9.80665;
            _out.WriteLine($"range {range:F3} m of {expected:F3}");
            Assert.InRange(range / expected, 0.998, 1.002);
        }

        [Fact]
        public void AHeldSpeedFollowsItsShapeAndPushesAsItMust()
        {
            // up to 0.6 m/s at 1.5 m/s² in 0.4 s, half a second steady, down again: 2 kg takes 3 N, nothing, −3 N
            var w = Space();
            var a = Box(w, 2);
            var l = Put(w, a, TimedLoadKind.Velocity, new Vec3(0.6, 0, 0), 0.1, 1.3);
            l.Rise = l.Fall = 0.4;
            double worst = 0, speeding = 0, steady = 0;
            var p = Run(w, 1.6, q =>
            {
                double t = q.Scene.Time - 0.1;
                double x = t <= 0 ? 0 : t < 0.4 ? 0.75 * t * t : t < 0.9 ? 0.12 + 0.6 * (t - 0.4) : t < 1.3 ? 0.42 + 0.6 * (t - 0.9) - 0.75 * (t - 0.9) * (t - 0.9) : 0.54;
                worst = Math.Max(worst, Math.Abs(Of(q, a).Position.X - x));
                if (Math.Abs(t - 0.2) < 1e-6) speeding = q.TimedLoadNow(l.Id)!.Value.Force.X;
                if (Math.Abs(t - 0.6) < 1e-6) steady = q.TimedLoadNow(l.Id)!.Value.Force.X;
            });
            _out.WriteLine($"off its place by {worst * 1e6:F1} µm; pushes {speeding:F4} N, {steady:F4} N");
            Assert.InRange(worst, 0, 1e-4);
            Assert.Equal(3, speeding, 2);
            Assert.Equal(0, steady, 2);
            Assert.InRange(Math.Abs(Books(p).Short), 0, 1e-4);
        }

        [Fact]
        public void AHeldSpeedCarriesWhatHangsOnItAndLeavesTheOtherWaysFree()
        {
            // pushed along x at 1 m/s it still falls; lifted at 0.2 m/s it takes its weight
            var w = Space(9.80665);
            var a = Box(w, 1.5, z: 20);
            Put(w, a, TimedLoadKind.Velocity, new Vec3(1, 0, 0), 0, 1);
            var b = Box(w, 1.5, x: 2, z: 5);
            var up = Put(w, b, TimedLoadKind.Velocity, new Vec3(0, 0, 0.2), 0, 1);
            double lift = 0;
            var p = Run(w, 0.8, q => lift = q.TimedLoadNow(up.Id)!.Value.Force.Z);
            Assert.Equal(0.8, Of(p, a).Position.X, 3);
            Assert.Equal(-9.80665 * 0.8, Of(p, a).Velocity.Z, 2);
            Assert.Equal(5 + 0.05 + 0.16, Of(p, b).Position.Z, 4);
            Assert.Equal(1.5 * 9.80665, lift, 3);
        }

        [Fact]
        public void ASpeedHasAHandsStrength()
        {
            // at most 2 N: a 4 kg box asked for 5 m/s gets 0.5 m/s² and no more, and goes no faster afterwards to catch up
            var w = Space();
            var a = Box(w, 4);
            var l = Put(w, a, TimedLoadKind.Velocity, new Vec3(1, 0, 0), 0, 4);
            l.Limit = 2;
            double fastest = 0;
            var p = Run(w, 1, q => fastest = Math.Max(fastest, Of(q, a).Velocity.X));
            Assert.Equal(0.5, Of(p, a).Velocity.X, 3);
            p = Run(w, 3, q => fastest = Math.Max(fastest, Of(q, a).Velocity.X));
            Assert.Equal(1, Of(p, a).Velocity.X, 4);
            Assert.InRange(fastest, 0.99, 1.001);
        }

        [Fact]
        public void ATurningSpeedIsGivenAndHeld()
        {
            var w = Space();
            var a = Box(w, 1);
            Put(w, a, TimedLoadKind.Spin, new Vec3(0, 0, 10), 0.1);
            var b = Box(w, 1, x: 1);
            var held = Put(w, b, TimedLoadKind.Spin, new Vec3(0, 0, 6), 0.1, 0.5);
            held.Rise = 0.2;
            double torque = 0;
            var p = Run(w, 0.6, q =>
            {
                if (Math.Abs(q.Scene.Time - 0.2) < 1e-6) torque = q.TimedLoadNow(held.Id)!.Value.Torque.Z;
            });
            double i = 1 * 2 * 0.01 / 12;
            Assert.InRange(Of(p, a).AngularVelocity.Z, 9.98, 10);   // half a second in the room's still air
            Assert.Equal(6, Of(p, b).AngularVelocity.Z, 4);
            Assert.InRange(torque / (i * 30), 0.99, 1.01);   // 6 rad/s in 0.2 s
        }

        [Fact]
        public void ATorqueTurnsAndAWaveComesBack()
        {
            var w = Space();
            var a = Box(w, 1);
            Put(w, a, TimedLoadKind.Torque, new Vec3(0, 0, 0.02), 0, 0.5);
            var b = Box(w, 1, x: 1);
            var wave = Put(w, b, TimedLoadKind.Force, new Vec3(4, 0, 0), 0, 1);
            wave.Shape = TimedLoadShape.Sine;
            wave.Frequency = 5;
            var p = Run(w, 1);
            double i = 1 * 2 * 0.01 / 12;
            Assert.InRange(Of(p, a).AngularVelocity.Z / (0.02 * 0.5 / i), 0.999, 1);   // the room's air slows a spin a little
            // five whole waves leave no speed, and F/(m·ω)·t of way
            Assert.Equal(0, Of(p, b).Velocity.X, 6);
            Assert.InRange((Of(p, b).Position.X - 1) / (4 / (2 * Math.PI * 5)), 0.999, 1.001);
        }

        [Fact]
        public void AnAccelerationIsAFieldsAndARepeatedPushCountsItsTimes()
        {
            var w = Space();
            var a = Box(w, 3);
            Put(w, a, TimedLoadKind.Acceleration, new Vec3(0, 2, 0), 0, 0.5);
            var b = Box(w, 2, x: 1);
            var l = Put(w, b, TimedLoadKind.Force, new Vec3(10, 0, 0), 0.05, 0.02);
            l.Repeat = 7;
            l.Every = 0.1;
            var said = new List<PhysicsEvent>();
            var p = Run(w, 1, q => said.AddRange(q.Scene.DrainEvents()));
            Assert.Equal(1, Of(p, a).Velocity.Y, 6);
            Assert.Equal(7 * 10 * 0.02 / 2, Of(p, b).Velocity.X, 6);
            Assert.Equal(1, said.Count(e => e.Code == EventCodes.LoadStarted && e.Source == b.Id));
            Assert.Equal(1, said.Count(e => e.Code == EventCodes.LoadEnded && e.Source == b.Id));
        }

        [Fact]
        public void AWholeMachineIsThrownTogetherAndAPartMovesInIt()
        {
            // a chassis with two wheels on hinges: thrown whole, every part has the speed; its wheel turned at a speed, it turns
            var w = Space();
            var body = Box(w, 1, lx: 0.2);
            var wheels = new[] { -0.08, 0.08 }.Select(x =>
            {
                var o = w.AddBody("cylinder", 0.06, 0.06, 0.01, new WorldPose { X = x, Y = -0.07, Z = 1.02, Roll = 90 }, "PLA");
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = o.Id, ObjectB = body.Id, AnchorX = x, AnchorY = -0.06, AnchorZ = 1.02, AxisY = 1, AxisZ = 0 });
                return o;
            }).ToArray();
            var l = Put(w, body, TimedLoadKind.Velocity, new Vec3(3, 0, 1), 0.1);
            l.Whole = true;
            var turn = Put(w, wheels[0], TimedLoadKind.Spin, new Vec3(0, 20, 0), 0.3, 0.3);
            var p = Run(w, 0.25);
            foreach (var o in wheels.Append(body))
            {
                Assert.Equal(3, Of(p, o).Velocity.X, 3);
                Assert.Equal(1, Of(p, o).Velocity.Z, 3);
                Assert.InRange(Of(p, o).AngularVelocity.Length, 0, 1e-2);
            }

            p = Run(w, 0.5);
            Assert.Equal(20, Of(p, wheels[0]).AngularVelocity.Y, 2);
            Assert.True(Math.Abs(Of(p, body).AngularVelocity.Y) < 2);
            Assert.InRange(p.Scene.Joints.Max(j => (j.ChildBody.ToWorld(j.AnchorC) - j.ParentBody!.ToWorld(j.AnchorP)).Length), 0, 2e-5);
        }

        [Fact]
        public void ASleepingBoxWakesForIt()
        {
            var w = Space(9.80665);
            var a = Box(w, 1, z: 0);
            Put(w, a, TimedLoadKind.Force, new Vec3(30, 0, 0), 2, 0.1);
            bool slept = false;
            var p = Run(w, 2.1, q => slept |= q.Scene.IsSleeping(Of(q, a)) && q.Scene.Time < 2);
            Assert.True(slept);
            Assert.True(Of(p, a).Velocity.X > 1, $"{Of(p, a).Velocity.X}");
        }

        [Fact]
        public void TheSameWorldRunsTheSameAndAnEditWhileItRunsIsTakenUp()
        {
            var w = Space(9.80665);
            var a = Box(w, 1, z: 0);
            Put(w, a, TimedLoadKind.Force, new Vec3(20, 3, 0), 0.1, 0.3).At = new[] { 0.05, 0, 0.1 };
            Put(w, a, TimedLoadKind.Twist, new Vec3(0, 0, 0.02), 0.6);
            Vec3 Once() => Of(Run(w, 1.2), a).Position;
            var first = Once();
            Assert.Equal(first, Once());

            // added in a run from a moment: the same as if it had been there
            var empty = Space(9.80665);
            var b = Box(empty, 1, z: 0);
            bool put = false;
            var q = Run(empty, 1.2, p =>
            {
                if (put || p.Scene.Time < 0.0995) return;
                put = true;
                p.SetTimedLoads(w.Loads);
            });
            Assert.Equal(first, Of(q, b).Position);
        }

        [Fact]
        public void ItIsSavedAndGoesWithItsPart()
        {
            var w = Space();
            var a = Box(w, 1);
            var b = Box(w, 1, x: 1);
            var l = Put(w, a, TimedLoadKind.Force, new Vec3(1, 2, 3), 0.5, 2);
            l.At = new[] { 0.01, 0.02, 0.03 };
            l.Shape = TimedLoadShape.Sine;
            l.Frequency = 4;
            Put(w, b, TimedLoadKind.Velocity, new Vec3(1, 0, 0), 0.5);
            var back = WorldDocument.FromBytes(w.ToBytes());
            Assert.Equal(2, back.Loads!.Count);
            Assert.True(back.Loads[0].Same(l));
            WorldFragment.Take(back, new[] { a.Id }).PasteInto(back, new Vec3(0.5, 0, 0));
            Assert.Equal(3, back.Loads.Count);
            Assert.NotEqual(a.Id, back.Loads[2].Target);
            Assert.Equal(3, back.Loads.Select(x => x.Id).Distinct().Count());
            back.Remove(back.Find(a.Id)!);
            Assert.Equal(2, back.Loads.Count);
        }

        [Fact]
        public void ItsShapesAreTheirOwnIntegrals()
        {
            var l = new TimedLoad { Duration = 1, Rise = 0.2, Fall = 0.3 };
            Assert.Equal(0.75, l.ShapeSum(0, 1), 12);
            l.Shape = TimedLoadShape.HalfSine;
            l.Rise = l.Fall = 0;
            Assert.Equal(2 / Math.PI, l.ShapeSum(0, 1), 8);
            l.Shape = TimedLoadShape.Square;
            l.Frequency = 2.5;
            Assert.Equal(0.2, l.ShapeSum(0, 1), 12);   // two and a half periods: the half one's own
            l.Shape = TimedLoadShape.Triangle;
            Assert.Equal(0.1, l.ShapeSum(0, 1), 12);
            double sum = 0;
            for (int i = 0; i < 1000; i++) sum += l.ShapeSum(i / 1000.0, (i + 1) / 1000.0);
            Assert.Equal(0.1, sum, 12);
        }
    }
}
