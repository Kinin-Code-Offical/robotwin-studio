using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [belge-goruntu-kalan] A mesh whose triangles carry their own colours as a picture: an orthographic camera along a
    /// view fitted to the mesh, a ray for each of four points of each pixel, each face lit by a key light from above left
    /// and a fill from the eye over an ambient part. What a board's 3D picture is drawn with.
    /// </summary>
    public sealed class MeshPicture
    {
        private readonly Vec3 _right, _up, _toEye, _centre;
        private readonly double _scale;

        public int Width { get; }
        public int Height { get; }

        /// <summary>RGB, rows from the top.</summary>
        public byte[] Rgb { get; }

        private MeshPicture(int w, int h, Vec3 right, Vec3 up, Vec3 toEye, Vec3 centre, double scale)
        {
            Width = w;
            Height = h;
            _right = right;
            _up = up;
            _toEye = toEye;
            _centre = centre;
            _scale = scale;
            Rgb = new byte[w * h * 3];
        }

        /// <summary>Where a point of the mesh is in the picture (pixels from the left and from the top).</summary>
        public (double X, double Y) PixelOf(Vec3 p) => (Width / 2.0 + (p - _centre).Dot(_right) * _scale, Height / 2.0 - (p - _centre).Dot(_up) * _scale);

        /// <summary>The colour at a pixel.</summary>
        public uint At(int x, int y)
        {
            int i = (y * Width + x) * 3;
            return (uint)(Rgb[i] << 16 | Rgb[i + 1] << 8 | Rgb[i + 2]);
        }

        public static MeshPicture Render(MeshModel mesh, IReadOnlyList<uint> colours, Vec3 view, Vec3 up, int width, int height, uint background = 0xFFFFFF, double margin = 0.06)
        {
            var (right, upAxis) = HiddenLines.Axes(view, up);
            var toEye = -view.Normalized();
            var b = mesh.Bounds;
            var centre = (b.Min + b.Max) / 2;
            double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
            foreach (var p in mesh.Vertices)
            {
                double u = (p - centre).Dot(right), v = (p - centre).Dot(upAxis);
                u0 = Math.Min(u0, u);
                u1 = Math.Max(u1, u);
                v0 = Math.Min(v0, v);
                v1 = Math.Max(v1, v);
            }

            // the view's middle in the picture's middle: the centre moved onto the projected box's middle
            centre += right * ((u0 + u1) / 2) + upAxis * ((v0 + v1) / 2);
            double scale = Math.Min(width * (1 - 2 * margin) / Math.Max(u1 - u0, 1e-12), height * (1 - 2 * margin) / Math.Max(v1 - v0, 1e-12));
            var pic = new MeshPicture(width, height, right, upAxis, toEye, centre, scale);
            var bvh = new MeshBvh(mesh);
            double depth = (b.Max - b.Min).Length * 2 + 1e-6;
            var key = (-right * 0.45 + upAxis * 0.6 + toEye * 0.65).Normalized();
            double br = (background >> 16 & 0xFF) / 255.0, bg = (background >> 8 & 0xFF) / 255.0, bb = (background & 0xFF) / 255.0;
            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    double r = 0, g = 0, bl = 0;
                    for (int s = 0; s < 4; s++)
                    {
                        double px = x + 0.25 + 0.5 * (s & 1), py = y + 0.25 + 0.5 * (s >> 1);
                        var origin = centre + right * ((px - width / 2.0) / scale) - upAxis * ((py - height / 2.0) / scale) + toEye * depth;
                        if (bvh.Raycast(origin, -toEye, 2 * depth, out var hit) && hit.Triangle >= 0 && hit.Triangle < colours.Count)
                        {
                            var n = mesh.FaceNormal(hit.Triangle);
                            if (n.Dot(toEye) < 0) n = -n;   // either side of a face
                            double light = 0.3 + 0.55 * Math.Max(0, n.Dot(key)) + 0.25 * Math.Max(0, n.Dot(toEye));
                            uint c = colours[hit.Triangle];
                            r += Math.Min(1, (c >> 16 & 0xFF) / 255.0 * light);
                            g += Math.Min(1, (c >> 8 & 0xFF) / 255.0 * light);
                            bl += Math.Min(1, (c & 0xFF) / 255.0 * light);
                        }
                        else
                        {
                            r += br;
                            g += bg;
                            bl += bb;
                        }
                    }

                    int i = (y * width + x) * 3;
                    pic.Rgb[i] = (byte)Math.Round(r / 4 * 255);
                    pic.Rgb[i + 1] = (byte)Math.Round(g / 4 * 255);
                    pic.Rgb[i + 2] = (byte)Math.Round(bl / 4 * 255);
                }
            });
            return pic;
        }
    }
}
