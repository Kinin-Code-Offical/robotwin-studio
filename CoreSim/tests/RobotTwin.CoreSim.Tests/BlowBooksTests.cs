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
