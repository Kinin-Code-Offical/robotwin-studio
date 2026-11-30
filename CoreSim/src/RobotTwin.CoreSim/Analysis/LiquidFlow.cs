using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [render] A recorded liquid's flow at one frame as a field: its velocity anywhere in it, interpolated from its particles
    /// the way the solver sees them (SPH, a cubic spline over two spacings, normalised by the kernel's own sum so a uniform
    /// flow is exact), and how much of a point is liquid. Each particle's velocity is its move since the frame before (the
    /// particles keep their numbers). From it: streamlines through the frozen flow (fourth-order Runge–Kutta), a section
    /// plane's speeds and the particles' own paths over the recording. What the render draws a liquid's flow with.
    /// </summary>
    public sealed class LiquidFlow
    {
        private readonly float[] _x;
        private readonly double[] _v;
        private readonly double _h, _support, _cell, _norm, _volume;
        private readonly Dictionary<(int, int, int), List<int>> _grid = new Dictionary<(int, int, int), List<int>>();

        private LiquidFlow(float[] positions, double[] velocities, double spacing)
        {
            _x = positions;
            _v = velocities;
            Spacing = spacing;
            _h = spacing;                // the kernel's smoothing length
            _support = 2 * spacing;      // its reach
            _cell = _support;
            _norm = 1 / (Math.PI * _h * _h * _h);   // the 3D cubic spline's
            _volume = spacing * spacing * spacing;  // each particle's share of the liquid
            for (int i = 0; i < Count; i++) Cell(i).Add(i);
        }

        /// <summary>The particle spacing (m).</summary>
        public double Spacing { get; }

        public int Count => _x.Length / 3;

        /// <summary>A recorded liquid's flow at a frame (its velocities from the frame before); null for its first frame.</summary>
        public static LiquidFlow? At(LiquidTrack track, int frame)
        {
            if (frame <= 0 || frame >= track.Frames.Count) return null;
            var a = track.Positions(frame - 1);
            var b = track.Positions(frame);
            double dt = track.Times[frame] - track.Times[frame - 1];
            if (!(dt > 0) || a.Length != b.Length) return null;
            var v = new double[b.Length];
            for (int i = 0; i < b.Length; i++) v[i] = (b[i] - a[i]) / dt;
            return new LiquidFlow(b, v, track.Spacing > 0 ? track.Spacing : 0.0025);
        }

        /// <summary>A flow from particles' positions and velocities (x, y, z each), for a live liquid or a test.</summary>
        public static LiquidFlow Of(float[] positions, double[] velocities, double spacing) => new LiquidFlow(positions, velocities, spacing);

        /// <summary>A particle's position and velocity.</summary>
        public (Vec3 Position, Vec3 Velocity) Particle(int i) =>
            (new Vec3(_x[3 * i], _x[3 * i + 1], _x[3 * i + 2]), new Vec3(_v[3 * i], _v[3 * i + 1], _v[3 * i + 2]));

        /// <summary>
        /// The flow at a point: its velocity (m/s) and how much of it is liquid (Σ V·W: about 1 inside, 0 outside; the
        /// velocity is the kernel-weighted mean of the particles within reach). False where no particle is within reach.
        /// </summary>
        public bool TrySample(Vec3 p, out Vec3 velocity, out double fraction)
        {
            double sw = 0, vx = 0, vy = 0, vz = 0;
            var (cx, cy, cz) = Key(p.X, p.Y, p.Z);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (!_grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
                        foreach (int j in list)
                        {
                            double rx = p.X - _x[3 * j], ry = p.Y - _x[3 * j + 1], rz = p.Z - _x[3 * j + 2];
                            double r = Math.Sqrt(rx * rx + ry * ry + rz * rz);
                            if (r >= _support) continue;
                            double w = Kernel(r);
                            sw += w;
                            vx += w * _v[3 * j];
                            vy += w * _v[3 * j + 1];
                            vz += w * _v[3 * j + 2];
                        }
                    }

            fraction = sw * _volume;
            if (!(sw > 0))
            {
                velocity = Vec3.Zero;
                return false;
            }

            velocity = new Vec3(vx / sw, vy / sw, vz / sw);
            return true;
        }

        /// <summary>
        /// A streamline through the frozen flow from a seed, both ways (fourth-order Runge–Kutta, steps of a fraction of the
        /// spacing), until it leaves the liquid (less than half of a point liquid), comes to rest or closes on itself: its
        /// points with their speeds, upstream first.
        /// </summary>
        public List<(Vec3 Position, double Speed)> Streamline(Vec3 seed, int maxSteps = 400, double stepOfSpacing = 0.5)
        {
            var forward = Trace(seed, 1, maxSteps, stepOfSpacing, out bool closed);
            if (closed) return forward;   // round a vortex and back to the seed: the whole of it
            var back = Trace(seed, -1, maxSteps, stepOfSpacing, out _);
            back.Reverse();
            if (back.Count > 0) back.RemoveAt(back.Count - 1);   // the seed is in both
            back.AddRange(forward);
            return back;
        }

        private List<(Vec3, double)> Trace(Vec3 seed, int sign, int maxSteps, double stepOfSpacing, out bool closed)
        {
            closed = false;
            var line = new List<(Vec3, double)>();
            if (!Inside(seed, out var v0)) return line;
            line.Add((seed, v0.Length));
            var p = seed;
            double ds = stepOfSpacing * Spacing, travelled = 0;
            for (int n = 0; n < maxSteps; n++)
            {
                // by arc length: each step a fixed distance along the flow, so slow water is traced as far as fast
                Vec3 Dir(Vec3 at, out bool ok)
                {
                    ok = Inside(at, out var u);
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
                if (!Inside(next, out var vn)) break;
                travelled += ds;
                p = next;
                line.Add((p, vn.Length));
                // closed on itself (a vortex's ring): stop once it comes back to where it began
                if (travelled > 4 * Spacing && (p - seed).Length < 0.5 * ds)
                {
                    closed = true;
                    break;
                }
            }

            return line;
        }

        private bool Inside(Vec3 p, out Vec3 velocity) => TrySample(p, out velocity, out double fraction) && fraction >= 0.5;

        /// <summary>
        /// A section plane's speeds (m/s) on a grid of <paramref name="nu"/> × <paramref name="nv"/> points from
        /// <paramref name="origin"/> along <paramref name="u"/> and <paramref name="v"/> (their lengths the plane's sides), row
        /// by row; NaN where the plane is not in the liquid.
        /// </summary>
        public double[] Section(Vec3 origin, Vec3 u, Vec3 v, int nu, int nv)
        {
            var speeds = new double[nu * nv];
            for (int j = 0; j < nv; j++)
                for (int i = 0; i < nu; i++)
                {
                    var p = origin + u * ((i + 0.5) / nu) + v * ((j + 0.5) / nv);
                    speeds[j * nu + i] = Inside(p, out var w) ? w.Length : double.NaN;
                }

            return speeds;
        }

        /// <summary>
        /// Seeds for streamlines spread over the liquid: the particles nearest the centres of a coarse grid's occupied cells
        /// (cells <paramref name="cellOfSpacing"/> spacings wide), at most <paramref name="most"/>, the fastest-moving cells first.
        /// </summary>
        public List<Vec3> Seeds(int most = 40, double cellOfSpacing = 6)
        {
            double c = cellOfSpacing * Spacing;
            var best = new Dictionary<(int, int, int), (int Index, double Speed)>();
            for (int i = 0; i < Count; i++)
            {
                var key = ((int)Math.Floor(_x[3 * i] / c), (int)Math.Floor(_x[3 * i + 1] / c), (int)Math.Floor(_x[3 * i + 2] / c));
                double s = Math.Sqrt(_v[3 * i] * _v[3 * i] + _v[3 * i + 1] * _v[3 * i + 1] + _v[3 * i + 2] * _v[3 * i + 2]);
                if (!best.TryGetValue(key, out var b) || s > b.Speed) best[key] = (i, s);
            }

            var seeds = new List<(Vec3 At, double Speed)>();
            foreach (var b in best.Values) seeds.Add((Particle(b.Index).Position, b.Speed));
            seeds.Sort((a, b) => b.Speed.CompareTo(a.Speed));
            var list = new List<Vec3>();
            for (int i = 0; i < Math.Min(most, seeds.Count); i++) list.Add(seeds[i].At);
            return list;
        }

        /// <summary>
        /// A recorded particle's path over the recording, frame by frame from <paramref name="from"/> to
        /// <paramref name="to"/> (its lasting number keeps it the same particle), for the render's flowing traces.
        /// </summary>
        public static List<Vec3> Path(LiquidTrack track, int particle, int from, int to)
        {
            var path = new List<Vec3>();
            for (int f = Math.Max(0, from); f <= Math.Min(to, track.Frames.Count - 1); f++)
            {
                var x = track.Positions(f);
                if (3 * particle + 2 >= x.Length) break;
                path.Add(new Vec3(x[3 * particle], x[3 * particle + 1], x[3 * particle + 2]));
            }

            return path;
        }

        /// <summary>The cubic spline of smoothing length h (support 2h): (1/πh³)·(1 − 1.5q² + 0.75q³) to q = 1, 0.25(2 − q)³ to 2.</summary>
        private double Kernel(double r)
        {
            double q = r / _h;
            if (q >= 2) return 0;
            return _norm * (q < 1 ? 1 - 1.5 * q * q + 0.75 * q * q * q : 0.25 * (2 - q) * (2 - q) * (2 - q));
        }

        private (int, int, int) Key(double x, double y, double z) => ((int)Math.Floor(x / _cell), (int)Math.Floor(y / _cell), (int)Math.Floor(z / _cell));

        private List<int> Cell(int i)
        {
            var key = Key(_x[3 * i], _x[3 * i + 1], _x[3 * i + 2]);
            if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<int>();
            return list;
        }
    }
}
