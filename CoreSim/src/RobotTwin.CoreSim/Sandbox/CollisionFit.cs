using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [d10-3] How well a part's collision shape fits its 3D model, in numbers: the model's own volume (its closed pieces,
    /// or its convex hull when the mesh is open), the volume of the shape the physics collides (box, sphere, cylinder or
    /// convex hull, sized as the physics sizes them), and of the box a headless run uses when it has no baked geometry.
    /// The ratios say how much air a shape adds around the part (an L bracket's hull fills its corner).
    /// </summary>
    public static class CollisionFit
    {
        public readonly struct Fit
        {
            public Fit(double model, double shape, double box, string shapeName)
            {
                ModelVolume = model;
                ShapeVolume = shape;
                BoxVolume = box;
                Shape = shapeName;
            }

            /// <summary>m³.</summary>
            public double ModelVolume { get; }

            public double ShapeVolume { get; }
            public double BoxVolume { get; }
            public string Shape { get; }
            public double ShapeRatio => ModelVolume > 0 ? ShapeVolume / ModelVolume : double.NaN;
            public double BoxRatio => ModelVolume > 0 ? BoxVolume / ModelVolume : double.NaN;
        }

        /// <summary>The fit of <paramref name="g"/> to a model of these triangles (object frame, metres; three indices each).</summary>
        public static Fit Of(IReadOnlyList<Vec3> vertices, IReadOnlyList<int> triangles, WorldBodyGeometry g)
        {
            double model = Math.Abs(EnclosedVolume(vertices, triangles));
            double hull = HullVolume(vertices);
            // an open mesh (a sheet, a model without a back) encloses nothing measurable: its hull stands for it
            if (!(model > 0) || model > hull * 1.05) model = hull;
            var size = g.Max - g.Min;
            double box = Math.Abs(size.X * size.Y * size.Z);
            return new Fit(model, ShapeVolume(g), box, g.Shape);
        }

        /// <summary>The volume a closed triangle mesh encloses (signed by its winding).</summary>
        public static double EnclosedVolume(IReadOnlyList<Vec3> v, IReadOnlyList<int> t)
        {
            double sum = 0;
            for (int i = 0; i + 2 < t.Count; i += 3) sum += v[t[i]].Dot(v[t[i + 1]].Cross(v[t[i + 2]]));
            return sum / 6;
        }

        /// <summary>The convex hull's volume of a point set (0 when it spans none).</summary>
        public static double HullVolume(IReadOnlyList<Vec3> points)
        {
            if (points.Count < 4) return 0;
            var hull = ConvexHull.Compute(points);
            if (hull.IsDegenerate) return 0;
            return Math.Abs(EnclosedVolume(hull.Vertices, hull.Indices));
        }

        /// <summary>The volume of the shape the physics builds from a geometry.</summary>
        public static double ShapeVolume(WorldBodyGeometry g)
        {
            var s = g.Max - g.Min;
            double x = Math.Abs(s.X), y = Math.Abs(s.Y), z = Math.Abs(s.Z);
            switch (g.Shape)
            {
                case "sphere":
                    double r = Math.Min(x, Math.Min(y, z)) / 2;
                    return 4.0 / 3 * Math.PI * r * r * r;
                case "cylinder-x":
                    return Math.PI * Math.Pow(Math.Min(y, z) / 2, 2) * x;
                case "cylinder-y":
                    return Math.PI * Math.Pow(Math.Min(x, z) / 2, 2) * y;
                case "cylinder-z":
                    return Math.PI * Math.Pow(Math.Min(x, y) / 2, 2) * z;
                case "hull":
                    return g.Hull != null ? HullVolume(g.Hull) : x * y * z;
                default:
                    return x * y * z;
            }
        }
    }
}
