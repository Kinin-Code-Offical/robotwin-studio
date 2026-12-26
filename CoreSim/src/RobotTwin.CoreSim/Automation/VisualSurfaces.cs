using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [basliksiz-render-kumas] What a camera sees besides the rigid bodies: a cloth by its particles, a liquid by the
    /// surface around its particles, open water by its waves, each a triangle mesh built for the frame as the app builds it
    /// (<see cref="VisualMeshes"/>), with the object it belongs to, its colour and how much light it lets through.
    /// </summary>
    public sealed class VisualSurface
    {
        private readonly MeshBvh _bvh;
        private readonly int[]? _indices;

        public VisualSurface(string key, string name, string cls, (double R, double G, double B) colour, double opacity, MeshModel mesh, bool replacesBody = false,
            (double R, double G, double B)[]? vertexColours = null)
        {
            if (vertexColours != null && vertexColours.Length == mesh.Vertices.Count)
            {
                VertexColours = vertexColours;
                _indices = mesh.Indices.ToArray();
            }

            ReplacesBody = replacesBody;
            Key = key;
            Name = name;
            Class = cls;
            Colour = colour;
            Opacity = Math.Max(0, Math.Min(1, opacity));
            _bvh = new MeshBvh(mesh);
            TriangleCount = mesh.TriangleCount;
            Bounds = _bvh.Bounds;
        }

        /// <summary>
        /// [bas-isik] A mesh kept in its own frame with its tree built once, where it stands now: rays are taken into its frame, and
        /// nothing is built again however many places it stands in or pictures are made.
        /// </summary>
        public VisualSurface(string key, string name, string cls, (double R, double G, double B) colour, MeshBvh own, Vec3 position, Quat orientation)
            : this(key, name, cls, colour, own, position, orientation, null)
        {
        }

        /// <summary>[bas-isik] A part's model with what each of its faces is made of.</summary>
        internal VisualSurface(string key, string name, string cls, (double R, double G, double B) colour, LookMesh look, Vec3 position, Quat orientation, IReadOnlyList<(byte R, byte G, byte B)>? lamps = null,
            IReadOnlyDictionary<int, (PaintedPicture Picture, bool Lit)>? screens = null)
            : this(key, name, cls, colour, look.Bvh, position, orientation, look)
        {
            Lamps = lamps;
            Screens = screens;
        }

        private VisualSurface(string key, string name, string cls, (double R, double G, double B) colour, MeshBvh own, Vec3 position, Quat orientation, LookMesh? look)
        {
            (Key, Name, Class, Colour, Opacity, ReplacesBody, Look) = (key, name, cls, colour, 1, true, look);
            (_bvh, _position, _orientation, _placed, TriangleCount) = (own, position, orientation, true, own.TriangleCount);
            var b = own.Bounds;
            var box = Aabb.Empty;
            if (!b.IsEmpty)
                for (int c = 0; c < 8; c++)
                    box = box.Include(position + orientation.Rotate(new Vec3((c & 1) == 0 ? b.Min.X : b.Max.X, (c & 2) == 0 ? b.Min.Y : b.Max.Y, (c & 4) == 0 ? b.Min.Z : b.Max.Z)));
            Bounds = box;
        }

        private readonly bool _placed;
        private readonly Vec3 _position;
        private readonly Quat _orientation = Quat.Identity;

        /// <summary>[bas-gpu] Its triangles' tree, in its own frame where it is <see cref="Placed"/>, else in the world's.</summary>
        internal MeshBvh Tree => _bvh;

        internal bool Placed => _placed;

        internal Vec3 Position => _position;

        internal Quat Orientation => _orientation;

        /// <summary>[bas-isik] What each of its faces is made of, or null for one colour and its object's material.</summary>
        internal LookMesh? Look { get; }

        /// <summary>[bas-isik] What colour each lamp of the part's model shines in now (sRGB); null while all are dark.</summary>
        internal IReadOnlyList<(byte R, byte G, byte B)>? Lamps { get; }

        /// <summary>What each display on it shows now, by the number of its glass's material, and whether it shines itself; null while none shows anything.</summary>
        internal IReadOnlyDictionary<int, (PaintedPicture Picture, bool Lit)>? Screens { get; }

        /// <summary>The box round it in the world.</summary>
        public Aabb Bounds { get; }

        /// <summary>A direction of its own frame in the world.</summary>
        internal Vec3 Turned(Vec3 own) => _placed ? _orientation.Rotate(own) : own;

        /// <summary>The object it is (its id), for an instance picture.</summary>
        public string Key { get; }

        public string Name { get; }

        /// <summary>Its class in a segmentation picture (the object's kind).</summary>
        public string Class { get; }

        public (double R, double G, double B) Colour { get; }

        /// <summary>1 opaque; a clear liquid lets the rest of the light through to what is behind it.</summary>
        public double Opacity { get; }

        public int TriangleCount { get; }

        /// <summary>
        /// The object's own mesh drawn in place of its body: a CAD part's pockets, holes and fillets, where the physics holds
        /// it by a convex hull. The camera looks past that body's hull to this.
        /// </summary>
        public bool ReplacesBody { get; }

        /// <summary>[analiz-katmanlari] A colour at each vertex (a solved part's stress contour), or null for one colour.</summary>
        public (double R, double G, double B)[]? VertexColours { get; }

        /// <summary>The colour where a ray met it: its vertices' colours between them, or its own colour.</summary>
        public (double R, double G, double B) ColourAt(RayHit hit)
        {
            if (VertexColours == null || _indices == null || hit.Triangle < 0 || 3 * hit.Triangle + 2 >= _indices.Length) return Colour;
            var a = VertexColours[_indices[3 * hit.Triangle]];
            var b = VertexColours[_indices[3 * hit.Triangle + 1]];
            var c = VertexColours[_indices[3 * hit.Triangle + 2]];
            double w0 = 1 - hit.U - hit.V;
            return (w0 * a.R + hit.U * b.R + hit.V * c.R, w0 * a.G + hit.U * b.G + hit.V * c.G, w0 * a.B + hit.U * b.B + hit.V * c.B);
        }

        /// <summary>The nearest crossing of the ray, seen from either side.</summary>
        public bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, out RayHit hit)
        {
            if (!_placed) return _bvh.Raycast(origin, direction, maxDistance, out hit);
            if (!_bvh.Raycast(_orientation.InverseRotate(origin - _position), _orientation.InverseRotate(direction), maxDistance, out hit)) return false;
            hit.Point = _position + _orientation.Rotate(hit.Point);
            hit.Normal = _orientation.Rotate(hit.Normal);
            return true;
        }
    }

    /// <summary>
    /// [basliksiz-render-kumas] A recording's moment for a replayed world: its cloths' particles, its flexible bodies'
    /// pieces, its liquids' particles and its time, as the app's playback draws them (Analysis/RenderWindow's Playback).
    /// </summary>
    public sealed class ReplayMoment
    {
        public double Time { get; set; }

        /// <summary>[hucre-model] A recorded channel's value then, NaN for one that has none; what a cell's machines and cartons are drawn by.</summary>
        public Func<string, double> Value { get; set; } = _ => double.NaN;

        /// <summary>[hucre-model] The cartons the feeders brought in anywhere in the recording.</summary>
        public IReadOnlyList<string> Spawned { get; set; } = Array.Empty<string>();

        /// <summary>[bas-isik] A cable's rope then, or null where none was recorded.</summary>
        public Func<string, IReadOnlyList<Vec3>?> Cable { get; set; } = _ => null;

        public Func<string, (float[] Positions, int Nx, int Ny)?> Cloth { get; set; } = _ => null;

        /// <summary>An object's pieces in its own frame.</summary>
        public Func<string, List<(Vec3 Position, Quat Orientation, double Length)>?> FlexPieces { get; set; } = _ => null;

        /// <summary>[canli-kirilma] A broken object's pieces (world), null while it is whole.</summary>
        public Func<string, List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>?> Broken { get; set; } = _ => null;

        /// <summary>[catlak-kayit] The cracks that had stopped in an object by then (world), null where it had none; it stands where it is given.</summary>
        public Func<string, (Vec3 Position, Quat Orientation), List<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>?> Cracks { get; set; } = (_, _) => null;

        public IReadOnlyList<(string ObjectId, string Name, string Kind, double Spacing, float[] Positions)> Liquids { get; set; } =
            Array.Empty<(string, string, string, double, float[])>();

        /// <summary>
        /// [render-olay] A solved part drawn by its own surface (in its own frame), bent when asked, with its colour or a colour
        /// at each vertex (its stress contour), or null for its body.
        /// </summary>
        public Func<string, (MeshModel Mesh, (double R, double G, double B)? Colour, (double R, double G, double B)[]? VertexColours)?> Deformed { get; set; } = _ => null;
    }

    /// <summary>
    /// [basliksiz-render-kumas] The meshes the app draws for what is not a rigid body, built by the core so the app's
    /// viewport and the headless camera draw the same: open water as a grid over its basin at the waves' height with its
    /// sides down to its floor, a cloth's particles joined by its triangles, a liquid's surface (<see cref="LiquidSurface"/>)
    /// with its loose drops.
    /// </summary>
    public static class VisualMeshes
    {
        /// <summary>Open water at time <paramref name="t"/>: a cell an eighth of a wave (a still pool a few cells), at most 96 along a side.</summary>
        public static MeshModel Water(WaterBody w, double t)
        {
            var m = new MeshModel();
            double sx = w.Max.X - w.Min.X, sy = w.Max.Y - w.Min.Y;
            if (!(sx > 0 && sy > 0)) return m;
            double cell = double.IsFinite(w.ShortestWave) ? w.ShortestWave / 8 : Math.Max(sx, sy) / 4;   // [dalga-spektrum] the sea's shortest wave too
            int nx = Math.Max(2, Math.Min(96, (int)Math.Ceiling(sx / cell) + 1)), ny = Math.Max(2, Math.Min(96, (int)Math.Ceiling(sy / cell) + 1));
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    double x = w.Min.X + sx * i / (nx - 1), y = w.Min.Y + sy * j / (ny - 1);
                    var at = w.InWorld(x, y, 0);   // [su-donuk]
                    m.Vertices.Add(new Vec3(at.X, at.Y, Math.Min(w.Max.Z + w.MaxElevation, w.SurfaceAt(at.X, at.Y, t))));
                }

            for (int i = 0; i + 1 < nx; i++)
                for (int j = 0; j + 1 < ny; j++)
                    Quad(m, i * ny + j, (i + 1) * ny + j, (i + 1) * ny + j + 1, i * ny + j + 1);

            void Side(List<int> edge)
            {
                int start = m.Vertices.Count;
                foreach (int k in edge)
                {
                    var top = m.Vertices[k];
                    m.Vertices.Add(top);
                    m.Vertices.Add(new Vec3(top.X, top.Y, w.Min.Z));
                }

                for (int e = 0; e + 1 < edge.Count; e++)
                {
                    int a = start + 2 * e;
                    Quad(m, a, a + 1, a + 3, a + 2);
                }
            }

            var south = new List<int>();
            var north = new List<int>();
            var west = new List<int>();
            var east = new List<int>();
            for (int i = 0; i < nx; i++)
            {
                south.Add(i * ny);
                north.Add(i * ny + ny - 1);
            }

            for (int j = 0; j < ny; j++)
            {
                west.Add(j);
                east.Add((nx - 1) * ny + j);
            }

            Side(south);
            Side(north);
            Side(west);
            Side(east);
            return m;
        }

        /// <summary>A recorded cloth's grid of <paramref name="nx"/> × <paramref name="ny"/> particles, joined as <see cref="ClothSheet.Triangles"/> joins them.</summary>
        public static MeshModel ClothGrid(float[] xyz, int nx, int ny)
        {
            var m = new MeshModel();
            for (int k = 0; k + 2 < xyz.Length; k += 3) m.Vertices.Add(new Vec3(xyz[k], xyz[k + 1], xyz[k + 2]));
            for (int i = 0; i + 1 < nx; i++)
                for (int j = 0; j + 1 < ny; j++)
                {
                    int a = i * ny + j, b = (i + 1) * ny + j, c = (i + 1) * ny + j + 1, d = i * ny + j + 1;
                    m.Indices.AddRange(new[] { a, b, c, a, c, d });
                }

            return m;
        }

        /// <summary>A flexible body's pieces (each a box of its size at its pose), as a recording keeps them.</summary>
        public static MeshModel Boxes(IReadOnlyList<(Vec3 Position, Quat Orientation, Vec3 Size)> pieces)
        {
            var m = new MeshModel();
            foreach (var (p, q, size) in pieces)
            {
                int s = m.Vertices.Count;
                for (int c = 0; c < 8; c++)
                    m.Vertices.Add(p + q.Rotate(new Vec3((c & 1) != 0 ? size.X / 2 : -size.X / 2, (c & 2) != 0 ? size.Y / 2 : -size.Y / 2, (c & 4) != 0 ? size.Z / 2 : -size.Z / 2)));
                foreach (var (a, b, c, d) in new[] { (0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5) })
                    m.Indices.AddRange(new[] { s + a, s + b, s + c, s + a, s + c, s + d });
            }

            return m;
        }

        /// <summary>A cloth as its particles stand, joined by its triangles.</summary>
        public static MeshModel Cloth(ClothSheet sheet)
        {
            var m = new MeshModel();
            foreach (var p in sheet.Positions) m.Vertices.Add(p);
            foreach (var (a, b, c) in sheet.Triangles())
            {
                m.Indices.Add(a);
                m.Indices.Add(b);
                m.Indices.Add(c);
            }

            return m;
        }

        /// <summary>A liquid's surface around its particles and its loose drops (small octahedra of <paramref name="dropRadius"/>).</summary>
        public static MeshModel Liquid(LiquidMesh surface, double dropRadius)
        {
            var m = new MeshModel();
            for (int i = 0; i + 2 < surface.Positions.Length; i += 3) m.Vertices.Add(new Vec3(surface.Positions[i], surface.Positions[i + 1], surface.Positions[i + 2]));
            m.Indices.AddRange(surface.Triangles);
            for (int i = 0; i + 2 < surface.Drops.Length; i += 3)
            {
                var c = new Vec3(surface.Drops[i], surface.Drops[i + 1], surface.Drops[i + 2]);
                int s = m.Vertices.Count;
                m.Vertices.Add(c + new Vec3(dropRadius, 0, 0));
                m.Vertices.Add(c + new Vec3(-dropRadius, 0, 0));
                m.Vertices.Add(c + new Vec3(0, dropRadius, 0));
                m.Vertices.Add(c + new Vec3(0, -dropRadius, 0));
                m.Vertices.Add(c + new Vec3(0, 0, dropRadius));
                m.Vertices.Add(c + new Vec3(0, 0, -dropRadius));
                foreach (var (a, b, d) in new[] { (0, 2, 4), (2, 1, 4), (1, 3, 4), (3, 0, 4), (2, 0, 5), (1, 2, 5), (3, 1, 5), (0, 3, 5) })
                {
                    m.Indices.Add(s + a);
                    m.Indices.Add(s + b);
                    m.Indices.Add(s + d);
                }
            }

            return m;
        }

        /// <summary>
        /// A model's mesh as the app places it in its object's frame: centred across, its lowest point on the frame's floor;
        /// <see cref="Placed"/> turns it to where the object is.
        /// </summary>
        public static MeshModel Centred(MeshModel mesh)
        {
            var b = mesh.Bounds;
            var shift = new Vec3(-(b.Min.X + b.Max.X) / 2, -(b.Min.Y + b.Max.Y) / 2, -b.Min.Z);
            var m = new MeshModel();
            foreach (var v in mesh.Vertices) m.Vertices.Add(v + shift);
            m.Indices.AddRange(mesh.Indices);
            return m;
        }

        /// <summary>[yarim-catlak] A crack where it shows on a part: a ribbon as wide as a hundredth of the depth it runs in, a hair off the surface.</summary>
        public static MeshModel Crack(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> lines, double depth)
        {
            double wide = Math.Min(0.003, Math.Max(0.0001, 0.006 * depth)), off = 0.2 * wide;
            var mesh = new MeshModel();
            foreach (var (from, to, way) in lines)
            {
                var along = (to - from).Normalized();
                var across = along.Cross(way) * wide;
                int k = mesh.Vertices.Count;
                foreach (var p in new[] { from - along * wide - across, to + along * wide - across, to + along * wide + across, from - along * wide + across }) mesh.Vertices.Add(p + way * off);
                foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.Indices.Add(k + i);
            }

            return mesh;
        }

        /// <summary>[yarim-catlak] What a crack is drawn with on a part of this colour (0 … 1): dark, on a dark one light.</summary>
        public static (double R, double G, double B) CrackColour((double R, double G, double B) part) =>
            0.299 * part.R + 0.587 * part.G + 0.114 * part.B < 70 / 255.0 ? (0.784, 0.784, 0.784) : (0.078, 0.078, 0.086);

        public static MeshModel Placed(MeshModel local, Vec3 position, Quat orientation)
        {
            var m = new MeshModel();
            foreach (var v in local.Vertices) m.Vertices.Add(position + orientation.Rotate(v));
            m.Indices.AddRange(local.Indices);
            return m;
        }

        /// <summary>How opaque a liquid looks at normal incidence, as the app draws it: clear liquids mostly let the light through.</summary>
        public static double LiquidAlpha(LiquidKind kind) => Math.Max(0.22, Math.Min(0.96, 0.22 + 0.75 * kind.Opacity));

        public static (double R, double G, double B) LiquidColour(LiquidKind kind) =>
            (((kind.Color >> 16) & 255) / 255.0, ((kind.Color >> 8) & 255) / 255.0, (kind.Color & 255) / 255.0);

        private static void Quad(MeshModel m, int a, int b, int c, int d)
        {
            m.Indices.Add(a);
            m.Indices.Add(b);
            m.Indices.Add(c);
            m.Indices.Add(a);
            m.Indices.Add(c);
            m.Indices.Add(d);
        }
    }
}
