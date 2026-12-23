using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [hull] Rigid-body shape of an object taken from its own 3D model: the convex hull of the
    /// vertices of every solid piece of the model (object frame, metres). Thin pieces (leads,
    /// header pins, cable pigtails) and the moving output that the physics turns into a separate
    /// rotor (servo horn, motor shaft) are left out. A piece is what hangs together, not a mesh: two leads
    /// drawn as one mesh are two wires. A part with nothing thicker (a resistor, a diode, a pin header) is
    /// what is left of it without its wires alone. A model's explicit collision bounds clip the
    /// rest; when those (or, in a model that has none, its pins and leads) reach lower than the solid
    /// pieces, as pin tails or feet standing on the floor do, the hull's bottom is carried down to them.
    /// </summary>
    public static class ModelHulls
    {
        /// <summary>A piece whose two smaller extents are both under this is a wire or pin, not a body (m).</summary>
        public const double ThinPiece = 0.004;

        /// <summary>In a part with nothing thicker than <see cref="ThinPiece"/>: a wire or a pin is under this across (m), and long for it.</summary>
        public const double WirePiece = 0.0017, WireLength = 2.5;

        /// <summary>A piece of these extents (sorted, m) is a wire or a pin: by <see cref="ThinPiece"/>, or in a part of small pieces by <see cref="WirePiece"/>.</summary>
        private static bool Thin(double[] dims, bool small) => small ? dims[1] < WirePiece && dims[2] > WireLength * dims[1] : dims[1] < ThinPiece;

        /// <summary>The triangles of a mesh by what hangs together: corners at one place are one corner.</summary>
        private static List<List<int>> Pieces(MeshGeometry3D mesh)
        {
            int n = mesh.Positions.Count;
            var positions = mesh.Positions;
            var parent = Enumerable.Range(0, n).ToArray();
            int Root(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
                return i;
            }

            double unit = Math.Max(1e-12, (mesh.Bounds.SizeX + mesh.Bounds.SizeY + mesh.Bounds.SizeZ) * 1e-6);
            var at = new Dictionary<(long, long, long), int>();
            for (int i = 0; i < n; i++)
            {
                var p = positions[i];
                var key = ((long)Math.Round(p.X / unit), (long)Math.Round(p.Y / unit), (long)Math.Round(p.Z / unit));
                if (at.TryGetValue(key, out int first)) parent[Root(i)] = Root(first);
                else at[key] = i;
            }

            var corners = mesh.TriangleIndices.Count > 0 ? mesh.TriangleIndices.ToArray() : Enumerable.Range(0, n - n % 3).ToArray();
            for (int i = 0; i + 2 < corners.Length; i += 3)
            {
                parent[Root(corners[i + 1])] = Root(corners[i]);
                parent[Root(corners[i + 2])] = Root(corners[i]);
            }

            var pieces = new Dictionary<int, List<int>>();
            for (int i = 0; i + 2 < corners.Length; i += 3)
            {
                int root = Root(corners[i]);
                if (!pieces.TryGetValue(root, out var piece)) pieces[root] = piece = new List<int>();
                piece.Add(corners[i]);
                piece.Add(corners[i + 1]);
                piece.Add(corners[i + 2]);
            }

            return pieces.Values.ToList();
        }

        /// <summary>A piece's extents in its mesh's own frame, sorted (a lead stays thin however it is turned).</summary>
        private static double[] Extents(MeshGeometry3D mesh, List<int> piece, double scale)
        {
            var box = Rect3D.Empty;
            foreach (int i in piece) box.Union(mesh.Positions[i]);
            var dims = new[] { box.SizeX * scale, box.SizeY * scale, box.SizeZ * scale };
            Array.Sort(dims);
            return dims;
        }

        private static double ScaleOf(Matrix3D m) =>
            Math.Cbrt(Math.Abs(m.M11 * (m.M22 * m.M33 - m.M23 * m.M32) - m.M12 * (m.M21 * m.M33 - m.M23 * m.M31) + m.M13 * (m.M21 * m.M32 - m.M22 * m.M31)));

        /// <summary>Hull vertex budget; finer models are snapped to a coarser grid until they fit.</summary>
        public const int MaxVertices = 120;

        private static readonly ConditionalWeakTable<ObjectModel, List<Vec3>> Cache = new ConditionalWeakTable<ObjectModel, List<Vec3>>();

        /// <summary>Hull points of the model (cached per built model); null when it spans no volume.</summary>
        public static List<Vec3>? Of(ObjectModel model)
        {
            if (!Cache.TryGetValue(model, out var points))
            {
                points = Compute(model);
                Cache.AddOrUpdate(model, points);
            }

            return points.Count >= 4 ? points : null;
        }

        /// <summary>
        /// [d10-3] The model's solid pieces as triangles in the object frame (metres), for measuring its volume against its
        /// collision shape: the same pieces the hull is made of (no moving output, no thin leads), not clipped.
        /// </summary>
        public static (List<Vec3> Vertices, List<int> Triangles) Triangles(ObjectModel m)
        {
            var skip = new HashSet<Model3D>();
            if (m.Moving != null) skip.Add(m.Moving);
            if (m.PortGroup != null) skip.Add(m.PortGroup);
            if (m.Instance?.HaloModel is { } halo) skip.Add(halo);
            var v = new List<Vec3>();
            var t = new List<int>();
            bool small = false;
            void Walk(Model3D model, Matrix3D parent)
            {
                if (skip.Contains(model)) return;
                var x = model.Transform?.Value ?? Matrix3D.Identity;
                x.Append(parent);
                if (model is Model3DGroup g)
                {
                    foreach (var c in g.Children) Walk(c, x);
                }
                else if (model is GeometryModel3D gm && gm.Geometry is MeshGeometry3D mesh && mesh.Positions.Count > 0)
                {
                    double scale = ScaleOf(x);
                    foreach (var piece in Pieces(mesh))
                    {
                        if (Thin(Extents(mesh, piece, scale), small)) continue;
                        var index = new Dictionary<int, int>();
                        foreach (int i in piece)
                        {
                            if (!index.TryGetValue(i, out int k))
                            {
                                index[i] = k = v.Count;
                                var w = x.Transform(mesh.Positions[i]);
                                v.Add(new Vec3(w.X, w.Y, w.Z));
                            }

                            t.Add(k);
                        }
                    }
                }
            }

            Walk(m.Body, Matrix3D.Identity);
            if (v.Count < 4)
            {
                small = true;
                Walk(m.Body, Matrix3D.Identity);
            }

            return (v, t);
        }

        private static List<Vec3> Compute(ObjectModel m)
        {
            var skip = new HashSet<Model3D>();
            if (m.Moving != null) skip.Add(m.Moving);
            if (m.PortGroup != null) skip.Add(m.PortGroup);
            if (m.Instance?.HaloModel is { } halo) skip.Add(halo);
            var clip = m.CollisionBounds;
            var raw = new List<Point3D>();
            double feet = double.MaxValue;
            Walk(m.Body, Matrix3D.Identity, skip, clip, raw, false, ref feet);
            if (raw.Count < 4) Walk(m.Body, Matrix3D.Identity, skip, clip, raw, true, ref feet);   // a small part: its pieces are its body
            if (raw.Count < 4) return new List<Vec3>();

            // Pin tails / feet under the body: the bounding box used to stand on them, so the hull does too.
            {
                double floor = clip.IsEmpty ? feet : clip.Z;
                double low = raw.Min(p => p.Z);
                if (low > floor + 0.0005)
                {
                    int n = raw.Count;
                    for (int i = 0; i < n; i++)
                        if (raw[i].Z <= low + 0.001) raw.Add(new Point3D(raw[i].X, raw[i].Y, floor));
                }
            }

            for (double grid = 0.0001; grid <= 0.008; grid *= 2)
            {
                var hull = ConvexHull.Compute(Snap(raw, grid));
                if (hull.IsDegenerate) return new List<Vec3>();
                if (hull.Vertices.Count <= MaxVertices || grid * 2 > 0.008) return hull.Vertices.ToList();
            }

            return new List<Vec3>();
        }

        private static List<Vec3> Snap(List<Point3D> raw, double grid)
        {
            var seen = new HashSet<(long, long, long)>();
            var result = new List<Vec3>();
            foreach (var p in raw)
            {
                var key = ((long)Math.Round(p.X / grid), (long)Math.Round(p.Y / grid), (long)Math.Round(p.Z / grid));
                if (seen.Add(key)) result.Add(new Vec3(key.Item1 * grid, key.Item2 * grid, key.Item3 * grid));
            }

            return result;
        }

        private static void Walk(Model3D model, Matrix3D parent, HashSet<Model3D> skip, Rect3D clip, List<Point3D> output, bool small, ref double feet)
        {
            if (skip.Contains(model)) return;
            var m = model.Transform?.Value ?? Matrix3D.Identity;
            m.Append(parent);
            switch (model)
            {
                case Model3DGroup g:
                    foreach (var c in g.Children) Walk(c, m, skip, clip, output, small, ref feet);
                    break;
                case GeometryModel3D gm when gm.Geometry is MeshGeometry3D mesh && mesh.Positions.Count > 0:
                    double scale = ScaleOf(m);
                    foreach (var piece in Pieces(mesh))
                    {
                        if (!Thin(Extents(mesh, piece, scale), small)) AddPiece(mesh, piece, m, clip, output);
                        else foreach (int i in piece) feet = Math.Min(feet, m.Transform(mesh.Positions[i]).Z);
                    }

                    break;
            }
        }

        private static void AddPiece(MeshGeometry3D mesh, List<int> piece, Matrix3D m, Rect3D clip, List<Point3D> output)
        {
            var pts = piece.Distinct().Select(i => m.Transform(mesh.Positions[i])).ToArray();
            if (!clip.IsEmpty)
            {
                const double pad = 0.0005;
                var near = new Rect3D(clip.X - pad, clip.Y - pad, clip.Z - pad, clip.SizeX + 2 * pad, clip.SizeY + 2 * pad, clip.SizeZ + 2 * pad);
                var wb = new Rect3D(pts[0], new Size3D(0, 0, 0));
                foreach (var p in pts) wb.Union(p);
                if (!wb.IntersectsWith(near)) return;
                // Clamping a piece that crosses the bounds keeps its section there (exact for extrusions along an axis).
                for (int i = 0; i < pts.Length; i++)
                {
                    var p = pts[i];
                    pts[i] = new Point3D(
                        Math.Clamp(p.X, clip.X, clip.X + clip.SizeX),
                        Math.Clamp(p.Y, clip.Y, clip.Y + clip.SizeY),
                        Math.Clamp(p.Z, clip.Z, clip.Z + clip.SizeZ));
                }
            }

            output.AddRange(pts);
        }
    }
}
