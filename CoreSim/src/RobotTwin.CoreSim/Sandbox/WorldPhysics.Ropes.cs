using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [dr-ip-makara] The world's mechanical ropes (<see cref="WorldRope"/>) as the rigid solver's tethers wrapped round their
    /// parts (Mechanics/PhysicsScene.Ropes.cs). Their stiffness is the rope's E·A over its length; a wrap with no side given
    /// takes the one that bends the rope round the part rather than through it; a rope with no length is laid just taut.
    /// Built with the rest of the world, so the app's run and the headless runner have the same ropes.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private readonly Dictionary<string, SceneTether> _ropes = new Dictionary<string, SceneTether>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A point in a world object's own frame as a point in its body's frame, and the body; null when it has none.</summary>
        private (SceneBody Body, Vec3 Local)? OnBody(string objectId, Vec3 objectLocal)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Body == null || PoseOf(objectId) is not { } pose) return null;
            var world = pose.Position + pose.Orientation.Rotate(objectLocal);
            return (it.Body, it.Body.Orientation.InverseRotate(world - it.Body.Position));
        }

        private void BuildRopes(WorldDocument world)
        {
            foreach (var old in _ropes.Values) Scene.Tethers.Remove(old);
            _ropes.Clear();
            if (world.Ropes == null) return;
            foreach (var rope in world.Ropes)
            {
                SceneBody? bodyA = null, bodyB = null;
                Vec3 localA = new Vec3(rope.A.X, rope.A.Y, rope.A.Z), localB = new Vec3(rope.B.X, rope.B.Y, rope.B.Z);
                if (!string.IsNullOrEmpty(rope.A.ObjectId))
                {
                    if (OnBody(rope.A.ObjectId, localA) is not { } a) continue;
                    (bodyA, localA) = a;
                }

                if (!string.IsNullOrEmpty(rope.B.ObjectId))
                {
                    if (OnBody(rope.B.ObjectId, localB) is not { } b) continue;
                    (bodyB, localB) = b;
                }

                var tether = new SceneTether(bodyA, localA, bodyB, localB);
                var centres = new List<Vec3>();
                var axes = new List<Vec3>();
                bool whole = true;
                foreach (var w in rope.Wraps)
                {
                    if (!_items.TryGetValue(w.ObjectId, out var it) || it.Body == null || PoseOf(w.ObjectId) is not { } pose)
                    {
                        whole = false;
                        break;
                    }

                    var body = it.Body;
                    var o = it.Object;
                    var centre = pose.Position + pose.Orientation.Rotate(new Vec3(w.X, w.Y, w.Z));
                    var axis = pose.Orientation.Rotate(new Vec3(w.AxisX, w.AxisY, w.AxisZ)).Normalized();
                    if (axis.LengthSquared < 0.5) axis = pose.Orientation.Rotate(Vec3.UnitZ);
                    double radius = w.Radius > 0 ? w.Radius : o.Shape == "cylinder" || o.Shape == "wheel" ? o.SizeX / 2 : 0.5 * Math.Min(o.SizeX, o.SizeY);
                    tether.Wraps.Add(new TetherWrap(body, body.Orientation.InverseRotate(centre - body.Position), body.Orientation.InverseRotate(axis),
                        Math.Max(1e-4, radius), w.Side >= 0 ? 1 : -1, w.Friction ?? WorldRopeWrap.DefaultFriction));
                    centres.Add(centre);
                    axes.Add(axis);
                }

                if (!whole) continue;

                // the side that bends it round each part: away from the straight line between its neighbours
                for (int i = 0; i < rope.Wraps.Count; i++)
                {
                    if (rope.Wraps[i].Side != 0) continue;
                    var prev = i == 0 ? tether.WorldA : centres[i - 1];
                    var next = i == rope.Wraps.Count - 1 ? tether.WorldB : centres[i + 1];
                    double turn = (next - prev).Cross(centres[i] - prev).Dot(axes[i]);
                    tether.Wraps[i].Side = turn > 0 ? -1 : 1;
                }

                double length = rope.Length > 0 ? rope.Length : Scene.MeasureWrapped(tether);
                if (!(length > 0) || !double.IsFinite(length)) continue;
                double area = Math.PI * rope.Diameter * rope.Diameter / 4;
                tether.Length = length;
                tether.Stiffness = Math.Max(1, rope.Modulus * area / length);
                tether.Damping = tether.Stiffness * 1e-3;   // a millisecond's
                Scene.Tethers.Add(tether);
                _ropes[rope.Id] = tether;
            }
        }

        /// <summary>[dr-ip-makara] A rope's pull now (N), averaged over the last step; null when there is no such rope.</summary>
        public double? RopeTension(string ropeId) => _ropes.TryGetValue(ropeId, out var t) ? t.Tension : null;

        /// <summary>[dr-ip-makara] A rope's way now (world points: its ends, and each arc round a part in eight); null when none.</summary>
        public IReadOnlyList<Vec3>? RopeWay(string ropeId) => _ropes.TryGetValue(ropeId, out var t) ? t.WayPoints : null;

        /// <summary>[dr-ip-makara] The angle a rope lies on each part it wraps (rad) and the pull on each side (N), in order.</summary>
        public IReadOnlyList<(double Angle, double TensionA, double TensionB)>? RopeWraps(string ropeId)
        {
            if (!_ropes.TryGetValue(ropeId, out var t)) return null;
            var list = new List<(double, double, double)>();
            foreach (var w in t.Wraps) list.Add((w.Angle, w.TensionA, w.TensionB));
            return list;
        }
    }
}
