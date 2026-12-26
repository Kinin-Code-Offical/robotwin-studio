using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-nokta] Where a triangle of the sheet and a solid meet. The push between them goes there: taken to go to the triangle's middle, one that lay with a corner over a
    /// table's corner was pushed at its middle for what was in at that corner, rocked, and was pushed again.
    /// </summary>
    public sealed partial class ClothSheet
    {
        private const double Broad = 0.02;   // where it is in by no less than the most but this part of its thickness is where it meets the solid

        /// <summary>
        /// The shares of a triangle's corners in the point where it meets one convex solid (all in the solid's frame): the middle of the part of it that is in the furthest
        /// along the push that takes it out; and how far it is in there, which is what the springs answer to: the most it is in anywhere is up to that part more.
        /// </summary>
        private static (Vec3 Shares, double Deep) Meets(CollisionShape shape, Vec3 a, Vec3 b, Vec3 c, Vec3 push, double r)
        {
            double most = push.Length;
            var n = push / most;
            var middle = new Vec3(1, 1, 1) / 3;
            if (shape.Kind == ShapeKind.Box || shape.Kind == ShapeKind.ConvexHull || shape.Kind == ShapeKind.Points)
            {
                Span<HullPlane> six = stackalloc HullPlane[6];
                scoped ReadOnlySpan<HullPlane> faces = shape.Planes;
                if (shape.Kind == ShapeKind.Box)
                {
                    var e = shape.HalfExtents;
                    (six[0], six[1], six[2]) = (new HullPlane(Vec3.UnitX, e.X), new HullPlane(Vec3.UnitY, e.Y), new HullPlane(Vec3.UnitZ, e.Z));
                    (six[3], six[4], six[5]) = (new HullPlane(-Vec3.UnitX, e.X), new HullPlane(-Vec3.UnitY, e.Y), new HullPlane(-Vec3.UnitZ, e.Z));
                    faces = six;
                }

                // (a push along one of the axes looked at only is a hair too long for a hull: the furthest is then looked for a little lower)
                for (double less = Broad * r; less < 2 * most; less *= 2)
                    if (Middle(faces, a, b, c, n, most, r, most - less, 0) is { } at) return at;
                return Middle(faces, a, b, c, n, most, r, 0, r) ?? (middle, most);
            }

            // round or mesh: where TrianglePush found it the furthest in
            var where = middle;
            double deepest = double.NegativeInfinity;
            Look(where);
            Look(new Vec3(0.5, 0.5, 0));
            Look(new Vec3(0, 0.5, 0.5));
            Look(new Vec3(0.5, 0, 0.5));
            return (where, most);

            void Look(Vec3 share)
            {
                if (!shape.SignedDistance(a * share.X + b * share.Y + c * share.Z, r, out double d, out _) || !(r - d > deepest)) return;
                (deepest, where) = (r - d, share);
            }
        }

        /// <summary>
        /// The middle of the part of a triangle that a solid's faces leave: in by <paramref name="least"/> or more along the way out <paramref name="n"/>, and over the solid
        /// (or beside it by <paramref name="beside"/>). Null when there is none.
        /// </summary>
        private static (Vec3 Shares, double Deep)? Middle(ReadOnlySpan<HullPlane> faces, Vec3 a, Vec3 b, Vec3 c, Vec3 n, double most, double r, double least, double beside)
        {
            const int Room = 48;
            Span<Vec3> part = stackalloc Vec3[Room], next = stackalloc Vec3[Room];   // its corners, each as shares of a, b and c
            (part[0], part[1], part[2]) = (Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ);
            int count = 3;
            foreach (var f in faces)
            {
                double up = f.Normal.Dot(n);
                Vec3 room = new Vec3(-f.Distance(a), -f.Distance(b), -f.Distance(c)), one = new Vec3(1, 1, 1);   // how far each corner is under the face
                var over = up > 1e-12 ? room / up + one * (r - least)      // the solid's top there, along the way out
                    : up < -1e-12 ? room / up * -1 + one * (most - r + beside)   // its underside there is no higher than where the furthest in meets it
                    : room + one * beside;                                 // a side that stands along the way out
                if (over.X >= 0 && over.Y >= 0 && over.Z >= 0) continue;
                int kept = 0;
                for (int i = 0; i < count; i++)
                {
                    Vec3 from = part[i], to = part[(i + 1) % count];
                    double at = over.Dot(from), then = over.Dot(to);
                    if (at >= 0 && kept < Room) next[kept++] = from;
                    if (at >= 0 != then >= 0 && kept < Room) next[kept++] = from + (to - from) * (at / (at - then));
                }

                if (kept == 0) return null;
                count = kept;
                var swap = part;
                part = next;
                next = swap;
            }

            // its middle as an area's; a sliver's, as its corners'
            double area = 0;
            Vec3 sum = Vec3.Zero, mean = Vec3.Zero;
            for (int i = 0; i < count; i++) mean += part[i] / count;
            for (int i = 1; i + 1 < count; i++)
            {
                double twice = (part[i].X - part[0].X) * (part[i + 1].Y - part[0].Y) - (part[i].Y - part[0].Y) * (part[i + 1].X - part[0].X);
                area += twice;
                sum += (part[0] + part[i] + part[i + 1]) * (twice / 3);
            }

            if (Math.Abs(area) > 1e-9) mean = sum / area;
            double deep = most;
            foreach (var f in faces)
                if (f.Normal.Dot(n) is > 1e-12 and var up) deep = Math.Min(deep, r - (f.Distance(a) * mean.X + f.Distance(b) * mean.Y + f.Distance(c) * mean.Z) / up);
            return (mean, deep);
        }
    }
}
