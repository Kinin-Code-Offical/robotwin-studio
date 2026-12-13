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

        private static bool Convex(CollisionShape s) => s.Kind == ShapeKind.Sphere || s.Kind == ShapeKind.Cylinder || s.Kind == ShapeKind.Box || s.Kind == ShapeKind.ConvexHull;

        private void NearestContact(int a, int b, CollisionShape sa, CollisionShape sb, int first, double h)
        {
            if (!Convex(sa) || !Convex(sb) || sa.Kind == ShapeKind.Box && sb.Kind == ShapeKind.Box || sa.Kind == ShapeKind.Sphere && sb.Kind == ShapeKind.Sphere) return;
            var nw = Narrow;
            double margin = Margin(a, b, h);
            var A = Bodies[a];
            var B = Bodies[b];
            double gap;
            Vec3 n;
            if (NearestPoints(sa, A.Position, A.Orientation, sb, B.Position, B.Orientation, out var pa, out var pb) && (pa - pb).Length > 1e-7)
            {
                gap = (pa - pb).Length;
                n = (pa - pb) / gap;
            }
            else
            {
                double skin = sa.Skin + sb.Skin;
                if (!(skin > 0) || !NearestPoints(sa.Core, A.Position, A.Orientation, sb.Core, B.Position, B.Orientation, out pa, out pb)) return;
                double between = (pa - pb).Length;
                if (!(between > 1e-7)) return;
                n = (pa - pb) / between;
                gap = between - skin;
                pa -= n * sa.Skin;
            }

            if (gap >= margin) return;
            // (a hull's distance outside its edges is told by its faces' planes, so a contact may claim less of a gap than there is)
            for (int c = first; c < nw.Count; c++)
                if (nw.Contacts[c].Sep < gap + 1e-4 && nw.Contacts[c].N.Dot(n) > NearestFacing) return;
            AddContact(a, b, pa, n, gap, (1 << 13) + 1, PairOf(A.MaterialIndex, B.MaterialIndex), 0, h);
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
