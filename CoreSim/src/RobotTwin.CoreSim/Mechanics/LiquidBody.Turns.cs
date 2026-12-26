using System;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yuz-donusu] Where two faces of a vessel meet at a small angle (a round glass is 24 flat ones) the water sees them turn into each other over its own
    /// particles' width. Pushed by the nearest face alone, a particle going round was turned by the whole angle at once and lost what it had into the next face, as in a blow:
    /// sin² 15° of its energy at every seam, and water stirred in a glass stood still in a second.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>The cosine of the angle (33°) up to which two faces are one wall that turns; at 36° and 45° the water beside one was stirred twice as much as beside two.</summary>
        private const double Shallow = 0.84;

        /// <summary>
        /// How far off a seam its faces begin to turn, in the grid's cells (half a spacing). Wider, what goes round keeps a little more (0.83 of it after half a second in 24 faces, for 0.74),
        /// but the water at rest is stirred by its own arrangement along such a wall: three times as much over a whole spacing.
        /// </summary>
        private const double TurnsOver = 1.5;

        /// <summary>
        /// The mean normal of the faces round each node, over <see cref="TurnsOver"/>, of those that turn little from the node's own, and the mean of their distances, whose slope it is (four numbers a
        /// node); none when no two of the body's faces do.
        /// </summary>
        private void TurnMap(Field f, float[] own, Func<Vec3, (double D, Vec3 N)> nearest)
        {
            int nx = f.Nx, ny = f.Ny, nz = f.Nz, r = (int)TurnsOver;
            double band = _h + 2 * f.Cell;
            // What lies nearest a sharp edge has a normal that goes round it little by little, and no two of them are far apart: such an edge is no wall that turns. A little way in from
            // the edge the nearest is the face its normal is further from; the same way in along that face's own normal, the other one is as near as the cosine of the edge's angle.
            var sharp = new bool[f.D.Length];
            Parallel.For(0, nz, z =>
            {
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int o = (z * ny + y) * nx + x;
                    if (!(f.D[o] > 0 && f.D[o] <= band + 2 * f.Cell)) continue;
                    var n = new Vec3(own[3 * o], own[3 * o + 1], own[3 * o + 2]);
                    var foot = f.Lo + new Vec3(x, y, z) * f.Cell - n * f.D[o];
                    double into = 0.05 * f.Cell;
                    sharp[o] = -nearest(foot - nearest(foot - n * into).N * into).D < Shallow * into;
                }
            });
            for (int o = 0; o < sharp.Length; o++)
                if (sharp[o]) (own[3 * o], own[3 * o + 1], own[3 * o + 2]) = (0, 0, 0);
            var taps = new System.Collections.Generic.List<(int X, int Y, int Z, double W)>();
            for (int z = -r; z <= r; z++)
            for (int y = -r; y <= r; y++)
            for (int x = -r; x <= r; x++)
            {
                double w = 1 - (x * x + y * y + z * z) / (TurnsOver * TurnsOver);
                if (w > 0) taps.Add((x, y, z, w));
            }

            var turn = new float[own.Length / 3 * 4];
            int turning = 0;
            Parallel.For(0, nz, z =>
            {
                bool any = false;
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int o = (z * ny + y) * nx + x;
                    if (f.D[o] > band || f.D[o] < -2 * f.Cell) continue;
                    double ax = own[3 * o], ay = own[3 * o + 1], az = own[3 * o + 2], sx = 0, sy = 0, sz = 0, sw = 0, sd = 0, mx = 0, my = 0, mz = 0;
                    foreach (var (dx, dy, dz, w) in taps)
                    {
                        int xx = x + dx, yy = y + dy, zz = z + dz;
                        if (xx < 0 || yy < 0 || zz < 0 || xx >= nx || yy >= ny || zz >= nz) continue;
                        int at = (zz * ny + yy) * nx + xx, p = 3 * at;
                        double bx = own[p], by = own[p + 1], bz = own[p + 2], c = ax * bx + ay * by + az * bz;
                        if (c < Shallow) continue;
                        any |= c < 0.9998;
                        sx += w * bx;
                        sy += w * by;
                        sz += w * bz;
                        sw += w;
                        sd += w * f.D[at];
                        mx += w * dx;
                        my += w * dy;
                        mz += w * dz;
                    }

                    double l = Math.Sqrt(sx * sx + sy * sy + sz * sz);
                    if (l < 1e-9) continue;
                    turn[4 * o] = (float)(sx / l);
                    turn[4 * o + 1] = (float)(sy / l);
                    turn[4 * o + 2] = (float)(sz / l);
                    turn[4 * o + 3] = (float)((sd - (mx * sx + my * sy + mz * sz) / sw * f.Cell) / sw);   // (by an edge the mean is of one side: brought back along the slope)
                }

                if (any) System.Threading.Interlocked.Exchange(ref turning, 1);
            });
            if (turning != 0) f.Turn = turn;
        }

        /// <summary>Whether two of a body's faces turn into each other for the water (for tests).</summary>
        internal bool HasWallsThatTurn(SceneBody b) => FieldOf(b)?.Turn != null;

        /// <summary>
        /// The normal <paramref name="n"/> of the face nearest to a point (both in the body's frame) as the faces round it turn into one another, and how far
        /// (<paramref name="d"/>) that wall is.
        /// </summary>
        private static Vec3 Turned(Field? f, Vec3 local, Vec3 n, ref double d)
        {
            if (f?.Turn is not { } t) return n;
            double u = (local.X - f.Lo.X) / f.Cell, v = (local.Y - f.Lo.Y) / f.Cell, w = (local.Z - f.Lo.Z) / f.Cell;
            if (!(u >= 0 && v >= 0 && w >= 0 && u < f.Nx - 1 && v < f.Ny - 1 && w < f.Nz - 1)) return n;
            int i = (int)u, j = (int)v, k = (int)w;
            double a = u - i, c = v - j, e = w - k, x = 0, y = 0, z = 0, far = 0, all = 0, offx = 0, offy = 0, offz = 0, bend = 0;
            for (int q = 0; q < 8; q++)
            {
                int o = 4 * (((k + (q >> 2)) * f.Ny + j + (q >> 1 & 1)) * f.Nx + i + (q & 1));
                double tx = t[o], ty = t[o + 1], tz = t[o + 2];
                if (tx * n.X + ty * n.Y + tz * n.Z < Shallow) continue;   // past a sharp edge, or a node that knows of no face
                double g = ((q & 1) != 0 ? a : 1 - a) * ((q >> 1 & 1) != 0 ? c : 1 - c) * ((q >> 2) != 0 ? e : 1 - e);
                x += g * tx;
                y += g * ty;
                z += g * tz;
                double ox = a - (q & 1), oy = c - (q >> 1 & 1), oz = e - (q >> 2);
                far += g * t[o + 3];
                bend += g * (ox * tx + oy * ty + oz * tz);
                offx += g * ox;
                offy += g * oy;
                offz += g * oz;
                all += g;
            }

            if (all < 1e-3) return n;
            // Between the nodes the distance must rise as the normal turns: read off a straight line it did not, and what goes round in a cell got work out of a wall that stands still.
            d = (far + 0.5 * f.Cell * (bend + (x * offx + y * offy + z * offz) / all)) / all;
            return new Vec3(x, y, z).Normalized();
        }
    }
}
