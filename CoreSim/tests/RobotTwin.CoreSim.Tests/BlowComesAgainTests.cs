using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirik-zaman] [geri-alinan-hiz] A blow that breaks a part is taken back and comes again on its pieces. It comes again in the same step: put back and left there, what broke lost
    /// a step's time for each piece that came off. A ball at 25 m/s stood still in the air for 7 ms while the strip before it broke eleven times, and what pushed it in that step was lost.
    /// </summary>
    public class BlowComesAgainTests
    {
        private readonly ITestOutputHelper _out;

        public BlowComesAgainTests(ITestOutputHelper output) => _out = output;

        /// <summary>A steel ball flies at a strip that floats in the air.</summary>
        private static (WorldPhysics P, SceneBody Ball) Flight(double from, double gravity, double speed, bool loaded)
        {
            var w = new WorldDocument();
            (w.Environment.Gravity, w.Environment.AmbientC, w.Environment.Fracture, w.Sdk.Aero.Drag) = (gravity, 20, true, false);
            var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = -from, Y = 0.02, Z = 10.004 }, "ÇELİK");
            w.AddBody("box", 0.004, 0.3, 0.03, new WorldPose { Z = 10 }, "PLA");
            if (loaded) w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = ball.Id, Kind = TimedLoadKind.Velocity, X = speed, Start = 0 } };
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            var body = p.Scene.Bodies.First(b => b.Tag == ball);
            if (!loaded) body.Velocity = new Vec3(speed, 0, 0);
            return (p, body);
        }

        private static Vec3 Momentum(PhysicsScene s) => s.Bodies.Where(b => !b.IsStatic).Aggregate(Vec3.Zero, (sum, b) => sum + b.Velocity * b.Mass);

        [Theory]
        [InlineData(0.05, 25)]
        [InlineData(0.03, 25)]
        [InlineData(0.04, 18)]
        [InlineData(0.04, 60)]
        public void WhatBreaksAPartGoesOnAsFastAsItMoves(double from, double speed)
        {
            var (p, ball) = Flight(from, 0, speed, false);
            double most = 0;
            for (int i = 0; i < 20; i++)
            {
                Vec3 at = ball.Position;
                double was = ball.Velocity.X;
                int broke = p.Breaks.Count;
                p.Advance(p.Step, null);
                double went = ball.Position.X - at.X, least = Math.Min(was, ball.Velocity.X) * p.Step;
                if (p.Breaks.Count > broke) _out.WriteLine($"{p.Scene.Time * 1e3:F0} ms: {p.Breaks.Count - broke} breaks, went {went * 1e3:F3} mm at {was:F2} -> {ball.Velocity.X:F2} m/s");
                most = Math.Max(most, least - went);
            }

            Assert.True(p.Breaks.Count > 0, "nothing broke");
            Assert.True(most < 1e-5, $"{most * 1e3:F2} mm behind its own speed");
        }

        [Fact]
        public void WhatPushesIntoABlowThatBreaksIsNotLost()
        {
            var (p, ball) = Flight(0.028, 0, 25, true);
            for (int i = 0; i < 12; i++) p.Advance(p.Step, null);
            var books = p.MomentumBalance();
            double all = books.NowLinear.X / ball.Mass, given = books.OutsideSites.Sum(s => s.Linear.X) / ball.Mass;
            _out.WriteLine($"{p.Breaks.Count} breaks, the ball at {ball.Velocity.X:F2} m/s, all of it {all:F4} m/s of the ball's, of {given:F4} it was given");
            Assert.True(p.Breaks.Count > 0, "nothing broke");
            Assert.True(all > 25 * (1 - 1e-9), $"{all:F4} m/s of the ball's");   // (more by what it was pushed on with as it struck)
            Assert.InRange(given, all * (1 - 1e-9), all * (1 + 1e-9));
            Assert.True(books.UnaccountedLinear.Length < 1e-9 * books.TotalLinear, $"{books.UnaccountedLinear} from nowhere");
        }

        private static WorldPhysics Space(WorldDocument w, bool fracture = true)
        {
            (w.Environment.Gravity, w.Environment.AmbientC, w.Environment.Fracture, w.Sdk.Aero.Drag) = (0, 20, fracture, false);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        /// <summary>How far what the loads gave the bodies is from their motion and their contacts' heat, and from their momentum (parts of the whole).</summary>
        private (double Energy, double Moves, double Sites) Books(WorldPhysics p, string what)
        {
            double given = p.Energy.Sites.Where(s => s.To == EnergyAccount.Mechanical || s.From == EnergyAccount.Mechanical).Sum(s => s.To == EnergyAccount.Mechanical ? s.Joules : -s.Joules);
            double has = p.Scene.KineticEnergy() + p.Scene.ContactHeatTotal;
            var m = p.MomentumBalance();
            var outside = m.Sources.First(s => s.Source == MomentumSource.Outside).Linear;
            var sites = m.OutsideSites.Aggregate(Vec3.Zero, (sum, s) => sum + s.Linear);
            _out.WriteLine($"{what}: {p.Breaks.Count} breaks by {p.Scene.Time * 1e3:F0} ms, {p.Scene.KineticEnergy():F4} J moving, {p.Scene.ContactHeatTotal:F4} J of heat, {given:F4} J given; momentum {Momentum(p.Scene)}, from outside {outside}, by its sites {sites}, {m.UnaccountedLinear.Length:E1} from nowhere");
            return (Math.Abs(given - has) / Math.Max(1e-9, has), m.UnaccountedLinear.Length / m.TotalLinear, (outside - sites).Length / m.TotalLinear);
        }

        /// <summary>[kirik-firlatma] A strip thrown at a block breaks on it in the very step that throws it: its pieces have the speed it was given. They stood still in the air, the throw lost.</summary>
        [Theory]
        [InlineData(6)]
        [InlineData(20)]
        [InlineData(45)]
        public void WhatBreaksAsItIsThrownWasThrown(double speed)
        {
            var w = new WorldDocument();
            var strip = w.AddBody("box", 0.004, 0.3, 0.03, new WorldPose { X = -0.004, Z = 10 }, "CAM");
            w.AddBody("box", 0.05, 0.03, 0.05, new WorldPose { X = 0.025, Y = 0.004, Z = 9.99 }, "ÇELİK");
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = strip.Id, Kind = TimedLoadKind.Velocity, X = speed, Start = 0 } };
            var p = Space(w);
            double mass = p.Scene.Bodies.First(b => b.Tag == strip).Mass;
            p.Advance(p.Step, null);
            int broke = p.Breaks.Count;
            for (int i = 0; i < 5; i++) p.Advance(p.Step, null);
            var off = Books(p, $"{speed} m/s, {broke} in the step that threw it");
            Assert.True(broke > 0, "nothing broke in the step that threw it");
            Assert.True(Momentum(p.Scene).X > mass * speed * (1 - 1e-9), $"{Momentum(p.Scene).X / mass:F2} m/s of the strip's");
            Assert.InRange(off.Energy, 0, 1e-9);
            Assert.InRange(off.Moves, 0, 1e-9);
            Assert.InRange(off.Sites, 0, 1e-9);
        }

        /// <summary>[kirik-firlatma] What is thrown so fast that it is past a block within one step strikes it all the same, wherever in the step it gets there.</summary>
        [Theory]
        [InlineData(100)]
        [InlineData(400)]
        public void WhatIsThrownFastDoesNotGoThroughWhatIsBeforeIt(double speed)
        {
            foreach (double from in new[] { 0.003, 0.02, 0.06 })
            {
                var w = new WorldDocument();
                var strip = w.AddBody("box", 0.004, 0.06, 0.03, new WorldPose { X = -0.002 - from, Z = 10 }, "ÇELİK");
                var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.025, Y = 0.004, Z = 9.99 }, "ÇELİK");
                w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = strip.Id, Kind = TimedLoadKind.Velocity, X = speed, Start = 0 } };
                var p = Space(w, false);
                for (int i = 0; i < 3; i++) p.Advance(p.Step, null);
                SceneBody a = p.Scene.Bodies.First(b => b.Tag == strip), b2 = p.Scene.Bodies.First(b => b.Tag == block);
                _out.WriteLine($"{speed} m/s from {from * 1e3} mm: the strip {a.Velocity.X:F2}, the block {b2.Velocity.X:F2} m/s, {(b2.Position.X - a.Position.X) * 1e3:F1} mm apart");
                Assert.True(b2.Position.X - a.Position.X > 0.02, "it went through");
                Assert.InRange((a.Velocity.X * a.Mass + b2.Velocity.X * b2.Mass) / (a.Mass * speed), 1 - 1e-9, 1 + 1e-9);
            }
        }

        /// <summary>[kirik-firlatma] A block held at its speed goes through a strip: what holds it works once in the step that comes again, not twice.</summary>
        [Theory]
        [InlineData(8)]
        [InlineData(25)]
        public void WhatIsHeldAtItsSpeedThroughABreakIsBookedOnce(double speed)
        {
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.04, 0.03, 0.05, new WorldPose { X = -0.05, Y = 0.004, Z = 9.99 }, "ÇELİK");
            w.AddBody("box", 0.004, 0.3, 0.03, new WorldPose { Z = 10 }, "CAM");
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = block.Id, Kind = TimedLoadKind.Velocity, X = speed, Start = 0, Duration = 0.05 } };
            var p = Space(w);
            while (p.Scene.Time < 0.03) p.Advance(p.Step, null);
            var off = Books(p, $"{speed} m/s");
            Assert.True(p.Breaks.Count > 0, "nothing broke");
            Assert.InRange(p.Scene.Bodies.First(b => b.Tag == block).Velocity.X, speed * (1 - 1e-6), speed * (1 + 1e-6));
            Assert.InRange(off.Energy, 0, 5e-6);   // (what holds a body into a blow is up to a millionth off with nothing broken too)
            Assert.InRange(off.Moves, 0, 1e-9);
            Assert.InRange(off.Sites, 0, 1e-9);
        }

        /// <summary>[kirik-firlatma] A strip pulled by hand off the block it is fixed to, and a bar turned faster and faster until it flies apart: the work of the step they break in is booked.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheStepASlowLoadBreaksItInIsBooked(bool pulled)
        {
            var w = new WorldDocument();
            var bar = w.AddBody("box", 0.1, 0.02, 0.003, new WorldPose { X = 0.05, Z = 10.01 }, "CAM");
            if (pulled)
            {
                var block = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = -0.05, Z = 9.96 }, "ÇELİK");
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorZ = 10.0115 });
            }
            else w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Spin, Z = 9000, Start = 0, Duration = 0.3, Rise = 0.3 } };
            var p = Space(w);
            if (pulled) Assert.True(p.BeginPull(bar.Id, new Vec3(0.095, 0, 10.01), 60));
            for (int i = 0; i < 300 && p.Breaks.Count == 0; i++)
            {
                if (pulled) p.MovePull(new Vec3(0.095, 0, 10.01 - 5e-3 * i));
                p.Advance(p.Step, null);
            }

            Assert.True(p.Breaks.Count > 0, "nothing broke");
            for (int i = 0; i < 3; i++) p.Advance(p.Step, null);
            var off = Books(p, pulled ? "pulled off" : "turned apart");
            if (!pulled) Assert.InRange(p.Scene.Bodies.Max(b => b.AngularVelocity.Length), 0, 9000 * p.Scene.Time / 0.3 * (1 + 1e-6));   // (none faster than it is held at)
            Assert.InRange(off.Energy, 0, 1e-8);
            var m = p.MomentumBalance();
            var given = m.OutsideSites.Aggregate(Vec3.Zero, (sum, s) => sum + s.Angular);
            Assert.InRange((m.Sources.First(s => s.Source == MomentumSource.Outside).Angular - given).Length / given.Length, 0, 1e-8);
            Assert.InRange(m.UnaccountedAngular.Length / given.Length, 0, 1e-8);
        }

        /// <summary>A magnet flies through a strip, past another one: the two have pulled each other alike in that step too, though it came again for one of them only.</summary>
        [Theory]
        [InlineData(0.026, 0.03)]
        [InlineData(0.03, 0.035)]
        [InlineData(0.035, 0.03)]
        public void TwoMagnetsPullEachOtherAlikeThoughOneBreaksThrough(double from, double beside)
        {
            var w = new WorldDocument();
            (w.Environment.Gravity, w.Environment.AmbientC, w.Environment.Fracture, w.Sdk.Aero.Drag) = (0, 20, true, false);
            var flies = w.AddBody("cylinder", 0.02, 0.02, 0.02, new WorldPose { X = -from, Y = 0.02, Z = 10.004 }, "steel");
            var other = w.AddBody("cylinder", 0.02, 0.02, 0.02, new WorldPose { X = -0.014, Y = 0.02 + beside, Z = 10.004 }, "steel");
            flies.Parameters["magnet"] = other.Parameters["magnet"] = "N42";
            w.AddBody("box", 0.004, 0.3, 0.03, new WorldPose { Z = 10 }, "PLA");
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var x in p.Scene.Bodies) x.LinearDrag = x.AngularDrag = 0;
            p.Scene.Bodies.First(x => x.Tag == flies).Velocity = new Vec3(25, 0, 0);
            Vec3 start = Momentum(p.Scene);
            double worst = 0, energy = p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.KineticEnergy);
            for (int k = 0; k < 4; k++)
            {
                int broke = p.Breaks.Count;
                p.Advance(p.Step, null);
                var now = p.MomentumBalance();
                double off = (Momentum(p.Scene) - start).Length;
                double given = p.Energy.Sites.Where(s => s.Site == "mıknatıs").Sum(s => s.To == EnergyAccount.Mechanical ? s.Joules : -s.Joules);
                _out.WriteLine($"{p.Breaks.Count - broke} breaks, off by {off * 1e3:F4} mN s of {start.Length:F2} N s; from outside {now.Sources.First(s => s.Source == MomentumSource.Outside).Linear.Length * 1e3:F4}, from the ground {now.Sources.First(s => s.Source == MomentumSource.Ground).Linear.Length * 1e3:F4} mN s; the magnets gave {given * 1e3:F3} mJ");
                worst = Math.Max(worst, off);
            }

            Assert.True(p.Breaks.Count > 0, "nothing broke");
            Assert.True(worst < 1e-9 * start.Length, $"{worst * 1e3:F4} mN s from nowhere");
        }

        [Fact]
        public void WhatFallsAsItBreaksHasFallenAllTheWhile()
        {
            var (p, _) = Flight(0.05, 9.81, 25, false);
            double mass = p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass), from = Momentum(p.Scene).Z;
            for (int i = 0; i < 20; i++) p.Advance(p.Step, null);
            double fell = (Momentum(p.Scene).Z - from) / mass, due = -9.81 * p.Scene.Time;
            _out.WriteLine($"{p.Breaks.Count} breaks, falls at {fell:F6} m/s, due {due:F6}");
            Assert.True(p.Breaks.Count > 0, "nothing broke");
            Assert.InRange(fell, due - 1e-9, due + 1e-9);
        }
    }
}
