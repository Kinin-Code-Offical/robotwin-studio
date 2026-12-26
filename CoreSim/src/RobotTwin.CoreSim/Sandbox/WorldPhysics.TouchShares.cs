using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [temas-hucre] Which cells of two parts a face between them lies over, and how much of it over each. The face's outline is cut
    /// along the cells' own sides, so each has the share that is over it. It was told from eight by eight points spread along the world's
    /// axes: a hot block on a table gave the table's cells other shares than the same two standing turned by 37° did, and the
    /// table's hottest place was a sixth cooler for it.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>A strip of a cell narrower than this share of it is its neighbour's: a face that ends at a cell's side does not lie on the next.</summary>
        private const double CellSliver = 1e-3;

        /// <summary>[dokunma-cop] The outlines, their pieces and the shares of the touch at hand, in lists kept from one touch to the next: nothing in them outlives it.</summary>
        internal sealed class TouchCuts
        {
            public readonly Dictionary<(int A, int B), double> Shares = new Dictionary<(int, int), double>();
            public readonly List<(int Cell, List<(double X, double Y)> Piece)> OverA = new List<(int, List<(double, double)>)>(), OverB = new List<(int, List<(double, double)>)>();
            public readonly List<Vec3> Places = new List<Vec3>();
            public readonly List<(double X, double Y)> Points = new List<(double, double)>();
            public List<List<(double X, double Y)>> Pieces = new List<List<(double, double)>>(), Cut = new List<List<(double, double)>>();
            private readonly List<List<(double X, double Y)>> _outlines = new List<List<(double, double)>>();
            private int _used;

            public void Begin()
            {
                _used = 0;
                Shares.Clear();
            }

            public List<(double X, double Y)> Outline()
            {
                if (_used == _outlines.Count) _outlines.Add(new List<(double, double)>(8));
                var one = _outlines[_used++];
                one.Clear();
                return one;
            }
        }

        private readonly TouchCuts _cuts = new TouchCuts();

        /// <summary>
        /// The direction across the normal in which the contacts reach farthest, and how far: the same whichever way the parts stand in the
        /// room. (Along the room's axes an edge lying askew was as short as 0.7 of itself.)
        /// </summary>
        private static Vec3 LongestAcross(List<ContactSample> contacts, Vec3 normal, out double longest)
        {
            var way = Vec3.Zero;
            for (int i = 0; i < contacts.Count; i++)
                for (int j = i + 1; j < contacts.Count; j++)
                {
                    var d = contacts[j].Point - contacts[i].Point;
                    d -= normal * d.Dot(normal);
                    if (d.LengthSquared > way.LengthSquared * (1 + 1e-9)) way = d;
                }

            longest = way.Length;
            return longest > 1e-9 ? way / longest : normal.AnyPerpendicular();
        }

        /// <summary>
        /// What touches where, as (the first part's cell, the second's) and its share of the whole; −1 for a part of one temperature
        /// and for none. A spot is over one cell of each; a face as <see cref="_touchHull"/> outlines it.
        /// </summary>
        private Dictionary<(int A, int B), double> SharesOf(ThermalNode a, ThermalNode? b, bool face, Vec3 at, Vec3 u, Vec3 v)
        {
            _cuts.Begin();
            var shares = _cuts.Shares;
            int Cell(ThermalNode? n, Vec3 p) => n?.Field == null ? -1 : CellOf(n, n.Item.Body, p);
            if (!face || a.Field == null && b?.Field == null)
            {
                shares[(Cell(a, at), Cell(b, at))] = 1;
                return shares;
            }

            void Add((int, int) key, double share) => shares[key] = (shares.TryGetValue(key, out double was) ? was : 0) + share;
            if (a.Item.Flex != null || b?.Item.Flex != null)
            {
                // a flexible part's pieces are no grid: each point its nearest one's
                var places = Lattice(at, u, v);
                foreach (var p in places) Add((Cell(a, p), Cell(b, p)), 1.0 / places.Count);
                return shares;
            }

            double whole = Area(_touchHull);
            foreach (var (cellA, over) in OverCells(_cuts.OverA, a, _touchHull, at, u, v))
                foreach (var (cellB, both) in OverCells(_cuts.OverB, b, over, at, u, v))
                    Add((cellA, cellB), Area(both) / whole);
            return shares;
        }

        /// <summary>An outline in the plane through <paramref name="at"/> cut along the sides of a part's cells: each piece and the cell it is over.</summary>
        private List<(int Cell, List<(double X, double Y)> Piece)> OverCells(List<(int Cell, List<(double X, double Y)> Piece)> list, ThermalNode? n, List<(double X, double Y)> outline, Vec3 at, Vec3 u, Vec3 v)
        {
            list.Clear();
            if (n?.Field == null)
            {
                list.Add((-1, outline));
                return list;
            }

            var grid = n.Field.Grid;
            var q = n.Item.Body.Orientation;
            Vec3 o = q.InverseRotate(at - n.Item.Body.Position), du = q.InverseRotate(u), dv = q.InverseRotate(v), size = grid.CellSize;
            _cuts.Pieces.Clear();
            _cuts.Pieces.Add(outline);
            CutAlong(o.X - grid.Min.X, du.X, dv.X, size.X, grid.Nx);
            CutAlong(o.Y - grid.Min.Y, du.Y, dv.Y, size.Y, grid.Ny);
            CutAlong(o.Z - grid.Min.Z, du.Z, dv.Z, size.Z, grid.Nz);
            foreach (var p in _cuts.Pieces)
            {
                double x = 0, y = 0;
                foreach (var c in p) (x, y) = (x + c.X, y + c.Y);
                list.Add((grid.CellAt(o + du * (x / p.Count) + dv * (y / p.Count)), p));   // (its corners' middle is inside it: it is convex)
            }

            return list;
        }

        /// <summary>The pieces cut where the coordinate from + x·gx + y·gy crosses a side between two of the <paramref name="count"/> cells of this size.</summary>
        private void CutAlong(double from, double gx, double gy, double size, int count)
        {
            if (count < 2) return;
            var done = _cuts.Cut;
            done.Clear();
            foreach (var piece in _cuts.Pieces)
            {
                var rest = piece;
                double least = double.PositiveInfinity, most = double.NegativeInfinity;
                foreach (var (x, y) in piece)
                {
                    double c = from + x * gx + y * gy;
                    least = Math.Min(least, c);
                    most = Math.Max(most, c);
                }

                for (int side = Math.Max(1, (int)Math.Floor(least / size)); side < count; side++)
                {
                    double at = side * size;
                    if (at <= least + CellSliver * size) continue;
                    if (at >= most - CellSliver * size) break;
                    var below = Half(rest, from - at, gx, gy, -1);
                    if (below.Count >= 3) done.Add(below);
                    rest = Half(rest, from - at, gx, gy, 1);
                }

                if (rest.Count >= 3) done.Add(rest);
            }

            (_cuts.Pieces, _cuts.Cut) = (done, _cuts.Pieces);
        }

        /// <summary>The part of a convex outline where <paramref name="sign"/>·(c + x·gx + y·gy) ≥ 0.</summary>
        private List<(double X, double Y)> Half(List<(double X, double Y)> outline, double c, double gx, double gy, int sign)
        {
            var kept = _cuts.Outline();
            for (int i = 0; i < outline.Count; i++)
            {
                var p = outline[i];
                var q = outline[(i + 1) % outline.Count];
                double a = sign * (c + p.X * gx + p.Y * gy), b = sign * (c + q.X * gx + q.Y * gy);
                if (a >= 0) kept.Add(p);
                if (a > 0 != b > 0 && a != b && a != 0 && b != 0) kept.Add((p.X + a / (a - b) * (q.X - p.X), p.Y + a / (a - b) * (q.Y - p.Y)));
            }

            return kept;
        }
    }
}
