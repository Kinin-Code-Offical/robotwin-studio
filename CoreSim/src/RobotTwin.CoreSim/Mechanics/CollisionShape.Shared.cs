using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class CollisionShape
    {
        /// <summary>
        /// [ince-dilim] The convex pieces a hollow part was cut into, each told which of its faces are only cuts: another piece lies on
        /// the whole of them. Taken for surfaces, the way out of a tube's thin slice was through its side into the next slice, and what
        /// was pressed on the tube by more than half a slice's width stayed in it; a part sliding over a plate with holes met the cuts'
        /// edges as it crossed them.
        /// </summary>
        internal static CollisionShape[] WithShared(CollisionShape[] pieces)
        {
            int n = pieces.Length;
            var faces = new Vec3[n][][];
            for (int i = 0; i < n; i++)
            {
                var s = pieces[i];
                if (s.Planes.Length < 4) continue;
                faces[i] = new Vec3[s.Planes.Length][];
                for (int f = 0; f < s.Planes.Length; f++) faces[i][f] = s.Corners(f);
            }

            for (int i = 0; i < n; i++)
            {
                if (faces[i] == null) continue;
                var a = pieces[i];
                double tol = 1e-5 * Math.Max(1e-6, a.LocalRadius) + 1e-8;
                bool[]? shared = null;
                for (int f = 0; f < a.Planes.Length; f++)
                {
                    if (faces[i][f].Length < 3) continue;
                    double area = Area(faces[i][f], a.Planes[f].Normal), covered = 0;
                    if (!(area > 1e-14)) continue;
                    for (int j = 0; j < n && covered < 0.99 * area; j++)
                    {
                        if (j == i || faces[j] == null) continue;
                        var b = pieces[j];
                        if ((a.LocalCentre - b.LocalCentre).Length > a.LocalRadius + b.LocalRadius + tol) continue;
                        for (int g = 0; g < b.Planes.Length; g++)
                            if (a.Planes[f].Normal.Dot(b.Planes[g].Normal) < -1 + 1e-8 && Math.Abs(a.Planes[f].Offset + b.Planes[g].Offset) < tol && faces[j][g].Length >= 3)
                                covered += Common(faces[i][f], faces[j][g], a.Planes[f].Normal);
                    }

                    if (covered < 0.99 * area) continue;
                    (shared ??= new bool[a.Planes.Length])[f] = true;
                }

                if (shared == null) continue;
                a.Shared = shared;
                a._core = null;
            }

            return pieces;
        }

        /// <summary>
        /// [ince-dilim] Whether a contact at a point of this piece (its own frame), its way out along <paramref name="outward"/>, is the next
        /// piece's: the point is past a cut, or on one and the way out leads past it. On a flat face cut in two the cut's edge is no edge, in a hollow
        /// it is the bottom of a fold, and on a ridge each piece answers for its own side of it. A roller going over a plate with holes
        /// met the cuts ahead of it as edges: it hopped 0.15 mm and turned aside.
        /// </summary>
        internal bool PastCut(Vec3 point, Vec3 outward)
        {
            if (Shared.Length == 0) return false;
            double tol = 2e-6 + 1e-5 * LocalRadius;
            for (int f = 0; f < Shared.Length; f++)
            {
                if (!Shared[f]) continue;
                double past = Planes[f].Distance(point);
                if (past > tol || past > -tol && Planes[f].Normal.Dot(outward) > 1e-6) return true;
            }

            return false;
        }

        /// <summary>A face's corners in order round its normal.</summary>
        private Vec3[] Corners(int f)
        {
            var normal = Planes[f].Normal;
            double tol = 1e-5 * Math.Max(1e-6, LocalRadius) + 1e-9;
            var on = new List<Vec3>();
            var middle = Vec3.Zero;
            foreach (var v in Verts)
                if (Math.Abs(Planes[f].Distance(v)) < tol)
                {
                    on.Add(v);
                    middle += v;
                }

            if (on.Count < 3) return on.ToArray();
            middle /= on.Count;
            var u = normal.Cross(Math.Abs(normal.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY).Normalized();
            var w = normal.Cross(u);
            on.Sort((p, q) => Math.Atan2((p - middle).Dot(w), (p - middle).Dot(u)).CompareTo(Math.Atan2((q - middle).Dot(w), (q - middle).Dot(u))));
            return on.ToArray();
        }

        private static double Area(IReadOnlyList<Vec3> p, Vec3 normal)
        {
            var sum = Vec3.Zero;
            for (int i = 1; i + 1 < p.Count; i++) sum += (p[i] - p[0]).Cross(p[i + 1] - p[0]);
            return 0.5 * Math.Abs(sum.Dot(normal));
        }

        /// <summary>The area two convex faces of one plane have in common.</summary>
        private static double Common(Vec3[] a, Vec3[] b, Vec3 normal)
        {
            var poly = new List<Vec3>(a);
            var middle = Vec3.Zero;
            foreach (var v in b) middle += v;
            middle /= b.Length;
            for (int s = 0; s < b.Length && poly.Count >= 3; s++)
            {
                var side = (b[(s + 1) % b.Length] - b[s]).Cross(normal);
                if (side.Length < 1e-12) continue;
                if (side.Dot(middle - b[s]) > 0) side = -side;   // outwards
                var next = new List<Vec3>(poly.Count + 1);
                for (int i = 0; i < poly.Count; i++)
                {
                    var p = poly[i];
                    var q = poly[(i + 1) % poly.Count];
                    double fp = side.Dot(p - b[s]), fq = side.Dot(q - b[s]);
                    if (fp <= 0) next.Add(p);
                    if (fp <= 0 != fq <= 0) next.Add(p + (q - p) * (fp / (fp - fq)));
                }

                poly = next;
            }

            return poly.Count < 3 ? 0 : Area(poly, normal);
        }
    }
}
