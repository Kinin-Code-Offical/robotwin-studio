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
        public static DuctFlowResult Solve(DuctFlowSpec s, CancellationToken cancel = default)
        {
            double dx = s.Cell, nu = s.Viscosity / s.Density;
            var size = s.Max - s.Min;
            if (!(dx > 0) || size.X <= 2 * dx || size.Y <= 2 * dx || size.Z <= 2 * dx) throw new ArgumentException("the box needs at least three cells along each side");
            bool Walled(int f) => s.Faces[f] == null || s.Faces[f]!.Kind == FlowFace.Wall;
            // one more cell outside each wall face, solid
            int Add(int f) => Walled(f) ? 1 : 0;
            int nx = (int)Math.Round(size.X / dx) + Add(0) + Add(1), ny = (int)Math.Round(size.Y / dx) + Add(2) + Add(3), nz = (int)Math.Round(size.Z / dx) + Add(4) + Add(5);
            if ((long)nx * ny * nz > 4_000_000) throw new ArgumentException($"{nx} × {ny} × {nz} cells is too many: make the cells larger");
            var origin = s.Min - new Vec3(Add(0) * dx, Add(2) * dx, Add(4) * dx);
            Vec3 Centre(int x, int y, int z) => origin + new Vec3((x + 0.5) * dx, (y + 0.5) * dx, (z + 0.5) * dx);

            // the speed to expect: the velocity faces', else what the pressures drive through the box's narrowest side
            double vmax = s.Faces.Where(f => f?.Kind == FlowFace.Velocity).Select(f => f!.VelocityMs.Length).DefaultIfEmpty(0).Max();
            var pressures = s.Faces.Where(f => f?.Kind == FlowFace.Pressure).Select(f => f!.PressurePa).ToList();
            double dp = pressures.Count > 1 ? pressures.Max() - pressures.Min() : 0;
            double narrow = Math.Min(size.X, Math.Min(size.Y, size.Z)), longest = Math.Max(size.X, Math.Max(size.Y, size.Z));
            double driven = dp > 0 ? Math.Min(Math.Sqrt(2 * dp / s.Density), dp * narrow * narrow / (8 * s.Viscosity * longest)) : 0;
            double expect = Math.Max(vmax, driven);
            var result = new DuctFlowResult();
            double dt = nu > 0 ? dx * dx / (6 * nu) : 1e-4;   // τ = 1
            if (expect > 0 && expect * dt / dx > 0.08)
            {
                dt = 0.08 * dx / expect;
                result.Notes.Add("The flow is fast for this cell: the lattice's viscosity is lowered to keep it below Mach 0.1 (finer cells would be steadier).");
            }

            // the lattice is slightly compressible: the pressures to expect (those given, or what the speed drives through the
            // box and its porous regions) change its density by at most a thousandth
            double drop = Math.Max(dp, expect * (32 * s.Viscosity * longest / (narrow * narrow) + s.Regions.Where(r => r.Kind == FlowRegion.Porous).Sum(r => r.Resistance * Math.Min(longest, (r.Max - r.Min).Length))));
            if (drop > 0) dt = Math.Min(dt, dx / Math.Sqrt(3000 * drop / s.Density));

            double nuLat = nu * dt / dx / dx, tau = 0.5 + 3 * nuLat;
            if (tau < 0.505)
            {
                tau = 0.505;
                result.Notes.Add("The flow's cell Reynolds number is high: the lattice cannot hold its viscosity; the result is coarse.");
            }

            result.TimeStep = dt;
            result.LatticeViscosity = (tau - 0.5) / 3;
            double scaleP = s.Density * (dx / dt) * (dx / dt);   // Pa per unit of lattice pressure (ρ_lat − 1)/3·3 …

            var lbm = new Lbm3D(nx, ny, nz, tau, 0) { Smagorinsky = 0, FarField = LbmFarField.Open };
            for (int f = 0; f < 6; f++)
            {
                var face = s.Faces[f];
                if (face == null || face.Kind == FlowFace.Wall) continue;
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
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
                lbm.SetCell(x, y, z, 0, 0, 0);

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
            // at least twice the time the viscosity takes across the narrowest side
            int least = (int)Math.Min(s.MaxSteps, Math.Max(5 * chunk, 2 * narrow * narrow / nu / dt));
            while (steps < s.MaxSteps && !cancel.IsCancellationRequested)
            {
                lbm.Step(chunk, cancel);
                steps += chunk;
                double change = 0, size0 = 0, balance = 0;
                for (int f = 0; f < 6; f++)
                {
                    if (Walled(f)) continue;
                    double q = lbm.FlowRate(axis[f], Inside(f));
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

                // settled: the flows hardly change and what comes in goes out
                if (steps >= least && change <= s.Tolerance * Math.Max(size0, 1e-30) && Math.Abs(balance) <= 5e-3 * Math.Max(size0, 1e-30))
                {
                    result.Converged = true;
                    break;
                }
            }

            result.Steps = steps;
            if (!result.Converged) result.Notes.Add("The flow had not settled when the steps ran out.");
            for (int f = 0; f < 6; f++)
            {
                if (Walled(f))
                {
                    result.Inflow[f] = double.NaN;
                    result.MeanPressure[f] = double.NaN;
                    continue;
                }

                double q = lbm.FlowRate(axis[f], Inside(f)) * flowScale;
                result.Inflow[f] = f % 2 == 0 ? q : -q;
                result.MeanPressure[f] = (lbm.MeanPressure(axis[f], Inside(f)) * 3 - 1) / 3 * scaleP;
            }

            result.SliceFlowX = Enumerable.Range(0, nx).Select(x => lbm.FlowRate(0, x) * flowScale).ToArray();
            result.SlicePressureX = Enumerable.Range(0, nx).Select(x => (lbm.MeanPressure(0, x) * 3 - 1) / 3 * scaleP).ToArray();
            double umax = 0;
            for (int i = 0; i < lbm.Solid.Length; i++)
                if (!lbm.Solid[i]) umax = Math.Max(umax, Math.Sqrt(lbm.Ux[i] * lbm.Ux[i] + lbm.Uy[i] * lbm.Uy[i] + lbm.Uz[i] * lbm.Uz[i]));
            result.MaxSpeed = umax * dx / dt;
            result.Reynolds = result.MaxSpeed * narrow / nu;
            return result;
        }
    }
}
