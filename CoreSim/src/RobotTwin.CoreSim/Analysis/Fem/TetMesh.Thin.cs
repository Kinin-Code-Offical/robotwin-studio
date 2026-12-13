using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [ince-cidar] Walls thinner than the grid's cells. A cell is kept when its middle lies in the part, so a wall about as
    /// thick as a cell, or thinner, fell between the middles: a ring with a 2 mm wall on 2 mm cells kept a tenth of itself.
    /// Lines through the cells' middles along each axis are followed through the part; where one crosses a wall the kept cells
    /// do not make up (<see cref="WallMissed"/> of its thickness), the grid is cut across that wall to <see cref="CellsPerWall"/>
    /// cells. Only where a wall lies, and along the axes it faces, so a thin box pays a few lines a side and a part whose walls
    /// the grid holds keeps the mesh it had.
    /// </summary>
    public sealed partial class TetMesh
    {
        /// <summary>[ince-cidar] Cells across a wall the grid would have missed.</summary>
        public const int CellsPerWall = 2;

        /// <summary>[ince-cidar] How far the kept cells may be from a wall's thickness (a share of it) before it counts as missed.</summary>
        public const double WallMissed = 1.0 / 3;

        /// <summary>[ince-cidar] The most cells the thin walls' cuts may leave in the mesh; past it they are cut coarser.</summary>
        public const int MaxWallCells = 15000;

        /// <summary>[ince-cidar] The share of the part's volume the mesh's cells took up as they were chosen (1: all of it); what is left out is walls thinner than the grid could be cut to.</summary>
        public double Filled { get; private set; } = 1;

        private static bool[] KeepInside(Solid solid, double[] xs, double[] ys, double[] zs)
        {
            int nx = xs.Length - 1, ny = ys.Length - 1, nz = zs.Length - 1;
            var keep = new bool[nx * ny * nz];
            for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
                keep[(k * ny + j) * nx + i] = solid.Distance(new Vec3((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2)) < 0;
            return keep;
        }

        /// <summary>A part of an axis to be cut to cells no longer than <see cref="Size"/>.</summary>
        private readonly struct Wall
        {
            public Wall(int axis, double from, double to, double size, bool flat = false)
            {
                Flat = flat;
                Axis = axis;
                From = from;
                To = to;
                Size = size;
            }

            public int Axis { get; }
            public double From { get; }
            public double To { get; }
            public double Size { get; }

            /// <summary>It faces straight along the axis: the grid's lines go onto its two faces.</summary>
            public bool Flat { get; }
        }

        /// <summary>Cuts the grid across the walls it misses; the cells kept on the cut grid (null: nothing was missed).</summary>
        private static bool[]? CutThinWalls(Solid solid, bool[] keep, ref double[] xs, ref double[] ys, ref double[] zs, int maxCells, out double filled)
        {
            bool[]? result = null;
            filled = 1;
            int budget = Math.Max(MaxWallCells, 3 * Count(keep));
            for (int pass = 0; pass < 3; pass++)
            {
                var walls = MissedWalls(solid, keep, xs, ys, zs, out filled);
                if (walls.Count == 0) return result;
                bool cut = false;
                // the walls' cells, coarser until the grid and what it keeps are within bounds
                for (double scale = 1; scale < 4 && !cut; scale *= 1.3)
                {
                    double[] x = Across(xs, walls, 0, scale), y = Across(ys, walls, 1, scale), z = Across(zs, walls, 2, scale);
                    if (Same(x, xs) && Same(y, ys) && Same(z, zs)) break;
                    if ((long)(x.Length - 1) * (y.Length - 1) * (z.Length - 1) > maxCells) continue;
                    var now = KeepInside(solid, x, y, z);
                    if (Count(now) > budget) continue;
                    (xs, ys, zs, keep, result, cut) = (x, y, z, now, now, true);
                }

                if (!cut) return result;
            }

            MissedWalls(solid, keep, xs, ys, zs, out filled);
            return result;
        }

        private static bool Same(double[] a, double[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static int Count(bool[] keep)
        {
            int n = 0;
            foreach (bool k in keep)
                if (k) n++;
            return n;
        }

        private static double[] Across(double[] lines, List<Wall> walls, int axis, double scale)
        {
            double close = 1e-4 * (lines[lines.Length - 1] - lines[0]) / (lines.Length - 1);
            var faces = new List<double>();
            foreach (var w in walls)
            {
                if (w.Axis != axis || !w.Flat) continue;
                if (!faces.Exists(x => Math.Abs(x - w.From) < close)) faces.Add(w.From);
                if (!faces.Exists(x => Math.Abs(x - w.To) < close)) faces.Add(w.To);
            }

            faces.RemoveAll(x => x - lines[0] < close || lines[lines.Length - 1] - x < close);
            if (faces.Count <= 64) lines = Through((double[])lines.Clone(), faces);
            var l = new List<double> { lines[0] };
            for (int i = 0; i + 1 < lines.Length; i++)
            {
                double a = lines[i], b = lines[i + 1], s = double.PositiveInfinity;
                foreach (var w in walls)
                    if (w.Axis == axis && a < w.To - close && b > w.From + close) s = Math.Min(s, w.Size * scale);
                int n = double.IsInfinity(s) ? 1 : Math.Max(1, (int)Math.Ceiling((b - a) / s - 1e-6));
                for (int p = 1; p < n; p++) l.Add(a + (b - a) * p / n);
                l.Add(b);
            }

            return l.ToArray();
        }

        /// <summary>
        /// The walls the kept cells miss: along every line of cell middles, each stretch inside the part between two faces that
        /// look away from each other (a wall, not the edge of a cylinder or a wedge's tip), crossed within 45° of straight, whose
        /// thickness the kept cells along it are short or over by more than <see cref="WallMissed"/>.
        /// </summary>
        private static List<Wall> MissedWalls(Solid solid, bool[] keep, double[] xs, double[] ys, double[] zs, out double filled)
        {
            var walls = new List<Wall>();
            var axes = new[] { xs, ys, zs };
            int nx = xs.Length - 1, ny = ys.Length - 1;
            double inside = 0, kept = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                double[] along = axes[axis], us = axes[u], vs = axes[v];
                double least = double.MaxValue;
                for (int i = 1; i < along.Length; i++) least = Math.Min(least, along[i] - along[i - 1]);
                double from = along[0], to = along[along.Length - 1], tiny = (to - from) / (along.Length - 1) / 30;
                for (int a = 0; a + 1 < us.Length; a++)
                for (int b = 0; b + 1 < vs.Length; b++)
                {
                    double cu = (us[a] + us[a + 1]) / 2, cv = (vs[b] + vs[b + 1]) / 2, area = (us[a + 1] - us[a]) * (vs[b + 1] - vs[b]);
                    Vec3 At(double t) => axis == 0 ? new Vec3(t, cu, cv) : axis == 1 ? new Vec3(cv, t, cu) : new Vec3(cu, cv, t);
                    bool Kept(int i)
                    {
                        int x = axis == 0 ? i : axis == 1 ? b : a, y = axis == 0 ? a : axis == 1 ? i : b, z = axis == 0 ? b : axis == 1 ? a : i;
                        return keep[(z * ny + y) * nx + x];
                    }

                    if (axis == 2)
                        for (int i = 0; i + 1 < along.Length; i++)
                            if (Kept(i)) kept += area * (along[i + 1] - along[i]);
                    // along the line by the distance to the surface, never less than a thirtieth of a cell
                    double t0 = from - tiny, d0 = solid.Distance(At(t0)), enter = double.NaN;
                    while (t0 < to + tiny)
                    {
                        double t1 = Math.Min(to + 2 * tiny, t0 + Math.Max(tiny, Math.Abs(d0))), d1 = solid.Distance(At(t1));
                        if (d0 < 0 != d1 < 0)
                        {
                            double at = t0 + (t1 - t0) * d0 / (d0 - d1);
                            if (d1 < 0) enter = at;
                            else if (!double.IsNaN(enter))
                            {
                                double thick = at - enter;
                                if (axis == 2) inside += area * thick;
                                if (thick > 4 * tiny) Stretch(enter, at, thick);
                                enter = double.NaN;
                            }
                        }

                        (t0, d0) = (t1, d1);
                    }

                    void Stretch(double near, double far, double thick)
                    {
                        // what the kept cells make of it: those whose middles lie on this stretch
                        double got = 0, widest = 0;
                        for (int i = 0; i + 1 < along.Length; i++)
                        {
                            double mid = (along[i] + along[i + 1]) / 2, w = along[i + 1] - along[i];
                            if (along[i + 1] > near && along[i] < far) widest = Math.Max(widest, w);
                            if (mid > near && mid < far && Kept(i)) got += w;
                        }

                        double du = us[a + 1] - us[a], dv = vs[b + 1] - vs[b];
                        if (thick > 3 * Math.Max(widest, Math.Max(du, dv))) return;
                        bool missed = Math.Abs(got - thick) > WallMissed * thick;
                        if (!missed && Math.Max(du, dv) <= 0.7 * thick) return;
                        // a wall crossed within 45° of straight: as deep at its middle as half of it, its two faces away from each other
                        if (-solid.Distance(At((near + far) / 2)) < 0.35 * thick) return;
                        double step = 0.05 * thick;
                        var n = solid.Gradient(At(near + step), step / 2);
                        if (n.Dot(solid.Gradient(At(far - step), step / 2)) > -0.94) return;
                        double Part(int i) => Math.Abs(i == 0 ? n.X : i == 1 ? n.Y : n.Z);
                        // along the wall its cells climb with it: one that climbs more than the wall is thick meets the next only
                        // at an edge, so a leaning wall is cut along every axis it leans to, t/|n| of its thickness each
                        double wall = thick * Part(axis);
                        if (!missed && du * Part(u) <= 0.7 * wall && dv * Part(v) <= 0.7 * wall) return;
                        void Cut(int i, double lo, double hi)
                        {
                            if (Part(i) > 0.05) walls.Add(new Wall(i, lo, hi, wall / CellsPerWall / Part(i), i == axis && Part(i) > 0.9999));
                        }

                        Cut(axis, near, far);
                        Cut(u, us[a], us[a + 1]);
                        Cut(v, vs[b], vs[b + 1]);
                    }
                }
            }

            filled = inside > 0 ? kept / inside : 1;
            return walls;
        }
    }
}
