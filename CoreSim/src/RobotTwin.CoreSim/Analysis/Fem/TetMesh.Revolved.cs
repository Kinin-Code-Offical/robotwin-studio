using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [donel-ag] A part turned about an axis, meshed as it is made: its cross-section cut to cells as any part is (with the walls the
    /// cells would miss cut across, TetMesh.Thin.cs), then turned round the axis on rings, the same on every level, so its faces are
    /// true circles. A grid of boxes climbed round them in steps: a 2 mm rod on 1.35 mm cells came out a square that lost a fifth of
    /// itself, its first bending frequency 11 % low and its two ways of bending apart; a cup of 1 mm walls had no mesh at all.
    /// </summary>
    public sealed partial class TetMesh
    {
        /// <summary>[donel-ag] A rod is turned on rings while it is fewer cells across than this; on more the grid's cells, pulled onto its face, hold it.</summary>
        public const double RodCells = 6;

        /// <summary>[donel-ag] How far, in shares of its radius, a part's distance may change round its axis and it still be counted as turned (the facets of a round face brought in as triangles).</summary>
        private const double RoundWithin = 0.03;

        /// <summary>[donel-ag] The most elements a turned part is given; past it its cells along the walls and round them are made longer.</summary>
        private const int MostTurnedElements = 60000;

        /// <summary>[donel-ag] The axis a part is turned about: which of its own (0 x, 1 y, 2 z), where it runs across the other two, its radius and its ends.</summary>
        private sealed class Turning
        {
            public int Axis;
            public double Cu, Cv, Radius, Lo, Hi;
            public Solid Solid = null!;

            public int U => (Axis + 1) % 3;
            public int V => (Axis + 2) % 3;

            /// <summary>The point at <paramref name="r"/> from the axis, <paramref name="turn"/> round it, at <paramref name="along"/> on it.</summary>
            public Vec3 At(double r, double turn, double along) => Point(Axis, along, Cu + r * Math.Cos(turn), Cv + r * Math.Sin(turn));

            public Vec3 Place(double x, double y, double along) => Point(Axis, along, Cu + x, Cv + y);

            private static Vec3 Point(int axis, double a, double u, double v) =>
                axis == 0 ? new Vec3(a, u, v) : axis == 1 ? new Vec3(v, a, u) : new Vec3(u, v, a);

            /// <summary>The cross-section's distance: the part's, taken at four turns and averaged (a faceted face stands in and out round them).</summary>
            public double Section(double r, double along)
            {
                if (Solid is CylinderSolid) return Solid.Distance(At(Math.Abs(r), 0.37, along));
                double d = 0;
                for (int k = 0; k < 4; k++) d += Solid.Distance(At(Math.Abs(r), 0.37 + k * Math.PI / 2, along));
                return d / 4;
            }
        }

        private static readonly ConditionalWeakTable<Solid, Turning[]> Turnings = new ConditionalWeakTable<Solid, Turning[]>();

        private static double Of(Vec3 p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;

        /// <summary>
        /// [donel-ag] The axis the part is turned about, if it is: a cylinder's own; another's tried along each of its axes through the middle of its
        /// bounds, its distance at twelve turns round it compared on a 24 × 24 net of its cross-section, and of one brought in as triangles every face
        /// looking out from the axis or along it (a hole through a wall, which the net can pass between, has faces that look round it). Its radius is
        /// its cross-section's, out to the faces as they stand at the turns it is taken at: a faceted face lies within its bounds, and lines on both
        /// left a cell a thousandth of the part wide. Null for one that is not round about any axis.
        /// </summary>
        private static Turning? TurnedAbout(Solid solid)
        {
            if (solid is TubeSolid || solid is BoxShellSolid) return null;
            if (Turnings.TryGetValue(solid, out var known)) return known.Length > 0 ? known[0] : null;
            var b = solid.Bounds;
            Turning? found = null;
            if (solid is CylinderSolid c)
            {
                var mid = (b.Min + b.Max) * 0.5;
                found = new Turning { Axis = 2, Cu = mid.X, Cv = mid.Y, Radius = c.Radius, Lo = b.Min.Z, Hi = b.Max.Z, Solid = solid };
            }
            else
                foreach (int axis in new[] { 2, 0, 1 })
                {
                    int u = (axis + 1) % 3, v = (axis + 2) % 3;
                    double ru = Of(b.Size, u) / 2, rv = Of(b.Size, v) / 2, r = Math.Max(ru, rv);
                    if (!(r > 0) || Math.Abs(ru - rv) > RoundWithin * r) continue;
                    var t = new Turning { Axis = axis, Cu = Of(b.Min, u) + ru, Cv = Of(b.Min, v) + rv, Radius = r, Lo = Of(b.Min, axis), Hi = Of(b.Max, axis), Solid = solid };
                    var along = axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;
                    if (Round(t) && (!(solid is MeshSolid mesh) || mesh.FacesTurned(t.Place(0, 0, 0) - along * Of(t.Place(0, 0, 0), axis), along, MostAskew)))
                    {
                        t.Radius = Outermost(t);
                        found = t;
                        break;
                    }
                }

            Turnings.AddOrUpdate(solid, found == null ? Array.Empty<Turning>() : new[] { found });
            return found;

            static bool Round(Turning t)
            {
                const int net = 24, turns = 12;
                double tol = RoundWithin * t.Radius;
                for (int i = 0; i < net; i++)
                for (int k = 0; k < net; k++)
                {
                    double r = t.Radius * (i + 0.5) / net, along = t.Lo + (t.Hi - t.Lo) * (k + 0.5) / net, lo = double.MaxValue, hi = double.MinValue;
                    for (int j = 0; j < turns; j++)
                    {
                        double d = t.Solid.Distance(t.At(r, 2 * Math.PI * (j + 0.137) / turns, along));
                        lo = Math.Min(lo, d);
                        hi = Math.Max(hi, d);
                        if (hi - lo > tol) return false;
                    }
                }

                return true;
            }

            // the farthest the cross-section reaches out from the axis, along lines in from the bounds
            static double Outermost(Turning t)
            {
                const int lines = 48;
                double far = 0, tiny = t.Radius / 4000;
                for (int k = 0; k < lines; k++)
                {
                    double along = t.Lo + (t.Hi - t.Lo) * (k + 0.5) / lines, r0 = t.Radius + tiny, d0 = t.Section(r0, along);
                    while (r0 > far && d0 > 0)
                    {
                        double r1 = Math.Max(0, r0 - Math.Max(tiny, d0)), d1 = t.Section(r1, along);
                        if (d1 < 0) far = Math.Max(far, r1 + (r0 - r1) * d1 / (d1 - d0));
                        (r0, d0) = (r1, d1);
                        if (r1 <= 0) break;
                    }
                }

                return far > 0 ? Math.Min(t.Radius, far) : t.Radius;
            }
        }

        /// <summary>
        /// [donel-ag] A wall of the cross-section one cell thick, empty on both sides, is cut in two across, as a tube's wall is (TetMesh.Tube.cs):
        /// on one layer alone it bends as the layer will, and a pipe of 5 mm walls on 5.4 mm cells had one. The cells next to the axis are not
        /// such a wall: the axis is no face. Whether any was.
        /// </summary>
        private static bool Layered(bool[] keep, ref double[] xs, ref double[] ys)
        {
            int nx = xs.Length - 1, ny = ys.Length - 1;
            bool Kept(int i, int j) => i >= 0 && j >= 0 && i < nx && j < ny && keep[j * nx + i];
            bool[] acrossX = new bool[nx], acrossY = new bool[ny];
            bool any = false;
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                if (!Kept(i, j)) continue;
                if (i > 0 && !Kept(i - 1, j) && !Kept(i + 1, j)) any = acrossX[i] = true;
                if (!Kept(i, j - 1) && !Kept(i, j + 1)) any = acrossY[j] = true;
            }

            if (!any) return false;
            xs = Halved(xs, acrossX);
            ys = Halved(ys, acrossY);
            return true;

            static double[] Halved(double[] lines, bool[] cut)
            {
                var l = new List<double> { lines[0] };
                for (int i = 0; i + 1 < lines.Length; i++)
                {
                    if (cut[i]) l.Add((lines[i] + lines[i + 1]) / 2);
                    l.Add(lines[i + 1]);
                }

                return l.ToArray();
            }
        }

        /// <summary>[donel-ag] How far round the axis a turned part's face may look (the sine): a faceted round face's triangles look a few degrees aside.</summary>
        private const double MostAskew = 0.3;

        /// <summary>
        /// [donel-ag] The cross-section as a solid one cell thick: x the distance from the axis, y the place along it, z through the cell. Its flat
        /// faces are where the cross-section's edges run straight along x or y, found by following lines across it.
        /// </summary>
        private sealed class Section : Solid
        {
            private readonly Turning _t;
            private readonly double _w;
            private List<(int Axis, double At, double Area)>? _flats;

            public Section(Turning t, double w)
            {
                _t = t;
                _w = w;
            }

            public override Aabb Bounds => new Aabb(new Vec3(0, _t.Lo, 0), new Vec3(_t.Radius, _t.Hi, _w));

            internal override bool SidesHold => _t.Solid.SidesHold;

            public override double Distance(Vec3 p) => Math.Max(_t.Section(p.X, p.Y), Math.Max(-p.Z, p.Z - _w));

            public override IReadOnlyList<(int Axis, double At, double Area)> Flats => _flats ??= FindFlats();

            private List<(int Axis, double At, double Area)> FindFlats()
            {
                var flats = new List<(int Axis, double At, double Area)>();
                if (_t.Solid is CylinderSolid) return flats;   // its faces are its bounds'
                const int lines = 160;
                double[] lo = { 0, _t.Lo }, hi = { _t.Radius, _t.Hi };
                for (int axis = 0; axis < 2; axis++)
                {
                    int across = 1 - axis;
                    double size = hi[axis] - lo[axis], tiny = size / 4000, near = 1e-4 * size, each = (hi[across] - lo[across]) / lines;
                    var found = new List<(double At, double Length)>();
                    for (int l = 0; l < lines; l++)
                    {
                        double c = lo[across] + (l + 0.5) * each;
                        Vec3 P(double s) => axis == 0 ? new Vec3(s, c, _w / 2) : new Vec3(c, s, _w / 2);
                        double s0 = lo[axis] - tiny, d0 = _t.Section(axis == 0 ? s0 : c, axis == 0 ? c : s0);
                        while (s0 < hi[axis] + tiny)
                        {
                            double s1 = Math.Min(hi[axis] + 2 * tiny, s0 + Math.Max(tiny, Math.Abs(d0))), d1 = _t.Section(axis == 0 ? s1 : c, axis == 0 ? c : s1);
                            if (d0 < 0 != d1 < 0)
                            {
                                double at = s0 + (s1 - s0) * d0 / (d0 - d1);
                                var g = Gradient(P(at), Math.Max(tiny, 1e-3 * each));
                                if (Math.Abs(axis == 0 ? g.X : g.Y) > 0.9999)
                                {
                                    int i = found.FindIndex(f => Math.Abs(f.At - at) < near);
                                    if (i < 0) found.Add((at, each));
                                    else found[i] = (found[i].At, found[i].Length + each);
                                }
                            }

                            (s0, d0) = (s1, d1);
                        }
                    }

                    foreach (var (at, length) in found) flats.Add((axis, at, length * _w));
                }

                return flats;
            }
        }

        /// <summary>
        /// [donel-ag] The part turned on rings: its cross-section's cells (one cell thick, <see cref="CutThinWalls"/> cutting the walls they miss),
        /// a ring of nodes on each of their lines out from the axis, as many round as keeps them about <paramref name="h"/> apart, half as many
        /// further in where they crowd, the middle a fan; each cell kept turned into the prisms between its two rings, three elements each, cut by
        /// their corners' order so the prisms beside them cut their faces the same way. Null where it would take more than
        /// <see cref="MostTurnedElements"/> even on longer cells.
        /// </summary>
        private static TetMesh? Revolved(Turning turn, double h, double sight, int maxCells)
        {
            for (int tries = 0; tries < 6; tries++, h *= 1.25)
            {
                var section = new Section(turn, h);
                double[] xs = LinesOn(0, turn.Radius, h, FlatsAlong(section, 0, h)), ys = LinesOn(turn.Lo, turn.Hi, h, FlatsAlong(section, 1, h)), zs = { 0, h };
                var keep = KeepInside(section, xs, ys, zs);
                int dropped = KeepLargestPiece(keep, xs.Length - 1, ys.Length - 1, 1);
                double filled = 1;
                if (CutThinWalls(section, dropped > 0 ? KeepInside(section, xs, ys, zs) : keep, ref xs, ref ys, ref zs, maxCells, sight, out filled) is { } thin)
                {
                    keep = thin;
                    dropped = KeepLargestPiece(keep, xs.Length - 1, ys.Length - 1, zs.Length - 1);
                }

                if (zs.Length != 2) return null;   // nothing is cut through the cell: a wall along it would be the section's own
                if (Layered(keep, ref xs, ref ys))
                {
                    keep = KeepInside(section, xs, ys, zs);
                    dropped = KeepLargestPiece(keep, xs.Length - 1, ys.Length - 1, 1);
                }

                int nx = xs.Length - 1, ny = ys.Length - 1;

                // the rings: as many round as keeps them h apart at the outside, half as many in where they would crowd closer than their gap
                var count = new int[xs.Length];
                count[nx] = Math.Max(8, 8 * (int)Math.Ceiling(2 * Math.PI * xs[nx] / h / 8));
                for (int i = nx - 1; i >= 1; i--)
                {
                    int n = count[i + 1];
                    bool half = n >= 8 && n % 2 == 0 && 2 * Math.PI * xs[i] / n < 0.6 * Math.Min(xs[i + 1] - xs[i], h);
                    count[i] = half ? n / 2 : n;
                }

                var flat = new List<(double X, double Y)>();
                var rings = new int[xs.Length][];
                for (int i = 1; i <= nx; i++)
                {
                    rings[i] = new int[count[i]];
                    for (int k = 0; k < count[i]; k++)
                    {
                        rings[i][k] = flat.Count;
                        double a = 2 * Math.PI * k / count[i];
                        flat.Add((xs[i] * Math.Cos(a), xs[i] * Math.Sin(a)));
                    }
                }

                // the triangles between each ring and the next one in (the cells between their two lines), the middle's a fan
                var triangles = new List<(int A, int B, int C, int Cell)>();
                for (int i = nx - 1; i >= 1; i--)
                {
                    int[] outer = rings[i + 1], inner = rings[i];
                    int n = inner.Length;
                    bool halves = outer.Length == 2 * n;
                    for (int k = 0; k < n; k++)
                    {
                        int next = (k + 1) % n;
                        if (halves)
                        {
                            int o0 = outer[2 * k], o1 = outer[2 * k + 1], o2 = outer[(2 * k + 2) % outer.Length];
                            triangles.Add((o0, o1, inner[k], i));
                            triangles.Add((o1, inner[next], inner[k], i));
                            triangles.Add((o1, o2, inner[next], i));
                        }
                        else
                        {
                            triangles.Add((outer[k], outer[next], inner[k], i));
                            triangles.Add((outer[next], inner[next], inner[k], i));
                        }
                    }
                }

                int middle = flat.Count;
                flat.Add((0, 0));
                for (int k = 0; k < count[1]; k++) triangles.Add((rings[1][k], rings[1][(k + 1) % count[1]], middle, 0));

                var byCell = new List<(int A, int B, int C)>[nx];
                for (int i = 0; i < nx; i++) byCell[i] = new List<(int, int, int)>();
                foreach (var t in triangles) byCell[t.Cell].Add((t.A, t.B, t.C));
                long elements = 0;
                for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                    if (keep[j * nx + i]) elements += 3L * byCell[i].Count;
                if (elements == 0) return null;
                if (elements > MostTurnedElements) continue;

                var mesh = new TetMesh();
                var node = new int[flat.Count * ys.Length];
                for (int i = 0; i < node.Length; i++) node[i] = -1;
                int Node(int at, int level)
                {
                    int i = level * flat.Count + at;
                    if (node[i] >= 0) return node[i];
                    node[i] = mesh.Nodes.Count;
                    mesh.Nodes.Add(turn.Place(flat[at].X, flat[at].Y, ys[level]));
                    return node[i];
                }

                void Tet(int a, int b, int c, int d) =>
                    mesh.Elements.Add(TetVolume(mesh.Nodes[a], mesh.Nodes[b], mesh.Nodes[c], mesh.Nodes[d]) > 0 ? new[] { a, b, c, d } : new[] { a, c, b, d });

                for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    if (!keep[j * nx + i]) continue;
                    foreach (var t in byCell[i])
                    {
                        // a prism in three, cut by its corners' order: the prism beside it cuts their face the same way
                        var v = new[] { t.A, t.B, t.C };
                        Array.Sort(v);
                        int a0 = Node(v[0], j), b0 = Node(v[1], j), c0 = Node(v[2], j), a1 = Node(v[0], j + 1), b1 = Node(v[1], j + 1), c1 = Node(v[2], j + 1);
                        Tet(a0, b0, c0, c1);
                        Tet(a0, b0, b1, c1);
                        Tet(a0, a1, b1, c1);
                    }
                }

                mesh.Filled = filled;
                mesh.DroppedCells = dropped;
                mesh.ElementSize = h;
                double finest = double.MaxValue;
                for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                    if (keep[j * nx + i]) finest = Math.Min(finest, Math.Min(xs[i + 1] - xs[i], ys[j + 1] - ys[j]));
                mesh.MinElementSize = finest;
                return mesh;
            }

            return null;
        }
    }
}
