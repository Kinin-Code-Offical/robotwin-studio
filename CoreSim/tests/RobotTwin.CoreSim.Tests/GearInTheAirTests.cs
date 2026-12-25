using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [havada-disli] A gear between two hinges of a machine nothing touches and nothing drives: a carrier hinged on the world, a load on its top,
    /// an arm hinged on its side, geared to the carrier's own turn. A load held by a joint that can break weighs on the gear as a welded one does.
    /// It did not, and the machine went from 21 J to no number at all in a quarter of a second, at any step.
    /// </summary>
    public class GearInTheAirTests
    {
        private readonly ITestOutputHelper _out;

        public GearInTheAirTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(3, 1.8, 1e-3)]
        [InlineData(3, 1.8, 2.5e-4)]
        [InlineData(3, 0.07, 1e-3)]
        [InlineData(1, 1.8, 1e-3)]
        [InlineData(0.3, 1.8, 1e-3)]
        [InlineData(-2, 0.4, 1e-3)]
        public void ALoadOnAJointWeighsOnTheGearAsAWeldedOneDoes(double ratio, double load, double dt)
        {
            var (jointed, off) = Swing(ratio, load, dt, false);
            var (welded, _) = Swing(ratio, load, dt, true);
            Assert.True(off < 0.005, $"{off * 1e3:0.0} mJ from nothing");
            Assert.True((jointed - welded).Length < 1e-4, $"{jointed} beside {welded}");
        }

        /// <summary>[uzun-disli] The same machine with a string of beads hung from its load, 1.6 J in 23 parts and 5.3 J in 43: more than 16 are a chain too long to be answered whole.</summary>
        [Theory]
        [InlineData(6)]
        [InlineData(13)]
        [InlineData(14)]
        [InlineData(20)]
        [InlineData(40)]
        public void ALongMachinesGearHoldsAsAShortOnes(int beads)
        {
            var (jointed, off) = Swing(3, 0.4, 2.5e-4, false, beads);
            var (welded, own) = Swing(3, 0.4, 2.5e-4, true, beads);
            _out.WriteLine($"{3 + beads} parts: off by {off * 1e3:0.00} mJ, with the load welded on {own * 1e3:0.00}; the arm at {jointed}, {welded}");
            Assert.InRange(own, 0, 0.01);   // (the string cracks like a whip: at 1 ms that alone is off by 0.4 J)
            Assert.InRange(off, 0, 0.01);
        }

        /// <summary>Two seconds of its swing: where the arm is then, and the most its energy was off by.</summary>
        private static (Vec3 Arm, double Off) Swing(double ratio, double load, double dt, bool weld, int beads = 0)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var size = new Vec3(0.04, 0.04, 0.04);
            var carrier = s.AddBody(SceneBody.Box("carrier", size, 0.07, Vec3.Zero, "steel"));
            var top = s.AddBody(SceneBody.Box("load", size, load, new Vec3(0, 0, 0.11), "steel"));
            var arm = s.AddBody(SceneBody.Box("arm", size, 0.25, new Vec3(0.1, 0.1, -0.1), "steel"));
            var a = s.AddJoint(JointKind.Hinge, carrier, null, new Vec3(0.05, 0.05, 0.05), Vec3.UnitX, "a");
            s.AddJoint(JointKind.Fixed, top, carrier, new Vec3(0, 0, 0.055), Vec3.UnitZ, "f").Weld = weld;
            var b = s.AddJoint(JointKind.Hinge, arm, carrier, new Vec3(0.05, 0.05, -0.05), Vec3.UnitZ, "b");
            s.NoCollide.Add((top, carrier));
            s.NoCollide.Add((arm, carrier));
            s.NoCollide.Add((arm, top));
            s.AddCoupling(a, b, ratio);
            var on = top;
            for (int i = 0; i < beads; i++)
            {
                var bead = s.AddBody(SceneBody.Sphere("bead" + i, 0.008, 0.02, on.Position + new Vec3(0, 0.03, 0), "steel"));
                s.AddJoint(JointKind.Ball, bead, on, on.Position + new Vec3(0, 0.015, 0), Vec3.UnitX, "ball" + i);
                foreach (var q in s.Bodies) if (q != bead) s.NoCollide.Add((bead, q));
                on = bead;
            }

            foreach (var q in s.Bodies) (q.LinearDrag, q.AngularDrag, q.DragArea) = (0, 0, Vec3.Zero);
            double start = Energy(s), off = 0;
            for (int i = 0; i < (int)Math.Round(2 / dt); i++)
            {
                s.Step(dt);
                double now = Energy(s);
                off = double.IsNaN(now) ? double.PositiveInfinity : Math.Max(off, Math.Abs(now - start));
            }

            return (arm.Position, off);
        }

        /// <summary>The gear between two of them that hang on nothing in common but the world: off by what the step itself is off, as with the loads welded on.</summary>
        [Theory]
        [InlineData(3, 1.8)]
        [InlineData(1, 0.4)]
        [InlineData(-0.5, 0.07)]
        public void AGearBetweenTwoMachinesFeelsWhatEachCarries(double ratio, double load)
        {
            var (jointed, off) = Pair(ratio, load, false);
            var (welded, own) = Pair(ratio, load, true);
            Assert.True(own < 0.01, $"the welded one's own step gives {own * 1e3:0.0} mJ");
            Assert.InRange(off, 0, own + 1e-4);
            Assert.True((jointed - welded).Length < 1e-4, $"{jointed} beside {welded}");
        }

        private static (Vec3 Load, double Off) Pair(double ratio, double load, bool weld)
        {
            const double dt = 1e-3;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var size = new Vec3(0.04, 0.04, 0.04);
            var hinges = new SceneJoint[2];
            for (int i = 0; i < 2; i++)
            {
                var arm = s.AddBody(SceneBody.Box("arm" + i, size, 0.07, new Vec3(i, 0, 0), "steel"));
                var top = s.AddBody(SceneBody.Box("load" + i, size, i == 0 ? load : 0.3, new Vec3(i, 0.02, 0.11), "steel"));
                hinges[i] = s.AddJoint(JointKind.Hinge, arm, null, new Vec3(i, 0.05, 0.02), Vec3.UnitX, "a" + i);
                s.AddJoint(JointKind.Fixed, top, arm, new Vec3(i, 0, 0.055), Vec3.UnitZ, "f" + i).Weld = weld;
                s.NoCollide.Add((top, arm));
            }

            s.AddCoupling(hinges[0], hinges[1], ratio);
            foreach (var q in s.Bodies) (q.LinearDrag, q.AngularDrag, q.DragArea) = (0, 0, Vec3.Zero);
            double start = Energy(s), off = 0;
            for (int i = 0; i < 2000; i++)
            {
                s.Step(dt);
                double now = Energy(s);
                off = double.IsNaN(now) ? double.PositiveInfinity : Math.Max(off, Math.Abs(now - start));
            }

            return (s.Bodies[1].Position, off);
        }

        /// <summary>
        /// [disli-donus] A body tumbling in empty space at 20 rad/s, on it a rack on its slide and the pinion it drives (or two gears whose shafts stand square to each other). Nothing
        /// outside turns it: what it has of angular momentum it keeps, and of energy as nearly as without the gear. The rack was pushed where it had been before the substep turned it,
        /// and took 0.4 % of both in a second at 1 ms; and it ran 2.7 mrad ahead of its pinion.
        /// </summary>
        [Theory]
        [InlineData(JointKind.Slider, 0, 1e-3)]
        [InlineData(JointKind.Slider, 0, 2.5e-4)]
        [InlineData(JointKind.Slider, 0.05, 1e-3)]
        [InlineData(JointKind.Hinge, 0, 1e-3)]
        public void AGearOnATumblingBodyTakesNothingOfItsTurning(JointKind first, double play, double substep)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero, MaxSubstep = substep };
            var body = s.AddBody(SceneBody.Box("body", new Vec3(0.2, 0.1, 0.05), 0.5, Vec3.Zero, "steel"));
            var a = s.AddBody(SceneBody.Box("rack", new Vec3(0.04, 0.02, 0.02), 0.1, new Vec3(0.02, 0.08, 0), "steel"));
            var b = s.AddBody(SceneBody.Cylinder("pinion", 0.03, 0.02, 0.15, new Vec3(-0.05, 0, 0.05), "steel"));
            var ja = s.AddJoint(first, a, body, a.Position, Vec3.UnitX, "a");
            var jb = s.AddJoint(JointKind.Hinge, b, body, b.Position, Vec3.UnitZ, "b");
            var gear = s.AddCoupling(ja, jb, first == JointKind.Slider ? 50 : 1.7);
            gear.Backlash = play;
            foreach (var q in s.Bodies)
                foreach (var o in s.Bodies)
                    if (q != o) s.NoCollide.Add((q, o));
            var spin = new Vec3(3, 2, 20);
            foreach (var q in s.Bodies)
            {
                (q.AngularVelocity, q.Velocity) = (spin, spin.Cross(q.Position));
                (q.LinearDrag, q.AngularDrag, q.DragArea) = (0, 0, Vec3.Zero);
            }

            Vec3 Turning() => s.Bodies.Aggregate(Vec3.Zero, (sum, q) =>
                sum + q.Position.Cross(q.Velocity * q.Mass) + Mat3.RotatedDiagonal(q.Orientation * q.PrincipalAxes, q.Inertia) * q.AngularVelocity);
            var had = Turning();
            double start = Energy(s), slips = 0;
            for (int i = 0; i < 1000; i++)
            {
                s.Step(1e-3);
                slips = Math.Max(slips, Math.Abs(gear.Ratio * ja.Angle - jb.Angle) - play / 2);
            }

            double lost = (Turning() - had).Length / had.Length, gained = Energy(s) / start - 1;
            _out.WriteLine($"{first}, {play} rad of play, {substep * 1e3} ms: {lost:E1} of its angular momentum, {gained:E1} of its energy, {slips * 1e6:F2} µrad out of mesh, the first {ja.Angle:F2} on");
            Assert.InRange(lost, 0, 1e-8);
            if (play == 0) Assert.InRange(gained, -3e-5, 3e-5);
            Assert.InRange(slips, 0, 1e-4);
        }

        /// <summary>
        /// [uzun-disli] Machines of 17 to 40 parts, 20 g to 1 kg, put together at random on hinges, slides, balls and joints that hold, one to four gears between any two of their
        /// hinges and slides. Of 300 of them 108 flew apart within a second. Some for one gear alone (158, 282: what the joints leave of its own share was worked out with
        /// inertias of before the turn), the others for gears on gears (what one gives the next but one through the joints was left out). [disli-donus] 369's racks lost it a quarter
        /// of its energy, at any step.
        /// </summary>
        [Theory]
        [InlineData(4)]
        [InlineData(33)]
        [InlineData(62)]
        [InlineData(118)]
        [InlineData(126)]
        [InlineData(158)]
        [InlineData(172)]
        [InlineData(235)]
        [InlineData(282)]
        [InlineData(298)]
        [InlineData(369, 0.02)]
        public void MachinesOfManyPartsKeepTheirEnergyWithGearsBetweenThem(int seed, double bound = 0.01)
        {
            var s = Machine(seed);
            double start = Energy(s), off = 0, most = 0;
            for (int i = 0; i < 1000; i++)
            {
                s.Step(1e-3);
                double now = Energy(s);
                off = double.IsNaN(now) ? double.PositiveInfinity : Math.Max(off, Math.Abs(now - start));
                most = Math.Max(most, s.Bodies.Sum(q => 0.5 * q.Mass * q.Velocity.LengthSquared));
            }

            _out.WriteLine($"{seed}: {s.Bodies.Count} parts, {s.Couplings.Count} gears: off by {off * 1e3:0} mJ, moving with {most:0.0} J at most");
            Assert.InRange(off / most, 0, bound);
        }

        private static PhysicsScene Machine(int seed)
        {
            var r = new Random(seed);
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var geared = new List<SceneJoint>();
            int parts = 17 + r.Next(24);
            for (int i = 0; i < parts; i++)
            {
                var on = i == 0 ? null : s.Bodies[Math.Max(0, i - 1 - r.Next(4))];
                var from = on?.Position ?? Vec3.Zero;
                var size = new Vec3(0.02 + 0.04 * r.NextDouble(), 0.02 + 0.04 * r.NextDouble(), 0.02 + 0.04 * r.NextDouble());
                var b = s.AddBody(SceneBody.Box("p" + i, size, 0.02 * Math.Pow(50, r.NextDouble()), from + Way() * 0.1, "steel"));
                var kind = r.Next(10) switch { < 5 => JointKind.Hinge, < 6 => JointKind.Slider, < 8 => JointKind.Fixed, _ => JointKind.Ball };
                if (i == 0) kind = JointKind.Hinge;
                var j = s.AddJoint(kind, b, on, (b.Position + from) * 0.5, Way(), "j" + i);
                if (kind == JointKind.Fixed) j.Weld = false;
                if (kind is JointKind.Hinge or JointKind.Slider) geared.Add(j);
                foreach (var q in s.Bodies) if (q != b) s.NoCollide.Add((b, q));
            }

            int gears = 1 + r.Next(4);
            for (int i = 0; i < gears && geared.Count > 1; i++)
            {
                var a = geared[r.Next(geared.Count)];
                var b = geared[r.Next(geared.Count)];
                if (a == b || s.Couplings.Any(c => c.A == b && c.B == a || c.B == b)) continue;
                double ratio = (r.Next(2) == 0 ? 1 : -1) * 0.3 * Math.Pow(10, r.NextDouble());
                if (a.Kind != b.Kind) ratio *= a.Kind == JointKind.Hinge ? 0.02 : 50;
                s.AddCoupling(a, b, ratio);
            }

            foreach (var q in s.Bodies) (q.LinearDrag, q.AngularDrag, q.DragArea) = (0, 0, Vec3.Zero);
            return s;

            Vec3 Way()
            {
                while (true)
                {
                    var v = new Vec3(r.NextDouble() * 2 - 1, r.NextDouble() * 2 - 1, r.NextDouble() * 2 - 1);
                    if (v.Length is > 0.2 and < 1) return v / v.Length;
                }
            }
        }

        private static double Energy(PhysicsScene s) => s.Bodies.Sum(q =>
            0.5 * q.Mass * q.Velocity.LengthSquared + 0.5 * q.AngularVelocity.Dot(Mat3.RotatedDiagonal(q.Orientation * q.PrincipalAxes, q.Inertia) * q.AngularVelocity)
            - q.Mass * s.Gravity.Dot(q.Position));
    }
}
