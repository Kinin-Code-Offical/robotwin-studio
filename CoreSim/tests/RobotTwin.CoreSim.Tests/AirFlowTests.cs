using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[buhar-hava] The air round a liquid that steams, solved in cells: against what is known of plumes and thermals, and what it must keep.</summary>
    public class AirFlowTests
    {
        private readonly ITestOutputHelper _out;

        public AirFlowTests(ITestOutputHelper output) => _out = output;

        /// <summary>Faces on both sides of 0 (or from 0 up): <paramref name="h"/> apart out to <paramref name="core"/>, then growing up to <paramref name="most"/> times as wide.</summary>
        private static double[] Faces(bool both, double to, double h, double core, double growth, double most)
        {
            var up = new List<double> { 0 };
            for (double w = h; up[up.Count - 1] < to; up.Add(up[up.Count - 1] + w))
                if (up[up.Count - 1] >= core) w = Math.Min(most * h, w * growth);
            return both ? up.Skip(1).Select(x => -x).Reverse().Concat(up).ToArray() : up.ToArray();
        }

        private static IEnumerable<(int I, int J, int K, int C, Vec3 At)> Cells(AirFlow air)
        {
            for (int k = 1; k <= air.Nz; k++)
                for (int j = 1; j <= air.Ny; j++)
                    for (int i = 1; i <= air.Nx; i++) yield return (i, j, k, air.At(i, j, k), air.Middle(i, j, k));
        }

        /// <summary>A box of air over a floor, what it carries being its own lightness.</summary>
        private static AirFlow OverAFloor(double[] x, double[] z)
        {
            var air = new AirFlow(x, x, z, 1);
            air.Tells[0] = 1e-5f;
            foreach (var (_, _, k, c, _) in Cells(air))
                if (k == 1) air.Air[c] = 0;
            air.Shut(null);
            return air;
        }

        private static void Step(AirFlow air, double dt) => air.Step(dt, () => Array.Copy(air.Fields[0], air.Lightness, air.Length));

        /// <summary>
        /// [buhar-hava] A steady plume over a warm disc takes in air and slows as Morton, Taylor and Turner (1956) have it. Their
        /// equations (top-hat: dQ/dz = 2α·√(π·M), dM/dz = F·Q/M, F = g′·Q the same at every height) are followed from where the
        /// plume has formed (a third of a metre up) to 0.8 m with the entrainment measured in plumes, α = 0.11 (0.10–0.12): its
        /// width and speed there are theirs, its flux of buoyancy is what the disc gives, its own α lies in the measured range.
        /// </summary>
        [Fact]
        public void APlumeTakesInAirAndSlowsAsMeasuredPlumesDo()
        {
            const double r0 = 0.032, g = 9.81, buoyancy = 2e-3, dt = 0.05;
            var air = OverAFloor(Faces(true, 0.4, 8e-3, 0.04, 1.15, 2.5), Faces(false, 0.95, 8e-3, 0.06, 1.09, 2));
            var disc = Cells(air).Where(q => q.K == 2 && q.At.X * q.At.X + q.At.Y * q.At.Y < r0 * r0).ToList();
            double area = disc.Sum(q => (double)air.Dx[q.I] * air.Dy[q.J]);
            var (up, carried) = (new double[air.Length], new double[air.Length]);
            var dice = new Random(5);
            int n = 0;
            for (int s = 0; s < 180; s++)
            {
                foreach (var q in disc) air.Feed(q.C, 0, 2 * dice.NextDouble() * buoyancy / g / area / air.Dz[2]);
                Step(air, dt);
                air.Fed();
                if (s * dt < 4) continue;
                n++;
                foreach (var (_, _, _, c, _) in Cells(air))
                {
                    double w = air.VelocityIn(c).Z;
                    up[c] += w;
                    carried[c] += w * air.Fields[0][c];
                }
            }

            var rows = new List<(double Z, double Q, double M, double F)>();
            foreach (var layer in Cells(air).GroupBy(q => q.K))
            {
                double top = layer.Max(q => up[q.C]), flow = 0, push = 0, lift = 0;
                foreach (var q in layer)
                {
                    double a = (double)air.Dx[q.I] * air.Dy[q.J], w = up[q.C] / n;
                    lift += carried[q.C] / n * a * g;
                    if (up[q.C] < 0.05 * top) continue;   // (the air drawn in round it is not the plume's)
                    flow += w * a;
                    push += w * w * a;
                }

                rows.Add((layer.First().At.Z, flow, push, lift));
            }

            var from = rows.First(r => r.Z > 0.33);
            var to = rows.Last(r => r.Z < 0.8);
            const double alpha = 0.11;
            double qz = from.Q, mz = from.M, step = 1e-3;
            for (double z = from.Z; z < to.Z - 1e-9; z += step)
            {
                double h = Math.Min(step, to.Z - z);
                (qz, mz) = (qz + h * 2 * alpha * Math.Sqrt(Math.PI * mz), mz + h * buoyancy * qz / mz);
            }

            double b = to.Q / Math.Sqrt(Math.PI * to.M), w1 = to.M / to.Q, bt = qz / Math.Sqrt(Math.PI * mz), wt = mz / qz;
            var between = rows.Where(r => r.Z >= from.Z && r.Z <= to.Z).ToList();
            double own = (to.Q - from.Q) / between.Zip(between.Skip(1), (p, q) => (q.Z - p.Z) * (Math.Sqrt(Math.PI * p.M) + Math.Sqrt(Math.PI * q.M))).Sum();
            double flux = between.Average(r => r.F) / buoyancy;
            _out.WriteLine($"{air.Nx}×{air.Ny}×{air.Nz} cells; at {to.Z * 1000:F0} mm: half width {b * 1000:F1} mm (theory {bt * 1000:F1}), speed {w1:F3} m/s ({wt:F3}); α {own:F3}; buoyancy flux {flux:F3} of the disc's");
            ValidationRecord.Cells("vap.plume", ValidationRecord.Text("{0} mm; {1} m/s", "{0} mm; {1} m/s", ValidationRecord.Num(bt * 1000, "0"), ValidationRecord.Num(wt, "0.000")),
                ValidationRecord.Text("{0} mm; {1} m/s (α {2})", "{0} mm; {1} m/s (α {2})", ValidationRecord.Num(b * 1000, "0"), ValidationRecord.Num(w1, "0.000"), ValidationRecord.Num(own, "0.000")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Text("{0}; {1}", "{0}; {1}", ValidationRecord.Pct((b / bt - 1) * 100, "+0.0"), ValidationRecord.Pct((w1 / wt - 1) * 100, "+0.0")));
            Assert.InRange(b / bt, 0.9, 1.1);
            Assert.InRange(w1 / wt, 0.9, 1.1);
            Assert.InRange(own, 0.095, 0.13);
            Assert.InRange(flux, 0.93, 1.07);
        }

        /// <summary>
        /// [buhar-hava] A ball of warm air let go rises as a thermal: it widens in step with its height (r = α·z, α 0.2–0.35 in
        /// Scorer's 1957 tank and those after it) and, its buoyancy kept, its height's square grows evenly with time.
        /// </summary>
        [Fact]
        public void AThermalWidensWithItsHeightAndClimbsAsTheRootOfTime()
        {
            const double r0 = 0.04, light = 0.2, dt = 0.05;
            var air = OverAFloor(Faces(true, 0.4, 0.01, 0.1, 1.1, 2), Faces(false, 1.2, 0.01, 0.3, 1.05, 2));
            var start = new Vec3(0, 0, 0.07);
            foreach (var (_, _, _, c, at) in Cells(air))
                if ((at - start).Length < r0) air.Fields[0][c] = air.Lightness[c] = (float)light;
            double put = air.Total(air.Fields[0]);
            var track = new List<(double T, double Z, double R)>();
            for (int s = 1; s <= 50; s++)
            {
                Step(air, dt);
                double all = 0, z = 0, across = 0;
                foreach (var (_, _, _, c, at) in Cells(air))
                {
                    double m = air.Fields[0][c] * (double)air.Volume[c];
                    all += m;
                    z += m * at.Z;
                    across += m * (at.X * at.X + at.Y * at.Y);
                }

                // (an even ball's: ⟨x² + y²⟩ = 2/5 · R²)
                track.Add((s * dt, z / all, Math.Sqrt(2.5 * across / all)));
            }

            double kept = air.Total(air.Fields[0]) / put;
            var rise = track.Where(p => p.Z > 0.25 && p.Z < 0.8).ToList();
            static (double Slope, double At, double Fit) Line(IReadOnlyList<(double X, double Y)> p)
            {
                double mx = p.Average(q => q.X), my = p.Average(q => q.Y), sxy = p.Sum(q => (q.X - mx) * (q.Y - my)), sxx = p.Sum(q => (q.X - mx) * (q.X - mx)), syy = p.Sum(q => (q.Y - my) * (q.Y - my));
                return (sxy / sxx, my - sxy / sxx * mx, sxy * sxy / (sxx * syy));
            }

            var wide = Line(rise.Select(p => (p.Z, p.R)).ToList());
            double origin = -wide.At / wide.Slope;   // where it would have been a point
            var climb = Line(rise.Select(p => (p.T, (p.Z - origin) * (p.Z - origin))).ToList());
            _out.WriteLine($"r = {wide.Slope:F3}·(z − {origin * 1000:F0} mm), fit {wide.Fit:F4}; (z − z₀)² against t: fit {climb.Fit:F4}; kept {kept:F6}; " + string.Join(" ", track.Where((_, i) => i % 5 == 4).Select(p => $"{p.T:F2}s:{p.Z * 1000:F0}/{p.R * 1000:F0}mm")));
            ValidationRecord.Cells("vap.thermal", ValidationRecord.Cell.Of("0,2–0,35; 1", "0.2–0.35; 1"), ValidationRecord.Text("{0}; {1}", "{0}; {1}", ValidationRecord.Num(wide.Slope, "0.00"), ValidationRecord.Num(climb.Fit, "0.000")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(wide.Slope, 0.18, 0.36);
            Assert.True(wide.Fit > 0.98, "it widens in step with its height");
            Assert.True(climb.Fit > 0.99, "its height's square grows evenly with time");
            Assert.InRange(kept, 1 - 1e-4, 1 + 1e-4);   // (what is next to nothing is dropped; the world keeps its own books)
        }

        /// <summary>
        /// [buhar-hava] However hard air is fed into and drawn out of cells beside each other, in corners and dead ends, what it
        /// carries stays between nothing and what is fed: 30 boxes of random walls, sources and sinks, up to three times a cell's
        /// own volume a step. (Carried along the axes one after the other, a cell that two of them emptied at once went below
        /// nothing before the third filled it, and the steam of a finely resolved boiling glass was lost in 0.3 s.)
        /// </summary>
        [Fact]
        public void StrongSourcesNeverBreakIt()
        {
            double highest = 0, lowest = 0, fastest = 0;
            for (int seed = 0; seed < 30; seed++)
            {
                var dice = new Random(seed);
                double[] Random(int n)
                {
                    var f = new double[n + 1];
                    for (int i = 1; i <= n; i++) f[i] = f[i - 1] + 0.004 + 0.01 * dice.NextDouble();
                    return f;
                }

                var air = new AirFlow(Random(12), Random(10), Random(14), 1);
                air.Tells[0] = 1e-6f;
                foreach (var (_, _, _, c, _) in Cells(air))
                    if (dice.NextDouble() < 0.15) air.Air[c] = 0;
                var shut = new HashSet<(int, int)>();
                foreach (var (_, _, _, c, _) in Cells(air))
                    for (int a = 0; a < 3; a++)
                        if (dice.NextDouble() < 0.1) shut.Add((a, c));
                air.Shut((a, c) => shut.Contains((a, c)));
                var all = Cells(air).Where(q => air.Air[q.C] > 0).ToList();
                for (int s = 0; s < 30; s++)
                {
                    for (int n = 0; n < 12; n++)
                    {
                        var q = all[dice.Next(all.Count)];
                        double rate = (dice.NextDouble() * 4 - 1) / 0.05;   // of its volume a second: from −1 to 3 a step
                        if (air.ShutIn(q.C)) continue;                      // (nothing flows into a room with no way out)
                        air.Draw(q.C, rate * air.Volume[q.C]);
                        if (rate > 0) air.Feed(q.C, 0, rate);
                    }

                    Step(air, 0.05);
                    air.Fed();
                    Assert.True(double.IsFinite(air.Error) && double.IsFinite(air.Total(air.Fields[0])), $"seed {seed}, step {s}");
                    foreach (var (_, _, _, c, _) in all)
                    {
                        highest = Math.Max(highest, air.Fields[0][c]);
                        lowest = Math.Min(lowest, air.Fields[0][c]);
                        fastest = Math.Max(fastest, air.VelocityIn(c).Length);
                    }
                }
            }

            _out.WriteLine($"between {lowest:F4} and {highest:F3} of what is fed; fastest {fastest:F2} m/s");
            Assert.InRange(lowest, -1e-4, 0);
            Assert.InRange(highest, 0.9, 1.6);   // (a sink beside a dead end thickens what it leaves behind)
        }

        /// <summary>
        /// [buhar-hava] What the air carries is neither made nor lost: what comes into a box is in it or has left by its sides; and
        /// walls thinner than the cells hold it all: a warm source in a closed box within the box fills that and nothing else,
        /// and the box's air outside stays as still as it was.
        /// </summary>
        [Fact]
        public void ThinWallsHoldTheAirAndNothingIsLost()
        {
            var x = Enumerable.Range(0, 21).Select(i => -0.1 + 0.01 * i).ToArray();
            foreach (bool open in new[] { false, true })
            {
                var air = new AirFlow(x, x, x, 1) { Wind = new Vec3(open ? 0.1 : 0, 0, 0) };
                air.Tells[0] = 1e-5f;
                // a sheet with no thickness at each side of 6 × 6 × 6 cm round the middle; one of them away when it is open
                bool In(int i) => i >= 8 && i <= 13;
                bool Sheet(int axis, int c)
                {
                    int k = c / air.StrideZ, j = c % air.StrideZ / air.StrideY, i = c % air.StrideY;
                    var (a, b, d) = axis == 0 ? (i, j, k) : axis == 1 ? (j, i, k) : (k, i, j);
                    return (a == 8 || a == 14 && !(open && axis == 0)) && In(b) && In(d);
                }

                air.Shut(Sheet);
                air.Fill(air.Wind);
                int source = air.At(10, 10, 9);
                double put = 0, gone = 0, worst = 0;
                for (int s = 0; s < 60; s++)
                {
                    air.Feed(source, 0, 2);
                    put += 2 * 0.05 * air.Volume[source];
                    Step(air, 0.05);
                    air.Fed();
                    for (int q = 0; q < 6; q++) gone += air.Left[0, q];
                    worst = Math.Max(worst, air.Error);
                }

                double inside = 0, outside = 0, fastest = 0;
                foreach (var (i, j, k, c, _) in Cells(air))
                    if (In(i) && In(j) && In(k)) inside += air.Fields[0][c] * (double)air.Volume[c];
                    else
                    {
                        outside += Math.Abs(air.Fields[0][c]) * air.Volume[c];
                        fastest = Math.Max(fastest, air.VelocityIn(c).Length);
                    }

                _out.WriteLine($"{(open ? "open on one side, in a wind" : "closed")}: put {put:E4}, inside {inside:E4}, outside {outside:E4}, left the box {gone:E4}; off by {(inside + outside + gone) / put - 1:E1}; fastest outside {fastest:F4} m/s; volume kept to {worst:E1} of a cell");
                Assert.Equal(open, !air.ShutIn(source));
                Assert.InRange((inside + outside + gone) / put, 1 - 1e-4, 1 + 1e-4);
                Assert.True(worst < 2 * air.Tolerance, "the flow keeps its volume");
                if (open) Assert.True(outside + gone > 0.2 * put, "and leaves by the open side");
                else
                {
                    Assert.Equal(0, outside);
                    Assert.True(fastest < 1e-3, "nothing moves outside it");   // (the pressure is solved to 0.3 % of a cell)
                }
            }
        }
    }
}
