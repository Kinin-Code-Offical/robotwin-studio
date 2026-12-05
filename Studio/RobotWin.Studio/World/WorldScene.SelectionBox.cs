using System;
using System.Collections.Generic;
using System.Linq;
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
        private readonly List<((Point3D A, Point3D B)[] Edges, int Kind)> _selectionBoxes = new List<((Point3D, Point3D)[], int)>();

        /// <summary>The boxes' kinds: the active object, another selected one, one related to the selection.</summary>
        private const int BoxActive = 0, BoxOther = 1, BoxRelated = 2;

        private static readonly Pen ActiveBoxPen = Line(Color.FromRgb(0x6E, 0x9B, 0xFF), 1, 0xC8);
        private static readonly Pen OtherBoxPen = Line(Color.FromRgb(0xA9, 0xC3, 0xFF), 1, 0x78);

        /// <summary>[iliskili-vurgu] Whether what is tied to the one picked object is outlined (the view's overlay switch).</summary>
        public bool ShowRelated { get; set; } = true;

        /// <summary>[iliskili-vurgu] How many related boxes are drawn now (for the check).</summary>
        public int RelatedShown => _selectionBoxes.Count(b => b.Kind == BoxRelated);

        /// <summary>[iliskili-vurgu] What is tied to the selection: the other selected ones' colour, dashed.</summary>
        private static readonly Pen RelatedBoxPen = Dashed(OtherBoxPen);

        private static Pen Dashed(Pen like)
        {
            var p = new Pen(like.Brush, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
            p.Freeze();
            return p;
        }

        /// <summary>
        /// [iliskili-vurgu] The objects tied to one: what it is joined to (either way), what its cables reach, and the other
        /// objects cabled to the same board. Itself and the selection left out.
        /// </summary>
        public HashSet<string> RelatedTo(string id)
        {
            var related = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var world = World;
            if (world == null) return related;
            foreach (var j in world.Joints)
            {
                if (string.Equals(j.ObjectA, id, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(j.ObjectB)) related.Add(j.ObjectB!);
                else if (string.Equals(j.ObjectB, id, StringComparison.OrdinalIgnoreCase)) related.Add(j.ObjectA);
            }

            var boards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in world.Cables)
            {
                string? other = string.Equals(c.A.ObjectId, id, StringComparison.OrdinalIgnoreCase) ? c.B.ObjectId
                    : string.Equals(c.B.ObjectId, id, StringComparison.OrdinalIgnoreCase) ? c.A.ObjectId : null;
                if (string.IsNullOrEmpty(other)) continue;
                related.Add(other!);
                if (world.Find(other) is { Kind: RobotTwin.CoreSim.Sandbox.WorldObjectKind.Board } || IsBoardPart(world.Find(other))) boards.Add(other!);
            }

            foreach (var c in world.Cables)   // the same board's other parts
            {
                if (boards.Contains(c.A.ObjectId) && !string.IsNullOrEmpty(c.B.ObjectId)) related.Add(c.B.ObjectId);
                if (boards.Contains(c.B.ObjectId) && !string.IsNullOrEmpty(c.A.ObjectId)) related.Add(c.A.ObjectId);
            }

            related.Remove(id);
            foreach (var s in SelectedAll) related.Remove(s);
            return related;
        }

        private bool IsBoardPart(RobotTwin.CoreSim.Sandbox.WorldObject? o) =>
            o?.PartId != null && Library.Find(o.PartId)?.Symbol == RobotTwin.CoreSim.Design.SymbolKind.Board;

        private void DrawSelectionBoxes(DrawingContext dc)
        {
            if (_selectionBoxes.Count == 0) return;
            var look = _camera.LookDirection;
            look.Normalize();
            var eye = _camera.Position;
            foreach (var (edges, kind) in _selectionBoxes)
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
                dc.DrawGeometry(null, kind == BoxActive ? ActiveBoxPen : kind == BoxOther ? OtherBoxPen : RelatedBoxPen, geo);
            }
        }

        /// <summary>A point on a pixel's middle, so a one-pixel line stays one pixel (not two half-lit ones).</summary>
        private static Point Snap(Point p) => new Point(Math.Floor(p.X) + 0.5, Math.Floor(p.Y) + 0.5);
    }
}
