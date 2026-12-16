using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [canli-kirilma] A part that broke, drawn as its pieces where the physics has them, each the mesh the cut left, in the part's own
    /// material; stopped, it is the whole part again.
    /// </summary>
    public sealed partial class WorldScene
    {
        private sealed class BrokenLook
        {
            public Model3DGroup Holder = null!;   // the whole part, put away
            public readonly List<(MeshModel Mesh, GeometryModel3D Model, MatrixTransform3D At)> Pieces = new List<(MeshModel, GeometryModel3D, MatrixTransform3D)>();
        }

        private readonly Dictionary<string, BrokenLook> _brokenLooks = new Dictionary<string, BrokenLook>(StringComparer.OrdinalIgnoreCase);

        private void UpdateBroken(WorldPhysics? physics)
        {
            // a replay's pieces as they were recorded, a running world's as its physics has them now
            var broken = Playback is { } shown ? shown.BrokenIds : physics?.Breaks.Select(b => b.ObjectId).Distinct().ToList() ?? (IReadOnlyList<string>)Array.Empty<string>();
            List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? Pieces(string id)
            {
                if (Playback is not { } replay) return physics?.PiecesLocal(id);
                if (replay.BrokenAt(id) is not { } world || replay.PoseOf(id) is not { } pose) return null;
                var back = pose.Orientation.Conjugate;
                return world.Select(p => (p.Mesh, back.Rotate(p.Position - pose.Position), (back * p.Orientation).Normalized())).ToList();
            }

            foreach (var id in _brokenLooks.Keys.Where(id => !broken.Contains(id, StringComparer.OrdinalIgnoreCase) || Pieces(id) == null).ToList()) Mend(id);
            foreach (string id in broken)
            {
                if (Pieces(id) is not { } pieces || !_items.TryGetValue(id, out var it) || it.Visual.Content is not Model3DGroup group) continue;
                if (!_brokenLooks.TryGetValue(id, out var look) || !group.Children.Contains(look.Holder))
                {
                    look = _brokenLooks[id] = new BrokenLook { Holder = new Model3DGroup { Transform = new MatrixTransform3D(Hidden) } };
                    foreach (var child in group.Children.ToList())
                    {
                        group.Children.Remove(child);
                        look.Holder.Children.Add(child);
                    }

                    group.Children.Add(look.Holder);
                }

                if (look.Pieces.Count != pieces.Count || look.Pieces.Where((p, i) => !ReferenceEquals(p.Mesh, pieces[i].Mesh)).Any())
                {
                    // it broke, or broke again
                    foreach (var p in look.Pieces) group.Children.Remove(p.Model);
                    look.Pieces.Clear();
                    var (front, back) = MaterialOf(it.Model.Body);
                    foreach (var (mesh, _, _) in pieces)
                    {
                        var at = new MatrixTransform3D();
                        var model = new GeometryModel3D(Triangles(mesh, Enumerable.Range(0, mesh.TriangleCount)), front) { BackMaterial = back, Transform = at };
                        group.Children.Add(model);
                        look.Pieces.Add((mesh, model, at));
                    }
                }

                for (int i = 0; i < pieces.Count; i++)
                {
                    var (_, position, turn) = pieces[i];
                    var m = Matrix3D.Identity;
                    m.Rotate(new Quaternion(turn.X, turn.Y, turn.Z, turn.W));
                    m.Translate(new Vector3D(position.X, position.Y, position.Z));
                    look.Pieces[i].At.Matrix = m;
                }
            }
        }

        /// <summary>[secim-cizgi] An object's frame in its own axes: its box, or each piece's where it broke.</summary>
        private IEnumerable<(Point3D, Point3D)> FrameOf(Item it, Rect3D whole)
        {
            if (!_brokenLooks.TryGetValue(it.Object.Id, out var look) || look.Pieces.Count == 0) return BoxEdges(whole);
            return look.Pieces.SelectMany(p => BoxEdges(p.Model.Geometry.Bounds).Select(e => (p.At.Matrix.Transform(e.Item1), p.At.Matrix.Transform(e.Item2))));
        }

        /// <summary>The whole part again.</summary>
        private void Mend(string id)
        {
            if (!_brokenLooks.Remove(id, out var look) || !_items.TryGetValue(id, out var it) || it.Visual.Content is not Model3DGroup group || !group.Children.Contains(look.Holder)) return;
            foreach (var p in look.Pieces) group.Children.Remove(p.Model);
            group.Children.Remove(look.Holder);
            foreach (var child in look.Holder.Children.ToList())
            {
                look.Holder.Children.Remove(child);
                group.Children.Add(child);
            }
        }
    }
}
