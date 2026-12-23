using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kayik-yigin] Two convex solids' contact by their faces: the two that face each other most along the contact's normal, the
    /// other one's outline cut by the sides of the one more square to it, and every corner left within the margin a contact. The
    /// corners of one inside the other give none of the overlap's corners where two edges cross, so a hull set a little aside on
    /// another (an imported part on a box) stood on one or two points and tipped.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private const int MostFaceCorners = 48;

        /// <summary>The most contacts a face pair keeps: the ones that span it.</summary>
        private const int MostFaceContacts = 8;

        /// <summary>
        /// [ayni-kenar] A corner this near a side's line (m) is on it. Two parts of one size set square on each other have their sides on one
        /// line: a corner 1e-17 m in and the next as much out told of a crossing anywhere between them, another at every step, and it took
        /// its share of the load: two halves of a bar leaning on each other as an arch bore 10.2 N in one step and 8.8 in the next.
        /// </summary>
        private const double OnTheLine = 1e-7;

        private void PolyFaces(int a, int b, CollisionShape sa, CollisionShape sb, int nva, int npa, bool[] skipA, int nvb, int npb, bool[] skipB, Vec3 n, double margin, in ContactProperties props, double h)
        {
            var nw = Narrow;
            // a's face against the normal (from b to a), b's along it
            int fa = Facing(nw.Na, npa, skipA, -n, out double alongA), fb = Facing(nw.Nb, npb, skipB, n, out double alongB);
            if (fa < 0 || fb < 0 || Math.Min(alongA, alongB) < 0.5) return;
            bool refB = alongB >= alongA - 1e-9;
            Span<Vec3> outline = stackalloc Vec3[MostFaceCorners];
            Span<Vec3> poly = stackalloc Vec3[2 * MostFaceCorners];
            Span<Vec3> next = stackalloc Vec3[2 * MostFaceCorners];
            var normal = refB ? nw.Nb[fb] : nw.Na[fa];
            double offset = refB ? nw.Ob[fb] : nw.Oa[fa];
            int sides = refB ? Outline(nw.Vb, nvb, normal, offset, outline) : Outline(nw.Va, nva, normal, offset, outline);
            int count = refB ? Outline(nw.Va, nva, nw.Na[fa], nw.Oa[fa], poly) : Outline(nw.Vb, nvb, nw.Nb[fb], nw.Ob[fb], poly);
            if (sides < 3 || count < 2) return;
            for (int s = 0; s < sides && count > 0; s++)
            {
                var from = outline[s];
                var side = (outline[(s + 1) % sides] - from).Cross(normal);   // outwards: the outline runs counter-clockwise about its normal
                double l = side.Length;
                if (l < 1e-12) continue;
                side = side / l;
                int m = 0;
                for (int i = 0; i < count; i++)
                {
                    var p = poly[i];
                    var q = poly[(i + 1) % count];
                    double fp = side.Dot(p - from), fq = side.Dot(q - from);
                    if (fp <= OnTheLine && m < next.Length) next[m++] = p;
                    if (Math.Min(fp, fq) < -OnTheLine && Math.Max(fp, fq) > OnTheLine && m < next.Length) next[m++] = p + (q - p) * (fp / (fp - fq));
                }

                count = m;
                for (int i = 0; i < count; i++) poly[i] = next[i];
            }

            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                if (normal.Dot(poly[i]) - offset >= margin) continue;
                bool twice = false;
                for (int k = 0; k < kept && !twice; k++) twice = (poly[k] - poly[i]).LengthSquared < 1e-10;
                if (!twice) poly[kept++] = poly[i];
            }

            // more than spans it: every so many of them, in order round the outline
            int keep = Math.Min(kept, MostFaceContacts);
            for (int k = 0; k < keep; k++)
            {
                var p = poly[k * kept / keep];
                double s = normal.Dot(p) - offset;
                if (PastCut(sa, Bodies[a], refB ? p : p + n * s, -n) || PastCut(sb, Bodies[b], refB ? p - n * s : p, n)) continue;   // [ince-dilim]
                AddContact(a, b, p, n, s, (1 << 10) + k, props, 0, h, onB: !refB);
            }
        }

        /// <summary>The face whose normal is most along a direction, and how much; −1 when the solid has none.</summary>
        private static int Facing(Vec3[] normals, int planes, bool[] skip, Vec3 d, out double along)
        {
            int best = -1;
            along = double.NegativeInfinity;
            for (int f = 0; f < planes; f++)
            {
                double c = normals[f].Dot(d);
                if (skip[f] || c <= along) continue;
                along = c;
                best = f;
            }

            return best;
        }

        /// <summary>A face's corners, counter-clockwise about its normal: the solid's corners on its plane. Their number.</summary>
        internal static int Outline(Vec3[] verts, int count, Vec3 normal, double offset, Span<Vec3> into)
        {
            int n = 0;
            var centre = Vec3.Zero;
            for (int i = 0; i < count && n < Math.Min(into.Length, MostFaceCorners); i++)
            {
                if (Math.Abs(normal.Dot(verts[i]) - offset) > 2e-5) continue;
                into[n++] = verts[i];
                centre += verts[i];
            }

            if (n < 3) return n;
            centre /= n;
            var u = (into[0] - centre).Normalized();
            var v = normal.Cross(u);
            Span<double> angle = stackalloc double[MostFaceCorners];
            // [kose-sirasi] The corner across the middle from the first lies at π, where atan2 gives +π or −π by the last bit of
            // its coordinates, and the outline began with it or ended with it by that bit. It is always at +π
            // and ends the outline: a cylinder's end keeps the crossings of a face's edges with its rim in the outline's order, as
            // many as the face's eight contacts leave room for, and a rubber block grown by heat on an upright cylinder kept two
            // other edges' in one order of the world than in another; the cylinder lay flat in one and tipped over in the other.
            // And of a face of more corners than the contacts there are, every so many are kept, from the first.
            for (int i = 0; i < n; i++)
            {
                double a = Math.Atan2((into[i] - centre).Dot(v), (into[i] - centre).Dot(u));
                angle[i] = a <= -Math.PI + 1e-9 ? Math.PI : a;
            }

            for (int i = 1; i < n; i++)
            {
                double key = angle[i];
                var p = into[i];
                int k = i - 1;
                for (; k >= 0 && angle[k] > key; k--)
                {
                    angle[k + 1] = angle[k];
                    into[k + 1] = into[k];
                }

                angle[k + 1] = key;
                into[k + 1] = p;
            }

            return n;
        }
    }
}
