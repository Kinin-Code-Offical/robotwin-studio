using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[teknik-resim] A round hole of a part, in the part's own frame (metres).</summary>
    public sealed class PartHole
    {
        /// <summary>The middle of its open end; of a through hole, of the end the axis points to.</summary>
        public Vec3 At { get; internal set; }

        /// <summary>Out of the hole, through its open end.</summary>
        public Vec3 Axis { get; internal set; }

        public double Diameter { get; internal set; }

        /// <summary>The length of its wall.</summary>
        public double Depth { get; internal set; }

        /// <summary>Open at both ends.</summary>
        public bool Through { get; internal set; }
    }

    /// <summary>
    /// [teknik-resim] The round holes of a part, read from its surface: a round wall (<see cref="SurfaceMap"/>) that looks at its own axis and goes
    /// all the way round it. An end is closed when something stands across its rim right there: a floor, or the ledge of a narrower hole.
    /// </summary>
    public static class PartHoles
    {
        public static List<PartHole> Of(MeshModel surface)
        {
            var map = SurfaceMap.Of(surface);
            var m = map.Surface;
            var found = new List<PartHole>();
            foreach (var wall in map.Faces().Where(f => f.Kind == SurfaceSpotKind.Wall && f.Triangles.Count > 0))
            {
                Vec3 axis = wall.Direction, u = Across(axis), v = axis.Cross(u);
                double inward = 0, low = double.MaxValue, high = double.MinValue;
                var around = new List<double>();
                foreach (int t in wall.Triangles)
                {
                    var (a, b, c) = m.Triangle(t);
                    var middle = (a + b + c) / 3 - wall.At;
                    inward += (b - a).Cross(c - a).Dot(middle - axis * middle.Dot(axis));
                    foreach (var p in new[] { a - wall.At, b - wall.At, c - wall.At })
                    {
                        around.Add(Math.Atan2(p.Dot(v), p.Dot(u)));
                        (low, high) = (Math.Min(low, p.Dot(axis)), Math.Max(high, p.Dot(axis)));
                    }
                }

                if (inward >= 0) continue;   // a boss, a shaft
                around.Sort();
                double gap = around[0] + 2 * Math.PI - around[around.Count - 1];
                for (int i = 1; i < around.Count; i++) gap = Math.Max(gap, around[i] - around[i - 1]);
                if (gap > 40 * Math.PI / 180) continue;   // a slot's end, a rounded corner: a wall's facets turn by 35° at the most

                bool Closed(double end, double way)
                {
                    int blocked = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        double angle = (k + 0.37) * Math.PI / 4, near = 0.15 * wall.Radius;
                        // from a little inside the end, close along the wall
                        var from = wall.At + (u * Math.Cos(angle) + v * Math.Sin(angle)) * (0.85 * wall.Radius) + axis * (end - way * Math.Min(near, (high - low) / 2));
                        if (map.Hits(from, axis * way) is { Count: > 0 } hits && hits[0].Far <= 2 * near) blocked++;
                    }

                    return blocked >= 4;
                }

                bool up = !Closed(high, 1), down = !Closed(low, -1);
                if (!up && !down) continue;   // a bubble inside
                found.Add(new PartHole
                {
                    At = wall.At + axis * (up ? high : low), Axis = up ? axis : -axis, Diameter = 2 * wall.Radius, Depth = high - low, Through = up && down
                });
            }

            return found;
        }

        private static Vec3 Across(Vec3 axis) => axis.Cross(Math.Abs(axis.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX).Normalized();
    }
}
