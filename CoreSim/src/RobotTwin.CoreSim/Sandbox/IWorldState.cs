using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[per-surec] Where the things of a running world stand and how they move, by their ids: what an arm's or a vehicle's kinematics is measured from.</summary>
    public interface IWorldState
    {
        /// <summary>An object's frame now, its origin at its pose point; null for what has no body.</summary>
        (Vec3 Position, Quat Orientation)? PoseOf(string objectId);

        /// <summary>The same frame in motion: its origin's velocity (m/s) and how it turns (rad/s), in the world.</summary>
        (Vec3 Position, Quat Orientation, Vec3 Velocity, Vec3 AngularVelocity)? MotionOf(string objectId);

        /// <summary>The angle of an object's servo horn or motor shaft against its body (rad); 0 for what has none.</summary>
        double PortAngle(string objectId);

        /// <summary>That shaft's angle over turns (rad) and its speed (rad/s); null for what has none.</summary>
        (double Angle, double Speed)? PortMotion(string objectId);

        /// <summary>A joint's own value (rad or m); null for a joint that is not in the run.</summary>
        double? JointValue(string jointId);

        /// <summary>The bodies of some objects and the joints between them: what forward kinematics is worked out on.</summary>
        ChainReading ChainOf(IReadOnlyCollection<string> objectIds);
    }
}
