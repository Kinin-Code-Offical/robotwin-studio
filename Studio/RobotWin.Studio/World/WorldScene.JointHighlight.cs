using System;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [baglantilar] A joint picked in the inspector's links: where it holds (its anchor), the line it turns about or slides
    /// along (a hinge's, a slider's), and the part at its other end outlined, in amber beside the selection's blue. It goes
    /// when the selection changes or the joint is gone.
    /// </summary>
    public sealed partial class WorldScene
    {
        private static readonly Color JointAmber = Color.FromRgb(0xF2, 0xA3, 0x3B);

        /// <summary>The joint shown in the scene (null: none).</summary>
        public string? HighlightedJoint { get; private set; }

        public void HighlightJoint(string? jointId)
        {
            HighlightedJoint = jointId;
            RebuildOverlay();
        }

        private void AppendJointHighlight(Model3DGroup g)
        {
            if (HighlightedJoint == null || World == null) return;
            var j = World.Joints.FirstOrDefault(x => x.Id == HighlightedJoint);
            if (j == null)
            {
                HighlightedJoint = null;
                return;
            }

            var amber = new EmissiveMaterial(new SolidColorBrush(JointAmber));
            foreach (var id in new[] { j.ObjectA, j.ObjectB })
            {
                if (id == null || IsSelected(id) || !_items.TryGetValue(id, out var it) || it.Model.Bounds.IsEmpty) continue;
                var box = new Model3DGroup();
                foreach (var (a, c) in BoxEdges(it.Model.Bounds)) box.Children.Add(new GeometryModel3D(Edge(a, c, 0.001), amber));
                box.Transform = new MatrixTransform3D(ExplodedMatrix(it.Object.Id, it.Current));
                g.Children.Add(box);
            }

            // the joint goes with the part it is on: where that has gone from where the joint was made
            var marks = new Model3DGroup();
            g.Children.Add(marks);
            if (_items.TryGetValue(j.ObjectA, out var on) && on.Placed is { HasInverse: true } placed)
            {
                placed.Invert();
                if (placed * on.Current is var gone && !gone.IsIdentity) marks.Transform = new MatrixTransform3D(gone);
            }

            var p = new Point3D(j.AnchorX, j.AnchorY, j.AnchorZ);
            marks.Children.Add(new GeometryModel3D(M.Sphere(0.003, p.X, p.Y, p.Z, 12), amber));
            var axis = new Vector3D(j.AxisX, j.AxisY, j.AxisZ);
            if (j.Axial && axis.Length > 1e-9)
            {
                axis.Normalize();
                marks.Children.Add(new GeometryModel3D(Edge(p - axis * 0.04, p + axis * 0.04, 0.0008), amber));
            }
        }
    }
}
