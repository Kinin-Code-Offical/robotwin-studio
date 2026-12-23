using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [hull] Collision shapes view (Görünüm → Çarpışma şekilleri): every rigid body of the physics
    /// drawn as the engine sees it — box, sphere, cylinder or the convex hull of the part's model —
    /// translucent over the models and following the bodies while the world runs.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _collisionVisual = new ModelVisual3D();
        private readonly List<(string BodyId, MatrixTransform3D Transform)> _collisionBodies = new List<(string, MatrixTransform3D)>();
        private IEngineView? _collisionOf;
        private bool _collisionAttached;

        /// <summary>[d10-3] An object's built 3D model (its pieces in the object frame), or null when it has none.</summary>
        public ObjectModel? ModelOf(string objectId) => _items.TryGetValue(objectId, out var it) ? it.Model : null;

        /// <summary>Shows the bodies of <paramref name="world"/>, or hides the view when null.</summary>
        public void SetCollisionShapes(IEngineView? world)
        {
            if (!_collisionAttached)
            {
                _view.Children.Add(_collisionVisual);
                _collisionAttached = true;
            }

            _collisionBodies.Clear();
            _collisionOf = world;
            if (world == null)
            {
                _collisionVisual.Content = null;
                return;
            }

            var group = new Model3DGroup();
            var moving = Material(Color.FromArgb(0x66, 0x3C, 0xD0, 0xFF));
            var fixedMat = Material(Color.FromArgb(0x55, 0xF2, 0xA3, 0x3B));
            foreach (var b in world.CollisionShapes())
            {
                var tf = new MatrixTransform3D(BodyMatrix(b.Position, b.Orientation));
                _collisionBodies.Add((b.BodyId, tf));
                if ((b.Cut ? PiecesMesh(b.Shapes) : b.Shapes.Count > 0 ? ShapeMesh(b.Shapes[0]) : null) is not { } mesh) continue;
                var mat = b.Fixed ? fixedMat : moving;
                group.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat, Transform = tf });
            }

            _collisionVisual.Content = group;
        }

        /// <summary>Moves the drawn shapes to the bodies' current poses; other bodies than those drawn (a part broke, a carton came) are drawn anew.</summary>
        public void UpdateCollisionShapes()
        {
            if (_collisionOf?.CollisionPoses() is not { } now) return;
            bool same = now.Count == _collisionBodies.Count;
            for (int i = 0; same && i < now.Count; i++) same = now[i].BodyId == _collisionBodies[i].BodyId;
            if (!same) SetCollisionShapes(_collisionOf);
            else
                for (int i = 0; i < now.Count; i++) _collisionBodies[i].Transform.Matrix = BodyMatrix(now[i].Position, now[i].Orientation);
        }

        public bool CollisionShapesShown => _collisionVisual.Content != null;

        /// <summary>[gas] A nozzle's jet for this frame (exhaust, water or cold gas particles).</summary>
        public void Jet(Point3D at, Vector3D dir, double speed, double massFlow, Assembly3D.ParticleKind kind, double dt) =>
            _effects.EmitJet(at, dir, speed, massFlow, kind, dt);

        private static Material Material(Color c)
        {
            var mat = new MaterialGroup { Children = { new DiffuseMaterial(new SolidColorBrush(c)), new EmissiveMaterial(new SolidColorBrush(Color.FromArgb((byte)(c.A / 2), c.R, c.G, c.B))) } };
            mat.Freeze();
            return mat;
        }

        private static Matrix3D BodyMatrix(Vec3 at, Quat q)
        {
            var m = Matrix3D.Identity;
            m.Scale(new Vector3D(1.004, 1.004, 1.004));   // a hair outside the model's own surface: no z-fighting
            m.Rotate(new Quaternion(q.X, q.Y, q.Z, q.W));
            m.Translate(new Vector3D(at.X, at.Y, at.Z));
            return m;
        }

        /// <summary>The collision shape as a mesh in the body frame.</summary>
        /// <summary>A concave body's convex pieces in one mesh (body frame): the tray's floor and walls, the tube's wedges.</summary>
        private static MeshGeometry3D? PiecesMesh(IReadOnlyList<ShapeReading> pieces)
        {
            var mesh = new MeshGeometry3D();
            foreach (var p in pieces)
            {
                if (p.Vertices.Count < 4) continue;
                var hull = ConvexHull.Compute(p.Vertices);
                if (hull.IsDegenerate) continue;
                var hm = hull.ToMesh();
                // shrink each piece a hair towards its centre so the seams between pieces show
                var c = Vec3.Zero;
                foreach (var v in hm.Vertices) c += v;
                c /= hm.Vertices.Count;
                for (int i = 0; i + 2 < hm.Indices.Count; i += 3)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        var v = c + (hm.Vertices[hm.Indices[i + k]] - c) * 0.985;
                        mesh.Positions.Add(new Point3D(v.X, v.Y, v.Z));
                        mesh.TriangleIndices.Add(mesh.Positions.Count - 1);
                    }
                }
            }

            return mesh.Positions.Count == 0 ? null : Frozen(mesh);
        }

        private static MeshGeometry3D? ShapeMesh(ShapeReading s)
        {
            switch (s.Kind)
            {
                case ShapeKind.Box:
                {
                    var h = s.HalfExtents;
                    return Frozen(M.Box(0, 0, 0, 2 * h.X, 2 * h.Y, 2 * h.Z));
                }

                case ShapeKind.Sphere:
                    return Frozen(M.Sphere(s.Radius, 0, 0, 0, 20));
                case ShapeKind.Cylinder:
                    return Frozen(M.Cylinder(s.Radius, 2 * s.HalfHeight, 2, 40));
                case ShapeKind.ConvexHull:
                case ShapeKind.Points:
                {
                    if (s.Vertices.Count < 4) return null;
                    var hull = ConvexHull.Compute(s.Vertices);
                    if (hull.IsDegenerate) return null;
                    var hm = hull.ToMesh();
                    var mesh = new MeshGeometry3D();
                    // Flat-shaded: each triangle its own corners, so the hull's facets read as facets.
                    for (int i = 0; i + 2 < hm.Indices.Count; i += 3)
                    {
                        for (int k = 0; k < 3; k++)
                        {
                            var v = hm.Vertices[hm.Indices[i + k]];
                            mesh.Positions.Add(new Point3D(v.X, v.Y, v.Z));
                            mesh.TriangleIndices.Add(mesh.Positions.Count - 1);
                        }
                    }

                    return Frozen(mesh);
                }

                default:
                    return null;
            }
        }

        private static MeshGeometry3D Frozen(MeshGeometry3D m)
        {
            m.Freeze();
            return m;
        }
    }
}
