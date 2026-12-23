using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>[step-dis] The writer's swept surfaces and their edges: threads, gears and curves drawn straight.</summary>
    public sealed partial class StepWriter
    {
        /// <summary>How far a spline may stand off the screw it is written for (mm).</summary>
        private const double SweepError = 4e-6;

        /// <summary>
        /// A turn from one angle to another as a smooth cubic's poles: cosine and sine are the pole's place for a point one out on the
        /// first direction, the angle its place along the screw. Even knots, so the curve passes through the circle at every one of them.
        /// </summary>
        private static List<(double C, double S, double A)> Turn(double from, double to, double radius, out int spans)
        {
            double most = Math.Min(0.5, Math.Pow(384 * SweepError / Math.Max(1e-3, radius), 0.25));
            spans = Math.Max(1, (int)Math.Ceiling(Math.Abs(to - from) / most));
            double h = (to - from) / spans, out1 = 3 / (2 + Math.Cos(h));
            (double C, double S, double A) P(int i)
            {
                double a = from + (i - 1) * h;
                return (out1 * Math.Cos(a), out1 * Math.Sin(a), a);
            }

            static (double, double, double) Mix((double C, double S, double A) p, double k, (double C, double S, double A) q, double l) => (p.C * k + q.C * l, p.S * k + q.S * l, p.A * k + q.A * l);
            int n = spans;
            // the ends' poles brought onto the curve
            var poles = new List<(double, double, double)> { Mix(Mix(P(0), 1.0 / 6, P(1), 4.0 / 6), 1, P(2), 1.0 / 6), Mix(P(1), 2.0 / 3, P(2), 1.0 / 3) };
            for (int i = 2; i <= n; i++) poles.Add(P(i));
            poles.Add(Mix(P(n + 1), 2.0 / 3, P(n), 1.0 / 3));
            poles.Add(Mix(Mix(P(n + 2), 1.0 / 6, P(n + 1), 4.0 / 6), 1, P(n), 1.0 / 6));
            return poles;
        }

        private static string Even(int spans, out string many)
        {
            many = "(" + string.Join(",", Enumerable.Range(0, spans + 1).Select(i => i == 0 || i == spans ? "4" : "1")) + ")";
            return "(" + string.Join(",", Enumerable.Range(0, spans + 1).Select(i => N(i))) + ")";
        }

        /// <summary>The poles of a section's curve, degree and knots with it.</summary>
        private static List<Vec2> Poles(StepSection s, out int degree, out string many, out string knots)
        {
            int n = s.P.Length;
            if (n == 2)
            {
                degree = 1;
                many = "(2,2)";
                knots = "(0.,1.)";
                return new List<Vec2> { s.P[0], s.P[1] };
            }

            degree = 3;
            many = "(" + string.Join(",", Enumerable.Range(0, n).Select(i => i == 0 || i == n - 1 ? "4" : "2")) + ")";
            knots = "(" + string.Join(",", s.K.Select(N)) + ")";
            var poles = new List<Vec2> { s.P[0] };
            for (int i = 0; i + 1 < n; i++)
            {
                double h = (s.K[i + 1] - s.K[i]) / 3;
                poles.Add(s.P[i] + s.T[i] * h);
                poles.Add(s.P[i + 1] - s.T[i + 1] * h);
            }

            poles.Add(s.P[n - 1]);
            return poles;
        }

        /// <summary>A swept surface over the stretch of its sweep the points take up.</summary>
        private int Sweep(StepSurface s, IEnumerable<Vec3> points)
        {
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            foreach (var p in points)
            {
                double a = s.Place(p).Y;
                low = Math.Min(low, a);
                high = Math.Max(high, a);
            }

            var section = Poles(s.Section!, out int degree, out string many, out string knots);
            if (s.Kind == StepSurfaceKind.Extrusion)
            {
                // a spline straight along its axis: kernels integrate one knot by knot, a curve's extrusion only roughly
                var lines = new[] { high, low }.Select(z => Refs(section.Select(q => Point(s.Turned(q, z))).ToList())).ToList();
                return Entity($"B_SPLINE_SURFACE_WITH_KNOTS('',1,{degree},({string.Join(",", lines)}),.UNSPECIFIED.,.F.,.F.,.F.,(2,2),{many},({N(-high)},{N(-low)}),{knots},.UNSPECIFIED.)");
            }

            double radius = s.Axial ? s.Section!.P.Max(p => p.X) : s.Section!.P.Max(p => p.Length), past = 0.02;
            var turn = Turn(low - past, high + past, radius, out int spans);
            var across = s.Axis.Cross(s.U);
            var rows = section.Select(q => Refs(turn.Select(t => Point(s.Axial
                ? s.At + (s.U * t.C + across * t.S) * q.X + s.Axis * (q.Y + s.Lead * t.A)
                : s.At + s.U * (q.X * t.C - q.Y * t.S) + across * (q.X * t.S + q.Y * t.C) + s.Axis * (s.Lead * t.A))).ToList())).ToList();
            string even = Even(spans, out string times);
            return Entity($"B_SPLINE_SURFACE_WITH_KNOTS('',{degree},3,({string.Join(",", rows)}),.UNSPECIFIED.,.F.,.F.,.F.,{many},{times},{knots},{even},.UNSPECIFIED.)");
        }

        /// <summary>The points as a helix of the screw they lie on, when they do (a crest's edge, a gear's tip edge).</summary>
        private bool Wound(Vec3[] pts, StepSurface[] on, double tol, out int curve)
        {
            curve = 0;
            foreach (var s in on.Where(s => s.Kind == StepSurfaceKind.Screw))
            {
                var across = s.Axis.Cross(s.U);
                Vec2 Back(Vec3 x, double sweep)
                {
                    var d = x - s.At;
                    double a = d.Dot(s.U), b = d.Dot(across);
                    if (s.Axial) return new Vec2(Math.Sqrt(a * a + b * b), d.Dot(s.Axis) - s.Lead * sweep);
                    double c = Math.Cos(sweep), z = Math.Sin(sweep);
                    return new Vec2(a * c + b * z, b * c - a * z);
                }

                double from = s.Place(pts[0]).Y, to = s.Place(pts[pts.Length - 1]).Y;
                var q = Back(pts[0], from);
                if (Math.Abs(to - from) < 1e-9 || pts.Any(p => (s.Turned(q, s.Place(p).Y) - p).Length > 3 * tol)) continue;
                double radius = s.Axial ? q.X : q.Length;
                if (radius < 1e-6) continue;
                var ids = Turn(from, to, radius, out int spans).Select(t => Point(s.Axial
                    ? s.At + (s.U * t.C + across * t.S) * q.X + s.Axis * (q.Y + s.Lead * t.A)
                    : s.At + s.U * (q.X * t.C - q.Y * t.S) + across * (q.X * t.S + q.Y * t.C) + s.Axis * (s.Lead * t.A))).ToList();
                string knots = Even(spans, out string many);
                curve = Entity($"B_SPLINE_CURVE_WITH_KNOTS('',3,{Refs(ids)},.UNSPECIFIED.,.F.,.F.,{many},{knots},.UNSPECIFIED.)");
                return true;
            }

            return false;
        }
    }
}
