using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [fir-sacma] Many obstacles strewn over the floor at once, for LiDAR and navigation tests: boxes, stones (spheres) or
    /// posts (cylinders) of random size between a least and a most, turned at random, within a circle, none inside another
    /// or inside what stands there already (by their footprints' circles). The same seed strews the same field.
    /// </summary>
    public static class WorldScatter
    {
        /// <summary>The objects added (fewer than asked when the circle could not hold them apart).</summary>
        public static List<WorldObject> Scatter(WorldDocument world, string shape, int count, double centerX, double centerY, double radius,
            double sizeMin, double sizeMax, int seed = 1, string material = "PLA", bool fixedInPlace = true)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count), "at least one");
            if (!(radius > 0)) throw new ArgumentOutOfRangeException(nameof(radius), "above 0");
            if (!(sizeMin > 0) || sizeMax < sizeMin) throw new ArgumentOutOfRangeException(nameof(sizeMin), "0 < least ≤ most");
            if (shape != "box" && shape != "sphere" && shape != "cylinder") throw new ArgumentOutOfRangeException(nameof(shape), "box | sphere | cylinder");
            var rng = new Random(seed);
            // what stands there already, as circles on the floor
            var taken = world.Objects.Select(o => (o.Pose.X, o.Pose.Y, R: 0.5 * Math.Sqrt(o.SizeX * o.SizeX + o.SizeY * o.SizeY))).ToList();
            var added = new List<WorldObject>();
            using var names = world.BeginAdding();
            int tries = 0;
            while (added.Count < count && tries < count * 60)
            {
                tries++;
                double size = sizeMin + (sizeMax - sizeMin) * rng.NextDouble();
                double sx = size, sy = size, sz = size;
                if (shape == "box")
                {
                    sy = size * (0.6 + 0.8 * rng.NextDouble());
                    sz = size * (0.5 + 1.0 * rng.NextDouble());
                }
                else if (shape == "cylinder")
                {
                    sz = size * (1 + 2 * rng.NextDouble());   // a post: taller than it is wide
                }

                double a = 2 * Math.PI * rng.NextDouble(), d = radius * Math.Sqrt(rng.NextDouble());   // even over the circle's area
                double x = centerX + d * Math.Cos(a), y = centerY + d * Math.Sin(a);
                double r = 0.5 * Math.Sqrt(sx * sx + sy * sy);
                if (taken.Any(t => (t.X - x) * (t.X - x) + (t.Y - y) * (t.Y - y) < (t.R + r + 0.01) * (t.R + r + 0.01))) continue;
                var o = world.AddBody(shape, sx, sy, sz, new WorldPose { X = x, Y = y, Z = 0, Yaw = shape == "sphere" ? 0 : 360 * rng.NextDouble() }, material);
                o.IsStatic = fixedInPlace;
                o.Name = world.UniqueName(NewNames.Of(shape == "sphere" ? "Taş" : shape == "cylinder" ? "Direk" : "Engel"));
                taken.Add((x, y, r));
                added.Add(o);
            }

            return added;
        }
    }
}
