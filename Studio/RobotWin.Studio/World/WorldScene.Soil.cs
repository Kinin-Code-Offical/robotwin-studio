using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [e-toprak] The soil dug out of the ground (CoreSim Mechanics/PhysicsScene.Soil.cs): each clump drawn where the physics has it,
    /// in the colour of the ground it came from. Read under the frame's gate, built after it (per-kilit).
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _clumpVisual = new ModelVisual3D();
        private List<Vec3>? _clumpsTaken;
        private Color _clumpColour = Color.FromRgb(0xD2, 0xBC, 0x8C);

        /// <summary>Takes the clumps' places (gate held).</summary>
        private void SoilFrame()
        {
            var scene = Session?.Physics?.Scene;
            var taken = new List<Vec3>();
            if (scene != null)
                foreach (var b in scene.SoilClumps)
                    taken.Add(b.Position);
            if (Session?.Physics?.TerrainRun?.SoilLayer is { } layer)
                _clumpColour = Color.FromRgb((byte)(layer.ColorArgb >> 16), (byte)(layer.ColorArgb >> 8), (byte)layer.ColorArgb);
            _clumpsTaken = taken;
            if (!_inFrame) BuildClumps();
        }

        /// <summary>Builds the clumps' spheres from what the frame took (no gate held).</summary>
        private void BuildClumps()
        {
            if (_clumpsTaken is not { } taken) return;
            _clumpsTaken = null;
            if (taken.Count == 0)
            {
                if (_clumpVisual.Content != null) _clumpVisual.Content = null;
                return;
            }

            if (!_view.Children.Contains(_clumpVisual)) _view.Children.Add(_clumpVisual);
            var mesh = new MeshGeometry3D();
            foreach (var p in taken)
            {
                var one = Assembly3D.Mesh.Sphere(PhysicsScene.ClumpRadius, p.X, p.Y, p.Z, 8);
                int first = mesh.Positions.Count;
                foreach (var q in one.Positions) mesh.Positions.Add(q);
                foreach (var n in one.Normals) mesh.Normals.Add(n);
                foreach (int k in one.TriangleIndices) mesh.TriangleIndices.Add(first + k);
            }

            mesh.Freeze();
            var brush = new SolidColorBrush(_clumpColour);
            brush.Freeze();
            var model = new GeometryModel3D(mesh, new DiffuseMaterial(brush));
            model.Freeze();
            _clumpVisual.Content = model;
        }
    }
}
