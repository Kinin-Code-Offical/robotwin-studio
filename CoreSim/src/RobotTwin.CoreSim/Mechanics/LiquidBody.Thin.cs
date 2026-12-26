using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [ince-aralik] Liquid under what comes down on a floor, once the gap is thinner than a particle. A particle there cannot keep its distance from both faces: the coming one pushed it a
    /// millimetre into the glass, where it had no density and nothing drove it, and it crept along in the glass at a quarter of a metre a second to the block's edge and leapt out on top
    /// of the water there, long after the block had landed. Eight particles were under a block where not one has room. The water really leaves as the gap closes, as fast as its
    /// volume asks: here such a particle stays on the face that stands, and is taken to the gap's edge by that. It is moved, not pushed: what the film does to the block is the bodies' own
    /// (<c>PhysicsScene.Films</c>).
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>How far a caught particle goes out in a substep at the most, and what it goes at the least where the gap has no room left for it (spacings; spacings a second).</summary>
        private const double OutAtMost = 0.5, OutAtLeast = 500;

        /// <summary>
        /// Two bodies see each other this far off at the least (<c>PhysicsScene.Margin</c>, m), and their film begins there. Coarse particles hold them apart until then: taken out
        /// sooner, their water left with nobody paying for it, and a block of 140 mJ gained half a millijoule on its last millimetres.
        /// </summary>
        private const double FilmFrom = 0.002;

        /// <summary>The gap under which a particle in it is taken out of it, and the film carries what it carried (m).</summary>
        public double Squeezed => DivergenceFree ? 0 : Math.Min(2 * _touch, FilmFrom);

        private int[] _caught = Array.Empty<int>();   // by place: which body comes down on it, from 1 (0: none)
        private Vec3[] _over = Array.Empty<Vec3>();   // and the way its face looks
        private (int On, double High)[] _low = Array.Empty<(int, double)>();   // what it stands on (−2 the ground), and how high over it

        /// <summary>Takes a particle out of a gap that closes on it, before its walls are looked for.</summary>
        private void SqueezeOut(PhysicsScene scene, int i, double h)
        {
            _caught[i] = 0;
            int k = 3 * i;
            var p = new Vec3(_p[k], _p[k + 1], _p[k + 2]);
            double wide = Squeezed;
            for (int b = 0; b < _near.Count; b++)
            {
                var body = _near[b];
                if (body.IsStatic) continue;
                var (bx, bq) = _now[b];
                var le = bq.InverseRotate(p - bx);
                Vec3 lo = _nearLo[b], hi = _nearHi[b];
                if (le.X < lo.X - wide || le.Y < lo.Y - wide || le.Z < lo.Z - wide || le.X > hi.X + wide || le.Y > hi.Y + wide || le.Z > hi.Z + wide) continue;
                // the face it stands on: the nearest one that looks at this body over a gap (by the wall of a cup that is made of plates, its own wall is nearer than the table)
                int on = -1;
                double off = 1.5 * _touch, gap = 0;
                Vec3 n = Vec3.UnitZ, under = default;
                if (scene.GroundEnabled)
                {
                    var gn = scene.GroundNormal(p.X, p.Y);
                    double d = (p.Z - scene.GroundHeight(p.X, p.Y)) * gn.Z;
                    if (d < off && GapOver(b, p - gn * d, gn, out double wideIs, out var face) && wideIs < wide) (on, off, n, gap, under) = (-2, d, gn, wideIs, face);
                }

                for (int o = 0; o < _near.Count; o++)
                {
                    if (o == b || !_near[o].IsStatic && o < b) continue;
                    if (FaceOf(o, p, off, out double d, out var no) && GapOver(b, p - no * d, no, out double wideIs, out var face) && wideIs < wide) (on, off, n, gap, under) = (o, d, no, wideIs, face);
                }

                if (on == -1 || Behind(b, new Vec3(_x[k], _x[k + 1], _x[k + 2]), n)) continue;
                var foot = p - n * off;
                (_caught[i], _over[i], _low[i]) = (b + 1, under, (on, _touch));
                if (FaceOf(b, foot + n * _touch, wide, out _, out var top) && top.Dot(n) > 0)
                {
                    // Where a particle stands over a face there is the far side of a thin body already: the water under a cup with a bottom of 1.4 mm stood in the honey in the cup, and was thrown out
                    // of it at 60 m/s. Under such a body it stands in the middle of the gap.
                    double high = 0.5 * gap, falls = (p - new Vec3(_x[k], _x[k + 1], _x[k + 2])).Dot(n);
                    Push(i, falls < 0 ? on : b, n * -falls);
                    Move(k, n * (high - off + falls));
                    _low[i] = (on, high);
                }

                // how wide it was a substep ago
                Vec3 m = foot + n * gap, was = _start[b].X + _start[b].Q.Rotate(bq.InverseRotate(m - bx));
                double closes = (was - m).Dot(n);
                if (on >= 0)
                {
                    var (ox, oq) = _now[on];
                    closes -= (_start[on].X + _start[on].Q.Rotate(oq.InverseRotate(foot - ox)) - foot).Dot(n);
                }

                double least = 0.05 * _touch, now = Math.Max(least, gap), grows = closes > 0 ? Math.Log(Math.Max(least, Math.Min(wide, gap + closes)) / now) : 0;
                Vec3 u = under.AnyPerpendicular().Normalized();
                if (_nearShape[b].Kind == ShapeKind.Box)
                {
                    // along the block's own sides
                    Vec3 x = bq.Rotate(Vec3.UnitX), y = bq.Rotate(Vec3.UnitY);
                    u = Math.Abs(x.Dot(n)) < 0.7 ? x : y;
                }

                u = (u - n * u.Dot(n)).Normalized();
                var v = n.Cross(u);
                Across(b, on, foot, n, u, out double offU, out double halfU);
                Across(b, on, foot, n, v, out double offV, out double halfV);
                if (double.IsInfinity(halfU) && double.IsInfinity(halfV)) break;
                // Reynolds' film in an even gap: the shorter way takes the more of it, by the square of the lengths
                double wu = 1 / (halfU * halfU), wv = 1 / (halfV * halfV), all = wu + wv;
                Vec3 goes = u * (offU * wu / all) + v * (offV * wv / all);
                double go = goes.Length, far = go * grows;
                if (gap < 0.5 * _touch) far = Math.Max(far, OutAtLeast * Spacing * h);
                far = Math.Min(far, OutAtMost * Spacing);
                if (go < 1e-3 * Spacing) goes = halfU <= halfV ? u : v;
                goes = goes.Normalized();
                // No water comes into a gap that has no room for it: what drives it in stops here. (Left with its speed it was put out and driven in again at every step, 2 m/s on the spot.)
                double inwards = (p - new Vec3(_x[k], _x[k + 1], _x[k + 2])).Dot(goes);
                if (inwards < 0)
                {
                    Push(i, on, goes * -inwards);
                }

                Move(k, goes * far);
                break;
            }
        }

        /// <summary>A push of a body (−2 the ground) on a particle.</summary>
        private void Push(int i, int from, Vec3 push)
        {
            int k = 3 * i;
            _p[k] += push.X;
            _p[k + 1] += push.Y;
            _p[k + 2] += push.Z;
            if (from >= 0)
            {
                Spill(i, from, push);
                return;
            }

            _gstop[k] += push.X;
            _gstop[k + 1] += push.Y;
            _gstop[k + 2] += push.Z;
        }

        /// <summary>A particle moved without a push: it gets no speed by it.</summary>
        private void Move(int k, Vec3 by)
        {
            _p[k] += by.X;
            _p[k + 1] += by.Y;
            _p[k + 2] += by.Z;
            _corr[k] += by.X;
            _corr[k + 1] += by.Y;
            _corr[k + 2] += by.Z;
        }

        /// <summary>
        /// Whether a particle was on the far side of a body, not between it and the face that looks along <paramref name="n"/>. (The oil in a cup whose bottom is 0.8 mm thick lies a
        /// particle's reach from the table: taken for oil between the two, it pushed the cup along the table.) One that was in the body had been caught before.
        /// </summary>
        private bool Behind(int b, Vec3 x, Vec3 n)
        {
            var (at, turned) = _start[b];
            return _near[b].SignedDistanceSolid(_nearShape[b], turned.InverseRotate(x - at), 2 * Squeezed, out double d, out var side) && d >= 0 && turned.Rotate(side).Dot(n) > 0;
        }

        /// <summary>A body's face within a distance of a point.</summary>
        private bool FaceOf(int b, Vec3 p, double within, out double d, out Vec3 n)
        {
            var (x, q) = _now[b];
            var local = q.InverseRotate(p - x);
            (d, n) = (0, Vec3.UnitZ);
            Vec3 lo = _nearLo[b], hi = _nearHi[b];
            if (local.X < lo.X - within || local.Y < lo.Y - within || local.Z < lo.Z - within || local.X > hi.X + within || local.Y > hi.Y + within || local.Z > hi.Z + within) return false;
            if (!_near[b].SignedDistanceSolid(_nearShape[b], local, within, out d, out var ln) || d >= within) return false;
            n = q.Rotate(ln);
            return true;
        }

        /// <summary>How far over a point of the one face the other is, looked for along its normal; only where the two look at each other.</summary>
        private bool GapOver(int b, Vec3 foot, Vec3 n, out double gap, out Vec3 normal)
        {
            double back = 0.5 * _touch;
            var (x, q) = _now[b];
            gap = 0;
            if (!_near[b].RaycastSolid(_nearShape[b], q.InverseRotate(foot - n * back - x), q.InverseRotate(n), 2 * _touch + back, out double t, out normal)) return false;
            normal = q.Rotate(normal);
            gap = Math.Max(0, t - back);
            return normal.Dot(n) < -0.9;
        }

        /// <summary>
        /// How far along one way of a gap a point is from its middle, and half of how long the gap is that way: where a wall shuts it at one end the water goes to the other, and
        /// the middle is at the wall. Infinite where both are shut.
        /// </summary>
        private void Across(int b, int on, Vec3 foot, Vec3 n, Vec3 way, out double off, out double half)
        {
            double ahead = Goes(way, out bool open), behind = Goes(way * -1, out bool openBehind);
            if (!open && !openBehind) (off, half) = (0, double.PositiveInfinity);
            else if (!open) (off, half) = (-ahead, ahead + behind);
            else if (!openBehind) (off, half) = (behind, ahead + behind);
            else (off, half) = (0.5 * (behind - ahead), 0.5 * (ahead + behind));
            half = Math.Max(half, 0.25 * Spacing);

            double Goes(Vec3 way, out bool open)
            {
                double inside = 0, outside = Spacing;
                while (outside < 64 * Spacing && In(outside)) (inside, outside) = (outside, 2 * outside);
                for (int k = 0; k < 5 && outside - inside > 0.1 * Spacing; k++)
                {
                    double mid = 0.5 * (inside + outside);
                    if (In(mid)) inside = mid;
                    else outside = mid;
                }

                open = true;
                var stands = foot + way * (outside + _touch) + n * _touch;
                for (int o = 0; o < _near.Count && open; o++) open = !FaceOf(o, stands, 0.8 * _touch, out _, out _);
                return outside;

                bool In(double at) => GapOver(b, foot + way * at, n, out double gap, out _) && gap < Squeezed;
            }
        }
    }
}
