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

        /// <summary>[ince-cidar] And across one that leans or curves, where the cells climb with it in steps: pulled onto its faces, two to the wall left it a third thinner here and there.</summary>
        public const int CellsPerLeaningWall = 3;

        /// <summary>[ince-cidar] How far the kept cells may be from a wall's thickness (a share of it) before it counts as missed.</summary>
        public const double WallMissed = 1.0 / 3;

        /// <summary>[ince-cidar] How far a leaning wall's cells may climb from one to the next, as a share of its thickness: more, and they come to meet at their edges, or pull the wall thin where they are drawn onto it.</summary>
        private const double Climbs = 0.45;

        /// <summary>[ince-cidar] The most cells the thin walls' cuts may leave in the mesh; past it they are cut coarser.</summary>
        public const int MaxWallCells = 15000;

        /// <summary>[ince-cidar] The share of the part's volume the mesh's cells took up as they were chosen (1: all of it); what is left out is walls thinner than the grid could be cut to.</summary>
        public double Filled { get; private set; } = 1;

        /// <summary>
        /// The cells whose middle lies in the part, and those that keep them from hanging together by an edge alone. [ag-hiz] A row at a time: a
        /// middle as far from the surface as the next ones are from it answers for them.
        /// </summary>
        private static bool[] KeepInside(Solid solid, double[] xs, double[] ys, double[] zs)
        {
            int nx = xs.Length - 1, ny = ys.Length - 1, nz = zs.Length - 1;
            var keep = new bool[nx * ny * nz];
            double close = solid.SidesHold ? 1e-6 * (xs[nx] - xs[0]) : double.PositiveInfinity;   // (more than a cell's own bound)
            Each(ny * nz, row =>
            {
                int j = row % ny, k = row / ny;
                double until = double.NegativeInfinity;
                bool inside = false;
                for (int i = 0; i < nx; i++)
                {
                    double x = (xs[i] + xs[i + 1]) / 2;
                    if (!(x < until))
                    {
                        double d = solid.Distance(new Vec3(x, (ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2));
                        inside = d < -1e-7 * (xs[i + 1] - xs[i]);
                        until = x + Math.Abs(d) - close;
                    }

                    keep[row * nx + i] = inside;
                }
            });
            Unpinch(solid, keep, xs, ys, zs);
            return keep;
        }

        /// <summary>
        /// [ince-cidar] Two kept cells that meet at an edge only, the two beside it left out, are a hinge: a leaning wall a cell
        /// thick came out cut through there, though it stayed one piece by going round. Of the two beside it the one nearer to
        /// the part's inside is kept too.
        /// </summary>
        private static void Unpinch(Solid solid, bool[] keep, double[] xs, double[] ys, double[] zs)
        {
            int[] n = { xs.Length - 1, ys.Length - 1, zs.Length - 1 };
            int[] stride = { 1, n[0], n[0] * n[1] };
            double Off(int cell)
            {
                int i = cell % n[0], j = cell / n[0] % n[1], k = cell / (n[0] * n[1]);
                return solid.Distance(new Vec3((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2));
            }

            for (int pass = 0; pass < 4; pass++)
            {
                bool any = false;
                for (int along = 0; along < 3; along++)
                {
                    int u = (along + 1) % 3, v = (along + 2) % 3;
                    for (int a = 0; a < n[along]; a++)
                    for (int i = 0; i + 1 < n[u]; i++)
                    for (int j = 0; j + 1 < n[v]; j++)
                    {
                        int c = a * stride[along] + i * stride[u] + j * stride[v], right = c + stride[u], up = c + stride[v], across = right + stride[v];
                        if (keep[c] != keep[across] || keep[right] != keep[up] || keep[c] == keep[right]) continue;
                        int x = keep[c] ? right : c, y = keep[c] ? up : across;
                        keep[Off(x) <= Off(y) ? x : y] = true;
                        any = true;
                    }
                }

                if (!any) return;
            }
        }

        /// <summary>[ince-gorus] How finely a cell is looked through for walls, in shares of it: one four of them thick, or thinner, is taken for a sliver.</summary>
        private const double Sight = 30;

        /// <summary>[ince-gorus] The share of a part that walls too thin to be seen have to make up for the part to be one of thin walls.</summary>
        private const double MadeOfWalls = 0.05;

        /// <summary>[ince-gorus] The share of such walls that have to face the part's axes straight.</summary>
        private const double MostlyFlat = 0.9;

        /// <summary>[ince-gorus] How long a cell is along a thin wall, in its thickness, and the elements it may take.</summary>
        private const double CellAlong = 6, ThinElements = 15000;

        /// <summary>
        /// [ince-gorus] The walls of a part that cells of <paramref name="h"/> do not see: how thick they are, and how large together (one face, m²); null where
        /// they are no more than details of it. A printed box of 1 mm walls had none of them in its mesh on 8 mm cells, and so no mesh at all. Flat walls that
        /// face the part's own axes only: round ones the cells climb in steps, and a cup of 1 mm walls took eighty thousand of them, minutes and five gigabytes.
        /// </summary>
        private static (double Thick, double Area)? ThinWalls(Solid solid, double h)
        {
            var (thin, area, flat, all) = WallsOf(solid, h, 4, Sight);
            return thin > MadeOfWalls * all && flat > MostlyFlat * area ? (thin / area, area) : ((double, double)?)null;
        }

        /// <summary>[donel-ag] Walls thinner than this many cells that are round: the cells climb them in steps.</summary>
        private const double RoundWallCells = 1.5;

        /// <summary>
        /// [donel-ag] The same for round walls thinner than <see cref="RoundWallCells"/> cells, of a part turned about an axis (a cup's, a tube's
        /// brought in as triangles): such a part is turned on rings (TetMesh.Revolved.cs), [kabuk-boy] or meshed through its walls where it is
        /// one sheet made thick (a bowl, an open pipe: TetMesh.Sheet.cs). Null for any other.
        /// </summary>
        private static (double Thick, double Area)? RoundWalls(Solid solid, double h)
        {
            if (solid is TubeSolid || solid is BoxShellSolid || solid is CylinderSolid) return null;
            var (thin, area, flat, all) = WallsOf(solid, h, RoundWallCells, 1);
            return thin > MadeOfWalls * all && flat <= MostlyFlat * area && TurnedAbout(solid) != null ? (thin / area, area) : ((double, double)?)null;
        }

        /// <summary>
        /// [tabaka-ag] Walls thinner than <see cref="RoundWallCells"/> cells of a part brought in as triangles that is one sheet made thick, not
        /// turned about an axis and not of the thin flat walls the grid is cut to (a box with rounded edges, a cover): such a part is meshed through
        /// its walls (TetMesh.Sheet.cs). Null for any other.
        /// </summary>
        private static (double Thick, double Area)? SheetWalls(Solid solid, double h)
        {
            if (!(solid is MeshSolid mesh)) return null;
            // (flat or not: lines across a rounded edge meet it slanting and are not counted, so a box of rounded edges reads as all flat walls,
            // which the grid sees and climbs at its edges all the same)
            var (thin, area, _, all) = WallsOf(solid, h, RoundWallCells, 1);
            return thin > MadeOfWalls * all && ThinWalls(solid, h) == null && TurnedAbout(solid) == null && SidesOf(mesh) != null ? (thin / area, area) : ((double, double)?)null;
        }

        /// <summary>
        /// The walls of a part thinner than <paramref name="cells"/> / <paramref name="over"/> of its cells, crossed by lines through their middles: their
        /// material and their area (both by the squares of how straight the lines cross them), the area that faces an axis straight, and all its material.
        /// </summary>
        private static (double Thin, double Area, double Flat, double All) WallsOf(Solid solid, double h, double cells, double over)
        {
            if (solid.Aligned() is { } own) solid = own.Solid;   // [ag-cerceve] as it is meshed
            Vec3 lo = solid.Bounds.Min, size = solid.Bounds.Size;
            double[] low = { lo.X, lo.Y, lo.Z }, long_ = { size.X, size.Y, size.Z };
            double all = 0, thin = 0, area = 0, flat = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3, nu = Lines(long_[u], h), nv = Lines(long_[v], h);
                double tiny = h / 400, unseen = cells * long_[axis] / Lines(long_[axis], h) / over, per = long_[u] / nu * (long_[v] / nv), from = low[axis], to = from + long_[axis];
                var met = new List<(double Thick, double Across)>[nu];   // what each row of lines goes through (across 0: no thin wall)
                Each(nu, a =>
                {
                    var its = met[a] = new List<(double, double)>();
                    for (int b = 0; b < nv; b++)
                    {
                        double cu = low[u] + (a + 0.5) * long_[u] / nu, cv = low[v] + (b + 0.5) * long_[v] / nv;
                        Vec3 At(double t) => axis == 0 ? new Vec3(t, cu, cv) : axis == 1 ? new Vec3(cv, t, cu) : new Vec3(cu, cv, t);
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
                                    double thick = at - enter, step = 0.05 * thick;
                                    double wall = 0;
                                    if (thick <= unseen && thick > 4 * tiny)
                                    {
                                        var n = solid.Gradient(At(enter + step), step / 2);
                                        double across = Math.Abs(axis == 0 ? n.X : axis == 1 ? n.Y : n.Z);
                                        if (across >= 0.6 && n.Dot(solid.Gradient(At(at - step), step / 2)) < -0.94) wall = across;
                                    }

                                    its.Add((thick, wall));
                                    enter = double.NaN;
                                }
                            }

                            (t0, d0) = (t1, d1);
                        }
                    }
                });

                foreach (var row in met)
                foreach (var (thick, across) in row)
                {
                    if (axis == 2) all += per * thick;
                    if (across == 0) continue;
                    // (a leaning wall is met along each axis it leans to: by the squares, which come to one, it counts once)
                    thin += per * thick * across * across;
                    area += per * across;
                    if (across > 0.9999) flat += per;
                }
            }

            return (thin, area, flat, all);
        }

        private static int Lines(double length, double h) => Math.Max(1, (int)Math.Round(length / h));

        /// <summary>
        /// [ince-gorus] The cells a part is given where it is left to the program: <paramref name="h"/>, or, where its walls are thin beside that, six of their
        /// thicknesses, longer again where that came to more than some fifteen thousand elements. [donel-ag] Round ones too, of a part turned on rings.
        /// </summary>
        public static double CellFor(Solid solid, double h)
        {
            (double Thick, double Area)? thin = solid is BoxShellSolid shell ? (shell.Wall, shell.Faces()) : solid is TubeSolid ? null : ThinWalls(solid, h) ?? RoundWalls(solid, h) ?? SheetWalls(solid, h);
            return thin is { } w ? Math.Min(h, Math.Max(CellAlong * w.Thick, Math.Sqrt(6 * CellsPerWall * w.Area / ThinElements))) : h;
        }

        /// <summary>A part of an axis to be cut to cells no longer than <see cref="Size"/>.</summary>
        private readonly struct Wall
        {
            public Wall(int axis, double from, double to, double size, bool flat, bool leans)
            {
                Leans = leans;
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

            /// <summary>It faces none of the axes straight.</summary>
            public bool Leans { get; }

            /// <summary>It faces straight along the axis: the grid's lines go onto its two faces.</summary>
            public bool Flat { get; }
        }

        /// <summary>Cuts the grid across the walls it misses; the cells kept on the cut grid (null: nothing was missed).</summary>
        private static bool[]? CutThinWalls(Solid solid, bool[] keep, ref double[] xs, ref double[] ys, ref double[] zs, int maxCells, double sight, out double filled)
        {
            bool[]? result = null;
            filled = 1;
            int budget = Math.Max(MaxWallCells, 3 * Count(keep));
            double climbs = Climbs;
            for (int pass = 0; pass < 6; pass++)
            {
                var walls = MissedWalls(solid, keep, xs, ys, zs, climbs, sight, out filled);
                if (walls.Count == 0)
                {
                    // every wall held, yet the cells in pieces: a leaning wall's that touch at their edges alone
                    if (climbs < 0.2 || Joined(keep, xs, ys, zs) > 0.98) return result;
                    climbs /= 2;
                    continue;
                }

                (double[] X, double[] Y, double[] Z, bool[] Keep)? best = null;
                double joined = 0;
                // the walls' cells, the leaning ones' and then all of them coarser until the grid and what it keeps are within
                // bounds, its cells in one piece (a leaning wall's, cut too coarse, meet at their edges only)
                for (int step = 0; step < 7 && joined < 0.98; step++)
                {
                    double scale = step < 2 ? 1 : Math.Pow(1.3, step - 1), leaning = step == 0 ? 1 : scale * CellsPerLeaningWall / CellsPerWall;
                    double[] x = Across(xs, walls, 0, scale, leaning, maxCells), y = Across(ys, walls, 1, scale, leaning, maxCells), z = Across(zs, walls, 2, scale, leaning, maxCells);
                    if (Same(x, xs) && Same(y, ys) && Same(z, zs)) break;
                    if ((long)(x.Length - 1) * (y.Length - 1) * (z.Length - 1) > maxCells) continue;
                    var now = KeepInside(solid, x, y, z);
                    int all = Count(now);
                    if (all == 0 || all > budget) continue;
                    double share = Joined(now, x, y, z);
                    if (best != null && share <= joined) continue;
                    joined = share;
                    best = (x, y, z, now);
                }

                if (!(best is { } found)) return result;
                (xs, ys, zs, keep, result) = (found.X, found.Y, found.Z, found.Keep, found.Keep);
            }

            MissedWalls(solid, keep, xs, ys, zs, climbs, sight, out filled);
            return result;
        }

        /// <summary>The share of the kept cells in their largest piece.</summary>
        private static double Joined(bool[] keep, double[] xs, double[] ys, double[] zs)
        {
            int all = Count(keep);
            return all == 0 ? 1 : 1 - KeepLargestPiece((bool[])keep.Clone(), xs.Length - 1, ys.Length - 1, zs.Length - 1) / (double)all;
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

        /// <summary>
        /// The grid's lines along an axis with the walls on it cut. [koni-ag] Past <paramref name="most"/> cells it stops, as no grid that
        /// fine is taken: round the rim of a hollow cone each pass found thinner slivers to cut, and the lines ran to the end of
        /// the memory.
        /// </summary>
        private static double[] Across(double[] lines, List<Wall> walls, int axis, double scale, double leaning, int most)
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
                    if (w.Axis == axis && a < w.To - close && b > w.From + close) s = Math.Min(s, w.Size * (w.Leans ? leaning : scale));
                int n = double.IsInfinity(s) ? 1 : (int)Math.Max(1, Math.Min(most + 1.0, Math.Ceiling((b - a) / s - 1e-6)));
                for (int p = 1; p < n; p++) l.Add(a + (b - a) * p / n);
                l.Add(b);
                if (l.Count > most + 1) break;
            }

            return l.ToArray();
        }

        /// <summary>
        /// The walls the kept cells miss: along every line of cell middles, each stretch inside the part between two faces that
        /// look away from each other (a wall, not the edge of a cylinder or a wedge's tip), crossed within 45° of straight, whose
        /// thickness the kept cells along it are short or over by more than <see cref="WallMissed"/>.
        /// </summary>
        private static List<Wall> MissedWalls(Solid solid, bool[] keep, double[] xs, double[] ys, double[] zs, double climbs, double sight, out double filled)
        {
            var found = new List<Wall>();
            var axes = new[] { xs, ys, zs };
            int nx = xs.Length - 1, ny = ys.Length - 1;
            double material = 0, held = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                double[] along = axes[axis], us = axes[u], vs = axes[v];
                double least = double.MaxValue;
                for (int i = 1; i < along.Length; i++) least = Math.Min(least, along[i] - along[i - 1]);
                double from = along[0], to = along[along.Length - 1], tiny = (to - from) / (along.Length - 1) / sight;
                var rows = new (List<Wall> Walls, double Inside, double Kept)[us.Length - 1];
                Each(rows.Length, a =>
                {
                    var walls = new List<Wall>();
                    double inside = 0, kept = 0;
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
                        // along the line by the distance to the surface, never less than a thirtieth of a cell (or what <see cref="ThinWalls"/> asks)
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
                            if (!missed && Math.Max(du, dv) <= climbs * thick) return;
                            // a wall crossed within 45° of straight: as deep at its middle as half of it, its two faces away from each other
                            if (-solid.Distance(At((near + far) / 2)) < 0.35 * thick) return;
                            double step = 0.05 * thick;
                            var n = solid.Gradient(At(near + step), step / 2);
                            var m = solid.Gradient(At(far - step), step / 2);
                            if (n.Dot(m) > -0.94) return;
                            // [kama-ucu] faces that close on each other meet thick / |n + m| further on, the way n + m points: where that is nearer
                            // than a cell, this is the last of a wedge, thinner the nearer its edge one looks, and the wall before it has the cells
                            // it needs. Cut for its own sake, every pass found a thinner one: a tail's trailing edge came to 0.03 mm cells, and the
                            // tail to 70 000 elements for 23 000
                            var close = n + m;
                            if (close.Length > 1e-3)
                            {
                                double Along(int i) => Math.Abs(i == 0 ? close.X : i == 1 ? close.Y : close.Z) / close.Length;
                                if (thick / close.Length < Along(u) * du + Along(v) * dv + Along(axis) * widest) return;
                            }

                            double Part(int i) => Math.Abs(i == 0 ? n.X : i == 1 ? n.Y : n.Z);
                            if (Part(axis) < 0.6) return;   // [koni-ag] the faces nearest its two ends are not the ones it goes through (a corner's): no wall, and none to cut to nothing
                            // along the wall its cells climb with it: one that climbs more than the wall is thick meets the next only
                            // at an edge, so a leaning wall is cut along every axis it leans to, t/|n| of its thickness each
                            double wall = thick * Part(axis);
                            if (!missed && du * Part(u) <= climbs * wall && dv * Part(v) <= climbs * wall) return;
                            bool leans = Math.Max(Part(0), Math.Max(Part(1), Part(2))) < 0.95;
                            void Cut(int i, double lo, double hi)
                            {
                                if (Part(i) > 0.05) walls.Add(new Wall(i, lo, hi, wall / (leans ? CellsPerLeaningWall : CellsPerWall) / Part(i), i == axis && Part(i) > 0.9999, leans));
                            }

                            Cut(axis, near, far);
                            Cut(u, us[a], us[a + 1]);
                            Cut(v, vs[b], vs[b + 1]);
                        }
                    }

                    rows[a] = (walls, inside, kept);
                });

                foreach (var row in rows)
                {
                    found.AddRange(row.Walls);
                    material += row.Inside;
                    held += row.Kept;
                }
            }

            filled = material > 0 ? held / material : 1;
            return found;
        }
    }
}
