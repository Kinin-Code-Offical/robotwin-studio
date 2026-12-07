namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [ikiz-golge] The real twin window's values, kept with the world (docs/gelistirici/tasarim/ikiz-golge.md): which robot,
    /// where its messages come from (a rosbridge address, ws://host:9090, or a recording of twin.feed messages), the topics and
    /// the thresholds. Saving them connects nothing; the window opens with them.
    /// </summary>
    public sealed class WorldTwinSettings
    {
        /// <summary>The robot's id or the id of one of its parts.</summary>
        public string Robot { get; set; } = string.Empty;

        /// <summary>A rosbridge address (ws://…, wss://…) or a recording's path (JSON lines).</summary>
        public string Source { get; set; } = "ws://localhost:9090";

        public string JointsTopic { get; set; } = "/joint_states";

        /// <summary>Optional: a PoseStamped topic, or an Odometry one when its name has "odom".</summary>
        public string? PoseTopic { get; set; }

        public double ThresholdDeg { get; set; } = 3;

        public double ThresholdMm { get; set; } = 50;
    }
}
