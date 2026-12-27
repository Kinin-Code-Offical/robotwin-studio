using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Models3D;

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
            if (!WorldPhysics.IsFlexible(o) && !WorldPhysics.IsHinged(o)) return;   // [canli-mentese] a living-hinged part folds as its pieces
            if (WorldPhysics.FlexPieceSizes(o) is not { } sizes) return;   // [flex-plate] a beam's pieces, or a plate's lattice
            var (front, back) = MaterialOf(it.Model.Body);
            group.Children.Remove(it.Model.Body);
            it.FlexHolder = new Model3DGroup { Transform = new MatrixTransform3D() };
            it.FlexHolder.Children.Add(it.Model.Body);
            group.Children.Insert(0, it.FlexHolder);
            it.FlexGroup = group;
            it.FlexFront = front;
            it.FlexBack = back;
            CutFlexParts(it, group, sizes);
        }

        /// <summary>[oto-incelik] A flexible body's pieces in its model, so many as <paramref name="sizes"/>: a replay's may be finer than the world's own.</summary>
        private static void CutFlexParts(Item it, Model3DGroup group, List<Vec3> sizes)
        {
            var o = it.Object;
            foreach (var old in it.FlexModels ?? new List<GeometryModel3D>()) group.Children.Remove(old);
            foreach (var old in it.FlexMore) group.Children.Remove(old.Model);
            it.FlexParts = new List<MatrixTransform3D>();
            it.FlexModels = new List<GeometryModel3D>();
            it.FlexMore.Clear();
            it.FlexHinges.Clear();
            it.FlexOwn.Clear();
            var finish = SurfaceLook.Finish(o, ObjectModels.ParseColor(o.Color, ObjectModels.MaterialColor(o.Material)), it.Model.Heat);
            var rest = WorldPhysics.FlexCurve(o) == null ? WorldPhysics.FlexRestPieces(o) : null;   // (a pattern runs on from piece to piece)
            var shapes = FlexShape.Pieces(o, sizes);
            for (int i = 0; i < shapes.Count; i++)
            {
                var transform = new MatrixTransform3D(Hidden);
                var place = rest != null && i < rest.Count ? new Vector3D(rest[i].Position.X, rest[i].Position.Y, rest[i].Position.Z) : default;
                void Put(MeshGeometry3D mesh, Transform3D where)
                {
                    var faces = finish?.Invoke(mesh, place) ?? new List<GeometryModel3D> { new GeometryModel3D(mesh, it.FlexFront) { BackMaterial = it.FlexBack } };
                    foreach (var face in faces)
                    {
                        face.Transform = where;
                        group.Children.Add(face);
                        it.FlexOwn[face] = face.Material;
                        if (it.FlexModels!.Count == i) it.FlexModels.Add(face);
                        else it.FlexMore.Add((face, i));
                    }
                }

                Put(shapes[i].Mesh.ToGeometry(0.001), transform);
                foreach (var flap in shapes[i].Flaps)
                {
                    var (hinge, turn) = WingModels.Hinge(flap);
                    Put(flap.Mesh.ToGeometry(0.001), new Transform3DGroup { Children = { turn, transform } });
                    it.FlexHinges.Add(hinge);
                }

                it.FlexParts.Add(transform);
            }
        }

        private DateTime _flexFrameAt;

        /// <summary>
        /// [flex] [mesh-bolge] The box a body is drawn in now (its own frame): a bending or split body's pieces where they
        /// are shown while it runs; its model's box otherwise.
        /// </summary>
        private static Rect3D ShownBounds(Item it)
        {
            if (it.FlexParts == null || it.FlexModels == null || it.FlexHolder?.Transform is not MatrixTransform3D holder || !holder.Matrix.IsAffine || holder.Matrix.M11 != 0)
                return MachineBox(it) ?? it.Model.Bounds;   // stopped: the one model
            var box = Rect3D.Empty;
            for (int i = 0; i < it.FlexParts.Count && i < it.FlexModels.Count; i++)
            {
                var m = it.FlexParts[i].Matrix;
                if (m.M11 == 0 && m.M22 == 0 && m.M33 == 0) continue;   // a hidden piece
                if (it.FlexModels[i].Geometry is { } g) box.Union(new MatrixTransform3D(m).TransformBounds(g.Bounds));
            }

            foreach (var band in it.RegionBands ?? new List<RegionBand>())
                box.Union(band.Geometry.Bounds);
            return box.IsEmpty ? it.Model.Bounds : box;
        }

        /// <summary>[kol-cerceve] A robot arm, a gripper or another machine of a cell reaches out of the box it stands in: the box of its pieces where they are now.</summary>
        private static Rect3D? MachineBox(Item it) =>
            it.Model.Instance != null && CellParts.IsCellPart(it.Object.PartId) && it.Model.Body.Bounds is { IsEmpty: false } now ? now : null;

        /// <summary>[flex] A selected body that bends or splits: its frame drawn again where its pieces went (ten times a second at most).</summary>
        private void FollowSelectedPieces()
        {
            if (DateTime.UtcNow - _flexFrameAt < TimeSpan.FromMilliseconds(100)) return;
            foreach (var id in SelectedAll)
            {
                if (!_items.TryGetValue(id, out var it) || it.FlexParts == null) continue;
                _flexFrameAt = DateTime.UtcNow;
                RebuildOverlay();
                return;
            }
        }

        private void UpdateFlex(IEngineView? run)
        {
            FollowSelectedPieces();
            foreach (var it in _items.Values)
            {
                if (it.FlexParts == null || it.FlexHolder == null) continue;
                if (it.RegionBands != null)
                {
                    UpdateRegionParts(it, run);   // [mesh-bolge] World/WorldScene.Regions.cs
                    continue;
                }

                // a replay bends it as recorded; a running world as its physics has it now
                var pieces = Playback != null ? Playback.FlexPiecesLocal(it.Object.Id) : run?.FlexPiecesLocal(it.Object.Id);
                if (Playback != null && pieces != null && pieces.Count != it.FlexParts.Count && it.FlexGroup is { } drawn && WorldPhysics.FlexPieceSizes(it.Object, pieces.Count) is { } cut) CutFlexParts(it, drawn, cut);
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
