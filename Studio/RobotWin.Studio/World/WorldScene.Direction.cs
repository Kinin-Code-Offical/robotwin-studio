using System;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [ui-agac-ortam] A direction drawn in the view while its row is picked in the scene tree: the light's (from the sky
    /// towards the ground), the wind's (where it blows) or gravity's. One arrow over the view's middle, its length a quarter
    /// of the camera's distance.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _directionLayer = new ModelVisual3D();

        /// <summary>Whether a direction arrow is drawn now.</summary>
        public bool DirectionShown => _directionLayer.Content != null;

        /// <summary>Draws an arrow along a direction through the view's middle; null takes it away.</summary>
        public void ShowDirection(Vec3? along, Color colour)
        {
            if (!_view.Children.Contains(_directionLayer)) _view.Children.Add(_directionLayer);
            if (along is not { } v || v.Length < 1e-9)
            {
                _directionLayer.Content = null;
                return;
            }

            var dir = v / v.Length;
            double len = Math.Max(0.05, _distance * 0.25), r = len * 0.012;
            var a = new Point3D(_target.X - dir.X * len / 2, _target.Y - dir.Y * len / 2, _target.Z + len * 0.4 - dir.Z * len / 2);
            var b = new Point3D(a.X + dir.X * len, a.Y + dir.Y * len, a.Z + dir.Z * len);
            var headBase = new Point3D(b.X - dir.X * r * 7, b.Y - dir.Y * r * 7, b.Z - dir.Z * r * 7);
            var mat = M.Matte(colour);
            var g = new Model3DGroup();
            g.Children.Add(new GeometryModel3D(Edge(a, headBase, r), mat));
            g.Children.Add(new GeometryModel3D(Cone(headBase, new Vector3D(dir.X, dir.Y, dir.Z), r * 3.2, r * 7), mat));
            _directionLayer.Content = g;
        }
    }
}
