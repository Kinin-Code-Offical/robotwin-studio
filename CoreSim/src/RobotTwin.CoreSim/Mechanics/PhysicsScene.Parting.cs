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
            (BookedMass, BookedInertia) = (Mass, Inertia);   // [darbe-defteri] the rest went on with the other pieces, none was lost
        }
    }

    public sealed partial class SceneBody
    {
        /// <summary>[canli-kirilma] Where it stood as the step began, how it turned, and the contact heat it had (kept while the step's contacts are).</summary>
        internal (Vec3 Position, Quat Orientation, Vec3 Spin, double Heat, double Fallen) StepFrom;

        /// <summary>[temas-isisi-yeri] And its cells' parts of that heat.</summary>
        internal double[]? StepFromHeatCells;

        /// <summary>[darbe-defteri] What its fall has lost by its substeps and no landing has booked yet (J).</summary>
        internal double Fallen;
    }

    public sealed partial class PhysicsScene
    {
        private void KeepStepStart(SceneBody b)
        {
            b.StepFrom = (b.Position, b.Orientation, b.AngularVelocity, b.ContactHeat, b.Fallen);
            if (b.ContactHeatCells is not { } cells) return;
            if (b.StepFromHeatCells?.Length != cells.Length) b.StepFromHeatCells = new double[cells.Length];
            Array.Copy(cells, b.StepFromHeatCells, cells.Length);
        }

        /// <summary>
        /// [canli-kirilma] The last step taken back for these bodies and for all it reached through them (contacts, joints, ropes): each
        /// stands and moves as it did when the step began. A blow that breaks a part was worked out as if the part held; once it is in
        /// pieces the same blow comes again, on them. What their contacts and joints booked in that step is out of the books again.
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
            var all = new List<SceneBody>();
            while (open.Count > 0)
            {
                var b = open.Pop();
                all.Add(b);
                if (!beside.TryGetValue(b, out var next)) continue;
                foreach (var o in next)
                    if (reached.Add(o)) open.Push(o);
            }

            var carried = CarriedBy(all, reached, contacts);
            Vec3 linear = Vec3.Zero, angular = Vec3.Zero, weight = Vec3.Zero, moment = Vec3.Zero;
            foreach (var b in all)
            {
                if (b.Sheet == null)
                {
                    var (p, l) = Own(b, b.Mass, b.Inertia);
                    (linear, angular, weight) = (linear + p, angular + l, weight + Gravity * (b.Mass * _pairStep));
                    moment += b.Position.Cross(Gravity * (b.Mass * _pairStep));
                }

                b.Position = b.StepFrom.Position;
                b.Orientation = b.StepFrom.Orientation;
                b.Velocity = b.StepFromVelocity;
                b.AngularVelocity = b.StepFrom.Spin;
                b.ContactHeat = b.StepFrom.Heat;
                if (b.ContactHeatCells is { } cells && b.StepFromHeatCells?.Length == cells.Length) Array.Copy(b.StepFromHeatCells, cells, cells.Length);
                b.Fallen = b.StepFrom.Fallen;
                if (carried is { } on)
                {
                    b.Position = on.Middle + on.Way + on.Turn.Rotate(b.Position - on.Middle);
                    if (on.Turns is { } by)
                    {
                        b.Orientation = (on.Turn * b.Orientation).Normalized();
                        b.Velocity = by.Velocity + on.Turn.Rotate(b.Velocity - by.Velocity);
                        b.AngularVelocity = on.Turn.Rotate(b.AngularVelocity);
                    }
                }

                if (b.Sheet == null)
                {
                    var (p, l) = Own(b, b.Mass, b.Inertia);
                    (linear, angular) = (linear - p, angular - l);
                }

                Wake(b);
            }

            // [darbe-defteri] what gave them their momentum in it gives it again: the weight its share, the ground the rest
            _momLinear[(int)MomentumSource.Gravity] -= weight;
            _momAngular[(int)MomentumSource.Gravity] -= moment;
            _momLinear[(int)MomentumSource.Ground] -= linear - weight;
            _momAngular[(int)MomentumSource.Ground] -= angular - moment;

            // [darbe-defteri] each its own (the whole of the motion's loss was taken off the contacts' heat, a bent part's hinge's with it)
            bool Reached(SceneBody? b) => b != null && reached.Contains(b);
            foreach (var (a, b, heat) in _stepHeats)
                if (a < Bodies.Count && b < Bodies.Count && (Reached(Bodies[a]) || b >= 0 && Reached(Bodies[b]))) ContactHeatTotal -= heat;
            _stepHeats.Clear();

            foreach (var j in Joints)
                if (Reached(j.ChildBody) || Reached(j.ParentBody)) j.TakeBackBooks();
            foreach (var c in Couplings)
                if (Reached(c.A.ChildBody) || Reached(c.A.ParentBody) || Reached(c.B.ChildBody) || Reached(c.B.ParentBody)) c.TakeBackBooks();
        }

        /// <summary>
        /// [tasiyan-geri] The way that what is moved by hand and carries these went in the last step: they are put back where they stood on it, not
        /// where it was. (Put back in the world alone, all that broke or bent on a cart fell behind it by a step's way: 12 mm at 12 m/s.) What
        /// their carriers' ways have in common; none where one of them stands.
        /// </summary>
        private (Vec3 Middle, Vec3 Way, Quat Turn, SceneBody? Turns)? CarriedBy(List<SceneBody> all, HashSet<SceneBody> reached, IReadOnlyList<ContactSample> contacts)
        {
            var carriers = new List<SceneBody>();
            bool stands = false;
            void On(SceneBody? a, SceneBody? b)
            {
                if (a == null || !reached.Contains(a)) (a, b) = (b, a);
                if (a == null || !reached.Contains(a) || b is { IsStatic: false }) return;
                if (b is not { Goes: true }) stands = true;
                else if (!carriers.Contains(b)) carriers.Add(b);
            }

            foreach (var c in contacts)
                if (c.NormalForce > 0) On(c.A, c.B);
            foreach (var j in Joints)
                if (j.Enabled && !j.Broken) On(j.ChildBody, j.ParentBody);
            foreach (var t in Tethers)
                if (t.Enabled) On(t.A, t.B);
            if (stands || carriers.Count == 0) return null;

            var middle = Vec3.Zero;
            foreach (var b in all) middle += b.StepFrom.Position / all.Count;
            (Vec3 Way, Quat Turn) Went(SceneBody b)
            {
                var turn = (b.Orientation * b.StepFrom.Orientation.Conjugate).Normalized();
                return (b.Position + turn.Rotate(middle - b.StepFrom.Position) - middle, turn);
            }

            var (way, turned) = Went(carriers[0]);
            bool alike = true;
            foreach (var b in carriers)
            {
                var (w, q) = Went(b);
                alike &= (w - way).Length < 1e-9 && Math.Abs((q * turned.Conjugate).W) > 1 - 1e-15;
                way = new Vec3(Least(way.X, w.X), Least(way.Y, w.Y), Least(way.Z, w.Z));
            }

            bool turns = alike && carriers[0].AngularVelocity.LengthSquared > 0;
            return way.LengthSquared > 0 || turns ? (middle, way, turns ? turned : Quat.Identity, turns ? carriers[0] : null) : ((Vec3, Vec3, Quat, SceneBody?)?)null;

            static double Least(double a, double b) => a * b <= 0 ? 0 : Math.Abs(a) < Math.Abs(b) ? a : b;
        }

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
            Warm(body, heat, point);
        }

        /// <summary>A body's energy of motion at these speeds (J).</summary>
        internal static double Moving(SceneBody b, Vec3 v, Vec3 w)
        {
            var turn = (b.Orientation * b.PrincipalAxes).InverseRotate(w);
            return 0.5 * b.Mass * v.LengthSquared + 0.5 * (b.Inertia.X * turn.X * turn.X + b.Inertia.Y * turn.Y * turn.Y + b.Inertia.Z * turn.Z * turn.Z);
        }

        /// <summary>
        /// [esneme-sekme] A blow's end told anew: a body goes on this much faster than the step left it. What that takes or gives is the blow's heat in
        /// <paramref name="part"/>, the part that sprang; where something that stands still holds that, its push is the ground's.
        /// </summary>
        internal void Fling(SceneBody body, SceneBody part, Vec3 moves, Vec3 turns, bool held)
        {
            var (p0, l0) = Own(body, body.Mass, body.Inertia);
            double was = Moving(body, body.Velocity, body.AngularVelocity);
            body.Velocity += moves;
            body.AngularVelocity += turns;
            Wake(body);
            Wake(part);
            if (held)
            {
                var (p1, l1) = Own(body, body.Mass, body.Inertia);
                _momLinear[(int)MomentumSource.Ground] += p1 - p0;
                _momAngular[(int)MomentumSource.Ground] += l1 - l0;
            }

            if (ContactHeatShare == null) return;
            double heat = was - Moving(body, body.Velocity, body.AngularVelocity);
            ContactHeatTotal += heat;
            Warm(part, heat, part.Position);
        }

        /// <summary>The mass, middle and inverse inertia a push on a body moves: its own, or those of all it is welded to.</summary>
        private (double Mass, Vec3 Centre, Mat3 Inverse) MovesWith(SceneBody b)
        {
            if (WeldedWith(b) is not { } g) return (b.Mass, b.Position, b.InverseInertiaWorld());
            var centre = Vec3.Zero;   // (the parts as they are now: a group keeps its own until its step gathers it)
            foreach (int k in g.Members) centre += Bodies[k].Position * (Bodies[k].Mass / g.Mass);
            return (g.Mass, centre, PartsInertia(g, centre).Inverse());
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
        private (double Work, double Friction, double Spring, double Limit, double Hold, double Flow) _stepBooks;

        /// <summary>[darbe-defteri] What it has booked as the step begins, for a step that is taken back.</summary>
        internal void KeepBooks() => _stepBooks = (WorkSince, FrictionSince, SpringSince, LimitSince, HoldSince, FlowWork);

        internal void TakeBackBooks() => (WorkSince, FrictionSince, SpringSince, LimitSince, HoldSince, FlowWork) = _stepBooks;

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
