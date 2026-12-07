using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-yuzey-modeli] Divergence-free SPH (Bender and Koschier, "Divergence-Free Smoothed Particle Hydrodynamics", 2015;
    /// 2017): the pressure solved at the velocity level, twice a substep. First the velocity field is made free of
    /// divergence (Dρ/Dt = 0, only where it compresses); then gravity, viscosity and surface tension act; then the density the
    /// velocities would leave at the substep's end is brought back to the rest density (only where it is over). Each is a
    /// Jacobi iteration on κ, with the stiffness factor α_i = 1/(|Σ_j m/ρ0 ∇W_ij|² + Σ_j |m/ρ0 ∇W_ij|²) (walls by their
    /// density maps, as the position-based solver has them), until the mean error is under its tolerance. The positions then
    /// move by the velocities. A position-based projection takes the velocities from the moves it corrects, and dissipated
    /// the more the longer the step: a stretched weightless drop barely moved at 1 ms substeps.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>[sivi-yuzey-modeli] The pressure solved at the velocity level (DFSPH) instead of as a position constraint (PBF).</summary>
        public bool DivergenceFree { get; set; }

        /// <summary>[sivi-yuzey-modeli] The density solve's mean tolerance (of the rest density) and the divergence solve's (a second, of it).</summary>
        public double DensityTolerance { get; set; } = 5e-4;

        public double DivergenceTolerance { get; set; } = 0.05;

        /// <summary>The iterations the last substep's density and divergence solves took.</summary>
        public int LastDensityIterations { get; private set; }

        public int LastDivergenceIterations { get; private set; }

        private double[] _alpha = Array.Empty<double>(), _kappa = Array.Empty<double>(), _err = Array.Empty<double>();

        /// <summary>The fewest neighbours a particle takes part in the divergence solve with (a free surface's thinned ones do not).</summary>
        private const int DivergenceNeighbours = 20;

        private void SubstepDfsph(PhysicsScene scene, double h, double stepDt)
        {
            int n = Count;
            var g = scene.Gravity;
            if (_alpha.Length < n)
            {
                _alpha = new double[_x.Length / 3];
                _kappa = new double[_x.Length / 3];
                _err = new double[_x.Length / 3];
            }

            int gridMask = GridSize(n) - 1;
            double cellInv = 1 / _h;
            // 1. Where the particles are: their walls and their cells
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i;
                    _p[k] = _x[k];
                    _p[k + 1] = _x[k + 1];
                    _p[k + 2] = _x[k + 2];
                    Array.Clear(_imp, 3 * Slots * i, 3 * Slots);
                    _corr[k] = _corr[k + 1] = _corr[k + 2] = 0;
                    _gstop[k] = _gstop[k + 1] = _gstop[k + 2] = 0;
                    Walls(scene, i, h, true);
                    // a push-out from a wall moves it now: the part that stops it against the wall is speed (booked on the
                    // wall's slot as its push), the rest only frees it from an overlap
                    double ox = _p[k] - _x[k], oy = _p[k + 1] - _x[k + 1], oz = _p[k + 2] - _x[k + 2];
                    _v[k] += (ox - _corr[k]) / h;
                    _v[k + 1] += (oy - _corr[k + 1]) / h;
                    _v[k + 2] += (oz - _corr[k + 2]) / h;
                    _x[k] = _p[k];
                    _x[k + 1] = _p[k + 1];
                    _x[k + 2] = _p[k + 2];
                    _corr[k] = _corr[k + 1] = _corr[k + 2] = 0;
                    _cell[i] = Hash((int)Math.Floor(_p[k] * cellInv), (int)Math.Floor(_p[k + 1] * cellInv), (int)Math.Floor(_p[k + 2] * cellInv)) & gridMask;
                }
            });

            Lap(0);
            Neighbours(n);
            Lap(1);

            // 2. Density and α, the per-pair gradients kept for the solves
            double rho0 = RestDensity, m = Mass, w0 = W(0), wallScale = m / (_s3 * rho0);
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i;
                    double px = _p[k], py = _p[k + 1], pz = _p[k + 2];
                    double sum = w0, gx = 0, gy = 0, gz = 0, g2 = 0;
                    int cnt = _nbCount[i], b0 = i * MaxNeighbours;
                    for (int a = 0; a < cnt; a++)
                    {
                        int j = _nb[b0 + a], kj = 3 * j;
                        double dx = px - _p[kj], dy = py - _p[kj + 1], dz = pz - _p[kj + 2];
                        double r = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        _nbw[b0 + a] = 0;
                        if (r >= _h) continue;
                        WAndWd(r, out double wr, out double wdr);
                        sum += wr;
                        if (r < 1e-12) continue;
                        double f = wdr / r * m / rho0;
                        _nbw[b0 + a] = f;
                        double ex = f * dx, ey = f * dy, ez = f * dz;
                        gx += ex;
                        gy += ey;
                        gz += ez;
                        g2 += ex * ex + ey * ey + ez * ez;
                    }

                    double rho = m * sum;
                    for (int s = 0; s < Slots; s++)
                    {
                        int ws = i * Slots + s;
                        if (_wb[ws] == -1) continue;
                        rho += m / _s3 * _wphi[ws];
                        gx += wallScale * _wg[3 * ws];
                        gy += wallScale * _wg[3 * ws + 1];
                        gz += wallScale * _wg[3 * ws + 2];
                    }

                    _rho[i] = rho;
                    double den = g2 + gx * gx + gy * gy + gz * gz;
                    _alpha[i] = den > 1e-12 / (_l * _l) ? 1 / den : 0;
                }
            });

            // 3. The velocity field free of divergence (where it compresses)
            LastDivergenceIterations = Solve(n, h, wallScale, false, DivergenceTolerance * h, 1, Math.Max(2, MaxIterations / 2));
            Lap(2);

            // 4. Gravity, then the real viscosity and surface tension (they read the velocities and the density)
            Book.Gravity += g * (n * m * h);   // [enerji-momentum]
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i;
                    _v[k] += g.X * h;
                    _v[k + 1] += g.Y * h;
                    _v[k + 2] += g.Z * h;
                }
            });
            ViscosityAndTension(h);
            Lap(3);
            if (AirDrag) Drag(scene, h);
            Lap(4);

            // 5. The density the velocities would leave, brought back to the rest density
            LastDensityIterations = Solve(n, h, wallScale, true, DensityTolerance, 2, MaxIterations);
            LastIterations = LastDensityIterations;
            Lap(2);

            // 6. The positions by the velocities, kept off the true surfaces
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i;
                    _p[k] = _x[k] + _v[k] * h;
                    _p[k + 1] = _x[k + 1] + _v[k + 1] * h;
                    _p[k + 2] = _x[k + 2] + _v[k + 2] * h;
                    Walls(scene, i, h, false);
                    _v[k] = (_p[k] - _x[k] - _corr[k]) / h;
                    _v[k + 1] = (_p[k + 1] - _x[k + 1] - _corr[k + 1]) / h;
                    _v[k + 2] = (_p[k + 2] - _x[k + 2] - _corr[k + 2]) / h;
                }
            });

            double maxComp = 0, sumRho = 0;
            int interior = 0;
            for (int i = 0; i < n; i++)
            {
                maxComp = Math.Max(maxComp, _rho[i] / rho0 - 1);
                if (_nbCount[i] >= 26)
                {
                    sumRho += _rho[i];
                    interior++;
                }
            }

            MaxCompression = maxComp;
            MeanInteriorDensity = interior > 0 ? sumRho / interior : rho0;
            Array.Copy(_p, _x, 3 * n);
            Couple(h, stepDt);
            BookWalls(h);
            _dropReason = "fallen";
            Cull(scene);
            _dropReason = "";
            Lap(5);
        }

        /// <summary>
        /// One of DFSPH's two solves on the velocities. The error of particle i: with <paramref name="density"/> the density
        /// it would have at the substep's end over the rest density, less one (ρ*/ρ0 − 1, from its density now and h·Dρ/Dt);
        /// without, h·Dρ/Dt alone (its density as it is left out). Only compression counts. κ_i = error·α_i/h², and each
        /// particle's velocity changes by −h·Σ_j m/ρ0 (κ_i + κ_j) ∇W_ij, a wall's share −h·κ_i·∇Φ·m/(s³ρ0) (booked on the
        /// wall as the push it gives, ×h: the slots hold moves).
        /// </summary>
        private int Solve(int n, double h, double wallScale, bool density, double tolerance, int least, int most)
        {
            double rho0 = RestDensity;
            int it = 0;
            for (; it < Math.Max(least, most); it++)
            {
                double total = 0;
                var sums = new double[Math.Max(1, (n + 255) / 256)];
                For(n, (from, to) =>
                {
                    for (int i = from; i < to; i++)
                    {
                        int k = 3 * i;
                        double vx = _v[k], vy = _v[k + 1], vz = _v[k + 2], rate = 0;
                        int cnt = _nbCount[i], b0 = i * MaxNeighbours;
                        for (int a = 0; a < cnt; a++)
                        {
                            double w = _nbw[b0 + a];
                            if (w == 0) continue;
                            int j = _nb[b0 + a], kj = 3 * j;
                            double dx = _p[k] - _p[kj], dy = _p[k + 1] - _p[kj + 1], dz = _p[k + 2] - _p[kj + 2];
                            rate += w * ((vx - _v[kj]) * dx + (vy - _v[kj + 1]) * dy + (vz - _v[kj + 2]) * dz);
                        }

                        for (int s = 0; s < Slots; s++)
                        {
                            int ws = i * Slots + s;
                            if (_wb[ws] == -1) continue;
                            rate += wallScale * ((vx - _wv[3 * ws]) * _wg[3 * ws] + (vy - _wv[3 * ws + 1]) * _wg[3 * ws + 1] + (vz - _wv[3 * ws + 2]) * _wg[3 * ws + 2]);
                        }

                        // Dρ/Dt over ρ0 is Σ (v_i − v_j)·m/ρ0 ∇W_ij: positive where it compresses
                        double e;
                        if (density) e = _rho[i] / rho0 - 1 + h * rate;
                        else e = cnt >= DivergenceNeighbours ? h * rate : 0;
                        e = Math.Max(0, e);
                        _err[i] = e;
                        _kappa[i] = e * _alpha[i] / (h * h);
                    }
                });

                for (int i = 0; i < n; i++) total += _err[i];
                if (it >= least && total / Math.Max(1, n) < tolerance) break;

                For(n, (from, to) =>
                {
                    for (int i = from; i < to; i++)
                    {
                        double ki = _kappa[i];
                        int k = 3 * i;
                        double ux = 0, uy = 0, uz = 0;
                        int cnt = _nbCount[i], b0 = i * MaxNeighbours;
                        for (int a = 0; a < cnt; a++)
                        {
                            double w = _nbw[b0 + a];
                            if (w == 0) continue;
                            int j = _nb[b0 + a], kj = 3 * j;
                            double f = (ki + _kappa[j]) * w;
                            if (f == 0) continue;
                            ux += f * (_p[k] - _p[kj]);
                            uy += f * (_p[k + 1] - _p[kj + 1]);
                            uz += f * (_p[k + 2] - _p[kj + 2]);
                        }

                        if (ki != 0)
                            for (int s = 0; s < Slots; s++)
                            {
                                int ws = i * Slots + s;
                                if (_wb[ws] == -1) continue;
                                double wx = ki * wallScale * _wg[3 * ws], wy = ki * wallScale * _wg[3 * ws + 1], wz = ki * wallScale * _wg[3 * ws + 2];
                                ux += wx;
                                uy += wy;
                                uz += wz;
                                // the wall's share of the push, as the move it gives the particle over the substep (Δv·h, Δv = −h·w)
                                _imp[3 * ws] -= wx * h * h;
                                _imp[3 * ws + 1] -= wy * h * h;
                                _imp[3 * ws + 2] -= wz * h * h;
                            }

                        // ∇W_ij = W'(r)(x_i − x_j)/r: W' < 0, so (κ_i + κ_j)∇W points from i towards j; the push is away
                        _v[k] -= h * ux;
                        _v[k + 1] -= h * uy;
                        _v[k + 2] -= h * uz;
                    }
                });
            }

            return it;
        }
    }
}
