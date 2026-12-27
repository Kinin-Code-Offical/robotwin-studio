using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [tepe-kenar] A cylinder's flat end against a face that covers only part of it: where the face's edges cross its rim (and
    /// where two ends' rims cross) the overlap has corners that are neither the rim's six points nor the face's own corners. A box
    /// set a little aside on an upright cylinder stood on one or two points without them, sank a twentieth of a millimetre on one
    /// side and crept 1.8 mm in four seconds with nothing pushing it.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private void RimCrossings(int i, int k, CollisionShape si, Vec3 xi, Quat qi, CollisionShape sk, Vec3 xk, Quat qk, Vec3 dir, double margin,
            in ContactProperties props, double h, bool flip, int featureBase)
        {
            var axis = qi.Rotate(Vec3.UnitZ);
            if (sk.Kind == ShapeKind.Cylinder)
            {
                // (from middle to middle is no face's normal when one stands aside on the other: the other's end is)
                if (flip) return;
                var theirAxis = qk.Rotate(Vec3.UnitZ);
                dir = theirAxis.Dot(xk - xi) > 0 ? theirAxis : -theirAxis;
            }

            double along = axis.Dot(dir);
            if (Math.Abs(along) < 0.98) return;   // not its end (a lean past 11 degrees stands on a point)
            var (endZ, radius) = si.EndOf(!(along < 0));
            if (along < 0) axis = -axis;
            var end = xi + axis * Math.Abs(endZ);
            var pair = props;
            var normal = -dir;   // of the other's face, towards the cylinder
            int first = Narrow.Count;
            while (first > 0 && Narrow.Contacts[first - 1].A == (flip ? k : i) && Narrow.Contacts[first - 1].B == (flip ? i : k)) first--;

            void Add(Vec3 p, double offset, int feature)
            {
                var at = p - axis * axis.Dot(p - end);   // on the end's own plane
                double sep = normal.Dot(at) - offset;
                if (sep >= margin || Narrow.Count - first >= MostFaceContacts) return;
                for (int q = first; q < Narrow.Count; q++)
                {
                    ref var c = ref Narrow.Contacts[q];
                    if ((_state[c.SA].X + c.RA - at).LengthSquared < 4e-4 * radius * radius) return;
                }

                if (flip) AddContact(k, i, at, -normal, sep, featureBase + 16 + feature, pair, 0, h, onB: true);
                else AddContact(i, k, at, normal, sep, featureBase + 16 + feature, pair, 0, h);
            }

            if (sk.Kind == ShapeKind.Cylinder)
            {
                // two ends: their rims cross at two points, the same from either side
                var (theirZ, theirR) = sk.EndOf(!(qk.Rotate(Vec3.UnitZ).Dot(dir) > 0));
                var theirs = xk - dir * Math.Abs(theirZ);
                var between = theirs - end;
                between -= axis * axis.Dot(between);
                double d = between.Length;
                if (d < 1e-6 || d >= radius + theirR || d <= Math.Abs(radius - theirR)) return;
                between /= d;
                double a = (d * d + radius * radius - theirR * theirR) / (2 * d), b = Math.Sqrt(Math.Max(0, radius * radius - a * a));
                var across = axis.Cross(between);
                double level = normal.Dot(theirs), beside = radius + theirR - d;
                for (int s = 0; s < 2; s++)
                {
                    var p = end + between * a + across * (s == 0 ? b : -b);
                    // [yan-yana] ends that meet are less far into each other than their sides: two rollers beside each other, their ends past one
                    // another by 5 mm and their sides touching, were told apart by nine tenths of their length, and thrown 5 mm along it
                    if (level - normal.Dot(p) > beside) continue;
                    Add(p, level, s);
                }

                return;
            }

            if (sk.Planes.Length == 0 || sk.Kind == ShapeKind.Mesh || sk.Verts.Length > 4 * MostFaceCorners) return;
            Span<Vec3> outline = stackalloc Vec3[MostFaceCorners];
            var corners = Narrow.RimCorners;
            if (corners.Length < sk.Verts.Length) corners = Narrow.RimCorners = new Vec3[2 * sk.Verts.Length];
            double face = double.NegativeInfinity;
            for (int c = 0; c < sk.Verts.Length; c++)
            {
                corners[c] = xk + qk.Rotate(sk.Verts[c]);
                face = Math.Max(face, normal.Dot(corners[c]));
            }

            int sides = Outline(corners, sk.Verts.Length, normal, face, outline);   // [kose-sirasi]
            if (sides < 3) return;
            for (int e = 0; e < sides; e++)
            {
                var from = outline[e];
                var to = outline[(e + 1) % sides];
                var u = from - end;
                var v = to - from;
                u -= axis * axis.Dot(u);
                v -= axis * axis.Dot(v);
                double vv = v.LengthSquared, uv = u.Dot(v), root = uv * uv - vv * (u.LengthSquared - radius * radius);
                if (vv < 1e-16 || root <= 0) continue;
                root = Math.Sqrt(root);
                for (int s = 0; s < 2; s++)
                {
                    double t = (-uv + (s == 0 ? -root : root)) / vv;
                    if (t > 0 && t < 1) Add(from + (to - from) * t, face, 2 + 2 * e + s);
                }
            }
        }
    }
}
