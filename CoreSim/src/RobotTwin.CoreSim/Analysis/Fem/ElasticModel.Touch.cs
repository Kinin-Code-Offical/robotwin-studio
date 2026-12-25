using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [hf-render] What presses on the part from outside where it touches something, or where a push or a rope acts: the places
    /// of one touch with the force (N) and the couple (N·m) at each, and which way it pushes into the part (zero: not known,
    /// the surface at the place says it). Body frame.
    /// </summary>
    public sealed class TouchLoad
    {
        public TouchLoad(Vec3 into) => Into = into;

        public Vec3 Into { get; }

        public List<(Vec3 Point, Vec3 Force, Vec3 Moment)> Places { get; } = new List<(Vec3, Vec3, Vec3)>();

        /// <summary>Their forces' sizes together (N).</summary>
        public double Size => Places.Sum(p => p.Force.Length);

        internal TouchLoad Times(double factor)
        {
            var t = new TouchLoad(Into);
            foreach (var (p, f, m) in Places) t.Places.Add((p, f * factor, m * factor));
            return t;
        }
    }

    /// <summary>
    /// [hf-render] Where the loads of a touch enter the part, whatever the mesh. They used to be spread over the nodes within one
    /// and a half elements of each contact point, so the stress under one grew without bound as the mesh was refined: a servo
    /// arm's base read 0.06 MPa on 8.8 mm elements and 2.3 MPa on 2.8 mm ones. Now a face that rests on a face is pressed over
    /// the face (<see cref="Pressed"/>), and a point or an edge over the surface within half the part's thickness there: nearer
    /// than that the stress is the contact's own, which no thickness carries, and structural stress is read outside it (the
    /// hot spot of welded plates is taken from 0.4 thicknesses on, IIW).
    /// </summary>
    public sealed partial class ElasticModel
    {
        /// <summary>How square to the push a surface has to stand to be pressed by it (the cosine).</summary>
        private const double Facing = 0.25;

        /// <summary>
        /// Puts a touch on the mesh as consistent nodal forces whose total and moment are exactly the touch's. Its places on one
        /// unbroken face go together, others (a table's four feet on a floor) each on its own.
        /// </summary>
        public static void AddTouch(TetMesh mesh, TouchLoad touch, double[] f)
        {
            if (touch.Places.Count == 0 || mesh.Surface.Count == 0) return;
            var skin = mesh.Skin;
            var into = touch.Into.LengthSquared > 0 ? touch.Into.Normalized() : -skin.Normals[skin.Under(touch.Places[0].Point, touch.Places[0].Force)];
            var left = new List<(Vec3 Point, Vec3 Force, Vec3 Moment)>(touch.Places);
            double h = mesh.ElementSize;
            while (left.Count > 0)
            {
                var first = left[0];
                int at = skin.Nearest(first.Point, -into);
                double reach = skin.HalfThickness(at), deep = Math.Max(0.3 * reach, 0.5 * h);
                var group = Together(skin, left, into, deep);
                foreach (var p in group) left.Remove(p);
                Vec3 force = Vec3.Zero, middle = Vec3.Zero, moment = Vec3.Zero;
                double push = 0;
                foreach (var (p, fp, _) in group)
                {
                    double n = Math.Max(0, fp.Dot(into));
                    force += fp;
                    middle += p * n;
                    push += n;
                }

                if (push > 1e-9 * force.Length && push > 0) middle /= push;
                else middle = group.Aggregate(Vec3.Zero, (a, p) => a + p.Point) / group.Count;
                foreach (var (p, fp, mp) in group) moment += (p - middle).Cross(fp) + mp;
                if (!Press(skin, group.Select(p => p.Point).ToList(), into, middle, reach, deep, f, force, moment) &&
                    !Round(mesh, middle, reach, f, force, moment))
                    throw new InvalidOperationException("Bir temas yükü parçanın yüzeyine oturmadı.");
            }
        }

        /// <summary>
        /// A joint's load over the surface round its anchor, its weight falling evenly to nothing <paramref name="radius"/> from the
        /// nearest place, counted along the surface: √(d² − d₀²), d₀ the anchor's own depth under it.
        /// </summary>
        internal static bool AroundJoint(TetMesh mesh, Vec3 anchor, double radius, double[] f, Vec3 force, Vec3 moment)
        {
            if (mesh.Surface.Count == 0) return false;
            var skin = mesh.Skin;
            double depth = skin.Depth(anchor), put = Math.Max(radius, 0.5 * mesh.ElementSize);
            for (int t = 0; t < 5; t++, put *= 1.5)
            {
                double reach = Math.Sqrt(put * put + depth * depth);
                var patch = SurfacePatch.Take(mesh);
                foreach (int s in skin.Near(anchor, reach, Vec3.Zero, 0))
                    AddFace(patch, mesh, mesh.Surface[s], (p, _) => 1 - Math.Sqrt(Math.Max(0, (p - anchor).LengthSquared - depth * depth)) / put,
                        Math.Max(1, Math.Min(12, (int)Math.Ceiling(2 * skin.Edges[s] / put))));
                bool on = patch.Count >= 3 && patch.Put(f, force, moment, anchor);
                patch.Return(mesh);
                if (on) return true;
            }

            return false;
        }

        /// <summary>The places of <paramref name="from"/> on the same unbroken face as its first one: the surface runs on from one to the next.</summary>
        private static List<(Vec3 Point, Vec3 Force, Vec3 Moment)> Together(MeshSkin skin, List<(Vec3 Point, Vec3 Force, Vec3 Moment)> from, Vec3 into, double deep)
        {
            var group = new List<(Vec3 Point, Vec3 Force, Vec3 Moment)> { from[0] };
            if (from.Count == 1) return group;
            var rest = from.Skip(1).ToList();
            for (int i = 0; i < group.Count && rest.Count > 0; i++)
                for (int j = rest.Count - 1; j >= 0; j--)
                {
                    Vec3 a = group[i].Point, b = rest[j].Point;
                    bool on = true;
                    for (int k = 1; k <= 5 && on; k++) on = skin.Covers(a + (b - a) * (k / 6.0), into, deep);
                    if (!on) continue;
                    group.Add(rest[j]);
                    rest.RemoveAt(j);
                }

            return group;
        }

        /// <summary>
        /// The force over the part of the face the corners <paramref name="at"/> bound whose middle is where it acts: the corners'
        /// outline cut by its own reflection about <paramref name="middle"/>, evenly pressed (a load in the middle of a face
        /// presses all of it, one at an edge the strip along the edge), and widened to <paramref name="reach"/> where it is
        /// narrower, its pressure falling to nothing there (a wheel's line, a ball's point).
        /// </summary>
        private static bool Press(MeshSkin skin, List<Vec3> at, Vec3 into, Vec3 middle, double reach, double deep, double[] f, Vec3 force, Vec3 moment)
        {
            var u = into.AnyPerpendicular().Normalized();
            var v = into.Cross(u);
            (double X, double Y) Flat(Vec3 p) => ((p - middle).Dot(u), (p - middle).Dot(v));
            var outline = Pressed(Hull(at.Select(Flat).ToList()));
            double inner = double.MaxValue, far = 0;
            for (int i = 0; i < outline.Count; i++)
            {
                inner = Math.Min(inner, FromLine((0, 0), outline[i], outline[(i + 1) % outline.Count]));
                far = Math.Max(far, Math.Sqrt(outline[i].X * outline[i].X + outline[i].Y * outline[i].Y));
            }

            if (outline.Count < 3) inner = 0;
            double wide = inner >= reach ? 0 : reach - inner;
            for (int t = 0; t < 5; t++, wide = Math.Max(1.5 * wide, 0.25 * reach), deep *= 1.5)
            {
                double edge = wide;
                var near = skin.Near(middle, far + edge + deep, into, Facing);
                double small = Math.Max(1e-9, edge > 0 ? Math.Min(edge, Math.Max(edge, inner)) : 2 * inner);
                var patch = SurfacePatch.Take(skin.Mesh);
                foreach (int s in near)
                {
                    int parts = Math.Max(1, Math.Min(12, (int)Math.Ceiling(2 * skin.Edges[s] / small)));
                    AddFace(patch, skin.Mesh, skin.Mesh.Surface[s], (p, n) =>
                    {
                        if (n.Dot(into) > -Facing || Math.Abs((p - middle).Dot(into)) > deep) return 0;
                        double off = Outside(Flat(p), outline);
                        return off <= 0 ? 1 : off < edge ? 1 - off / edge : 0;
                    }, parts);
                }

                bool on = patch.Count >= 3 && patch.Put(f, force, moment, middle);
                patch.Return(skin.Mesh);
                if (on) return true;
            }

            return false;
        }

        /// <summary>The outline (its points about the load's place) cut by its reflection about it: the part of a face whose middle is the load's place.</summary>
        private static List<(double X, double Y)> Pressed(List<(double X, double Y)> outline)
        {
            if (outline.Count == 1) return new List<(double X, double Y)> { (0, 0) };
            if (outline.Count == 2)
            {
                var (a, b) = (outline[0], outline[1]);
                double la = Math.Sqrt(a.X * a.X + a.Y * a.Y), lb = Math.Sqrt(b.X * b.X + b.Y * b.Y), len = la + lb;
                if (len <= 0) return new List<(double X, double Y)> { (0, 0) };
                double s = Math.Min(la, lb) / len, dx = b.X - a.X, dy = b.Y - a.Y;
                return s <= 1e-9 ? new List<(double X, double Y)> { (0, 0) } : new List<(double X, double Y)> { (-s * dx, -s * dy), (s * dx, s * dy) };
            }

            var cut = outline;
            for (int i = 0; i < outline.Count && cut.Count > 0; i++)
            {
                // the reflected outline runs the same way round: its side from −a to −b, the inside on its left
                (double X, double Y) a = (-outline[i].X, -outline[i].Y), b = (-outline[(i + 1) % outline.Count].X, -outline[(i + 1) % outline.Count].Y);
                double Side((double X, double Y) p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
                var next = new List<(double X, double Y)>();
                for (int k = 0; k < cut.Count; k++)
                {
                    var p = cut[k];
                    var q = cut[(k + 1) % cut.Count];
                    double sp = Side(p), sq = Side(q);
                    if (sp >= 0) next.Add(p);
                    if (sp > 0 && sq < 0 || sp < 0 && sq > 0) next.Add((p.X + (q.X - p.X) * (sp / (sp - sq)), p.Y + (q.Y - p.Y) * (sp / (sp - sq))));
                }

                cut = next;
            }

            return cut.Count > 0 ? cut : new List<(double X, double Y)> { (0, 0) };
        }

        /// <summary>The convex outline of points in a plane, counter-clockwise (one or two points as they are).</summary>
        private static List<(double X, double Y)> Hull(List<(double X, double Y)> points)
        {
            var p = points.OrderBy(a => a.X).ThenBy(a => a.Y).ToList();
            double span = Math.Max(p[p.Count - 1].X - p[0].X, p.Max(a => a.Y) - p.Min(a => a.Y)), same = 1e-6 * span;
            for (int i = p.Count - 1; i > 0; i--)
                if (Math.Abs(p[i].X - p[i - 1].X) <= same && Math.Abs(p[i].Y - p[i - 1].Y) <= same) p.RemoveAt(i);
            if (p.Count < 3) return p;
            double Turn((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
            var hull = new List<(double X, double Y)>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                foreach (var q in pass == 0 ? p : Enumerable.Reverse(p))
                {
                    while (hull.Count >= start + 2 && Turn(hull[hull.Count - 2], hull[hull.Count - 1], q) <= 1e-9 * span * span) hull.RemoveAt(hull.Count - 1);
                    hull.Add(q);
                }

                hull.RemoveAt(hull.Count - 1);
            }

            return hull.Count >= 3 ? hull : new List<(double X, double Y)> { p[0], p[p.Count - 1] };
        }

        private static double FromLine((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy, s = l > 0 ? Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l)) : 0;
            double x = p.X - a.X - s * dx, y = p.Y - a.Y - s * dy;
            return Math.Sqrt(x * x + y * y);
        }

        /// <summary>How far outside a convex outline a point is (0: inside).</summary>
        private static double Outside((double X, double Y) p, List<(double X, double Y)> outline)
        {
            if (outline.Count >= 3)
            {
                bool inside = true;
                for (int i = 0; i < outline.Count && inside; i++)
                {
                    var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
                    inside = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) >= 0;
                }

                if (inside) return 0;
            }

            double best = double.MaxValue;
            for (int i = 0; i < outline.Count; i++) best = Math.Min(best, FromLine(p, outline[i], outline[(i + 1) % outline.Count]));
            return best;
        }

        /// <summary>
        /// [hf-render] The displacement without the part's motion as a whole: its mean shift and turn, weighed by mass, taken out. A free
        /// part is held at three nodes while it is solved, and what it was reported to move hung on which three the mesh had.
        /// </summary>
        private double[] Deformed(double[] u)
        {
            Vec3 shift = Vec3.Zero, turn = Vec3.Zero;
            for (int n = 0; n < _nodeMass!.Length; n++) shift += new Vec3(u[3 * n], u[3 * n + 1], u[3 * n + 2]) * _nodeMass[n];
            shift /= Math.Max(1e-300, Mass);
            for (int n = 0; n < _nodeMass.Length; n++) turn += (Mesh.Nodes[n] - CenterOfMass).Cross(new Vec3(u[3 * n], u[3 * n + 1], u[3 * n + 2]) - shift) * _nodeMass[n];
            var inv = (double[])Inertia.Clone();
            if (!ConjugateGradient.Invert(inv, 3)) return u;
            var w = new Vec3(inv[0] * turn.X + inv[1] * turn.Y + inv[2] * turn.Z, inv[3] * turn.X + inv[4] * turn.Y + inv[5] * turn.Z, inv[6] * turn.X + inv[7] * turn.Y + inv[8] * turn.Z);
            var own = new double[u.Length];
            for (int n = 0; n < _nodeMass.Length; n++)
            {
                var whole = shift + w.Cross(Mesh.Nodes[n] - CenterOfMass);
                own[3 * n] = u[3 * n] - whole.X;
                own[3 * n + 1] = u[3 * n + 1] - whole.Y;
                own[3 * n + 2] = u[3 * n + 2] - whole.Z;
            }

            return own;
        }
    }

    /// <summary>[hf-render] A mesh's surface triangles with what is asked of them for every load: middle, outward normal, size.</summary>
    internal sealed class MeshSkin
    {
        public readonly TetMesh Mesh;
        public readonly Vec3[] Middles, Normals;

        /// <summary>Each one's longest side and its farthest corner from its middle (m).</summary>
        public readonly double[] Edges, Radii;

        private readonly double[] _half;
        private readonly double _narrow;

        public MeshSkin(TetMesh mesh)
        {
            Mesh = mesh;
            int n = mesh.Surface.Count;
            Middles = new Vec3[n];
            Normals = new Vec3[n];
            Edges = new double[n];
            Radii = new double[n];
            _half = new double[n];
            Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = -lo;
            for (int s = 0; s < n; s++)
            {
                var face = mesh.Surface[s];
                Vec3 a = mesh.Nodes[face[0]], b = mesh.Nodes[face[1]], c = mesh.Nodes[face[2]], m = (a + b + c) / 3;
                Middles[s] = m;
                Normals[s] = (b - a).Cross(c - a).Normalized();
                Edges[s] = Math.Max((b - a).Length, Math.Max((c - b).Length, (a - c).Length));
                Radii[s] = Math.Max((a - m).Length, Math.Max((b - m).Length, (c - m).Length));
                lo = Vec3.Min(lo, Vec3.Min(a, Vec3.Min(b, c)));
                hi = Vec3.Max(hi, Vec3.Max(a, Vec3.Max(b, c)));
            }

            _narrow = Math.Min(hi.X - lo.X, Math.Min(hi.Y - lo.Y, hi.Z - lo.Z));
        }

        /// <summary>The triangle nearest a place, of those looking <paramref name="outward"/> (zero: any) if there is one near it.</summary>
        public int Nearest(Vec3 p, Vec3 outward)
        {
            int any = 0, best = -1;
            double anyOff = double.MaxValue, off = double.MaxValue;
            for (int s = 0; s < Middles.Length; s++)
            {
                double d = (Middles[s] - p).LengthSquared;
                if (d < anyOff) (anyOff, any) = (d, s);
                if (d < off && Normals[s].Dot(outward) > 0.5) (off, best) = (d, s);
            }

            return best >= 0 && Math.Sqrt(off) < Math.Sqrt(anyOff) + 2 * Edges[best] ? best : any;
        }

        /// <summary>The triangle a force of no known face acts on: at an edge the one it pushes, else the one it pulls.</summary>
        public int Under(Vec3 p, Vec3 force)
        {
            var along = force.LengthSquared > 0 ? force.Normalized() : Vec3.Zero;
            int pushed = Nearest(p, -along);
            if (Normals[pushed].Dot(along) < -0.5) return pushed;
            int pulled = Nearest(p, along);
            return Normals[pulled].Dot(along) > 0.5 ? pulled : pushed;
        }

        /// <summary>
        /// [cam-kiymik-yuku] How squarely a way out has to face the way in to be the other side of the part (the cosine between them): a wall steeper than atan 2, 63°, is the side the pressed face
        /// ends at. From such an edge the part deepens faster than twice as far as one goes in, so half its depth there is always more than the way.
        /// </summary>
        private static readonly double Opposite = 1 / Math.Sqrt(5);

        /// <summary>Half the material's thickness under a triangle (straight in from its middle to the first way out through its other side), at most half the part's narrowest extent.</summary>
        public double HalfThickness(int s)
        {
            double known = System.Threading.Volatile.Read(ref _half[s]);
            if (known > 0) return known;
            Vec3 from = Middles[s], dir = -Normals[s];
            double exit = _narrow, skip = 1e-3 * Edges[s];
            for (int k = 0; k < Middles.Length; k++)
            {
                double facing = Normals[k].Dot(dir);
                if (k == s || facing < Opposite) continue;
                var to = Middles[k] - from;
                double along = to.Dot(dir);
                if (along - Radii[k] >= exit || (to - dir * along).LengthSquared > Radii[k] * Radii[k]) continue;
                double t = to.Dot(Normals[k]) / facing;
                if (t > skip && t < exit && Holds(k, from + dir * t)) exit = t;
            }

            System.Threading.Volatile.Write(ref _half[s], exit / 2);
            return exit / 2;
        }

        private bool Holds(int s, Vec3 p, double aside = 0)
        {
            var face = Mesh.Surface[s];
            Vec3 a = Mesh.Nodes[face[0]], b = Mesh.Nodes[face[1]], c = Mesh.Nodes[face[2]], n = Normals[s];
            double slack = -(1e-9 * Edges[s] + aside) * Edges[s];
            return (b - a).Cross(p - a).Dot(n) >= slack && (c - b).Cross(p - b).Dot(n) >= slack && (a - c).Cross(p - c).Dot(n) >= slack;
        }

        /// <summary>How far a place is from the surface (m).</summary>
        public double Depth(Vec3 p)
        {
            double best = double.MaxValue;
            for (int s = 0; s < Middles.Length; s++)
            {
                var to = p - Middles[s];
                double d = to.Length;
                if (d - Radii[s] >= best) continue;
                var face = Mesh.Surface[s];
                double off = to.Dot(Normals[s]);
                if (Holds(s, p - Normals[s] * off)) best = Math.Min(best, Math.Abs(off));
                else
                    for (int k = 0; k < 3; k++)
                    {
                        Vec3 a = Mesh.Nodes[face[k]], ab = Mesh.Nodes[face[(k + 1) % 3]] - a;
                        double at = Math.Max(0, Math.Min(1, (p - a).Dot(ab) / Math.Max(1e-300, ab.LengthSquared)));
                        best = Math.Min(best, (p - a - ab * at).Length);
                    }
            }

            return best;
        }

        /// <summary>
        /// Whether the surface lies under a place pushed <paramref name="into"/> it, no more than <paramref name="deep"/> above or below. [cam-kiymik-yuku] What stands on an edge touches on the very
        /// edge, and the mesh's ends there to its rounding: a tenth of an element aside is on it still. Else the two ends of one edge pressed each by itself, seven times as hard.
        /// </summary>
        public bool Covers(Vec3 p, Vec3 into, double deep)
        {
            double aside = 0.1 * Mesh.ElementSize;
            for (int s = 0; s < Middles.Length; s++)
            {
                double facing = Normals[s].Dot(into);
                if (facing > -0.25) continue;
                var to = Middles[s] - p;
                double along = to.Dot(into);
                if (Math.Abs(along) > deep + Radii[s] || (to - into * along).LengthSquared > (Radii[s] + aside) * (Radii[s] + aside)) continue;
                double t = to.Dot(Normals[s]) / facing;
                if (Math.Abs(t) <= deep && Holds(s, p + into * t, aside)) return true;
            }

            return false;
        }

        /// <summary>The triangles within <paramref name="reach"/> of a place that stand against a push.</summary>
        public List<int> Near(Vec3 p, double reach, Vec3 into, double facing)
        {
            var near = new List<int>();
            for (int s = 0; s < Middles.Length; s++)
            {
                double r = reach + Radii[s];
                if (Normals[s].Dot(into) <= -facing && (Middles[s] - p).LengthSquared < r * r) near.Add(s);
            }

            return near;
        }
    }
}
