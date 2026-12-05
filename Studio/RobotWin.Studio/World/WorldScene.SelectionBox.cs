using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.World
{
    public partial class WorldScene
    {
        // ================================================================ [secim-cizgi] the selection's box, one pixel wide

        /// <summary>
        /// [secim-cizgi] The selected objects' boxes as edges in the world (where the parts are shown), refilled with the
        /// overlay. Drawn on the 2D layer one pixel wide whatever the camera's distance: as 3D tubes they grew thick and bright
        /// when the camera came near.
        /// </summary>
        private readonly List<((Point3D A, Point3D B)[] Edges, bool Active)> _selectionBoxes = new List<((Point3D, Point3D)[], bool)>();

        private static readonly Pen ActiveBoxPen = Line(Color.FromRgb(0x6E, 0x9B, 0xFF), 1, 0xC8);
        private static readonly Pen OtherBoxPen = Line(Color.FromRgb(0xA9, 0xC3, 0xFF), 1, 0x78);

        private void DrawSelectionBoxes(DrawingContext dc)
        {
            if (_selectionBoxes.Count == 0) return;
            var look = _camera.LookDirection;
            look.Normalize();
            var eye = _camera.Position;
            foreach (var (edges, active) in _selectionBoxes)
            {
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    foreach (var (a0, b0) in edges)
                    {
                        // an edge that passes behind the camera is cut where it does, not dropped
                        var a = a0;
                        var b = b0;
                        double za = Vector3D.DotProduct(a - eye, look), zb = Vector3D.DotProduct(b - eye, look);
                        const double near = 0.01;
                        if (za < near && zb < near) continue;
                        if (za < near) a = a + (b - a) * ((near - za) / (zb - za));
                        else if (zb < near) b = b + (a - b) * ((near - zb) / (za - zb));
                        var pa = Project(a);
                        var pb = Project(b);
                        if (!pa.Visible || !pb.Visible) continue;
                        ctx.BeginFigure(Snap(pa.Screen), false, false);
                        ctx.LineTo(Snap(pb.Screen), true, false);
                    }
                }

                geo.Freeze();
                dc.DrawGeometry(null, active ? ActiveBoxPen : OtherBoxPen, geo);
            }
        }

        /// <summary>A point on a pixel's middle, so a one-pixel line stays one pixel (not two half-lit ones).</summary>
        private static Point Snap(Point p) => new Point(Math.Floor(p.X) + 0.5, Math.Floor(p.Y) + 0.5);
    }
}
