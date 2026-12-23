using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [canli-hasar] A hinge of metal that flows. It holds its turn as rigidly as a weld, solved as one with the joints beside it, with a moment
    /// up to its yield; past it, it turns with that moment against it, as its friction does (Mechanics/PhysicsScene.Axes.cs), and where it stops
    /// it is held anew. Pushed with that moment as a motor pushes, for a substep at a time, it did not know when it had stopped a
    /// bar that a blow set going: it threw it back, 61 mJ of its own for a half-kilogram block's bounce. Held whatever it took and let flow from the
    /// next substep on, a strip that flows at 26 N·m passed 165 N·m on for one, and broke beside the bend.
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

        /// <summary>The turn that stays (rad): where it holds, or has flowed to.</summary>
        internal double Set => double.IsNaN(SetAngle) ? Angle : Reached(Angle);

        /// <summary>Where it holds once it stands at an angle (rad): there if it flowed to it, else where it held.</summary>
        internal double Reached(double angle) => Flows > 0 ? Math.Max(SetAngle, angle) : Flows < 0 ? Math.Min(SetAngle, angle) : SetAngle;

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

        /// <summary>What turning it has taken (J).</summary>
        internal double FlowWork;
    }

    public sealed partial class PhysicsScene
    {
        private bool _passing;   // a hinge hangs on a fixed end

        /// <summary>A hinge of metal: the speed that brings its turn back to where it holds; what flowed holds where it came to.</summary>
        private double HoldSet(SceneJoint j, double value, double h)
        {
            _passing |= j.Through != null;
            j.SetAngle = double.IsNaN(j.SetAngle) ? value : j.Reached(value);
            return (j.SetAngle - value) / h;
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
                var own = j.SubTorque;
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
    }
}
