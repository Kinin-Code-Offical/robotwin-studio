using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// [e-radyo-engel] A model's convex pieces as the physics split it (a hollow or L-shaped part is several), each as its
        /// own box in the object's frame (the frame its pose is of): its centre, half sizes and turn. Empty for a body of one
        /// primitive solid (a box, a cylinder, a sphere: the radio has their own shapes) or an object with no body.
        /// </summary>
        public IReadOnlyList<(Vec3 Centre, Vec3 Half, Quat Turn)> ConvexPieces(string objectId)
        {
            var list = new List<(Vec3, Vec3, Quat)>();
            if (PoseOf(objectId) is not { } pose) return list;
            var inverse = pose.Orientation.Conjugate;
            foreach (var b in BodiesOf(objectId))
            {
                var shapes = b.Pieces is { Length: > 0 } pieces ? pieces : b.EffectiveShape is { Kind: ShapeKind.ConvexHull or ShapeKind.Mesh or ShapeKind.Points } one ? new[] { one } : null;
                if (shapes == null) continue;
                foreach (var s in shapes)
                {
                    if (s.Vertices.Count == 0) continue;
                    var lo = new Vec3(s.Vertices.Min(v => v.X), s.Vertices.Min(v => v.Y), s.Vertices.Min(v => v.Z));
                    var hi = new Vec3(s.Vertices.Max(v => v.X), s.Vertices.Max(v => v.Y), s.Vertices.Max(v => v.Z));
                    var centre = b.Position + b.Orientation.Rotate((lo + hi) * 0.5);
                    list.Add((inverse.Rotate(centre - pose.Position), (hi - lo) * 0.5, inverse * b.Orientation));
                }
            }

            return list;
        }
    }
}
