using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneBody
    {
        /// <summary>
        /// [canli-kirilma] This body goes on as one piece of itself: its solid, mass and inertia are the piece's, it stands where the
        /// piece does and moves as it does. Whoever knows it by this object still does; what hangs on it is told apart (see
        /// <see cref="SceneJoint.Rebind"/>).
        /// </summary>
        internal void Become(SceneBody piece)
        {
            Mass = piece.Mass;
            Inertia = piece.Inertia;
            PrincipalAxes = piece.PrincipalAxes;
            Shape = piece.Shape;
            Pieces = piece.Pieces;
            ContactPoints.Clear();
            ContactPoints.AddRange(piece.ContactPoints);
            CasterPoints.Clear();
            if (piece.DirectionalDrag) SetDirectionalDrag(piece.DragForward, piece.DragBackward);
            else DragArea = piece.DragArea;
            DragRound = piece.DragRound;
            ModelOffset += piece.ModelOffset;
            Position = piece.Position;
            Velocity = piece.Velocity;
            AngularVelocity = piece.AngularVelocity;
            WholeMass = 0;
        }
    }

    public sealed partial class SceneBody
    {
        /// <summary>[canli-kirilma] Where it stood as the step began, how it turned, and the contact heat it had (kept while the step's contacts are).</summary>
        internal (Vec3 Position, Quat Orientation, Vec3 Spin, double Heat, Vec3 HeatAt, double HeatWeight) StepFrom;
    }

    public sealed partial class PhysicsScene
    {
        private void KeepStepStart(SceneBody b) =>
            b.StepFrom = (b.Position, b.Orientation, b.AngularVelocity, b.ContactHeat, b.ContactHeatAt, b.ContactHeatWeight);

        /// <summary>
        /// [canli-kirilma] The last step taken back for these bodies and for all it reached through them (contacts, joints, ropes): each
        /// stands and moves as it did when the step began. A blow that breaks a part was worked out as if the part held; once it is in
        /// pieces the same blow comes again, on them. What those bodies lost in that step is out of the contacts' heat again.
        /// </summary>
        internal void TakeBack(IEnumerable<SceneBody> from, IReadOnlyList<ContactSample> contacts)
        {
            if (_stepContacts == null) return;
            var beside = new Dictionary<SceneBody, List<SceneBody>>();
            void Pair(SceneBody? a, SceneBody? b)
            {
                if (a == null || b == null || a.IsStatic || b.IsStatic) return;
                if (!beside.TryGetValue(a, out var la)) beside[a] = la = new List<SceneBody>();
                if (!beside.TryGetValue(b, out var lb)) beside[b] = lb = new List<SceneBody>();
                la.Add(b);
                lb.Add(a);
            }

            foreach (var c in contacts) Pair(c.A, c.B);
            foreach (var j in Joints)
                if (j.Enabled && !j.Broken) Pair(j.ParentBody, j.ChildBody);
            foreach (var t in Tethers)
                if (t.Enabled) Pair(t.A, t.B);

            var reached = new HashSet<SceneBody>();
            var open = new Stack<SceneBody>();
            foreach (var b in from)
                if (!b.IsStatic && reached.Add(b)) open.Push(b);
            double lost = 0;
            while (open.Count > 0)
            {
                var b = open.Pop();
                lost -= MotionEnergy(b);
                b.Position = b.StepFrom.Position;
                b.Orientation = b.StepFrom.Orientation;
                b.Velocity = b.StepFromVelocity;
                b.AngularVelocity = b.StepFrom.Spin;
                b.ContactHeat = b.StepFrom.Heat;
                b.ContactHeatAt = b.StepFrom.HeatAt;
                b.ContactHeatWeight = b.StepFrom.HeatWeight;
                lost += MotionEnergy(b);
                Wake(b);
                if (!beside.TryGetValue(b, out var next)) continue;
                foreach (var o in next)
                    if (reached.Add(o)) open.Push(o);
            }

            if (ContactHeatShare != null) ContactHeatTotal -= lost;
        }

        /// <summary>Its motion and height: ½mv² + ½ωᵀIω − m·g·x.</summary>
        private double MotionEnergy(SceneBody b) =>
            0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * b.AngularVelocity.Dot(InertiaWorld(b) * b.AngularVelocity) - b.Mass * Gravity.Dot(b.Position);

        /// <summary>
        /// [canli-kirilma] The energy a break takes out of the blow that made it: <paramref name="body"/> and what struck it slow towards each
        /// other by equal and opposite pushes until their motion has given it (or they no longer close). It warms the broken part.
        /// </summary>
        internal void Spend(SceneBody body, in ContactSample at, double work)
        {
            var a = at.A;
            var b = at.B;
            var n = at.Normal;   // on A, away from B
            var point = at.Point;
            Vec3 Speed(SceneBody? x) => x == null ? Vec3.Zero : x.Velocity + x.AngularVelocity.Cross(point - x.Position);
            double Give(SceneBody? x)
            {
                if (x == null || x.IsStatic) return 0;
                var (mass, centre, inverse) = MovesWith(x);
                var arm = (point - centre).Cross(n);
                return 1 / mass + arm.Dot(inverse * arm);
            }

            double closing = -(Speed(a) - Speed(b)).Dot(n), give = Give(a) + Give(b);
            if (!(closing > 0) || !(give > 0) || !(work > 0)) return;
            double rest = closing * closing - 2 * give * work;
            double push = (closing - Math.Sqrt(Math.Max(0, rest))) / give;
            Push(a, point, n * push);
            if (b != null) Push(b, point, n * -push);
            double heat = push * closing - 0.5 * push * push * give;
            if (ContactHeatShare == null) return;
            ContactHeatTotal += heat;
            body.ContactHeat += heat;
            body.ContactHeatAt += point * heat;
            body.ContactHeatWeight += heat;
        }

        /// <summary>The mass, middle and inverse inertia a push on a body moves: its own, or those of all it is welded to.</summary>
        private (double Mass, Vec3 Centre, Mat3 Inverse) MovesWith(SceneBody b)
        {
            if (WeldedWith(b) is not { } g) return (b.Mass, b.Position, b.InverseInertiaWorld());
            g.X = Vec3.Zero;
            foreach (int k in g.Members) g.X += Bodies[k].Position * (Bodies[k].Mass / g.Mass);
            return (g.Mass, g.X, GroupInertia(g).Inverse());
        }

        private WeldGroup? WeldedWith(SceneBody b) =>
            b.Slot >= 0 && b.Slot < Bodies.Count && b.Slot < _groupOf.Length && ReferenceEquals(Bodies[b.Slot], b) ? _groupOf[b.Slot] : null;

        private void Push(SceneBody b, Vec3 point, Vec3 impulse)
        {
            if (b.IsStatic) return;
            var (mass, centre, inverse) = MovesWith(b);
            var dv = impulse / mass;
            var dw = inverse * (point - centre).Cross(impulse);
            if (WeldedWith(b) is not { } g)
            {
                b.Velocity += dv;
                b.AngularVelocity += dw;
                return;
            }

            foreach (int k in g.Members)
            {
                Bodies[k].Velocity += dv + dw.Cross(Bodies[k].Position - centre);
                Bodies[k].AngularVelocity += dw;
            }
        }
    }

    public sealed partial class SceneJoint
    {
        /// <summary>
        /// [canli-kirilma] The joint on another body in its parent's or its child's place (a piece of a part that broke, turned as the
        /// part was): the anchor stays where it is in the world, <paramref name="shift"/> the new body's middle in the old one's frame.
        /// </summary>
        internal void Rebind(bool parent, SceneBody body, Vec3 shift)
        {
            if (parent)
            {
                ParentBody = body;
                AnchorP -= shift;
                A = body;
                return;
            }

            ChildBody = body;
            AnchorC -= shift;
            if (B != null) B = body;
            else A = body;
        }
    }
}
