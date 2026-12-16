using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [boru-gerilme] A tube or a cup meshed as it is made: its circle in triangles, the same on every level along its axis, so its walls are whole layers
    /// of elements on true circles, however thin they are beside the part. A grid of boxes climbed round them in steps.
    /// </summary>
    public sealed partial class TetMesh
    {
        /// <summary>[boru-gerilme] The elements a tube's walls are kept under, coarser along them where it is long and thin.</summary>
        private const int MostTubeElements = 12000;

        private static TetMesh Tube(TubeSolid tube, double h)
        {
            double ro = tube.Outer, ri = tube.Inner, wall = ro - ri, tall = 2 * tube.HalfHeight, floor = tube.Bottom;
            int layers = 2;
            double size = Math.Min(h, 4 * wall);
            TetMesh mesh;
            while (true)
            {
                mesh = Lay(size);
                if (mesh.Elements.Count <= MostTubeElements || size > 0.5 * tall) break;
                if (layers == 2) layers = 1;   // a quadratic element bends as a wall does by itself
                else size *= Math.Max(1.1, (double)mesh.Elements.Count / MostTubeElements);
            }

            mesh.ElementSize = size;
            mesh.MinElementSize = Math.Min(size, floor > 0 ? Math.Min(wall, floor) / layers : wall / layers);
            return mesh;

            TetMesh Lay(double e)
            {
                // round: no chord stands off its circle by more than a seventh of the wall; a number that halves toward the middle of the floor
                double chord = Math.Min(e, Math.Sqrt(1.2 * ro * wall));
                int round = 16;
                while (round < 512 && 2 * Math.PI * ro / round > chord) round += 16;
                var flat = new List<(double X, double Y)>();
                var triangles = new List<(int A, int B, int C, bool Wall)>();
                int[] Ring(double r, int n)
                {
                    var at = new int[n];
                    for (int k = 0; k < n; k++)
                    {
                        at[k] = flat.Count;
                        flat.Add((r * Math.Cos(2 * Math.PI * k / n), r * Math.Sin(2 * Math.PI * k / n)));
                    }

                    return at;
                }

                void Between(int[] outer, int[] inner, bool isWall)
                {
                    int n = inner.Length;
                    bool halves = outer.Length == 2 * n;
                    for (int k = 0; k < n; k++)
                    {
                        int next = (k + 1) % n;
                        if (halves)
                        {
                            int o0 = outer[2 * k], o1 = outer[2 * k + 1], o2 = outer[(2 * k + 2) % outer.Length];
                            triangles.Add((o0, o1, inner[k], isWall));
                            triangles.Add((o1, inner[next], inner[k], isWall));
                            triangles.Add((o1, o2, inner[next], isWall));
                        }
                        else
                        {
                            triangles.Add((outer[k], outer[next], inner[k], isWall));
                            triangles.Add((outer[next], inner[next], inner[k], isWall));
                        }
                    }
                }

                var last = Ring(ro, round);
                for (int l = 1; l <= layers; l++)
                {
                    var in1 = Ring(ro - wall * l / layers, round);
                    Between(last, in1, true);
                    last = in1;
                }

                if (floor > 0)
                {
                    // in from the wall, its thickness first and growing, half as many round where they crowd
                    double r = ri, step = Math.Min(e, Math.Max(wall, floor));
                    while (true)
                    {
                        double own = 2 * Math.PI * r / last.Length, to = r - Math.Max(step, 0.6 * own);
                        step = Math.Min(e, 1.5 * step);
                        if (to < 0.8 * own || to < 0.15 * ri || last.Length <= 4 && to < 0.5 * ri) break;
                        bool half = last.Length >= 8 && last.Length % 2 == 0 && 2 * Math.PI * to / last.Length < 0.6 * Math.Min(step, e);
                        var in1 = Ring(to, half ? last.Length / 2 : last.Length);
                        Between(last, in1, false);
                        (last, r) = (in1, to);
                    }

                    int middle = flat.Count;
                    flat.Add((0, 0));
                    for (int k = 0; k < last.Length; k++) triangles.Add((last[k], last[(k + 1) % last.Length], middle, false));
                }

                // the levels: through the floor in layers, then up the wall, close together above the floor where it bends hardest
                var levels = new List<double> { 0 };
                int floorLevels = 0;
                if (floor > 0)
                {
                    floorLevels = Math.Max(layers, (int)Math.Ceiling(floor / e));
                    for (int l = 1; l <= floorLevels; l++) levels.Add(floor * l / floorLevels);
                    var up = new List<double>();
                    double left = tall - floor, s = Math.Min(e, Math.Max(wall, floor));
                    for (double z = 0; z < left - 1e-12; z += s, s = Math.Min(e, 1.5 * s)) up.Add(s);
                    double scale = left / up.Sum();
                    double at = floor;
                    foreach (double u in up) levels.Add(at += u * scale);
                    levels[levels.Count - 1] = tall;
                }
                else
                {
                    int n = Math.Max(2, (int)Math.Ceiling(tall / e));
                    for (int l = 1; l <= n; l++) levels.Add(tall * l / n);
                }

                var mesh = new TetMesh();
                var node = new int[flat.Count * levels.Count];
                for (int i = 0; i < node.Length; i++) node[i] = -1;
                int Node(int at, int level)
                {
                    int i = level * flat.Count + at;
                    if (node[i] >= 0) return node[i];
                    node[i] = mesh.Nodes.Count;
                    mesh.Nodes.Add(new Vec3(flat[at].X, flat[at].Y, levels[level] - tall / 2));
                    return node[i];
                }

                void Tet(int a, int b, int c, int d) =>
                    mesh.Elements.Add(TetVolume(mesh.Nodes[a], mesh.Nodes[b], mesh.Nodes[c], mesh.Nodes[d]) > 0 ? new[] { a, b, c, d } : new[] { a, c, b, d });

                for (int l = 0; l + 1 < levels.Count; l++)
                    foreach (var t in triangles)
                    {
                        if (!t.Wall && l >= floorLevels) continue;
                        // a prism in three, cut by its corners' order on the circle: the prism beside it cuts their face the same way
                        var v = new[] { t.A, t.B, t.C };
                        Array.Sort(v);
                        int a0 = Node(v[0], l), b0 = Node(v[1], l), c0 = Node(v[2], l), a1 = Node(v[0], l + 1), b1 = Node(v[1], l + 1), c1 = Node(v[2], l + 1);
                        Tet(a0, b0, c0, c1);
                        Tet(a0, b0, b1, c1);
                        Tet(a0, a1, b1, c1);
                    }

                return mesh;
            }
        }
    }
}
