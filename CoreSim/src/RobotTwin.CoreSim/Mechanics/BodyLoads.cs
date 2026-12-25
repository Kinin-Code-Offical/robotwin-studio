using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[ai-katman] What a load on a body comes from.</summary>
    public enum LoadSource : byte
    {
        Contact,
        Joint,
        Rope,

        /// <summary>[yuk-cizelgesi] A timed load: a push, a twist or a hold from outside.</summary>
        Applied,

        /// <summary>[bag-yuku] A gear pair, a belt, a screw or a cam: along the axis of the joint it turns or slides.</summary>
        Coupling
    }

    /// <summary>[ai-katman] One load on a body: a force at a point and a torque beside it (world frame, N and N·m).</summary>
    public readonly struct BodyLoad
    {
        public BodyLoad(LoadSource source, Vec3 point, Vec3 force, Vec3 torque, SceneBody? by, SceneJoint? joint = null, SceneTether? rope = null, Vec3 normal = default, double when = double.NaN, int contact = -1, SceneCoupling? coupling = null)
        {
            Source = source;
            Point = point;
            Force = force;
            Torque = torque;
            By = by;
            Joint = joint;
            Rope = rope;
            Normal = normal;
            When = when;
            Contact = contact;
            Coupling = coupling;
        }

        public LoadSource Source { get; }
        public Vec3 Point { get; }
        public Vec3 Force { get; }
        public Vec3 Torque { get; }

        /// <summary>The body it comes from; null for the ground or the world.</summary>
        public SceneBody? By { get; }

        public SceneJoint? Joint { get; }
        public SceneTether? Rope { get; }

        /// <summary>[bag-yuku]</summary>
        public SceneCoupling? Coupling { get; }

        /// <summary>[hf-render] A contact's normal, the way it pushes the body (world frame); zero for the others.</summary>
        public Vec3 Normal { get; }

        /// <summary>[darbe-yuku] When in the last step a contact pressed (s from its start); NaN for the others.</summary>
        public double When { get; }

        /// <summary>[darbe-yuku] Which of the contacts given it is; −1 for the others.</summary>
        internal int Contact { get; }
    }

    public sealed partial class SceneBody
    {
        internal Vec3 StepFromVelocity;

        /// <summary>[ad-hiz] Whether a scene was ever given it.</summary>
        internal bool BeenInScene;

        /// <summary>[ai-katman] How fast its velocity changed over the last step (m/s², world frame).</summary>
        public Vec3 StepAcceleration { get; internal set; }

        /// <summary>[parca-gerilme] How fast its spin changed over the last step (rad/s², world frame); zero while the steps' contacts are not kept.</summary>
        internal Vec3 StepSpinChange { get; set; }
    }

    /// <summary>
    /// [ai-katman] Every contact, joint, weld, coupling, rope and timed load on a body with its force: one list for the strength analysis, for the
    /// forces drawn on a picture and for their numbers. With its weight, and what the air, a liquid or a magnet does to it,
    /// they make up its mass times its acceleration.
    /// </summary>
    public static class BodyLoads
    {
        /// <summary>The loads on <paramref name="body"/>, of the contacts given and of the scene's joints and ropes over its last step.</summary>
        public static void On(PhysicsScene scene, SceneBody body, IReadOnlyList<ContactSample> contacts, List<BodyLoad> into)
        {
            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                if (c.A != body && c.B != body) continue;
                bool first = c.A == body;
                double side = first ? 1 : -1;
                var at = (first ? c.OnA : c.OnB) is { } on ? body.ToWorld(on) : c.Point;   // [darbe-yuku] on the body where it is now
                into.Add(new BodyLoad(LoadSource.Contact, at, c.ForceOnA * side, c.CoupleOnA * side, first ? c.B : c.A, null, null, c.Normal * side, c.When, i));
            }

            foreach (var j in scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                double sign;
                if (ReferenceEquals(j.ChildBody, body)) sign = 1;
                else if (ReferenceEquals(j.Through ?? j.ParentBody, body)) sign = -1;   // [canli-hasar]
                else continue;
                var anchor = j.WorldAnchor;
                var f = j.ReactionForce * sign;
                var torque = j.ReactionTorque * sign;
                if (j.Kind == JointKind.Hinge) torque += j.MotorPush * sign;
                if (j.Kind == JointKind.Slider) f += j.MotorPush * sign;   // a cylinder's gas pushes its rod and its own barrel
                var other = sign > 0 ? j.ParentBody : j.ChildBody;
                if (j.Kind == JointKind.Fixed && other != null)
                {
                    var meet = body.Position + body.Orientation.Rotate(Meeting(body, other, body.Orientation.InverseRotate(anchor - body.Position)));
                    torque += (anchor - meet).Cross(f);
                    anchor = meet;
                }

                into.Add(new BodyLoad(LoadSource.Joint, anchor, f, torque, other, j));
            }

            foreach (var c in scene.Couplings)
                if (c.A.Enabled && !c.A.Broken && c.B.Enabled && !c.B.Broken) OfCoupling(c, body, into);

            foreach (var r in scene.Tethers)
                if (r.Enabled && r.Tension > 0) OfRope(r, body, into);

            foreach (var a in scene.Applied)
                if (ReferenceEquals(a.Body, body)) into.Add(new BodyLoad(LoadSource.Applied, a.Point, a.Force, a.Torque, null));
            foreach (var o in scene.Holds)
                if (o.Enabled && o.Force != 0 && ReferenceEquals(o.Body, body)) into.Add(OfHold(o));
        }

        internal static BodyLoad OfHold(SceneHold o) =>
            new BodyLoad(LoadSource.Applied, o.WorldPoint, o.Angular ? Vec3.Zero : o.Direction * o.Force, o.Angular ? o.Direction * o.Force : Vec3.Zero, null);

        /// <summary>[bag-yuku] What a coupling gives one of its two joints: the joint's second body takes it, its first one the opposite.</summary>
        internal static void OfCoupling(SceneCoupling c, SceneBody body, List<BodyLoad> into)
        {
            OfCoupling(c, c.A, c.PushOnA, c.B, body, into);
            OfCoupling(c, c.B, c.PushOnB, c.A, body, into);
        }

        private static void OfCoupling(SceneCoupling c, SceneJoint j, double push, SceneJoint other, SceneBody body, List<BodyLoad> into)
        {
            if (push == 0) return;
            double sign;
            if (ReferenceEquals(j.ChildBody, body)) sign = 1;
            else if (ReferenceEquals(j.Through ?? j.ParentBody, body)) sign = -1;
            else return;
            var along = j.WorldAxis * (push * sign);
            bool slides = j.Kind == JointKind.Slider;
            // it comes from the part at the coupling's other end; on what carries both joints, from the part this one carries
            var its = sign > 0 ? j.ParentBody : j.ChildBody;
            bool Has(SceneJoint o, SceneBody? b) => ReferenceEquals(o.ChildBody, b) || ReferenceEquals(o.ParentBody, b);
            var by = Has(other, body) ? its : Has(j, other.ChildBody) ? other.ParentBody : other.ChildBody;
            into.Add(new BodyLoad(LoadSource.Coupling, j.WorldAnchor, slides ? along : Vec3.Zero, slides ? Vec3.Zero : along, by, coupling: c));
        }

        /// <summary>The pull at a rope's end towards where its way goes from there, and its press on each part it runs round.</summary>
        internal static void OfRope(SceneTether r, SceneBody body, List<BodyLoad> into)
        {
            int n = r.On.Count;   // (the parts it lies on)
            bool wrapped = r.Wraps.Count > 0;
            int points = 2;
            foreach (int i in r.On) points += PhysicsScene.PiecesOf(r.Wraps[i]) + 1;   // the way's points on each arc (PhysicsScene.Ropes.cs)
            if (wrapped && (r.WayPoints.Count != points || r.Runs.Length != n + 1)) return;
            var way = r.WayPoints;

            // the pull differs from one side of a pulley to the other as much as the rope holds on it
            double Before(int i) => i < n && r.Wraps[r.On[i]].TensionA is var pull && pull > 0 ? pull : r.Tension;
            double After(int i) => i >= 0 && r.Wraps[r.On[i]].TensionB is var pull && pull > 0 ? pull : r.Tension;
            void Give(Vec3 at, Vec3 force, SceneBody? by) => into.Add(new BodyLoad(LoadSource.Rope, at, force, Vec3.Zero, by, null, r));
            void Pull(Vec3 from, Vec3 to, SceneBody? by)
            {
                var along = to - from;
                if (along.Length > 1e-9) Give(from, along.Normalized() * r.Tension, by);
            }

            // [ip-darbe] a wrapped rope's runs as the solver has them, out of the pulleys' planes too
            if (ReferenceEquals(r.A, body))
            {
                if (wrapped) Give(r.Runs[0].From, r.Runs[0].Along * Before(0), r.B);
                else Pull(r.WorldA, r.GuideA ?? r.WorldB, r.B);
            }

            if (ReferenceEquals(r.B, body))
            {
                if (wrapped) Give(r.Runs[n].To, r.Runs[n].Along * -After(n - 1), r.A);
                else Pull(r.WorldB, r.GuideB ?? r.WorldA, r.A);
            }

            if (!wrapped) return;
            for (int i = 0, start = 1, arc = 0; i < n; i++, start += arc)
            {
                arc = PhysicsScene.PiecesOf(r.Wraps[r.On[i]]) + 1;
                if (!ReferenceEquals(r.Wraps[r.On[i]].Body, body)) continue;

                // at each point of the arc the pull of the piece ahead less that of the piece behind: together, the pulls of
                // the rope's two straight runs at the places they leave the part
                double ta = Before(i), tb = After(i);
                var behind = r.Runs[i].Along * ta;
                var turn = r.Runs[i].TurnTo * -ta - r.Runs[i + 1].TurnFrom * tb;
                for (int q = 0; q < arc; q++)
                {
                    var along = way[start + q + 1] - way[start + q];
                    var ahead = q == arc - 1 ? r.Runs[i + 1].Along * tb : along.Length > 1e-12 ? along.Normalized() * (ta + (tb - ta) * (q + 0.5) / (arc - 1)) : behind;
                    into.Add(new BodyLoad(LoadSource.Rope, way[start + q], ahead - behind, q == 0 ? turn : Vec3.Zero, null, null, r));
                    behind = ahead;
                }
            }
        }

        /// <summary>
        /// [fem-yukler] Where a welded, glued or screwed joint passes its load to <paramref name="body"/> (its own frame): the
        /// joint's anchor when it lies where the two parts meet, else the middle of that place. A fixed joint holds the same
        /// wherever its anchor is, so one made without an anchor has it anywhere, and its load entered the part there.
        /// </summary>
        internal static Vec3 Meeting(SceneBody body, SceneBody other, Vec3 anchor)
        {
            if (!Meet(body, other, out var min, out var max, out double size)) return anchor;
            double room = 0.02 * size;
            bool there = anchor.X > min.X - room && anchor.Y > min.Y - room && anchor.Z > min.Z - room && anchor.X < max.X + room && anchor.Y < max.Y + room && anchor.Z < max.Z + room;
            return there ? anchor : (min + max) * 0.5;
        }

        /// <summary>[kopma-torku] The middle of where two parts meet, or of the gap between them (the first's frame); null when one has no shape.</summary>
        internal static Vec3? Meeting(SceneBody body, SceneBody other) => Meet(body, other, out var min, out var max, out _) ? (min + max) * 0.5 : (Vec3?)null;

        private static bool Meet(SceneBody body, SceneBody other, out Vec3 min, out Vec3 max, out double size)
        {
            (min, max, size) = (Vec3.Zero, Vec3.Zero, 0);
            if (!(body.EffectiveShape is { } own) || !(other.EffectiveShape is { } its)) return false;
            var a = own.WorldBounds(Vec3.Zero, Quat.Identity);
            var b = its.WorldBounds(body.Orientation.InverseRotate(other.Position - body.Position), (body.Orientation.Conjugate * other.Orientation).Normalized());
            if (a.IsEmpty || b.IsEmpty) return false;
            Vec3 lo = Vec3.Max(a.Min, b.Min), hi = Vec3.Min(a.Max, b.Max);
            (min, max, size) = (Vec3.Min(lo, hi), Vec3.Max(lo, hi), a.Size.Length);   // apart along an axis: the gap between them
            return true;
        }

        /// <summary>[kabuk-gerilme] How far apart two bodies' boxes are (m, 0: they touch), the middle of where they face each other and how wide that is (the first's frame).</summary>
        internal static (double Gap, Vec3 At, double Area) Facing(SceneBody body, SceneBody other)
        {
            if (!(body.EffectiveShape is { } own) || !(other.EffectiveShape is { } its)) return (double.PositiveInfinity, Vec3.Zero, 0);
            var a = own.WorldBounds(Vec3.Zero, Quat.Identity);
            var b = its.WorldBounds(body.Orientation.InverseRotate(other.Position - body.Position), (body.Orientation.Conjugate * other.Orientation).Normalized());
            if (a.IsEmpty || b.IsEmpty) return (double.PositiveInfinity, Vec3.Zero, 0);
            Vec3 lo = Vec3.Max(a.Min, b.Min), hi = Vec3.Min(a.Max, b.Max), over = Vec3.Max(hi - lo, Vec3.Zero);
            return (Vec3.Max(lo - hi, Vec3.Zero).Length, (lo + hi) * 0.5, Math.Max(over.X * over.Y, Math.Max(over.Y * over.Z, over.Z * over.X)));
        }
    }
}
