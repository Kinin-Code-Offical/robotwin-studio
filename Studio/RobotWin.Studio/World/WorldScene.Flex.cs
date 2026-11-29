using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [flex] A flexible body bends on screen as it bends in the physics: its pieces are in its model from the start, and
    /// while the world runs they are drawn where the physics has them in the body's frame (CoreSim
    /// Sandbox/WorldPhysics.Flex.cs) in place of the one straight box; stopped, it is the straight part again. Only
    /// transforms change from frame to frame, as with a servo's horn, so every renderer follows.
    /// </summary>
    public sealed partial class WorldScene
    {
        private static readonly Matrix3D Hidden = new Matrix3D(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

        /// <summary>The model's group for a flexible body: the straight body in a holder, then its pieces (hidden until it runs).</summary>
        private void AddFlexParts(Item it, Model3DGroup group)
        {
            var o = it.Object;
            if (!WorldPhysics.IsFlexible(o)) return;
            var sizes = WorldPhysics.FlexPieceSizes(o);   // [flex-plate] a beam's pieces, or a plate's lattice
            if (sizes == null) return;
            var (front, back) = MaterialOf(it.Model.Body);
            group.Children.Remove(it.Model.Body);
            it.FlexHolder = new Model3DGroup { Transform = new MatrixTransform3D() };
            it.FlexHolder.Children.Add(it.Model.Body);
            group.Children.Insert(0, it.FlexHolder);
            it.FlexParts = new List<MatrixTransform3D>();
            bool rod = WorldPhysics.IsFlexRod(o);   // [flex-rod] round pieces along its axis
            bool wing = WorldPhysics.IsFlexWing(o);   // [flex-wing] slices of its own skin
            double y = -o.SizeY / 2;
            foreach (var s in sizes)
            {
                var transform = new MatrixTransform3D(Hidden);
                MeshGeometry3D mesh;
                if (wing)
                {
                    mesh = WingModels.PieceMesh(o, y, y + s.Y, y + s.Y / 2);
                    y += s.Y;
                }
                else
                {
                    mesh = rod ? Assembly3D.Mesh.Cylinder(s.X / 2, s.Z, 2) : Assembly3D.Mesh.Box(0, 0, 0, s.X, s.Y, s.Z);
                }

                group.Children.Add(new GeometryModel3D(mesh, front) { BackMaterial = back, Transform = transform });
                it.FlexParts.Add(transform);
            }
        }

        private void UpdateFlex(WorldPhysics? physics)
        {
            foreach (var it in _items.Values)
            {
                if (it.FlexParts == null || it.FlexHolder == null) continue;
                // a replay bends it as recorded; a running world as its physics has it now
                var pieces = Playback != null ? Playback.FlexPiecesLocal(it.Object.Id) : physics?.FlexPiecesLocal(it.Object.Id);
                if (pieces == null || pieces.Count != it.FlexParts.Count)
                {
                    // [shell] stopped, a curved body is drawn along its arc (its straight box is the uncurved part)
                    var rest = WorldPhysics.FlexRadius(it.Object) != 0 ? WorldPhysics.FlexRestPieces(it.Object) : null;
                    if (rest != null && rest.Count == it.FlexParts.Count)
                    {
                        ((MatrixTransform3D)it.FlexHolder.Transform).Matrix = Hidden;
                        for (int i = 0; i < rest.Count; i++)
                        {
                            var (at, turn) = rest[i];
                            var r = Matrix3D.Identity;
                            r.Rotate(new Quaternion(turn.X, turn.Y, turn.Z, turn.W));
                            r.Translate(new Vector3D(at.X, at.Y, at.Z));
                            it.FlexParts[i].Matrix = r;
                        }

                        continue;
                    }

                    ((MatrixTransform3D)it.FlexHolder.Transform).Matrix = Matrix3D.Identity;
                    foreach (var part in it.FlexParts) part.Matrix = Hidden;
                    continue;
                }

                ((MatrixTransform3D)it.FlexHolder.Transform).Matrix = Hidden;
                for (int i = 0; i < pieces.Count; i++)
                {
                    var (position, orientation, _) = pieces[i];
                    var m = Matrix3D.Identity;
                    m.Rotate(new Quaternion(orientation.X, orientation.Y, orientation.Z, orientation.W));
                    m.Translate(new Vector3D(position.X, position.Y, position.Z));
                    it.FlexParts[i].Matrix = m;
                }
            }
        }

        /// <summary>The first surface material in a model (the part's own colour and finish), for its pieces.</summary>
        private static (Material Front, Material? Back) MaterialOf(Model3D model)
        {
            if (model is GeometryModel3D g && g.Material != null && g.Material is not EmissiveMaterial) return (g.Material, g.BackMaterial);
            if (model is Model3DGroup group)
                foreach (var child in group.Children)
                    if (MaterialOf(child) is var found && found.Front is not EmissiveMaterial && !ReferenceEquals(found.Front, Fallback)) return found;
            return (Fallback, null);
        }

        private static readonly Material Fallback = new DiffuseMaterial(Brushes.Gray);
    }
}
