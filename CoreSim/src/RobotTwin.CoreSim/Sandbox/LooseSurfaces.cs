using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yanki-konisi] What a ray meets that is no body: cloths and sheets (their own triangles), liquids made of particles
    /// (their free surface) and open water with its waves. The scene's rays go through all three. Taken as they stand when
    /// it is made; open water moves on with the scene's clock.
    /// </summary>
    internal sealed class LooseSurfaces
    {
        private readonly PhysicsScene _scene;
        private readonly List<(MeshBvh Tree, ClothSheet? Sheet)> _trees = new List<(MeshBvh, ClothSheet?)>();
        private readonly List<WaterBody> _waters = new List<WaterBody>();

        private LooseSurfaces(PhysicsScene scene)
        {
            _scene = scene;
        }

        /// <summary>Those whose ball (middle, radius) <paramref name="near"/> takes; null when there is none. A beam of light meets the cloths only.</summary>
        public static LooseSurfaces? Of(WorldPhysics physics, Func<Vec3, double, bool> near, bool clothsOnly = false)
        {
            LooseSurfaces? all = null;
            void Take(MeshModel mesh, ClothSheet? sheet)
            {
                if (mesh.Indices.Count > 0) (all ??= new LooseSurfaces(physics.Scene))._trees.Add((new MeshBvh(mesh), sheet));
            }

            foreach (var sheet in physics.Cloths)
            {
                var box = Aabb.Empty;
                foreach (var p in sheet.Positions) box = box.Union(new Aabb(p, p));
                if (!near((box.Min + box.Max) * 0.5, (box.Max - box.Min).Length / 2)) continue;
                var mesh = new MeshModel();
                mesh.Vertices.AddRange(sheet.Positions);
                foreach (var (a, b, c) in sheet.Triangles()) mesh.Indices.AddRange(new[] { a, b, c });
                Take(mesh, sheet);
            }

            if (clothsOnly) return all;
            foreach (var l in physics.Liquids)
            {
                if (l.Body.Count == 0) continue;
                var (lo, hi) = l.Body.Bounds();
                if (near((lo + hi) * 0.5, (hi - lo).Length / 2 + l.Body.Spacing)) Take(FreeSurface(l.Body), null);
            }

            foreach (var w in physics.Waters)
                if (near(w.InWorld((w.Min.X + w.Max.X) / 2, (w.Min.Y + w.Max.Y) / 2, (w.Min.Z + w.Max.Z) / 2), (w.Max - w.Min).Length / 2)) (all ??= new LooseSurfaces(physics.Scene))._waters.Add(w);
            return all;
        }

        /// <summary>
        /// A liquid's free surface from above: columns two spacings wide, each at the mean of its topmost layer and half a
        /// spacing over it, evened with those round it (the particles stand a little up and down in a surface that is flat).
        /// A drop thrown up alone is not the surface.
        /// </summary>
        private static MeshModel FreeSurface(LiquidBody liquid)
        {
            double h = liquid.Spacing, cell = 2 * h;
            var (lo, hi) = liquid.Bounds();
            int nx = (int)Math.Floor((hi.X - lo.X) / cell) + 1, ny = (int)Math.Floor((hi.Y - lo.Y) / cell) + 1;
            var mesh = new MeshModel();
            if ((long)nx * ny > 4_000_000) return mesh;
            var top = new double[nx * ny];
            var sum = new double[nx * ny];
            var count = new int[nx * ny];
            Array.Fill(top, double.NegativeInfinity);
            int Column(Vec3 p) => (int)((p.X - lo.X) / cell) * ny + (int)((p.Y - lo.Y) / cell);
            bool Loose(int i) => liquid.NeighboursOf(i) is > 0 and < 4;
            for (int i = 0; i < liquid.Count; i++)
            {
                if (Loose(i)) continue;
                var p = liquid.Position(i);
                int c = Column(p);
                if (p.Z > top[c]) top[c] = p.Z;
            }

            for (int i = 0; i < liquid.Count; i++)
            {
                if (Loose(i)) continue;
                var p = liquid.Position(i);
                int c = Column(p);
                if (p.Z < top[c] - 0.6 * h) continue;
                sum[c] += p.Z;
                count[c]++;
            }

            var level = new double[nx * ny];
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    int c = i * ny + j;
                    level[c] = double.NaN;
                    if (count[c] == 0) continue;
                    double mine = sum[c] / count[c], s = 0, w = 0;
                    for (int a = Math.Max(0, i - 1); a <= Math.Min(nx - 1, i + 1); a++)
                        for (int b = Math.Max(0, j - 1); b <= Math.Min(ny - 1, j + 1); b++)
                        {
                            int o = a * ny + b;
                            if (count[o] == 0 || Math.Abs(sum[o] / count[o] - mine) > 1.5 * h) continue;   // another level beside it: a step, not a ripple
                            double k = (a == i ? 2 : 1) * (b == j ? 2 : 1);
                            s += k * sum[o] / count[o];
                            w += k;
                        }

                    level[c] = s / w + h / 2;
                }

            // a square round each column's middle, its corners half way to the columns round it that stand at its level
            double Corner(int i, int j, int di, int dj)
            {
                double mine = level[i * ny + j], s = 0;
                int n = 0;
                for (int a = 0; a < 2; a++)
                    for (int b = 0; b < 2; b++)
                    {
                        int x = i + a * di, y = j + b * dj;
                        if (x < 0 || y < 0 || x >= nx || y >= ny || double.IsNaN(level[x * ny + y]) || Math.Abs(level[x * ny + y] - mine) > 1.5 * h) continue;
                        s += level[x * ny + y];
                        n++;
                    }

                return s / n;
            }

            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    if (double.IsNaN(level[i * ny + j])) continue;
                    int v = mesh.Vertices.Count;
                    double x = lo.X + i * cell, y = lo.Y + j * cell;
                    mesh.Vertices.Add(new Vec3(x, y, Corner(i, j, -1, -1)));
                    mesh.Vertices.Add(new Vec3(x + cell, y, Corner(i, j, 1, -1)));
                    mesh.Vertices.Add(new Vec3(x + cell, y + cell, Corner(i, j, 1, 1)));
                    mesh.Vertices.Add(new Vec3(x, y + cell, Corner(i, j, -1, 1)));
                    mesh.Indices.AddRange(new[] { v, v + 1, v + 2, v, v + 2, v + 3 });
                }

            return mesh;
        }

        /// <summary>The first of them along a ray within <paramref name="max"/>, and its normal toward the ray's start.</summary>
        public bool Raycast(Vec3 origin, Vec3 direction, double max, out double distance, out Vec3 normal) =>
            Raycast(origin, direction, max, out distance, out normal, out _);

        /// <summary>The same, and the cloth when it is one.</summary>
        public bool Raycast(Vec3 origin, Vec3 direction, double max, out double distance, out Vec3 normal, out ClothSheet? sheet)
        {
            sheet = null;
            distance = max;
            normal = default;
            bool found = false;
            foreach (var (tree, cloth) in _trees)
            {
                if (!tree.Raycast(origin, direction, distance, out var hit) || hit.Distance >= distance) continue;
                (distance, normal, sheet, found) = (hit.Distance, hit.Normal, cloth, true);
            }

            foreach (var w in _waters)
            {
                if (direction.Z > -1e-6 || origin.Z <= w.SurfaceAt(origin.X, origin.Y, _scene.Time)) continue;
                double t = (w.SurfaceZ - origin.Z) / direction.Z;
                for (int k = 0; k < 12; k++)
                {
                    var p = origin + direction * t;
                    double off = (w.SurfaceAt(p.X, p.Y, _scene.Time) - p.Z) / direction.Z;
                    t += off;
                    if (Math.Abs(off) < 1e-7) break;
                }

                var at = origin + direction * t;
                if (t <= 0 || t >= distance || !w.ContainsXY(at.X, at.Y)) continue;
                (distance, normal, sheet, found) = (t, w.NormalAt(at.X, at.Y, _scene.Time), null, true);
            }

            if (found && normal.Dot(direction) > 0) normal = -normal;
            return found;
        }
    }

    public sealed partial class WorldPhysics
    {
        private readonly object _clothRaysGate = new object();
        private LooseSurfaces? _clothRays;
        private double _clothRaysAt = double.NaN;

        /// <summary>
        /// [isin-kumas] The first cloth along a ray within <paramref name="max"/>: a lidar, a range finder, a light barrier and a
        /// ray asked for looked through a curtain. The hit names no body; <paramref name="sheet"/> is what it met. The cloths are
        /// taken as they stood at most 4 ms before.
        /// </summary>
        public bool ClothAlong(Vec3 origin, Vec3 direction, double max, out SceneRayHit hit, out ClothSheet sheet)
        {
            hit = default;
            sheet = null!;
            if (_cloths.Count == 0) return false;
            LooseSurfaces? rays;
            lock (_clothRaysGate)
            {
                if (!(Math.Abs(Scene.Time - _clothRaysAt) < 4e-3))
                {
                    _clothRays = LooseSurfaces.Of(this, (_, _) => true, true);
                    _clothRaysAt = Scene.Time;
                }

                rays = _clothRays;
            }

            var d = direction.Normalized();
            if (rays == null || !rays.Raycast(origin, d, max, out double t, out var n, out var met) || met == null) return false;
            sheet = met;
            hit = new SceneRayHit { Distance = t, Point = origin + d * t, Normal = n, Material = met.Material };
            return true;
        }

        /// <summary>A ray cast at the bodies already: a cloth before what it met takes its place.</summary>
        private bool OrCloth(bool met, Vec3 origin, Vec3 direction, double max, ref SceneRayHit hit)
        {
            if (!ClothAlong(origin, direction, met ? hit.Distance : max, out var cloth, out _)) return met;
            hit = cloth;
            return true;
        }
    }
}
