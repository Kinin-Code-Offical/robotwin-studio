using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [surface] The look of a surface finish on a world part: a texture drawn at real size (wood grain, carbon
    /// twill, brushed lines, kraft fibres, 0.2 mm print layers, rust, plywood veneers) tinted with the part's colour,
    /// and the shine of the finish. Textures are projected per triangle on the plane its normal faces most, in
    /// millimetres, so boxes, cylinders, wings and imported models all take them without their own UVs. A part with no
    /// finish of its own shows its material's surface (wood grain on wood, print layers on PLA, brushed aluminium):
    /// the look only, its emissivity stays its material's.
    /// </summary>
    internal static class SurfaceLook
    {
        private static readonly Dictionary<string, BitmapSource> Tiles = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);

        /// <summary>Pixels along a texture tile's side.</summary>
        private const int TilePixels = 512;

        /// <summary>Real size of one texture tile (m) for a finish.</summary>
        private static double TileSize(string id) => SurfacePattern.TileSize(id);

        /// <summary>Specular intensity (0–1) and power of a finish.</summary>
        public static (double Intensity, double Power) Shine(string id) => id switch
        {
            "mat-boya" => (0.03, 10),
            "parlak-boya" => (0.6, 70),
            "parlatilmis" => (0.95, 110),
            "fircalanmis" => (0.5, 25),
            "eloksal" => (0.35, 35),
            "oksitli" => (0.05, 10),
            "ahsap" or "kontrplak-kenar" => (0.08, 15),
            "karbon" => (0.55, 60),
            "kraft" => (0.03, 8),
            "kaucuk" => (0.02, 6),
            "baski" or "baski-ust" => (0.18, 25),
            _ => (0.12, 40)
        };

        /// <summary>[pbr] A finish as measured: its roughness, metalness and relief (the core's table: the headless camera reads the same).</summary>
        public static (double Roughness, double Metallic, double Relief, double Spread) Physical(string id) => SurfacePattern.Physical(id);

        private static readonly Dictionary<string, BitmapSource> Reliefs = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);

        /// <summary>
        /// [pbr] The finish's relief as a normal map, from its own pattern: the tile's lightness (on white) is its height,
        /// so a print's dark layer lines are grooves, a brush's streaks scratches, wood's late rings ridges. rgb: the
        /// surface's tilt (tangent space, +v down the picture), a: the height. Null for a finish without a picture.
        /// </summary>
        public static BitmapSource? Relief(string id)
        {
            lock (Reliefs)
            {
                if (Reliefs.TryGetValue(id, out var cached)) return cached;
            }

            var tile = Tile(id, Colors.White);
            if (tile == null) return null;
            int w = tile.PixelWidth, h = tile.PixelHeight;
            var src = new byte[w * h * 4];
            tile.CopyPixels(src, w * 4, 0);
            var height = new double[w * h];
            double lo = double.MaxValue, hi = double.MinValue;
            for (int i = 0; i < w * h; i++)
            {
                height[i] = (0.0722 * src[i * 4] + 0.7152 * src[i * 4 + 1] + 0.2126 * src[i * 4 + 2]) / 255;
                lo = Math.Min(lo, height[i]);
                hi = Math.Max(hi, height[i]);
            }

            double span = Math.Max(hi - lo, 1e-6);
            var px = new byte[w * h * 4];
            // the steepest slope of the pattern tilts the light by about 45° at a relief of 1
            const double k = 6;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double H(int xx, int yy) => (height[((yy + h) % h) * w + (xx + w) % w] - lo) / span;
                double dx = (H(x + 1, y) - H(x - 1, y)) * k, dy = (H(x, y + 1) - H(x, y - 1)) * k;
                double nx = -dx, ny = -dy, len = Math.Sqrt(nx * nx + ny * ny + 1);
                int o = (y * w + x) * 4;
                px[o] = (byte)Math.Round((1 / len * 0.5 + 0.5) * 255);
                px[o + 1] = (byte)Math.Round((ny / len * 0.5 + 0.5) * 255);
                px[o + 2] = (byte)Math.Round((nx / len * 0.5 + 0.5) * 255);
                px[o + 3] = (byte)Math.Round(H(x, y) * 255);
            }

            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            bmp.Freeze();
            lock (Reliefs) Reliefs[id] = bmp;
            return bmp;
        }

        /// <summary>The surface a material shows when the part has no finish of its own ("" for a plain one).</summary>
        public static string ByMaterial(string? material) => SurfacePattern.ByMaterial(material);

        internal static Color Shade(Color c, double k) =>
            Color.FromArgb(c.A, (byte)Math.Max(0, Math.Min(255, c.R * k)), (byte)Math.Max(0, Math.Min(255, c.G * k)), (byte)Math.Max(0, Math.Min(255, c.B * k)));

        internal static Color Mix(Color a, Color b, double t) =>
            Color.FromArgb(a.A, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        // ------------------------------------------------------------------ the core's noise (Sandbox/SurfacePattern.cs)

        internal static double Hash(int x, int y, int seed) => SurfacePattern.Hash(x, y, seed);

        internal static double Noise(double x, double y, int px, int py, int seed) => SurfacePattern.Noise(x, y, px, py, seed);

        internal static double Fbm(double u, double v, int cx, int cy, int seed, int octaves = 4) => SurfacePattern.Fbm(u, v, cx, cy, seed, octaves);

        /// <summary>The finish's texture tile tinted with <paramref name="c"/> (null for a plain finish).</summary>
        public static BitmapSource? Tile(string id, Color c)
        {
            if (!SurfacePattern.Has(id)) return null;
            string key = id + "|" + c;
            lock (Tiles)
            {
                if (Tiles.TryGetValue(key, out var cached)) return cached;
            }

            const int n = TilePixels;
            var px = new byte[n * n * 4];
            var own = (c.R / 255.0, c.G / 255.0, c.B / 255.0);
            System.Threading.Tasks.Parallel.For(0, n, y =>
            {
                double v = (y + 0.5) / n;
                for (int x = 0; x < n; x++)
                {
                    var (r, g, b) = SurfacePattern.Colour(id, (x + 0.5) / n, v, own);
                    int o = (y * n + x) * 4;
                    px[o] = (byte)Math.Round(b * 255);
                    px[o + 1] = (byte)Math.Round(g * 255);
                    px[o + 2] = (byte)Math.Round(r * 255);
                    px[o + 3] = 255;
                }
            });

            var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4);
            bmp.Freeze();
            lock (Tiles) Tiles[key] = bmp;
            return bmp;
        }

        /// <summary>
        /// Gives the parts of <paramref name="model"/> drawn in the main colour <paramref name="c"/> the finish of
        /// <paramref name="o"/>: texture at real size and the finish's shine, keeping the per-instance heat glow.
        /// </summary>
        public static void Apply(Model3DGroup model, WorldObject o, Color c, EmissiveMaterial? heat)
        {
            // the faces a part's own Z faces (top and bottom) and its sides can differ (plywood's veneers, a print's layers)
            var (top, side) = SurfacePattern.Faces(o);
            if (side.Length == 0) return;
            Walk(model, c, Look(top, c, heat), Look(side, c, heat));
        }

        /// <summary>
        /// [kanat-model] The finish of <paramref name="o"/> for the pieces it is drawn by: a piece's faces come back with their
        /// material, its pattern where <paramref name="o"/>'s own would be at the piece's place; null for a plain colour.
        /// </summary>
        public static Func<MeshGeometry3D, Vector3D, List<GeometryModel3D>>? Finish(WorldObject o, Color c, EmissiveMaterial? heat)
        {
            var (top, side) = SurfacePattern.Faces(o);
            if (side.Length == 0) return null;
            var (up, around) = (Look(top, c, heat), Look(side, c, heat));
            return (mesh, place) =>
            {
                var (faces, edges) = Project(mesh, up.Tile, around.Tile, place);
                var made = new List<GeometryModel3D>(2);
                if (faces != null) made.Add(new GeometryModel3D(faces, up.Make()));
                if (edges != null) made.Add(new GeometryModel3D(edges, around.Make()));
                return made;
            };
        }

        /// <summary>A finish's material and its tile size (0 without a texture).</summary>
        private static (Func<Material> Make, double Tile) Look(string id, Color c, EmissiveMaterial? heat)
        {
            var tile = Tile(id, c);
            var (spec, power) = Shine(id);
            Color shown = id switch
            {
                "eloksal" => Shade(c, 0.55),
                "parlatilmis" => Mix(c, Colors.White, 0.25),
                "kaucuk" => Mix(c, Color.FromRgb(0x22, 0x22, 0x24), 0.7),
                _ => c
            };

            var physical = Physical(id);
            Material made = null!;
            Material Make()
            {
                if (made != null) return made;
                var g = new MaterialGroup();
                if (tile != null)
                {
                    var ib = new ImageBrush(tile) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
                    RenderOptions.SetBitmapScalingMode(ib, BitmapScalingMode.HighQuality);
                    ib.Freeze();
                    var picture = new DiffuseMaterial(ib);
                    if (physical.Relief > 0)
                    {
                        // [pbr] the pattern's relief, mapped as the picture is
                        Render.Pbr.SetRelief(picture, Relief(id));
                        Render.Pbr.SetReliefAmount(picture, new Point(physical.Relief, physical.Spread));
                    }

                    g.Children.Add(picture);
                }
                else g.Children.Add(new DiffuseMaterial(new SolidColorBrush(shown)));

                if (physical.Roughness > 0)
                {
                    // [pbr] the finish's measured roughness and metalness, not read off the highlight
                    Render.Pbr.SetRoughness(g, physical.Roughness);
                    Render.Pbr.SetMetallic(g, physical.Metallic);
                }

                if (heat != null) g.Children.Add(heat);
                if (spec > 0) g.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb((byte)(spec * 255), 255, 255, 255)), power));
                made = g;
                return g;
            }

            return (Make, tile != null ? TileSize(id) : 0);
        }

        private static void Walk(Model3DGroup group, Color c, (Func<Material> Make, double Tile) top, (Func<Material> Make, double Tile) side)
        {
            for (int i = 0; i < group.Children.Count; i++)
            {
                switch (group.Children[i])
                {
                    case Model3DGroup sub when !sub.IsFrozen:
                        Walk(sub, c, top, side);
                        break;
                    case GeometryModel3D gm when !gm.IsFrozen && MainColour(gm.Material) is { } col && Near(col, c) && gm.Geometry is MeshGeometry3D mesh:
                        var (up, around) = Project(mesh, top.Tile, side.Tile);
                        if (up == null || around == null)
                        {
                            // one kind of face only
                            bool isTop = around == null;
                            gm.Geometry = isTop ? up! : around!;
                            gm.Material = isTop ? top.Make() : side.Make();
                            if (gm.BackMaterial != null) gm.BackMaterial = gm.Material;
                            break;
                        }

                        gm.Geometry = up;
                        gm.Material = top.Make();
                        var edges = new GeometryModel3D(around, side.Make()) { Transform = gm.Transform };
                        if (gm.BackMaterial != null)
                        {
                            gm.BackMaterial = gm.Material;
                            edges.BackMaterial = edges.Material;
                        }

                        group.Children.Insert(++i, edges);
                        break;
                }
            }
        }

        private static Color? MainColour(Material? m)
        {
            switch (m)
            {
                case DiffuseMaterial d when d.Brush is SolidColorBrush b: return b.Color;
                case MaterialGroup g:
                    foreach (var x in g.Children)
                        if (MainColour(x) is { } c) return c;
                    return null;
                default: return null;
            }
        }

        private static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) <= 2 && Math.Abs(a.G - b.G) <= 2 && Math.Abs(a.B - b.B) <= 2;

        /// <summary>
        /// Unshared copies of a mesh with UVs on the plane each triangle faces most, one unit per tile (m): the
        /// triangles facing the part's own Z (top, bottom) and the others (sides), each null when there are none.
        /// </summary>
        private static (MeshGeometry3D? Up, MeshGeometry3D? Around) Project(MeshGeometry3D src, double topTile, double sideTile, Vector3D place = default)
        {
            MeshGeometry3D? up = null, around = null;
            var pos = src.Positions;
            var idx = src.TriangleIndices;
            int count = idx.Count > 0 ? idx.Count : pos.Count;
            bool hasNormals = src.Normals.Count == pos.Count;
            for (int t = 0; t + 2 < count; t += 3)
            {
                int i0 = idx.Count > 0 ? idx[t] : t, i1 = idx.Count > 0 ? idx[t + 1] : t + 1, i2 = idx.Count > 0 ? idx[t + 2] : t + 2;
                var a = pos[i0];
                var b = pos[i1];
                var d = pos[i2];
                var n = Vector3D.CrossProduct(b - a, d - a);
                double ax = Math.Abs(n.X), ay = Math.Abs(n.Y), az = Math.Abs(n.Z);
                bool facesZ = az >= ax && az >= ay;
                var m = facesZ ? up ??= new MeshGeometry3D() : around ??= new MeshGeometry3D();
                double tile = facesZ ? topTile : sideTile;
                Point Uv(Point3D p) => tile <= 0 ? new Point(0, 0) : ax >= ay && ax >= az ? new Point(p.Y / tile, p.Z / tile) : ay >= az ? new Point(p.X / tile, p.Z / tile) : new Point(p.X / tile, p.Y / tile);
                foreach (int k in new[] { i0, i1, i2 })
                {
                    m.Positions.Add(pos[k]);
                    if (hasNormals) m.Normals.Add(src.Normals[k]);
                    m.TextureCoordinates.Add(Uv(pos[k] + place));
                    m.TriangleIndices.Add(m.Positions.Count - 1);
                }
            }

            up?.Freeze();
            around?.Freeze();
            return (up, around);
        }
    }
}
