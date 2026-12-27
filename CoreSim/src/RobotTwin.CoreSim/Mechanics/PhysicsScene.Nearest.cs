using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [en-yakin] The tests of two solids look at their corners, rims and faces, and some meetings have none of those inside the
    /// other: a box's edge across a cylinder's side, two cylinders crossing, a pointed hull on a ball. Nothing met there and the
    /// one went through the other. Two convex solids always have a nearest pair of points, which the Gilbert–Johnson–Keerthi
    /// walk finds from their support functions alone: where no contact the tests made faces that way, it is a contact too.
    /// Met a substep ahead, while there is a gap, they are never let in.
    /// <para>
    /// Touching at one place and pressed in at another, two solids have no gap to walk: their cores, a millimetre inside their
    /// surfaces, still do, and the skins are taken off it.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>A contact within this of the nearest points' own direction (the cosine between them) holds the two solids there already.</summary>
        private const double NearestFacing = 0.95;

        /// <summary>[kacan-temas] And as deep as they are, but for this.</summary>
        private const double SameGap = 2e-6;

        private static bool Convex(CollisionShape s) => s.Kind == ShapeKind.Sphere || s.Kind == ShapeKind.Cylinder || s.Kind == ShapeKind.Box || s.Kind == ShapeKind.ConvexHull;

        private void NearestContact(int a, int b, CollisionShape sa, CollisionShape sb, int first, double h)
        {
            if (!Convex(sa) || !Convex(sb) || sa.Kind == ShapeKind.Sphere && sb.Kind == ShapeKind.Sphere) return;
            var nw = Narrow;
            if (sa.Kind == ShapeKind.Box && sb.Kind == ShapeKind.Box)
            {
                // Two boxes' own axes find every overlap, and faces that lie on one another as near as they are. Past that, a corner beside a face [kacan-temas] is measured from
                // the face's plane drawn on: one 0.02 mm off was told to be 0.025 mm in.
                if (nw.Between <= SameGap || nw.Between >= Margin(a, b, h)) return;
                double told = double.PositiveInfinity;
                for (int c = first; c < nw.Count; c++) told = Math.Min(told, nw.Contacts[c].Sep);
                if (Math.Abs(told - nw.Between) < SameGap) return;
            }

            double margin = Margin(a, b, h);
            var A = Bodies[a];
            var B = Bodies[b];
            if (!Gap(sa, A, sb, B, out double gap, out var n, out var pa, out var onA, out var onB, out double least)) return;
            if (least > SameGap)
            {
                // [kacan-temas] No point of the one is nearer the other than the two are: what claims to be was measured from a face's plane past that face's edge. Two hulls 0.8 mm
                // apart were told to be 0.02 apart, and turned back there.
                int kept = first;
                for (int c = first; c < nw.Count; c++)
                {
                    if (nw.Contacts[c].TreadCount == 0 && nw.Contacts[c].Sep < least - SameGap) continue;
                    if (kept != c) nw.Contacts[kept] = nw.Contacts[c];
                    kept++;
                }

                if (first < nw.Count && nw.Contacts[first].TreadCount == 0) nw.Count = kept;
            }

            if (gap >= margin) return;
            // (a hull's distance outside its edges is told by its faces' planes, so a contact may claim less of a gap than there is; one that claims more
            // [kacan-temas] is of another point: a rim's told of 0.05 mm of gap where the two were 0.03 mm in each other, and nothing held them)
            if (Told(nw, first, gap, n)) return;
            if (gap < 0)
            {
                OwnPlace(sa, A, sb, B, ref gap, ref n, ref pa, ref onA, ref onB);
                if (gap >= margin || Told(nw, first, gap, n)) return;
            }

            if (PastCut(sa, A, onA, -n) || PastCut(sb, B, onB, n)) return;   // [ince-dilim]
            if (AlongEdge(a, b, sa, A, sb, B, n, pa, gap, margin, h)) return;
            AddContact(a, b, pa, n, gap, (1 << 13) + 1, PairOf(A.MaterialIndex, B.MaterialIndex), 0, h);
        }

        private static bool Told(NarrowWork nw, int first, double gap, Vec3 n)
        {
            for (int c = first; c < nw.Count; c++)
                if (nw.Contacts[c].Sep < gap + SameGap && nw.Contacts[c].N.Dot(n) > NearestFacing) return true;
            return false;
        }

        /// <summary>[ince-dilim] <see cref="CollisionShape.PastCut"/> for a point and a way out in the world.</summary>
        private static bool PastCut(CollisionShape s, SceneBody body, Vec3 point, Vec3 outward) =>
            s.Shared.Length > 0 && s.PastCut(body.Orientation.InverseRotate(point - body.Position), body.Orientation.InverseRotate(outward));

        /// <summary>
        /// [boydan-kenar] A cylinder lying along an edge (a roller on a ridge, a pin against a block's edge, a tube of flat facets) meets
        /// it all along, and the nearest pair is any one point of that line: it went from one end to the other as the roller turned
        /// under it, and a 3 g roller pressed on a tube by 10 N tumbled through its wall. They meet at both ends of what they share.
        /// </summary>
        private bool AlongEdge(int a, int b, CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, Vec3 n, Vec3 pa, double gap, double margin, double h)
        {
            bool round = sa.Kind == ShapeKind.Cylinder;
            if (round == (sb.Kind == ShapeKind.Cylinder)) return false;
            var (cyl, body, other, its) = round ? (sa, A, sb, B) : (sb, B, sa, A);
            if (other.Verts.Length < 2 || other.Planes.Length == 0) return false;
            cyl.Stands(body.Position, body.Orientation, out var middle, out var lies);
            var axis = lies.Rotate(Vec3.UnitZ);
            if (Math.Abs(axis.Dot(n)) > 0.05) return false;   // its rim, or its end
            var towards = round ? n : -n;   // from the edge to the cylinder
            var aside = axis.Cross(n);
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            Vec3 lowEnd = default, highEnd = default;
            // the edge: the corner furthest towards the cylinder and those on a line from it along the cylinder, by how far along it they are
            double level = double.NegativeInfinity, levelAt = 0, levelAside = 0;
            foreach (var v in other.Verts)
            {
                var w = its.Position + its.Orientation.Rotate(v);
                double up = towards.Dot(w);
                if (up > level) (level, levelAt, levelAside) = (up, axis.Dot(w - middle), aside.Dot(w - pa));
            }

            foreach (var v in other.Verts)
            {
                var w = its.Position + its.Orientation.Rotate(v);
                double up = towards.Dot(w), t = axis.Dot(w - middle), s = aside.Dot(w - pa), off = 2e-5 + 0.06 * Math.Abs(t - levelAt);
                if (level - up > off || Math.Abs(s - levelAside) > off) continue;
                if (t < low) (low, lowEnd) = (t, w);
                if (t > high) (high, highEnd) = (t, w);
            }

            if (!(high - low > 1e-4)) return false;
            double from = Math.Max(low, -cyl.HalfHeight), to = Math.Min(high, cyl.HalfHeight);
            if (!(to - from > 1e-4)) return false;
            // the edge's points there, straight out from the cylinder's axis
            Vec3 Out(double t)
            {
                var rel = lowEnd + (highEnd - lowEnd) * ((t - low) / (high - low)) - middle;
                return rel - axis * axis.Dot(rel);
            }

            Vec3 one = Out(from), two = Out(to);
            if (!(one.Length > 1e-9) || !(two.Length > 1e-9)) return false;
            // [kacan-temas] It is along this edge that they are as near as they are (where the two cross at a slight angle, a little nearer between its ends): a rim over the middle of a
            // face, whose corners are all as high as one another, was held by an edge of that face 0.2 mm further off
            if (Math.Min(one.Length, two.Length) - cyl.Radius > gap + 1e-5 + 0.25 * (one - two).LengthSquared / cyl.Radius) return false;
            var props = PairOf(A.MaterialIndex, B.MaterialIndex);
            for (int end = 0; end < 2; end++)
            {
                double t = end == 0 ? from : to;
                var rel = end == 0 ? one : two;
                double away = rel.Length;
                var outward = rel / away;   // from the cylinder's axis to the edge
                double sep = away - cyl.Radius;
                if (sep >= margin) continue;
                if (PastCut(other, its, middle + axis * t + outward * away, -outward)) continue;   // [ince-dilim]
                var at = middle + axis * t + outward * (round ? cyl.Radius : away);
                AddContact(a, b, at, round ? -outward : outward, sep, (1 << 13) + 2 + end, props, 0, h);
            }

            return true;
        }

        /// <summary>
        /// [kenar-govde] Whether two hulls that overlap by <paramref name="best"/> (negative) as far as their faces tell meet on their
        /// edges: no face's normal parts two edges crossing, and the one nearest to it had two parts 3.4 mm inside each other in
        /// the substep they touched. They are as deep as their nearest points say, clearly less than any face does (a tie is a face
        /// resting on a face).
        /// </summary>
        private static bool OnEdges(CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, double best) =>
            Convex(sa) && Convex(sb) && Gap(sa, A, sb, B, out double gap, out _, out _, out _, out _, out _) && gap > best + Math.Max(1e-5, 0.05 * -best);

        /// <summary>
        /// How far two convex solids are apart (negative: how deep one is in the other), the direction from
        /// b to a, and a's nearest point; <paramref name="onA"/>, <paramref name="onB"/>: the pair that told it, the solids' own or their cores'
        /// (a core goes right up to a cut); <paramref name="least"/>: what they are apart at the least, by their furthest points along that way.
        /// </summary>
        private static bool Gap(CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, out double gap, out Vec3 n, out Vec3 pa, out Vec3 onA, out Vec3 onB, out double least)
        {
            (gap, n, least) = (0, Vec3.UnitZ, double.NegativeInfinity);
            if (sa.Kind == ShapeKind.Sphere || sb.Kind == ShapeKind.Sphere)
            {
                // [yakin-bilye] a ball by its middle: walked round its surface the search was still 10 degrees off when it gave up, beside a
                // face the ball touched
                double ra = sa.Kind == ShapeKind.Sphere ? sa.Radius : 0, rb = sb.Kind == ShapeKind.Sphere ? sb.Radius : 0;
                bool out1 = NearestPoints(ra > 0 ? sa.Core : sa, A.Position, A.Orientation, rb > 0 ? sb.Core : sb, B.Position, B.Orientation, out pa, out var q);
                (onA, onB) = (pa, q);
                double far = (pa - q).Length;
                if (!out1 || !(far > 1e-7)) return false;
                n = (pa - q) / far;
                gap = far - ra - rb;
                pa -= n * ra;
                return true;
            }

            bool apart = NearestPoints(sa, A.Position, A.Orientation, sb, B.Position, B.Orientation, out pa, out var pb) && (pa - pb).Length > 1e-7;
            (onA, onB) = (pa, pb);
            if (apart)
            {
                // (a round side beside a wide face is walked in ever smaller steps too: what the two are apart along the way found says whether it got there)
                double found = (pa - pb).Length;
                var way = (pa - pb) / found;
                double along = way.Dot(A.Position + A.Orientation.Rotate(sa.Support(A.Orientation.InverseRotate(-way))) - B.Position - B.Orientation.Rotate(sb.Support(B.Orientation.InverseRotate(way))));
                apart = along > 0.98 * found - 1e-5;
                least = along;
            }

            if (apart)
            {
                gap = (pa - pb).Length;
                n = (pa - pb) / gap;
            }
            else
            {
                double skin = sa.Skin + sb.Skin;
                bool cores = skin > 0 && NearestPoints(sa.Core, A.Position, A.Orientation, sb.Core, B.Position, B.Orientation, out pa, out pb) && (pa - pb).Length > 1e-7;
                if (cores) n = (pa - pb).Normalized();
                else if (!ShallowestFace(sa, A, sb, B, out n)) return false;
                if (!cores) pa = pb = A.Position + A.Orientation.Rotate(sa.Support(A.Orientation.InverseRotate(-n)));
                (onA, onB) = (pa, pb);
                // the cores say which way; how deep, the solids' own furthest points along it (a sharp edge's core lies further in
                // than its skin: two wedges pressed 0.5 mm into each other were taken for apart)
                double front = n.Dot(A.Position + A.Orientation.Rotate(sa.Support(A.Orientation.InverseRotate(-n))));
                gap = front - n.Dot(B.Position + B.Orientation.Rotate(sb.Support(B.Orientation.InverseRotate(n))));
                pa += n * (front - n.Dot(pa));
                ShortestWayOut(sa, A, sb, B, ref gap, ref n, ref pa, ref onA, ref onB);
            }

            return true;
        }

        /// <summary>
        /// [kose-yeri] Where two solids pressed into each other touch: their cores tell which way and how deep, but their nearest points lie a skin inside the solids' own. A cylinder
        /// leaning on its rim on another's end was held up 0.2 to 0.6 mm beside that corner, and tipped 7 to 9 % off. Moved apart along the way known, the solids say it
        /// themselves, and beside a round rim a nearer way than their cores' too.
        /// [linux-kenar-izi] A rim across an edge is as deep as the way is right: a ten thousandth of a radian off, as near as the walk settles, was 3 to 8 µm on arms of 30 mm, by the last bit
        /// of where they stood. Apart by a tenth of a millimetre, what they are apart along the way found is right to a picometre.
        /// </summary>
        private static void OwnPlace(CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, ref double gap, ref Vec3 n, ref Vec3 pa, ref Vec3 onA, ref Vec3 onB)
        {
            if (sa.Kind == ShapeKind.Sphere || sb.Kind == ShapeKind.Sphere) return;
            for (int round = 0; round < 2; round++)
            {
                var lift = n * (-gap + Math.Max(1e-4, -0.25 * gap));
                if (!NearestPoints(sa, A.Position + lift, A.Orientation, sb, B.Position, B.Orientation, out var qa, out var qb)) return;
                double apart = (qa - qb).Length;
                if (!(apart > 1e-7)) return;
                var way = (qa - qb) / apart;
                bool same = way.Dot(n) > 1 - 1e-6;
                double front = way.Dot(A.Position + A.Orientation.Rotate(sa.Support(A.Orientation.InverseRotate(-way))));
                double depth = front - way.Dot(B.Position + B.Orientation.Rotate(sb.Support(B.Orientation.InverseRotate(way))));
                if (depth > gap)
                {
                    (gap, n) = (depth, way);
                    pa = way * front;
                }
                else if (!same) return;

                (onA, onB) = (qa - lift, qb);
                pa = onA + n * n.Dot(pa - onA);
                if (same) return;
            }
        }

        /// <summary>
        /// [kacan-temas] The way out (from b to a) by the face of either that they are the least way into: where to look from when two solids are in each other by more than their
        /// skins, and their cores overlap as well. Nothing was found there and the one went on through the other: a 4 kg part spinning at 160 rad/s came 7.7 mm into a cylinder by
        /// its edge, with no contact between them.
        /// </summary>
        private static bool ShallowestFace(CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, out Vec3 n)
        {
            double best = double.NegativeInfinity;
            var way = Vec3.UnitZ;
            void Try(Vec3 d)
            {
                double gap = d.Dot(A.Position + A.Orientation.Rotate(sa.Support(A.Orientation.InverseRotate(-d)))) - d.Dot(B.Position + B.Orientation.Rotate(sb.Support(B.Orientation.InverseRotate(d))));
                if (gap > best) (best, way) = (gap, d);
            }

            void Faces(CollisionShape s, SceneBody body, Vec3 other, double sign)
            {
                if (s.Kind == ShapeKind.Cylinder)
                {
                    s.Stands(body.Position, body.Orientation, out var middle, out var lies);
                    var axis = lies.Rotate(Vec3.UnitZ);
                    Try(axis);
                    Try(-axis);
                    var aside = other - middle;
                    aside -= axis * axis.Dot(aside);
                    if (!(aside.LengthSquared > 1e-18)) return;
                    aside = aside.Normalized();
                    Try(aside * sign);
                    for (int r = 0; s.Rings is { } rings && r + 1 < rings.Length; r++)
                        if (rings[r].R != rings[r + 1].R) Try((aside * (rings[r + 1].Z - rings[r].Z) - axis * (rings[r + 1].R - rings[r].R)).Normalized() * sign);
                }
                else
                {
                    for (int f = 0; f < s.Planes.Length; f++)
                        if (s.Shared.Length == 0 || !s.Shared[f]) Try(body.Orientation.Rotate(s.Planes[f].Normal) * sign);
                }
            }

            Faces(sa, A, B.Position + B.Orientation.Rotate(sb.LocalCentre), -1);
            Faces(sb, B, A.Position + A.Orientation.Rotate(sa.LocalCentre), 1);
            n = way;
            return !double.IsNegativeInfinity(best);
        }

        /// <summary>
        /// [en-kisa-cikis] Two solids pressed into each other are as deep as their shortest way apart, and beside a sharp corner the
        /// cores' way is not that: a clock's pin passing under the corner of a pallet, 0.02 mm in, was pushed back along the pallet's face
        /// as if 0.2 mm in. Moved out along the way known, the solids themselves say from where they stand which way is nearer:
        /// each round's way is shorter than the last, until it is the shortest.
        /// </summary>
        private static void ShortestWayOut(CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, ref double gap, ref Vec3 n, ref Vec3 pa, ref Vec3 onA, ref Vec3 onB)
        {
            for (int round = 0; round < 8 && gap < -1e-5; round++)
            {
                var lift = n * (-gap + Math.Max(1e-5, -0.25 * gap));
                if (!NearestPoints(sa, A.Position + lift, A.Orientation, sb, B.Position, B.Orientation, out var qa, out var qb)) return;
                double apart = (qa - qb).Length;
                if (!(apart > 1e-7)) return;
                var way = (qa - qb) / apart;
                double front = way.Dot(A.Position + A.Orientation.Rotate(sa.Support(A.Orientation.InverseRotate(-way))));
                double depth = front - way.Dot(B.Position + B.Orientation.Rotate(sb.Support(B.Orientation.InverseRotate(way))));
                if (!(depth > gap)) return;
                bool near = depth - gap < -0.01 * gap;
                (gap, n, onA, onB) = (depth, way, qa - lift, qb);
                pa = onA + way * (front - way.Dot(onA));
                if (near) return;
            }
        }

        /// <summary>The nearest points of two convex solids apart from each other; false when they overlap (or the walk does not settle).</summary>
        internal static bool NearestPoints(CollisionShape sa, Vec3 xa, Quat qa, CollisionShape sb, Vec3 xb, Quat qb, out Vec3 pa, out Vec3 pb)
        {
            pa = pb = Vec3.Zero;
            Span<Vec3> s = stackalloc Vec3[4], onA = stackalloc Vec3[4], onB = stackalloc Vec3[4];
            Span<Vec3> was = stackalloc Vec3[4], wasA = stackalloc Vec3[4], wasB = stackalloc Vec3[4];
            int n = 0;
            var v = xa + qa.Rotate(sa.LocalCentre) - (xb + qb.Rotate(sb.LocalCentre));
            if (v.LengthSquared < 1e-24) v = Vec3.UnitZ;
            double beyond = 0, size = 1;
            for (int iter = 0; iter < 64; iter++)
            {
                var ra = xa + qa.Rotate(sa.Support(qa.InverseRotate(-v)));
                var rb = xb + qb.Rotate(sb.Support(qb.InverseRotate(v)));
                var w = ra - rb;
                double vv = v.LengthSquared, along = v.Dot(w);
                (beyond, size) = (along, vv);
                bool settled = n > 0 && vv - along <= 1e-8 * vv;
                for (int i = 0; i < n; i++) settled |= (s[i] - w).LengthSquared < 1e-22;
                if (n > 0)
                {
                    // the nearest points so far: the same share of each solid's corners
                    double t = 0;
                    if (n == 2)
                    {
                        var d = s[1] - s[0];
                        t = Math.Max(0, Math.Min(1, -s[0].Dot(d) / Math.Max(1e-300, d.LengthSquared)));
                    }

                    var share = n == 3 ? ConvexDistance.TriangleWeights(s[0], s[1], s[2]) : (Wa: 1 - t, Wb: t, Wc: 0.0);
                    pa = onA[0] * share.Wa + (n > 1 ? onA[1] * share.Wb : Vec3.Zero) + (n > 2 ? onA[2] * share.Wc : Vec3.Zero);
                    pb = onB[0] * share.Wa + (n > 1 ? onB[1] * share.Wb : Vec3.Zero) + (n > 2 ? onB[2] * share.Wc : Vec3.Zero);
                    if (settled) return vv > 1e-20;
                }

                (s[n], onA[n], onB[n]) = (w, ra, rb);
                n++;
                int count = n;
                for (int i = 0; i < count; i++) (was[i], wasA[i], wasB[i]) = (s[i], onA[i], onB[i]);
                v = Nearest(s, ref n);
                if (n == 4 || v.LengthSquared < 1e-24)
                {
                    // they overlap; but with all of A − B on one side of the origin (along > 0) they cannot: four corners all but in
                    // one plane took it for inside, and the points found before stand
                    return count > 1 && along > 0 && vv > 1e-20;
                }

                // the corners the simplex kept, with the points of each solid they came from
                for (int k = 0; k < n; k++)
                    for (int i = 0; i < count; i++)
                        if (was[i].X == s[k].X && was[i].Y == s[k].Y && was[i].Z == s[k].Z)
                        {
                            (onA[k], onB[k]) = (wasA[i], wasB[i]);
                            break;
                        }
            }

            // round solids are walked round in ever smaller steps: all of A − B lies past the origin, and these points are near enough
            return beyond > 0 && size > 1e-20;
        }
    }
}
