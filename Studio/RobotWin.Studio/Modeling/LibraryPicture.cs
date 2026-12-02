using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Modeling;

namespace RobotWin.Studio.Modeling
{
    /// <summary>[model-kutuphane] The Part page library's tile pictures: a shape or a robot part drawn from its own mesh.</summary>
    public static class LibraryPicture
    {
        /// <summary>The ready shapes' grey (a part's own colour for robot parts).</summary>
        public static readonly Color ShapeColor = Color.FromRgb(0x9A, 0xA4, 0xB4);

        /// <summary>
        /// The mesh as a small isometric picture (twice the pixels: sharp at large display scales), lit as the viewport lights
        /// a part; null when it cannot be built (the tile keeps its name).
        /// </summary>
        public static BitmapSource? Draw(Func<PolyMesh> build, Color color)
        {
            try
            {
                var mesh = build();
                var tri = mesh.Triangulate(out var triFace);
                var geo = ModelGeometry.BuildSolid(mesh, tri, triFace, false, 30);
                if (geo.Positions.Count == 0) return null;
                var material = new MaterialGroup();
                material.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
                material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)), 30));
                var root = new Model3DGroup();
                root.Children.Add(new AmbientLight(Color.FromRgb(0x58, 0x58, 0x5E)));
                root.Children.Add(new DirectionalLight(Color.FromRgb(0xE4, 0xE2, 0xDC), new Vector3D(-0.5, 0.7, -1)));
                root.Children.Add(new DirectionalLight(Color.FromRgb(0x50, 0x54, 0x60), new Vector3D(0.6, -0.4, 0.4)));
                root.Children.Add(new GeometryModel3D(geo, material) { BackMaterial = material });
                var bb = geo.Bounds;
                var c = new Point3D(bb.X + bb.SizeX / 2, bb.Y + bb.SizeY / 2, bb.Z + bb.SizeZ / 2);
                double radius = Math.Max(1e-3, new Vector3D(bb.SizeX, bb.SizeY, bb.SizeZ).Length / 2);
                var dir = new Vector3D(-0.6, -1.0, 0.8);
                dir.Normalize();
                const double fov = 30;
                double dist = radius / Math.Sin(fov * Math.PI / 360);
                var cam = new PerspectiveCamera(c + dir * dist, -dir, new Vector3D(0, 0, 1), fov) { NearPlaneDistance = dist * 0.05, FarPlaneDistance = dist * 4 };
                const int size = 128;
                var vp = new Viewport3D { Camera = cam, Width = size, Height = size };
                vp.Children.Add(new ModelVisual3D { Content = root });
                vp.Measure(new Size(size, size));
                vp.Arrange(new Rect(0, 0, size, size));
                vp.UpdateLayout();
                var bmp = new RenderTargetBitmap(size * 2, size * 2, 192, 192, PixelFormats.Pbgra32);
                bmp.Render(vp);
                bmp.Freeze();
                return bmp;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is IndexOutOfRangeException)
            {
                return null;
            }
        }
    }
}
