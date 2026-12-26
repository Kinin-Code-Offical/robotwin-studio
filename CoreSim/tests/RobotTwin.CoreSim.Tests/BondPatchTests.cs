using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yapisma] A glued face against what is worked out by hand: pulled, slid, twisted and prised off by a lever.</summary>
    public class BondPatchTests
    {
        private const double Wide = 0.02, Tall = 0.03, Pull = 6e6, Slide = 9e6, Stiff = 1e12;   // the lever acts over the 30 mm

        private readonly ITestOutputHelper _out;

        public BondPatchTests(ITestOutputHelper output) => _out = output;

        /// <summary>A rectangle of glue looking down +z, its parting energy so many times what it takes to where it begins to give.</summary>
        private static BondPatch Face(double tough, int n = 40, double wide = Wide, double tall = Tall)
        {
            var cells = new List<BondPatch.Cell>();
            for (int i = 0; i < n; i++)
                for (int k = 0; k < n; k++)
                    cells.Add(new BondPatch.Cell
                    {
                        At = new Vec3(wide * ((i + 0.5) / n - 0.5) + 0.01, tall * ((k + 0.5) / n - 0.5) - 0.02, 0.005), Normal = Vec3.UnitZ, Area = wide * tall / n / n, Stiff = Stiff, SlideStiff = Stiff / 3,
                        Pull = Pull, Slide = Slide, OpenEnergy = tough * Pull * Pull / Stiff / 2, SlideEnergy = tough * Slide * Slide / Stiff * 3 / 2
                    });
            return new BondPatch(cells);
        }

        private static bool Bears(BondPatch p, Vec3 force, Vec3 moment)
        {
            for (int step = 0; step < 3000; step++)
            {
                if (!p.Carry(force, moment, 1, out bool moving)) return false;
                if (!moving) return true;
            }

            return true;
        }

        /// <summary>The factor on a load at which the face parts, to a thousandth.</summary>
        private static double Limit(double tough, Vec3 force, Vec3 moment, double most)
        {
            double low = 0, high = most;
            while (high - low > 5e-4 * most)
            {
                double at = (low + high) / 2;
                if (Bears(Face(tough), force * at, moment * at)) low = at;
                else high = at;
            }

            return (low + high) / 2;
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(30.0)]
        public void PulledStraightOrSlidItBearsItsAreaTimesItsStrength(double tough)
        {
            double pulled = Limit(tough, new Vec3(0, 0, Pull * Wide * Tall), Vec3.Zero, 2), slid = Limit(tough, new Vec3(Slide * Wide * Tall, 0, 0), Vec3.Zero, 2);
            _out.WriteLine($"toughness {tough}: pulled {pulled:F4}, slid {slid:F4} of area × strength");
            Assert.Equal(1, pulled, 2);
            Assert.Equal(1, slid, 2);
            // pressed it never parts
            Assert.True(Bears(Face(tough), new Vec3(0, 0, -100 * Pull * Wide * Tall), Vec3.Zero));
        }

        [Fact]
        public void PulledAndSlidAtOnceTheyAddAsSquares()
        {
            double both = Limit(1, new Vec3(0.6 * Slide * Wide * Tall, 0, 0.8 * Pull * Wide * Tall), Vec3.Zero, 2);
            _out.WriteLine($"0.8 of the pull with 0.6 of the slide: {both:F4}");
            Assert.Equal(1, both, 2);
        }

        [Fact]
        public void ABrittleGlueUnderALeverPartsWhereItsEdgeReachesItsStrength()
        {
            double hand = Pull * Wide * Tall * Tall / 6, found = Limit(1, Vec3.Zero, new Vec3(hand, 0, 0), 4);
            double twist = Limit(1, Vec3.Zero, new Vec3(0, 0, 1), 200);
            double corner = Math.Sqrt(Wide * Wide + Tall * Tall) / 2, byHand = Slide * Wide * Tall * (Wide * Wide + Tall * Tall) / 12 / corner;
            _out.WriteLine($"lever: {found:F4} of σbh²/6 = {hand:F2} N·m; twisted {twist:F2} N·m, hand {byHand:F2}");
            // (its cells' middles lie 1/80 of the side inside the edge)
            Assert.InRange(found, 1.0, 1.04);
            Assert.InRange(twist / byHand, 1.0, 1.06);   // (its corner bit goes first, and the next takes a little more)
        }

        /// <summary>
        /// A tough one tears on from its edge: the most a face carries is found here by turning it a little at a time and letting it settle where nothing pulls or
        /// presses it as a whole, which is another way than a load put on it.
        /// </summary>
        [Theory]
        [InlineData(3.0)]
        [InlineData(10.0)]
        [InlineData(100.0)]
        public void ATougherGlueCarriesMoreByTheLever(double tough)
        {
            const int n = 400;
            double begin = Pull / Stiff, end = begin * tough, most = 0;
            for (double far = begin; far < end * 1.2; far += end / 400)   // the edge's opening
            {
                double low = 0, high = Tall;                                // how much of the face is pressed
                double Traction(double d) => d <= begin ? d * Stiff : d >= end ? 0 : Pull * (end - d) / (end - begin);
                (double Force, double Moment) Sum(double shut)
                {
                    double f = 0, m = 0;
                    for (int i = 0; i < n; i++)
                    {
                        double y = Tall * (i + 0.5) / n, t = Traction(far * (y - shut) / (Tall - shut)) * Wide * Tall / n;
                        (f, m) = (f + t, m + t * y);
                    }

                    return (f, m);
                }

                for (int k = 0; k < 60; k++)
                {
                    double at = (low + high) / 2;
                    if (Sum(at).Force > 0) low = at;
                    else high = at;
                }

                most = Math.Max(most, Sum(low).Moment);
            }

            double unit = Pull * Wide * Tall * Tall / 6, found = Limit(tough, Vec3.Zero, new Vec3(unit, 0, 0), 4) * unit;
            _out.WriteLine($"toughness {tough}: {found:F2} N·m, turned bit by bit {most:F2} ({most / unit:F3} × σbh²/6; all of it pulling would be 3)");
            Assert.InRange(found / most, 0.98, 1.02);
            if (tough == 10) ValidationRecord.Row("fracture.glue-lever", most, found, "N·m", 2, 2);
        }

        /// <summary>A blow gives the part a speed, and it comes off if ½·m·v² is what the glue takes to part; however hard the push was while it lasted.</summary>
        [Theory]
        [InlineData(0.1, 1e-3)]
        [InlineData(0.1, 0.25e-3)]
        [InlineData(1.0, 1e-3)]
        public void AShortBlowHasToBringTheEnergyOfParting(double mass, double lasts)
        {
            const double pull = 0.48e6, stiff = 1.5e6 / 1.1e-3, open = 3900, area = 2e-4, dt = 1e-3 / 4;
            BondPatch Tape()
            {
                var cells = new List<BondPatch.Cell>();
                for (int i = 0; i < 12; i++)
                    for (int k = 0; k < 12; k++)
                        cells.Add(new BondPatch.Cell { At = new Vec3(((i + 0.5) / 12 - 0.5) * 0.02, ((k + 0.5) / 12 - 0.5) * 0.01, 0), Normal = Vec3.UnitZ, Area = area / 144, Stiff = stiff, SlideStiff = stiff / 3, Pull = pull, Slide = pull, OpenEnergy = open, SlideEnergy = open });
                var p = new BondPatch(cells);
                p.Between((mass, Mat3.Identity * (1 / (mass * 1e-4)), Vec3.Zero), (0, Mat3.Zero, Vec3.Zero));
                Assert.True(p.Carry(Vec3.Zero, Vec3.Zero, 1, dt, 1, out _));
                return p;
            }

            bool Off(double joules)
            {
                var p = Tape();
                double force = Math.Sqrt(2 * mass * joules) / lasts;
                for (int i = 0; i < 4000; i++)
                    if (!p.Carry(new Vec3(0, 0, i * dt < lasts - 1e-9 ? force : 0), Vec3.Zero, 1, dt, 1, out _)) return true;
                return false;
            }

            double low = 0, high = 4 * open * area;
            Assert.True(Off(high));
            for (int i = 0; i < 12; i++)
                if (Off((low + high) / 2)) high = (low + high) / 2;
                else low = (low + high) / 2;
            _out.WriteLine($"{mass} kg struck for {lasts * 1e3} ms: off at {(low + high) / 2:F4} J, the glue takes {open * area:F4} J; the push then {Math.Sqrt(mass * (low + high)) / lasts:F0} N of the {pull * area:F0} N it bears");
            Assert.InRange((low + high) / 2 / (open * area), 0.97, 1.2);
            if (mass == 0.1 && lasts == 1e-3) ValidationRecord.Row("fracture.glue-blow", open * area, (low + high) / 2, "J", 3, 1);
        }

        /// <summary>A weight just too heavy for a tape comes off slowly: it has to go the way it takes to open.</summary>
        [Fact]
        public void AWeightJustTooHeavyComesOffSlowly()
        {
            const double pull = 0.48e6, stiff = 1.5e6 / 1.1e-3, open = 3900, area = 1e-4, dt = 1e-3;
            double After(double share)
            {
                double mass = share * pull * area / 9.80665;
                var cells = new List<BondPatch.Cell>();
                for (int i = 0; i < 4; i++)
                    for (int k = 0; k < 4; k++)
                        cells.Add(new BondPatch.Cell { At = new Vec3((i - 1.5) * 2.5e-3, (k - 1.5) * 2.5e-3, 0), Normal = Vec3.UnitZ, Area = area / 16, Stiff = stiff, SlideStiff = stiff / 3, Pull = pull, Slide = pull, OpenEnergy = open, SlideEnergy = open });
                var p = new BondPatch(cells);
                p.Between((mass, Mat3.Identity * (1 / (mass * 1e-4)), Vec3.Zero));
                for (int i = 1; i < 20000; i++)
                    if (!p.Carry(new Vec3(0, 0, mass * 9.80665), Vec3.Zero, 1, dt, 1, out _)) return i * dt;
                return double.PositiveInfinity;
            }

            // m·ü = F − T(u) from rest, T up to the strength and then down along a line, by steps a hundred times finer
            double ByHand(double share)
            {
                double mass = share * pull * area / 9.80665, u = 0, v = 0, begin = pull / stiff, end = 2 * open / pull, t = 0;
                for (; u < end; t += 1e-6)
                {
                    v += (mass * 9.80665 - pull * area * (u < begin ? u / begin : (end - u) / (end - begin))) / mass * 1e-6;
                    u += v * 1e-6;
                }

                return t;
            }

            foreach (double share in new[] { 1.05, 1.5, 3 })
            {
                double found = After(share), hand = ByHand(share);
                _out.WriteLine($"{share} of what it bears: off after {found * 1e3:F0} ms, by hand {hand * 1e3:F1} ms");
                Assert.InRange(found / hand, 0.9, 1.1);
            }

            Assert.True(double.IsPositiveInfinity(After(0.99)));
        }

        [Fact]
        public void PressedTogetherItOpensOnlyOnceTheLeverUndoesThePress()
        {
            double area = Wide * Tall, w = Wide * Tall * Tall / 6, press = 3 * Pull * area;
            var face = Face(5);
            Assert.True(face.Carry(new Vec3(0, 0, -press), new Vec3(3.9 * Pull * w, 0, 0), 1, out _));
            Assert.Equal(0, face.Weaker);
            Assert.True(face.Carry(new Vec3(0, 0, -press), new Vec3(4.3 * Pull * w, 0, 0), 1, out _));
            Assert.True(face.Weaker > 0);
            Assert.Equal(BondPatch.Parting.Peeled, face.Began);
        }

        [Fact]
        public void WhatHasOpenedStaysOpenAndWarmGlueBearsLess()
        {
            double w = Wide * Tall * Tall / 6;
            var face = Face(10);
            Assert.True(Bears(face, Vec3.Zero, new Vec3(1.5 * Pull * w, 0, 0)));
            double worn = face.Weaker;
            Assert.True(worn > 0.05);
            Assert.True(Bears(face, Vec3.Zero, Vec3.Zero));
            Assert.Equal(worn, face.Weaker);
            // straight pull on what is left: less than the whole bore
            Assert.False(Bears(face, new Vec3(0, 0, 0.98 * Pull * Wide * Tall), Vec3.Zero));
            Assert.Equal(1, face.Open);

            var warm = Face(1);
            Assert.True(warm.Carry(new Vec3(0, 0, 0.49 * Pull * Wide * Tall), Vec3.Zero, 0.5, out _));
            bool holds = true;
            for (int i = 0; i < 500 && holds; i++) holds = warm.Carry(new Vec3(0, 0, 0.51 * Pull * Wide * Tall), Vec3.Zero, 0.5, out _);
            Assert.False(holds);
        }
    }
}
