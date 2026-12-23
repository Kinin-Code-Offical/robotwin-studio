using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [ic-cekisme] Two bodies that rest on each other at points whose normals differ (a box on rough ground) can push against each other
    /// between those points: forces along the line from one to the other that cancel out. Each point is pushed out of its own depth along
    /// its own normal, a rigid body can follow that only by such a pair, and nothing takes it back, as it moves nothing; carried on by
    /// the warm start it grew with every substep as far as friction let it. On mud, which holds a light part by hundreds of times its
    /// weight, a 0.25 kg box pushed with 3 N at each corner at half a millisecond's substep and with 102 N at a tenth. The motion
    /// was right; the forces on the part, its stress and its breaking were not. A rubber block across two plates that lean a little
    /// pushed each aside with all the friction there was, 96 % of what it carried. What the points a body stands on carry against each
    /// other is taken away at the end of each substep: what is left is the least that holds the body as it is held.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>Whether forces that only strain a resting pair against itself are taken away.</summary>
        public bool EaseSelfStress { get; set; } = true;

        /// <summary>Contacts at more than this from each other's normals grip (a groove, a ring on a pin): what they squeeze with is theirs.</summary>
        private static readonly double EaseSpread = Math.Cos(20 * Math.PI / 180);

        /// <summary>A point that slides faster than this rubs by its load, not by what it holds (m/s).</summary>
        private const double EaseSlip = 1e-3;

        private int[] _easeFirst = Array.Empty<int>(), _easeNext = Array.Empty<int>();

        private bool Immovable(int body) => body < 0 || (Bodies[body].IsStatic && !Bodies[body].IsKinematic);

        private void EaseContacts()
        {
            if (!EaseSelfStress || _contactCount < 2) return;
            // what a body has on everything that cannot move is one support, however many bodies that is; two that move are a pair
            int count = Bodies.Count;
            if (_easeFirst.Length < count) _easeFirst = new int[2 * count];
            if (_easeNext.Length < _contactCount) _easeNext = new int[2 * _contactCount];
            Array.Fill(_easeFirst, -1, 0, count);
            for (int i = _contactCount - 1; i >= 0; i--)
            {
                ref var c = ref _contacts[i];
                bool still = Immovable(c.B);
                if (!still && !Immovable(c.A)) continue;
                int body = still ? c.A : c.B;
                if (body < 0 || Bodies[body].IsStatic) continue;
                _easeNext[i] = _easeFirst[body];
                _easeFirst[body] = i;
            }

            Span<int> at = stackalloc int[MostFacePoints];
            for (int b = 0; b < count; b++)
            {
                int n = 0;
                for (int i = _easeFirst[b]; i >= 0 && n <= MostFacePoints; i = _easeNext[i])
                    if (n++ < MostFacePoints) at[n - 1] = i;
                if (n >= 2 && n <= MostFacePoints) Ease(at.Slice(0, n), b);
            }

            for (int i = 0, n; i < _contactCount; i += n)
            {
                ref var first = ref _contacts[i];
                for (n = 1; i + n < _contactCount; n++)
                    if (_contacts[i + n].A != first.A || _contacts[i + n].B != first.B) break;
                if (n < 2 || n > MostFacePoints || Immovable(first.A) || Immovable(first.B)) continue;
                for (int q = 0; q < n; q++) at[q] = i + q;
                Ease(at.Slice(0, n), first.A);
            }
        }

        /// <summary>Takes away what the points at which a body stands on one support carry against each other.</summary>
        private void Ease(Span<int> at, int body)
        {
            // on one plane no point is pushed out against another, and points that face apart grip; the points that press
            // (one about to touch carries nothing and takes nothing)
            int n = 0;
            bool turned = false;
            Vec3 up = Vec3.Zero;
            for (int q = 0; q < at.Length; q++)
            {
                ref var c = ref _contacts[at[q]];
                if (!(c.Pn > 0)) continue;
                if (c.TreadCount > 0 || c.Film > 0 || c.Drag > 0 || !(c.Mu > 0)) return;
                var normal = c.A == body ? c.N : -c.N;
                if (n == 0) up = normal;
                double along = normal.Dot(up);
                if (along < EaseSpread) return;
                turned |= along < 1 - 1e-9;
                at[n++] = at[q];
            }

            if (n < 2 || !turned) return;

            // what each carries on the body, and what of it only strains it
            Span<Vec3> force = stackalloc Vec3[n], strain = stackalloc Vec3[n], arm = stackalloc Vec3[n];
            bool any = false;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[at[q]];
                if (c.Pt1 != 0 || c.Pt2 != 0)
                {
                    any = true;
                    var dv = FrictionVelocity(in c);
                    if ((dv - c.N * dv.Dot(c.N)).LengthSquared > EaseSlip * EaseSlip) return;
                }

                double side = c.A == body ? 1 : -1;
                force[q] = (c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2) * side;
                arm[q] = (c.A == body ? c.RA : c.RB) + c.In;
            }

            if (!any) return;
            if (n == 2)
            {
                var line = arm[1] - arm[0];
                double l2 = line.LengthSquared;
                if (l2 < 1e-12) return;
                strain[0] = line * ((force[0] - force[1]).Dot(line) / (2 * l2));
                strain[1] = -strain[0];
            }
            else if (!StrainInPlane(arm, up, force, strain)) return;

            // as much of it as leaves every point pressing and within its friction
            double share = 1;
            for (int pass = 0; pass < 8; pass++)
            {
                bool holds = true;
                for (int q = 0; q < n && holds; q++)
                {
                    ref var c = ref _contacts[at[q]];
                    var left = (force[q] - strain[q] * share) * (c.A == body ? 1 : -1);
                    double pn = left.Dot(c.N), t1 = left.Dot(c.T1), t2 = left.Dot(c.T2);
                    holds = pn >= 0 && t1 * t1 + t2 * t2 <= c.Mu * c.Mu * pn * pn * (1 + 1e-9);
                }

                if (holds) break;
                share = pass == 7 ? 0 : share / 2;
            }

            if (share == 0) return;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[at[q]];
                var left = (force[q] - strain[q] * share) * (c.A == body ? 1 : -1);
                c.Pn = Math.Max(0, left.Dot(c.N));
                c.Pt1 = left.Dot(c.T1);
                c.Pt2 = left.Dot(c.T2);
            }
        }

        /// <summary>
        /// The part of three or more points' forces that cancels out in the plane the points lie in: what is left of them there once the
        /// push and the turn they give together are shared out the least way (p = u + ω×x, the fit by least squares).
        /// </summary>
        private static bool StrainInPlane(ReadOnlySpan<Vec3> arm, Vec3 up, ReadOnlySpan<Vec3> force, Span<Vec3> strain)
        {
            int n = arm.Length;
            var middle = Vec3.Zero;
            for (int q = 0; q < n; q++) middle += arm[q] / n;
            var u = up.AnyPerpendicular().Normalized();
            var v = up.Cross(u);
            // the plane through the points, as they lie over the one square to the first point's normal: h = a·x + b·y
            double xx = 0, xy = 0, yy = 0, xh = 0, yh = 0;
            for (int q = 0; q < n; q++)
            {
                var d = arm[q] - middle;
                double x = d.Dot(u), y = d.Dot(v), h = d.Dot(up);
                xx += x * x;
                xy += x * y;
                yy += y * y;
                xh += x * h;
                yh += y * h;
            }

            double det = xx * yy - xy * xy;
            if (det > 1e-9 * (xx + yy) * (xx + yy))
            {
                up = (up - u * ((xh * yy - yh * xy) / det) - v * ((yh * xx - xh * xy) / det)).Normalized();
                u = (u - up * u.Dot(up)).Normalized();
                v = up.Cross(u);
            }

            double gx = 0, gy = 0, turn = 0, spread = 0;
            for (int q = 0; q < n; q++)
            {
                gx += force[q].Dot(u) / n;
                gy += force[q].Dot(v) / n;
            }

            for (int q = 0; q < n; q++)
            {
                var d = arm[q] - middle;
                double x = d.Dot(u), y = d.Dot(v);
                turn += x * (force[q].Dot(v) - gy) - y * (force[q].Dot(u) - gx);
                spread += x * x + y * y;
            }

            if (spread < 1e-12) return false;
            turn /= spread;
            for (int q = 0; q < n; q++)
            {
                var d = arm[q] - middle;
                double x = d.Dot(u), y = d.Dot(v);
                strain[q] = u * (force[q].Dot(u) - gx + turn * y) + v * (force[q].Dot(v) - gy - turn * x);
            }

            return true;
        }
    }
}
