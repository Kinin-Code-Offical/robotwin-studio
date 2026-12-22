using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [canli-hasar] A hinge of metal that flows. Under its yield moment it is held where it is, as rigidly as a weld, solved as one with
    /// the joints beside it; past it, it turns with that moment against it, a known push like a motor's, and where it stops it is held
    /// anew. A friction row would do the same on paper: between a clamp's end of eight grams and the bar it holds, it gave 44 of
    /// its 82 N·m, for every pass stopped only what eight grams weigh.
    /// </summary>
    public sealed partial class SceneJoint
    {
        /// <summary>The moments the hinge flows at (N·m), turning forwards and (negative) backwards; 0: an ordinary hinge.</summary>
        public double YieldTorque { get; set; }

        public double YieldBack { get; set; }

        /// <summary>Which way it flows now; 0 while it holds.</summary>
        public int Flows { get; internal set; }

        /// <summary>Where it holds (rad), or the farthest it has flowed. NaN: where it is when it is next looked at.</summary>
        internal double SetAngle = double.NaN;

        /// <summary>
        /// A light end fixed to what stands still, that this hinge hangs on by way of it: the hinge is the still body's, for such an end moves
        /// nowhere, and a few grams between two joints carrying hundreds of newtons are no work for a solver. What the hinge passes goes
        /// through the end and through <see cref="Holder"/>, the joint that fixes it, and is read and breaks there.
        /// </summary>
        internal SceneBody? Through;

        internal SceneJoint? Holder;

        /// <summary>The joint on another parent (null: the world), where everything stands: its place, its axis and its turn stay.</summary>
        internal void HangOn(SceneBody? parent, SceneBody? through, SceneJoint? holder)
        {
            (Through, Holder) = (through, holder);
            if (ReferenceEquals(parent, ParentBody)) return;
            Quat q = ParentBody?.Orientation ?? Quat.Identity, to = parent?.Orientation ?? Quat.Identity;
            Vec3 at = (ParentBody?.Position ?? Vec3.Zero) + q.Rotate(AnchorP), axis = q.Rotate(AxisP);
            var rest = q * Rest;
            ParentBody = parent;
            AnchorP = to.InverseRotate(at - (parent?.Position ?? Vec3.Zero));
            AxisP = to.InverseRotate(axis);
            Rest = (to.Conjugate * rest).Normalized();
            (A, B) = parent != null ? (parent, ChildBody) : (ChildBody, (SceneBody?)null);
        }

        /// <summary>What pushes the child about the axis: the motor, and the metal against the way it flows.</summary>
        internal double AxisTorque => MotorTorque - FlowTorque;

        /// <summary>The moment the metal stands against the turn with in this substep.</summary>
        internal double FlowTorque;

        /// <summary>Its speed as the last substep began (rad/s), and whether it waits for a blow: it stands against nothing until something turns it.</summary>
        internal double FlowSpeed;

        internal bool Waits;

        /// <summary>What turning it has taken (J).</summary>
        internal double FlowWork;

        /// <summary>It is to flow under a blow that comes in the next step.</summary>
        internal void AwaitBlow(int way) => (Flows, FlowTorque, FlowSpeed, Waits) = (way, 0, 0, true);

        /// <summary>Which way a moment on the child (N·m) makes it flow; 0: it holds.</summary>
        internal int FlowsUnder(double moment) => moment > YieldTorque * (1 + 1e-6) ? 1 : moment < YieldBack * (1 + 1e-6) ? -1 : 0;
    }

    public sealed partial class PhysicsScene
    {
        private bool _passing;   // a hinge hangs on a fixed end

        /// <summary>A hinge of metal under its moment: its turn is held too.</summary>
        private void HoldSet(SceneJoint j, int ji, int p, int c, Vec3 axis, double value)
        {
            _passing |= j.Through != null;
            if (double.IsNaN(j.SetAngle)) j.SetAngle = value;
            if (j.Flows != 0)
            {
                j.SetAngle = j.Flows > 0 ? Math.Max(j.SetAngle, value) : Math.Min(j.SetAngle, value);
                j.Impulse[RoleAng0] = 0;
                return;
            }

            AddAngular(ji, RoleAng0, p, c, axis, value - j.SetAngle);
        }

        /// <summary>
        /// What the metal of a flowing hinge stands against its turn with in the coming substep: the moment it flows at, and no more than stops
        /// it. What turned it in the substep before is known by how its speed changed; a piece of a gram would else be thrown back by a moment
        /// meant for a bar.
        /// </summary>
        private void StandAgainst(SceneJoint j, double h)
        {
            if (j.Flows == 0)
            {
                j.FlowTorque = 0;
                return;
            }

            var axis = j.WorldAxis;
            double give = 0, spin = 0;

            // how easily it turns, its two sides held together at its point
            var off = Vec3.Zero;
            var point = Mat3.Zero;
            foreach (var (b, side) in new[] { (j.ChildBody, 1), (j.ParentBody, -1) })
            {
                if (b is not { IsStatic: false } || Stands(b.Slot)) continue;   // [duran-kaynak] fixed to what cannot move: it gives nothing
                var inverse = b.InverseInertiaWorld();
                var turns = inverse * axis;
                var arm = j.WorldAnchor - b.Position;
                var skew = Mat3.Skew(arm);
                give += axis.Dot(turns);
                spin += side * axis.Dot(b.AngularVelocity);
                off += turns.Cross(arm);
                point += Mat3.Identity * (1 / b.Mass) - skew * inverse * skew;
            }

            if (give > 0) give = Math.Max(1e-6 * give, give - off.Dot(point.Inverse() * off));
            double stands = j.Flows > 0 ? j.YieldTorque : j.YieldBack;
            if (give > 0)
            {
                double stops = (2 * spin - j.FlowSpeed) / give / h + j.FlowTorque;
                stands = j.Flows > 0 ? Math.Min(stands, Math.Max(0, stops)) : Math.Max(stands, Math.Min(0, stops));
            }

            (j.FlowTorque, j.FlowSpeed) = (stands, spin);
        }

        /// <summary>
        /// What the hinges that hang on a fixed end pass over the substep, put on the end and on the joint that fixes it. [duran-kaynak] A weld to
        /// what cannot move has its load from what is on the parts beyond it: the end's is enough there. Given to that weld as well, it came
        /// back with its sign turned, and a bent bar's free side was read at half its stress.
        /// </summary>
        private void PassThrough(double h)
        {
            foreach (var j in Joints)
            {
                if (j.Holder is not { Broken: false, Enabled: true } holder || j.Through == null || !j.Enabled || j.Broken || JointAsleep(j)) continue;
                var own = j.SubTorque - j.WorldAxis * (j.FlowTorque * h);
                if (InWeldGroup(j.Through.Slot))
                {
                    j.Through.StepJointImpulse -= j.SubForce;
                    j.Through.StepJointAngular -= own + (j.WorldAnchor - j.Through.Position).Cross(j.SubForce);
                    if (IsFixedWeld(holder)) continue;
                }

                double side = ReferenceEquals(holder.ChildBody, j.Through) ? 1 : -1;
                var turn = own + (j.WorldAnchor - holder.WorldAnchor).Cross(j.SubForce);
                holder.SubForce += j.SubForce * side;
                holder.SubTorque += turn * side;
            }
        }

        /// <summary>As a substep ends: what was held past its moment flows from here, and what flowed is held where it stopped.</summary>
        private static void Yield(SceneJoint j, double h)
        {
            j.FlowWork += j.FlowTorque * (j.FlowSpeed + j.Speed) / 2 * h;
            if (j.Flows == 0)
            {
                double held = -j.Impulse[RoleAng0] / h;
                j.Flows = j.FlowsUnder(held);
                if (j.Flows == 0) return;
                (j.FlowTorque, j.FlowSpeed, j.Waits) = (held, j.Speed, false);
                j.Impulse[RoleAng0] = 0;
            }
            else if (j.Speed * j.Flows > 1e-9) j.Waits = false;
            else if (!j.Waits) (j.Flows, j.SetAngle) = (0, double.NaN);   // held where it is: drawn back to the farthest it was it would be given work
        }
    }
}
