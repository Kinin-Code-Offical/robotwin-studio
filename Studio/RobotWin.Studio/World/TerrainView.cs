using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.World
{
    // [terrain] Chunked, level-of-detail terrain mesh with baked (blended) layer textures.

    /// <summary>
    /// Renders a <see cref="TerrainMap"/> as chunks of 32×32 cells. Each chunk picks a level of
    /// detail (every 1st, 2nd, 4th or 8th vertex) from its distance to the camera and has skirts
    /// that hide the cracks between levels. Its texture is baked from the layer weights (with noisy
    /// borders) into a small bitmap. Only chunks whose vertices changed, or whose level changes, are
    /// rebuilt; meshes and bitmaps are frozen otherwise, so an idle terrain costs nothing per frame.
    /// </summary>
    public sealed class TerrainView
    {
        /// <summary>[dunya-duzenleme] Cells a chunk spans: 32, or 64 on a ground of more than 1025 × 1025 points (up to 2049 × 2049) so the
        /// chunks stay a few hundred models.</summary>
        public int ChunkCells { get; }

        private sealed class Chunk
        {
            public int C0, R0, C1, R1;
            public GeometryModel3D Model = null!;

            /// <summary>The ground's body under the surface: the outer sides and the bottom, earth-coloured.</summary>
            public GeometryModel3D Soil = null!;
            public int Lod = -1;
            public bool GeometryDirty = true, TextureDirty = true;

            /// <summary>[dunya-duzenleme] The size its texture is baked at (pixels a side), by its distance from the camera.</summary>
            public int TexSize;
            public double Cx, Cy;
        }

        private readonly Chunk[] _chunks;
        private readonly int _nx, _ny;
        private readonly Model3DGroup _group = new Model3DGroup();

        /// <summary>Every chunk as one model: the game view and the camera sensors show the same ground.</summary>
        public Model3D Model => _group;
        private Point3D _lastCamera = new Point3D(double.NaN, 0, 0);
        private bool _anyDirty = true;

        public TerrainView(TerrainMap map, int textureSize = 128)
        {
            Map = map;
            TextureSize = textureSize;
            ChunkCells = (long)map.Columns * map.Rows > 1025L * 1025 ? 64 : 32;
            _nx = (map.Columns - 2) / ChunkCells + 1;
            _ny = (map.Rows - 2) / ChunkCells + 1;
            _chunks = new Chunk[_nx * _ny];
            for (int j = 0; j < _ny; j++)
            for (int i = 0; i < _nx; i++)
            {
                var c = new Chunk
                {
                    C0 = i * ChunkCells, R0 = j * ChunkCells,
                    C1 = Math.Min(map.Columns - 1, (i + 1) * ChunkCells), R1 = Math.Min(map.Rows - 1, (j + 1) * ChunkCells)
                };
                c.Cx = map.VertexX((c.C0 + c.C1) / 2);
                c.Cy = map.VertexY((c.R0 + c.R1) / 2);
                c.Model = new GeometryModel3D();
                c.Soil = new GeometryModel3D { Material = SoilMaterial };
                _chunks[j * _nx + i] = c;
                _group.Children.Add(c.Model);
                _group.Children.Add(c.Soil);
            }

            Visual = new ModelVisual3D { Content = _group };
            map.Changed += OnChanged;
        }

        public TerrainMap Map { get; }
        public ModelVisual3D Visual { get; }
        public int TextureSize { get; }
        public int ChunkCount => _chunks.Length;

        /// <summary>Triangles currently drawn (diagnostics).</summary>
        public int Triangles { get; private set; }

        public void Detach() => Map.Changed -= OnChanged;

        /// <summary>The ground's body is earth: the compacted-soil layer's colour, flat.</summary>
        private static readonly Material SoilMaterial = MakeSoil();

        private static Material MakeSoil()
        {
            uint argb = TerrainLayers.All[TerrainLayers.IndexOf("dirt")].ColorArgb;
            var m = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)));
            m.Freeze();
            return m;
        }

        /// <summary>
        /// The depth of the ground's bottom: under the lowest point by two cells. It only goes down (a pit dug to within a
        /// cell of it takes every chunk's bottom down with it, once, with room for more); a bottom per chunk at its own
        /// depth left steps under it.
        /// </summary>
        private double _bottom = double.NaN;

        /// <summary>[dunya-duzenleme] The height of the ground's body's bottom (its sides go down to it).</summary>
        public double Bottom => double.IsNaN(_bottom) ? Map.HeightRange.Min - 2 * Math.Max(0.025, Map.CellSize) : _bottom;

        private bool LowerBottom()
        {
            var (lo, _) = Map.HeightRange;
            double margin = Math.Max(0.025, Map.CellSize);
            if (!double.IsNaN(_bottom) && lo - margin >= _bottom) return false;
            _bottom = lo - 2 * margin;
            return true;
        }

        private void OnChanged(TerrainChange ch)
        {
            // A vertex on a chunk border belongs to both neighbours.
            int i0 = Math.Max(0, (ch.C0 - 1) / ChunkCells), i1 = Math.Min(_nx - 1, ch.C1 / ChunkCells);
            int j0 = Math.Max(0, (ch.R0 - 1) / ChunkCells), j1 = Math.Min(_ny - 1, ch.R1 / ChunkCells);
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                var c = _chunks[j * _nx + i];
                if (c.C1 < ch.C0 || c.C0 > ch.C1 || c.R1 < ch.R0 || c.R0 > ch.R1) continue;
                if (ch.Heights) c.GeometryDirty = true;
                if (ch.Paint) c.TextureDirty = true;
                _anyDirty = true;
            }
        }

        /// <summary>
        /// Per frame: re-picks levels of detail when the camera moved and rebuilds dirty chunks within
        /// <paramref name="budgetMs"/> (nearest first). Returns true when something was rebuilt.
        /// </summary>
        public bool Update(Point3D camera, double budgetMs = 6)
        {
            bool moved = double.IsNaN(_lastCamera.X) || (camera - _lastCamera).Length > Map.CellSize * ChunkCells * 0.25;
            if (!moved && !_anyDirty) return false;
            if (moved)
            {
                _lastCamera = camera;
                foreach (var c in _chunks)
                {
                    int lod = LodFor(c, camera);
                    if (lod != c.Lod)
                    {
                        c.Lod = lod;
                        c.GeometryDirty = true;
                        _anyDirty = true;
                    }

                    int tex = TexFor(c, camera);
                    if (tex != c.TexSize)
                    {
                        c.TexSize = tex;
                        c.TextureDirty = true;
                        _anyDirty = true;
                    }
                }
            }

            if (!_anyDirty) return false;
            if (LowerBottom())
                foreach (var c in _chunks)
                    c.GeometryDirty = true;
            var order = new List<Chunk>();
            foreach (var c in _chunks)
                if (c.GeometryDirty || c.TextureDirty)
                    order.Add(c);
            order.Sort((a, b) => Dist2(a, camera).CompareTo(Dist2(b, camera)));
            var sw = Stopwatch.StartNew();
            int done = 0;
            foreach (var c in order)
            {
                if (done > 0 && sw.Elapsed.TotalMilliseconds > budgetMs) break;
                if (c.Lod < 0) c.Lod = LodFor(c, camera);
                if (c.GeometryDirty)
                {
                    (c.Model.Geometry, c.Soil.Geometry) = BuildMesh(c);
                    c.GeometryDirty = false;
                }

                if (c.TextureDirty)
                {
                    c.Model.Material = new DiffuseMaterial(new ImageBrush(Bake(c)) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) });
                    c.Model.Material.Freeze();
                    c.TextureDirty = false;
                }

                done++;
            }

            _anyDirty = false;
            foreach (var c in _chunks)
                if (c.GeometryDirty || c.TextureDirty)
                    _anyDirty = true;
            int tris = 0;
            foreach (var c in _chunks)
                if (c.Model.Geometry is MeshGeometry3D g)
                    tris += g.TriangleIndices.Count / 3;
            Triangles = tris;
            return done > 0;
        }

        /// <summary>Builds everything now (snapshots, first show).</summary>
        public void BuildAll(Point3D camera) => Update(camera, double.PositiveInfinity);

        /// <summary>
        /// [dunya-duzenleme] A chunk's texture size: about 3 mm a pixel close to the camera (grass blades and gravel stones as
        /// they are drawn in the layer's texture), fewer pixels with distance, 64 to 1024 a side. Every chunk had 128: a 1.28 m
        /// chunk at 1 cm a pixel, its texture's 2 mm detail picked by nearest pixel, read as blur and mud.
        /// </summary>
        private int TexFor(Chunk c, Point3D camera)
        {
            double side = Map.CellSize * ChunkCells;
            double dist = Math.Sqrt(Dist2(c, camera));
            double perMetre = 333 * Math.Max(1.0 / 32, Math.Min(1, side * 1.5 / Math.Max(1e-6, dist)));
            int want = (int)Math.Min(1024, Math.Max(64, side * perMetre));
            int size = 64;
            while (size < want && size < 1024) size *= 2;
            return Math.Min(TextureSize <= 64 ? 256 : 1024, size);   // the low 3D quality keeps 256 at most
        }

        private double Dist2(Chunk c, Point3D cam)
        {
            double h = Map.Height(c.Cx, c.Cy);
            return (c.Cx - cam.X) * (c.Cx - cam.X) + (c.Cy - cam.Y) * (c.Cy - cam.Y) + (h - cam.Z) * (h - cam.Z);
        }

        private int LodFor(Chunk c, Point3D cam)
        {
            // Small terrains are cheap at full detail.
            if ((long)Map.Columns * Map.Rows <= 129 * 129) return 0;
            double size = Map.CellSize * ChunkCells;
            double d = Math.Sqrt(Dist2(c, cam));
            if (d < 1.6 * size) return 0;
            if (d < 3.2 * size) return 1;
            if (d < 6.4 * size) return 2;
            if (d < 12.8 * size || ChunkCells < 64) return 3;
            return 4;
        }

        // ================================================================== geometry

        private (MeshGeometry3D Surface, MeshGeometry3D Soil) BuildMesh(Chunk c)
        {
            int step = 1 << c.Lod;
            var cols = new List<int>();
            for (int x = c.C0; x < c.C1; x += step) cols.Add(x);
            cols.Add(c.C1);
            var rows = new List<int>();
            for (int y = c.R0; y < c.R1; y += step) rows.Add(y);
            rows.Add(c.R1);
            int nc = cols.Count, nr = rows.Count;
            int capacity = nc * nr + 2 * (nc + nr) * 2;
            var pos = new Point3DCollection(capacity);
            var nrm = new Vector3DCollection(capacity);
            var uv = new PointCollection(capacity);
            var idx = new Int32Collection((nc - 1) * (nr - 1) * 6 + (nc + nr) * 12);
            double x0 = Map.VertexX(c.C0), y0 = Map.VertexY(c.R0), w = Map.VertexX(c.C1) - x0, d = Map.VertexY(c.R1) - y0;
            for (int j = 0; j < nr; j++)
            for (int i = 0; i < nc; i++)
            {
                int vc = cols[i], vr = rows[j];
                double x = Map.VertexX(vc), y = Map.VertexY(vr);
                pos.Add(new Point3D(x, y, Map.VertexHeight(vc, vr)));   // [e-toprak] with the run's ruts, pits and heaps
                var n = Map.VertexNormal(vc, vr);
                nrm.Add(new Vector3D(n.X, n.Y, n.Z));
                uv.Add(new Point((x - x0) / w, 1 - (y - y0) / d));
            }

            for (int j = 0; j + 1 < nr; j++)
            for (int i = 0; i + 1 < nc; i++)
            {
                int a = j * nc + i, b = a + 1, e = a + nc, f = e + 1;
                // Split along the diagonal that follows the surface better.
                double ha = pos[a].Z, hb = pos[b].Z, he = pos[e].Z, hf = pos[f].Z;
                if (Math.Abs(ha - hf) <= Math.Abs(hb - he))
                {
                    idx.Add(a); idx.Add(b); idx.Add(f);
                    idx.Add(a); idx.Add(f); idx.Add(e);
                }
                else
                {
                    idx.Add(a); idx.Add(b); idx.Add(e);
                    idx.Add(b); idx.Add(f); idx.Add(e);
                }
            }

            // Skirts: short between chunks (they hide the cracks between levels of detail), kept inside the ground's body;
            // at the terrain's outer edge the body's earth-coloured side down to its bottom. Seen from under the ground the
            // surface (one-sided) showed nothing and the skirts stood as a grid of green walls; the bottom closes it.
            double bottom = double.IsNaN(_bottom) ? Map.HeightRange.Min - 2 * Math.Max(0.025, Map.CellSize) : _bottom;
            double inner = 0.01 + step * Map.CellSize * 0.6;
            var soilPos = new Point3DCollection();
            var soilNrm = new Vector3DCollection();
            var soilIdx = new Int32Collection();
            void Skirt(int[] ring, bool outer, bool flip, Vector3D outward)
            {
                var (sp, sn, si) = outer ? (soilPos, soilNrm, soilIdx) : (pos, nrm, idx);
                int start = sp.Count, top0 = start;
                if (outer)
                {
                    foreach (int k in ring)
                    {
                        sp.Add(pos[k]);
                        sn.Add(outward);
                    }

                    start = sp.Count;
                }

                foreach (int k in ring)
                {
                    var p = pos[k];
                    sp.Add(new Point3D(p.X, p.Y, outer ? bottom : Math.Max(p.Z - inner, bottom + 0.001)));
                    sn.Add(outer ? outward : nrm[k]);
                    if (!outer) uv.Add(uv[k]);
                }

                for (int s = 0; s + 1 < ring.Length; s++)
                {
                    int a = outer ? top0 + s : ring[s], b = outer ? top0 + s + 1 : ring[s + 1], a2 = start + s, b2 = start + s + 1;
                    if (!flip)
                    {
                        si.Add(a); si.Add(a2); si.Add(b);
                        si.Add(b); si.Add(a2); si.Add(b2);
                    }
                    else
                    {
                        si.Add(a); si.Add(b); si.Add(a2);
                        si.Add(b); si.Add(b2); si.Add(a2);
                    }
                }
            }

            var near = new int[nc];
            var far = new int[nc];
            for (int i = 0; i < nc; i++)
            {
                near[i] = i;
                far[i] = (nr - 1) * nc + i;
            }

            var left = new int[nr];
            var right = new int[nr];
            for (int j = 0; j < nr; j++)
            {
                left[j] = j * nc;
                right[j] = j * nc + nc - 1;
            }

            // Winding so every skirt faces outwards of its chunk.
            Skirt(near, c.R0 == 0, false, new Vector3D(0, -1, 0));
            Skirt(far, c.R1 == Map.Rows - 1, true, new Vector3D(0, 1, 0));
            Skirt(left, c.C0 == 0, true, new Vector3D(-1, 0, 0));
            Skirt(right, c.C1 == Map.Columns - 1, false, new Vector3D(1, 0, 0));

            // the chunk's share of the bottom, facing down
            int q = soilPos.Count;
            double xa = Map.VertexX(c.C0), xb = Map.VertexX(c.C1), ya = Map.VertexY(c.R0), yb = Map.VertexY(c.R1);
            foreach (var (x, y) in new[] { (xa, ya), (xb, ya), (xb, yb), (xa, yb) })
            {
                soilPos.Add(new Point3D(x, y, bottom));
                soilNrm.Add(new Vector3D(0, 0, -1));
            }

            soilIdx.Add(q); soilIdx.Add(q + 2); soilIdx.Add(q + 1);
            soilIdx.Add(q); soilIdx.Add(q + 3); soilIdx.Add(q + 2);

            var mesh = new MeshGeometry3D { Positions = pos, Normals = nrm, TextureCoordinates = uv, TriangleIndices = idx };
            mesh.Freeze();
            var soil = new MeshGeometry3D { Positions = soilPos, Normals = soilNrm, TriangleIndices = soilIdx };
            soil.Freeze();
            return (mesh, soil);
        }

        // ================================================================== texture baking

        private BitmapSource Bake(Chunk c)
        {
            int t = c.TexSize > 0 ? c.TexSize : TextureSize;
            var px = new uint[t * t];
            double x0 = Map.VertexX(c.C0), y1 = Map.VertexY(c.R1), w = Map.VertexX(c.C1) - x0, d = y1 - Map.VertexY(c.R0);

            // Layers present in this chunk.
            var layers = new List<int>();
            foreach (int l in Map.ActiveLayers)
            {
                var wl = Map.LayerWeights(l)!;
                bool any = false;
                for (int r = c.R0; r <= c.R1 && !any; r++)
                for (int col = c.C0; col <= c.C1 && !any; col++)
                    any = wl[Map.Index(col, r)] != 0;
                if (any) layers.Add(l);
            }

            if (layers.Count == 0 && Map.ActiveLayers.Count > 0) layers.Add(Map.ActiveLayers[0]);
            var tex = new uint[layers.Count][];
            var tile = new double[layers.Count];
            var arrays = new byte[layers.Count][];
            for (int k = 0; k < layers.Count; k++)
            {
                tex[k] = TerrainTextures.Get(layers[k]);
                tile[k] = TerrainTextures.TileMeters(TerrainLayers.Get(layers[k]));
                arrays[k] = Map.LayerWeights(layers[k])!;
            }

            int size = TerrainTextures.Size;
            var run = Map.Run;
            var kinds = new TerrainLayer[layers.Count];
            for (int k = 0; k < layers.Count; k++) kinds[k] = TerrainLayers.Get(layers[k]);
            System.Threading.Tasks.Parallel.For(0, t, j =>
            {
                var wgt = new double[layers.Count];
                var col3 = new (double R, double G, double B)[layers.Count];
                double y = y1 - (j + 0.5) / t * d;
                for (int i = 0; i < t; i++)
                {
                    double x = x0 + (i + 0.5) / t * w;
                    double macro = 0.93 + 0.14 * TerrainTextures.BreakupAt(x * 0.37, y * 0.37, 3);
                    double rr = 0, gg = 0, bb = 0;
                    double moisture = run != null ? run.MoistureAt(x, y) : 0;
                    if (layers.Count == 1)
                    {
                        (rr, gg, bb) = Detail(tex[0], x, y, tile[0], size, layers[0]);
                        if (run != null)
                        {
                            double s = WetShade(kinds[0], moisture);
                            rr *= s;
                            gg *= s;
                            bb *= s;
                        }
                    }
                    else
                    {
                        // the weights read a little off the pixel, by a fine noise (up to a cell): a border follows the
                        // noise, not the grid the weights are painted on (sharpened, a grid's diagonal showed as steps)
                        double warp = Map.CellSize * 0.9;
                        double wx = x + warp * (TerrainTextures.SmoothBreakupAt(x * 3.1, y * 3.1, 1) * 2 - 1);
                        double wy = y + warp * (TerrainTextures.SmoothBreakupAt(x * 3.1 + 7.7, y * 3.1 - 4.2, 2) * 2 - 1);
                        double u = (wx - Map.OriginX) / Map.CellSize, v = (wy - Map.OriginY) / Map.CellSize;
                        double sum = 0;
                        for (int k = 0; k < layers.Count; k++)
                        {
                            // a one-cell tent around the point: a layer painted cell by cell (a road's edge, 0 or 1) meets the
                            // next with a rounded border rather than the corners of the cells it was painted on
                            var a = arrays[k];
                            double wv = (Bilinear(a, u - 0.5, v - 0.5) + Bilinear(a, u + 0.5, v - 0.5) + Bilinear(a, u - 0.5, v + 0.5) + Bilinear(a, u + 0.5, v + 0.5)) / (4 * 255.0);
                            if (wv <= 0.002)
                            {
                                wgt[k] = 0;
                                continue;
                            }

                            col3[k] = Detail(tex[k], x, y, tile[k], size, layers[k]);
                            if (run != null)
                            {
                                double s = WetShade(kinds[k], moisture);
                                col3[k] = (col3[k].R * s, col3[k].G * s, col3[k].B * s);
                            }
                            if (wv < 0.998)
                            {
                                // where layers meet the lighter parts of each (a stone, a gravel grain) come through first:
                                // a crisp, natural border instead of two textures faded into one another
                                double luma = (col3[k].R + col3[k].G + col3[k].B) / 765.0;
                                double grain = 0.45 + 1.1 * TerrainTextures.SmoothBreakupAt(x * 2.3, y * 2.3, layers[k]);
                                wv = wv * (0.35 + luma) * grain;
                                wv *= wv;
                            }

                            wgt[k] = wv;
                            sum += wv;
                        }

                        if (sum <= 1e-12)
                        {
                            (rr, gg, bb) = Detail(tex[0], x, y, tile[0], size, layers[0]);
                        }
                        else
                        {
                            for (int k = 0; k < layers.Count; k++)
                            {
                                double f = wgt[k] / sum;
                                if (f <= 0.002) continue;
                                rr += f * col3[k].R;
                                gg += f * col3[k].G;
                                bb += f * col3[k].B;
                            }
                        }
                    }

                    px[j * t + i] = 0xFF000000u | (uint)Clamp(rr * macro) << 16 | (uint)Clamp(gg * macro) << 8 | Clamp(bb * macro);
                }
            });

            var bmp = BitmapSource.Create(t, t, 96, 96, PixelFormats.Bgr32, null, px, t * 4);
            bmp.Freeze();
            return bmp;
        }

        private static uint Clamp(double v) => v <= 0 ? 0u : v >= 255 ? 255u : (uint)v;

        /// <summary>
        /// [e-toprak] Water darkens soil: its reflectance falls with its saturation (1 − 0.45·S), drawn against the layer's own
        /// moisture, so a layer as painted looks as its texture and only what the run wetted or dried changes.
        /// </summary>
        private static double WetShade(TerrainLayer layer, double moisture)
        {
            // [dunya-duzenleme] each layer by its own wetness, blended as the layers are: the nearest vertex's layer alone
            // made the shade jump a cell wide where two layers met (light steps along a road's edge)
            if (layer.Soil == null) return 1;   // rock, asphalt, tiles: water does not soak in
            double s = layer.Saturation(moisture), s0 = layer.Saturation(layer.Moisture);
            return (1 - 0.45 * s) / (1 - 0.45 * s0);
        }

        /// <summary>A layer's weight (0…255) at grid point (u, v), bilinear, clamped to the grid.</summary>
        private double Bilinear(byte[] a, double u, double v)
        {
            int col = Math.Max(0, Math.Min(Map.Columns - 2, (int)Math.Floor(u)));
            int r = Math.Max(0, Math.Min(Map.Rows - 2, (int)Math.Floor(v)));
            double fx = Math.Max(0, Math.Min(1, u - col)), fy = Math.Max(0, Math.Min(1, v - r));
            int i00 = Map.Index(col, r), i10 = i00 + 1, i01 = i00 + Map.Columns, i11 = i01 + 1;
            return (a[i00] * (1 - fx) + a[i10] * fx) * (1 - fy) + (a[i01] * (1 - fx) + a[i11] * fx) * fy;
        }

        /// <summary>The layer's texture at (x, y), bilinear (the nearest pixel shimmered and blocked at a slant).</summary>
        private static (double R, double G, double B) Sample(uint[] tex, double x, double y, double tileMeters, int size)
        {
            double u = x / tileMeters, v = -y / tileMeters;
            u = (u - Math.Floor(u)) * size - 0.5;
            v = (v - Math.Floor(v)) * size - 0.5;
            int i0 = (int)Math.Floor(u), j0 = (int)Math.Floor(v);
            double fu = u - i0, fv = v - j0;
            int i1 = (i0 + 1) & (size - 1), j1 = (j0 + 1) & (size - 1);
            i0 &= size - 1;
            j0 &= size - 1;
            uint a = tex[j0 * size + i0], b = tex[j0 * size + i1], c = tex[j1 * size + i0], e = tex[j1 * size + i1];
            double w00 = (1 - fu) * (1 - fv), w10 = fu * (1 - fv), w01 = (1 - fu) * fv, w11 = fu * fv;
            double R(uint p) => (p >> 16) & 0xFF;
            double G(uint p) => (p >> 8) & 0xFF;
            double B(uint p) => p & 0xFF;
            return (R(a) * w00 + R(b) * w10 + R(c) * w01 + R(e) * w11, G(a) * w00 + G(b) * w10 + G(c) * w01 + G(e) * w11, B(a) * w00 + B(b) * w10 + B(c) * w01 + B(e) * w11);
        }

        /// <summary>
        /// [dunya-duzenleme] The layer's colour at (x, y): its texture, and the same texture turned and 2.7 times larger mixed
        /// in by a slow noise, so the tile's repeat does not show as a grid across a field.
        /// </summary>
        private static (double R, double G, double B) Detail(uint[] tex, double x, double y, double tileMeters, int size, int layer)
        {
            var a = Sample(tex, x, y, tileMeters, size);
            var b = Sample(tex, y * 0.8 + 13.1, -x * 0.8 + 7.3, tileMeters * 2.7, size);
            double m = 0.18 + 0.24 * TerrainTextures.BreakupAt(x * 0.45 + 3.7, y * 0.45 - 1.9, layer + 5);
            return (a.R + (b.R - a.R) * m, a.G + (b.G - a.G) * m, a.B + (b.B - a.B) * m);
        }
    }
}
