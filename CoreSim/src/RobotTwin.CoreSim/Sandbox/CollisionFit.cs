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
            public Fit(double model, double shape, double box, string shapeName, double shapeBeyond = double.NaN, double modelBeyond = double.NaN)
            {
                ModelVolume = model;
                ShapeVolume = shape;
                BoxVolume = box;
                Shape = shapeName;
                ShapeBeyond = shapeBeyond;
                ModelBeyond = modelBeyond;
            }

            /// <summary>
            /// [d10-3b] How far the shape's surface reaches from the model's at most (m): the air it adds around the part, at
            /// its worst point (an L bracket's hull across its corner, a box's corners round a ball).
            /// </summary>
            public double ShapeBeyond { get; }

            /// <summary>
            /// [d10-3b] How far the model reaches out of the shape at most (m): a thin tab or a pin the shape leaves out
            /// collides with nothing, though the volumes may agree.
            /// </summary>
            public double ModelBeyond { get; }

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
            var (shapeBeyond, modelBeyond) = Distances(vertices, triangles, g);
            return new Fit(model, ShapeVolume(g), box, g.Shape, shapeBeyond, modelBeyond);
        }

        /// <summary>
        /// [d10-3b] The shape's farthest reach from the model's surface (its surface sampled: a grid on each face of a box, rings
        /// on a cylinder, a spiral on a ball, each triangle's corners, edges and middle on a hull) and the model's farthest
        /// reach out of the shape (its vertices' distance outside it), both in metres.
        /// </summary>
        public static (double ShapeBeyond, double ModelBeyond) Distances(IReadOnlyList<Vec3> vertices, IReadOnlyList<int> triangles, WorldBodyGeometry g)
        {
            if (vertices.Count == 0 || triangles.Count < 3) return (double.NaN, double.NaN);
            var samples = SurfaceSamples(g, out var outside);
            double shapeBeyond = 0;
            foreach (var p in samples)
            {
                double best = double.PositiveInfinity;
                for (int i = 0; i + 2 < triangles.Count && best > 0; i += 3)
                    best = Math.Min(best, (p - ClosestOnTriangle(p, vertices[triangles[i]], vertices[triangles[i + 1]], vertices[triangles[i + 2]])).Length);
                if (best > shapeBeyond) shapeBeyond = best;
            }

            double modelBeyond = 0;
            foreach (var v in vertices) modelBeyond = Math.Max(modelBeyond, outside(v));
            return (shapeBeyond, modelBeyond);
        }

        /// <summary>Points on the shape's surface, and how far a point lies outside the shape (0 inside).</summary>
        private static List<Vec3> SurfaceSamples(WorldBodyGeometry g, out Func<Vec3, double> outside)
        {
            var pts = new List<Vec3>();
            var min = g.Min;
            var max = g.Max;
            var c = (min + max) * 0.5;
            var s = max - min;
            const int n = 10;
            switch (g.Shape)
            {
                case "sphere":
                {
                    double r = Math.Min(Math.Abs(s.X), Math.Min(Math.Abs(s.Y), Math.Abs(s.Z))) / 2;
                    const int k = 400;
                    double golden = Math.PI * (3 - Math.Sqrt(5));
                    for (int i = 0; i < k; i++)
                    {
                        double y = 1 - 2.0 * (i + 0.5) / k, rr = Math.Sqrt(1 - y * y), th = golden * i;
                        pts.Add(c + new Vec3(Math.Cos(th) * rr, y, Math.Sin(th) * rr) * r);
                    }

                    outside = p => Math.Max(0, (p - c).Length - r);
                    break;
                }

                case "cylinder-x":
                case "cylinder-y":
                case "cylinder-z":
                {
                    int axis = g.Shape[^1] - 'x';
                    double Along(Vec3 v) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
                    Vec3 Make(double a, double u, double w) => axis == 0 ? new Vec3(a, u, w) : axis == 1 ? new Vec3(u, a, w) : new Vec3(u, w, a);
                    (double U, double W) Across(Vec3 v) => axis == 0 ? (v.Y, v.Z) : axis == 1 ? (v.X, v.Z) : (v.X, v.Y);
                    var (su, sw) = Across(new Vec3(Math.Abs(s.X), Math.Abs(s.Y), Math.Abs(s.Z)));
                    double r = Math.Min(su, sw) / 2, a0 = Along(min), a1 = Along(max);
                    var (cu, cw) = Across(c);
                    for (int i = 0; i <= n; i++)
                    {
                        double a = a0 + (a1 - a0) * i / n;
                        for (int j = 0; j < 4 * n; j++)
                        {
                            double th = 2 * Math.PI * j / (4 * n);
                            pts.Add(Make(a, cu + r * Math.Cos(th), cw + r * Math.Sin(th)));
                            if (i == 0 || i == n)
                                for (int q = 1; q < n / 2; q++) pts.Add(Make(a, cu + r * q / (n / 2.0) * Math.Cos(th), cw + r * q / (n / 2.0) * Math.Sin(th)));
                        }
                    }

                    outside = p =>
                    {
                        var (u, w) = Across(p);
                        double radial = Math.Max(0, Math.Sqrt((u - cu) * (u - cu) + (w - cw) * (w - cw)) - r);
                        double al = Along(p), axial = Math.Max(0, Math.Max(a0 - al, al - a1));
                        return Math.Sqrt(radial * radial + axial * axial);
                    };
                    break;
                }

                case "hull" when g.Hull != null && g.Hull.Count >= 4:
                {
                    var hull = ConvexHull.Compute(g.Hull);
                    if (!hull.IsDegenerate)
                    {
                        var hv = hull.Vertices;
                        var hi = hull.Indices;
                        for (int i = 0; i + 2 < hi.Count; i += 3)
                        {
                            Vec3 a = hv[hi[i]], b = hv[hi[i + 1]], d = hv[hi[i + 2]];
                            pts.Add(a);
                            pts.Add((a + b) * 0.5);
                            pts.Add((b + d) * 0.5);
                            pts.Add((d + a) * 0.5);
                            pts.Add((a + b + d) * (1.0 / 3));
                        }

                        outside = p => Math.Max(0, hull.SignedDistance(p));
                        break;
                    }

                    goto default;
                }

                default:
                {
                    // a box: a grid on each of its six faces
                    for (int i = 0; i <= n; i++)
                    for (int j = 0; j <= n; j++)
                    {
                        double u = (double)i / n, w = (double)j / n;
                        foreach (double side in new[] { 0.0, 1.0 })
                        {
                            pts.Add(new Vec3(min.X + s.X * side, min.Y + s.Y * u, min.Z + s.Z * w));
                            pts.Add(new Vec3(min.X + s.X * u, min.Y + s.Y * side, min.Z + s.Z * w));
                            pts.Add(new Vec3(min.X + s.X * u, min.Y + s.Y * w, min.Z + s.Z * side));
                        }
                    }

                    outside = p =>
                    {
                        double dx = Math.Max(0, Math.Max(min.X - p.X, p.X - max.X)), dy = Math.Max(0, Math.Max(min.Y - p.Y, p.Y - max.Y)), dz = Math.Max(0, Math.Max(min.Z - p.Z, p.Z - max.Z));
                        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    };
                    break;
                }
            }

            return pts;
        }

        /// <summary>The point of triangle abc nearest p (Ericson, Real-Time Collision Detection, 5.1.5).</summary>
        public static Vec3 ClosestOnTriangle(Vec3 p, Vec3 a, Vec3 b, Vec3 c)
        {
            var ab = b - a;
            var ac = c - a;
            var ap = p - a;
            double d1 = ab.Dot(ap), d2 = ac.Dot(ap);
            if (d1 <= 0 && d2 <= 0) return a;
            var bp = p - b;
            double d3 = ab.Dot(bp), d4 = ac.Dot(bp);
            if (d3 >= 0 && d4 <= d3) return b;
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
            var cp = p - c;
            double d5 = ab.Dot(cp), d6 = ac.Dot(cp);
            if (d6 >= 0 && d5 <= d6) return c;
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            double denom = 1 / (va + vb + vc);
            return a + ab * (vb * denom) + ac * (vc * denom);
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
