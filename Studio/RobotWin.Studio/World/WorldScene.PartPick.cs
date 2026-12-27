using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [kisit-sec] A part picked in the view for a field that names one (a constraint's source): the part under the pointer
    /// that can be taken is outlined, a click takes it, Esc lets go. A click beside a part, or on one that cannot be taken, goes on picking.
    /// </summary>
    public sealed partial class WorldScene
    {
        private (Func<string, bool> Takes, Action<string> Done, Action Left)? _partPick;
        private string? _partUnder;

        /// <summary>True while a click picks a part (see <see cref="PickPart"/>).</summary>
        public bool PickingPart => _partPick != null;

        /// <summary>The part a click would take now (null: none).</summary>
        internal string? PartUnderPick => _partUnder;

        public void PickPart(Func<string, bool> takes, Action<string> done, Action left)
        {
            CancelPointPick();
            _partPick = (takes, done, left);
            Cursor = Cursors.Cross;
        }

        private void ForgetPartPick()
        {
            _partPick = null;
            if (_partUnder == null) return;
            _partUnder = null;
            RebuildOverlay();
        }

        internal bool PartPickMove(Point p)
        {
            if (_partPick is not { } pick) return false;
            string? under = RayHit(p)?.Id;
            if (under != null && !pick.Takes(under)) under = null;
            if (under == _partUnder) return true;
            _partUnder = under;
            RebuildOverlay();
            return true;
        }

        internal bool PartPickDown(Point p)
        {
            if (_partPick is not { } pick) return false;
            PartPickMove(p);
            if (_partUnder is not { } id) return true;
            CancelPointPick();
            pick.Done(id);
            return true;
        }

        private void AppendPartPick(Model3DGroup g)
        {
            if (_partUnder == null || !_items.TryGetValue(_partUnder, out var it) || it.Model.Bounds.IsEmpty) return;
            var amber = new EmissiveMaterial(new SolidColorBrush(JointAmber));
            var box = new Model3DGroup();
            foreach (var (a, c) in BoxEdges(it.Model.Bounds)) box.Children.Add(new GeometryModel3D(Edge(a, c, 0.001), amber));
            box.Transform = new MatrixTransform3D(ExplodedMatrix(it.Object.Id, it.Current));
            g.Children.Add(box);
        }
    }
}
