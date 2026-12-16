using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [render] A recorded flow at one instant, sampled anywhere: its velocity (m/s, world), its gauge pressure (Pa; NaN
    /// where the flow does not keep one) and how much of a point is the fluid (1 inside, 0 in a solid or outside it).
    /// </summary>
    public interface IFlowField
    {
        /// <summary>The flow's finest scale (m): a particle spacing, a grid cell. Streamlines step a fraction of it.</summary>
        double Scale { get; }

        /// <summary>[hava-ince] The scale at a place, where the flow is solved finer in one part of it than in another.</summary>
        double ScaleAt(Vec3 p) => Scale;

        bool TrySample(Vec3 p, out Vec3 velocity, out double pressure, out double fraction);
    }

    /// <summary>
    /// [render] What is drawn from a flow field: streamlines through it as it stands (fourth-order Runge–Kutta by arc length,
    /// both ways from a seed, closing on a vortex) and a section plane's speeds and pressures.
    /// </summary>
    public static class FlowLines
    {
        /// <summary>
        /// A streamline from a seed, both ways, until it leaves the fluid (less than half of a point fluid), comes to rest or
        /// closes on itself: its points with their speeds, upstream first.
        /// </summary>
        public static List<(Vec3 Position, double Speed)> Streamline(IFlowField f, Vec3 seed, int maxSteps = 400, double stepOfScale = 0.5)
        {
            var forward = Trace(f, seed, 1, maxSteps, stepOfScale, out bool closed);
            if (closed) return forward;   // round a vortex and back to the seed: the whole of it
            var back = Trace(f, seed, -1, maxSteps, stepOfScale, out _);
            back.Reverse();
            if (back.Count > 0) back.RemoveAt(back.Count - 1);   // the seed is in both
            back.AddRange(forward);
            return back;
        }

        private static List<(Vec3, double)> Trace(IFlowField f, Vec3 seed, int sign, int maxSteps, double stepOfScale, out bool closed)
        {
            closed = false;
            var line = new List<(Vec3, double)>();
            if (!Inside(f, seed, out var v0)) return line;
            line.Add((seed, v0.Length));
            var p = seed;
            double travelled = 0;
            for (int n = 0; n < maxSteps; n++)
            {
                double ds = stepOfScale * f.ScaleAt(p);
                // by arc length: each step a fixed distance along the flow, so slow fluid is traced as far as fast
                Vec3 Dir(Vec3 at, out bool ok)
                {
                    ok = Inside(f, at, out var u);
                    double s = u.Length;
                    if (!ok || s < 1e-6) ok = false;
                    return ok ? u * (sign / s) : Vec3.Zero;
                }

                var k1 = Dir(p, out bool o1);
                if (!o1) break;
                var k2 = Dir(p + k1 * (0.5 * ds), out bool o2);
                var k3 = Dir(p + k2 * (0.5 * ds), out bool o3);
                var k4 = Dir(p + k3 * ds, out bool o4);
                if (!(o2 && o3 && o4)) break;
                var next = p + (k1 + k2 * 2 + k3 * 2 + k4) * (ds / 6);
                if (!Inside(f, next, out var vn)) break;
                travelled += ds;
                p = next;
                line.Add((p, vn.Length));
                if (travelled > 4 * f.Scale && (p - seed).Length < 0.5 * ds)
                {
                    closed = true;
                    break;
                }
            }

            return line;
        }

        private static bool Inside(IFlowField f, Vec3 p, out Vec3 velocity) => f.TrySample(p, out velocity, out _, out double fraction) && fraction >= 0.5;

        /// <summary>
        /// A section plane on a grid of <paramref name="nu"/> × <paramref name="nv"/> points from <paramref name="origin"/>
        /// along <paramref name="u"/> and <paramref name="v"/> (their lengths the plane's sides), row by row: each point's
        /// speed (m/s) and pressure (Pa), both NaN where the plane is not in the fluid.
        /// </summary>
        public static (double[] Speed, double[] Pressure) Section(IFlowField f, Vec3 origin, Vec3 u, Vec3 v, int nu, int nv)
        {
            var speed = new double[nu * nv];
            var pressure = new double[nu * nv];
            for (int j = 0; j < nv; j++)
                for (int i = 0; i < nu; i++)
                {
                    var p = origin + u * ((i + 0.5) / nu) + v * ((j + 0.5) / nv);
                    bool fluid = f.TrySample(p, out var w, out double pr, out double fraction) && fraction >= 0.5;
                    speed[j * nu + i] = fluid ? w.Length : double.NaN;
                    pressure[j * nu + i] = fluid ? pr : double.NaN;
                }

            return (speed, pressure);
        }

        /// <summary>
        /// [d3-9] The vorticity's size |∇×w| (1/s) on a section plane: central differences of the velocity a field's own
        /// scale either way along the world's axes; NaN where the point or a neighbour is not in the fluid.
        /// </summary>
        public static double[] VorticitySection(IFlowField f, Vec3 origin, Vec3 u, Vec3 v, int nu, int nv)
        {
            var curl = new double[nu * nv];
            bool At(Vec3 p, out Vec3 w)
            {
                bool ok = f.TrySample(p, out w, out _, out double fraction);
                return ok && fraction >= 0.5;
            }

            for (int j = 0; j < nv; j++)
                for (int i = 0; i < nu; i++)
                {
                    var p = origin + u * ((i + 0.5) / nu) + v * ((j + 0.5) / nv);
                    double h = Math.Max(1e-6, f.ScaleAt(p));
                    if (!At(p, out _) || !At(p + Vec3.UnitX * h, out var xp) || !At(p - Vec3.UnitX * h, out var xm) || !At(p + Vec3.UnitY * h, out var yp)
                        || !At(p - Vec3.UnitY * h, out var ym) || !At(p + Vec3.UnitZ * h, out var zp) || !At(p - Vec3.UnitZ * h, out var zm))
                    {
                        curl[j * nu + i] = double.NaN;
                        continue;
                    }

                    var dx = (xp - xm) / (2 * h);
                    var dy = (yp - ym) / (2 * h);
                    var dz = (zp - zm) / (2 * h);
                    curl[j * nu + i] = new Vec3(dy.Z - dz.Y, dz.X - dx.Z, dx.Y - dy.X).Length;
                }

            return curl;
        }
    }

    /// <summary>
    /// [render] A recorded air flow's 3D field at one frame (a wind tunnel's or the real air's over time): its velocity and
    /// gauge pressure on the recorded (coarsened) grid, interpolated trilinearly between cell centres; a solid cell is no air.
    /// </summary>
    public sealed class AirField : IFlowField
    {
        private readonly CfdResult _c;
        private readonly int _nx, _ny, _nz, _k;
        private readonly AirField? _near;

        private AirField(CfdResult c)
        {
            _c = c;
            _k = Math.Max(1, c.Field3DCoarse);
            _nx = (c.Nx + _k - 1) / _k;
            _ny = (c.Ny + _k - 1) / _k;
            _nz = (c.Nz + _k - 1) / _k;
            Scale = c.Dx * _k;
            _near = c.Near != null ? Of(c.Near) : null;
        }

        public double Scale { get; }

        public double ScaleAt(Vec3 p) => _near != null && _near.Within(p) >= 1 ? _near.Scale : Scale;

        /// <summary>How much the box has a say at a place: 1 two of its cells inside its faces, falling to 0 at them and outside.</summary>
        private double Within(Vec3 p)
        {
            var d = p - _c.Origin;
            double least = double.MaxValue;
            void Side(double at, double length) => least = Math.Min(least, Math.Min(at, length - at));
            Side(d.Dot(_c.AxisX), _c.Nx * _c.Dx);
            Side(d.Dot(_c.AxisY), _c.Ny * _c.Dx);
            Side(d.Dot(_c.AxisZ), _c.Nz * _c.Dx);
            return Math.Max(0, Math.Min(1, least / (2 * Scale)));
        }

        /// <summary>The frame's field; null when it kept no 3D velocity (recorded before it did, or a 2D flow).</summary>
        public static AirField? Of(CfdResult c) =>
            c.Is3D && c.Velocity3D is { } v && c.Nx > 0 && v.Length == 3 * ((c.Nx + Math.Max(1, c.Field3DCoarse) - 1) / Math.Max(1, c.Field3DCoarse))
                * ((c.Ny + Math.Max(1, c.Field3DCoarse) - 1) / Math.Max(1, c.Field3DCoarse)) * ((c.Nz + Math.Max(1, c.Field3DCoarse) - 1) / Math.Max(1, c.Field3DCoarse))
                ? new AirField(c)
                : null;

        public bool TrySample(Vec3 p, out Vec3 velocity, out double pressure, out double fraction)
        {
            // [hava-ince] the finer box's word where it has one, passing into the larger one's over its outer two cells
            double say = _near?.Within(p) ?? 0;
            if (say >= 1) return _near!.TrySample(p, out velocity, out pressure, out fraction);
            bool own = Sample(p, out velocity, out pressure, out fraction);
            if (say <= 0 || !_near!.TrySample(p, out var v, out double pr, out double share)) return own;
            if (!own)
            {
                (velocity, pressure, fraction) = (v, pr, share);
                return true;
            }

            velocity = velocity * (1 - say) + v * say;
            pressure = pressure * (1 - say) + pr * say;
            fraction = fraction * (1 - say) + share * say;
            return true;
        }

        private bool Sample(Vec3 p, out Vec3 velocity, out double pressure, out double fraction)
        {
            velocity = Vec3.Zero;
            pressure = double.NaN;
            fraction = 0;
            var d = p - _c.Origin;
            // in coarse cells, from the first coarse cell's centre
            double gx = d.Dot(_c.AxisX) / Scale - 0.5, gy = d.Dot(_c.AxisY) / Scale - 0.5, gz = d.Dot(_c.AxisZ) / Scale - 0.5;
            if (gx < -0.5 || gy < -0.5 || gz < -0.5 || gx > _nx - 0.5 || gy > _ny - 0.5 || gz > _nz - 0.5) return false;
            int x0 = (int)Math.Floor(gx), y0 = (int)Math.Floor(gy), z0 = (int)Math.Floor(gz);
            double fx = gx - x0, fy = gy - y0, fz = gz - z0;
            double sw = 0, vx = 0, vy = 0, vz = 0, pr = 0;
            var vel = _c.Velocity3D!;
            var pre = _c.Pressure3D;
            var solid = _c.Solid3D;
            for (int c = 0; c < 8; c++)
            {
                int x = Math.Max(0, Math.Min(_nx - 1, x0 + (c & 1))), y = Math.Max(0, Math.Min(_ny - 1, y0 + ((c >> 1) & 1))), z = Math.Max(0, Math.Min(_nz - 1, z0 + ((c >> 2) & 1)));
                double w = ((c & 1) != 0 ? fx : 1 - fx) * (((c >> 1) & 1) != 0 ? fy : 1 - fy) * (((c >> 2) & 1) != 0 ? fz : 1 - fz);
                int i = (z * _ny + y) * _nx + x;
                if (solid != null && i < solid.Length && solid[i]) continue;
                sw += w;
                vx += w * vel[3 * i];
                vy += w * vel[3 * i + 1];
                vz += w * vel[3 * i + 2];
                if (pre != null && i < pre.Length) pr += w * pre[i];
            }

            fraction = sw;
            if (!(sw > 1e-9)) return false;
            velocity = new Vec3(vx / sw, vy / sw, vz / sw);
            pressure = pre != null ? pr / sw : double.NaN;
            return true;
        }

        /// <summary>
        /// The coarsening that keeps a grid of nx × ny × nz cells within about <paramref name="cells"/> cells (1: every cell),
        /// and the coarse grid's velocity (world, m/s, 3 per cell), gauge pressure (Pa) and solid cells (more than half
        /// solid), each coarse cell the mean of its fluid cells.
        /// </summary>
        public static (int Coarse, float[] Velocity, float[] Pressure, bool[] Solid) Coarsen(int nx, int ny, int nz, Func<int, int, int, (Vec3 Velocity, double Pressure, bool Solid)> cell, int cells = 40000)
        {
            int k = Math.Max(1, (int)Math.Ceiling(Math.Pow((double)nx * ny * nz / cells, 1.0 / 3)));
            int cx = (nx + k - 1) / k, cy = (ny + k - 1) / k, cz = (nz + k - 1) / k;
            var v = new float[3 * cx * cy * cz];
            var p = new float[cx * cy * cz];
            var s = new bool[cx * cy * cz];
            for (int z = 0; z < cz; z++)
                for (int y = 0; y < cy; y++)
                    for (int x = 0; x < cx; x++)
                    {
                        int fluid = 0, all = 0;
                        double sx = 0, sy = 0, sz = 0, sp = 0;
                        for (int dz = 0; dz < k && z * k + dz < nz; dz++)
                            for (int dy = 0; dy < k && y * k + dy < ny; dy++)
                                for (int dx = 0; dx < k && x * k + dx < nx; dx++)
                                {
                                    all++;
                                    var c = cell(x * k + dx, y * k + dy, z * k + dz);
                                    if (c.Solid) continue;
                                    fluid++;
                                    sx += c.Velocity.X;
                                    sy += c.Velocity.Y;
                                    sz += c.Velocity.Z;
                                    sp += c.Pressure;
                                }

                        int i = (z * cy + y) * cx + x;
                        s[i] = 2 * fluid < all;
                        if (fluid == 0) continue;
                        v[3 * i] = (float)(sx / fluid);
                        v[3 * i + 1] = (float)(sy / fluid);
                        v[3 * i + 2] = (float)(sz / fluid);
                        p[i] = (float)(sp / fluid);
                    }

            return (k, v, p, s);
        }
    }
}
