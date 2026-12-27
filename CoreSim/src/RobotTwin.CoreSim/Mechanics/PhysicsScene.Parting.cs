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
            (StepFrom, StepFromVelocity, PairMean) = (piece.StepFrom, piece.StepFromVelocity, piece.PairMean);
            WholeMass = 0;
            (BookedMass, BookedInertia) = (Mass, Inertia);   // [darbe-defteri] the rest went on with the other pieces, none was lost
        }
    }

    public sealed partial class SceneBody
    {
        /// <summary>[canli-kirilma] Where it stood as the step began, how it turned, the contact heat it had, and what pushed it from outside in it (kept while the step's contacts are).</summary>
        internal (Vec3 Position, Quat Orientation, Vec3 Spin, double Heat, double Fallen, Vec3 Force, Vec3 Moment) StepFrom;

        /// <summary>[kirik-zaman] What pairs gave it in the step over what their first forces tell (N·s, N·m·s, J), and, of a step that came again, that spread through it (N, N·m).</summary>
        internal (Vec3 Push, Vec3 Twist, double Work, string? Site) PairMore;
        internal (Vec3 Force, Vec3 Moment, string? Site) PairMean;

        /// <summary>[geri-alinan-hiz] A piece of a part began the step where it was in the whole, and has its share, by its mass, of what the whole had and of what pushed it.</summary>
        internal void ShareStep(SceneBody whole)
        {
            var was = whole.StepFrom;
            double share = Mass / whole.Mass;
            var arm = was.Orientation.Rotate(ModelOffset);
            StepFrom = (was.Position + arm, was.Orientation, was.Spin, was.Heat * share, was.Fallen * share, was.Force * share, was.Moment * share);
            StepFromVelocity = whole.StepFromVelocity + was.Spin.Cross(arm);
            PairMean = (whole.PairMean.Force * share, whole.PairMean.Moment * share, whole.PairMean.Site);
        }

        /// <summary>[temas-isisi-yeri] And its cells' parts of that heat.</summary>
        internal double[]? StepFromHeatCells;

        /// <summary>[darbe-defteri] What its fall has lost by its substeps and no landing has booked yet (J).</summary>
        internal double Fallen;
    }

    public sealed partial class PhysicsScene
    {
        private void KeepStepStart(SceneBody b)
        {
            b.StepFrom = (b.Position, b.Orientation, b.AngularVelocity, b.ContactHeat, b.Fallen, b.ExternalForce, b.ExternalTorque);
            b.StepWork = default;
            Array.Clear(b.StepGiven, 0, b.StepGiven.Length);
            b.KeepBegun();
            b.PairMore = default;
            if (_again == null) b.PairMean = default;
            if (b.ContactHeatCells is not { } cells) return;
            if (b.StepFromHeatCells?.Length != cells.Length) b.StepFromHeatCells = new double[cells.Length];
            Array.Copy(cells, b.StepFromHeatCells, cells.Length);
        }

        /// <summary>
        /// [canli-kirilma] The last step taken back for these bodies and for all it reached through them (contacts, joints, ropes): each
        /// stands and moves as it did when the step began. A blow that breaks a part was worked out as if the part held; once it is in
        /// pieces the same blow comes again, on them (<see cref="StepAgain"/>). What their contacts and joints booked in that step is out of the books again.
        /// [tasiyan-geri] What is moved by hand goes back with them, whatever stands on it.
        /// </summary>
        /// <param name="mended">What broke in the step had not yet as it began.</param>
        internal HashSet<SceneBody> TakeBack(IEnumerable<SceneBody> from, IReadOnlyList<ContactSample> contacts, bool mended = false)
        {
            var reached = new HashSet<SceneBody>();
            if (_stepContacts == null) return reached;
            var beside = new Dictionary<SceneBody, List<SceneBody>>();
            void Pair(SceneBody? a, SceneBody? b)
            {
                if (a == null || b == null || a.IsStatic || b.IsStatic) return;
                if (!beside.TryGetValue(a, out var la)) beside[a] = la = new List<SceneBody>();
                if (!beside.TryGetValue(b, out var lb)) beside[b] = lb = new List<SceneBody>();
                la.Add(b);
                lb.Add(a);
            }

            bool Whole(SceneJoint j) => j.Enabled && (!j.Broken || mended && j.BrokeNow);
            foreach (var c in contacts) Pair(c.A, c.B);
            foreach (long key in _stepBeside)   // [itip-biten] Mechanics/PhysicsScene.StepContacts.cs
                if (PairKeys.Of(key) is var (a, b) && a < Bodies.Count && b < Bodies.Count) Pair(Bodies[a], Bodies[b]);
            foreach (var j in Joints)
                if (Whole(j)) Pair(j.ParentBody, j.ChildBody);
            foreach (var c in Couplings)   // [disli-geri] what turns with it through a gear, though nothing else joins the two
                if (Whole(c.A) && Whole(c.B)) Pair(c.A.Mover, c.B.Mover);
            if (mended)   // [miknatis-geri] two that pull each other where they are now, and not by what they had as the step began
                foreach (var f in _pairFields) Pair(f.A, f.B);
            foreach (var t in Tethers)
            {
                if (!t.Enabled) continue;
                if (t.Wraps.Count == 0) Pair(t.A, t.B);
                var before = t.A;
                foreach (var w in t.Wraps)   // [tel-halka] and what it runs round or through
                {
                    Pair(before, w.Body);
                    before = w.Body;
                }

                if (t.Wraps.Count > 0) Pair(before, t.B);
            }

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

            foreach (var b in Bodies)
                if (b.IsStatic && b.IsKinematic) (b.Position, b.Orientation) = (b.StepFrom.Position, b.StepFrom.Orientation);

            Vec3 linear = Vec3.Zero, angular = DriveSpins(reached), given = Vec3.Zero, givenTurn = Vec3.Zero;
            bool wild = false;
            foreach (var b in all)
            {
                wild |= RunsAway(b);
                TakeBackPairs(b, mended);   // [kirik-zaman] Mechanics/PhysicsScene.PairPushes.cs
                (_airWork, _propWork, _wheelWork) = (_airWork - b.StepWork.Air, _propWork - b.StepWork.Prop, _wheelWork - b.StepWork.Wheel);   // [kirbac-geri]
                (_dampingWork, _surfaceWork) = (_dampingWork - b.StepWork.Damping, _surfaceWork - b.StepWork.Surface);
                b.StepWork = default;
                for (int g = 0; g < SceneBody.Givers.Length; g++)
                {
                    Vec3 gave = b.StepGiven[2 * g], turned = b.StepGiven[2 * g + 1];
                    _momLinear[(int)SceneBody.Givers[g]] -= gave;
                    _momAngular[(int)SceneBody.Givers[g]] -= turned;
                    (given, givenTurn) = (given + gave, givenTurn + turned);
                }

                Array.Clear(b.StepGiven, 0, b.StepGiven.Length);
                if (!mended) b.StruckUntil = b.StruckBefore = double.NaN;   // (a blow told anew has none before it)
                if (b.Sheet == null)
                {
                    var (p, l) = Own(b, b.Mass, b.Inertia);
                    (linear, angular) = (linear + p, angular + l);
                }

                b.Position = b.StepFrom.Position;
                b.Orientation = b.StepFrom.Orientation;
                b.Velocity = b.StepFromVelocity;
                b.AngularVelocity = b.StepFrom.Spin;
                b.ContactHeat = b.StepFrom.Heat;
                if (b.ContactHeatCells is { } cells && b.StepFromHeatCells?.Length == cells.Length) Array.Copy(b.StepFromHeatCells, cells, cells.Length);
                b.Fallen = b.StepFrom.Fallen;
                if (b.Sheet == null)
                {
                    var (p, l) = Own(b, b.Mass, b.Inertia);
                    (linear, angular) = (linear - p, angular - l);
                }

                if (!mended) Wake(b);   // [kirbac-geri] (who sleeps in the step was settled as it began)
            }

            bool Reached(SceneBody? b) => b != null && reached.Contains(b);
            foreach (var j in Joints)
                if (Reached(j.ChildBody) || Reached(j.ParentBody)) j.TakeBackBooks();
            angular -= DriveSpins(reached);   // [rotor-tepki] with what their drives' rotors had of theirs
            foreach (var w in Wheels)
                if (Reached(w.Body as SceneBody)) w.TakeBackTurn();   // [kirbac-geri]
            foreach (var p in Propellers)
                if (Reached(p.Body as SceneBody)) p.TakeBackTurn();

            // [darbe-defteri] what gave them their momentum in it gives it again: their weight, what pushed them and the rest each its own, the ground what is left
            _momLinear[(int)MomentumSource.Ground] -= linear - given;
            _momAngular[(int)MomentumSource.Ground] -= angular - givenTurn;
            TakeBackHolds(reached);   // [kirik-firlatma] Mechanics/PhysicsScene.Holds.cs

            // [darbe-defteri] each its own (the whole of the motion's loss was taken off the contacts' heat, a bent part's hinge's with it)
            foreach (var (a, b, heat) in _stepHeats)
                if (a < Bodies.Count && b < Bodies.Count && (Reached(Bodies[a]) || b >= 0 && Reached(Bodies[b]))) ContactHeatTotal -= heat;
            _stepHeats.RemoveAll(s => s.A < Bodies.Count && s.B < Bodies.Count && (Reached(Bodies[s.A]) || s.B >= 0 && Reached(Bodies[s.B])));

            foreach (var (still, by, heat, cell) in _stillHeats)
            {
                if (!Reached(by)) continue;
                still.ContactHeat -= heat;
                if (still.ContactHeatCells is { } warmed && cell >= 0 && cell < warmed.Length) warmed[cell] -= heat;
            }

            var warm = wild ? _stillHeats.Where(s => Reached(s.By)).Select(s => s.Still).ToHashSet() : null;
            _stillHeats.RemoveAll(s => Reached(s.By));
            if (warm != null) LayBooksAnew(reached, warm);   // [tasan-defter] Mechanics/PhysicsScene.WildLives.cs

            foreach (var c in Couplings)
                if (Reached(c.A.ChildBody) || Reached(c.A.ParentBody) || Reached(c.B.ChildBody) || Reached(c.B.ParentBody)) c.TakeBackBooks();
            return reached;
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
        private (double Work, double Friction, double Spring, double Limit, double Hold, double Flow, double Run, double Spin) _stepBooks;

        /// <summary>[darbe-defteri] What it has booked as the step begins, and how its drive's rotor turned, for a step that is taken back.</summary>
        internal void KeepBooks() => _stepBooks = (WorkSince, FrictionSince, SpringSince, LimitSince, HoldSince, FlowWork, DriveRun, SpinGiven);

        internal void TakeBackBooks() => (WorkSince, FrictionSince, SpringSince, LimitSince, HoldSince, FlowWork, DriveRun, SpinGiven) = _stepBooks;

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
