using System;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneJoint
    {
        /// <summary>
        /// [tutulan-eklem] Held still this step by what holds it (its drive at rest, its stop, its friction): it rides with the
        /// rigid body it hangs on, as a weld, until its load is more than they hold.
        /// </summary>
        public bool Held { get; internal set; }

        /// <summary>[tutulan-eklem] How long (s) it has not moved.</summary>
        internal double StillFor;

        /// <summary>[tutulan-eklem] Whether it carried its load in its group's tree this step (a joint closing a loop carries none).</summary>
        internal bool Carried;
    }

    /// <summary>
    /// [tutulan-eklem] A hinge or a slider that stands still where something holds it — its drive asking for no speed, its stop,
    /// its friction — moves as part of the rigid body it hangs on: a car's closed doors and bonnet, held shut by their drives,
    /// were seven joints more in the system its chassis was solved with each substep, and made it run at half the speed. Its
    /// load comes from the group's inverse dynamics like a weld's; the step that load passes what holds it that way (the drive's
    /// torque, the friction; a stop holds without end on its own side) it is let go and solved as a joint again, from rest. A
    /// joint geared or belted to another, sprung, pushed by a constant torque or breakable is never held.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>Joints at rest are held as part of the body they ride on (default). Off: every joint is solved each substep.</summary>
        public bool HoldJoints { get; set; } = true;

        /// <summary>How long (s) a joint stands still before it is held.</summary>
        private const double HoldAfter = 0.05;

        /// <summary>The speed (rad/s; a slider's m/s at a tenth) under which a joint stands still, and how near its stop it is at it.</summary>
        private const double HoldStill = 1e-3, HoldNear = 2e-3;

        /// <summary>Which joints are held this step (before the welded groups are gathered).</summary>
        private void ChooseHeld(double dt)
        {
            foreach (var j in Joints)
            {
                if (!MayHold(j))
                {
                    j.Held = false;
                    j.StillFor = 0;
                    continue;
                }

                if (j.Held) continue;   // until its load lets it go (ReleaseHeld)
                double still = j.Kind == JointKind.Slider ? 0.1 * HoldStill : HoldStill;
                j.StillFor = Math.Abs(j.Speed) < still ? j.StillFor + dt : 0;
                j.Held = j.StillFor >= HoldAfter;
            }
        }

        private bool MayHold(SceneJoint j)
        {
            if (!HoldJoints || !j.Enabled || j.Broken || j.B == null || j.Kind is not (JointKind.Hinge or JointKind.Slider)) return false;
            int p = j.ParentSlot, c = j.ChildSlot;
            if (p < 0 || c < 0 || p == c || Bodies[p].IsStatic || Bodies[c].IsStatic) return false;
            if (!double.IsPositiveInfinity(j.BreakForce) || !double.IsPositiveInfinity(j.BreakTorque)) return false;
            if (j.MotorTorque != 0 || j.SpringStiffness != 0 || j.YieldTorque > 0) return false;
            if (j.Drive == JointDrive.Position) return false;
            if (j.Drive == JointDrive.Velocity && Math.Abs(j.TargetSpeed) > (j.Kind == JointKind.Slider ? 0.1 * HoldStill : HoldStill)) return false;
            foreach (var cp in Couplings)
                if (ReferenceEquals(cp.A, j) || ReferenceEquals(cp.B, j)) return false;
            HoldsUpTo(j, out double up, out double down);
            return up > 0 || down > 0;
        }

        /// <summary>The most the joint's holders give the child turning it each way about the axis (or along it): N·m or N.</summary>
        private static void HoldsUpTo(SceneJoint j, out double up, out double down)
        {
            double both = j.Friction + j.BearingFriction + (j.Drive == JointDrive.Velocity && j.Damping == 0 ? j.MaxTorque : 0);
            up = down = both;
            double near = j.Kind == JointKind.Slider ? 0.1 * HoldNear : HoldNear;
            if (j.Lower is double lo && j.Angle <= lo + near) up = double.PositiveInfinity;   // its stop pushes it back up
            if (j.Upper is double hi && j.Angle >= hi - near) down = double.PositiveInfinity;
        }

        /// <summary>Lets go of the held joints whose load passed what holds them (after the welds' loads are known).</summary>
        private void ReleaseHeld()
        {
            foreach (var j in Joints)
            {
                if (!j.Held) continue;
                if (!SameWeldGroup(j.ParentSlot, j.ChildSlot) || !j.Carried)
                {
                    j.Held = false;   // not in a group, or closing a loop (no load of its own known)
                    j.StillFor = 0;
                    continue;
                }

                var axis = j.WorldAxis.Normalized();
                double load = j.Kind == JointKind.Slider ? j.ReactionForce.Dot(axis) : j.ReactionTorque.Dot(axis);
                HoldsUpTo(j, out double up, out double down);
                j.Speed = 0;
                bool stop = (load > 0 && double.IsPositiveInfinity(up)) || (load < 0 && double.IsPositiveInfinity(down));
                j.DriveTorque = j.Drive == JointDrive.Velocity && !stop ? load : 0;
                if (load > up || -load > down)
                {
                    j.Held = false;
                    j.StillFor = 0;
                }
            }
        }
    }
}
