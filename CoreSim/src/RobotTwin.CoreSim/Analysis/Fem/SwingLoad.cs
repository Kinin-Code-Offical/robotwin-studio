using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [darbe-yuku] How a part swings in itself at a moment: the acceleration of its nodes (m/s², 3 a node) on the mesh its modes were
    /// found on, beside its motion as a whole. As a load it is −ρ·a through the part (d'Alembert), on any mesh of the same part: a
    /// moment of a vibration is then a static problem, and whatever is done to one (a finer mesh, another solver) can be done to it.
    /// </summary>
    public sealed class SwingLoad
    {
        private readonly TetMesh _mesh;
        private readonly double[] _acceleration;
        private Dictionary<(int, int, int), List<int>>? _cells;
        private double _cell;
        private Vec3 _from;

        public SwingLoad(TetMesh mesh, double[] acceleration)
        {
            if (acceleration.Length != 3 * mesh.Nodes.Count) throw new ArgumentException($"{3 * mesh.Nodes.Count} components expected, {acceleration.Length} given", nameof(acceleration));
            _mesh = mesh;
            _acceleration = acceleration;
        }

        /// <summary>The same acceleration at the nodes of another mesh of the part.</summary>
        public double[] On(TetMesh mesh)
        {
            if (ReferenceEquals(mesh, _mesh)) return _acceleration;
            Sort();
            var a = new double[3 * mesh.Nodes.Count];
            var l = new double[4];
            var best = new double[4];
            for (int n = 0; n < mesh.Nodes.Count; n++)
            {
                int e = Find(mesh.Nodes[n], l, best);
                if (e < 0) continue;
                var el = _mesh.Elements[e];
                for (int k = 0; k < el.Length; k++)
                {
                    double s = k < 4 ? (el.Length == 4 ? best[k] : best[k] * (2 * best[k] - 1)) : 4 * best[TetMesh.Edges[k - 4, 0]] * best[TetMesh.Edges[k - 4, 1]];
                    for (int c = 0; c < 3; c++) a[3 * n + c] += s * _acceleration[3 * el[k] + c];
                }
            }

            return a;
        }

        private (int, int, int) CellOf(Vec3 p) => ((int)Math.Floor((p.X - _from.X) / _cell), (int)Math.Floor((p.Y - _from.Y) / _cell), (int)Math.Floor((p.Z - _from.Z) / _cell));

        private void Sort()
        {
            if (_cells != null) return;
            _from = _mesh.Bounds().Min;
            _cell = Math.Max(1e-6, _mesh.ElementSize);
            var cells = new Dictionary<(int, int, int), List<int>>();
            for (int e = 0; e < _mesh.Elements.Count; e++)
            {
                var el = _mesh.Elements[e];
                Vec3 lo = _mesh.Nodes[el[0]], hi = lo;
                for (int k = 1; k < 4; k++)
                {
                    var p = _mesh.Nodes[el[k]];
                    lo = new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z));
                    hi = new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z));
                }

                var (x0, y0, z0) = CellOf(lo);
                var (x1, y1, z1) = CellOf(hi);
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                        for (int z = z0; z <= z1; z++)
                        {
                            if (!cells.TryGetValue((x, y, z), out var list)) cells[(x, y, z)] = list = new List<int>();
                            list.Add(e);
                        }
            }

            _cells = cells;
        }

        /// <summary>The element a place is in, or the one it is nearest to being in (a curved surface's node a little outside), with its shares of the corners.</summary>
        private int Find(Vec3 p, double[] l, double[] best)
        {
            var (x, y, z) = CellOf(p);
            int found = -1;
            double least = double.NegativeInfinity;
            for (int ring = 0; ring <= 3; ring++)
            {
                for (int i = -ring; i <= ring; i++)
                    for (int j = -ring; j <= ring; j++)
                        for (int k = -ring; k <= ring; k++)
                        {
                            if (Math.Max(Math.Abs(i), Math.Max(Math.Abs(j), Math.Abs(k))) != ring || !_cells!.TryGetValue((x + i, y + j, z + k), out var list)) continue;
                            foreach (int e in list)
                            {
                                var el = _mesh.Elements[e];
                                Vec3 a = _mesh.Nodes[el[0]], b = _mesh.Nodes[el[1]], c = _mesh.Nodes[el[2]], d = _mesh.Nodes[el[3]];
                                double v = TetMesh.TetVolume(a, b, c, d);
                                if (v == 0) continue;
                                l[0] = TetMesh.TetVolume(p, b, c, d) / v;
                                l[1] = TetMesh.TetVolume(a, p, c, d) / v;
                                l[2] = TetMesh.TetVolume(a, b, p, d) / v;
                                l[3] = 1 - l[0] - l[1] - l[2];
                                double min = Math.Min(Math.Min(l[0], l[1]), Math.Min(l[2], l[3]));
                                if (min <= least) continue;
                                least = min;
                                found = e;
                                Array.Copy(l, best, 4);
                                if (min >= -1e-9) return found;
                            }
                        }

                if (found >= 0 && ring > 0) break;
            }

            return found;
        }
    }
}
