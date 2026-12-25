using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Geometry
{
    public sealed partial class MeshSolid
    {
        /// <summary>
        /// [ic-ice] The faces that do not tell inside from outside by the way they look (null: they all do). A model drawn as several bodies that run
        /// through each other keeps their faces inside the material, and beside one of those a place in the middle of a wall read as outside it: one in
        /// twenty-five of a car's front panel. A face tells where nothing lies on the side it looks to, the part lies on its other side, and no other
        /// face goes through it.
        /// </summary>
        private readonly Lazy<bool[]?> _silent;

        /// <summary>Lines that run square to nothing a part is likely to have.</summary>
        private static readonly Vec3[] Ways =
        {
            new Vec3(0.5377, 0.2183, 0.8144).Normalized(), new Vec3(-0.3121, 0.8673, 0.3877).Normalized(), new Vec3(0.8391, -0.4619, 0.2873).Normalized(),
            new Vec3(0.2239, 0.6917, -0.6866).Normalized(), new Vec3(-0.6473, -0.3319, 0.6862).Normalized(),
        };

        /// <summary>How many times the mesh goes round a place; null where no line tells.</summary>
        private int? Winding(Vec3 q)
        {
            foreach (var way in Ways)
                if (_bvh.Winding(q, way, -1, 0, out int round)) return round;
            return null;
        }

        private bool[]? FindSilent()
        {
            int n = _mesh.TriangleCount;
            if (!_closed) return null;
            var weld = _mesh.WeldMap(0, out int points);
            var silent = new bool[n];
            bool crossed = _shared;   // [ortak-kenar] bodies that share an edge are one shell here, and may lie in each other

            // the faces an edge of another goes through, and those whose edge it is
            Parallel.For(0, n, () => new int[16], (t, _, room) =>
            {
                for (int k = 0; k < 3; k++)
                {
                    int i = _mesh.Indices[3 * t + k], j = _mesh.Indices[3 * t + (k + 1) % 3], a = weld[i], b = weld[j];
                    _bvh.Through(_mesh.Vertices[i], _mesh.Vertices[j], ref room, other =>
                    {
                        for (int c = 0; c < 3; c++)
                            if (weld[_mesh.Indices[3 * other + c]] is var w && (w == a || w == b)) return;
                        silent[other] = silent[t] = crossed = true;
                    });
                }

                return room;
            }, _ => { });
            if (!crossed && !ShellsMeet(weld, points)) return null;

            double near = 1e-9 * _bounds.Size.Length;
            Parallel.For(0, n, t =>
            {
                if (silent[t]) return;
                silent[t] = true;
                var (a, b, c) = _mesh.Triangle(t);
                foreach (var way in Ways)
                {
                    double facing = _normals[t].Dot(way);
                    if (Math.Abs(facing) < 1e-3 || !_bvh.Winding((a + b + c) / 3, way, t, near, out int ahead)) continue;
                    int outer = facing > 0 ? ahead : ahead - 1;
                    silent[t] = outer != 0;   // (on its other side the mesh then goes round once)
                    return;
                }
            });
            return Array.IndexOf(silent, true) < 0 ? null : silent;
        }

        /// <summary>Two of the closed shells the mesh is made of may lie in each other: their boxes meet.</summary>
        private bool ShellsMeet(int[] weld, int points)
        {
            var of = new int[points];
            for (int i = 0; i < points; i++) of[i] = i;
            int Root(int i)
            {
                while (of[i] != i) i = of[i] = of[of[i]];
                return i;
            }

            for (int t = 0; t < _mesh.TriangleCount; t++)
            {
                int a = Root(weld[_mesh.Indices[3 * t]]);
                of[Root(weld[_mesh.Indices[3 * t + 1]])] = a;
                of[Root(weld[_mesh.Indices[3 * t + 2]])] = a;
            }

            var boxes = new Dictionary<int, Aabb>();
            foreach (int i in _mesh.Indices)
            {
                int shell = Root(weld[i]);
                boxes[shell] = (boxes.TryGetValue(shell, out var box) ? box : Aabb.Empty).Include(_mesh.Vertices[i]);
            }

            var all = new List<Aabb>(boxes.Values);
            if (all.Count > 1000) return true;
            for (int i = 0; i < all.Count; i++)
                for (int j = i + 1; j < all.Count; j++)
                {
                    Aabb a = all[i], b = all[j];
                    if (a.Min.X <= b.Max.X && b.Min.X <= a.Max.X && a.Min.Y <= b.Max.Y && b.Min.Y <= a.Max.Y && a.Min.Z <= b.Max.Z && b.Min.Z <= a.Max.Z) return true;
                }

            return false;
        }
    }
}
