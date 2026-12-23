using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [em-alan] The world's magnetic field in the view while it runs: the field lines the physics traces through its
    /// magnets, coils and the cables carrying a current, each piece coloured by the field's strength there, and a strength
    /// map on a level plane through the sources (log scale over the three decades below the strongest field on the plane,
    /// weak field see-through). Made again twice a second.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _fieldLayer = new ModelVisual3D();
        private DateTime _fieldNext;

        /// <summary>The field drawn (the view's overlay switch).</summary>
        public bool ShowMagneticField { get; set; }

        /// <summary>How many field lines are drawn now (for the check).</summary>
        public int FieldLinesShown { get; private set; }

        /// <summary>Whether the strength map is drawn now.</summary>
        public bool FieldMapShown { get; private set; }

        private void FieldFrame()
        {
            if (!_view.Children.Contains(_fieldLayer)) _view.Children.Add(_fieldLayer);
            var run = Session?.Engine?.View;
            if (!ShowMagneticField || run is not { HasFieldSources: true })
            {
                if (_fieldLayer.Content != null) _fieldLayer.Content = null;
                FieldLinesShown = 0;
                FieldMapShown = false;
                return;
            }

            var now = DateTime.Now;
            if (now < _fieldNext) return;
            _fieldNext = now.AddMilliseconds(500);
            RefreshMagneticField(run);
        }

        /// <summary>The field's lines and map made from the running world now.</summary>
        internal void RefreshMagneticField(RobotTwin.CoreSim.Automation.IEngineView run)
        {
            const int cells = 48;
            IReadOnlyList<IReadOnlyList<Vec3>> lines;
            IReadOnlyList<double>? grid = null;
            (Vec3 Corner, Vec3 U, Vec3 V) plane = default;
            using (Simulation.SimThread.Hold())
            {
                lines = run.MagneticLines(8, 600);
                var pts = lines.SelectMany(l => l).ToList();
                if (pts.Count > 1)
                {
                    double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
                    double z = pts.Average(p => p.Z), pad = 0.15 * Math.Max(x1 - x0, y1 - y0) + 0.01;
                    plane = (new Vec3(x0 - pad, y0 - pad, z), new Vec3(x1 - x0 + 2 * pad, 0, 0), new Vec3(0, y1 - y0 + 2 * pad, 0));
                    grid = run.MagneticMap(plane.Corner, plane.U, plane.V, cells, cells);
                }

                // the scale's top: the strongest field on the plane (or along the lines), three decades shown below it
                double top = -6;
                foreach (double b in grid ?? run.MagneticStrength(pts)) top = Math.Max(top, Math.Log10(Math.Max(1e-12, b)));

                var g = new Model3DGroup();
                // the lines, each piece in one of eight tones by the field's strength at its middle
                var buckets = new MeshGeometry3D[8];
                double r = Math.Max(0.0004, _distance * 0.0012);
                var strengths = run.MagneticStrength(lines.SelectMany(l => l.Zip(l.Skip(1), (a, b) => (a + b) * 0.5)).ToList());
                int piece = 0;
                foreach (var line in lines)
                    for (int i = 1; i < line.Count; i++)
                    {
                        var a = line[i - 1];
                        var b = line[i];
                        double t = Strength(strengths[piece++], top);
                        int k = Math.Min(7, (int)(t * 8));
                        Append(buckets[k] ??= new MeshGeometry3D(), Edge(new Point3D(a.X, a.Y, a.Z), new Point3D(b.X, b.Y, b.Z), r));
                    }

                for (int k = 0; k < 8; k++)
                    if (buckets[k] != null)
                        g.Children.Add(new GeometryModel3D(buckets[k], M.Matte(Iron(0.25 + 0.75 * (k + 0.5) / 8))));
                FieldLinesShown = lines.Count;
                FieldMapShown = grid != null;
                if (grid != null) g.Children.Add(StrengthMap(grid, cells, top, plane.Corner, plane.U, plane.V));
                _fieldLayer.Content = g;
            }
        }

        /// <summary>The field's strength on a 0–1 log scale: 1 at 10^<paramref name="top"/> tesla, 0 three decades below.</summary>
        private static double Strength(double b, double top) => Math.Clamp((Math.Log10(Math.Max(1e-12, b)) - top + 3) / 3, 0, 1);

        private static void Append(MeshGeometry3D into, MeshGeometry3D piece)
        {
            int at = into.Positions.Count;
            foreach (var p in piece.Positions) into.Positions.Add(p);
            foreach (var n in piece.Normals) into.Normals.Add(n);
            foreach (var i in piece.TriangleIndices) into.TriangleIndices.Add(at + i);
        }

        /// <summary>The strength over the plane as a see-through picture on it.</summary>
        private static GeometryModel3D StrengthMap(IReadOnlyList<double> grid, int cells, double top, Vec3 corner, Vec3 u, Vec3 v)
        {
            int nu = cells, nv = cells;
            var pixels = new byte[nu * nv * 4];
            for (int i = 0; i < nu; i++)
                for (int j = 0; j < nv; j++)
                {
                    double t = Strength(grid[i * nv + j], top);
                    var c = Iron(t);
                    int at = ((nv - 1 - j) * nu + i) * 4;
                    byte alpha = (byte)(180 * t * t);   // weak field barely tints the floor
                    pixels[at] = (byte)(c.B * alpha / 255);
                    pixels[at + 1] = (byte)(c.G * alpha / 255);
                    pixels[at + 2] = (byte)(c.R * alpha / 255);
                    pixels[at + 3] = alpha;
                }

            var bmp = BitmapSource.Create(nu, nv, 96, 96, PixelFormats.Pbgra32, null, pixels, nu * 4);
            bmp.Freeze();
            var brush = new ImageBrush(bmp);
            brush.Freeze();
            var mat = new DiffuseMaterial(brush);
            mat.Freeze();
            var mesh = new MeshGeometry3D();
            Point3D P(Vec3 p) => new Point3D(p.X, p.Y, p.Z);
            mesh.Positions.Add(P(corner));
            mesh.Positions.Add(P(corner + u));
            mesh.Positions.Add(P(corner + u + v));
            mesh.Positions.Add(P(corner + v));
            mesh.TextureCoordinates.Add(new Point(0, 1));
            mesh.TextureCoordinates.Add(new Point(1, 1));
            mesh.TextureCoordinates.Add(new Point(1, 0));
            mesh.TextureCoordinates.Add(new Point(0, 0));
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(i);
            return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
        }
    }
}
