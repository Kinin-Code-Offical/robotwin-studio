using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// [kart-donus] The board's shape out of what is drawn on KiCad's Edge.Cuts: the lines and arcs joined end to end into closed
    /// loops, the largest being the board, and that loop as this board's outline — corners, each with its radius. An arc its
    /// neighbours run into without a kink is a rounded corner; one that is not, or is longer than its corner can hold, is followed in
    /// short lines.
    /// </summary>
    internal static class KiCadOutline
    {
        private const double Join = 0.02;       // mm: ends this near are the same point
        private const double Chord = 0.005;     // mm: how far a short line may leave its arc

        /// <summary>A line, or an arc round <see cref="C"/> turning by <see cref="Sweep"/> (radians; 0: a line).</summary>
        internal readonly struct Edge
        {
            public Edge(PcbPoint a, PcbPoint b)
            {
                A = a;
                B = b;
                C = a;
                Sweep = 0;
            }

            public Edge(PcbPoint centre, double radius, double from, double sweep)
            {
                C = centre;
                Sweep = sweep;
                A = new PcbPoint(centre.X + radius * Math.Cos(from), centre.Y + radius * Math.Sin(from));
                B = new PcbPoint(centre.X + radius * Math.Cos(from + sweep), centre.Y + radius * Math.Sin(from + sweep));
            }

            private Edge(PcbPoint a, PcbPoint b, PcbPoint c, double sweep)
            {
                A = a;
                B = b;
                C = c;
                Sweep = sweep;
            }

            public PcbPoint A { get; }
            public PcbPoint B { get; }
            public PcbPoint C { get; }
            public double Sweep { get; }
            public bool IsArc => Sweep != 0;
            public double Radius => Far(A, C);
            public double From => Math.Atan2(A.Y - C.Y, A.X - C.X);
            public Edge Reversed() => new Edge(B, A, C, -Sweep);

            /// <summary>Where the arc's tangents meet: the corner it rounds.</summary>
            public PcbPoint Corner()
            {
                double out_ = 1 / Math.Cos(Sweep / 2), mid = From + Sweep / 2, r = Radius * out_;
                return new PcbPoint(C.X + r * Math.Cos(mid), C.Y + r * Math.Sin(mid));
            }

            /// <summary>Its ends, and where an arc reaches furthest to a side.</summary>
            public IEnumerable<PcbPoint> Reach()
            {
                yield return A;
                yield return B;
                if (!IsArc) yield break;
                double from = Math.Min(From, From + Sweep), to = from + Math.Abs(Sweep), r = Radius;
                for (int k = (int)Math.Ceiling(from / (Math.PI / 2)); k * Math.PI / 2 <= to; k++)
                    yield return new PcbPoint(C.X + r * Math.Cos(k * Math.PI / 2), C.Y + r * Math.Sin(k * Math.PI / 2));
            }

            public IEnumerable<Edge> Parts(int n)
            {
                double from = From, r = Radius;
                for (int i = 0; i < n; i++) yield return new Edge(C, r, from + Sweep * i / n, Sweep / n);
            }

            public IEnumerable<Edge> Lines()
            {
                int n = Math.Max(2, (int)Math.Ceiling(Math.Abs(Sweep) / Shapes.StepAngle(Math.Max(Radius, 0.01), Chord)));
                return Parts(n).Select(p => new Edge(p.A, p.B));
            }
        }

        /// <summary>A board's outline from side to side, its arcs measured where they reach furthest.</summary>
        internal static (double MinX, double MinY, double MaxX, double MaxY) Bounds(BoardDocument board)
        {
            var reach = board.OutlineElements().SelectMany(e =>
            {
                if (!e.IsArc) return new Edge(new PcbPoint(e.X1, e.Y1), new PcbPoint(e.X2, e.Y2)).Reach();
                double from = Math.Atan2(e.Y1 - e.CY, e.X1 - e.CX), sweep = Math.Atan2(e.Y2 - e.CY, e.X2 - e.CX) - from;
                while (sweep > Math.PI) sweep -= 2 * Math.PI;
                while (sweep < -Math.PI) sweep += 2 * Math.PI;
                return new Edge(new PcbPoint(e.CX, e.CY), e.R, from, sweep).Reach();
            }).ToList();
            return (reach.Min(p => p.X), reach.Min(p => p.Y), reach.Max(p => p.X), reach.Max(p => p.Y));
        }

        /// <summary>A circle as four quarter arcs.</summary>
        internal static IEnumerable<Edge> Circle(PcbPoint centre, double radius)
        {
            for (int i = 0; i < 4; i++) yield return new Edge(centre, radius, i * Math.PI / 2, Math.PI / 2);
        }

        /// <summary>The largest closed loop as an outline (empty: none closes), how many more loops there are, and how many pieces join nothing.</summary>
        internal static List<OutlinePoint> Read(IEnumerable<Edge> edges, out int cutouts, out int loose)
        {
            var left = edges.Where(e => e.IsArc || Far(e.A, e.B) > 1e-6).ToList();
            var loops = new List<List<Edge>>();
            loose = 0;
            while (left.Count > 0)
            {
                var chain = new List<Edge> { left[left.Count - 1] };
                left.RemoveAt(left.Count - 1);
                while (Far(chain[chain.Count - 1].B, chain[0].A) > Join || chain.Count == 1 && !chain[0].IsArc)
                {
                    var end = chain[chain.Count - 1].B;
                    int best = -1;
                    bool turned = false;
                    double near = Join;
                    for (int i = 0; i < left.Count; i++)
                    {
                        double a = Far(left[i].A, end), b = Far(left[i].B, end);
                        if (Math.Min(a, b) > near) continue;
                        near = Math.Min(a, b);
                        best = i;
                        turned = b < a;
                    }

                    if (best < 0) break;
                    chain.Add(turned ? left[best].Reversed() : left[best]);
                    left.RemoveAt(best);
                }

                if (chain.Count > 1 && Far(chain[chain.Count - 1].B, chain[0].A) <= Join) loops.Add(chain);
                else loose += chain.Count;
            }

            cutouts = Math.Max(0, loops.Count - 1);
            if (loops.Count == 0) return new List<OutlinePoint>();
            var board = loops.OrderByDescending(l => Math.Abs(Area(l))).First();
            return Corners(board);
        }

        private static double Area(List<Edge> loop)
        {
            double sum = 0;
            foreach (var e in loop.SelectMany(e => e.IsArc ? e.Parts(8) : new[] { e })) sum += e.A.X * e.B.Y - e.B.X * e.A.Y;
            return sum / 2;
        }

        private static List<OutlinePoint> Corners(List<Edge> loop)
        {
            while (true)
            {
                int n = loop.Count;
                var points = new List<OutlinePoint>();
                var arcOf = new List<int>();   // the arc a corner stands for, or -1
                for (int i = 0; i < n; i++)
                {
                    if (loop[i].IsArc)
                    {
                        var p = loop[i].Corner();
                        points.Add(new OutlinePoint(p.X, p.Y, loop[i].Radius));
                        arcOf.Add(i);
                    }

                    if (loop[i].IsArc || loop[(i + 1) % n].IsArc) continue;
                    points.Add(new OutlinePoint(loop[i].B.X, loop[i].B.Y));
                    arcOf.Add(-1);
                }

                var unfit = new HashSet<int>();
                int m = points.Count;
                for (int k = 0; k < m; k++)
                {
                    if (arcOf[k] < 0) continue;
                    var arc = loop[arcOf[k]];
                    if (m < 3 || Math.Abs(arc.Sweep) > 170 * Math.PI / 180 || !OnLeg(points[(k - 1 + m) % m], points[k], arc.A) || !OnLeg(points[(k + 1) % m], points[k], arc.B)) unfit.Add(arcOf[k]);
                }

                if (unfit.Count == 0) return points.Select(p => new OutlinePoint(Tidy(p.X), Tidy(p.Y), Tidy(p.Radius))).ToList();
                var next = new List<Edge>();
                for (int i = 0; i < n; i++)
                {
                    if (!unfit.Contains(i)) next.Add(loop[i]);
                    else if (Math.Abs(loop[i].Sweep) > Math.PI / 2 + 1e-3) next.AddRange(loop[i].Parts((int)Math.Ceiling(Math.Abs(loop[i].Sweep) / (Math.PI / 2 + 1e-3))));
                    else next.AddRange(loop[i].Lines());
                }

                loop = next;
            }
        }

        /// <summary>Whether a rounding that begins at <paramref name="at"/> fits the leg from <paramref name="corner"/> to its neighbour: on it, and not past its middle.</summary>
        private static bool OnLeg(OutlinePoint neighbour, OutlinePoint corner, PcbPoint at)
        {
            double dx = neighbour.X - corner.X, dy = neighbour.Y - corner.Y, l = Math.Sqrt(dx * dx + dy * dy);
            if (l < 1e-9) return false;
            double along = ((at.X - corner.X) * dx + (at.Y - corner.Y) * dy) / l, off = Math.Abs((at.X - corner.X) * dy - (at.Y - corner.Y) * dx) / l;
            return off < Chord && along <= l / 2 + 1e-3;
        }

        private static double Tidy(double v) => Math.Round(v, 5);

        internal static double Far(PcbPoint a, PcbPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>The outline as a plain board: its size and one radius, when it is an upright rectangle from the origin with four equal corners.</summary>
        internal static (double Width, double Height, double Radius)? Rectangle(IReadOnlyList<OutlinePoint> outline)
        {
            var p = outline.Where((q, i) => q.Radius > 0 || !Straight(outline[(i - 1 + outline.Count) % outline.Count], q, outline[(i + 1) % outline.Count])).ToList();
            if (p.Count != 4) return null;
            double w = p.Max(q => q.X), h = p.Max(q => q.Y), r = p[0].Radius;
            bool plain = p.All(q => (Math.Abs(q.X) < 1e-3 || Math.Abs(q.X - w) < 1e-3) && (Math.Abs(q.Y) < 1e-3 || Math.Abs(q.Y - h) < 1e-3) && Math.Abs(q.Radius - r) < 1e-3)
                && p.Select(q => (q.X > w / 2, q.Y > h / 2)).Distinct().Count() == 4;
            return plain ? (Math.Round(w, 4), Math.Round(h, 4), Math.Round(r, 4)) : ((double, double, double)?)null;
        }

        private static bool Straight(OutlinePoint a, OutlinePoint b, OutlinePoint c)
        {
            double ux = b.X - a.X, uy = b.Y - a.Y, vx = c.X - b.X, vy = c.Y - b.Y;
            return Math.Abs(ux * vy - uy * vx) < 1e-4 * Math.Max(1e-9, Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy))) && ux * vx + uy * vy > 0;
        }
    }
}
