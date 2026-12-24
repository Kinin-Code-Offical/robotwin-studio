using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [contact-heat] What friction and impacts take out of the motion warms the surfaces (from the test session's coupling
    /// survey: a dragged box's or a braked wheel's work, and a collision's loss, went nowhere). A box sliding to a stop turns
    /// its kinetic energy into heat, a bounce ½·m·v²·(1 − e²), a box at rest none; in a world the two surfaces share it by
    /// their effusivities √(kρc).
    /// </summary>
    public class ContactHeatTests
    {
        private readonly ITestOutputHelper _out;

        public ContactHeatTests(ITestOutputHelper output) => _out = output;

        private static PhysicsScene Scene(string floor) =>
            new PhysicsScene { GroundMaterial = floor, AirDensity = 0, ContactHeatShare = (a, b) => 1.0 };

        /// <summary>[d21-1b] The contact-heat row: four tests, one part each (theory, simulation, relative error), joined by "; ".</summary>
        private static void Heat(int part, ValidationRecord.Cell theory, ValidationRecord.Cell sim, ValidationRecord.Cell rel) =>
            ValidationRecord.Gather("mech.contact-heat", part, 4, (theory, sim, rel), r =>
            {
                ValidationRecord.Cell Join(Func<(ValidationRecord.Cell T, ValidationRecord.Cell S, ValidationRecord.Cell R), ValidationRecord.Cell> f) =>
                    ValidationRecord.Cell.Of(string.Join("; ", r.Select(x => f(x).Text)), string.Join("; ", r.Select(x => f(x).English ?? f(x).Text)));
                ValidationRecord.Cells("mech.contact-heat", Join(x => x.T), Join(x => x.S), ValidationRecord.Cell.Of("—"), Join(x => x.R));
            });

        [Fact]
        public void ABoxSlidingToAStopTurnsItsMotionIntoHeat()
        {
            var s = Scene("concrete");
            var b = s.AddBody(SceneBody.Box("box", new Vec3(0.1, 0.1, 0.04), 1.0, new Vec3(0, 0, 0.0198), "steel"));
            for (int i = 0; i < 200; i++) s.Step(5e-4);   // settle
            double before = s.ContactHeatTotal;
            b.Velocity = new Vec3(3, 0, 0);
            for (int i = 0; i < 4000; i++) s.Step(5e-4);
            double heat = s.ContactHeatTotal - before, ke = 0.5 * 1.0 * 9;
            _out.WriteLine($"slid {b.Position.X:F3} m and stopped ({b.Velocity.Length:E1} m/s): heat {heat:F4} J for ½mv² {ke:F4} J");
            Heat(0, ValidationRecord.Text("{0} J", "{0} J", ValidationRecord.Num(ke, "0.0000")), ValidationRecord.Text("{0} J", "{0} J", ValidationRecord.Num(heat, "0.0000")),
                ValidationRecord.Text("{0} %", "{0} %", ValidationRecord.Num((heat / ke - 1) * 100, "+0.00")));   // [d21-1b]
            Assert.True(b.Velocity.Length < 1e-3);
            Assert.InRange(heat, 0.98 * ke, 1.02 * ke);
        }

        [Fact]
        public void ABounceLosesHalfMvSquaredTimesOneMinusESquared()
        {
            var s = Scene("concrete");
            var ball = s.AddBody(SceneBody.Sphere("ball", 0.01, 0.033, new Vec3(0, 0, 0.51), "steel"));
            double impact = 0, heat = 0;
            for (int i = 0; i < 6000; i++)
            {
                double vz = ball.Velocity.Z;
                s.Step(1e-4);
                if (vz < -1 && ball.Velocity.Z > 0.1)
                {
                    impact = -vz;
                    heat = s.ContactHeatTotal;
                    break;
                }
            }

            double e = Materials.Pair("steel", "concrete").Restitution, expected = 0.5 * 0.033 * impact * impact * (1 - e * e);
            _out.WriteLine($"steel ball on concrete at {impact:F3} m/s (e {e:F3}): heat {heat * 1000:F3} mJ for ½mv²(1 − e²) {expected * 1000:F3} mJ");
            Heat(1, ValidationRecord.Text("{0} mJ", "{0} mJ", ValidationRecord.Num(expected * 1000, "0.000")), ValidationRecord.Text("{0} mJ", "{0} mJ", ValidationRecord.Num(heat * 1000, "0.000")),
                ValidationRecord.Text("{0} %", "{0} %", ValidationRecord.Num((heat / expected - 1) * 100, "+0.00")));   // [d21-1b]
            Assert.InRange(heat, 0.97 * expected, 1.03 * expected);
        }

        [Fact]
        public void ABlockSlidingDownAnInclineTurnsItsLostEnergyIntoHeat()
        {
            // steel on a 30° steel ramp: μk 0.57 against tan 30° = 0.577, so it slides on at nearly constant speed and the
            // potential energy it loses, less its little gain in speed, is heat
            var s = Scene("concrete");
            double th = 30 * Math.PI / 180;
            var tilt = Quat.FromAxisAngle(Vec3.UnitY, th);
            Vec3 down = new Vec3(Math.Cos(th), 0, -Math.Sin(th)), up = new Vec3(Math.Sin(th), 0, Math.Cos(th));
            var ramp = s.AddBody(SceneBody.Box("ramp", new Vec3(2.0, 0.3, 0.05), 100, new Vec3(0, 0, 1.2), "steel"));
            ramp.Orientation = tilt;
            ramp.IsStatic = true;
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.1, 0.1, 0.04), 1.0, new Vec3(0, 0, 1.2) - down * 0.6 + up * 0.0451, "steel"));
            block.Orientation = tilt;
            for (int i = 0; i < 100; i++) s.Step(5e-4);   // settle: static friction holds it
            block.Velocity = down * 1.0;
            double z0 = block.Position.Z, heat0 = s.ContactHeatTotal;
            for (int i = 0; i < 1600; i++) s.Step(5e-4);
            double v1 = block.Velocity.Length, lost = 1.0 * 9.81 * (z0 - block.Position.Z) - 0.5 * 1.0 * (v1 * v1 - 1.0);
            double heat = s.ContactHeatTotal - heat0;
            _out.WriteLine($"slid {(z0 - block.Position.Z) / Math.Sin(th):F3} m down 30°, 1.000 → {v1:F3} m/s: energy lost {lost:F4} J, heat {heat:F4} J");
            Assert.InRange(v1, 1.0, 1.2);
            ValidationRecord.Cells("mech.ramp-heat", ValidationRecord.Cell.Of("eşit", "equal"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} J", "{0} / {1} J", ValidationRecord.Num(lost, "0.0000"), ValidationRecord.Num(heat, "0.0000")),
                new ValidationRecord.Cell(heat - lost, "+0.0000", "J"), new ValidationRecord.Cell((heat / lost - 1) * 100, "+0", "", percentFirst: true));
            Assert.InRange(heat, 0.98 * lost, 1.02 * lost);
        }

        [Fact]
        public void ABoxAtRestMakesNoHeat()
        {
            var s = Scene("wood");
            s.AddBody(SceneBody.Box("box", new Vec3(0.1, 0.1, 0.1), 0.5, new Vec3(0, 0, 0.05), "abs"));
            for (int i = 0; i < 400; i++) s.Step(5e-4);
            // [degen-yay] put down where it just touches, it goes in by g/(2π·480 Hz)², and that is the work its weight does
            double sinks = s.ContactHeatTotal, weight = 0.5 * 9.80665, by = 9.80665 / Math.Pow(2 * Math.PI * 480, 2);
            for (int i = 0; i < 4000; i++) s.Step(5e-4);
            double rests = s.ContactHeatTotal - sinks;
            _out.WriteLine($"a box put down: {sinks:E2} J, its weight's work {weight * by:E2} J; and resting 2 s: {rests:E2} J");
            Heat(2, ValidationRecord.Cell.Of("0"), ValidationRecord.Text("{0} J", "{0} J", ValidationRecord.Sci(rests)), ValidationRecord.Cell.Of("—"));   // [d21-1b]
            Assert.InRange(sinks, 0.98 * weight * by, 1.02 * weight * by);
            Assert.True(rests < 1e-9);
        }

        [Fact]
        public void ABlockSlidingOnConcreteWarmsByItsShareOfTheHeat()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            w.Environment.FloorMaterial = "concrete";
            var block = w.AddBody("box", 0.1, 0.05, 0.015, new WorldPose { Z = 0.0075 }, "ALÜMİNYUM");
            block.MassKg = 0.2;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.First(b => b.Tag == block);
            for (int i = 0; i < 200; i++) p.Advance(5e-4, null);   // settle
            double t0 = p.MountTemperatureOf(block.Id);   // its mean (TemperatureOf gives its hottest cell: the rubbing face)
            body.Velocity = new Vec3(5, 0, 0);
            double heat0 = p.Scene.ContactHeatTotal;
            for (int i = 0; i < 6000; i++) p.Advance(5e-4, null);
            double rise = p.MountTemperatureOf(block.Id) - t0, hottest = p.TemperatureOf(block.Id) - t0, heat = p.Scene.ContactHeatTotal - heat0;
            double ea = Math.Sqrt(167 * 2700 * 896.0), share = ea / (ea + 1680), expected = share * heat / (0.2 * 896);
            _out.WriteLine($"0.2 kg aluminium block from 5 m/s on concrete: heat {heat:F3} J (½mv² 2.5 J), its share {share:P1}: +{rise * 1000:F2} mK on the mean for {expected * 1000:F2} mK, its rubbing face +{hottest * 1000:F2} mK");
            Assert.InRange(heat, 2.4, 2.55);
            Heat(3, ValidationRecord.Text("{0} mK", "{0} mK", ValidationRecord.Num(expected * 1000, "0.00")), ValidationRecord.Text("{0} mK", "{0} mK", ValidationRecord.Num(rise * 1000, "0.00")),
                ValidationRecord.Text("{0} %", "{0} %", ValidationRecord.Num((rise / expected - 1) * 100, "+0.0")));   // [d21-1b]
            Assert.InRange(rise, 0.95 * expected, 1.02 * expected);
        }

        /// <summary>
        /// [contact-heat] A stack of 1 kg boxes dropped 25 mm onto the floor, together, settles: what its contacts book as
        /// heat is what the stack lost. Its inner contacts take their load over the substeps after the floor's, still
        /// closing slowly, and only a hard impact's work was counted whole: a pair left a quarter of its loss unbooked.
        /// What stays is the integrator's own (a body aloft lags its fall by ½·g²·h a second in energy per kilogram, 24 mJ
        /// at 0.5 ms, which a hard impact's count makes up and a soft bounce's does not).
        /// </summary>
        [Theory]
        [InlineData(1, 0.02)]
        [InlineData(2, 0.015)]
        [InlineData(10, 0.005)]
        public void AStackDroppedOntoTheFloorBooksWhatItLostAsHeat(int boxes, double unbookedShare)
        {
            var s = new PhysicsScene { ContactHeatShare = (a, b) => 0.5 };
            var all = Enumerable.Range(0, boxes)
                .Select(k => s.AddBody(SceneBody.Box("b" + k, new Vec3(0.05, 0.05, 0.05), 1.0, new Vec3(0, 0, 0.05 + 0.05 * k)))).ToList();
            double Energy() => all.Sum(b =>
            {
                var w = (b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity);
                return 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * (b.Inertia.X * w.X * w.X + b.Inertia.Y * w.Y * w.Y + b.Inertia.Z * w.Z * w.Z)
                       - b.Mass * s.Gravity.Dot(b.Position);
            });
            double e0 = Energy();
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            double lost = e0 - Energy(), heat = s.ContactHeatTotal;
            _out.WriteLine($"{boxes} boxes: lost {lost * 1e3:F2} mJ, heat {heat * 1e3:F2} mJ, unbooked {(lost - heat) / lost * 100:F2} %");
            Assert.InRange(lost, 0.99 * boxes * 9.81 * 0.025, 1.01 * boxes * 9.81 * 0.025);   // all of its fall: it comes to rest
            ValidationRecord.Gather("mech.stack-heat", boxes, 3, heat / lost, r =>   // [d21-1b] 1, 2, 10 boxes
                ValidationRecord.Cells("mech.stack-heat", ValidationRecord.Cell.Of("1"), ValidationRecord.Nums("0.000", "", " / ", r), ValidationRecord.Cell.Of("—"),
                    ValidationRecord.Cell.Of(string.Join(" / ", r.Select(x => ValidationRecord.Pct((x - 1) * 100, "+0.00").Tr)) + " (sekmelerindeki serbest uçuşta tümlevin kendisi)",
                        string.Join(" / ", r.Select(x => ValidationRecord.Num((x - 1) * 100, "+0.00").En)) + " % (the integrator's free flight in its bounces)")));
            Assert.True(Math.Abs(lost - heat) < unbookedShare * lost, $"{(lost - heat) / lost * 100:F2} % unbooked");
        }

        /// <summary>
        /// [temas-isisi-yeri] A disc spinning on the spot rubs the floor at one point, and all its rim goes past it: the rim warms all
        /// round. The heat of a thermal step went to one cell, the one that happened to stand at the contacts' mean place as the step
        /// ended: a propeller that struck a tank at 19 000 rpm softened, a hundred kelvin hotter in one blade's corner.
        /// </summary>
        [Fact]
        public void ADiscRubbingAsItSpinsWarmsAllRoundItsRim()
        {
            var w = new WorldDocument();
            var disc = w.AddBody("cylinder", 0.1, 0.1, 0.02, new WorldPose { Z = 0.05, Roll = 90 }, "PLA");
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            var b = p.Scene.Bodies.First(x => x.Tag == disc);
            for (int i = 0; i < 200; i++) p.Advance(5e-4, null);   // settle
            var f = p.HeatFieldOf(disc.Id)!;
            var before = f.T.ToArray();
            double heat = p.Scene.ContactHeatTotal;
            b.AngularVelocity = new Vec3(0, 200, 0);
            for (int i = 0; i < 202; i++) p.Advance(5e-4, null);   // two thermal steps: about three turns
            heat = p.Scene.ContactHeatTotal - heat;
            // the rim's cells by the angle they are at
            var rise = new double[8];
            var capacity = new double[8];
            double all = 0;
            for (int c = 0; c < f.Count; c++)
            {
                double dt = f.T[c] - before[c];
                all += f.C[c] * dt;
                var at = f.Grid.Centre(c);
                if (Math.Sqrt(at.X * at.X + at.Y * at.Y) < 0.037) continue;
                int part = (int)Math.Floor((Math.Atan2(at.Y, at.X) + Math.PI) / (Math.PI / 4)) & 7;
                rise[part] += f.C[c] * dt;
                capacity[part] += f.C[c];
            }

            for (int k = 0; k < 8; k++) rise[k] /= capacity[k];
            _out.WriteLine($"{heat:F3} J rubbed off, {all:F3} J in the disc ({f.Count} cells); its rim's eighths warmed by {string.Join(", ", rise.Select(r => r.ToString("F3", CultureInfo.InvariantCulture)))} K");
            Assert.InRange(rise.Max() / rise.Average(), 1, 1.2);
            Assert.InRange(rise.Min() / rise.Average(), 0.8, 1);
            Assert.InRange(f.T.Max() - before.Max(), 0, 0.1);
        }
    }
}
