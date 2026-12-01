using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [r-sensor] A LiDAR's scans over a render: each one's time, where the sensor stood and the points it hit (world, m).
    /// A frame is [origin x, y, z, then x, y, z per point].
    /// </summary>
    public sealed class LidarTrack
    {
        public string ObjectId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<double> Times { get; } = new List<double>();
        public List<float[]> Frames { get; } = new List<float[]>();

        public void Add(double time, Vec3 origin, IReadOnlyList<Vec3> points)
        {
            var f = new float[3 + 3 * points.Count];
            f[0] = (float)origin.X;
            f[1] = (float)origin.Y;
            f[2] = (float)origin.Z;
            for (int i = 0; i < points.Count; i++)
            {
                f[3 + 3 * i] = (float)points[i].X;
                f[4 + 3 * i] = (float)points[i].Y;
                f[5 + 3 * i] = (float)points[i].Z;
            }

            Times.Add(time);
            Frames.Add(f);
        }

        /// <summary>The scan nearest <paramref name="time"/>, or -1 without one.</summary>
        public int At(double time)
        {
            int best = -1;
            for (int i = 0; i < Times.Count; i++)
                if (best < 0 || System.Math.Abs(Times[i] - time) < System.Math.Abs(Times[best] - time)) best = i;
            return best;
        }
    }
}
