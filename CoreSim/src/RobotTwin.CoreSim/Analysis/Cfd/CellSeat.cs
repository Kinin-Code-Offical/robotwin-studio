using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [goz-oturma] How a box of air's cells lie over the parts in it. The air at a real Reynolds number takes a part to be as large as the cells
    /// that hold its middle, wherever in the cell beyond its face stands: a box square to the cells, 12.9 of them wide, was 12 wide to a wind
    /// across its corner and pushed with 0.81 of its drag, at 13.05 it was 14 wide and took 1.17 times it, and one 13 wide lay half a cell to
    /// one side and was pushed aside with a tenth to a fifth of its drag. (Turned ones are right on the mean of their steps.) So the flat
    /// faces that lie square to the cells are put where cells meet, as many of them as a shift of the box and a cell some hundredths larger or
    /// smaller allow: the faces' places taken as phases of the cell, weighted with their areas, add up the longer the better they fit.
    /// Where boxes lie in one another, each one's cells twice as wide as the next one's, the larger cells are fitted with them, at half the weight.
    /// </summary>
    public sealed class CellSeat
    {
        /// <summary>How much larger or smaller the cells may be made (share).</summary>
        public const double Slack = 0.05;

        private const double Square = 0.99996;   // cos 0.5°: a face turned further crosses the cells in steps

        private readonly Vec3[] _axes;
        private readonly bool _sheets;
        private readonly double _asked;

        // the finest cells' faces, then the larger ones', per axis
        private readonly List<(double At, double Weight)>[][] _faces;

        /// <param name="cell">The (finest) cells' size, about.</param>
        /// <param name="boxes">How many boxes lie in one another, each with cells twice as large as the one in it and a corner of its cells at that one's.</param>
        /// <param name="sheets">Whether a part thinner than two cells is laid out half a cell thicker each way.</param>
        /// <param name="axes">The cells' axes in the world, x, y, z where not given.</param>
        public CellSeat(double cell, int boxes = 1, bool sheets = false, (Vec3 X, Vec3 Y, Vec3 Z)? axes = null)
        {
            _axes = axes is { } a ? new[] { a.X, a.Y, a.Z } : new[] { new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1) };
            (Cell, _asked, _sheets) = (cell, cell, sheets);
            _faces = Enumerable.Range(0, boxes).Select(_ => Enumerable.Range(0, 3).Select(_ => new List<(double, double)>()).ToArray()).ToArray();
        }

        /// <summary>The (finest) cells' size, fitted by <see cref="Fit"/>.</summary>
        public double Cell { get; private set; }

        /// <summary>A part's flat faces; <paramref name="thinnest"/>: its least thickness.</summary>
        public void Add(Solid solid, double thinnest = double.PositiveInfinity)
        {
            var found = new List<(int Axis, double At, double Area)>();
            Gather(solid, Vec3.Zero, Quat.Identity, found);
            Take(found, thinnest);
        }

        /// <summary>A body's flat faces, where it stands.</summary>
        public void Add(CollisionShape shape, Vec3 at, Quat turn)
        {
            var found = new List<(int Axis, double At, double Area)>();
            if (shape.Kind == ShapeKind.ConvexHull)
                foreach (var p in shape.Planes) Place(p.Normal, p.Offset, Face(shape, p), at, turn, found);
            else if (Solid.FromShape(shape) is { } solid) Gather(solid, at, turn, found);
            Take(found, double.PositiveInfinity);
        }

        /// <summary>Makes the cells the size near the asked one that the faces fit best; <paramref name="held"/>: the axes whose box may not shift, with a place where its (largest) cells meet.</summary>
        public double Fit(params (int Axis, double At)[] held)
        {
            double all = _faces.Select((f, k) => Weight(k) * f.Sum(a => a.Sum(x => Math.Abs(x.Weight)))).Sum(), best = double.NegativeInfinity;
            if (all <= 0) return Cell;
            double fit = _asked;
            for (int k = -100; k <= 100; k++)
            {
                Cell = _asked * (1 + Slack * k / 100);
                double good = 0;
                for (int a = 0; a < 3; a++)
                {
                    double at = held.Any(h => h.Axis == a) ? held.First(h => h.Axis == a).At : Corner(a, 0);
                    for (int g = 0; g < _faces.Length; g++) good += Weight(g) * Sum(g, a, at).Re;
                }

                good = good / all - 0.2 * Math.Abs(k) / 100 * Slack;   // of two as good, the nearer
                if (good <= best + 1e-9) continue;
                (best, fit) = (good, Cell);
            }

            return Cell = fit;
        }

        /// <summary>The (outermost) box's corner along an axis: <paramref name="near"/>, or up to half a cell of it away.</summary>
        public double Corner(int axis, double near)
        {
            var (re, im) = Sum(0, axis, near);
            double by = Math.Sqrt(re * re + im * im) < 1e-12 ? 0 : Math.Atan2(im, re) / (2 * Math.PI) * Cell;
            for (int g = 1; g < _faces.Length; g++)
            {
                // a cell of the finer box on, its cells fit as well and the larger ones not
                double on = Cell * (1 << (g - 1)), other = by > 0 ? by - on : by + on;
                if (Sum(g, axis, near + other).Re > Sum(g, axis, near + by).Re + 1e-12) by = other;
            }

            return near + by;
        }

        private static double Weight(int grid) => 1.0 / (1 << grid);

        /// <summary>The faces' places as phases of a box's cells (0: the finest), counted from a place.</summary>
        private (double Re, double Im) Sum(int grid, int axis, double from)
        {
            double re = 0, im = 0, cell = Cell * (1 << grid);
            foreach (var (at, weight) in _faces[grid][axis])
            {
                double turn = 2 * Math.PI * (at - from) / cell;
                re += weight * Math.Cos(turn);
                im += weight * Math.Sin(turn);
            }

            return (re, im);
        }

        private void Take(List<(int Axis, double At, double Area)> found, double thinnest)
        {
            for (int a = 0; a < 3; a++)
            {
                var here = found.Where(f => f.Axis == a).OrderBy(f => f.At).ToList();
                if (here.Count == 0) continue;
                double thick = here[here.Count - 1].At - here[0].At, middle = 0.5 * (here[0].At + here[here.Count - 1].At), area = here.Sum(f => f.Area);
                for (int g = 0; g < _faces.Length; g++)
                {
                    double cell = _asked * (1 << g);
                    bool sheet = _sheets && thinnest < 2 * cell;
                    // a sheet's middle goes in the middle of a cell, or where two meet
                    if (here.Count == 2 && thick < (sheet ? 2 : 0.5) * cell) _faces[g][a].Add((middle, thick < cell ? -area : area));
                    else
                        foreach (var f in here) _faces[g][a].Add((f.At, sheet ? -f.Area : f.Area));   // (a sheet's edge is half a cell out)
                }
            }
        }

        private void Gather(Solid solid, Vec3 at, Quat turn, List<(int Axis, double At, double Area)> into)
        {
            if (solid is TransformedSolid t)
            {
                Gather(t.Inner, at + turn.Rotate(t.At), (turn * t.Turn).Normalized(), into);
                return;
            }

            foreach (var (axis, where, area) in solid.Flats) Place(new Vec3(axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0), where, area, at, turn, into);
        }

        /// <summary>The plane normal · p = offset of a body at a place, if it lies square to one of the cells' axes.</summary>
        private void Place(Vec3 normal, double offset, double area, Vec3 at, Quat turn, List<(int Axis, double At, double Area)> into)
        {
            var n = turn.Rotate(normal);
            for (int a = 0; a < 3; a++)
            {
                double along = n.Dot(_axes[a]);
                if (Math.Abs(along) < Square) continue;
                into.Add((a, (offset + n.Dot(at)) / along, area));
                return;
            }
        }

        /// <summary>The area of a convex body's face: its corners on the plane, in order round it.</summary>
        private static double Face(CollisionShape shape, HullPlane plane)
        {
            var on = shape.Vertices.Where(v => Math.Abs(plane.Normal.Dot(v) - plane.Offset) < 1e-6 + 1e-4 * v.Length).ToList();
            if (on.Count < 3) return 0;
            var middle = on.Aggregate(Vec3.Zero, (s, v) => s + v) / on.Count;
            var x = (on[0] - middle).Normalized();
            var y = plane.Normal.Cross(x);
            var round = on.OrderBy(v => Math.Atan2((v - middle).Dot(y), (v - middle).Dot(x))).ToList();
            double area = 0;
            for (int i = 0; i < round.Count; i++) area += 0.5 * (round[i] - middle).Cross(round[(i + 1) % round.Count] - middle).Dot(plane.Normal);
            return Math.Abs(area);
        }
    }
}
