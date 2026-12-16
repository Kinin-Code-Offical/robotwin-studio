using System;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [d3-10] Local grid refinement: a fine box nested in a coarse one, its cells half as large and its steps half as long
    /// (acoustic scaling: the lattice velocity is the same in both, the lattice viscosity twice the coarse one). Each coarse
    /// step the fine box takes two; the air entering its faces is the coarse air there, interpolated in space (trilinear)
    /// and in time (between the coarse steps). The body is solid in both; its force is read from the fine box, where its
    /// surface is resolved twice as finely, at a fraction of the cells a uniformly fine box would need. One-way: the
    /// fine solution does not correct the coarse one, so the fine box must hold the body's near wake.
    /// </summary>
    public sealed class LbmNest
    {
        /// <summary>The fine box's first cell, in coarse cells (its lower corner sits on that cell's lower corner).</summary>
        public int X0 { get; }

        public int Y0 { get; }
        public int Z0 { get; }

        public Lbm3D Coarse { get; }
        public Lbm3D Fine { get; }

        private readonly float[] _prevRho, _prevUx, _prevUy, _prevUz;

        /// <summary>
        /// Nests a fine box of <paramref name="cx"/> × <paramref name="cy"/> × <paramref name="cz"/> coarse cells (twice as
        /// many fine ones each way) at (<paramref name="x0"/>, <paramref name="y0"/>, <paramref name="z0"/>) in
        /// <paramref name="coarse"/>, which keeps its own boundaries and solids. Mark the body in <see cref="Fine"/> too.
        /// </summary>
        public LbmNest(Lbm3D coarse, int x0, int y0, int z0, int cx, int cy, int cz)
        {
            if (x0 < 1 || y0 < 1 || z0 < 1 || x0 + cx > coarse.Nx - 1 || y0 + cy > coarse.Ny - 1 || z0 + cz > coarse.Nz - 1)
                throw new ArgumentException("The fine box must lie inside the coarse one, a cell clear of its faces.");
            Coarse = coarse;
            X0 = x0;
            Y0 = y0;
            Z0 = z0;
            Fine = new Lbm3D(2 * cx, 2 * cy, 2 * cz, 0.5 + 2 * (coarse.Tau - 0.5), coarse.Ux0)
            {
                // a world box's force is over the ambient pressure, in the finer one as well: without it a part standing on the ground, no air
                // under it, was pressed down by the whole of the atmosphere the lattice has
                WorldBox = coarse.WorldBox,
                Smagorinsky = coarse.Smagorinsky, Regularized = coarse.Regularized, Nest = new float[4 * 8 * cx * cy * cz]
            };
            int n = coarse.Nx * coarse.Ny * coarse.Nz;
            _prevRho = new float[n];
            _prevUx = new float[n];
            _prevUy = new float[n];
            _prevUz = new float[n];
            for (int z = 0; z < Fine.Nz; z++)
            for (int y = 0; y < Fine.Ny; y++)
            for (int x = 0; x < Fine.Nx; x++)
            {
                var (_, ux, uy, uz) = At(x, y, z, 1);
                Fine.SetCell(x, y, z, ux, uy, uz);
            }
        }

        /// <summary>
        /// The body's force in coarse lattice units (from the fine box: its lattice force / 4), the mean of the last coarse step's two fine ones
        /// ([hava-ince] a moving wall goes on before the first of them, whose push is not the second's).
        /// </summary>
        public double BodyFx { get; private set; }

        public double BodyFy { get; private set; }
        public double BodyFz { get; private set; }

        /// <summary>The fine cell's index containing coarse position (x, y, z), or −1 outside the fine box.</summary>
        public bool InFine(double x, double y, double z) =>
            x >= X0 && y >= Y0 && z >= Z0 && x < X0 + Fine.Nx / 2 && y < Y0 + Fine.Ny / 2 && z < Z0 + Fine.Nz / 2;

        /// <summary>One coarse step and two fine ones.</summary>
        public void Step()
        {
            if (Coarse.Gpu is { } coarse && Fine.Gpu is { } fine && ReferenceEquals(coarse.Device, fine.Device))
            {
                // [hava-hiz] both on one GPU: the coarse air goes into the finer box there
                coarse.KeepLast();
                Coarse.Step();
                (BodyFx, BodyFy, BodyFz) = (0, 0, 0);
                for (int k = 1; k <= 2; k++)
                {
                    fine.Enter(coarse, X0, Y0, Z0, k / 2.0);
                    FineStep();
                }

                return;
            }

            Array.Copy(Coarse.Rho, _prevRho, _prevRho.Length);
            Array.Copy(Coarse.Ux, _prevUx, _prevUx.Length);
            Array.Copy(Coarse.Uy, _prevUy, _prevUy.Length);
            Array.Copy(Coarse.Uz, _prevUz, _prevUz.Length);
            Coarse.Step();
            (BodyFx, BodyFy, BodyFz) = (0, 0, 0);
            for (int k = 1; k <= 2; k++)
            {
                FillFaces(k / 2.0);
                FineStep();
            }
        }

        private void FineStep()
        {
            Fine.Step();
            if (Fine.SumsForces) return;   // [hava-hiz] its own TakeForces has them
            (BodyFx, BodyFy, BodyFz) = (BodyFx + Fine.BodyFx / 8, BodyFy + Fine.BodyFy / 8, BodyFz + Fine.BodyFz / 8);
        }

        /// <summary>[hava-cerceve] Both boxes' air changes speed by the same (<see cref="Lbm3D.Boost"/>; the lattice's speeds are one in both).</summary>
        public void Boost(double dux, double duy, double duz)
        {
            Coarse.Boost(dux, duy, duz);
            Fine.Boost(dux, duy, duz);
        }

        public void Step(int steps)
        {
            for (int i = 0; i < steps; i++) Step();
        }

        private void FillFaces(double t)
        {
            var nest = Fine.Nest!;
            int nx = Fine.Nx, ny = Fine.Ny, nz = Fine.Nz;
            System.Threading.Tasks.Parallel.For(0, nz, z =>
            {
                for (int y = 0; y < ny; y++)
                {
                    bool face = z == 0 || y == 0 || z == nz - 1 || y == ny - 1;
                    for (int x = 0; x < nx; x += face ? 1 : nx - 1) Fill(x, y, z);
                }
            });

            void Fill(int x, int y, int z)
            {
                // the air just outside: half a fine cell beyond the face along each axis the cell touches
                double gx = x + (x == 0 ? -0.5 : x == nx - 1 ? 0.5 : 0), gy = y + (y == 0 ? -0.5 : y == ny - 1 ? 0.5 : 0), gz = z + (z == 0 ? -0.5 : z == nz - 1 ? 0.5 : 0);
                var (rho, ux, uy, uz) = At(gx, gy, gz, t);
                int i = 4 * Fine.Index(x, y, z);
                nest[i] = (float)rho;
                nest[i + 1] = (float)ux;
                nest[i + 2] = (float)uy;
                nest[i + 3] = (float)uz;
            }
        }

        /// <summary>The coarse air at fine position (x, y, z) (fine cell coordinates), <paramref name="t"/> of the way from the last coarse step to this one.</summary>
        private (double Rho, double Ux, double Uy, double Uz) At(double x, double y, double z, double t)
        {
            // fine cell centre (x + ½)/2 in coarse cells from the fine box's corner; coarse cell centres at integer + ½
            double px = X0 + (x + 0.5) / 2 - 0.5, py = Y0 + (y + 0.5) / 2 - 0.5, pz = Z0 + (z + 0.5) / 2 - 0.5;
            int ix = (int)Math.Floor(px), iy = (int)Math.Floor(py), iz = (int)Math.Floor(pz);
            double fx = px - ix, fy = py - iy, fz = pz - iz;
            double rho = 0, ux = 0, uy = 0, uz = 0, wsum = 0, ws = 0, sx = 0, sy = 0, sz = 0;
            var wall = Coarse.WallVelocity;
            var c = Coarse;
            for (int k = 0; k < 8; k++)
            {
                int ax = Math.Max(0, Math.Min(c.Nx - 1, ix + (k & 1))), ay = Math.Max(0, Math.Min(c.Ny - 1, iy + ((k >> 1) & 1))), az = Math.Max(0, Math.Min(c.Nz - 1, iz + ((k >> 2) & 1)));
                int j = c.Index(ax, ay, az);
                double w = ((k & 1) != 0 ? fx : 1 - fx) * (((k >> 1) & 1) != 0 ? fy : 1 - fy) * (((k >> 2) & 1) != 0 ? fz : 1 - fz);
                if (w <= 0) continue;
                if (c.Solid[j])
                {
                    ws += w;
                    if (wall != null) (sx, sy, sz) = (sx + w * wall[3 * j], sy + w * wall[3 * j + 1], sz + w * wall[3 * j + 2]);
                    continue;   // the coarse body's cells hold no air
                }

                rho += w * (_prevRho[j] + t * (c.Rho[j] - _prevRho[j]));
                ux += w * (_prevUx[j] + t * (c.Ux[j] - _prevUx[j]));
                uy += w * (_prevUy[j] + t * (c.Uy[j] - _prevUy[j]));
                uz += w * (_prevUz[j] + t * (c.Uz[j] - _prevUz[j]));
                wsum += w;
            }

            if (wsum < 1e-12) return (1, 0, 0, 0);
            (rho, ux, uy, uz) = (rho / wsum, ux / wsum, uy / wsum, uz / wsum);
            if (ws <= 0) return (rho, ux, uy, uz);
            // [zemin-yasasi] by a wall, half a cell from the last air: the air's speed comes down to the wall's there, as far beyond it as short of it
            return (rho, (wsum - ws) * ux + 2 * sx, (wsum - ws) * uy + 2 * sy, (wsum - ws) * uz + 2 * sz);
        }
    }
}
