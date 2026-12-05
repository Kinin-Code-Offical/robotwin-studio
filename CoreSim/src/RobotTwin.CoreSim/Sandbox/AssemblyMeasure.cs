using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[montaj-ortami] One pick of the ruler, in the world: a face (a point on it and its normal), an axis (a point on it and its direction) or a point.</summary>
    public readonly struct MeasurePick
    {
        public MeasurePick(MateFeatureKind kind, Vec3 point, Vec3 direction, Vec3 hit)
        {
            Kind = kind;
            Point = point;
            Direction = direction.Length > 1e-12 ? direction.Normalized() : new Vec3(0, 0, 1);
            Hit = hit;
        }

        public MateFeatureKind Kind { get; }

        /// <summary>A point of the face or the axis (m, world).</summary>
        public Vec3 Point { get; }

        /// <summary>The face's normal or the axis's direction (unit).</summary>
        public Vec3 Direction { get; }

        /// <summary>Where the pick fell on the part (m, world).</summary>
        public Vec3 Hit { get; }
    }

    /// <summary>[montaj-ortami] What the ruler found between two picks (m, degrees).</summary>
    public sealed class MeasureResult
    {
        /// <summary>The ends of the measured line (m, world): the picked spots, or for faces and axes the nearest points between them.</summary>
        public Vec3 A { get; init; }

        public Vec3 B { get; init; }

        /// <summary>The line's length (m).</summary>
        public double Distance { get; init; }

        /// <summary>B − A along the world's axes (m).</summary>
        public Vec3 Delta { get; init; }

        /// <summary>The angle between the two (faces: their normals, 0–90°; axes: 0–90°; an axis and a face: the axis to the face); null for points.</summary>
        public double? AngleDeg { get; init; }

        /// <summary>
        /// The two parallel faces' distance, the two parallel axes' distance (centre to centre), an axis's height over a
        /// face it runs along; two skew axes: their shortest distance. Null when the two meet at an angle.
        /// </summary>
        public double? Gap { get; init; }

        /// <summary>What <see cref="Gap"/> is between: "faces", "axes", "axis-face"; null with no gap.</summary>
        public string? GapKind { get; init; }
    }

    /// <summary>
    /// [montaj-ortami] The assembly's ruler: distances and angles between two picked faces, axes or points, as a CAD
    /// program's measure tool gives them. Two parallel faces give their distance (the line drawn square between them), two
    /// axes their centre distance or, skew, their shortest distance and angle, an axis and a face the axis's height over
    /// the face or its angle to it; any two picks their straight distance and its X, Y, Z parts.
    /// </summary>
    public static class AssemblyMeasure
    {
        /// <summary>Within this angle (degrees) two directions are taken as parallel.</summary>
        public const double ParallelDeg = 0.5;

        public static MeasureResult Between(MeasurePick a, MeasurePick b)
        {
            bool axisA = a.Kind == MateFeatureKind.Axis, axisB = b.Kind == MateFeatureKind.Axis;
            bool planeA = a.Kind == MateFeatureKind.Plane, planeB = b.Kind == MateFeatureKind.Plane;
            double cos = Math.Min(1, Math.Abs(a.Direction.Dot(b.Direction)));
            double between = Math.Acos(cos) * 180 / Math.PI;   // 0–90: the lines' (or normals') angle, either way round

            if (planeA && planeB)
            {
                if (between <= ParallelDeg)
                {
                    // the faces' distance: from A's spot square across to B's plane
                    double gap = (b.Point - a.Hit).Dot(a.Direction);
                    var end = a.Hit + a.Direction * gap;
                    return Line(a.Hit, end, between, Math.Abs(gap), "faces");
                }

                return Line(a.Hit, b.Hit, between, null, null);
            }

            if (axisA && axisB)
            {
                var (pa, pb) = Nearest(a.Point, a.Direction, b.Point, b.Direction, a.Hit);
                double gap = (pb - pa).Length;
                return Line(pa, pb, between, gap, "axes");
            }

            if ((axisA && planeB) || (planeA && axisB))
            {
                var axis = axisA ? a : b;
                var plane = axisA ? b : a;
                double toFace = 90 - between;   // the axis against the face itself, not its normal
                var onAxis = Project(axis.Point, axis.Direction, axis.Hit);
                if (toFace <= ParallelDeg)
                {
                    double gap = (plane.Point - onAxis).Dot(plane.Direction);
                    var end = onAxis + plane.Direction * gap;
                    return axisA ? Line(onAxis, end, toFace, Math.Abs(gap), "axis-face") : Line(end, onAxis, toFace, Math.Abs(gap), "axis-face");
                }

                return axisA ? Line(onAxis, plane.Hit, toFace, null, null) : Line(plane.Hit, onAxis, toFace, null, null);
            }

            // a point with anything: the straight distance between the picked spots
            return Line(a.Kind == MateFeatureKind.Point ? a.Point : a.Hit, b.Kind == MateFeatureKind.Point ? b.Point : b.Hit, null, null, null);
        }

        private static MeasureResult Line(Vec3 a, Vec3 b, double? angle, double? gap, string? gapKind) => new MeasureResult
        {
            A = a, B = b, Delta = b - a, Distance = (b - a).Length, AngleDeg = angle, Gap = gap, GapKind = gap == null ? null : gapKind
        };

        /// <summary>A point's foot on a line.</summary>
        private static Vec3 Project(Vec3 origin, Vec3 dir, Vec3 p) => origin + dir * (p - origin).Dot(dir);

        /// <summary>
        /// The nearest points of two lines; parallel ones are measured square across from <paramref name="near"/>'s foot
        /// on the first.
        /// </summary>
        private static (Vec3 A, Vec3 B) Nearest(Vec3 p1, Vec3 d1, Vec3 p2, Vec3 d2, Vec3 near)
        {
            var w = p1 - p2;
            double b = d1.Dot(d2), d = d1.Dot(w), e = d2.Dot(w);
            double denom = 1 - b * b;
            if (denom < 1e-10)
            {
                var a = Project(p1, d1, near);
                return (a, Project(p2, d2, a));
            }

            double s = (b * e - d) / denom, t = (e - b * d) / denom;
            return (p1 + d1 * s, p2 + d2 * t);
        }
    }
}
