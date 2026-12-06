using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [kumas-zar] A cloth or a sheet is drawn as its particles stand: while the world runs, the sheet the physics has
    /// (CoreSim Mechanics/Cloth.cs: its Nx × Ny grid, two triangles a cell, world positions); in a replay, the one recorded.
    /// Its starting box is hidden meanwhile (its placement scaled to nothing, as a flexible body's straight box is; emptying
    /// its visual stalled the snapshot, which waits for every part's model) and is placed again when the world stops. Both
    /// faces take the part's material: a new frozen mesh each frame in a visual of its own, as the liquids are.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _clothVisual = new ModelVisual3D();
        private readonly Dictionary<(int, int), Int32Collection> _clothIndices = new Dictionary<(int, int), Int32Collection>();

        private Int32Collection ClothTriangles(int nx, int ny)
        {
            if (_clothIndices.TryGetValue((nx, ny), out var idx)) return idx;
            idx = new Int32Collection((nx - 1) * (ny - 1) * 6);
            for (int i = 0; i + 1 < nx; i++)
                for (int j = 0; j + 1 < ny; j++)
                {
                    int a = i * ny + j, b = (i + 1) * ny + j, c = (i + 1) * ny + j + 1, d = i * ny + j + 1;
                    idx.Add(a);
                    idx.Add(b);
                    idx.Add(c);
                    idx.Add(a);
                    idx.Add(c);
                    idx.Add(d);
                }

            idx.Freeze();
            return _clothIndices[(nx, ny)] = idx;
        }

        // [per-kilit] The sheets as the run has them (their particles' places), taken while the gate is held; their meshes are
        // built from it after the gate is given back (BuildCloths, from the frame).
        private readonly List<(Item It, float[] Xyz, int Nx, int Ny)> _clothTake = new List<(Item, float[], int, int)>();
        private bool _clothTaken;

        private void UpdateCloths(WorldPhysics? physics)
        {
            TakeCloths(physics);
            if (!_inFrame) BuildCloths();
        }

        private void TakeCloths(WorldPhysics? physics)
        {
            _clothTake.Clear();
            _clothTaken = World != null;
            if (World == null) return;
            foreach (var it in _items.Values)
            {
                var o = it.Object;
                if (!WorldPhysics.IsCloth(o)) continue;
                float[]? xyz = null;
                int nx = 0, ny = 0;
                if (Playback is { } pb)
                {
                    if (pb.ClothAt(o.Id) is { } rec) (xyz, nx, ny) = rec;
                }
                else if (physics?.ClothOf(o.Id) is { } sheet)
                {
                    var ps = sheet.Positions;
                    nx = sheet.Nx;
                    ny = sheet.Ny;
                    xyz = new float[ps.Count * 3];
                    for (int k = 0; k < ps.Count; k++)
                    {
                        xyz[3 * k] = (float)ps[k].X;
                        xyz[3 * k + 1] = (float)ps[k].Y;
                        xyz[3 * k + 2] = (float)ps[k].Z;
                    }
                }

                if (xyz == null || nx < 2 || ny < 2 || xyz.Length != 3 * nx * ny) continue;
                _clothTake.Add((it, xyz, nx, ny));
                it.Current = Hidden;   // its starting box steps aside while the sheet is drawn (placed again when stopped)
            }
        }

        /// <summary>[per-kilit] The sheets the frame took, as meshes (no gate held).</summary>
        private void BuildCloths()
        {
            if (!_clothTaken) return;
            _clothTaken = false;
            Model3DGroup? group = null;
            foreach (var (it, xyz, nx, ny) in _clothTake)
            {
                var points = new Point3DCollection(nx * ny);
                for (int k = 0; k < nx * ny; k++) points.Add(new Point3D(xyz[3 * k], xyz[3 * k + 1], xyz[3 * k + 2]));
                points.Freeze();
                var mesh = new MeshGeometry3D { Positions = points, TriangleIndices = ClothTriangles(nx, ny) };   // WPF shades it smooth from its triangles
                mesh.Freeze();
                // copies of the part's materials: the part's own are tinted and highlighted later, and freezing them broke that
                var (front, back) = MaterialOf(it.Model.Body);
                var f = front.CloneCurrentValue();
                var bk = (back ?? front).CloneCurrentValue();
                (group ??= new Model3DGroup()).Children.Add(new GeometryModel3D(mesh, f) { BackMaterial = bk });
            }

            _clothTake.Clear();
            if (group != null)
            {
                if (group.CanFreeze) group.Freeze();
                _clothVisual.Content = group;
                if (!_view.Children.Contains(_clothVisual)) _view.Children.Add(_clothVisual);
            }
            else if (_clothVisual.Content != null) _clothVisual.Content = null;
        }
    }
}
