using System.Collections.Generic;

namespace RobotTwin.CoreSim.Ros
{
    /// <summary>[per-surec] A running world on ROS at one moment (<see cref="RosWorldLink.Read"/>): its joints, the names no joint has, its free robots and its sensors' topics, and the commands it did not follow with why the last was not.</summary>
    public sealed record RosLinkReading(
        IReadOnlyList<string> Joints, IReadOnlyList<string> UnknownNames, IReadOnlyList<RosBaseReading> Bases, IReadOnlyList<(string Topic, string Kind, long Sent)> Sensors,
        long Refused = 0, Told? Refusal = null);

    /// <summary>A robot free on the ground: its frame and topics, its drive wheels (none: it cannot be driven), m, and the last twist it took (m/s, rad/s).</summary>
    public sealed record RosBaseReading(
        string Frame, string OdomTopic, string CmdVelTopic, IReadOnlyList<string> Wheels, double WheelSeparation, double WheelRadius, long Twists, double Speed, double TurnRate);
}
