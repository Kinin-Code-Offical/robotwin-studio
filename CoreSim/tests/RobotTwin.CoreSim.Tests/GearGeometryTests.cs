using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-cad] Gear teeth judged by what they are for: the caliper's measure over k teeth against its formula, the outline
    /// against the cutter that makes it (every point just inside it left standing by the rolling rack, every point just outside
    /// it cut), and two gears turning together, never one into the other and with the play they were given.
    /// </summary>
    public class GearGeometryTests
    {
        private readonly ITestOutputHelper _out;

        public GearGeometryTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(1, 20, 20, 0, 0)]
        [InlineData(2, 33, 20, 0, 0.1)]
        [InlineData(1.5, 12, 20, 0.4, 0)]
        [InlineData(0.5, 60, 14.5, -0.2, 0.05)]
        [InlineData(3, 25, 25, 0.25, 0.2)]
        public void TheMeasureOverTeethIsTheFormulas(double m, int z, double pressure, double shift, double backlash)
        {
            var g = new GearSpec { Module = m, Teeth = z, Pressure = pressure, Shift = shift, Backlash = backlash };
            double a = pressure * Math.PI / 180;
            int k = Math.Max(2, (int)Math.Round(z * pressure / 180 + 0.5));
            // the teeth 0 … k−1 turned so their middle is up, and the jaws either side of them
            var outline = GearGeometry.Outline(g, 400);
            double middle = Math.PI * (k - 1) / z, pitch = 2 * Math.PI / z;
            var held = outline.Where(p => Math.Abs(Math.IEEERemainder(Math.Atan2(p.Y, p.X) - middle, 2 * Math.PI)) < k * pitch / 2 && p.Length > g.RootRadius + 0.25 * m).ToList();
            double W = held.Max(p => p.Rotated(Math.PI / 2 - middle).X) - held.Min(p => p.Rotated(Math.PI / 2 - middle).X);
            // W = m·cos α·[π(k − ½) + z·inv α] + 2·x·m·sin α, the backlash taken off square to the flank
            double want = m * Math.Cos(a) * (Math.PI * (k - 0.5) + z * (Math.Tan(a) - a)) + 2 * shift * m * Math.Sin(a) - backlash / 2 * Math.Cos(a);
            _out.WriteLine($"m {m} z {z}: over {k} teeth {W:0.00000}, formula {want:0.00000}, GearGeometry {GearGeometry.OverTeeth(g, k):0.00000}");
            Assert.Equal(want, W, 3);
            Assert.Equal(want, GearGeometry.OverTeeth(g, k), 9);
        }

        [Theory]
        [InlineData(6, 0)]
        [InlineData(8, 0)]
        [InlineData(8, 0.5)]
        [InlineData(12, 0)]
        [InlineData(17, 0)]
        [InlineData(24, -0.3)]
        [InlineData(40, 0)]
        [InlineData(15, 0.9)]
        public void TheOutlineIsWhatTheRollingCutterLeaves(int z, double shift)
        {
            const double m = 1, alpha = 20 * Math.PI / 180, rho = 0.38, deep = 1.25;
            var g = new GearSpec { Module = m, Teeth = z, Shift = shift };
            double rp = g.PitchRadius, a = Math.PI / 4 - (deep - rho) * Math.Tan(alpha) - rho / Math.Cos(alpha);
            // how far a point of the gear (its radius, its angle clockwise from the space's middle) stays outside the cutter's tooth
            // over the whole pass; negative: cut
            double Clear(double r, double angle)
            {
                double least = double.PositiveInfinity;
                for (double turn = -0.9; turn <= 0.9; turn += 0.0004)
                {
                    double side = Math.Abs(r * Math.Sin(angle + turn) - turn * rp), above = r * Math.Cos(angle + turn) - (rp + shift * m);   // in the cutter's own frame
                    if (above < -deep - 0.1) continue;
                    double px = side - a, py = above + deep - rho, round = Math.Atan2(px, -py);   // from its rounded corner's centre
                    double d = side <= a && py < 0 ? -deep - above
                        : round < Math.PI / 2 - alpha ? Math.Sqrt(px * px + py * py) - rho
                        : (side - (Math.PI / 4 + above * Math.Tan(alpha))) * Math.Cos(alpha);
                    least = Math.Min(least, d);
                }

                return least;
            }

            // the outline turned so the space after the first tooth is up, half of that space
            var outline = GearGeometry.Outline(g, 60, 60).Select(p => p.Rotated(Math.PI / 2 - Math.PI / z)).ToList();
            double worst = 0;
            int looked = 0;
            for (int i = 0; i < outline.Count; i += 3)
            {
                var mid = (outline[i] + outline[(i + 1) % outline.Count]) * 0.5;
                double angle = Math.Atan2(mid.X, mid.Y);
                if (angle < 0 || angle > Math.PI / z || mid.Length > GearGeometry.TipRadius(g) - 0.005) continue;
                worst = Math.Max(worst, Math.Abs(Clear(mid.Length, angle)));
                looked++;
            }

            _out.WriteLine($"z {z} x {shift}: {looked} places, the farthest from the cutter's pass {worst * 1000:0.00} µm");
            Assert.True(looked > 20);
            Assert.True(worst < 0.004, $"{worst * 1000:0.0} µm off what the cutter leaves");
        }

        /// <summary>Even–odd test of a point against a closed outline.</summary>
        private static bool Inside(Vec2 p, List<Vec2> ring)
        {
            bool inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                if (ring[i].Y > p.Y != ring[j].Y > p.Y && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) inside = !inside;
            return inside;
        }

        [Theory]
        [InlineData(18, 48, 0.05)]
        [InlineData(24, 60, 0.1)]
        public void APlanetTurnsInItsRingGear(int z1, int z2, double play)
        {
            var planet = new GearSpec { Teeth = z1, Backlash = play };
            var ring = new GearSpec { Teeth = z2, Backlash = play };
            double centre = (z2 - z1) / 2.0;
            var teeth = GearGeometry.Outline(planet, 60, 30);
            var hole = GearGeometry.InternalOutline(ring, 60);
            // the planet inside the hole: a corner of it out of the hole, or of the ring's teeth in it, is cutting in
            bool Into(double turn1, double turn2)
            {
                var p = teeth.Select(q => q.Rotated(turn1) + new Vec2(centre, 0)).ToList();
                var h = hole.Select(q => q.Rotated(turn2)).ToList();
                return p.Any(q => q.Length > ring.PitchRadius - 1.5 && !Inside(q, h)) || h.Any(q => (q - new Vec2(centre, 0)).Length < planet.TipRadius && Inside(q, p));
            }

            double pitch = 2 * Math.PI / z1, least = double.PositiveInfinity, most = 0;
            for (int s = 0; s < 8; s++)
            {
                double turn1 = pitch * s / 8, turn2 = turn1 * z1 / z2;
                double Free(int way)
                {
                    double lo = 0, hi = 0.3;
                    if (Into(turn1, turn2)) return -1;
                    for (int i = 0; i < 20; i++)
                    {
                        double mid = (lo + hi) / 2;
                        if (Into(turn1, turn2 + way * mid / ring.PitchRadius)) hi = mid;
                        else lo = mid;
                    }

                    return lo;
                }

                double free = Free(1) + Free(-1);
                least = Math.Min(least, free);
                most = Math.Max(most, free);
            }

            _out.WriteLine($"{z1} in {z2}: play {least * 1000:0.0} … {most * 1000:0.0} µm, given {play * 1000:0}");
            Assert.InRange(least, play - 0.004, play + 0.004);
            Assert.InRange(most, play - 0.004, play + 0.004);
        }

        [Fact]
        public void AHelicalGearTurnsWithItsHelix()
        {
            // 20° over 15 mm on a 2 mm module: the top's teeth ahead of the bottom's by b·tan β along the pitch circle
            var spec = RobotParts.CreateSpec("spur-gear");
            foreach (var (k, v) in new[] { ("m", 2.0), ("z", 18), ("t", 15), ("helix", 20) }) spec.Set(k, v);
            var gear = RobotParts.Build(spec);
            Assert.True(gear.IsClosed);
            double beta = 20 * Math.PI / 180, pitch = 2 / Math.Cos(beta) * 18 / 2;
            // where the eighteen teeth stand, all of them at once: the phase of their tips
            double Teeth(double z)
            {
                var tips = gear.Vertices.Where(v => Math.Abs(v.Z - z) < 1e-9 && Math.Sqrt(v.X * v.X + v.Y * v.Y) > pitch + 1.99).Select(v => 18 * Math.Atan2(v.Y, v.X)).ToList();
                return Math.Atan2(tips.Sum(Math.Sin), tips.Sum(Math.Cos)) / 18;
            }

            Assert.Equal(0, Math.IEEERemainder(Teeth(15) - Teeth(0) - 15 * Math.Tan(beta) / pitch, 2 * Math.PI / 18), 9);
            // the rack it runs on: its teeth a pitch apart, its flanks at the pressure angle
            var rack = GearGeometry.RackOutline(new GearSpec { Module = 2, Teeth = 5 }, 6);
            Assert.True(Triangulator.SignedArea(rack) > 0);
            var tips = rack.Where(p => Math.Abs(p.Y - 2) < 1e-9).Select(p => p.X).OrderBy(x => x).ToList();
            Assert.Equal(2 * Math.PI, tips[2] - tips[0], 9);   // π·m
        }

        [Theory]
        [InlineData(8, 24, 0.4, 0, 0.05)]
        [InlineData(8, 30, 0, 0, 0.05)]
        [InlineData(20, 40, 0, 0, 0.03)]
        [InlineData(17, 17, 0.2, 0.2, 0.08)]
        [InlineData(12, 50, 0.3, -0.3, 0.1)]
        public void TwoGearsTurnTogetherWithoutCuttingIn(int z1, int z2, double x1, double x2, double play)
        {
            const double m = 1, a = 20 * Math.PI / 180;
            var g1 = new GearSpec { Module = m, Teeth = z1, Shift = x1, Backlash = play };
            var g2 = new GearSpec { Module = m, Teeth = z2, Shift = x2, Backlash = play };
            // the centre distance the shifts ask for: inv α' = inv α + 2·tan α·(x₁ + x₂)/(z₁ + z₂)
            double inv = GearGeometry.Inv(a) + 2 * Math.Tan(a) * (x1 + x2) / (z1 + z2), w = a;
            for (int i = 0; i < 50; i++) w -= (GearGeometry.Inv(w) - inv) / (Math.Tan(w) * Math.Tan(w));
            double centre = m * (z1 + z2) / 2 * Math.Cos(a) / Math.Cos(w);
            var one = GearGeometry.Outline(g1, 60, 30);
            var two = GearGeometry.Outline(g2, 60, 30);

            // how far the second can turn either way before one is in the other
            bool Into(double turn1, double turn2)
            {
                var p1 = one.Select(p => p.Rotated(turn1)).ToList();
                var p2 = two.Select(p => p.Rotated(turn2) + new Vec2(centre, 0)).ToList();
                double reach = g1.TipRadius + 0.2;
                return p2.Any(p => p.Length < reach && Inside(p, p1)) || p1.Any(p => (p - new Vec2(centre, 0)).Length < g2.TipRadius + 0.2 && Inside(p, p2));
            }

            double pitch = 2 * Math.PI / z1, least = double.PositiveInfinity, most = 0;
            for (int s = 0; s < 12; s++)
            {
                double turn1 = pitch * s / 12, turn2 = Math.PI + Math.PI / z2 - turn1 * z1 / z2;
                double Free(int way)
                {
                    double lo = 0, hi = 0.2;   // arc (mm) on the pitch circle
                    if (Into(turn1, turn2)) return -1;
                    for (int i = 0; i < 24; i++)
                    {
                        double mid = (lo + hi) / 2;
                        if (Into(turn1, turn2 + way * mid / g2.PitchRadius)) hi = mid;
                        else lo = mid;
                    }

                    return lo;
                }

                double free = Free(1) + Free(-1);
                least = Math.Min(least, free);
                most = Math.Max(most, free);
            }

            _out.WriteLine($"{z1}/{z2}, shifts {x1}/{x2}, centre {centre:0.0000}: play {least * 1000:0.0} … {most * 1000:0.0} µm, given {play * 1000:0}");
            Assert.InRange(least, play - 0.004, play + 0.004);
            Assert.InRange(most, play - 0.004, play + 0.004);
        }
    }
}
