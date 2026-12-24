using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [eklem-api] A world's joints without a window: set with world.edit's join and joint (Automation/JointSettings.cs), read as
    /// they run with world.joints, their motors sent somewhere with joint.target.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void RegisterJoints()
        {
            Add("world.joints", "{joint?: id or name} → [{id, name?, kind, child, parent, angle_deg & speed_deg_s (a hinge) | position_m & speed_m_s (a slider) | twist_deg, swing_deg[2] & offset_m[3] (a character or configurable joint), force_n, torque_nm, broken, motor?{mode, target, torque_nm | force_n}}] — the loaded world's joints now: how far each has turned or slid, what goes through it, whether it has parted", p =>
            {
                var w = WorldOnly("world.joints");
                var physics = w.Physics ?? throw new ApiException(ApiException.Unsupported, "The world has no physics");
                var scene = new Dictionary<string, SceneJoint>(StringComparer.Ordinal);
                foreach (var s in physics.Scene.Joints) scene[s.Id] = s;
                IEnumerable<WorldJoint> asked = J.Str(p, "joint") is { } key ? new[] { JointNamed(w.World, key, "joint") } : w.World.Joints;
                return new JsonArray(asked.Select(j => (JsonNode)Running(physics, j, scene.TryGetValue(j.Id, out var s) ? s : null)).ToArray());
            });
            Add("joint.target", "{joint (id or name), value: number (a position motor: ° on a hinge, m on a slider; a speed motor: °/s, m/s)} → {joint, mode, target} — where the running world's joint motor is sent; the world itself keeps its own target, which a reset goes back to", p =>
            {
                var w = WorldOnly("joint.target");
                var physics = w.Physics ?? throw new ApiException(ApiException.Unsupported, "The world has no physics");
                var j = JointNamed(w.World, J.ReqStr(p, "joint"), "joint");
                double value = J.ReqNum(p, "value", -1e7, 1e7);
                if (!j.Driven) throw new ApiException(ApiException.InvalidParams, j.Id + " has no motor (world.edit joint, motor: {mode: position | speed})", "no_motor", "joint");
                if (j.MimicOf != null) throw ApiException.BadParam("joint", j.Id + " follows " + j.MimicOf + ": send that one");
                if (j.Drive == WorldJoint.DrivePosition && (value < j.Lower || value > j.Upper))
                    throw ApiException.BadParam("value", FormattableString.Invariant($"outside the joint's limits ({(object?)j.Lower ?? "none"} … {(object?)j.Upper ?? "none"})"));
                if (!physics.SetJointTarget(j.Id, value)) throw new ApiException(ApiException.Unsupported, j.Id + " is not in the running world");
                return new JsonObject { ["joint"] = j.Id, ["mode"] = j.Drive, ["target"] = J.N(value) };
            });
        }

        private static WorldJoint JointNamed(WorldDocument doc, string key, string param) =>
            doc.Joints.FirstOrDefault(j => j.Id == key) ?? doc.Joints.FirstOrDefault(j => string.Equals(j.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.Missing(param, key, doc.Joints.Select(j => j.Id));

        private static JsonObject Running(WorldPhysics physics, WorldJoint j, SceneJoint? s)
        {
            var o = new JsonObject { ["id"] = j.Id, ["kind"] = j.Kind.ToString().ToLowerInvariant(), ["child"] = j.ObjectA, ["parent"] = j.ObjectB };
            if (!string.IsNullOrEmpty(j.Name)) o["name"] = j.Name;
            if (s == null)
            {
                o["running"] = false;   // one of its parts is not in the world
                return o;
            }

            const double deg = 180 / Math.PI;
            if (s.Kind == JointKind.Hinge) (o["angle_deg"], o["speed_deg_s"]) = (J.N(s.Angle * deg), J.N(s.Speed * deg));
            else if (s.Kind == JointKind.Slider) (o["position_m"], o["speed_m_s"]) = (J.N(s.Position), J.N(s.Speed));
            else if (physics.SixAxisState(j.Id) is { } at)
                (o["twist_deg"], o["swing_deg"], o["offset_m"]) = (J.N(at.Twist), new JsonArray(J.N(at.Swing1), J.N(at.Swing2)), J.V(at.Offset));
            o["force_n"] = J.N(s.ReactionForce.Length);
            o["torque_nm"] = J.N(s.ReactionTorque.Length);
            o["broken"] = s.Broken;
            if (physics.JointDriveState(j.Id) is { } motor)
                o["motor"] = new JsonObject { ["mode"] = j.Drive, ["target"] = J.N(motor.Target), [s.Kind == JointKind.Slider ? "force_n" : "torque_nm"] = J.N(s.DriveTorque) };
            return o;
        }

        internal static JsonNode EditJoint(WorldDocument doc, JsonObject op, PartLibrary library)
        {
            var j = JointNamed(doc, J.ReqStr(op, "joint"), "joint");
            if (op.ContainsKey("name")) j.Name = J.Str(op, "name") is { Length: > 0 } name ? name : null;
            var axis = J.Vec(op, "axis", 1e6);
            var anchor = J.Vec(op, "anchor", 1e5);
            bool turned = axis is { } a && !(a.X == j.AxisX && a.Y == j.AxisY && a.Z == j.AxisZ), moved = anchor is { } at && !(at.X == j.AnchorX && at.Y == j.AnchorY && at.Z == j.AnchorZ);
            if (turned || moved)
            {
                string param = turned ? "axis" : "anchor";
                if (turned && j.Kind == WorldJointKind.Fixed) throw ApiException.BadParam("axis", "a fixed joint has no axis");
                if (!string.IsNullOrEmpty(j.PortB)) throw ApiException.BadParam(param, "it turns on " + j.ObjectB + "'s " + j.PortB + ", which has its own axis and point");
                if (turned && axis!.Value.Length < 1e-9) throw ApiException.BadParam("axis", "a direction, not [0, 0, 0]");
                if (turned)
                {
                    var unit = axis!.Value.Normalized();
                    (j.AxisX, j.AxisY, j.AxisZ) = (unit.X, unit.Y, unit.Z);
                }

                if (moved) j.Anchor = anchor;
            }

            JointSettings.Take(doc, j, op, (key, param) => JointNamed(doc, key, param), Warn);
            if (J.Has(op, "break_torque")) TakeTorqueWhereTheyMeet(doc, j, library);
            return j.Id;
        }

        private static (Vec3 Min, Vec3 Max) BoundsOf(WorldObject o, ApproximateGeometry geometry)
        {
            var g = geometry.GeometryOf(o);
            return g.Max.X > g.Min.X ? (g.Min, g.Max) : (new Vec3(-0.01, -0.01, 0), new Vec3(0.01, 0.01, 0.02));
        }

        /// <summary>A fixed joint without a point of its own: its break torque is taken where the two parts meet, not about the held part's middle.</summary>
        private static void TakeTorqueWhereTheyMeet(WorldDocument doc, WorldJoint j, PartLibrary library)
        {
            if (j.Kind != WorldJointKind.Fixed || !(j.BreakTorque > 0) || j.AnchorX != 0 || j.AnchorY != 0 || j.AnchorZ != 0) return;
            if (doc.Find(j.ObjectA) is not { } child || j.ObjectB == null || doc.Find(j.ObjectB) is not { } parent) return;
            var geometry = new ApproximateGeometry(doc, library);
            j.Anchor = JointFrames.Meeting(child, parent, BoundsOf(child, geometry), BoundsOf(parent, geometry));
        }

        private static void Warn(string what) => (_warnings ??= new List<string>()).Add(what);

        /// <summary>[api-join] Two objects joined as the app's joint tool joins them, with everything the joint is set to.</summary>
        private JsonNode EditJoin(WorldDocument doc, JsonObject op)
        {
            var a = Find(doc, new JsonObject { ["id"] = J.ReqStr(op, "a") });
            var b = Find(doc, new JsonObject { ["id"] = J.ReqStr(op, "b") });
            if (a == b) throw ApiException.BadParam("b", "an object cannot be joined to itself");
            string kindName = (J.Str(op, "kind") ?? "fixed").ToLowerInvariant();
            var kind = kindName switch
            {
                "fixed" => WorldJointKind.Fixed, "hinge" => WorldJointKind.Hinge, "slider" => WorldJointKind.Slider,
                "character" => WorldJointKind.Character, "configurable" => WorldJointKind.Configurable,
                _ => throw ApiException.BadParam("kind", "fixed | hinge | slider | character | configurable")
            };

            // [basliksiz-esitlik] a moving part (a) on a holder (b), about or along an axis through an anchor (world frame)
            var axis = J.Vec(op, "axis", 1e6);
            var anchor = J.Vec(op, "anchor", 1e5);
            if (axis is { } given && given.Length < 1e-9) throw ApiException.BadParam("axis", "a direction, not [0, 0, 0]");
            if (kind == WorldJointKind.Fixed && axis != null)
                throw ApiException.BadParam("axis", "a fixed joint has no axis: give kind hinge, slider, character or configurable");
            if (kind is WorldJointKind.Hinge or WorldJointKind.Slider && (axis == null || anchor == null))
            {
                // [basliksiz-uretim] what is not given is found from the parts, as the app's joint tool finds it
                var geometry = new ApproximateGeometry(doc, _host.Library);
                var found = JointFrames.Moving(a, b, kind, BoundsOf(a, geometry), BoundsOf(b, geometry));
                axis ??= found.Axis;
                anchor ??= found.Anchor;
            }
            else if (kind != WorldJointKind.Fixed) anchor ??= a.Pose.Position;

            var unit = axis?.Normalized() ?? Vec3.UnitZ;
            var joint = new WorldJoint
            {
                Kind = kind, ObjectA = a.Id, ObjectB = b.Id, Name = J.Str(op, "name"), Anchor = anchor, AxisX = unit.X, AxisY = unit.Y, AxisZ = unit.Z
            };
            if (kind == WorldJointKind.Character)
                (joint.Lower, joint.Upper, joint.SwingLimit1, joint.SwingLimit2) =
                    (WorldPhysics.CharacterLowTwist, WorldPhysics.CharacterHighTwist, WorldPhysics.CharacterSwing, WorldPhysics.CharacterSwing);
            if (kind == WorldJointKind.Configurable)
            {
                joint.MotionX = joint.MotionY = joint.MotionZ = AxisMotion.Free;
                joint.AngularMotionX = joint.AngularMotionY = joint.AngularMotionZ = AxisMotion.Free;
            }

            joint.Id = doc.NextId("J");
            JointSettings.Take(doc, joint, op, (key, param) => JointNamed(doc, key, param), Warn);
            TakeTorqueWhereTheyMeet(doc, joint, _host.Library);
            if (kind != WorldJointKind.Fixed)
            {
                doc.Joints.RemoveAll(j => j.ObjectA == a.Id && j.ObjectB == b.Id && j.Kind != WorldJointKind.Fixed);   // one moving joint between the two
                doc.PruneCouplings();
            }

            doc.Joints.Add(joint);
            return joint.Id;
        }
    }
}
