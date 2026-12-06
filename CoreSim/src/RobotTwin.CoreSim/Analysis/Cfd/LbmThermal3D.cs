using System;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [cht] Conjugate heat transfer on the 3D flow grid, as <see cref="LbmThermal2D"/> on the plane: a D3Q7 advection–diffusion
    /// lattice Boltzmann field of enthalpy H = ρc·T (the fluid's ρc the unit; the rest population ρc·T − (1 − w₀)·T, the
    /// moving ones w·T·(1 + 4·c·u) with c_s² = ¼), carried by the flow's velocity and conducted through fluid and solid
    /// cells alike, each with its own conductivity k = c_s²·(τ − ½). The six faces each insulated, held at a temperature,
    /// open to the outflow or periodic.
    /// </summary>
    public sealed class LbmThermal3D
    {
        private static readonly int[] Cx = { 0, 1, -1, 0, 0, 0, 0 };
        private static readonly int[] Cy = { 0, 0, 0, 1, -1, 0, 0 };
        private static readonly int[] Cz = { 0, 0, 0, 0, 0, 1, -1 };
        private static readonly double[] W = { 0.25, 0.125, 0.125, 0.125, 0.125, 0.125, 0.125 };
        private static readonly int[] Opp = { 0, 2, 1, 4, 3, 6, 5 };
        private const double Cs2 = 0.25;

        private readonly int _nx, _ny, _nz;
        private readonly bool[] _solid;
        private readonly float[] _ux, _uy, _uz;
        private double[] _g, _h;

        public LbmThermal3D(Lbm3D flow, double fluidDiffusivity, double solidDiffusivity)
            : this(flow.Nx, flow.Ny, flow.Nz, flow.Solid, flow.Ux, flow.Uy, flow.Uz, fluidDiffusivity, solidDiffusivity)
        {
        }

        /// <summary>On a grid of its own size, solid mask and velocities (lattice units).</summary>
        public LbmThermal3D(int nx, int ny, int nz, bool[] solid, float[] ux, float[] uy, float[] uz, double fluidDiffusivity, double solidDiffusivity)
        {
            _nx = nx;
            _ny = ny;
            _nz = nz;
            _solid = solid;
            _ux = ux;
            _uy = uy;
            _uz = uz;
            FluidDiffusivity = fluidDiffusivity;
            SolidDiffusivity = solidDiffusivity;
            int n = nx * ny * nz;
            Temperature = new double[n];
            _g = new double[7 * n];
            _h = new double[7 * n];
            Initialise(0);
        }

        public int Nx => _nx;
        public int Ny => _ny;
        public int Nz => _nz;

        public double FluidDiffusivity { get; set; }

        public double SolidDiffusivity { get; set; }

        /// <summary>The solid's volumetric heat capacity over the fluid's (at least ¾ keeps the rest population positive).</summary>
        public double SolidHeatCapacityRatio { get; set; } = 1;

        public double[] Temperature { get; }

        /// <summary>The faces: −x, +x, −y, +y, −z, +z, and the temperatures of those held fixed.</summary>
        public ThermalSide[] Sides { get; } = { ThermalSide.Fixed, ThermalSide.Outflow, ThermalSide.Insulated, ThermalSide.Insulated, ThermalSide.Insulated, ThermalSide.Insulated };

        public double[] SideTemperature { get; } = new double[6];

        public int Index(int x, int y, int z) => (z * _ny + y) * _nx + x;

        private double CapacityOf(int i) => _solid[i] ? SolidHeatCapacityRatio : 1;

        public void Initialise(double t)
        {
            var all = new double[_nx * _ny * _nz];
            Array.Fill(all, t);
            Initialise(all);
        }

        public void Initialise(double[] t)
        {
            int n = _nx * _ny * _nz;
            for (int i = 0; i < n; i++)
            {
                Temperature[i] = t[i];
                for (int q = 1; q < 7; q++) _g[q * n + i] = W[q] * t[i];
                _g[i] = CapacityOf(i) * t[i] - (1 - W[0]) * t[i];
            }
        }

        public void Step(int count = 1)
        {
            int n = _nx * _ny * _nz;
            double tauF = FluidDiffusivity / Cs2 + 0.5, tauS = SolidDiffusivity * SolidHeatCapacityRatio / Cs2 + 0.5;
            for (int step = 0; step < count; step++)
            {
                for (int i = 0; i < n; i++)
                {
                    bool solid = _solid[i];
                    double t = Temperature[i], omega = 1 / (solid ? tauS : tauF);
                    double ux = solid ? 0 : _ux[i], uy = solid ? 0 : _uy[i], uz = solid ? 0 : _uz[i];
                    for (int q = 0; q < 7; q++)
                    {
                        double eq = q == 0 ? CapacityOf(i) * t - (1 - W[0]) * t : W[q] * t * (1 + (Cx[q] * ux + Cy[q] * uy + Cz[q] * uz) / Cs2);
                        _g[q * n + i] += omega * (eq - _g[q * n + i]);
                    }
                }

                for (int z = 0; z < _nz; z++)
                    for (int y = 0; y < _ny; y++)
                        for (int x = 0; x < _nx; x++)
                        {
                            int i = Index(x, y, z);
                            for (int q = 0; q < 7; q++)
                            {
                                int sx = x - Cx[q], sy = y - Cy[q], sz = z - Cz[q];
                                int face = sx < 0 ? 0 : sx >= _nx ? 1 : sy < 0 ? 2 : sy >= _ny ? 3 : sz < 0 ? 4 : sz >= _nz ? 5 : -1;
                                if (face < 0)
                                {
                                    _h[q * n + i] = _g[q * n + Index(sx, sy, sz)];
                                    continue;
                                }

                                switch (Sides[face])
                                {
                                    case ThermalSide.Periodic:
                                        _h[q * n + i] = _g[q * n + Index((sx + _nx) % _nx, (sy + _ny) % _ny, (sz + _nz) % _nz)];
                                        break;
                                    case ThermalSide.Outflow:
                                        _h[q * n + i] = _g[q * n + i];
                                        break;
                                    case ThermalSide.Fixed:
                                        _h[q * n + i] = -_g[Opp[q] * n + i] + 2 * W[q] * SideTemperature[face];
                                        break;
                                    default:
                                        _h[q * n + i] = _g[Opp[q] * n + i];
                                        break;
                                }
                            }
                        }

                (_g, _h) = (_h, _g);
                for (int i = 0; i < n; i++)
                {
                    double h = 0;
                    for (int q = 0; q < 7; q++) h += _g[q * n + i];
                    Temperature[i] = h / CapacityOf(i);
                }
            }
        }

        /// <summary>The heat it holds, Σ ρc·T (the fluid's ρc the unit).</summary>
        public double Enthalpy()
        {
            double h = 0;
            for (int i = 0; i < Temperature.Length; i++) h += CapacityOf(i) * Temperature[i];
            return h;
        }

        /// <summary>
        /// The heat (lattice units: ρc·T per step, the fluid's ρc the unit) that flows out of the cells marked
        /// <paramref name="body"/> into the cells around them, by Fourier's law across each face between a body cell and a
        /// fluid one, the harmonic mean of their conductivities over one cell.
        /// </summary>
        public double HeatOut(bool[] body)
        {
            double kF = FluidDiffusivity, kS = SolidDiffusivity * SolidHeatCapacityRatio, sum = 0;
            for (int z = 0; z < _nz; z++)
                for (int y = 0; y < _ny; y++)
                    for (int x = 0; x < _nx; x++)
                    {
                        int i = Index(x, y, z);
                        if (!body[i]) continue;
                        double ki = _solid[i] ? kS : kF;
                        for (int q = 1; q < 7; q++)
                        {
                            int ax = x + Cx[q], ay = y + Cy[q], az = z + Cz[q];
                            if (ax < 0 || ay < 0 || az < 0 || ax >= _nx || ay >= _ny || az >= _nz) continue;
                            int j = Index(ax, ay, az);
                            if (body[j]) continue;
                            double kj = _solid[j] ? kS : kF, k = 2 * ki * kj / (ki + kj);
                            sum += k * (Temperature[i] - Temperature[j]);
                        }
                    }

            return sum;
        }
    }
}
