using System;
using System.Collections.Generic;
using System.Linq;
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
            it.FlexParts = new List<MatrixTransform3D>();
            it.FlexModels = new List<GeometryModel3D>();
            bool rod = WorldPhysics.IsFlexRod(o);   // [flex-rod] round pieces along its axis
            bool wing = WorldPhysics.IsFlexWing(o);   // [flex-wing] slices of its own skin
            var curve = wing ? null : WorldPhysics.FlexCurve(o);   // [shell] a curved body's pieces bent with it (a hook's, a ring's too)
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
                    mesh = curve is { } c ? CurvedPiece(s, c.Along, c.Toward, c.Radius, rod)
                        : rod ? Assembly3D.Mesh.Cylinder(s.X / 2, s.Z, 2)
                        : Assembly3D.Mesh.Box(0, 0, 0, s.X, s.Y, s.Z);
                }

                var piece = new GeometryModel3D(mesh, it.FlexFront) { BackMaterial = it.FlexBack, Transform = transform };
                group.Children.Add(piece);
                it.FlexParts.Add(transform);
                it.FlexModels.Add(piece);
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
                return it.Model.Bounds;   // stopped: the one model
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

        private void UpdateFlex(WorldPhysics? physics)
        {
            FollowSelectedPieces();
            foreach (var it in _items.Values)
            {
                if (it.FlexParts == null || it.FlexHolder == null) continue;
                if (it.RegionBands != null)
                {
                    UpdateRegionParts(it, physics);   // [mesh-bolge] World/WorldScene.Regions.cs
                    continue;
                }

                // a replay bends it as recorded; a running world as its physics has it now
                var pieces = Playback != null ? Playback.FlexPiecesLocal(it.Object.Id) : physics?.FlexPiecesLocal(it.Object.Id);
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

        /// <summary>
        /// [shell] A piece of a curved body drawn bent with the body's own radius, its ends on the arc's normals, so neighbouring
        /// pieces meet on the curve. Drawn as flat boxes tangent to the arc, each seam opened a wedge on the convex face. A
        /// round one (a hook, a ring) is a bent length of rod, shaded round.
        /// </summary>
        private static MeshGeometry3D CurvedPiece(Vec3 size, int along, int toward, double radius, bool round = false)
        {
            const int n = 8;
            static double Of(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
            int other = 3 - along - toward;
            double l = Of(size, along), t = Of(size, toward), w = Of(size, other);
            double sign = Math.Sign(radius), r = Math.Abs(radius);
            Point3D At(double a, double d, double c)
            {
                // a along the arc, d toward its centre's side, c across: on the concentric arc of radius r − d
                double dn = sign * d, angle = a / r;
                var v = new double[3];
                v[along] = (r - dn) * Math.Sin(angle);
                v[toward] = sign * (r - (r - dn) * Math.Cos(angle));
                v[other] = c;
                return new Point3D(v[0], v[1], v[2]);
            }

            var m = new MeshGeometry3D();
            if (round)
            {
                // rings of the rod's section along the arc, each vertex's normal out from the arc's centreline (smooth round)
                const int around = 20;
                double rr = t / 2;
                int Ring(double a)
                {
                    int first = m.Positions.Count;
                    var centre = At(a, 0, 0);
                    for (int j = 0; j < around; j++)
                    {
                        double phi = 2 * Math.PI * j / around;
                        var p = At(a, rr * Math.Cos(phi), rr * Math.Sin(phi));
                        var normal = p - centre;
                        normal.Normalize();
                        m.Positions.Add(p);
                        m.Normals.Add(normal);
                    }

                    return first;
                }

                int previous = Ring(-l / 2);
                for (int k = 1; k <= n; k++)
                {
                    int next = Ring(-l / 2 + l * k / n);
                    for (int j = 0; j < around; j++)
                    {
                        int j1 = (j + 1) % around;
                        int a0 = previous + j, a1 = previous + j1, b0 = next + j, b1 = next + j1;
                        var outward = m.Normals[a0];
                        bool turn = Vector3D.DotProduct(Vector3D.CrossProduct(m.Positions[b0] - m.Positions[a0], m.Positions[b1] - m.Positions[a0]), outward) < 0;
                        foreach (int index in turn ? new[] { a0, b1, b0, a0, a1, b1 } : new[] { a0, b0, b1, a0, b1, a1 }) m.TriangleIndices.Add(index);
                    }

                    previous = next;
                }

                foreach (double a in new[] { -l / 2, l / 2 })
                {
                    // the ends: a fan round the section's centre, facing along the arc
                    var centre = At(a, 0, 0);
                    var outward = At(a + Math.Sign(a) * 1e-4, 0, 0) - centre;
                    outward.Normalize();
                    int hub = m.Positions.Count;
                    m.Positions.Add(centre);
                    m.Normals.Add(outward);
                    for (int j = 0; j < around; j++)
                    {
                        double phi = 2 * Math.PI * j / around;
                        m.Positions.Add(At(a, rr * Math.Cos(phi), rr * Math.Sin(phi)));
                        m.Normals.Add(outward);
                    }

                    for (int j = 0; j < around; j++)
                    {
                        int p1 = hub + 1 + j, p2 = hub + 1 + (j + 1) % around;
                        bool turn = Vector3D.DotProduct(Vector3D.CrossProduct(m.Positions[p1] - centre, m.Positions[p2] - centre), outward) < 0;
                        foreach (int index in turn ? new[] { hub, p2, p1 } : new[] { hub, p1, p2 }) m.TriangleIndices.Add(index);
                    }
                }

                m.Freeze();
                return m;
            }

            void Quad(Point3D p0, Point3D p1, Point3D p2, Point3D p3, Vector3D outward)
            {
                if (Vector3D.DotProduct(Vector3D.CrossProduct(p1 - p0, p2 - p0), outward) < 0) (p1, p3) = (p3, p1);   // face out
                var normal = Vector3D.CrossProduct(p1 - p0, p2 - p0);
                normal.Normalize();
                int i = m.Positions.Count;
                foreach (var p in new[] { p0, p1, p2, p3 })
                {
                    m.Positions.Add(p);
                    m.Normals.Add(normal);
                }

                foreach (int k in new[] { 0, 1, 2, 0, 2, 3 }) m.TriangleIndices.Add(i + k);
            }

            var corners = new[] { (D: -t / 2, C: -w / 2), (D: t / 2, C: -w / 2), (D: t / 2, C: w / 2), (D: -t / 2, C: w / 2) };
            for (int k = 0; k < n; k++)
            {
                double a0 = -l / 2 + l * k / n, a1 = -l / 2 + l * (k + 1) / n, am = (a0 + a1) / 2;
                var mid = At(am, 0, 0);
                for (int c = 0; c < 4; c++)
                {
                    var (d0, c0) = corners[c];
                    var (d1, c1) = corners[(c + 1) % 4];
                    Quad(At(a0, d0, c0), At(a1, d0, c0), At(a1, d1, c1), At(a0, d1, c1), At(am, (d0 + d1) / 2, (c0 + c1) / 2) - mid);
                }
            }

            foreach (double a in new[] { -l / 2, l / 2 })
            {
                var p = corners.Select(x => At(a, x.D, x.C)).ToArray();
                Quad(p[0], p[1], p[2], p[3], At(a + Math.Sign(a) * 1e-4, 0, 0) - At(a, 0, 0));
            }

            m.Freeze();
            return m;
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
