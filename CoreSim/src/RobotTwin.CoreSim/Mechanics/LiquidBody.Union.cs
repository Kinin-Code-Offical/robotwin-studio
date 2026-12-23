using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-duvar-birlesimi] Which of the walls near a particle there are, when several are: each stands for all that lies past its plane, and what stands in there
    /// itself is no wall of its own. The next board of the same wall, taken as one, pushed and pulled the water along the first, and at a corner wider than
    /// a square one the far wall came and went: still water went round such a tank for ever.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>Whether a wall's plane is its face as far as it goes: the ground's, and a box's.</summary>
        private bool Flat(int b) => b == -2 || _nearShape[b].Kind == ShapeKind.Box && _near[b].Pieces == null;

        /// <summary>
        /// Whether wall b, further from p than wall a, stands out of a within reach. Met at an edge that lies in a (the walls of a corner run on past it) a box is
        /// there with its face, not with the edge: d and n become that face's plane's (the plane through the edge turns as the particle goes by,
        /// and pushes the water round).
        /// </summary>
        private bool StandsOut(int a, double da, Vec3 na, int b, ref double d, ref Vec3 n, Vec3 p, double reach)
        {
            double close = 0.02 * Spacing, facing = na.Dot(n);
            if (a >= 0 && _nearField[a] is { } field)
            {
                // a vessel's own wall has many ways: b is behind it if the way to b goes through it
                var (ax, aq) = _now[a];
                return FirstWall(field, _near[a], _nearShape[a], aq.InverseRotate(p - ax), aq.InverseRotate(n * -1), da, d) >= d - close;
            }

            if (da - d * facing >= close) return true;   // its nearest point is out of a's plane
            if (!Flat(a) || !Flat(b)) return false;
            if (b >= 0)
            {
                var (bx, bq) = _now[b];
                Vec3 half = _nearShape[b].HalfExtents, at = bq.InverseRotate(p - bx), up = bq.InverseRotate(na);
                if (da - up.Dot(at) + Math.Abs(up.X) * half.X + Math.Abs(up.Y) * half.Y + Math.Abs(up.Z) * half.Z < close) return false;   // nowhere out of it
                if (!Face(half, at, up, ref d, out var face)) return false;
                if (face.LengthSquared > 0) n = bq.Rotate(face);
                facing = na.Dot(n);
            }

            double square = 1 - facing * facing;
            return square > 1e-9 && da * da + d * d - 2 * facing * da * d < reach * reach * square;   // where the two planes meet
        }

        /// <summary>
        /// A box met at an edge or a corner: the one of its faces there that comes out of the other wall (up: that wall's normal, in the box's frame) and how far
        /// its plane is; none to change when it is met on a face. False when none comes out.
        /// </summary>
        private static bool Face(Vec3 half, Vec3 at, Vec3 up, ref double d, out Vec3 n)
        {
            n = Vec3.Zero;
            double ox = Math.Abs(at.X) - half.X, oy = Math.Abs(at.Y) - half.Y, oz = Math.Abs(at.Z) - half.Z;
            if ((ox > 0 ? 1 : 0) + (oy > 0 ? 1 : 0) + (oz > 0 ? 1 : 0) < 2) return true;
            double ux = up.X * Math.Sign(at.X), uy = up.Y * Math.Sign(at.Y), uz = up.Z * Math.Sign(at.Z);
            // from its edge a face goes away from where the others there look: it comes out where those look into the wall
            bool x = ox > 0 && (oy <= 0 || uy < 1e-6) && (oz <= 0 || uz < 1e-6), y = oy > 0 && (ox <= 0 || ux < 1e-6) && (oz <= 0 || uz < 1e-6),
                z = oz > 0 && (ox <= 0 || ux < 1e-6) && (oy <= 0 || uy < 1e-6);
            if (x && (y && uy > ux || z && uz > ux)) x = false;
            if (y && (x || z && uz > uy)) y = false;
            if (!x && !y && !z) return false;
            (d, n) = x ? (ox, new Vec3(Math.Sign(at.X), 0, 0)) : y ? (oy, new Vec3(0, Math.Sign(at.Y), 0)) : (oz, new Vec3(0, 0, Math.Sign(at.Z)));
            return true;
        }

        /// <summary>The slots of particle i whose walls stand out of the nearer ones; the others keep theirs for what their contact gives, without pressure.</summary>
        private void KeepStanding(int s0, Vec3 from, Vec3 p)
        {
            for (int s = 0; s < Slots; s++)
            {
                int wb = s0 + s, b = _wb[wb], t = 3 * wb;
                if (b == -1 || _wd[wb] >= _h) continue;
                for (int o = 0; o < Slots; o++)
                {
                    int wa = s0 + o, a = _wb[wa];
                    if (o == s || a == -1 || a == b || _wd[wa] >= _h || _wd[wa] > _wd[wb] || _wd[wa] == _wd[wb] && o > s) continue;
                    Vec3 na = new Vec3(_wn[3 * wa], _wn[3 * wa + 1], _wn[3 * wa + 2]), n = new Vec3(_wn[t], _wn[t + 1], _wn[t + 2]);
                    double d = _wd[wb];
                    bool stands = Flat(a) && Flat(b) ? StandsOut(a, _wd[wa], na, b, ref d, ref n, p, _h) : na.Dot(n) <= 0.5;
                    if (!stands || d >= _h)
                    {
                        _wd[wb] = _h;
                        PlanarSlot(wb);
                        break;
                    }

                    if (d == _wd[wb]) continue;
                    (_wd[wb], _wn[t], _wn[t + 1], _wn[t + 2]) = (Math.Max(d, _touch), n.X, n.Y, n.Z);
                    Stood(wb, b, from, p, Vec3.Zero);
                    PlanarSlot(wb);
                }
            }
        }
    }
}
