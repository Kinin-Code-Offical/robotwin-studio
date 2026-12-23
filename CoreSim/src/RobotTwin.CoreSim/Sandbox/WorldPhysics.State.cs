using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[per-surec] The world's state by ids (<see cref="IWorldState"/>).</summary>
    public sealed partial class WorldPhysics : IWorldState
    {
        public (double Angle, double Speed)? PortMotion(string objectId) => PortJoint(objectId) is { } joint ? (joint.Angle, joint.Speed) : null;

        public double? JointValue(string jointId) => Scene.Joints.FirstOrDefault(j => j.Id == jointId)?.Angle;
    }
}
