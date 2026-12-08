using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [cforce] Unity's Constant Force: a push (N) and a twist (N·m) that act on a part on every physics step, along
    /// the world's axes or the part's own ("relative" in Unity: a rocket's thrust along its nose). The push acts at the
    /// part's centre of mass, so it moves the part without turning it; a part fixed on another carries the other
    /// along through the joint as a real one would. Parameters: "cforce" =
    /// "x,y,z" (also the component's switch), "cforce.local" = "1" for the part's axes, "ctorque" = "x,y,z",
    /// "ctorque.local".
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public const string ConstantForceKey = "cforce";
        public const string ConstantForceLocalKey = "cforce.local";
        public const string ConstantTorqueKey = "ctorque";
        public const string ConstantTorqueLocalKey = "ctorque.local";

        private sealed class ConstantPush
        {
            public Item Item = null!;
            public Vec3 Force, Torque;
            public bool ForceLocal, TorqueLocal;
        }

        private List<ConstantPush>? _constantPushes;

        /// <summary>Reads "x,y,z" (invariant numbers; spaces or semicolons also separate); false when it is not three numbers.</summary>
        public static bool TryVector(string? text, out Vec3 v)
        {
            v = Vec3.Zero;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text!.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3) return false;
            var n = new double[3];
            for (int i = 0; i < 3; i++)
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]) || double.IsNaN(n[i]) || double.IsInfinity(n[i])) return false;
            v = new Vec3(n[0], n[1], n[2]);
            return true;
        }

        /// <summary>[rigidbody] The centre of mass set by hand ("x,y,z", the part's frame, m) and the inertia set by hand ("x,y,z", kg·m²).</summary>
        public const string RigidbodyCentreKey = "rb.com";

        public const string RigidbodyInertiaKey = "rb.inertia";

        /// <summary>[rigidbody] Unity's Is Kinematic ("1"), with its velocity ("x,y,z", world, m/s) and spin ("x,y,z", world, °/s).</summary>
        public const string KinematicKey = "rb.kinematic";

        public const string KinematicVelocityKey = "rb.kinvel";
        public const string KinematicSpinKey = "rb.kinspin";

        private static string? ParamText(WorldObject o, string key) => o.Parameters.TryGetValue(key, out var s) ? s : null;

        /// <summary>A vector parameter ("x,y,z"), zero when missing or unreadable.</summary>
        private static Vec3 ParamVec(WorldObject o, string key) => o.Parameters.TryGetValue(key, out var s) && TryVector(s, out var v) ? v : Vec3.Zero;

        /// <summary>Writes a vector as the parameter text ("x,y,z").</summary>
        public static string VectorText(Vec3 v) =>
            string.Join(",", v.X.ToString("0.######", CultureInfo.InvariantCulture), v.Y.ToString("0.######", CultureInfo.InvariantCulture), v.Z.ToString("0.######", CultureInfo.InvariantCulture));

        private void BuildConstantForces()
        {
            _constantPushes = null;
            foreach (var it in _items.Values)
            {
                var o = it.Object;
                // [dr-tork] the push and the twist each on its own: a part with a torque and no force was skipped (0 rad/s)
                bool hasForce = o.Parameters.TryGetValue(ConstantForceKey, out var fs), hasTorque = o.Parameters.TryGetValue(ConstantTorqueKey, out var ts);
                if (it.Body == null || !hasForce && !hasTorque) continue;
                TryVector(fs, out var f);
                TryVector(ts, out var t);
                if (f.Length < 1e-12 && t.Length < 1e-12) continue;
                (_constantPushes ??= new List<ConstantPush>()).Add(new ConstantPush
                {
                    Item = it, Force = f, Torque = t, ForceLocal = Flag(o, ConstantForceLocalKey), TorqueLocal = Flag(o, ConstantTorqueLocalKey)
                });
            }
        }

        private void StepConstantForces()
        {
            if (_constantPushes == null) return;
            foreach (var c in _constantPushes)
            {
                var root = c.Item.Body;
                if (PoseOf(c.Item.Object.Id) is not { } pose) continue;
                // [shared] at the part's centre of mass, as in Unity: shared by its solids as their masses (a flexible body's
                // pieces, a shell's walls); a clamped piece's share goes into the clamp. Pushed at its first piece alone, a
                // free flexible bar turned and bent instead of moving as a whole.
                double total = 0;
                foreach (var b in SolidsOf(c.Item)) total += Math.Max(0, b.Mass);
                if (!(total > 0)) continue;
                foreach (var b in SolidsOf(c.Item))
                {
                    if (b.IsStatic) continue;
                    double share = b.Mass / total;
                    var turn = ReferenceEquals(b, root) ? pose.Orientation : (b.Orientation * root.Orientation.Conjugate * pose.Orientation).Normalized();   // the piece's own frame as it bends
                    if (c.Force.Length > 0) b.AddForce((c.ForceLocal ? turn.Rotate(c.Force) : c.Force) * share);
                    if (c.Torque.Length > 0) b.AddTorque((c.TorqueLocal ? turn.Rotate(c.Torque) : c.Torque) * share);
                }
            }
        }
    }
}
