using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yuk-eklem] The timed loads on hinges and slides: a twist or a push between the joint's two parts, each way on one of them, so
    /// nothing is given to the world they stand in; or the joint's speed or place, kept by the solver as a motor of the joint's
    /// own would, with the force it takes or with <see cref="TimedLoad.Limit"/> at most. A motor the joint has waits while a load
    /// has the joint and goes on after it.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private void StepJointLoad(RunningLoad r, double t0, double t1)
        {
            var l = r.Load;
            double zero = l.When == null ? 0 : r.Fired ?? double.NaN;
            if (r.Joint is not { Enabled: true, Broken: false } j || (double.IsNaN(zero) ? null : l.On(t0 - zero, t1 - zero) + zero) is not { } since)
            {
                if (r.On) Finish(r);
                return;
            }

            if (!r.On || since != r.Since)
            {
                r.On = true;
                r.Since = since;
                TellStart(r);
            }

            bool hinge = j.Kind == JointKind.Hinge;
            var axis = j.WorldAxis;
            double from = t0 - since, to = t1 - since;
            var now = new LoadState(t0, new Vec3(j.Angle + j.Speed * ReadAhead(j.ChildBody), 0, 0), new Vec3(j.Speed, 0, 0));
            double value = (l.HasFunctions ? l.VectorSum(from, to, now).X : l.X * l.ShapeSum(from, to)) / Step, most = l.Peak().Most;
            r.Level = most > 0 ? value / most : 0;
            r.Point = AnchorNow(j);
            if (l.Kind == TimedLoadKind.JointForce)
            {
                r.Value = new Vec3(value, 0, 0);
                if (value != 0) Between(r, j, hinge, axis * value);
            }
            else
            {
                r.Own ??= (j.Drive, j.TargetSpeed, j.TargetAngle, j.MaxTorque, j.Stiffness, j.Damping);
                double speed = value;
                if (l.Kind == TimedLoadKind.JointPosition)
                {
                    // where it is to be at the step's two ends, and what it is off now made up at the joints' motors' own rate
                    double At(double t) => l.VectorAt(Math.Max(0, Math.Min(l.Duration * (1 - 1e-12), t)), now).X;
                    double a = At(from), b = At(to);
                    value = b;
                    speed = (b - a) / Step + DriveGain * (a - j.Angle);
                }

                j.Drive = JointDrive.Velocity;
                j.Damping = 0;
                j.TargetSpeed = speed;
                j.MaxTorque = l.Limit ?? double.PositiveInfinity;
                r.Value = new Vec3(value, 0, 0);
                var held = axis * j.DriveTorque;   // the last step's
                if (hinge) r.Torque = held;
                else r.Force = held;
            }

            if (j.ParentBody is { IsStatic: false } p) Scene.Wake(p);
            if (!j.ChildBody.IsStatic) Scene.Wake(j.ChildBody);
        }

        /// <summary>A twist or a push of the joint's child, and its answer on the parent, both at the joint's place.</summary>
        private void Between(RunningLoad r, SceneJoint j, bool hinge, Vec3 on)
        {
            void On(SceneBody? b, Vec3 v)
            {
                if (b == null || b.IsStatic) return;
                if (hinge) Give(b, b.Position, Vec3.Zero, v, false);
                else Give(b, r.Point, v, Vec3.Zero, false);
            }

            On(j.ChildBody, on);
            On(j.ParentBody, -on);
            if (hinge) r.Torque = on;
            else r.Force = on;
        }

        private static Vec3 AnchorNow(SceneJoint j) => j.ChildBody.Position + j.ChildBody.Orientation.Rotate(j.AnchorC);

        /// <summary>The joint's own motor takes it again.</summary>
        private static void GiveBack(RunningLoad r)
        {
            if (r.Own is not { } own || r.Joint is not { } j) return;
            (j.Drive, j.TargetSpeed, j.TargetAngle, j.MaxTorque, j.Stiffness, j.Damping) = own;
            r.Own = null;
        }
    }
}
