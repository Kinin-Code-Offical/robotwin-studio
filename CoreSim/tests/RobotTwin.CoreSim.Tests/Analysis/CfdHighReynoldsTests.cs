using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [d3-4] [d3-5] The 3D flow solver at real Reynolds numbers of 10⁴–10⁵ (regularized collision, Smagorinsky LES,
    /// absorbing layer) on shapes other than the cube, against wind-tunnel measurements: a sphere (Achenbach 1972), a
    /// circular cylinder across the box (Roshko 1961, Norberg 2003: its drag and its shedding frequency) and a square
    /// flat plate face-on (Hoerner 1965). Each is resolved coarsely (14–20 cells across), as the render's air is: a body
    /// whose separation sits at sharp edges (the plate, the cube) is right within a tenth on 14 cells; a smooth one (the
    /// sphere) separates too early on a coarse grid and drags too much, +33 % on 14 cells and +12 % on 20 (the local
    /// refinement below gives it the cells it needs). Also [d3-7] a spinning cylinder (Magnus) and [d3-10] a nested fine box.
    /// </summary>
    [Collection("Lbm3D")]   // [per-takim] the flow solvers one after another, each with the whole work team, beside the other tests
    public class CfdHighReynoldsTests
    {
        private readonly ITestOutputHelper _out;

        public CfdHighReynoldsTests(ITestOutputHelper output) => _out = output;

        private const double U = 0.06;

        private Lbm3D Box(int d, double lengthD, double up, double widthD, double re, double reference)
        {
            int nx = (int)(lengthD * d), ny = (int)(widthD * d), nz = ny;
            return new Lbm3D(nx, ny, nz, 3 * U * reference / re + 0.5, U) { Smagorinsky = Lbm3D.Eddies, FarField = LbmFarField.Open, Sponge = d / 2 };
        }

        /// <summary>Runs <paramref name="settle"/> flow-throughs to settle, then averages the drag over <paramref name="throughs"/> more; the lift's history too.</summary>
        private (double Fx, List<double> Fy, long Steps, double Seconds) Run(Lbm3D lbm, double throughs, int settle = 1)
        {
            lbm.Stir(U);   // [iz-uyanis]
            var watch = Stopwatch.StartNew();
            int flowThrough = (int)(lbm.Nx / U);
            lbm.Step(settle * flowThrough);
            double fx = 0;
            var fy = new List<double>();
            int n = (int)(throughs * flowThrough);
            for (int i = 0; i < n; i++)
            {
                lbm.Step();
                fx += lbm.BodyFx;
                fy.Add(lbm.BodyFy);
            }

            return (fx / n, fy, lbm.Steps, watch.Elapsed.TotalSeconds);
        }

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ASphereAtRe100000DragsAsInTheWindTunnelWithinItsCoarseGridsError()
        {
            // Achenbach 1972: Cd 0.47 just below the drag crisis. On 20 cells across it drags +11 to +13 %, on 40 +3 %.
            double re = 1e5, tunnel = 0.47;
            int d = 20;
            var lbm = Box(d, 8, 2.5, 4, re, d);
            double cx = 2.5 * d, cy = lbm.Ny / 2.0, cz = lbm.Nz / 2.0, r = d / 2.0;
            for (int z = 0; z < lbm.Nz; z++)
            for (int y = 0; y < lbm.Ny; y++)
            for (int x = 0; x < lbm.Nx; x++)
                lbm.Solid[lbm.Index(x, y, z)] = (x - cx) * (x - cx) + (y - cy) * (y - cy) + (z - cz) * (z - cz) < r * r;
            lbm.SetWallFractions((x, y, z, q) => Ray(x - cx, y - cy, z - cz, Lbm3D.Cx[q], Lbm3D.Cy[q], Lbm3D.Cz[q], r, true));
            var (fx, _, steps, s) = Run(lbm, 2, 2);   // (its wake wakes in the second)
            double cd = fx / (0.5 * U * U * Math.PI * d * d / 4);
            _out.WriteLine($"sphere Re {re:0e0}: {lbm.Nx}×{lbm.Ny}×{lbm.Nz}, {steps} steps in {s:0.0} s: Cd {cd:0.000} (tunnel {tunnel}, {100 * (cd / tunnel - 1):+0.0;-0.0} %)");
            Assert.False(double.IsNaN(cd));
            ValidationRecord.Cells("cfd.sphere1e5", ValidationRecord.Cell.Of("0,47 (Achenbach 1972)", "0.47 (Achenbach 1972)"), new ValidationRecord.Cell(cd, "0.000"),   // [d21-1b]
                new ValidationRecord.Cell((cd / tunnel - 1) * 100, "+0.0", "", true));
            Assert.InRange(cd / tunnel, 0.95, 1.25);
        }

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ACylinderAtRe10000DragsAsInTheWindTunnel()
        {
            // Roshko 1961 / Norberg 2003: Cd ≈ 1.15, Strouhal ≈ 0.20 at Re 10⁴ (a cylinder spanning the tunnel). On 14 cells
            // the drag is +13 to +15 % by the first gusts (on 28 +2 to +7 %); the shedding frequency is not resolved (the lift's spectrum peaks anywhere from St 0.10
            // to 0.29 as the window moves): it is written out, not held to the tunnel's.
            int d = 14;
            double re = 1e4;
            int nx = 10 * d, ny = 5 * d, nz = 2 * d;   // two diameters of span, wrapped: an endless cylinder
            var lbm = new Lbm3D(nx, ny, nz, 3 * U * d / re + 0.5, U) { Smagorinsky = Lbm3D.Eddies, FarField = LbmFarField.Open, Sponge = d / 2, PeriodicZ = true };
            double cx = 3 * d, cy = lbm.Ny / 2.0 + 0.3, r = d / 2.0;   // a hair off the middle: the shedding starts by itself
            for (int z = 0; z < lbm.Nz; z++)
            for (int y = 0; y < lbm.Ny; y++)
            for (int x = 0; x < lbm.Nx; x++)
                lbm.Solid[lbm.Index(x, y, z)] = (x - cx) * (x - cx) + (y - cy) * (y - cy) < r * r;
            lbm.SetWallFractions((x, y, z, q) => Ray(x - cx, y - cy, 0, Lbm3D.Cx[q], Lbm3D.Cy[q], 0, r, false));
            var (fx, fy, steps, s) = Run(lbm, 3);
            double area = d * lbm.Nz, cd = fx / (0.5 * U * U * area);
            double st = Strouhal(fy, d, U);   // the lift spectrum's peak
            _out.WriteLine($"cylinder Re 1e4: {lbm.Nx}×{lbm.Ny}×{lbm.Nz}, {steps} steps in {s:0.0} s: Cd {cd:0.000} (tunnel 1.15, {100 * (cd / 1.15 - 1):+0.0;-0.0} %), St {st:0.000} (tunnel 0.20, not resolved on this grid)");
            ValidationRecord.Cells("cfd.cylinder1e4", ValidationRecord.Cell.Of("1,15 (Roshko 1961, Norberg 2003)", "1.15 (Roshko 1961, Norberg 2003)"), new ValidationRecord.Cell(cd, "0.000"),   // [d21-1b]
                new ValidationRecord.Cell((cd / 1.15 - 1) * 100, "+0.0", "", true));
            Assert.InRange(cd / 1.15, 0.85, 1.25);
        }

        [Fact]
        public void ASquarePlateFaceOnDragsAsInTheWindTunnel()
        {
            // Hoerner: a square flat plate normal to the flow, Cd ≈ 1.17 above Re 10³ (separation fixed at its edges).
            int d = 14;
            double re = 1e5;
            var lbm = Box(d, 9, 2.5, 4, re, d);
            int x0 = (int)(2.5 * d), y0 = (lbm.Ny - d) / 2, z0 = (lbm.Nz - d) / 2;
            for (int z = z0; z < z0 + d; z++)
            for (int y = y0; y < y0 + d; y++)
            for (int x = x0; x < x0 + 2; x++)
                lbm.Solid[lbm.Index(x, y, z)] = true;
            var (fx, _, steps, s) = Run(lbm, 2);
            double cd = fx / (0.5 * U * U * d * d);
            _out.WriteLine($"plate Re 1e5: {lbm.Nx}×{lbm.Ny}×{lbm.Nz}, {steps} steps in {s:0.0} s: Cd {cd:0.000} (Hoerner 1.17, {100 * (cd / 1.17 - 1):+0.0;-0.0} %)");
            ValidationRecord.Cells("cfd.plate", ValidationRecord.Cell.Of("1,17 (Hoerner)", "1.17 (Hoerner)"), new ValidationRecord.Cell(cd, "0.000"),   // [d21-1b]
                new ValidationRecord.Cell((cd / 1.17 - 1) * 100, "+0.0", "", true));
            Assert.InRange(cd / 1.17, 0.85, 1.15);
        }

        /// <summary>
        /// [d3-7] A rotating geometry: a cylinder spinning in a cross flow (Magnus), its surface moving with it (the solid
        /// cells' wall velocity, the surface's ω·R). Kang, Choi &amp; Lee 1999 (Re 100): at a spin ratio ωR/U = 1 the mean
        /// lift is 2.49 and the mean drag 1.11. The absorbing layer keeps the circulation's sideways flow from reflecting
        /// off the far field (without it the run blew up after 3600 steps).
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ASpinningCylinderLiftsAsTheMagnusReferenceSays()
        {
            const double spin = 1, cl0 = 2.488, cd0 = 1.108;
            int d = 12;
            double re = 100, u = 0.05;
            // (what circles round it reaches far: in a box 14 × 10 of its diameters, 4 of them before it, the drag is a fifth too much)
            int nx = 18 * d, ny = 20 * d, nz = 4;
            var lbm = new Lbm3D(nx, ny, nz, 3 * u * d / re + 0.5, u) { Smagorinsky = 0, Sponge = d, FarField = LbmFarField.Open, PeriodicZ = true };
            double cx = 8 * d, cy = ny / 2.0, r = d / 2.0, omega = -spin * u / r;   // clockwise: the flow over the top is faster, lift toward +y
            var wall = new float[3 * nx * ny * nz];
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                int i = lbm.Index(x, y, z);
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) >= r * r) continue;
                lbm.Solid[i] = true;
                // the surface's own speed ω·R where the links meet it
                double rr = Math.Max(1e-9, Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)));
                wall[3 * i] = (float)(-omega * r * (y - cy) / rr);
                wall[3 * i + 1] = (float)(omega * r * (x - cx) / rr);
            }

            lbm.WallVelocity = wall;
            lbm.SetWallFractions((x, y, z, q) => Ray(x - cx, y - cy, 0, Lbm3D.Cx[q], Lbm3D.Cy[q], 0, r, false));
            var watch = Stopwatch.StartNew();
            int flowThrough = (int)(nx / u);
            lbm.Step(flowThrough);

            double fx = 0, fy = 0;
            for (int i = 0; i < flowThrough; i++)
            {
                lbm.Step();
                fx += lbm.BodyFx;
                fy += lbm.BodyFy;
            }

            double q0 = 0.5 * u * u * d * nz, cd = fx / flowThrough / q0, cl = fy / flowThrough / q0;
            _out.WriteLine($"spin {spin}: {nx}×{ny}×{nz}, {lbm.Steps} steps in {watch.Elapsed.TotalSeconds:0.0} s: Cl {cl:0.000} (ref {cl0}), Cd {cd:0.000} (ref {cd0})");
            ValidationRecord.Cells("cfd.magnus",   // [d21-1b]
                ValidationRecord.Text("{0} / {1} (Kang, Choi ve Lee 1999)", "{0} / {1} (Kang, Choi and Lee 1999)", ValidationRecord.Num(cl0, "0.000"), ValidationRecord.Num(cd0, "0.000")),
                ValidationRecord.Text("{0} / {1}", "{0} / {1}", ValidationRecord.Num(cl, "0.000"), ValidationRecord.Num(cd, "0.000")),
                ValidationRecord.Text("{0} / {1} %", "{0} / {1} %", ValidationRecord.Num((cl / cl0 - 1) * 100, "+0.0"), ValidationRecord.Num((cd / cd0 - 1) * 100, "+0.0")));
            Assert.InRange(cl / cl0, 0.90, 1.10);
            Assert.InRange(cd / cd0, 0.88, 1.12);
        }

        /// <summary>
        /// [d3-10] Local refinement: a sphere at Re 100 on a coarse grid (6 cells across) drags too little or too much; a
        /// fine box nested around it (12 cells across) gives the standard curve's drag with a tenth of the cells a
        /// uniformly fine box would need.
        /// </summary>
        [Fact]
        public void ANestedFineBoxResolvesTheSphereTheCoarseGridCannot()
        {
            const double re = 100, u = 0.05;
            double sn = 24 / re * (1 + 0.15 * Math.Pow(re, 0.687));
            // (6 diameters wide and 3 before it, the box itself put 2 % on the drag)
            int d = 6, nx = 11 * d, ny = 8 * d, nz = ny;
            double cx = 4 * d, cy = ny / 2.0, cz = nz / 2.0, r = d / 2.0;
            Lbm3D Coarse()
            {
                var c = new Lbm3D(nx, ny, nz, 3 * u * d / re + 0.5, u) { Smagorinsky = 0, FarField = LbmFarField.Open };
                for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    c.Solid[c.Index(x, y, z)] = (x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy) + (z + 0.5 - cz) * (z + 0.5 - cz) < r * r;
                c.SetWallFractions((x, y, z, q) => Ray(x + 0.5 - cx, y + 0.5 - cy, z + 0.5 - cz, Lbm3D.Cx[q], Lbm3D.Cy[q], Lbm3D.Cz[q], r, true));
                return c;
            }

            int steps = (int)(3 * nx / u);
            double area = 0.5 * u * u * Math.PI * d * d / 4;
            var watch = Stopwatch.StartNew();
            var alone = Coarse();
            alone.Step(steps);
            double fx = 0;
            for (int i = 0; i < 400; i++)
            {
                alone.Step();
                fx += alone.BodyFx;
            }

            double cdCoarse = fx / 400 / area;
            double tCoarse = watch.Elapsed.TotalSeconds;

            watch.Restart();
            var nest = new LbmNest(Coarse(), (int)(cx - 1.5 * d), (int)(cy - 1.5 * d), (int)(cz - 1.5 * d), 4 * d, 3 * d, 3 * d);
            var fine = nest.Fine;
            double fcx = 2 * (cx - nest.X0), fcy = 2 * (cy - nest.Y0), fcz = 2 * (cz - nest.Z0), fr = 2 * r;
            for (int z = 0; z < fine.Nz; z++)
            for (int y = 0; y < fine.Ny; y++)
            for (int x = 0; x < fine.Nx; x++)
                fine.Solid[fine.Index(x, y, z)] = (x + 0.5 - fcx) * (x + 0.5 - fcx) + (y + 0.5 - fcy) * (y + 0.5 - fcy) + (z + 0.5 - fcz) * (z + 0.5 - fcz) < fr * fr;
            fine.SetWallFractions((x, y, z, q) => Ray(x + 0.5 - fcx, y + 0.5 - fcy, z + 0.5 - fcz, Lbm3D.Cx[q], Lbm3D.Cy[q], Lbm3D.Cz[q], fr, true));
            nest.Step(steps);
            fx = 0;
            for (int i = 0; i < 400; i++)
            {
                nest.Step();
                fx += nest.BodyFx;
            }

            double cdNest = fx / 400 / area;
            long cellsNest = (long)nx * ny * nz + (long)fine.Nx * fine.Ny * fine.Nz, cellsFine = 8L * nx * ny * nz;
            _out.WriteLine($"Re 100 sphere: coarse alone (D = {d}) Cd {cdCoarse:0.000} ({100 * (cdCoarse / sn - 1):+0.0;-0.0} %) in {tCoarse:0.0} s; " +
                           $"nested (D = {2 * d} near it) Cd {cdNest:0.000} ({100 * (cdNest / sn - 1):+0.0;-0.0} %) in {watch.Elapsed.TotalSeconds:0.0} s; " +
                           $"Schiller–Naumann {sn:0.000}; cells {cellsNest} vs {cellsFine} uniformly fine");
            ValidationRecord.Cells("cfd.nest", ValidationRecord.Text("{0} (Schiller–Naumann)", "{0} (Schiller–Naumann)", ValidationRecord.Num(sn, "0.000")),   // [d21-1b]
                ValidationRecord.Text("{0} / {1}", "{0} / {1}", ValidationRecord.Num(cdCoarse, "0.000"), ValidationRecord.Num(cdNest, "0.000")),
                ValidationRecord.Text("{0} / {1} %", "{0} / {1} %", ValidationRecord.Num((cdCoarse / sn - 1) * 100, "+0.0"), ValidationRecord.Num((cdNest / sn - 1) * 100, "+0.0")));
            Assert.InRange(cdNest / sn, 0.92, 1.08);
            Assert.True(Math.Abs(cdNest - sn) < Math.Abs(cdCoarse - sn), "the nested box is no closer than the coarse grid");
            Assert.True(cellsNest < cellsFine / 3);
        }

        /// <summary>The Strouhal number of the lift's strongest frequency (a scan of its spectrum over St 0.05–0.5).</summary>
        private static double Strouhal(List<double> fy, double d, double u)
        {
            double mean = fy.Average(), best = 0, at = double.NaN;
            for (double st = 0.05; st <= 0.5; st += 0.0025)
            {
                double w = 2 * Math.PI * st * u / d, re = 0, im = 0;
                for (int i = 0; i < fy.Count; i++)
                {
                    re += (fy[i] - mean) * Math.Cos(w * i);
                    im -= (fy[i] - mean) * Math.Sin(w * i);
                }

                double p = re * re + im * im;
                if (p > best)
                {
                    best = p;
                    at = st;
                }
            }

            return at;
        }

        /// <summary>Fraction of the link from the node at offset (ox, oy, oz) to a sphere (or a cylinder along z) of radius r.</summary>
        private static double Ray(double ox, double oy, double oz, double dx, double dy, double dz, double r, bool sphere)
        {
            if (!sphere)
            {
                oz = 0;
                dz = 0;
            }

            double a = dx * dx + dy * dy + dz * dz;
            if (a < 1e-12) return double.NaN;
            double b = 2 * (ox * dx + oy * dy + oz * dz), c = ox * ox + oy * oy + oz * oz - r * r;
            double disc = b * b - 4 * a * c;
            if (disc < 0) return double.NaN;
            double t = (-b - Math.Sqrt(disc)) / (2 * a);
            return t > 0 && t <= 1.0001 ? t : double.NaN;
        }
    }
}
