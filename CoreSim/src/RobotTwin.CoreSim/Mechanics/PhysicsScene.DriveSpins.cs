using System;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneJoint
    {
        /// <summary>
        /// [rotor-tepki] The angular momentum the drive's own rotor has about the joint's axis for each rad/s of <see cref="DriveRun"/> (kg·m²): its
        /// inertia times its gear ratio, for it turns that many times as fast. The parent carries it: it takes the reaction as the rotor gathers
        /// speed, and turning across the axis it turns that momentum too. Nothing (the default): a drive whose rotor has none to speak of.
        /// </summary>
        public double DriveSpin { get; set; }

        /// <summary>The speed whose momentum the parent has given the rotor so far; and the push it gave over the substep.</summary>
        internal double SpinGiven, SpinPush;
    }

    /// <summary>
    /// [rotor-tepki] What a motor's rotor turns away from, its stator turns against. The rotor is no body of the scene: its inertia stands behind
    /// the joint's drive (<see cref="SceneJoint.DriveInertia"/>), which gives the shaft its torque and the stator the reaction to that, and what
    /// sped the rotor itself up came from nowhere. A motor floating free with its ball had, at 41 rad/s behind a gear of 21, 4.7e-4 N·m·s about its
    /// axis that nothing had given it. Each substep the stator takes −S·Δω of what the rotor gained in the last, and the momentum S·ω it carries
    /// is in its gyroscopic step (H beside I·ω), so a craft yaws as its motors speed up and leans as it turns their rotors.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private Vec3[] _carried = new Vec3[16];   // by solver body: the momentum of the drives' rotors it carries (world)
        private bool _carries;

        private void TakeDriveSpins(int count, double h)
        {
            if (_carries) Array.Clear(_carried, 0, _carried.Length);
            _carries = false;
            foreach (var j in Joints)
            {
                j.SpinPush = 0;
                if (Aside(j)) continue;   // [kenarda-duran]
                if (j.DriveSpin == 0 || !j.Enabled || j.Broken || j.Kind != JointKind.Hinge) continue;
                double run = j.DriveInertia > 0 ? j.DriveRun : j.SpinGiven, gained = j.DriveSpin * (run - j.SpinGiven);
                var axis = j.WorldAxis;
                j.SpinGiven = run;
                int p = j.ParentSlot;
                if (Stands(p) || Bodies[p].IsStatic)
                {
                    if (gained != 0) Impulse(MomentumSource.Ground, Vec3.Zero, Vec3.Zero, axis * gained);
                    continue;
                }

                if (gained != 0)
                {
                    j.SpinPush = -gained / h;
                    Bodies[p].AddTorque(axis * j.SpinPush);
                }

                if (run == 0) continue;
                if (_carried.Length < count) Array.Resize(ref _carried, 2 * count);
                _carried[SolverIndex(p)] += axis * (j.DriveSpin * run);
                _carries = true;
            }
        }

        private Vec3 CarriedSpin(int solver) => _carries && solver < _carried.Length ? _carried[solver] : Vec3.Zero;

        /// <summary>The momentum of the drives' rotors (of these bodies' only), as far as the bodies and the ground have given it.</summary>
        private Vec3 DriveSpins(System.Collections.Generic.HashSet<SceneBody>? of = null)
        {
            var sum = Vec3.Zero;
            foreach (var j in Joints)
                if ((of == null || of.Contains(j.ChildBody) || j.ParentBody != null && of.Contains(j.ParentBody)) && j.DriveSpin != 0 && j.SpinGiven != 0 && j.Kind == JointKind.Hinge) sum += j.WorldAxis * (j.DriveSpin * j.SpinGiven);
            return sum;
        }
    }
}
