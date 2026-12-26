using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[bas-isik] What a face of a part's model is made of, as light takes it.</summary>
    internal sealed class LookMaterial
    {
        /// <summary>Its colour (sRGB, 0..1).</summary>
        public (double R, double G, double B) Colour { get; init; }

        /// <summary>[kanat-model] The object's own colour, material and pattern, on whatever its faces are.</summary>
        public bool Own { get; init; }

        public double Rough { get; init; } = 0.6;
        public double Metal { get; init; }

        /// <summary>The share of the light it lets through (a lens, a clear cover).</summary>
        public double Clear { get; init; }

        /// <summary>What is printed on it, in its colour's place.</summary>
        public PaintedPicture? Picture { get; init; }

        /// <summary>The light it sends out itself, whatever the circuit does (sRGB, 0..1).</summary>
        public (double R, double G, double B) Glow { get; init; }

        private sealed class Lights
        {
            public RealLook.Rgb Colour, Glow;
        }

        private Lights? _linear;

        /// <summary>Its colour and its own light as light adds up (worked out once: three powers each).</summary>
        public (RealLook.Rgb Colour, RealLook.Rgb Glow) Linear
        {
            get
            {
                var l = _linear ??= new Lights { Colour = RealLook.Linear(Colour), Glow = RealLook.Linear(Glow) };
                return (l.Colour, l.Glow);
            }
        }

        /// <summary>The part whose light comes out here (its reference on a board, empty for a part on its own); null where none does.</summary>
        public string? Lens { get; init; }

        /// <summary>The lamp of the part's model it is, by its place in <see cref="PartModel.Lamps"/> (its colour is where the part stands, not in what it is made of); −1 for none.</summary>
        public int Lamp { get; init; } = -1;

        /// <summary>The display whose glass it is (its reference on a board, empty for a part on its own); null for no display. What it shows is where the part stands.</summary>
        public string? Screen { get; init; }

        /// <summary>A display's colour ("white", "yellow-blue"; "blue", "green" before a backlight).</summary>
        public string ScreenStyle { get; init; } = string.Empty;

        /// <summary>
        /// A part model's material in the picture's measure: a highlight of tightness n is a roughness of √(2 / (n + 2)) (Blinn and
        /// Phong's to GGX's), a face without one a matt plastic.
        /// </summary>
        public static LookMaterial Of(Material m) => new LookMaterial
        {
            Colour = Share(m.Colour),
            Rough = RoughOf(m.Shine, m.Tightness),
            Metal = m.Metal ? 1 : 0,
            Clear = m.Clear && m.Picture == null ? 1 - m.Colour.A / 255.0 : 0,
            Picture = m.Picture != null ? PicturePainter.Of(m.Picture) : null,
            Glow = Share(m.Glow)
        };

        public static double RoughOf(double shine, double tightness) => shine > 0 ? Math.Max(0.08, Math.Min(0.95, Math.Sqrt(2 / (tightness + 2)))) : 0.8;

        public static (double R, double G, double B) Share(Color c) => (c.R / 255.0, c.G / 255.0, c.B / 255.0);
    }

    /// <summary>
    /// [bas-isik] A model as rays meet it, in its own frame (metres): its triangles in a tree built once, the corners' normals (a
    /// round face is lit round), where each triangle lies on its picture, and what it is made of. Every place it stands in shares it.
    /// </summary>
    internal sealed class LookMesh
    {
        private readonly int[] _corners;
        private readonly float[] _normals, _places, _fine;
        private readonly short[] _of;

        private LookMesh(MeshModel mesh, float[] normals, float[] places, short[] of, List<LookMaterial> materials, Dictionary<int, (double Area, double Spread)> areas)
        {
            Bvh = new MeshBvh(mesh, fine: true);
            _corners = mesh.Indices.ToArray();
            (_normals, _places, _of, Materials, LensAreas) = (normals, places, of, materials, areas);
            HasOwn = materials.Exists(m => m.Own);
            _fine = new float[_of.Length];
            for (int t = 0; t < _of.Length; t++)
            {
                var face = Materials[_of[t]];
                if (face.Picture == null && face.Screen == null) continue;
                var (wide, high) = face.Picture is { } picture ? (picture.Width, picture.Height) : (1, 1);   // (a display's: by its picture's size when it is there)
                int a = _corners[3 * t], b = _corners[3 * t + 1], c = _corners[3 * t + 2];
                double ux = (_places[2 * b] - _places[2 * a]) * wide, uy = (_places[2 * b + 1] - _places[2 * a + 1]) * high;
                double vx = (_places[2 * c] - _places[2 * a]) * wide, vy = (_places[2 * c + 1] - _places[2 * a + 1]) * high;
                double on = Math.Abs(ux * vy - uy * vx), area = (mesh.Vertices[b] - mesh.Vertices[a]).Cross(mesh.Vertices[c] - mesh.Vertices[a]).Length;
                _fine[t] = area > 1e-18 ? (float)Math.Sqrt(on / area) : 0;
            }
        }

        public MeshBvh Bvh { get; }

        public IReadOnlyList<LookMaterial> Materials { get; }

        /// <summary>Each face light comes out of, by its material's number: its size (m²) and how far it lies round its middle (the mean square, m²: a strip's dice in a row).</summary>
        public IReadOnlyDictionary<int, (double Area, double Spread)> LensAreas { get; }

        /// <summary>[kanat-model] Whether some of it is drawn in its object's own material.</summary>
        public bool HasOwn { get; }

        public int MaterialAt(int triangle) => _of[triangle];

        /// <summary>A display's picture at a hit on its glass, meant over a place <paramref name="wide"/> metres wide.</summary>
        public (double R, double G, double B, double A, double Metal) ShownAt(in RayHit hit, PaintedPicture picture, double wide) =>
            PictureAt(hit, picture, wide * Math.Sqrt((double)picture.Width * picture.Height));

        /// <summary>The surface's own normal at a hit: its corners' normals between them.</summary>
        public Vec3 NormalAt(in RayHit hit)
        {
            int a = 3 * _corners[3 * hit.Triangle], b = 3 * _corners[3 * hit.Triangle + 1], c = 3 * _corners[3 * hit.Triangle + 2];
            double w = 1 - hit.U - hit.V;
            return new Vec3(_normals[a] * w + _normals[b] * hit.U + _normals[c] * hit.V, _normals[a + 1] * w + _normals[b + 1] * hit.U + _normals[c + 1] * hit.V,
                _normals[a + 2] * w + _normals[b + 2] * hit.U + _normals[c + 2] * hit.V);
        }

        /// <summary>The picture at a hit, meant over a place <paramref name="wide"/> metres wide.</summary>
        public (double R, double G, double B, double A, double Metal) PictureAt(in RayHit hit, PaintedPicture picture, double wide)
        {
            int a = 2 * _corners[3 * hit.Triangle], b = 2 * _corners[3 * hit.Triangle + 1], c = 2 * _corners[3 * hit.Triangle + 2];
            double w = 1 - hit.U - hit.V;
            return picture.At(_places[a] * w + _places[b] * hit.U + _places[c] * hit.V, _places[a + 1] * w + _places[b + 1] * hit.U + _places[c + 1] * hit.V, wide * _fine[hit.Triangle]);
        }

        /// <summary>[resim-hizi] The picture about a hit, meant over a sixteenth of it.</summary>
        public RealLook.Rgb MeanAt(in RayHit hit, PaintedPicture picture)
        {
            int a = 2 * _corners[3 * hit.Triangle], b = 2 * _corners[3 * hit.Triangle + 1], c = 2 * _corners[3 * hit.Triangle + 2];
            double w = 1 - hit.U - hit.V;
            var (r, g, bl) = picture.MeanAt(_places[a] * w + _places[b] * hit.U + _places[c] * hit.V, _places[a + 1] * w + _places[b + 1] * hit.U + _places[c + 1] * hit.V);
            return new RealLook.Rgb(r, g, bl);
        }

        /// <summary>A model put together of parts' faces, each where it stands.</summary>
        internal sealed class Builder
        {
            private readonly MeshModel _mesh = new MeshModel();
            private readonly List<float> _normals = new List<float>(), _places = new List<float>();
            private readonly List<short> _of = new List<short>();
            private readonly List<LookMaterial> _materials = new List<LookMaterial>();
            private readonly Dictionary<LookMaterial, short> _numbers = new Dictionary<LookMaterial, short>();
            private readonly Dictionary<Material, LookMaterial> _known = new Dictionary<Material, LookMaterial>();
            private readonly Dictionary<int, (double Area, Vec3 At, double Square)> _areas = new Dictionary<int, (double, Vec3, double)>();

            public bool IsEmpty => _of.Count == 0;

            /// <summary>Adds faces drawn in millimetres, placed by <paramref name="place"/> (millimetres too).</summary>
            public void Add(MeshBuilder faces, LookMaterial material, Matrix3D place)
            {
                short number = NumberOf(material);
                int first = _mesh.Vertices.Count;
                for (int i = 0; i < faces.Positions.Count; i++)
                {
                    var p = place.Transform(faces.Positions[i]);
                    var n = place.Transform(faces.Normals[i]);
                    _mesh.Vertices.Add(new Vec3(p.X, p.Y, p.Z) * 1e-3);
                    double l = n.Length;
                    if (!(l > 1e-12)) l = 1;
                    _normals.Add((float)(n.X / l));
                    _normals.Add((float)(n.Y / l));
                    _normals.Add((float)(n.Z / l));
                    _places.Add((float)faces.TextureCoordinates[i].X);
                    _places.Add((float)faces.TextureCoordinates[i].Y);
                }

                var lit = _areas.TryGetValue(number, out var had) ? had : default;
                for (int k = 0; k + 2 < faces.Indices.Count; k += 3)
                {
                    int a = first + faces.Indices[k], b = first + faces.Indices[k + 1], c = first + faces.Indices[k + 2];
                    _mesh.AddTriangle(a, b, c);
                    _of.Add(number);
                    if (material.Lens == null) continue;
                    double area = (_mesh.Vertices[b] - _mesh.Vertices[a]).Cross(_mesh.Vertices[c] - _mesh.Vertices[a]).Length / 2;
                    var at = (_mesh.Vertices[a] + _mesh.Vertices[b] + _mesh.Vertices[c]) / 3;
                    lit = (lit.Area + area, lit.At + at * area, lit.Square + at.Dot(at) * area);
                }

                if (lit.Area > 0) _areas[number] = lit;
            }

            public void Add(IReadOnlyList<PartFace> faces, Matrix3D place)
            {
                foreach (var f in faces)
                {
                    if (!_known.TryGetValue(f.Material, out var m)) _known[f.Material] = m = LookMaterial.Of(f.Material);
                    Add(f.Mesh, m, place);
                }
            }

            /// <summary>Adds a part's model as it stands still (what turns on it left out unless <paramref name="turned"/> says how far, in degrees); its lens is <paramref name="refDes"/>'s light's.</summary>
            public void Add(PartModel m, Matrix3D place, string refDes, Func<PartMoving, double>? turned = null)
            {
                Add(m.Faces, place);
                if (m.Body != null)
                    Add(m.Body, new LookMaterial { Colour = LookMaterial.Share(m.BodyColor), Rough = LookMaterial.RoughOf(m.BodySpec, 30), Metal = m.BodyMetal ? 1 : 0, Picture = m.BodyPicture != null ? PicturePainter.Of(m.BodyPicture) : null }, place);
                if (m.Screen != null) Add(m.Screen, new LookMaterial { Colour = LookMaterial.Share(m.ScreenOff), Rough = 0.15, Screen = refDes, ScreenStyle = m.ScreenStyle }, place);
                if (m.Lens != null) Add(m.Lens, new LookMaterial { Colour = LookMaterial.Share(m.LensColor), Rough = 0.12, Clear = 1 - m.LensColor.A / 255.0, Lens = refDes }, place);
                for (int i = 0; i < m.Lamps.Count; i++) Add(m.Lamps[i].Mesh, new LookMaterial { Colour = LookMaterial.Share(PartLamp.Off), Rough = 0.18, Lamp = i }, place);
                if (turned == null) return;
                foreach (var t in m.Moving) Add(t.Faces, About(t.Pivot, t.Axis, turned(t)) * place);
            }

            public static Matrix3D About(Point3D pivot, Vector3D axis, double degrees) =>
                Mx.T(-pivot.X, -pivot.Y, -pivot.Z) * Mx.R(axis, degrees) * Mx.T(pivot.X, pivot.Y, pivot.Z);

            private short NumberOf(LookMaterial m)
            {
                if (!_numbers.TryGetValue(m, out short n))
                {
                    _numbers[m] = n = checked((short)_materials.Count);
                    _materials.Add(m);
                }

                return n;
            }

            public LookMesh Build() => new LookMesh(_mesh, _normals.ToArray(), _places.ToArray(), _of.ToArray(), _materials,
                _areas.ToDictionary(a => a.Key, a => (a.Value.Area, Math.Max(0, a.Value.Square / a.Value.Area - (a.Value.At / a.Value.Area).LengthSquared))));
        }
    }

    /// <summary>
    /// [bas-isik] The surfaces a picture draws, by the boxes round them: a ray asks only those it passes, so a world of a hundred
    /// parts costs a ray little more than one of ten.
    /// </summary>
    internal sealed class SurfaceTree
    {
        private struct Node
        {
            public Aabb Box;
            public int Left, Right, Start, Count;   // Left -1: a leaf
        }

        private readonly VisualSurface[] _items;
        private readonly Aabb[] _boxes;
        private Node[] _nodes = Array.Empty<Node>();
        private int _count;

        public SurfaceTree(IReadOnlyList<VisualSurface> surfaces)
        {
            _items = new VisualSurface[surfaces.Count];
            for (int i = 0; i < _items.Length; i++) _items[i] = surfaces[i];
            if (_items.Length > 0) Split(0, _items.Length);
            _boxes = Array.ConvertAll(_items, s => s.Bounds);
        }

        private int Split(int start, int count)
        {
            var box = Aabb.Empty;
            var centres = Aabb.Empty;
            for (int i = start; i < start + count; i++)
            {
                var b = _items[i].Bounds;
                if (b.IsEmpty) continue;
                box = box.Include(b.Min).Include(b.Max);
                centres = centres.Include(b.Center);
            }

            int at = _count++;
            if (at == _nodes.Length) Array.Resize(ref _nodes, Math.Max(16, 2 * at));
            _nodes[at] = new Node { Box = box, Left = -1, Right = -1, Start = start, Count = count };
            var size = centres.Size;
            double most = Math.Max(size.X, Math.Max(size.Y, size.Z));
            if (count <= 2 || !(most > 0)) return at;
            Func<VisualSurface, double> along = size.X >= most ? s => s.Bounds.Center.X : size.Y >= most ? s => s.Bounds.Center.Y : s => s.Bounds.Center.Z;
            Array.Sort(_items, start, count, Comparer<VisualSurface>.Create((a, b) => along(a).CompareTo(along(b))));
            int half = count / 2, left = Split(start, half), right = Split(start + half, count - half);
            (_nodes[at].Left, _nodes[at].Right, _nodes[at].Count) = (left, right, 0);
            return at;
        }

        private static bool Meets(in Aabb box, Vec3 o, double ix, double iy, double iz, double reach, out double near)
        {
            double a = (box.Min.X - o.X) * ix, b = (box.Max.X - o.X) * ix, far = Math.Max(a, b);
            near = Math.Min(a, b);
            (a, b) = ((box.Min.Y - o.Y) * iy, (box.Max.Y - o.Y) * iy);
            near = Math.Max(near, Math.Min(a, b));
            far = Math.Min(far, Math.Max(a, b));
            (a, b) = ((box.Min.Z - o.Z) * iz, (box.Max.Z - o.Z) * iz);
            near = Math.Max(near, Math.Min(a, b));
            far = Math.Min(far, Math.Max(a, b));
            return far >= Math.Max(0, near) - 1e-9 && near <= reach;
        }

        /// <summary>The first surface a ray meets nearer than <paramref name="reach"/>, or null.</summary>
        public VisualSurface? First(Vec3 start, Vec3 dir, double reach, VisualSurface? past, out RayHit hit)
        {
            hit = default;
            if (_count == 0) return null;
            double ix = 1 / (dir.X == 0 ? 1e-300 : dir.X), iy = 1 / (dir.Y == 0 ? 1e-300 : dir.Y), iz = 1 / (dir.Z == 0 ? 1e-300 : dir.Z);
            VisualSurface? first = null;
            int which = -1;
            double limit = reach * (1 + 1e-12);   // (two faces lying in one another: both are asked, whichever's box the ray enters first)
            Span<int> stack = stackalloc int[64];   // (halves of halves: 64 deep is more surfaces than there can be)
            Span<double> from = stackalloc double[64];
            if (!Meets(_nodes[0].Box, start, ix, iy, iz, limit, out from[0])) return null;
            int n = 1;
            stack[0] = 0;
            while (n > 0)
            {
                ref var node = ref _nodes[stack[--n]];
                if (from[n] > limit) continue;
                if (node.Left >= 0)
                {
                    bool left = Meets(_nodes[node.Left].Box, start, ix, iy, iz, limit, out double nearLeft);
                    bool right = Meets(_nodes[node.Right].Box, start, ix, iy, iz, limit, out double nearRight);
                    if (left && right && nearRight < nearLeft)
                    {
                        (stack[n], from[n]) = (node.Left, nearLeft);
                        n++;
                        left = false;
                    }

                    if (right) (stack[n], from[n++]) = (node.Right, nearRight);
                    if (left) (stack[n], from[n++]) = (node.Left, nearLeft);
                    continue;
                }

                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    var s = _items[i];
                    if (ReferenceEquals(s, past) || !Meets(_boxes[i], start, ix, iy, iz, limit, out _)) continue;
                    // (two met at the same place: the one that stands before the other here, whichever was come to first)
                    if (!s.Raycast(start, dir, i < which ? BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(reach) + 1) : reach, out var h)) continue;
                    (first, hit, reach, which) = (s, h, h.Distance, i);
                    limit = reach * (1 + 1e-12);
                }
            }

            return first;
        }
    }
}
