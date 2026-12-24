using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>A body of a jointed chain and where it stands; <paramref name="Main"/>: it is the one its object stands by.</summary>
    public sealed record ChainBody(string Id, string ObjectId, bool Main, Vec3 Position, Quat Orientation);

    /// <summary>
    /// A joint of a chain: its bodies by their places in <see cref="ChainReading.Bodies"/> (its parent −1: the world), its anchor and axis in
    /// its parent's frame and its value (rad or m).
    /// </summary>
    public sealed record ChainJoint(string Id, int Parent, int Child, Vec3 Anchor, Vec3 Axis, double Value);

    /// <summary>Some objects' bodies, the joints between them (and to the world), and the object that hangs from none of the others.</summary>
    public sealed record ChainReading(string Base, IReadOnlyList<ChainBody> Bodies, IReadOnlyList<ChainJoint> Joints);
}
