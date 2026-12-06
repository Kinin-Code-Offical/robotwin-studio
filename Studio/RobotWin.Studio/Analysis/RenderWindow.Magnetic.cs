using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.World;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [render-yeni-fizik] The magnetic field in the replay, as the run recorded it (CoreSim Analysis/FieldTrack.cs): the
    /// field lines through the magnets and coils, each piece coloured by the field's strength there, and a see-through
    /// strength map on a level plane through them; log scale over the three decades below the frame's strongest field.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly CheckBox _magneticOn = new CheckBox { IsChecked = true, ToolTip = "Manyetik alan" };

        private bool HasField() => _result?.Field is { Frames.Count: > 0 };

        private void MagneticOverlay(Model3DGroup marks, double time, StringBuilder legend)
        {
            if (_magneticOn.IsChecked != true || _result?.Field is not { } track) return;
            int f = track.FrameAt(time);
            if (f < 0) return;
            var frame = track.Frames[f];
            double peak = frame.Peak;
            if (!(peak > 0)) return;
            double top = Math.Log10(peak);
            double Strength(double b) => Math.Clamp((Math.Log10(Math.Max(1e-12, b)) - top + 3) / 3, 0, 1);

            // the lines: runs of points in one of eight tones, each run one tube
            double span = frame.Plane.Length == 9 ? Math.Max(frame.Plane[3], frame.Plane[7]) : 0.1;
            double r = Math.Max(0.0003, span * 0.0025);
            var meshes = new MeshGeometry3D[8];
            for (int k = 0; k < frame.Lines.Count; k++)
            {
                var xyz = frame.Lines[k];
                var b = frame.Strength[k];
                int n = xyz.Length / 3;
                Point3D P(int i) => new Point3D(xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2]);
                int start = 0;
                int Tone(int i) => Math.Min(7, (int)(Strength(i < b.Length ? b[i] : 0) * 8));
                for (int i = 1; i <= n; i++)
                {
                    if (i < n && Tone(i) == Tone(start)) continue;
                    var run = new List<Point3D>();
                    for (int q = start; q <= Math.Min(i, n - 1); q++) run.Add(P(q));
                    if (run.Count >= 2) WorldScene.FillTube(meshes[Tone(start)] ??= new MeshGeometry3D(), run, r, 5);
                    start = i;
                }
            }

            for (int t = 0; t < 8; t++)
                if (meshes[t] != null)
                {
                    meshes[t].Freeze();
                    marks.Children.Add(new GeometryModel3D(meshes[t], M.Matte(WorldScene.Iron(0.25 + 0.75 * (t + 0.5) / 8))));
                }

            if (frame.Map.Length == FieldTrack.MapSize * FieldTrack.MapSize && frame.Plane.Length == 9) marks.Children.Add(StrengthMap(frame, Strength));
            legend.AppendLine(Shell.Lang.T($"Manyetik alan: {frame.Lines.Count} çizgi, en güçlü {SiValue.Format(peak, "T")}"));
        }

        /// <summary>The strength over the plane as a see-through picture on it (weak field nearly clear).</summary>
        private static GeometryModel3D StrengthMap(FieldTrack.Frame frame, Func<double, double> strength)
        {
            int n = FieldTrack.MapSize;
            var pixels = new byte[n * n * 4];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double t = strength(frame.Map[i + j * n]);
                    var c = WorldScene.Iron(t);
                    int at = ((n - 1 - j) * n + i) * 4;
                    byte alpha = (byte)(180 * t * t);
                    pixels[at] = (byte)(c.B * alpha / 255);
                    pixels[at + 1] = (byte)(c.G * alpha / 255);
                    pixels[at + 2] = (byte)(c.R * alpha / 255);
                    pixels[at + 3] = alpha;
                }

            var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, pixels, n * 4);
            bmp.Freeze();
            var mat = new DiffuseMaterial(new ImageBrush(bmp));
            mat.Freeze();
            var p = frame.Plane;
            var corner = new Point3D(p[0], p[1], p[2]);
            var u = new Vector3D(p[3], p[4], p[5]);
            var v = new Vector3D(p[6], p[7], p[8]);
            var mesh = new MeshGeometry3D();
            mesh.Positions.Add(corner);
            mesh.Positions.Add(corner + u);
            mesh.Positions.Add(corner + u + v);
            mesh.Positions.Add(corner + v);
            mesh.TextureCoordinates.Add(new Point(0, 1));
            mesh.TextureCoordinates.Add(new Point(1, 1));
            mesh.TextureCoordinates.Add(new Point(1, 0));
            mesh.TextureCoordinates.Add(new Point(0, 0));
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(i);
            mesh.Freeze();
            return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
        }
    }
}
