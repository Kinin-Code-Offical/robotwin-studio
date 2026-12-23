using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [disli-verim] A gearbox between a joint's drive and what the joint turns. Its loss is friction in proportion to the torque
    /// that enters it, from whichever side: (1 − η) of the drive's while the drive turns the load, (1 − η) of the load's while the
    /// load turns the drive. The solver takes it with the joint's other friction, so it also holds what stands (a weight on the
    /// gears of a motor without current) and its heat goes where a bearing's does. [rotor-kuru] The dry friction of the drive's own
    /// rotor (brushes, bearings) goes the same way: in the drive's own equation it is a curve through zero speed, and an arm on a
    /// motor without current sank slowly under any weight.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// The friction (N·m) a gearbox of this efficiency makes at the joint, from what its two sides carried in the last substep,
        /// with the rotor's own <paramref name="dry"/> friction (N·m, times the ratio) before the gears.
        /// </summary>
        internal double GearFriction(SceneJoint joint, double efficiency, double dry)
        {
            double eta = Math.Max(0.05, Math.Min(1, efficiency)), drive = 0, load = 0;
            // a joint held still (PhysicsScene.HeldJoints.cs) is not solved: what it holds is known from the train it stands in, or, on the
            // ground, where that is not known joint by joint, from when it was solved last
            if (joint.Held)
            {
                drive = joint.DriveTorque;
                load = joint.StandsAsSolved ? joint.HeldGiven : joint.HeldLoad + (joint.Grounded ? joint.GroundLoad : 0);
            }
            else if (_h > 0)
            {
                drive = joint.Impulse[RoleDrive] / _h;
                load = drive + joint.Impulse[RoleFriction] / _h;
            }

            drive = Math.Abs(drive);
            load = Math.Abs(load);
            // driving, η(drive − dry) reaches the load; driven, η·load comes to the rotor and drive + dry hold it; at rest anything between
            double f = Math.Max((1 - eta) * drive + eta * dry, (1 - eta) * load + dry), most = (1 / eta - 1) * drive + dry / eta;
            return double.IsFinite(f) ? Math.Min(f, most) : dry;
        }
    }
}
