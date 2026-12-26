using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Models3D;
using Shapes = RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotWin.Studio.Models3D
{
    /// <summary>
    /// [model-cekirdek] The core's part models (<see cref="PartModels"/>) as the app's scene draws them: meshes, materials and
    /// printed faces, each made once and frozen.
    /// </summary>
    internal static class WpfModels
    {
        private static readonly ConditionalWeakTable<Shapes.Material, Material> Materials = new ConditionalWeakTable<Shapes.Material, Material>();
        private static readonly ConditionalWeakTable<Shapes.ModelPicture, BitmapSource> Pictures = new ConditionalWeakTable<Shapes.ModelPicture, BitmapSource>();

        /// <summary>Text on a part is laid out with the letters the app draws it with.</summary>
        [ModuleInitializer]
        internal static void UseAppLetters() => Shapes.FormattedText.Measure = t =>
        {
            var ft = Letters(t);
            return (ft.Width, ft.WidthIncludingTrailingWhitespace, ft.Height);
        };

        // ------------------------------------------------------------------ numbers

        public static Point3D ToWpf(this Shapes.Point3D p) => new Point3D(p.X, p.Y, p.Z);
        public static Vector3D ToWpf(this Shapes.Vector3D v) => new Vector3D(v.X, v.Y, v.Z);
        public static Rect3D ToWpf(this Shapes.Rect3D r) => r.IsEmpty ? Rect3D.Empty : new Rect3D(r.X, r.Y, r.Z, r.SizeX, r.SizeY, r.SizeZ);
        public static Color ToWpf(this Shapes.Color c) => Color.FromArgb(c.A, c.R, c.G, c.B);

        // ------------------------------------------------------------------ meshes

        /// <summary>A rod between two places of the scene.</summary>
        public static MeshBuilder Rod(this MeshBuilder mesh, Point3D a, Point3D b, double r, int seg = 12, bool caps = true) =>
            mesh.Rod(new Shapes.Point3D(a.X, a.Y, a.Z), new Shapes.Point3D(b.X, b.Y, b.Z), r, seg, caps);

        /// <summary>Its faces for a view, made <paramref name="scale"/> times as large (0.001 where the view counts in metres).</summary>
        public static MeshGeometry3D ToGeometry(this MeshBuilder mesh, double scale = 1)
        {
            int n = mesh.Positions.Count;
            var positions = new Point3DCollection(n);
            var normals = new Vector3DCollection(n);
            var places = new PointCollection(n);
            for (int i = 0; i < n; i++)
            {
                positions.Add(scale == 1 ? mesh.Positions[i].ToWpf() : new Point3D(mesh.Positions[i].X * scale, mesh.Positions[i].Y * scale, mesh.Positions[i].Z * scale));
                normals.Add(mesh.Normals[i].ToWpf());
                places.Add(new Point(mesh.TextureCoordinates[i].X, mesh.TextureCoordinates[i].Y));
            }

            var m = new MeshGeometry3D { Positions = positions, Normals = normals, TextureCoordinates = places, TriangleIndices = new Int32Collection(mesh.Indices) };
            m.Freeze();
            return m;
        }

        // ------------------------------------------------------------------ materials

        public static Material ToWpf(this Shapes.Material m) => Materials.GetValue(m, Make);

        private static Material Make(Shapes.Material m)
        {
            var g = new MaterialGroup();
            var c = m.Colour.ToWpf();
            if (m.Metal)
            {
                g.Children.Add(new DiffuseMaterial(Solid(Color.FromRgb((byte)(c.R * 0.78), (byte)(c.G * 0.78), (byte)(c.B * 0.78)))));
                g.Children.Add(Highlight(m.Shine, m.Tightness));
                // A little self-light keeps metal from going black on shaded sides.
                g.Children.Add(new EmissiveMaterial(Solid(Color.FromRgb((byte)(c.R * 0.10), (byte)(c.G * 0.10), (byte)(c.B * 0.10)))));
            }
            else
            {
                g.Children.Add(new DiffuseMaterial(m.Picture != null ? PictureBrush(m.Picture) : Solid(c)));
                if (m.Glow != Shapes.Colors.Black) g.Children.Add(new EmissiveMaterial(Solid(m.Glow.ToWpf())));
                if (m.Shine > 0) g.Children.Add(Highlight(m.Shine, m.Tightness));
            }

            g.Freeze();
            return g;
        }

        private static SpecularMaterial Highlight(double shine, double tightness) =>
            new SpecularMaterial(Solid(Color.FromArgb((byte)Math.Min(255, shine * 255), 255, 255, 255)), tightness);

        private static SolidColorBrush Solid(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        // ------------------------------------------------------------------ printed faces

        /// <summary>A printed face stretched over the mesh's own places.</summary>
        public static Brush PictureBrush(Shapes.ModelPicture picture)
        {
            var brush = new ImageBrush(ToWpf(picture)) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            return brush;
        }

        public static BitmapSource ToWpf(this Shapes.ModelPicture picture) => Pictures.GetValue(picture, Paint);

        private static BitmapSource Paint(Shapes.ModelPicture picture)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                foreach (var mark in picture.Marks)
                    switch (mark.Shape)
                    {
                        case Shapes.PictureShape.Rectangle:
                            var r = new Rect(mark.Rect.X, mark.Rect.Y, mark.Rect.Width, mark.Rect.Height);
                            if (mark.RadiusX > 0 || mark.RadiusY > 0) dc.DrawRoundedRectangle(Fill(mark), Line(mark), r, mark.RadiusX, mark.RadiusY);
                            else dc.DrawRectangle(Fill(mark), Line(mark), r);
                            break;
                        case Shapes.PictureShape.Ellipse:
                            dc.DrawEllipse(Fill(mark), Line(mark), At(mark.From), mark.RadiusX, mark.RadiusY);
                            break;
                        case Shapes.PictureShape.Line:
                            dc.DrawLine(Line(mark), At(mark.From), At(mark.To));
                            break;
                        case Shapes.PictureShape.Path when mark.Path is { Points.Count: > 1 } path:
                            var geometry = new StreamGeometry();
                            using (var g = geometry.Open())
                            {
                                g.BeginFigure(At(path.Points[0]), mark.Fill != null, path.Closed);
                                for (int i = 1; i < path.Points.Count; i++) g.LineTo(At(path.Points[i]), true, false);
                            }

                            geometry.Freeze();
                            dc.DrawGeometry(Fill(mark), Line(mark), geometry);
                            break;
                        case Shapes.PictureShape.Text:
                            dc.DrawText(Letters(mark.Text!), At(mark.From));
                            break;
                        case Shapes.PictureShape.Push:
                            var m = mark.Placement!;
                            dc.PushTransform(new MatrixTransform(m.M11, m.M12, m.M21, m.M22, m.X, m.Y));
                            break;
                        case Shapes.PictureShape.Pop:
                            dc.Pop();
                            break;
                    }

            var bmp = new RenderTargetBitmap(picture.Width, picture.Height, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }

        private static Point At(Shapes.Point p) => new Point(p.X, p.Y);

        private static Brush? Fill(Shapes.PictureMark mark) => mark.Fill is { } f ? Solid(f.Color.ToWpf()) : null;

        private static Pen? Line(Shapes.PictureMark mark)
        {
            if (mark.Pen is not { } p) return null;
            static PenLineCap Cap(Shapes.PenLineCap c) => c == Shapes.PenLineCap.Round ? PenLineCap.Round : PenLineCap.Flat;
            var pen = new Pen(Solid(p.Brush.Color.ToWpf()), p.Thickness)
            {
                StartLineCap = Cap(p.StartLineCap),
                EndLineCap = Cap(p.EndLineCap),
                LineJoin = p.LineJoin == Shapes.PenLineJoin.Round ? PenLineJoin.Round : PenLineJoin.Miter
            };
            pen.Freeze();
            return pen;
        }

        private static FormattedText Letters(Shapes.FormattedText t) =>
            new FormattedText(t.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(t.Font), FontStyles.Normal, t.Bold ? FontWeights.Bold : FontWeights.SemiBold, FontStretches.Normal), t.Size, Solid(t.Brush.Color.ToWpf()), 1.0);
    }

    /// <summary>Placements in the app's scene (row vectors: <c>a * b</c> applies a first).</summary>
    internal static class WpfMx
    {
        public static Matrix3D T(double x, double y, double z) => new Matrix3D(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1);
        public static Matrix3D S(double x, double y, double z) => new Matrix3D(x, 0, 0, 0, 0, y, 0, 0, 0, 0, z, 0, 0, 0, 0, 1);
        public static Matrix3D S(double k) => S(k, k, k);

        public static Matrix3D R(Vector3D axis, double degrees)
        {
            var m = Matrix3D.Identity;
            if (Math.Abs(degrees) > 1e-12) m.Rotate(new Quaternion(axis, degrees));
            return m;
        }

        public static Matrix3D Rx(double degrees) => R(new Vector3D(1, 0, 0), degrees);
        public static Matrix3D Ry(double degrees) => R(new Vector3D(0, 1, 0), degrees);
        public static Matrix3D Rz(double degrees) => R(new Vector3D(0, 0, 1), degrees);
    }
}
