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
    /// [darbe-defteri] A blow's books, step by step: what the bodies' motion loses is what their contacts warm by, to the rounding, whatever spins, rubs or
    /// breaks; their momentum and angular momentum are what they were.
    /// </summary>
    public class BlowBooksTests
    {
        private readonly ITestOutputHelper _out;

        public BlowBooksTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Build(WorldDocument w)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        private static WorldDocument Space(double gravity = 0)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            return w;
        }

        [Theory]
        [InlineData("balls", "ÇELİK", "ALÜMİNYUM", 2.0)]
        [InlineData("balls", "PLA", "PLA", 2.0)]
        [InlineData("boxes", "ÇELİK", "ALÜMİNYUM", 3.0)]
        [InlineData("boxes", "AHŞAP", "PLA", 3.0)]
        [InlineData("strip", "ÇELİK", "ALÜMİNYUM", 12.0)]
        [InlineData("strip", "ÇELİK", "CAM", 15.0)]
        public void WhatTheMotionLosesWarmsTheContacts(string kind, string one, string two, double speed)
        {
            // in empty space, struck off the middle: two balls; two boxes that spin already; a ball on a thin strip, which spins at 970 rad/s or breaks
            var w = Space();
            WorldObject a, b;
            if (kind == "balls")
            {
                a = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = -0.05, Z = 10 }, one);
                b = w.AddBody("sphere", 0.06, 0.06, 0.06, new WorldPose { X = 0.02, Z = 10 }, two);
            }
            else if (kind == "boxes")
            {
                a = w.AddBody("box", 0.06, 0.04, 0.03, new WorldPose { X = -0.1, Y = 0.02, Z = 10.013 }, one);
                b = w.AddBody("box", 0.08, 0.08, 0.05, new WorldPose { X = 0.02, Z = 10 }, two);
            }
            else
            {
                a = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = -0.05, Y = 0.02, Z = 10.004 }, one);
                b = w.AddBody("box", 0.004, 0.3, 0.03, new WorldPose { Z = 10 }, two);
            }

            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = a.Id, Kind = TimedLoadKind.Velocity, X = speed, Start = 0 } };
            if (kind == "boxes")
            {
                w.Loads.Add(new TimedLoad { Id = "L2", Target = a.Id, Kind = TimedLoadKind.Spin, X = 4, Y = 11, Z = -7, Start = 0 });
                w.Loads.Add(new TimedLoad { Id = "L3", Target = b.Id, Kind = TimedLoadKind.Spin, X = -3, Y = 2, Z = 6, Start = 0 });
            }

            var p = Build(w);
            (Vec3 P, Vec3 L) Sum()
            {
                Vec3 m = Vec3.Zero, l = Vec3.Zero;
                foreach (var x in p.Scene.Bodies.Where(x => !x.IsStatic))
                {
                    m += x.LinearMomentum;
                    l += (x.Position - new Vec3(0, 0, 10)).Cross(x.LinearMomentum) + x.SpinMomentum;
                }

                return (m, l);
            }

            p.Advance(2e-3, null);
            var before = Sum();
            double began = p.Scene.KineticEnergy(), heat = p.Scene.ContactHeatTotal, worst = 0, most = 0;
            while (p.Scene.Time < 0.1)
            {
                double e0 = p.Scene.KineticEnergy(), q0 = p.Scene.ContactHeatTotal;
                p.Advance(p.Step, null);
                double lost = e0 - p.Scene.KineticEnergy(), warmed = p.Scene.ContactHeatTotal - q0;
                worst = Math.Max(worst, Math.Abs(lost - warmed));
                most = Math.Max(most, -lost);
            }

            var after = Sum();
            double moves = (after.P - before.P).Length / before.P.Length, turns = (after.L - before.L).Length / (before.P.Length * 0.03);
            _out.WriteLine($"{kind} {one} on {two} at {speed} m/s: {began * 1000:F1} mJ → {p.Scene.KineticEnergy() * 1000:F1}, heat {(p.Scene.ContactHeatTotal - heat) * 1000:F1}, {p.Breaks.Count} breaks; the worst step {worst * 1e6:E1} µJ off; momentum {moves:E1}, angular momentum {turns:E1} off");
            Assert.InRange(began - p.Scene.KineticEnergy(), 0.05 * began * (kind == "strip" ? 0.2 : 1), began);
            Assert.InRange(worst, 0, 1e-8 * began);
            Assert.InRange(most, 0, 1e-9 * began);   // no step gives them any
            Assert.InRange(moves, 0, 1e-12);
            Assert.InRange(turns, 0, 1e-8);
            if (two != "CAM") return;
            Assert.InRange(p.Breaks.Count, 2, 100);
            ValidationRecord.Row("mom.blow-break", began - p.Scene.KineticEnergy(), p.Scene.ContactHeatTotal - heat, "J", 4, 2);
        }

        [Fact]
        public void WhereverTheBlowThatBreaksItLandsItIsBooked()
        {
            // [darbe-defteri-3ms] the same strip of glass, struck a few nanometres higher or lower: it breaks otherwise every time, and its splinters meet spinning at thousands of rad/s.
            // What held a splinter's corner on its way gave a push nobody booked, and one step of every third such blow was up to 0.18 mJ off
            var off = new double[16];
            System.Threading.Tasks.Parallel.For(0, off.Length, k =>
            {
                var w = Space();
                var a = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = -0.05, Y = 0.02 + 1e-8 * (k - 8), Z = 10.004 }, "ÇELİK");
                w.AddBody("box", 0.004, 0.3, 0.03, new WorldPose { Z = 10 }, "CAM");
                w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = a.Id, Kind = TimedLoadKind.Velocity, X = 15, Start = 0 } };
                var p = Build(w);
                p.Advance(2e-3, null);
                off[k] = WorstOff(p, 0.03) / p.Scene.KineticEnergy();
            });
            _out.WriteLine(string.Join(" ", off.Select(x => x.ToString("E1"))));
            Assert.All(off, x => Assert.InRange(x, 0, 1e-10));
        }

        [Fact]
        public void WhatMeetsSpinningIsBooked()
        {
            // two blocks in empty space, each spinning any way at up to 1500 rad/s, come together at up to 3 m/s: a corner turns in before anything has touched, and is held on its way.
            // Until something does touch, that leaves them the energy they have
            var rnd = new Random(24);
            double worst = 0, flight = 0;
            int touched = 0;
            for (int k = 0; k < 60; k++)
            {
                double Any(double most) => most * (2 * rnd.NextDouble() - 1);
                var w = Space();
                var a = w.AddBody("box", 0.04, 0.02, 0.01, new WorldPose { X = -0.03, Y = Any(0.01), Z = 10 + Any(0.01), Roll = Any(180), Pitch = Any(80), Yaw = Any(180) }, "ÇELİK");
                var b = w.AddBody("box", 0.03, 0.03, 0.02, new WorldPose { X = 0.03, Z = 10, Roll = Any(180), Pitch = Any(80), Yaw = Any(180) }, "ALÜMİNYUM");
                w.Loads = new List<TimedLoad>
                {
                    new TimedLoad { Id = "L1", Target = a.Id, Kind = TimedLoadKind.Velocity, X = 1 + 2 * rnd.NextDouble(), Start = 0 },
                    new TimedLoad { Id = "L2", Target = a.Id, Kind = TimedLoadKind.Spin, X = Any(850), Y = Any(850), Z = Any(850), Start = 0 },
                    new TimedLoad { Id = "L3", Target = b.Id, Kind = TimedLoadKind.Spin, X = Any(850), Y = Any(850), Z = Any(850), Start = 0 },
                };
                var p = Build(w);
                p.Advance(1e-3, null);
                p.Scene.KeepStepContacts = true;
                double began = p.Scene.KineticEnergy(), e = began;
                var met = new List<ContactSample>();
                while (met.Count == 0 && p.Scene.Time < 0.05)
                {
                    flight = Math.Max(flight, Math.Abs(p.Scene.KineticEnergy() - e) / began);
                    e = p.Scene.KineticEnergy();
                    worst = Math.Max(worst, WorstOff(p, p.Scene.Time + 0.5 * p.Step) / began);
                    p.Scene.CopyStepContacts(met);
                }

                if (met.Count > 0) touched++;
                worst = Math.Max(worst, WorstOff(p, 0.05) / began);
            }

            _out.WriteLine($"{touched} of 60 met; the worst step {worst:E1} of what they had off; before anything touched {flight:E1}");
            Assert.InRange(touched, 30, 60);
            Assert.InRange(worst, 0, 1e-10);
            Assert.InRange(flight, 0, 1e-10);
        }

        /// <summary>
        /// [tutucu-defteri] A steel block held at 8 m/s goes through five to twelve small pieces of glass in a row: what holds it gives what the motion and the contacts got. A face rubs about
        /// the middle of its load, which moves on as the blow is worked out, and the couple that goes with it was left out where its rounds were followed on: up to 7 µJ of 16 J in 80 rows of 200.
        /// </summary>
        [Fact]
        public void WhatHoldsAPartThroughABlowIsBooked()
        {
            var worst = new List<(double Off, int Seed)>();
            foreach (int seed in Enumerable.Range(0, 20).Concat(new[] { 25, 47, 122, 135 }))
            {
                var rnd = new Random(seed);
                var w = Space();
                w.Environment.Fracture = false;
                var hit = w.AddBody("box", 0.04, 0.03, 0.05, new WorldPose { X = -0.05, Y = 0.004, Z = 9.99 }, "ÇELİK");
                for (double y = -0.05; y < 0.05;)
                {
                    double l = 0.004 + 0.03 * rnd.NextDouble();
                    w.AddBody("box", 0.004, l, 0.03, new WorldPose { Y = y + l / 2, Z = 10 }, "CAM");
                    y += l + 1e-3 * rnd.NextDouble();
                }

                w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = hit.Id, Kind = TimedLoadKind.Velocity, X = 8, Start = 0, Duration = 0.05 } };
                var p = Build(w);
                for (int i = 0; i < 30; i++) p.Advance(p.Step, null);
                double given = p.Energy.Sites.Where(s => s.To == EnergyAccount.Mechanical || s.From == EnergyAccount.Mechanical).Sum(s => s.To == EnergyAccount.Mechanical ? s.Joules : -s.Joules);
                Assert.True(given > 10, "nothing was struck");
                worst.Add((Math.Abs(given - p.Scene.KineticEnergy() - p.Scene.ContactHeatTotal) / given, seed));
            }

            foreach (var x in worst.OrderByDescending(x => x.Off).Take(4)) _out.WriteLine($"{x.Off:E1} of what was given, seed {x.Seed}");
            Assert.InRange(worst.Max(x => x.Off), 0, 1e-11);
        }

        /// <summary>By how much (J) the worst step's loss differs from what its contacts booked.</summary>
        private static double WorstOff(WorldPhysics p, double until)
        {
            double worst = 0;
            while (p.Scene.Time < until)
            {
                double e0 = p.Scene.KineticEnergy(), q0 = p.Scene.ContactHeatTotal;
                p.Advance(p.Step, null);
                worst = Math.Max(worst, Math.Abs(e0 - p.Scene.KineticEnergy() - (p.Scene.ContactHeatTotal - q0)));
            }

            return worst;
        }

        [Theory]
        [InlineData("ALÜMİNYUM", 0)]
        [InlineData("PLA", 1)]
        public void AFallOnAClampedBarIsBooked(string material, int breaks)
        {
            // half a kilo from 0.68 m on the tip of a clamped bar, which bends, and breaks where it stretches no further (the PLA one from 0.64 m up);
            // then it lies on the floor
            const double from = 1.10;
            var w = Space(9.81);
            var block = w.AddBody("box", 0.05, 0.05, 0.4, new WorldPose { X = -0.025 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", 0.15, 0.02, 0.005, new WorldPose { X = 0.075, Z = 0.395 }, material);
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 0.4 });
            w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.12, Z = from }, "ÇELİK");
            var p = Build(w);
            while (p.Scene.Time < 1.5 - 1e-9) p.Advance(p.Step, null);
            while (Math.Abs(p.Scene.Time / WorldPhysics.ThermalStep - Math.Round(p.Scene.Time / WorldPhysics.ThermalStep)) > 0.01) p.Advance(p.Step, null);
            var books = p.EnergyBalance().First(x => x.Account == EnergyAccount.Mechanical);
            double fell = 0.04 * 0.04 * 0.04 * 7850 * 9.81 * from;
            _out.WriteLine($"{material}: {p.Bends.Count} bends, {p.Breaks.Count} breaks; {books.Unaccounted * 1000:F2} mJ unbooked of {books.Out * 1000:F0} (the fall's {fell * 1000:F0})");
            if (breaks > 0) ValidationRecord.Row("mom.blow-bend", books.Out - books.In - books.Unaccounted, books.Out - books.In, "J", 3, 2);
            // and the momentum each source gave them, the step of the break that was taken back and the pieces' own with it
            var m = p.MomentumBalance();
            double most = m.TotalLinear, turned = m.UnaccountedAngular.Length;
            _out.WriteLine($"momentum unbooked {m.UnaccountedLinear.Length / most:E1} of {most:F2} N·s, angular {turned:E1} N·m·s; " + string.Join(", ", m.Sources.Select(x => $"{x.Source} {x.Linear.Length:F3}")));
            Assert.InRange(m.UnaccountedLinear.Length / most, 0, 1e-5);
            Assert.InRange(turned / most, 0, 1e-3);
            Assert.NotEmpty(p.Bends);
            Assert.Equal(breaks, p.Breaks.Count);
            Assert.InRange(Math.Abs(books.Unaccounted), 0, 0.003 * fell);
        }
    }
}
