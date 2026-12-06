using System;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [cht] The steady temperature in a frozen flow, solved implicitly: ∇·(u·T) = ∇·(α∇T) on the flow grid's cells (finite
    /// volumes of side 1, lattice units), a 7-point stencil, advection by Patankar's power-law scheme (exact for 1D
    /// advection–diffusion between two cells, upwind at high cell Péclet numbers), conduction through solid cells with
    /// their own diffusivity (the harmonic mean across a face), cells held at a temperature where <see cref="Held"/> says,
    /// and the six faces held, insulated or open to the outflow. The system is solved by BiCGSTAB with a Jacobi
    /// preconditioner. Where an explicit lattice field would need millions of steps for a thermal boundary layer to settle
    /// (the air's diffusivity is small on a grid sized for its flow), this needs one solve.
    /// </summary>
    public sealed class SteadyHeat3D
    {
        private readonly int _nx, _ny, _nz;

        public SteadyHeat3D(int nx, int ny, int nz)
        {
            _nx = nx;
            _ny = ny;
            _nz = nz;
            int n = nx * ny * nz;
            Ux = new float[n];
            Uy = new float[n];
            Uz = new float[n];
            Diffusivity = new double[n];
            Held = new bool[n];
            Temperature = new double[n];
        }

        public int Nx => _nx;
        public int Ny => _ny;
        public int Nz => _nz;

        /// <summary>Each cell's velocity (lattice units; 0 in a solid) and diffusivity (α of its material, lattice units).</summary>
        public float[] Ux { get; }
        public float[] Uy { get; }
        public float[] Uz { get; }
        public double[] Diffusivity { get; }

        /// <summary>Cells held at their <see cref="Temperature"/> (a heated body).</summary>
        public bool[] Held { get; }

        public double[] Temperature { get; }

        /// <summary>The faces −x, +x, −y, +y, −z, +z: held (at <see cref="SideTemperature"/>), insulated, or open (zero gradient).</summary>
        public ThermalSide[] Sides { get; } = { ThermalSide.Fixed, ThermalSide.Outflow, ThermalSide.Fixed, ThermalSide.Fixed, ThermalSide.Fixed, ThermalSide.Fixed };

        public double[] SideTemperature { get; } = new double[6];

        public int Iterations { get; private set; }

        public double Residual { get; private set; }

        public int Index(int x, int y, int z) => (z * _ny + y) * _nx + x;

        /// <summary>
        /// The fluid's kinematic viscosity (lattice units). Above 0 it turns on the wall law at every face between a held cell
        /// and an open one: no flow crosses it, and its conductance is <see cref="WallConductance"/> of the open cell's speed
        /// along the face (relative to the surface's <see cref="WallVelocity"/>) at its <see cref="WallDistance"/>, the
        /// boundary layer's length taken from the air's contact age there (<see cref="ContactAge"/>).
        /// </summary>
        public double WallViscosity { get; set; }

        public double Prandtl { get; set; } = 0.71;

        public double TurbulentPrandtl { get; set; } = 0.85;

        /// <summary>Each open cell's distance to the nearest surface (cells); half a cell where it is not given.</summary>
        public float[]? WallDistance { get; set; }

        /// <summary>The held cells' surface velocity (x, y, z per cell, lattice units); still where it is not given.</summary>
        public float[]? WallVelocity { get; set; }

        private const double Kappa = 0.41, LogE = 9.793;
        private double _sublayer;
        private double[]? _run;

        /// <summary>
        /// How far (cells) the air in each open cell beside a held one has run along the surfaces since it last came from the
        /// free stream, its boundary layer's length: û·∇s = 1 along the wall's cells (upwind, by the direction of the flow
        /// there, the part of it through the wall left out), 0 where the air arrives from cells off the wall (a stagnation
        /// point, a leading edge), infinite in still air; NaN off the wall.
        /// </summary>
        public double[] RunLength()
        {
            int n = _nx * _ny * _nz;
            var run = new double[n];
            var layer = new System.Collections.Generic.List<int>();
            for (int z = 0; z < _nz; z++)
                for (int y = 0; y < _ny; y++)
                    for (int x = 0; x < _nx; x++)
                    {
                        int i = Index(x, y, z);
                        run[i] = double.NaN;
                        if (Held[i]) continue;
                        bool wall = (x > 0 && Held[i - 1]) || (x < _nx - 1 && Held[i + 1]) || (y > 0 && Held[i - _nx]) || (y < _ny - 1 && Held[i + _nx])
                            || (z > 0 && Held[i - _nx * _ny]) || (z < _nz - 1 && Held[i + _nx * _ny]);
                        if (!wall) continue;
                        run[i] = 0;
                        layer.Add(i);
                    }

            // Σ_d |u_d|·(s − s_upwind) = |u| on each wall cell; Gauss–Seidel sweeps, forward and back, until it settles (a
            // recirculation converges geometrically)
            for (int sweep = 0; sweep < 2000; sweep++)
            {
                double change = 0;
                for (int k = 0; k < layer.Count; k++)
                {
                    int i = layer[sweep % 2 == 0 ? k : layer.Count - 1 - k];
                    int x = i % _nx, y = i / _nx % _ny, z = i / (_nx * _ny);
                    double num = 0, den = 0, along2 = 0;
                    for (int d = 0; d < 3; d++)
                    {
                        double u = d == 0 ? Ux[i] : d == 1 ? Uy[i] : Uz[i];
                        if (u == 0) continue;
                        int c = d == 0 ? x : d == 1 ? y : z, size = d == 0 ? _nx : d == 1 ? _ny : _nz, stride = d == 0 ? 1 : d == 1 ? _nx : _nx * _ny;
                        int up = u > 0 ? c - 1 : c + 1;
                        double au = Math.Abs(u);
                        if (up < 0 || up >= size)
                        {
                            den += au;   // fresh air from outside the box
                            along2 += au * au;
                            continue;
                        }

                        int j = u > 0 ? i - stride : i + stride;
                        if (Held[j]) continue;   // air leaving the wall: not a run along it

                        double sj = run[j];
                        num += au * (double.IsNaN(sj) ? 0 : sj);
                        den += au;
                        along2 += au * au;
                    }

                    double a = den > 0 ? (num + Math.Sqrt(along2)) / den : double.PositiveInfinity;
                    double old = run[i];
                    if (double.IsFinite(a) && double.IsFinite(old)) change = Math.Max(change, Math.Abs(a - old) / Math.Max(1, a));
                    else if (double.IsFinite(a) != double.IsFinite(old)) change = 1;
                    run[i] = a;
                }

                if (change < 1e-9) break;
            }

            return run;
        }

        /// <summary>
        /// The wall law's heat conductance per unit area over ρc (h/ρc) for a fluid moving at <paramref name="speed"/> along a
        /// surface, its cell's centre <paramref name="y"/> away, kinematic viscosity ν, its boundary layer having run
        /// <paramref name="run"/> along the surface under an outer flow of <paramref name="edgeSpeed"/> (Re_x = U·x/ν; a run of 0
        /// if unknown). Two scales: where the layer is thicker than y the cells resolve it and the law is conduction through y,
        /// α/y, or the log law below; where it is thinner it is the layer's own: laminar (Re_x below 5·10⁵) Pohlhausen's
        /// h/ρc = 0.332·Re_x^(−½)·Pr^(−⅔)·U, turbulent Colburn's 0.0296·Re_x^(−0.2)·Pr^(−⅔)·U. A turbulent layer thicker than y
        /// (0.37·x·Re_x^(−0.2)) takes Launder and Spalding's thermal wall function at the cell's own speed: the friction
        /// velocity u_τ from the viscous sublayer's u⁺ = y⁺ below y⁺ = 11.06, else from the log law u⁺ = ln(E·y⁺)/κ (κ 0.41,
        /// E 9.793), and T⁺ = Pr·y⁺ in the conductive sublayer, else Pr_t·(u⁺ + P) with Jayatilleke's
        /// P = 9.24·((Pr/Pr_t)^¾ − 1)·(1 + 0.28·e^(−0.007·Pr/Pr_t)); so does an unknown run.
        /// </summary>
        public static double WallConductance(double speed, double y, double nu, double prandtl, double turbulentPrandtl, double run = 0, double edgeSpeed = double.NaN) =>
            WallConductance(speed, y, nu, prandtl, turbulentPrandtl, ThermalSublayer(prandtl, turbulentPrandtl), run, edgeSpeed);

        private static double WallConductance(double speed, double y, double nu, double prandtl, double turbulentPrandtl, double yT, double run, double edgeSpeed)
        {
            double conduction = nu / (prandtl * y);
            if (run > 0)
            {
                double ue = double.IsNaN(edgeSpeed) ? speed : Math.Max(speed, edgeSpeed);
                if (double.IsPositiveInfinity(run) || ue <= 0) return conduction;
                double rex = ue * run / nu, pr23 = Math.Pow(prandtl, -2.0 / 3);
                if (rex < 5e5) return Math.Max(conduction, 0.332 * pr23 * ue / Math.Sqrt(rex));
                if (0.37 * run * Math.Pow(rex, -0.2) < y) return Math.Max(conduction, 0.0296 * pr23 * ue * Math.Pow(rex, -0.2));
            }

            double re = speed * y / nu;
            double yPlus, uTau;
            if (re < 11.06 * 11.06)
            {
                yPlus = Math.Sqrt(Math.Max(re, 0));
                uTau = yPlus * nu / y;
            }
            else
            {
                // u⁺·y⁺ = Re_y with u⁺ = ln(E·y⁺)/κ, Newton on y⁺
                yPlus = Math.Sqrt(re);
                for (int k = 0; k < 50; k++)
                {
                    double g = yPlus * Math.Log(LogE * yPlus) / Kappa - re, dg = (Math.Log(LogE * yPlus) + 1) / Kappa;
                    double step = g / dg;
                    yPlus = Math.Max(11.06, yPlus - step);
                    if (Math.Abs(step) < 1e-12 * yPlus) break;
                }

                uTau = yPlus * nu / y;
            }

            if (yPlus <= 0) return nu / (prandtl * y);
            double tPlus = yPlus < yT ? prandtl * yPlus : LogTemperature(yPlus, prandtl, turbulentPrandtl);
            return uTau / tPlus;
        }

        /// <summary>The thermal log law T⁺ = Pr_t·(ln(E·y⁺)/κ + P), Jayatilleke's P.</summary>
        public static double LogTemperature(double yPlus, double prandtl, double turbulentPrandtl)
        {
            double ratio = prandtl / turbulentPrandtl;
            double p = 9.24 * (Math.Pow(ratio, 0.75) - 1) * (1 + 0.28 * Math.Exp(-0.007 * ratio));
            return turbulentPrandtl * (Math.Log(LogE * yPlus) / Kappa + p);
        }

        /// <summary>The y⁺ where the conductive sublayer's Pr·y⁺ meets the thermal log law (12.1 for air).</summary>
        public static double ThermalSublayer(double prandtl, double turbulentPrandtl)
        {
            double lo = 1, hi = 1e4;
            for (int k = 0; k < 100; k++)
            {
                double mid = Math.Sqrt(lo * hi);
                if (prandtl * mid < LogTemperature(mid, prandtl, turbulentPrandtl)) lo = mid;
                else hi = mid;
            }

            return Math.Sqrt(lo * hi);
        }

        /// <summary>The wall law's conductance across face <paramref name="f"/> (−x, +x, −y, +y, −z, +z) of open cell <paramref name="open"/> to held cell <paramref name="held"/>.</summary>
        private double WallFace(int open, int held, int f)
        {
            double Along(int c)
            {
                double ux = Ux[c], uy = Uy[c], uz = Uz[c];
                if (WallVelocity is { } wv)
                {
                    ux -= wv[3 * held];
                    uy -= wv[3 * held + 1];
                    uz -= wv[3 * held + 2];
                }

                // along the face only: the part through it is the wall's own
                if (f < 2) ux = 0;
                else if (f < 4) uy = 0;
                else uz = 0;
                return Math.Sqrt(ux * ux + uy * uy + uz * uz);
            }

            double speed = Along(open), edge = speed;
            // the outer flow a cell further from the wall (the cells' own no-slip slows the one beside it)
            int x = open % _nx, y0 = open / _nx % _ny, z = open / (_nx * _ny);
            int dx = f == 0 ? 1 : f == 1 ? -1 : 0, dy = f == 2 ? 1 : f == 3 ? -1 : 0, dz = f == 4 ? 1 : f == 5 ? -1 : 0;   // away from the wall
            int ex = x + dx, ey = y0 + dy, ez = z + dz;
            if (ex >= 0 && ey >= 0 && ez >= 0 && ex < _nx && ey < _ny && ez < _nz)
            {
                int e = Index(ex, ey, ez);
                if (!Held[e]) edge = Math.Max(edge, Along(e));
            }

            double yw = WallDistance is { } wd ? Math.Max(0.05, wd[open]) : 0.5;
            double run = _run == null || double.IsNaN(_run[open]) ? 0 : Math.Max(_run[open], 0.5);
            return WallConductance(speed, yw, WallViscosity, Prandtl, TurbulentPrandtl, _sublayer, run, edge);
        }

        /// <summary>Patankar's power-law weight A(|P|) = max(0, (1 − 0.1|P|)⁵).</summary>
        private static double PowerLaw(double p)
        {
            double a = 1 - 0.1 * Math.Abs(p);
            return a <= 0 ? 0 : a * a * a * a * a;
        }

        // the stencil: coefficient of the cell and of each of its six neighbours (−x, +x, −y, +y, −z, +z), the source
        private double[] _ap = Array.Empty<double>(), _b = Array.Empty<double>();
        private double[,] _an = new double[0, 0];

        private void Assemble()
        {
            int n = _nx * _ny * _nz;
            _ap = new double[n];
            _b = new double[n];
            _an = new double[n, 6];
            bool wallLaw = WallViscosity > 0;
            if (wallLaw)
            {
                _sublayer = ThermalSublayer(Prandtl, TurbulentPrandtl);
                _run ??= RunLength();
            }
            System.Threading.Tasks.Parallel.For(0, _nz, z =>
            {
                for (int y = 0; y < _ny; y++)
                    for (int x = 0; x < _nx; x++)
                    {
                        int i = Index(x, y, z);
                        if (Held[i])
                        {
                            _ap[i] = 1;
                            _b[i] = Temperature[i];
                            continue;
                        }

                        double ap = 0;
                        for (int f = 0; f < 6; f++)
                        {
                            int dx = f == 0 ? -1 : f == 1 ? 1 : 0, dy = f == 2 ? -1 : f == 3 ? 1 : 0, dz = f == 4 ? -1 : f == 5 ? 1 : 0;
                            int ax = x + dx, ay = y + dy, az = z + dz;
                            // the face velocity (out of the cell) and its conductance
                            double uFace;
                            bool inside = ax >= 0 && ay >= 0 && az >= 0 && ax < _nx && ay < _ny && az < _nz;
                            int j = inside ? Index(ax, ay, az) : -1;
                            double ui = dx != 0 ? Ux[i] * dx : dy != 0 ? Uy[i] * dy : Uz[i] * dz;
                            if (inside && wallLaw && Held[j])
                            {
                                // a surface: nothing flows through it, the wall law conducts across it
                                double g = WallFace(i, j, f);
                                _an[i, f] = g;
                                ap += g;
                                continue;
                            }

                            if (inside)
                            {
                                double uj = dx != 0 ? Ux[j] * dx : dy != 0 ? Uy[j] * dy : Uz[j] * dz;
                                uFace = 0.5 * (ui + uj);
                                double ki = Diffusivity[i], kj = Diffusivity[j], d = ki + kj > 0 ? 2 * ki * kj / (ki + kj) : 0;
                                double fFlow = uFace, a = d * PowerLaw(d > 0 ? fFlow / d : 0) + Math.Max(-fFlow, 0);   // Patankar: a_nb = D·A(|P|) + max(−F, 0)
                                _an[i, f] = a;
                                ap += a + fFlow;   // continuity: Σ F out, kept for a flow that is not exactly divergence-free
                                continue;
                            }

                            // a face of the box
                            var side = Sides[f];
                            uFace = ui;
                            if (side == ThermalSide.Fixed)
                            {
                                double d = 2 * Diffusivity[i];   // half a cell to the face
                                double a = d * PowerLaw(d > 0 ? uFace / d : 0) + Math.Max(-uFace, 0);
                                ap += a + uFace;
                                _b[i] += a * SideTemperature[f];
                            }
                            else if (side == ThermalSide.Outflow)
                            {
                                ap += Math.Max(uFace, 0);   // carried out at its own temperature, nothing conducted
                                if (uFace < 0) _b[i] += 0;   // an inflow there brings nothing it knows: taken as the cell's own (zero gradient)
                            }
                            // insulated: nothing crosses
                        }

                        _ap[i] = ap > 0 ? ap : 1;   // an open cell walled in by insulation keeps its own temperature
                    }
            });
        }

        private void Multiply(double[] v, double[] r)
        {
            int nxy = _nx * _ny;
            System.Threading.Tasks.Parallel.For(0, _nz, z =>
            {
                for (int y = 0; y < _ny; y++)
                    for (int x = 0; x < _nx; x++)
                    {
                        int i = Index(x, y, z);
                        double s = _ap[i] * v[i];
                        if (x > 0) s -= _an[i, 0] * v[i - 1];
                        if (x < _nx - 1) s -= _an[i, 1] * v[i + 1];
                        if (y > 0) s -= _an[i, 2] * v[i - _nx];
                        if (y < _ny - 1) s -= _an[i, 3] * v[i + _nx];
                        if (z > 0) s -= _an[i, 4] * v[i - nxy];
                        if (z < _nz - 1) s -= _an[i, 5] * v[i + nxy];
                        r[i] = s;
                    }
            });
        }

        /// <summary>Solves for the steady temperature (BiCGSTAB, Jacobi-preconditioned) to a relative residual <paramref name="tolerance"/>.</summary>
        public void Solve(double tolerance = 1e-10, int maxIterations = 20000, System.Threading.CancellationToken cancel = default)
        {
            _run = null;   // the velocities may have changed since
            Assemble();
            int n = _ap.Length;
            var x = (double[])Temperature.Clone();
            var r = new double[n];
            Multiply(x, r);
            for (int i = 0; i < n; i++) r[i] = _b[i] - r[i];
            var r0 = (double[])r.Clone();
            var p = new double[n];
            var v = new double[n];
            var s = new double[n];
            var t = new double[n];
            var y = new double[n];
            var z = new double[n];
            double rho = 1, alpha = 1, omega = 1, bnorm = 0;
            for (int i = 0; i < n; i++) bnorm += _b[i] * _b[i];
            bnorm = Math.Sqrt(Math.Max(bnorm, 1e-300));
            int it = 0;
            double res = Norm(r) / bnorm;
            while (res > tolerance && it < maxIterations && !cancel.IsCancellationRequested)
            {
                it++;
                double rhoNew = Dot(r0, r);
                if (rhoNew == 0) break;
                double beta = rhoNew / rho * (alpha / omega);
                for (int i = 0; i < n; i++) p[i] = r[i] + beta * (p[i] - omega * v[i]);
                for (int i = 0; i < n; i++) y[i] = p[i] / _ap[i];
                Multiply(y, v);
                alpha = rhoNew / Dot(r0, v);
                for (int i = 0; i < n; i++) s[i] = r[i] - alpha * v[i];
                for (int i = 0; i < n; i++) z[i] = s[i] / _ap[i];
                Multiply(z, t);
                double tt = Dot(t, t);
                omega = tt > 0 ? Dot(t, s) / tt : 0;
                for (int i = 0; i < n; i++)
                {
                    x[i] += alpha * y[i] + omega * z[i];
                    r[i] = s[i] - omega * t[i];
                }

                rho = rhoNew;
                res = Norm(r) / bnorm;
                if (omega == 0) break;
            }

            Array.Copy(x, Temperature, n);
            Iterations = it;
            Residual = res;
        }

        private static double Dot(double[] a, double[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }

        private static double Norm(double[] a) => Math.Sqrt(Dot(a, a));

        /// <summary>
        /// The heat leaving the held cells marked <paramref name="body"/> into the cells around them (lattice units: α·ΔT over a
        /// unit face), and the number of those faces (the body's wetted area in cells). With the wall law on, only the faces to
        /// open cells count, each by its wall law.
        /// </summary>
        public (double Heat, int Faces) HeatOut(bool[] body)
        {
            var label = new int[body.Length];
            for (int i = 0; i < body.Length; i++) label[i] = body[i] ? 0 : -1;
            var (heat, faces) = HeatOut(label, 1);
            return (heat[0], faces[0]);
        }

        /// <summary>The heat out of each body (cells labelled 0 … <paramref name="count"/> − 1, −1 elsewhere) and its face count.</summary>
        public (double[] Heat, int[] Faces) HeatOut(int[] label, int count)
        {
            var heat = new double[count];
            var faces = new int[count];
            bool wallLaw = WallViscosity > 0;
            if (wallLaw)
            {
                _sublayer = ThermalSublayer(Prandtl, TurbulentPrandtl);
                _run ??= RunLength();
            }
            for (int z = 0; z < _nz; z++)
                for (int y = 0; y < _ny; y++)
                    for (int x = 0; x < _nx; x++)
                    {
                        int i = Index(x, y, z), k = label[i];
                        if (k < 0) continue;
                        for (int f = 0; f < 6; f++)
                        {
                            int ax = x + (f == 0 ? -1 : f == 1 ? 1 : 0), ay = y + (f == 2 ? -1 : f == 3 ? 1 : 0), az = z + (f == 4 ? -1 : f == 5 ? 1 : 0);
                            if (ax < 0 || ay < 0 || az < 0 || ax >= _nx || ay >= _ny || az >= _nz) continue;
                            int j = Index(ax, ay, az);
                            if (label[j] == k) continue;
                            double d;
                            if (wallLaw)
                            {
                                if (Held[j]) continue;   // against another solid: no wetted surface
                                d = WallFace(j, i, f ^ 1);
                            }
                            else
                            {
                                double ki = Diffusivity[i], kj = Diffusivity[j];
                                d = ki + kj > 0 ? 2 * ki * kj / (ki + kj) : 0;
                            }

                            heat[k] += d * (Temperature[i] - Temperature[j]);
                            faces[k]++;
                        }
                    }

            return (heat, faces);
        }

    }
}
