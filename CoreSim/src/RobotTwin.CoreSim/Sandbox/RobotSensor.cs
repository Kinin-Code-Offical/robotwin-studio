using System;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [ros] A sensor a robot description declares on a part (Gazebo's <c>&lt;sensor&gt;</c> in a URDF): a laser scanner, an IMU,
    /// a camera, a depth camera, a distance or a contact sensor, simulated from this world: a sensor of the run by its name
    /// (<see cref="Automation.SensorRegistry"/>), published on ROS while it runs (<see cref="Ros.RosWorldLink"/>). Kept with the
    /// part, so a saved world keeps its robot's sensors.
    /// </summary>
    public sealed class RobotSensor
    {
        /// <summary>"lidar" (a laser scanner), "imu", "camera", "depth", "range" (the nearest thing in a beam) or "contact".</summary>
        public string Kind { get; set; } = "lidar";

        public string Name { get; set; } = string.Empty;

        /// <summary>The ROS topic (relative to the robot's namespace, e.g. "scan") and the frame its messages carry.</summary>
        public string Topic { get; set; } = string.Empty;

        public string Frame { get; set; } = string.Empty;

        /// <summary>Messages per second.</summary>
        public double Rate { get; set; } = 10;

        /// <summary>Where it sits in the part's frame: x, y, z (m), roll, pitch, yaw (rad).</summary>
        public double[] Pose { get; set; } = new double[6];

        /// <summary>A scanner's rays: how many, from which angle to which (rad, counter-clockwise about its z), and its range (m).</summary>
        public int Samples { get; set; } = 360;

        public double MinAngle { get; set; } = -Math.PI;

        public double MaxAngle { get; set; } = Math.PI;

        public double MinRange { get; set; } = 0.1;

        public double MaxRange { get; set; } = 10;

        /// <summary>Gaussian noise σ: of the range (m) for a scanner, of the angular rate (rad/s) for an IMU.</summary>
        public double Noise { get; set; }

        /// <summary>An IMU's acceleration noise σ (m/s²).</summary>
        public double AccelNoise { get; set; }

        /// <summary>[robot-algilayici] A scanner's planes, from MinElevation to MaxElevation (rad, up from its x–y plane); 1: the plane alone.</summary>
        public int Layers { get; set; } = 1;

        public double MinElevation { get; set; }

        public double MaxElevation { get; set; }

        /// <summary>
        /// [robot-algilayici] A camera's or a depth camera's picture in pixels, its horizontal field of view (rad) and its lens's
        /// k1, k2, p1, p2 (null: none); MinRange and MaxRange are the nearest and the farthest it sees. Its <see cref="Noise"/>
        /// is a colour's, of 1, or a depth's, in metres. A distance sensor's field of view is its beam's, as ROS is told it.
        /// </summary>
        public int Width { get; set; } = 640;

        public int Height { get; set; } = 480;

        public double HorizontalFov { get; set; } = 1.047;

        public double[]? Lens { get; set; }

        /// <summary>[robot-algilayici] The topics a camera's calibration and a depth camera's or a scanner's points go to; empty: not published.</summary>
        public string InfoTopic { get; set; } = string.Empty;

        public string PointsTopic { get; set; } = string.Empty;

        /// <summary>[robot-algilayici] A distance sensor that hears an echo (ROS's ULTRASOUND); false: it sees light come back (INFRARED).</summary>
        public bool Sound { get; set; }
    }
}
