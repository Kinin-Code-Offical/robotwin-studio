using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>[cfd-sinir] What holds a face of the flow's box: a wall, a pressure (gauge, Pa) or a velocity (m/s).</summary>
    public sealed class FlowFace
    {
        public const string Wall = "wall", Pressure = "pressure", Velocity = "velocity";

        /// <summary>[cfd-sinir] The two z faces wrap onto each other (both must be): a thin slice stands for a long body.</summary>
        public const string Periodic = "periodic";

        public string Kind { get; set; } = Wall;
        public double PressurePa { get; set; }
        public Vec3 VelocityMs { get; set; }
    }

    /// <summary>[cfd-sinir] A box in the flow (m): solid, or porous with Darcy's resistance R = μ/K (Pa·s/m²).</summary>
    public sealed class FlowRegion
    {
        public const string Solid = "solid", Porous = "porous";

        public Vec3 Min { get; set; }
        public Vec3 Max { get; set; }
        public string Kind { get; set; } = Solid;
        public double Resistance { get; set; }
    }

    public sealed class DuctFlowSpec
    {
        /// <summary>The fluid's box (m); wall faces lie just outside it.</summary>
        public Vec3 Min { get; set; }

        public Vec3 Max { get; set; }
        public double Cell { get; set; } = 1e-3;
        public double Density { get; set; } = 1.2;

        /// <summary>Dynamic viscosity (Pa·s).</summary>
        public double Viscosity { get; set; } = 1.81e-5;

        /// <summary>The faces x−, x+, y−, y+, z−, z+ (null: a wall).</summary>
        public FlowFace?[] Faces { get; } = new FlowFace?[6];

        public List<FlowRegion> Regions { get; } = new List<FlowRegion>();

        /// <summary>Solid where the world's parts are (a point in metres), or null.</summary>
        public Func<Vec3, bool>? Solid { get; set; }

        public int MaxSteps { get; set; } = 200000;
        public double Tolerance { get; set; } = 1e-5;

        /// <summary>
        /// [cfd-sinir] 0: the steady flow. Above 0: the flow followed in time for this long (s) after it has developed, the
        /// cross-flow velocity sampled at <see cref="Probe"/>: the vortices a body sheds, their frequency and Strouhal number.
        /// </summary>
        public double Seconds { get; set; }

        /// <summary>[cfd-sinir] Where the shedding is read (m); null: behind the solids, two of their widths downstream.</summary>
        public Vec3? Probe { get; set; }

        /// <summary>[cfd-sinir] The body's size across the flow for the Strouhal number (m); 0: the solids' width across it.</summary>
        public double Length { get; set; }
    }

    public sealed class DuctFlowResult
    {
        /// <summary>Each face's flow into the box (m³/s; negative: out) and its mean pressure (Pa), x−, x+, y−, y+, z−, z+ (NaN for a wall).</summary>
        public double[] Inflow { get; } = new double[6];

        public double[] MeanPressure { get; } = new double[6];

        /// <summary>The flow (m³/s) and mean pressure (Pa) through every slice across x, from x− to x+.</summary>
        public double[] SliceFlowX { get; set; } = Array.Empty<double>();

        public double[] SlicePressureX { get; set; } = Array.Empty<double>();
        public int Steps { get; set; }
        public bool Converged { get; set; }
        public double TimeStep { get; set; }
        public double LatticeViscosity { get; set; }
        public double MaxSpeed { get; set; }
        public double Reynolds { get; set; }
        public List<string> Notes { get; } = new List<string>();

        /// <summary>
        /// [cfd-sinir] An unsteady run's answer: the cross-flow velocity at the probe over time (s, m/s), its strongest frequency
        /// (Hz; NaN when it does not swing), f·L/U with U the inflow's speed (a velocity face's own) and L the body's width, the body
        /// width and speed used, the probe, and the pressure drop's mean and half swing (Pa).
        /// </summary>
        public double[] ProbeTimes { get; set; } = Array.Empty<double>();

        public double[] ProbeCross { get; set; } = Array.Empty<double>();
        public double SheddingHz { get; set; } = double.NaN;
        public double Strouhal { get; set; } = double.NaN;
        public double StrouhalLength { get; set; } = double.NaN;
        public double StrouhalSpeed { get; set; } = double.NaN;
        public Vec3 ProbeAt { get; set; }
        public double DropMean { get; set; } = double.NaN;
        public double DropSwing { get; set; } = double.NaN;
    }

    /// <summary>
    /// [cfd-sinir] Steady flow in a box (a duct, a manifold, a filter's housing) by the lattice Boltzmann solver
    /// (<see cref="Lbm3D"/>): each face a wall (a layer of solid cells just outside the box), a pressure (Zou–He) or a velocity;
    /// the world's parts and solid regions solid, porous regions with Brinkman's drag −(μ/K)·u; stepped until the faces' flows
    /// settle. The lattice's time step is taken from the viscosity (τ = 1) unless the speed it expects would pass Mach 0.1 in
    /// lattice units, then from that speed. Flows and mean pressures are read on the first fluid slice inside each face.
    /// </summary>
    public static class DuctFlow
    {
        /// <summary>[cfd-sinir] The refusal when the field blows up (Turkish source, as the core's other texts; en.json translates it).</summary>
        public const string Diverged = "Akış ıraksadı: hücreleri küçültün ya da hızı düşürün.";

        /// <summary>
        /// [cfd-sinir] The field still a flow: no cell's velocity not a number or past 0.4 of the lattice's speed (Mach 0.7, far
        /// beyond the 0.1 the step is set for: a field going there is diverging). Throws at once rather than stepping NaN on.
        /// </summary>
        private static void Finite(Lbm3D lbm)
        {
            var ux = lbm.Ux;
            var uy = lbm.Uy;
            var uz = lbm.Uz;
            for (int i = 0; i < ux.Length; i++)
            {
                float a = ux[i], b = uy[i], c = uz[i];
                if (!(a * a + b * b + c * c <= 0.16f)) throw new ArgumentException(Diverged);   // a NaN fails the test too
            }
        }

        public static DuctFlowResult Solve(DuctFlowSpec s, CancellationToken cancel = default)
        {
            double dx = s.Cell, nu = s.Viscosity / s.Density;
            var size = s.Max - s.Min;
            if (!(dx > 0) || size.X <= 2 * dx || size.Y <= 2 * dx || size.Z <= 2 * dx) throw new ArgumentException("Kutunun her kenarında en az üç hücre olmalı.");
            bool Walled(int f) => s.Faces[f] == null || s.Faces[f]!.Kind == FlowFace.Wall;
            bool Wraps(int f) => s.Faces[f]?.Kind == FlowFace.Periodic;
            bool Open(int f) => !Walled(f) && !Wraps(f);
            if (Wraps(4) != Wraps(5) || Enumerable.Range(0, 4).Any(Wraps)) throw new ArgumentException("Periyodik yüzler yalnız iki z yüzü birlikte olabilir.");
            // one more cell outside each wall face, solid
            int Add(int f) => Walled(f) ? 1 : 0;
            int nx = (int)Math.Round(size.X / dx) + Add(0) + Add(1), ny = (int)Math.Round(size.Y / dx) + Add(2) + Add(3), nz = (int)Math.Round(size.Z / dx) + Add(4) + Add(5);
            if ((long)nx * ny * nz > 4_000_000) throw new ArgumentException($"{nx} × {ny} × {nz} hücre çok fazla: hücreleri büyütün.");
            var origin = s.Min - new Vec3(Add(0) * dx, Add(2) * dx, Add(4) * dx);
            Vec3 Centre(int x, int y, int z) => origin + new Vec3((x + 0.5) * dx, (y + 0.5) * dx, (z + 0.5) * dx);

            // the speed to expect: the velocity faces', else what the pressures drive through the box's narrowest side
            double vmax = s.Faces.Where(f => f?.Kind == FlowFace.Velocity).Select(f => f!.VelocityMs.Length).DefaultIfEmpty(0).Max();
            var pressures = s.Faces.Where(f => f?.Kind == FlowFace.Pressure).Select(f => f!.PressurePa).ToList();
            double dp = pressures.Count > 1 ? pressures.Max() - pressures.Min() : 0;
            // a wrapped z is no wall: the narrowest side the flow rubs against is of x and y then
            double narrow = Wraps(4) ? Math.Min(size.X, size.Y) : Math.Min(size.X, Math.Min(size.Y, size.Z)), longest = Math.Max(size.X, Math.Max(size.Y, size.Z));
            double driven = dp > 0 ? Math.Min(Math.Sqrt(2 * dp / s.Density), dp * narrow * narrow / (8 * s.Viscosity * longest)) : 0;
            double expect = Math.Max(vmax, driven);
            var result = new DuctFlowResult();
            double dt = nu > 0 ? dx * dx / (6 * nu) : 1e-4;   // τ = 1
            if (expect > 0 && expect * dt / dx > 0.08)
            {
                dt = 0.08 * dx / expect;
                result.Notes.Add("Akış bu hücre için hızlı: kafesin viskozitesi Mach 0,1'in altında kalmak için düşürüldü (daha ince hücreler daha kararlı olur).");
            }

            // the lattice is slightly compressible: the pressures to expect (those given, or what the speed drives through the
            // box and its porous regions) change its density by at most a thousandth
            double drop = Math.Max(dp, expect * (32 * s.Viscosity * longest / (narrow * narrow) + s.Regions.Where(r => r.Kind == FlowRegion.Porous).Sum(r => r.Resistance * Math.Min(longest, (r.Max - r.Min).Length))));
            if (drop > 0) dt = Math.Min(dt, dx / Math.Sqrt(3000 * drop / s.Density));

            double nuLat = nu * dt / dx / dx, tau = 0.5 + 3 * nuLat;
            bool les = false;
            if (tau < 0.505)
            {
                // the lattice cannot hold so little viscosity: the eddies smaller than a cell are damped by Smagorinsky's
                // sub-grid model (LES) instead of piling up until the populations go negative and the field to NaN
                tau = 0.505;
                les = true;
                result.Notes.Add("Akışın hücre Reynolds sayısı yüksek: kafes viskozitesini tutamıyor; hücreden küçük girdaplar Smagorinsky modeliyle (LES) sönümlenir, sonuç kaba.");
            }

            result.TimeStep = dt;
            result.LatticeViscosity = (tau - 0.5) / 3;
            double scaleP = s.Density * (dx / dt) * (dx / dt);   // Pa per unit of lattice pressure (ρ_lat − 1)/3·3 …

            var lbm = new Lbm3D(nx, ny, nz, tau, 0) { Smagorinsky = les ? 0.17 : 0, FarField = LbmFarField.Open, PeriodicZ = Wraps(4) };
            // [cfd-sinir] a fast flow's eddies (an unsteady run's, a wake's) die out in a thin absorbing layer before the faces instead of
            // reflecting off them and blowing the lattice up; a slow duct flow has none and keeps its faces exact
            if (s.Seconds > 0 || expect * narrow / nu > 100) lbm.Sponge = Math.Max(4, Math.Min(nx, ny) / 16);
            for (int f = 0; f < 6; f++)
            {
                var face = s.Faces[f];
                if (face == null || face.Kind == FlowFace.Wall || face.Kind == FlowFace.Periodic) continue;
                if (face.Kind == FlowFace.Pressure)
                {
                    double rho = 1 + 3 * face.PressurePa / scaleP;
                    switch (f)
                    {
                        case 0: lbm.InletDensity = rho; break;
                        case 1: lbm.OutletDensity = rho; break;
                        case 2: lbm.YMinDensity = rho; break;
                        case 3: lbm.YMaxDensity = rho; break;
                        case 4: lbm.ZMinDensity = rho; break;
                        default: lbm.ZMaxDensity = rho; break;
                    }
                }
                else lbm.FaceVelocity[f] = (face.VelocityMs.X * dt / dx, face.VelocityMs.Y * dt / dx, face.VelocityMs.Z * dt / dx);
            }

            float[]? drag = null;
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                int i = lbm.Index(x, y, z);
                bool wall = (x == 0 && Walled(0)) || (x == nx - 1 && Walled(1)) || (y == 0 && Walled(2)) || (y == ny - 1 && Walled(3)) || (z == 0 && Walled(4)) || (z == nz - 1 && Walled(5));
                var c = Centre(x, y, z);
                if (!wall && s.Solid != null && s.Solid(c)) wall = true;
                foreach (var r in s.Regions)
                {
                    if (c.X < r.Min.X || c.Y < r.Min.Y || c.Z < r.Min.Z || c.X > r.Max.X || c.Y > r.Max.Y || c.Z > r.Max.Z) continue;
                    if (r.Kind == FlowRegion.Solid) wall = true;
                    else if (r.Resistance > 0)
                    {
                        drag ??= new float[nx * ny * nz];
                        drag[i] = (float)(r.Resistance * dt / s.Density);
                    }
                }

                lbm.Solid[i] = wall;
            }

            lbm.Resistance = drag;
            bool unsteady = s.Seconds > 0;
            double stir = unsteady ? 0.01 * expect * dt / dx : 0;
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
                lbm.SetCell(x, y, z, 0, stir * Math.Sin(2 * Math.PI * x / nx) * Math.Sin(Math.PI * y / ny), 0);

            // stepped until every open face's flow settles
            int[] axis = { 0, 0, 1, 1, 2, 2 };
            int Inside(int f) => f % 2 == 0 ? Add(f) + 1 : (f < 2 ? nx : f < 4 ? ny : nz) - 2 - Add(f);
            double[] last = new double[6];
            int steps = 0, chunk = 200;
            double flowScale = dx * dx * dx / dt;
            // a velocity face carries its flow: its velocity trimmed at each check so the first slice inside carries u·A
            var target = new double[6];
            var given = new (double X, double Y, double Z)?[6];
            for (int f = 0; f < 6; f++)
            {
                if (!(lbm.FaceVelocity[f] is { } v)) continue;
                given[f] = v;
                int fluid = 0, at = Inside(f);
                for (int b = 0; b < (axis[f] == 2 ? ny : nz); b++)
                for (int a = 0; a < (axis[f] == 0 ? ny : nx); a++)
                {
                    int i = axis[f] == 0 ? lbm.Index(at, a, b) : axis[f] == 1 ? lbm.Index(a, at, b) : lbm.Index(a, b, at);
                    if (!lbm.Solid[i]) fluid++;
                }

                target[f] = (axis[f] == 0 ? v.X : axis[f] == 1 ? v.Y : v.Z) * fluid;
            }

            var trim = new double[] { 1, 1, 1, 1, 1, 1 };
            // at least twice the time the viscosity takes across the narrowest side, or ten passes of the flow through the box when
            // that is sooner (a fast flow is developed long before its viscosity has crossed the duct)
            double viscous = 2 * narrow * narrow / nu, through = expect > 0 ? 10 * longest / expect : double.PositiveInfinity;
            int least = (int)Math.Min(s.MaxSteps, Math.Max(5 * chunk, Math.Min(viscous, through) / dt));
            if (unsteady && expect > 0) least = (int)Math.Min(s.MaxSteps, Math.Max(5 * chunk, 2 * longest / expect / dt));   // [cfd-sinir] developed: the flow through the box twice (not the viscous time across it, which a shedding wake never reaches)
            // a flow that keeps swinging (a wake at high Reynolds number) never settles step to step: it is taken as settled in the
            // mean when two windows of 25 checks in a row give the same mean flows, and the answer is the last window's mean
            // the open faces' layers: a cell where two meet is a velocity's before a pressure's, as the solver holds it, and shared by pressures
            var layer = new int[6][];
            var share = new double[6][];
            int At(int f, int i) => axis[f] == 0 ? i % nx : axis[f] == 1 ? i / nx % ny : i / (nx * ny);
            bool In(int f, int i) => Open(f) && At(f, i) == (f % 2 == 0 ? 0 : (f < 2 ? nx : f < 4 ? ny : nz) - 1);
            for (int f = 0; f < 6; f++)
            {
                if (!Open(f)) continue;
                var cells = new List<int>();
                var parts = new List<double>();
                for (int i = 0; i < nx * ny * nz; i++)
                {
                    if (!In(f, i)) continue;
                    int first = Enumerable.Range(0, 6).Where(o => given[o] != null && In(o, i)).DefaultIfEmpty(-1).First();
                    if (first >= 0 && first != f) continue;
                    cells.Add(i);
                    parts.Add(first == f ? 1 : 1.0 / Enumerable.Range(0, 6).Count(o => In(o, i)));
                }

                (layer[f], share[f]) = (cells.ToArray(), parts.ToArray());
            }

            // along the face's axis, as a flow through a slice is
            double Through(int f) => (f % 2 == 0 ? 1 : -1) * lbm.Given(layer[f], share[f]);

            // [cift-adim] every reading is the mean of two steps in a row: with little viscosity to a cell the lattice keeps a
            // flicker that turns round at each step (1 − 1/τ near −1), strongest beside a held pressure. In a settled flow the mean
            // of the two is the flow exactly; one step alone, always the even one, showed a flow that never balanced.
            var before = new double[6];
            var pressure = new double[6];
            const int window = 25;
            var winQ = new double[6];
            var winP = new double[6];
            double[]? lastMeanQ = null;
            int inWindow = 0;
            bool inMean = false;
            while (steps < s.MaxSteps && !cancel.IsCancellationRequested)
            {
                lbm.Step(chunk - 1, cancel);
                for (int f = 0; f < 6; f++)
                {
                    if (!Open(f)) continue;
                    before[f] = Through(f);
                    pressure[f] = lbm.MeanPressure(axis[f], Inside(f)) / 2;
                }

                lbm.Step(1, cancel);
                steps += chunk;
                if ((steps / chunk) % 10 == 0) Finite(lbm);
                double change = 0, size0 = 0, balance = 0;
                for (int f = 0; f < 6; f++)
                {
                    if (!Open(f)) continue;
                    double q = (before[f] + Through(f)) / 2;
                    pressure[f] += lbm.MeanPressure(axis[f], Inside(f)) / 2;
                    change = Math.Max(change, Math.Abs(q - last[f]));
                    size0 = Math.Max(size0, Math.Abs(q));
                    balance += f % 2 == 0 ? q : -q;   // what comes in less what goes out
                    last[f] = q;
                    if (given[f] is { } g && Math.Abs(q) > 1e-30 && Math.Sign(q) == Math.Sign(target[f]))
                    {
                        trim[f] *= 1 + 0.5 * (target[f] / q - 1);
                        lbm.FaceVelocity[f] = (g.X * trim[f], g.Y * trim[f], g.Z * trim[f]);
                    }
                }

                if (!double.IsFinite(size0) || !double.IsFinite(balance)) throw new ArgumentException(Diverged);
                // settled: the flows hardly change and what comes in goes out (an unsteady run only develops here: see below)
                if (unsteady && steps >= least) break;
                if (steps >= least && change <= s.Tolerance * Math.Max(size0, 1e-30) && Math.Abs(balance) <= 5e-3 * Math.Max(size0, 1e-30))
                {
                    result.Converged = true;
                    break;
                }

                if (!unsteady && steps >= least)
                {
                    for (int f = 0; f < 6; f++)
                    {
                        if (!Open(f)) continue;
                        winQ[f] += last[f];
                        winP[f] += pressure[f];
                    }

                    if (++inWindow == window)
                    {
                        var meanQ = winQ.Select(q => q / window).ToArray();
                        double scale = meanQ.Select(Math.Abs).Max(), meanBalance = Enumerable.Range(0, 6).Where(Open).Sum(f => f % 2 == 0 ? meanQ[f] : -meanQ[f]);
                        if (lastMeanQ != null && Enumerable.Range(0, 6).All(f => Math.Abs(meanQ[f] - lastMeanQ[f]) <= 1e-2 * Math.Max(scale, 1e-30))
                            && Math.Abs(meanBalance) <= 1e-2 * Math.Max(scale, 1e-30))
                        {
                            inMean = true;
                            result.Converged = true;
                            for (int f = 0; f < 6; f++)
                            {
                                last[f] = meanQ[f];
                                winP[f] /= window;
                            }

                            break;
                        }

                        lastMeanQ = meanQ;
                        Array.Clear(winQ, 0, 6);
                        Array.Clear(winP, 0, 6);
                        inWindow = 0;
                    }
                }
            }

            if (unsteady && !cancel.IsCancellationRequested) Follow(s, lbm, result, origin, dx, dt, scaleP, Open, axis, Inside, ref steps, cancel);
            result.Steps = steps;
            if (!result.Converged && !unsteady) result.Notes.Add("Adımlar bittiğinde akış henüz oturmamıştı.");
            for (int f = 0; f < 6 && (unsteady || steps == 0); f++)
                if (Open(f)) (last[f], pressure[f]) = (Through(f), lbm.MeanPressure(axis[f], Inside(f)));
            if (inMean) result.Notes.Add($"Akış oturmuyor, dalgalanıyor: debiler ve basınçlar son {window * chunk} adımın ortalaması; dalgalanmayı izlemek için süre (seconds) verin.");
            for (int f = 0; f < 6; f++)
            {
                if (!Open(f))
                {
                    result.Inflow[f] = double.NaN;
                    result.MeanPressure[f] = double.NaN;
                    continue;
                }

                double q = last[f] * flowScale;
                result.Inflow[f] = f % 2 == 0 ? q : -q;
                result.MeanPressure[f] = ((inMean ? winP[f] : pressure[f]) * 3 - 1) / 3 * scaleP;
            }

            // the field: this step's and the next one's mean
            var flowX = Enumerable.Range(0, nx).Select(x => lbm.FlowRate(0, x)).ToArray();
            var pressureX = Enumerable.Range(0, nx).Select(x => lbm.MeanPressure(0, x)).ToArray();
            float[] ux = (float[])lbm.Ux.Clone(), uy = (float[])lbm.Uy.Clone(), uz = (float[])lbm.Uz.Clone();
            lbm.Step(1);
            result.SliceFlowX = Enumerable.Range(0, nx).Select(x => (flowX[x] + lbm.FlowRate(0, x)) / 2 * flowScale).ToArray();
            result.SlicePressureX = Enumerable.Range(0, nx).Select(x => ((pressureX[x] + lbm.MeanPressure(0, x)) / 2 * 3 - 1) / 3 * scaleP).ToArray();
            // an open face's own cells hold what the face is given (its velocity, up to the walls), not what crosses them
            if (Open(0)) result.SliceFlowX[0] = result.Inflow[0];
            if (Open(1)) result.SliceFlowX[nx - 1] = -result.Inflow[1];
            double umax = 0;
            for (int i = 0; i < lbm.Solid.Length; i++)
            {
                if (lbm.Solid[i]) continue;
                double vx = (ux[i] + lbm.Ux[i]) / 2.0, vy = (uy[i] + lbm.Uy[i]) / 2.0, vz = (uz[i] + lbm.Uz[i]) / 2.0;
                umax = Math.Max(umax, Math.Sqrt(vx * vx + vy * vy + vz * vz));
            }

            result.MaxSpeed = umax * dx / dt;
            result.Reynolds = result.MaxSpeed * narrow / nu;
            if (unsteady && double.IsFinite(result.StrouhalLength)) result.Reynolds = result.StrouhalSpeed * result.StrouhalLength / nu;   // the body's
            return result;
        }

        /// <summary>
        /// [cfd-sinir] An unsteady run after it has developed: the flow followed for the spec's seconds, the cross-flow velocity at
        /// the probe sampled 40 times a shedding period at least, the pressure drop between the open faces with it. The main flow
        /// runs along the axis of the open faces; the cross-flow is the other axis of the two that are not wrapped (y for flow
        /// along x in a slice). The frequency is the strongest of the sampled swing's spectrum (a fine scan, not an FFT's bins).
        /// </summary>
        private static void Follow(DuctFlowSpec s, Lbm3D lbm, DuctFlowResult result, Vec3 origin, double dx, double dt, double scaleP, Func<int, bool> open,
            int[] axis, Func<int, int> inside, ref int steps, CancellationToken cancel)
        {
            int nx = lbm.Nx, ny = lbm.Ny, nz = lbm.Nz;
            // the main axis: the open faces'; the cross axis: of the other two, not z when it wraps, else y
            int main = Enumerable.Range(0, 6).Where(open).Select(f => axis[f]).DefaultIfEmpty(0).First();
            int cross = main == 0 ? 1 : main == 1 ? 0 : 0;
            if (main == 2) cross = 0;
            int[] n = { nx, ny, nz };

            // the solids inside the box (not the wall layers): their extent across the flow and their downstream end
            int lo = int.MaxValue, hi = int.MinValue, back = int.MinValue, mid = 0, count = 0;
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                int i = lbm.Index(x, y, z);
                if (!lbm.Solid[i]) continue;
                int[] c = { x, y, z };
                bool edge = false;
                for (int a = 0; a < 3; a++)
                    if (c[a] == 0 || c[a] == n[a] - 1) edge = true;
                if (edge) continue;
                lo = Math.Min(lo, c[cross]);
                hi = Math.Max(hi, c[cross]);
                back = Math.Max(back, c[main]);
                mid += c[cross];
                count++;
            }

            double width = s.Length > 0 ? s.Length : count > 0 ? (hi - lo + 1) * dx : double.NaN;
            Vec3 probe;
            if (s.Probe is { } p) probe = p;
            else if (count > 0)
            {
                // two widths behind the body, on its middle line (half a cell off it, where the swing is not zero by symmetry)
                double[] at = new double[3];
                at[main] = (back + 0.5) * dx + 2 * width;
                at[cross] = ((double)mid / count + 0.5) * dx + 0.5 * dx;
                int third = 3 - main - cross;
                at[third] = n[third] * dx / 2;
                probe = origin + new Vec3(at[0], at[1], at[2]);
            }
            else probe = origin + new Vec3(nx * dx / 2, ny * dx / 2, nz * dx / 2);

            int px = Math.Clamp((int)Math.Floor((probe.X - origin.X) / dx), 0, nx - 1), py = Math.Clamp((int)Math.Floor((probe.Y - origin.Y) / dx), 0, ny - 1),
                pz = Math.Clamp((int)Math.Floor((probe.Z - origin.Z) / dx), 0, nz - 1);
            result.ProbeAt = origin + new Vec3((px + 0.5) * dx, (py + 0.5) * dx, (pz + 0.5) * dx);
            int pi = lbm.Index(px, py, pz);

            // the speed: the mean through the inflow face
            int inflow = Enumerable.Range(0, 6).Where(open).FirstOrDefault(f => (f % 2 == 0 ? 1 : -1) * lbm.FlowRate(axis[f], inside(f)) > 0);
            double area = 0;
            int at0 = inside(inflow);
            for (int b = 0; b < (axis[inflow] == 2 ? ny : nz); b++)
            for (int a = 0; a < (axis[inflow] == 0 ? ny : nx); a++)
            {
                int i = axis[inflow] == 0 ? lbm.Index(at0, a, b) : axis[inflow] == 1 ? lbm.Index(a, at0, b) : lbm.Index(a, b, at0);
                if (!lbm.Solid[i]) area += 1;
            }

            // a velocity face's own speed (the free stream given); else the mean through the inflow face
            double speed = s.Faces[inflow]?.Kind == FlowFace.Velocity ? s.Faces[inflow]!.VelocityMs.Length
                : area > 0 ? Math.Abs(lbm.FlowRate(axis[inflow], inside(inflow))) / area * dx / dt : double.NaN;
            result.StrouhalLength = width;
            result.StrouhalSpeed = speed;

            // sampled 40 times a period at St 0.5 at least, every step at most
            double fastest = double.IsFinite(width) && width > 0 && speed > 0 ? 0.5 * speed / width : 1 / (200 * dt);
            int every = Math.Max(1, (int)Math.Floor(1 / (40 * fastest * dt)));
            int total = (int)Math.Ceiling(s.Seconds / dt);
            var times = new List<double>();
            var cross1 = new List<double>();
            var drops = new List<double>();
            var opens = Enumerable.Range(0, 6).Where(open).ToList();
            for (int k = 0; k < total && !cancel.IsCancellationRequested; k += every)
            {
                lbm.Step(every, cancel);
                steps += every;
                double u = cross == 0 ? lbm.Ux[pi] : cross == 1 ? lbm.Uy[pi] : lbm.Uz[pi];
                if (!double.IsFinite(u)) throw new ArgumentException(Diverged);
                if ((k / every) % 200 == 199) Finite(lbm);
                times.Add(k * dt);
                cross1.Add(u * dx / dt);
                if (opens.Count >= 2)
                {
                    var ps = opens.Select(f => (lbm.MeanPressure(axis[f], inside(f)) * 3 - 1) / 3 * scaleP).ToList();
                    drops.Add(ps.Max() - ps.Min());
                }
            }

            result.ProbeTimes = times.ToArray();
            result.ProbeCross = cross1.ToArray();
            if (drops.Count > 0)
            {
                result.DropMean = drops.Average();
                result.DropSwing = (drops.Max() - drops.Min()) / 2;
            }

            // the strongest frequency of the swing: a fine scan of its spectrum between two periods in the record and 40 samples a period
            int m = cross1.Count;
            if (m < 16) return;
            double mean = cross1.Average(), rms = Math.Sqrt(cross1.Average(v => (v - mean) * (v - mean)));
            if (!(rms > 1e-3 * Math.Max(speed, 1e-12))) return;   // it does not swing
            double span = times[m - 1] - times[0] + every * dt, fLo = 2 / span, fHi = 1 / (4 * every * dt);
            double best = 0, bestF = double.NaN;
            int scan = 2000;
            for (int q = 0; q <= scan; q++)
            {
                double f = fLo * Math.Pow(fHi / fLo, q / (double)scan), re = 0, im = 0;
                for (int k = 0; k < m; k++)
                {
                    double ph = 2 * Math.PI * f * times[k], v = cross1[k] - mean;
                    re += v * Math.Cos(ph);
                    im += v * Math.Sin(ph);
                }

                double power = re * re + im * im;
                if (power > best)
                {
                    best = power;
                    bestF = f;
                }
            }

            result.SheddingHz = bestF;
            if (double.IsFinite(width) && speed > 0) result.Strouhal = bestF * width / speed;
            if (span * bestF < 6) result.Notes.Add("Altı kopma periyodundan azı izlendi: daha uzun bir koşu frekansı daha yakından verir.");
        }
    }
}
