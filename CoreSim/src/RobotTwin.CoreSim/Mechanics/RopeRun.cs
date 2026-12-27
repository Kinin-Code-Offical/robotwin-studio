using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[dr-ip-makara] The circle a rope bears on round a part (world), or a point: where its end is, or a hole it runs through.</summary>
    internal readonly struct RopeCircle
    {
        public readonly Vec3 C, N;
        public readonly double R;
        public readonly int Side;   // +1: the rope goes round counter-clockwise about N, −1: clockwise, 0: a point

        private RopeCircle(Vec3 centre, Vec3 axis, double radius, int side) => (C, N, R, Side) = (centre, axis, radius, side);

        public RopeCircle(TetherWrap w) : this(w.Body != null ? w.Body.ToWorld(w.LocalCentre) : w.LocalCentre,
            (w.Body != null ? w.Body.Orientation.Rotate(w.LocalAxis) : w.LocalAxis).Normalized(), Math.Max(0, w.Radius), w.LocalAxis.LengthSquared == 0 ? 0 : w.Back ? -w.Side : w.Side)
        {
        }

        public static RopeCircle At(Vec3 point) => new RopeCircle(point, Vec3.Zero, 0, 0);

        /// <summary>[ip-kesik] Whether a point is within it, seen along its axis.</summary>
        public bool Holds(Vec3 point)
        {
            var p = point - C;
            return Side != 0 && (p - N * p.Dot(N)).Length <= R + 1e-9;
        }

        /// <summary>[ip-kesik] And whether another circle runs into it.</summary>
        public bool Overlaps(in RopeCircle o)
        {
            var p = o.C - C;
            return Side != 0 && o.Side != 0 && (p - N * p.Dot(N)).Length <= R + o.R + 1e-9;
        }

        /// <summary>
        /// The way out from the centre (unit) to where a straight run to <paramref name="far"/> leaves the circle, or one from there meets it: seen along the
        /// axis, the run touches the circle there.
        /// </summary>
        public bool Touch(Vec3 far, bool leaves, out Vec3 way)
        {
            var p = far - C;
            p -= N * p.Dot(N);
            double d = p.Length;
            way = Vec3.Zero;
            if (!(d > R + 1e-9)) return false;
            p *= 1 / d;
            way = p * (R / d) + N.Cross(p) * ((leaves ? -Side : Side) * Math.Sqrt((d - R) * (d + R)) / d);
            return true;
        }
    }

    /// <summary>
    /// [ip-darbe] One straight run of a wrapped rope, between the circles (or ends) it leaves and meets, each circle in its own plane, wherever the other stands
    /// beside that plane: a pulley keeps the rope in its groove, and seen along its axis the run touches it. How fast the run and the arcs at its two ends grow
    /// together is Along · (the speed of the part at To − that at From) + TurnFrom · (the turning of the part there) + TurnTo · (that of the other): the exact
    /// slope of the rope's length with where the parts are, so that what its pull gives them all adds up to no momentum, and to the energy its stretch loses.
    /// In one plane Along is the run's own direction and the turns are nought.
    /// </summary>
    internal struct RopeRun
    {
        public Vec3 From, To, Along, TurnFrom, TurnTo;

        /// <summary>The ways out (unit) from the circles' centres to From and To.</summary>
        public Vec3 OutFrom, OutTo;

        /// <summary>The run from circle <paramref name="a"/> to circle <paramref name="b"/>; false when one is inside the other.</summary>
        public static bool Lay(in RopeCircle a, in RopeCircle b, out RopeRun run)
        {
            run = default;
            Vec3 ra = Vec3.Zero, rb = Vec3.Zero;
            if (a.Side != 0 && a.N.LengthSquared < 0.5 || b.Side != 0 && b.N.LengthSquared < 0.5) return false;
            if (a.Side == 0 || b.Side == 0)
            {
                if (a.Side != 0 && !a.Touch(b.C, true, out ra) || b.Side != 0 && !b.Touch(a.C, false, out rb)) return false;
            }
            else if (a.N.Cross(b.N).LengthSquared < 1e-24)
            {
                // the axes in line: their common tangent, seen along them
                double sa = a.Side, sb = a.N.Dot(b.N) > 0 ? b.Side : -b.Side, delta = sb * b.R - sa * a.R;
                var p = b.C - a.C;
                p -= a.N * p.Dot(a.N);
                double d = p.Length;
                if (!(d > Math.Abs(delta) + 1e-9)) return false;
                p *= 1 / d;
                var out1 = p * (delta / d) + a.N.Cross(p) * (Math.Sqrt((d - delta) * (d + delta)) / d);   // to the left of the run's direction
                (ra, rb) = (out1 * -sa, out1 * -sb);
            }
            else if (!Twisted(a, b, ref ra, ref rb)) return false;

            Vec3 from = a.C + ra * a.R, to = b.C + rb * b.R, way = to - from;
            double length = way.Length;
            if (!(length > 1e-9)) return false;
            var u = way * (1 / length);
            Vec3 ta = a.N.Cross(ra) * a.Side, tb = b.N.Cross(rb) * b.Side;

            // what moves the places it touches at lengthens the arcs as much as it shortens the run, but for how far the run leans out of their planes
            double ca = a.R * a.Side * (1 - u.Dot(ta)), cb = -b.R * b.Side * (1 - u.Dot(tb)), ma = 0, mb = 0;
            if (a.Side != 0 && b.Side != 0)
            {
                double aa = a.Side * way.Dot(ta), ab = b.R * b.Side * tb.Dot(ra), ba = -a.R * a.Side * ta.Dot(rb), bb = b.Side * way.Dot(tb), det = aa * bb - ab * ba;
                (ma, mb) = ((ca * bb - ba * cb) / det, (aa * cb - ab * ca) / det);
            }
            else if (a.Side != 0) ma = ca / (a.Side * way.Dot(ta));
            else if (b.Side != 0) mb = cb / (b.Side * way.Dot(tb));
            run = new RopeRun
            {
                From = from, To = to, OutFrom = ra, OutTo = rb, Along = u - ra * ma - rb * mb, TurnFrom = ra.Cross(way) * -ma, TurnTo = rb.Cross(way) * -mb
            };
            return double.IsFinite(ma) && double.IsFinite(mb);
        }

        /// <summary>[ip-sarim] No run at all, between an end on the rim of <paramref name="on"/> and the arc that starts from it there.</summary>
        public static RopeRun None(Vec3 end, in RopeCircle on)
        {
            var way = end - on.C;
            way = (way - on.N * way.Dot(on.N)).Normalized();
            return new RopeRun { From = end, To = end, OutFrom = way, OutTo = way };
        }

        /// <summary>[ip-kesik] How far beside a wheel's plane, in its radii, a rope still falls into its groove: about as far as the rope is thick.</summary>
        private const double Groove = 0.125;

        /// <summary>
        /// [ip-sarim] Which way round the run bears on <paramref name="by"/> as it passes, seen along its axis nearer its centre than its rim: +1 the circle's own,
        /// −1 the other, 0 not at all. [ip-kesik] What passes beside it does not: 220 mm to the side of a pulley, a rope was laid in its groove, a quarter of a metre longer from
        /// one substep to the next.
        /// </summary>
        public readonly int BearsOn(in RopeCircle by)
        {
            Vec3 way = To - From, out1 = by.C - From;
            way -= by.N * way.Dot(by.N);
            double length = way.Length, along = out1.Dot(way);
            if (!(length > 1e-9 && along > 0 && along < length * length)) return 0;
            double aside = by.Side * by.N.Cross(way).Dot(out1);
            if (Math.Abs(aside) >= by.R * length || Math.Abs((From + (To - From) * (along / (length * length)) - by.C).Dot(by.N)) > Groove * by.R) return 0;
            return aside >= 0 ? 1 : -1;
        }

        /// <summary>[ip-kesik] Whether the run passes <paramref name="by"/> without crossing it, seen along its axis.</summary>
        public readonly bool Clears(in RopeCircle by)
        {
            Vec3 way = To - From, out1 = by.C - From;
            way -= by.N * way.Dot(by.N);
            out1 -= by.N * out1.Dot(by.N);
            double square = way.LengthSquared, along = square > 0 ? Math.Max(0, Math.Min(1, out1.Dot(way) / square)) : 0;
            return (out1 - way * along).Length >= by.R;
        }

        /// <summary>Where a run between two circles whose axes are askew touches both: one after the other for a start, then both at once.</summary>
        private static bool Twisted(in RopeCircle a, in RopeCircle b, ref Vec3 ra, ref Vec3 rb)
        {
            var at = b.C;
            for (int i = 0; i < 4; i++)
            {
                if (!a.Touch(at, true, out ra) || !b.Touch(a.C + ra * a.R, false, out rb)) return false;
                at = b.C + rb * b.R;
            }

            for (int i = 0; i < 20; i++)
            {
                var way = b.C + rb * b.R - a.C - ra * a.R;
                Vec3 ta = a.N.Cross(ra) * a.Side, tb = b.N.Cross(rb) * b.Side;
                double aa = a.Side * way.Dot(ta), ab = b.R * b.Side * tb.Dot(ra), ba = -a.R * a.Side * ta.Dot(rb), bb = b.Side * way.Dot(tb), det = aa * bb - ab * ba;
                double ga = way.Dot(ra), gb = way.Dot(rb), da = (ab * gb - bb * ga) / det, db = (ba * ga - aa * gb) / det;
                if (!double.IsFinite(da) || !double.IsFinite(db)) return false;
                ra = (ra + a.N.Cross(ra) * da).Normalized();
                rb = (rb + b.N.Cross(rb) * db).Normalized();
                if (Math.Abs(da) + Math.Abs(db) < 1e-14) break;
            }

            var run = b.C + rb * b.R - a.C - ra * a.R;
            return run.Dot(a.N.Cross(ra) * a.Side) > 0 && run.Dot(b.N.Cross(rb) * b.Side) > 0;
        }
    }
}
