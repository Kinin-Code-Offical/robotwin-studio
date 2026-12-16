using System;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fsi] The flow side of fluid–structure coupling first: Schäfer and Turek's 2D-1 benchmark (1996), a cylinder of
    /// D 0.1 m at (0.2, 0.2) in a 2.2 × 0.41 m channel, parabolic inflow of mean 0.2 m/s, ν 10⁻³ m²/s (Re 20): its drag
    /// coefficient is 5.57–5.59 and its lift coefficient 0.0104–0.0110.
    /// </summary>
    public class FsiTests
    {
        private readonly ITestOutputHelper _out;

        public FsiTests(ITestOutputHelper output) => _out = output;

        /// <summary>The fraction of the link from (x, y) along (cx, cy) to a circle of radius r about (ox, oy); NaN if it misses.</summary>
        internal static double Ray(double x, double y, int cx, int cy, double ox, double oy, double r)
        {
            double px = x - ox, py = y - oy, a = cx * cx + cy * cy, b = 2 * (px * cx + py * cy), c = px * px + py * py - r * r;
            double disc = b * b - 4 * a * c;
            if (disc < 0) return double.NaN;
            double t = (-b - Math.Sqrt(disc)) / (2 * a);
            return t > 0 && t <= 1 ? t : double.NaN;
        }

        /// <summary>The nearer of two surfaces on a link (NaN: it meets neither).</summary>
        internal static double First(double a, double b) => double.IsNaN(a) ? b : double.IsNaN(b) ? a : Math.Min(a, b);

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void TheCylinderBenchmarksDragIsSchaeferAndTureks()
        {
            const int cells = 20;                 // across the cylinder
            double dx = 0.1 / cells;
            int ny = (int)Math.Round(0.41 / dx), nx = (int)Math.Round(2.2 / dx);
            double umax = 0.05, ubar = 2.0 / 3 * umax, nu = ubar * cells / 20.0;   // Re = ū·D/ν = 20
            var lbm = new Lbm2D(nx, ny, 3 * nu + 0.5, 0) { Bottom = LbmBoundary.Wall, Top = LbmBoundary.Wall, Right = LbmBoundary.Pressure, Smagorinsky = 0 };
            lbm.InletProfile = y => { double eta = (y + 0.5) / ny; return 4 * umax * eta * (1 - eta); };
            double ox = 0.2 / dx - 0.5, oy = 0.2 / dx - 0.5, r = cells / 2.0;   // the walls and the inlet half a cell outside
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    lbm.Solid[lbm.Index(x, y)] = (x - ox) * (x - ox) + (y - oy) * (y - oy) <= r * r;
            lbm.SetWallFractions((x, y, q) => Ray(x, y, Lbm2D.Cx[q], Lbm2D.Cy[q], ox, oy, r));
            lbm.Initialise(0, 0);
            double cd = 0, cl = 0;
            for (int k = 0; k < 40; k++)
            {
                lbm.Step(1000);
                cd = 2 * lbm.BodyFx / (ubar * ubar * cells);
                cl = 2 * lbm.BodyFy / (ubar * ubar * cells);
            }

            _out.WriteLine($"{nx} × {ny}, D {cells} cells, τ {lbm.Tau:0.000}: C_D {cd:0.0000} (5.57–5.59), C_L {cl:0.0000} (0.0104–0.0110)");
            Assert.InRange(cd, 5.57 * 0.98, 5.59 * 1.02);
        }

        /// <summary>
        /// [fsi] Turek and Hron's FSI1 (2006): the same cylinder with an elastic bar 0.35 × 0.02 m behind it (ρ_s 1000 kg/m³,
        /// μ_s 0.5 MPa, ν_s 0.4: E 1.4 MPa) in a 2.5 m channel at a mean 0.2 m/s (Re 20). Coupled both ways until it settles,
        /// the tip A at (0.6, 0.2) lifts 0.8209 mm, and the cylinder and bar together feel 14.295 N/m drag and 0.7638 N/m lift.
        /// The whole bend is a sixth of a cell here; on a grid twice as fine (FSI_CELLS 40) the tip lifts 0.817 mm.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void TurekAndHronsFlapBendsAsTheirBenchmarkSays()
        {
            int cells = int.TryParse(Environment.GetEnvironmentVariable("FSI_CELLS"), out int c) ? c : 20;
            double dx = 0.1 / cells;
            int ny = (int)Math.Round(0.41 / dx), nx = (int)Math.Round(2.5 / dx);
            double umax = 0.05, ubar = 2.0 / 3 * umax, nu = ubar * cells / 20.0;
            double dt = ubar * dx / 0.2;   // the lattice's mean speed is the physical 0.2 m/s
            var lbm = new Lbm2D(nx, ny, 3 * nu + 0.5, 0) { Bottom = LbmBoundary.Wall, Top = LbmBoundary.Wall, Right = LbmBoundary.Pressure, Smagorinsky = 0 };
            lbm.InletProfile = y => { double eta = (y + 0.5) / ny; return 4 * umax * eta * (1 - eta); };
            double L(double m) => m / dx - 0.5;   // a physical coordinate in cells
            double ox = L(0.2), oy = L(0.2), r = 0.05 / dx;
            double root = L(0.2 + Math.Sqrt(0.05 * 0.05 - 0.01 * 0.01)), tip = L(0.6);
            double e = 2 * 0.5e6 * (1 + 0.4), ei = e * Math.Pow(0.02, 3) / (12 * (1 - 0.4 * 0.4));   // a plate in plane strain, as the 2D benchmark is
            var flap = new ElasticFlap2D(lbm, root, tip, L(0.19), L(0.21), dx, dt, 1000, ei);
            flap.Mark();
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    if ((x - ox) * (x - ox) + (y - oy) * (y - oy) <= r * r) lbm.Solid[lbm.Index(x, y)] = true;
            double Fraction(int x, int y, int q) => First(flap.Fraction(x, y, q), Ray(x, y, Lbm2D.Cx[q], Lbm2D.Cy[q], ox, oy, r));
            lbm.SetWallFractions(Fraction);
            lbm.Initialise(0, 0);
            lbm.Step(30000 * cells / 20);
            double change = 1;
            for (int k = 0; k < 30 && change > 2e-6; k++)
            {
                change = flap.Update(0.6);
                flap.Remark();   // a deflection past a cell moves the flap's cells, not only its links' fractions
                _out.WriteLine($"  coupling {k}: tip {flap.TipDeflection * 1000:0.0000} mm, lift {lbm.BodyFy * 1000 * dx * dx * dx / (dt * dt):0.0000} N/m");
                lbm.SetWallFractions(Fraction);
                lbm.Step(2000 * cells / 20);
            }

            double force = 1000 * dx * dx * dx / (dt * dt);   // a lattice momentum a step, one cell deep, per metre of depth: N/m
            double drag = lbm.BodyFx * force, lift = lbm.BodyFy * force, uy = flap.TipDeflection;
            _out.WriteLine($"{nx} × {ny}: tip u_y {uy * 1000:0.0000} mm (0.8209), drag {drag:0.000} N/m (14.295), lift {lift:0.0000} N/m (0.7638); last change {change:E2} m");
            Assert.InRange(drag, 14.295 * 0.97, 14.295 * 1.03);
            Assert.InRange(lift, 0.7638 * 0.95, 0.7638 * 1.05);
            if (cells == 20)
            {
                ValidationRecord.Row("cfd.fsi1-tip", 0.8209, uy * 1000, "mm", 3);
                ValidationRecord.Row("cfd.fsi1-lift", 0.7638, lift, "N/m", 3);
            }

            Assert.InRange(uy, 0.8209e-3 * 0.8, 0.8209e-3 * 1.1);
        }

        /// <summary>
        /// [fsi] Turek and Hron's CFD1: the same cylinder and bar held rigid, mean inflow 0.2 m/s (Re 20): drag 14.29 N/m and
        /// lift 1.119 N/m. The flow side of FSI1 on its own, without the bar bending.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void TheRigidBarsForcesAreTurekAndHronsCfd1()
        {
            const int cells = 20;
            double dx = 0.1 / cells;
            int ny = (int)Math.Round(0.41 / dx), nx = (int)Math.Round(2.5 / dx);
            double umax = 0.05, ubar = 2.0 / 3 * umax, nu = ubar * cells / 20.0, dt = ubar * dx / 0.2;
            var lbm = new Lbm2D(nx, ny, 3 * nu + 0.5, 0) { Bottom = LbmBoundary.Wall, Top = LbmBoundary.Wall, Right = LbmBoundary.Pressure, Smagorinsky = 0 };
            lbm.InletProfile = y => { double eta = (y + 0.5) / ny; return 4 * umax * eta * (1 - eta); };
            double L(double m) => m / dx - 0.5;
            double ox = L(0.2), oy = L(0.2), r = 0.05 / dx;
            var flap = new ElasticFlap2D(lbm, L(0.2 + Math.Sqrt(0.05 * 0.05 - 0.01 * 0.01)), L(0.6), L(0.19), L(0.21), dx, dt, 1000, 1);
            flap.Mark();
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    if ((x - ox) * (x - ox) + (y - oy) * (y - oy) <= r * r) lbm.Solid[lbm.Index(x, y)] = true;
            lbm.SetWallFractions((x, y, q) => First(flap.Fraction(x, y, q), Ray(x, y, Lbm2D.Cx[q], Lbm2D.Cy[q], ox, oy, r)));
            lbm.Initialise(0, 0);
            double drag = 0, lift = 0, force = 1000 * dx * dx * dx / (dt * dt);
            for (int k = 0; k < 40; k++)
            {
                lbm.Step(1000);
                drag = lbm.BodyFx * force;
                lift = lbm.BodyFy * force;
            }

            _out.WriteLine($"rigid bar: drag {drag:0.000} N/m (14.29), lift {lift:0.0000} N/m (1.119)");
            Assert.InRange(drag, 14.29 * 0.98, 14.29 * 1.02);
            Assert.InRange(lift, 1.119 * 0.95, 1.119 * 1.05);
        }

        /// <summary>The lift (N/m) on Turek and Hron's cylinder and bar with the bar held in a given cantilever shape (tip m).</summary>
        internal static (double Drag, double Lift) PrescribedShape(int cells, double tip, bool remark)
        {
            double dx = 0.1 / cells;
            int ny = (int)Math.Round(0.41 / dx), nx = (int)Math.Round(2.5 / dx);
            double umax = 0.05, ubar = 2.0 / 3 * umax, nu = ubar * cells / 20.0, dt = ubar * dx / 0.2;
            var lbm = new Lbm2D(nx, ny, 3 * nu + 0.5, 0) { Bottom = LbmBoundary.Wall, Top = LbmBoundary.Wall, Right = LbmBoundary.Pressure, Smagorinsky = 0 };
            lbm.InletProfile = y => { double eta = (y + 0.5) / ny; return 4 * umax * eta * (1 - eta); };
            double L(double m) => m / dx - 0.5;
            double ox = L(0.2), oy = L(0.2), r = 0.05 / dx;
            var flap = new ElasticFlap2D(lbm, L(0.2 + Math.Sqrt(0.05 * 0.05 - 0.01 * 0.01)), L(0.6), L(0.19), L(0.21), dx, dt, 1000, 1);
            flap.Mark();
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    if ((x - ox) * (x - ox) + (y - oy) * (y - oy) <= r * r) lbm.Solid[lbm.Index(x, y)] = true;
            int n = flap.Deflection.Length;
            for (int k = 0; k < n; k++)
            {
                double xi = (k + 1.0) / n;
                flap.Deflection[k] = tip * xi * xi * (3 - xi) / 2;   // a cantilever under a tip load
            }

            if (remark) flap.Remark();
            lbm.SetWallFractions((x, y, q) => First(flap.Fraction(x, y, q), Ray(x, y, Lbm2D.Cx[q], Lbm2D.Cy[q], ox, oy, r)));
            lbm.Initialise(0, 0);
            lbm.Step(30000 * cells / 20);
            double drag = 0, lift = 0, force = 1000 * dx * dx * dx / (dt * dt);
            for (int k = 0; k < 10; k++)
            {
                lbm.Step(500 * cells / 20);
                drag += lbm.BodyFx * force / 10;
                lift += lbm.BodyFy * force / 10;
            }

            return (drag, lift);
        }

        /// <summary>
        /// [fsi-kose] What the flow does with a bar held bent (a cantilever's tip-load shape), by a sixth of a cell and by a whole one,
        /// against a finite element solution of the same flow (P2–P1, 5300 triangles, which gives Turek and Hron's CFD1 and FSI1 within
        /// 1.2 %). The bend that stayed inside a cell moved the lift by half as much: 0.948.
        /// </summary>
        [Trait("Speed", "Slow")]
        [Theory]
        [InlineData(0.82e-3, 0.7674)]
        [InlineData(5e-3, -1.1032)]
        public void ABentBarMovesTheLiftAsFiniteElementsSay(double tip, double expected)
        {
            var (_, lift) = PrescribedShape(20, tip, true);
            _out.WriteLine($"tip {tip * 1000:0.00} mm: lift {lift:0.0000} N/m ({expected:0.0000})");
            Assert.InRange(lift, expected - 0.05, expected + 0.05);   // of the 1.12 the straight bar has
        }

        /// <summary>
        /// [fsi-kose] A thick plate in a channel, moved towards its middle by parts of a cell: its lift falls in a straight line to nothing
        /// at half a cell, where the two gaps are alike (finite elements: 4696·(1 − 2s) within 1 %). The flow ran through the corners that
        /// lay past the middle of the links across them, and the lift was still 2783 at 0.49 of a cell, and −2783 at 0.51.
        /// </summary>
        [Fact]
        public void APlateMovedByPartOfACellMovesTheFlowAsFar()
        {
            double Lift(double s)
            {
                const int nx = 200, ny = 41;
                const double umax = 0.05, left = 59.5, right = 120.5;
                double bottom = 17.5 + s, top = 21.5 + s;
                var lbm = new Lbm2D(nx, ny, 0.6, 0) { Bottom = LbmBoundary.Wall, Top = LbmBoundary.Wall, Right = LbmBoundary.Pressure, Smagorinsky = 0 };
                lbm.InletProfile = y => { double eta = (y + 0.5) / ny; return 4 * umax * eta * (1 - eta); };
                for (int y = 0; y < ny; y++)
                    for (int x = 60; x <= 120; x++) lbm.Solid[lbm.Index(x, y)] = y > bottom && y < top;
                lbm.SetWallFractions((x, y, q) =>
                {
                    int cx = Lbm2D.Cx[q], cy = Lbm2D.Cy[q];
                    double from = 0, to = 1;
                    foreach (var (a, b) in new[] { (y - top, y + cy - top), (bottom - y, bottom - y - cy), (left - x, left - x - cx), (x - right, x + cx - right) })
                    {
                        if (a > 0 && b > 0) return double.NaN;
                        if (a > 0) from = Math.Max(from, a / (a - b));
                        else if (b > 0) to = Math.Min(to, a / (a - b));
                    }

                    return from > 0 && from < to ? from : double.NaN;
                });
                lbm.Initialise(0, 0);
                lbm.Step(12000);
                return lbm.BodyFy * 1e6;
            }

            foreach (double s in new[] { 0, 0.16, 0.33, 0.49 })
            {
                double lift = Lift(s), expected = 4696 * (1 - 2 * s);
                _out.WriteLine($"{s:0.00} of a cell: {lift:0} ({expected:0})");
                Assert.InRange(Math.Abs(lift - expected) / 4696, 0, 0.16);
            }
        }
    }
}
