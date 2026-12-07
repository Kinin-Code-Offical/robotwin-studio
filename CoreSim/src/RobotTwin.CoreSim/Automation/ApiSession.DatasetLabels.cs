using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [sentetik-veri] The labels a picture of the dataset carries beyond its boxes: the camera as a pinhole (OpenCV axes: x
    /// right, y down, z forward; K from the picture's width and its horizontal field of view), each object's 6D pose in it,
    /// parallel-gripper grasps from the object's solid (across a box's faces, a cylinder's diameter or length, a sphere), and
    /// what physics will do with it: the world copied and run on for a while, where each object ends up.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>A pinhole camera at the eye looking at the target: its axes in the world (OpenCV) and its focal length in pixels.</summary>
        private readonly struct PinholeCamera
        {
            public PinholeCamera(Vec3 eye, Vec3 target, double fovDeg, int w, int h)
            {
                var look = LookAt(eye, target);
                Eye = eye;
                Right = -look.Rotate(Vec3.UnitY);   // the body's y is left, its z up, its x forward
                Down = -look.Rotate(Vec3.UnitZ);
                Forward = look.Rotate(Vec3.UnitX);
                F = w / 2.0 / Math.Tan(fovDeg * Math.PI / 360);
                Cx = w / 2.0 - 0.5;
                Cy = h / 2.0 - 0.5;
            }

            public Vec3 Eye { get; }
            public Vec3 Right { get; }
            public Vec3 Down { get; }
            public Vec3 Forward { get; }
            public double F { get; }
            public double Cx { get; }
            public double Cy { get; }

            public double[] KValues => new[] { F, 0, Cx, 0, F, Cy, 0, 0, 1 };

            public JsonArray K => new JsonArray(KValues.Select(v => J.N(v)).ToArray());

            /// <summary>A world point in the camera's axes.</summary>
            public Vec3 ToCamera(Vec3 p)
            {
                var d = p - Eye;
                return new Vec3(d.Dot(Right), d.Dot(Down), d.Dot(Forward));
            }

            public Vec3 DirectionToCamera(Vec3 d) => new Vec3(d.Dot(Right), d.Dot(Down), d.Dot(Forward));

            /// <summary>Where a camera point falls in the picture (pixels; its centre at half a pixel).</summary>
            public (double U, double V) Project(Vec3 c) => (F * c.X / c.Z + Cx, F * c.Y / c.Z + Cy);

            /// <summary>The camera's pose in the world: its position and the rotation whose columns are its axes, as w, x, y, z.</summary>
            public JsonObject Pose => new JsonObject { ["position"] = J.V(Eye), ["quaternion_wxyz"] = Wxyz(FromColumns(Right, Down, Forward)) };
        }

        /// <summary>An object's 6D pose in the camera: the translation (m), the rotation (row-major 3 × 3 and w, x, y, z) and where its origin falls in the picture.</summary>
        private static JsonObject Pose6d(PinholeCamera cam, Vec3 position, Quat orientation)
        {
            var t = cam.ToCamera(position);
            Vec3 a = cam.DirectionToCamera(orientation.Rotate(Vec3.UnitX)), b = cam.DirectionToCamera(orientation.Rotate(Vec3.UnitY)), c = cam.DirectionToCamera(orientation.Rotate(Vec3.UnitZ));
            var (u, v) = cam.Project(t);
            return new JsonObject
            {
                ["t"] = J.V(t),
                ["R"] = new JsonArray(J.N(a.X), J.N(b.X), J.N(c.X), J.N(a.Y), J.N(b.Y), J.N(c.Y), J.N(a.Z), J.N(b.Z), J.N(c.Z)),
                ["quaternion_wxyz"] = Wxyz(FromColumns(a, b, c)),
                ["uv"] = new JsonArray(J.N(u), J.N(v))
            };
        }

        private static JsonArray Wxyz(Quat q) => new JsonArray(J.N(q.W), J.N(q.X), J.N(q.Y), J.N(q.Z));

        /// <summary>
        /// The object's solid in its own frame (the frame its pose is of, as world.describe gives it): the kind, its centre and
        /// turn there, and its size (a box's half extents, a cylinder's radius and half height along its z, a sphere's radius;
        /// a hull or a mesh by the half extents of its box in the solid's axes).
        /// </summary>
        private static JsonObject ShapeIn(SceneBody body, Vec3 objectPosition, Quat objectOrientation)
        {
            var inverse = objectOrientation.Conjugate;
            var o = new JsonObject
            {
                ["center"] = J.V(inverse.Rotate(body.Position - objectPosition)),
                ["quaternion_wxyz"] = Wxyz(inverse * body.Orientation)
            };
            var shape = body.EffectiveShape;
            if (shape == null) return o;
            o["kind"] = shape.Kind.ToString().ToLowerInvariant();
            switch (shape.Kind)
            {
                case ShapeKind.Box:
                    o["half_extents"] = J.V(shape.HalfExtents);
                    break;
                case ShapeKind.Cylinder:
                    o["radius"] = J.N(shape.Radius);
                    o["half_height"] = J.N(shape.HalfHeight);
                    break;
                case ShapeKind.Sphere:
                    o["radius"] = J.N(shape.Radius);
                    break;
                default:
                    if (shape.Vertices.Count > 0)
                    {
                        var lo = new Vec3(shape.Vertices.Min(v => v.X), shape.Vertices.Min(v => v.Y), shape.Vertices.Min(v => v.Z));
                        var hi = new Vec3(shape.Vertices.Max(v => v.X), shape.Vertices.Max(v => v.Y), shape.Vertices.Max(v => v.Z));
                        o["center"] = J.V(inverse.Rotate(body.Position + body.Orientation.Rotate((lo + hi) * 0.5) - objectPosition));
                        o["half_extents"] = J.V((hi - lo) * 0.5);
                    }

                    break;
            }

            return o;
        }

        /// <summary>The rotation whose columns are x, y, z, as a quaternion.</summary>
        private static Quat FromColumns(Vec3 x, Vec3 y, Vec3 z)
        {
            double m00 = x.X, m01 = y.X, m02 = z.X, m10 = x.Y, m11 = y.Y, m12 = z.Y, m20 = x.Z, m21 = y.Z, m22 = z.Z;
            double trace = m00 + m11 + m22;
            if (trace > 0)
            {
                double s = Math.Sqrt(trace + 1) * 2;
                return new Quat(0.25 * s, (m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s);
            }

            if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1 + m00 - m11 - m22) * 2;
                return new Quat((m21 - m12) / s, 0.25 * s, (m01 + m10) / s, (m02 + m20) / s);
            }

            if (m11 > m22)
            {
                double s = Math.Sqrt(1 + m11 - m00 - m22) * 2;
                return new Quat((m02 - m20) / s, (m01 + m10) / s, 0.25 * s, (m12 + m21) / s);
            }

            double s2 = Math.Sqrt(1 + m22 - m00 - m11) * 2;
            return new Quat((m10 - m01) / s2, (m02 + m20) / s2, (m12 + m21) / s2, 0.25 * s2);
        }

        /// <summary>
        /// A parallel gripper's grasps on a body (its jaws open up to <paramref name="maxWidth"/>): across each pair of a box's
        /// faces, across a cylinder's diameter or along its length, across a sphere; a hull or a mesh as its box in the body's
        /// axes. Each: the centre, the axis the jaws close along, the direction the hand comes in from (of the faces' other
        /// axes, the one most downward: from above when it can) and the width. Empty when none fits.
        /// </summary>
        private static JsonArray Grasps(SceneBody body, double maxWidth)
        {
            var list = new JsonArray();
            var shape = body.EffectiveShape;
            if (shape == null) return list;
            var axes = new[] { body.Orientation.Rotate(Vec3.UnitX), body.Orientation.Rotate(Vec3.UnitY), body.Orientation.Rotate(Vec3.UnitZ) };
            var centre = body.Position;
            Vec3 half;
            switch (shape.Kind)
            {
                case ShapeKind.Box:
                    half = shape.HalfExtents;
                    break;
                case ShapeKind.Cylinder:
                    half = new Vec3(shape.Radius, shape.Radius, shape.HalfHeight);
                    break;
                case ShapeKind.Sphere:
                    half = new Vec3(shape.Radius, shape.Radius, shape.Radius);
                    break;
                default:
                {
                    if (shape.Vertices.Count == 0) return list;
                    var lo = new Vec3(shape.Vertices.Min(v => v.X), shape.Vertices.Min(v => v.Y), shape.Vertices.Min(v => v.Z));
                    var hi = new Vec3(shape.Vertices.Max(v => v.X), shape.Vertices.Max(v => v.Y), shape.Vertices.Max(v => v.Z));
                    half = (hi - lo) * 0.5;
                    centre = body.Position + body.Orientation.Rotate((lo + hi) * 0.5);
                    break;
                }
            }

            double[] h = { half.X, half.Y, half.Z };
            for (int i = 0; i < 3; i++)
            {
                double width = 2 * h[i];
                if (width > maxWidth) continue;
                if (shape.Kind == ShapeKind.Sphere && i > 0) break;   // a sphere: one grasp is all of them
                if (shape.Kind == ShapeKind.Cylinder && i == 1) continue;   // across the diameter once
                var closing = axes[i];
                Vec3 approach = Vec3.Zero;
                double best = double.PositiveInfinity;
                for (int j = 0; j < 3; j++)
                {
                    if (j == i) continue;
                    foreach (double sign in new[] { 1.0, -1.0 })
                    {
                        var a = axes[j] * sign;
                        if (a.Z < best)
                        {
                            best = a.Z;
                            approach = a;
                        }
                    }
                }

                if (shape.Kind == ShapeKind.Sphere) (closing, approach) = (Vec3.UnitX, -Vec3.UnitZ);
                list.Add(new JsonObject { ["center"] = J.V(centre), ["closing_axis"] = J.V(closing), ["approach"] = J.V(approach), ["width_m"] = J.N(width) });
            }

            return list;
        }

        /// <summary>
        /// What physics does with the world as it stands: a copy, each body as it is now (place, turn and speeds), run on for
        /// <paramref name="seconds"/>; per object where it ends up, how far it went and turned, and whether it moved (5 mm or 5°).
        /// </summary>
        private static Dictionary<string, JsonObject> Predict(WorldRunner live, double seconds)
        {
            var result = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
            if (live.Physics == null) return result;
            using var copy = new WorldRunner(WorldDocument.FromJsonStrict(live.World.ToJson()), new RunnerOptions { Firmware = false, Seed = live.Seed }, live.Geometry);
            if (copy.Physics == null) return result;
            foreach (var o in live.World.Objects)
            {
                var now = live.Physics.BodiesOf(o.Id);
                var moved = copy.Physics.BodiesOf(o.Id);
                for (int i = 0; i < now.Count && i < moved.Count; i++)
                {
                    moved[i].Position = now[i].Position;
                    moved[i].Orientation = now[i].Orientation;
                    moved[i].Velocity = now[i].Velocity;
                    moved[i].AngularVelocity = now[i].AngularVelocity;
                }
            }

            copy.Step(seconds);
            foreach (var o in live.World.Objects)
            {
                if (!Observations.TryGetBody(live.Physics, o.Id, out var a) || !Observations.TryGetBody(copy.Physics, o.Id, out var b)) continue;
                double dot = Math.Abs(a.Orientation.W * b.Orientation.W + a.Orientation.X * b.Orientation.X + a.Orientation.Y * b.Orientation.Y + a.Orientation.Z * b.Orientation.Z);
                double turned = 2 * Math.Acos(Math.Min(1, dot)) * 180 / Math.PI, went = (b.Position - a.Position).Length;
                result[o.Id] = new JsonObject
                {
                    ["after_s"] = J.N(seconds), ["position"] = J.V(b.Position), ["quaternion_wxyz"] = Wxyz(b.Orientation),
                    ["velocity"] = J.V(b.Velocity), ["displacement_m"] = J.N(went), ["rotation_deg"] = J.N(turned), ["moves"] = went > 0.005 || turned > 5
                };
            }

            return result;
        }
    }
}
