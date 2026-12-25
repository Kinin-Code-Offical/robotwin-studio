using System;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class MeshBvh
    {
        /// <summary>
        /// [ic-ice] How many times a closed mesh goes round a place, counted on the line through it along <paramref name="way"/>: ahead of the place
        /// the faces it leaves by less those it enters by. False where the line does not tell: over its whole length the two must come out even, which
        /// they do not when it slips through a seam between two faces, and no face may lie nearer along it than <paramref name="near"/>.
        /// <paramref name="without"/> is the face the place lies on (−1: on none), left out of the count but not of that check.
        /// </summary>
        internal bool Winding(Vec3 at, Vec3 way, int without, double near, out int ahead)
        {
            ahead = 0;
            if (_nodes == 0) return false;
            int behind = 0, own = 0;
            double ix = 1 / way.X, iy = 1 / way.Y, iz = 1 / way.Z;
            Span<int> stack = stackalloc int[2 * _depth + 4];
            int sp = 0;
            stack[sp++] = 0;
            while (sp > 0)
            {
                int node = stack[--sp];
                if (!OnLine(node, at, ix, iy, iz)) continue;
                if (_left[node] >= 0)
                {
                    stack[sp++] = _right[node];
                    stack[sp++] = _left[node];
                    continue;
                }

                int end = _start[node] + _count[node];
                for (int i = _start[node]; i < end; i++)
                {
                    int k = 9 * i;
                    var e1 = new Vec3(_tri[k + 3], _tri[k + 4], _tri[k + 5]);
                    var e2 = new Vec3(_tri[k + 6], _tri[k + 7], _tri[k + 8]);
                    double facing = e1.Cross(e2).Dot(way);   // (positive: the line leaves by this face)
                    if (facing == 0) continue;
                    if (_triId[i] == without)
                    {
                        own = Math.Sign(facing);
                        continue;
                    }

                    var s = at - new Vec3(_tri[k], _tri[k + 1], _tri[k + 2]);
                    var q = s.Cross(way);
                    double u = -q.Dot(e2) / facing, v = q.Dot(e1) / facing;
                    if (u < 0 || v < 0 || u + v > 1) continue;
                    double t = -s.Dot(e1.Cross(e2)) / facing;
                    if (Math.Abs(t) < near) return false;
                    if (t > 0) ahead += Math.Sign(facing);
                    else behind += Math.Sign(facing);
                }
            }

            return ahead + behind + own == 0;
        }

        private bool OnLine(int node, Vec3 o, double ix, double iy, double iz)
        {
            int b = 6 * node;
            double t1 = (_box[b] - o.X) * ix, t2 = (_box[b + 3] - o.X) * ix;
            double from = Math.Min(t1, t2), to = Math.Max(t1, t2);
            t1 = (_box[b + 1] - o.Y) * iy;
            t2 = (_box[b + 4] - o.Y) * iy;
            from = Math.Max(from, Math.Min(t1, t2));
            to = Math.Min(to, Math.Max(t1, t2));
            t1 = (_box[b + 2] - o.Z) * iz;
            t2 = (_box[b + 5] - o.Z) * iz;
            from = Math.Max(from, Math.Min(t1, t2));
            to = Math.Min(to, Math.Max(t1, t2));
            return !(from > to + 1e-12 * (Math.Abs(from) + Math.Abs(to)));   // (a flat box is as thick as its rounding; what cannot be told is looked into)
        }

        /// <summary>[ic-ice] The triangles, by their own numbers, that the way from <paramref name="a"/> to <paramref name="b"/> goes through or touches: <paramref name="met"/> for each.</summary>
        internal void Through(Vec3 a, Vec3 b, ref int[] room, Action<int> met)
        {
            var d = b - a;
            double len = d.Length;
            if (len < 1e-300) return;
            d /= len;
            int count = Within(new Vec3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)), new Vec3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)), ref room);
            for (int n = 0; n < count; n++)
                if (Intersect(room[n], a, d, len * (1 + 1e-12), false, out _, out _, out _)) met(_triId[room[n]]);
        }
    }
}
