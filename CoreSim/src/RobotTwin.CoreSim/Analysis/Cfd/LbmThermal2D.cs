using System;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>[cht] What a side of the temperature field does.</summary>
    public enum ThermalSide
    {
        /// <summary>No heat crosses it.</summary>
        Insulated,

        /// <summary>Held at its temperature (a wall at a temperature, or the inflow's).</summary>
        Fixed,

        /// <summary>The temperature leaves with the flow (zero gradient).</summary>
        Outflow,

        /// <summary>Wraps around to the opposite side.</summary>
        Periodic
    }

    /// <summary>
    /// [cht] Conjugate heat transfer on the flow solver's grid: a temperature field carried by the flow and conducted through
    /// both the fluid and the solid cells (D2Q5 advection–diffusion lattice Boltzmann, g_eq = w·T·(1 + 3·c·u), relaxation
    /// τ = 3α + ½ per cell from its own diffusivity). The solid cells have no velocity and conduct with theirs, so the heat
    /// the flow brings goes into the part and the part's into the flow through the same field, flux and temperature
    /// continuous across the interface for a common ρc (the steady state depends on the conductivities only: set each
    /// region's α as its k over a common ρc). Lattice units, as the flow solver's.
    /// </summary>
    public sealed class LbmThermal2D
    {
        private static readonly int[] Cx = { 0, 1, 0, -1, 0 };
        private static readonly int[] Cy = { 0, 0, 1, 0, -1 };
        private static readonly double[] W = { 1.0 / 3, 1.0 / 6, 1.0 / 6, 1.0 / 6, 1.0 / 6 };
        private static readonly int[] Opp = { 0, 3, 4, 1, 2 };

        private readonly Lbm2D _flow;
        private double[] _g, _h;

        public LbmThermal2D(Lbm2D flow, double fluidDiffusivity, double solidDiffusivity)
        {
            _flow = flow;
            int n = flow.Nx * flow.Ny;
            FluidDiffusivity = fluidDiffusivity;
            SolidDiffusivity = solidDiffusivity;
            Temperature = new double[n];
            _g = new double[5 * n];
            _h = new double[5 * n];
            Initialise(0);
        }

        public int Nx => _flow.Nx;
        public int Ny => _flow.Ny;

        /// <summary>The fluid's and the solid's thermal diffusivity (lattice units).</summary>
        public double FluidDiffusivity { get; set; }

        public double SolidDiffusivity { get; set; }

        public double[] Temperature { get; }

        public ThermalSide Left { get; set; } = ThermalSide.Fixed;
        public ThermalSide Right { get; set; } = ThermalSide.Outflow;
        public ThermalSide Bottom { get; set; } = ThermalSide.Insulated;
        public ThermalSide Top { get; set; } = ThermalSide.Insulated;

        public double LeftT { get; set; }
        public double RightT { get; set; }
        public double BottomT { get; set; }
        public double TopT { get; set; }

        public void Initialise(double t)
        {
            int n = Nx * Ny;
            for (int i = 0; i < n; i++)
            {
                Temperature[i] = t;
                for (int q = 0; q < 5; q++) _g[q * n + i] = W[q] * t;
            }
        }

        private double Velocity(int i, out double uy)
        {
            if (_flow.Solid[i])
            {
                uy = 0;
                return 0;
            }

            uy = _flow.Uy[i];
            return _flow.Ux[i];
        }

        /// <summary>Advances the temperature field <paramref name="count"/> steps in the flow's present velocity.</summary>
        public void Step(int count = 1)
        {
            int nx = Nx, ny = Ny, n = nx * ny;
            double tauF = 3 * FluidDiffusivity + 0.5, tauS = 3 * SolidDiffusivity + 0.5;
            for (int step = 0; step < count; step++)
            {
                // collide in place
                for (int i = 0; i < n; i++)
                {
                    double t = Temperature[i], ux = Velocity(i, out double uy), omega = 1 / (_flow.Solid[i] ? tauS : tauF);
                    for (int q = 0; q < 5; q++)
                    {
                        double eq = W[q] * t * (1 + 3 * (Cx[q] * ux + Cy[q] * uy));
                        _g[q * n + i] += omega * (eq - _g[q * n + i]);
                    }
                }

                // stream (pull), the sides as set
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        int i = y * nx + x;
                        for (int q = 0; q < 5; q++)
                        {
                            int sx = x - Cx[q], sy = y - Cy[q];
                            ThermalSide side;
                            double value;
                            if (sx < 0) (side, value) = (Left, LeftT);
                            else if (sx >= nx) (side, value) = (Right, RightT);
                            else if (sy < 0) (side, value) = (Bottom, BottomT);
                            else if (sy >= ny) (side, value) = (Top, TopT);
                            else
                            {
                                _h[q * n + i] = _g[q * n + sy * nx + sx];
                                continue;
                            }

                            switch (side)
                            {
                                case ThermalSide.Periodic:
                                    _h[q * n + i] = _g[q * n + ((sy + ny) % ny) * nx + (sx + nx) % nx];
                                    break;
                                case ThermalSide.Outflow:
                                    _h[q * n + i] = _g[q * n + i];
                                    break;
                                case ThermalSide.Fixed:
                                    // anti-bounce-back: the wall half a cell out holds its temperature
                                    _h[q * n + i] = -_g[Opp[q] * n + i] + 2 * W[q] * value;
                                    break;
                                default:
                                    _h[q * n + i] = _g[Opp[q] * n + i];   // bounce-back: no flux
                                    break;
                            }
                        }
                    }

                (_g, _h) = (_h, _g);
                for (int i = 0; i < n; i++)
                {
                    double t = 0;
                    for (int q = 0; q < 5; q++) t += _g[q * n + i];
                    Temperature[i] = t;
                }
            }
        }

        public int Index(int x, int y) => y * Nx + x;

        /// <summary>The flow-weighted (bulk) temperature over column <paramref name="x"/>: Σu·T / Σu over its fluid cells.</summary>
        public double BulkTemperature(int x)
        {
            double ut = 0, u = 0;
            for (int y = 0; y < Ny; y++)
            {
                int i = Index(x, y);
                if (_flow.Solid[i]) continue;
                ut += _flow.Ux[i] * Temperature[i];
                u += _flow.Ux[i];
            }

            return u != 0 ? ut / u : double.NaN;
        }
    }
}
