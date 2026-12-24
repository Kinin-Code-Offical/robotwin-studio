using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [fazla-yon] Which way of a joint the others hold already. A chain leaves out the units that repeat others, and what repeats is a way, not a unit: a four
    /// bar's last pin holds nothing across the linkage's plane, a second hinge on the same two parts nothing about the way both hold. A joint's units lie along the
    /// world's axes, or wherever its rows were laid, and were asked one after the other. In a plane 3 mrad off one of those axes the first of them held next to
    /// nothing (10⁻⁵ of itself, and a millionth is enough to stay), the second held what it should, and the third was then the one left out: its work went to the
    /// first, by a lever of 300. A four bar of 12 cm at 20 rad/s had 2·10⁵ N across its pins, or was thrown to nowhere; upright they carry 60 N.
    /// <para>
    /// So where a unit is found to hold little that is new, its joint's units (up to three: a point's axes, or the rows that turn or shift one way) are asked
    /// together: what the units before them leave of theirs has ways of its own, each with nothing to do with the others, and they are laid along those, the
    /// strongest first. The rows and points stay as they are; only their chain's system is written so.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private sealed partial class JointChain
        {
            public bool Laid;   // whether any of its units are laid along ways of their joint's own
            public int[] WayFrom = Array.Empty<int>(), WayCount = Array.Empty<int>();   // by unit: the first of the units it is laid over (−1: it is its own) and how many they are
            public double[] Way = Array.Empty<double>();   // and its share of each, three a unit
            public bool[] WasLaid = Array.Empty<bool>();   // the first units of joints found so before: asked together at once
            public int AimedFrom;   // whose units' aims were worked out last, and when
            public long AimedTick;
            public Vec3 AimedBy;
        }

        /// <summary>Of itself, how little a unit may add to those before it before its joint's units are asked together.</summary>
        private const double WeakWay = 0.1;

        private static void AsTheyLie(JointChain ch)
        {
            if (!ch.Laid) return;
            ch.Laid = false;
            Array.Fill(ch.WayFrom, -1);
        }

        /// <summary>
        /// Lays the units of the joint that <paramref name="unit"/> is of along its own ways, given what the units before them hold (the shaped factor up to them),
        /// and takes them into that factor, those left out that hold less of themselves than <paramref name="least"/>. The last of them; or −1, nothing done, where
        /// each holds enough as it is, or there is but one.
        /// </summary>
        private int LayWays(JointChain ch, int unit, double least, ref int kept)
        {
            if (ch.Laid && ch.WayFrom[unit] >= 0) return -1;
            int first = unit, last = unit;
            while (first > 0 && last - first < 2 && Beside(ch.Units[first - 1], ch.Units[unit])) first--;
            while (last + 1 < ch.Count && last - first < 2 && Beside(ch.Units[last + 1], ch.Units[unit])) last++;
            int m = last - first + 1;
            if (m < 2) return -1;

            // what the units before them leave of theirs
            int band = ch.Band, w = band + 1, from = Math.Max(0, last - band), wide = first - from;
            var f = ch.Factor;
            Span<double> l = stackalloc double[3 * Math.Max(1, wide)], s = stackalloc double[9], v = stackalloc double[9];
            bool any = false, weak = false;
            for (int q = 0; q < m; q++)
            {
                var lq = l.Slice(q * wide, wide);
                for (int j = from; j < first; j++)
                {
                    if (ch.Dropped[j]) lq[j - from] = 0;
                    else
                    {
                        double k = Coupled(ch, first + q, j, true);
                        lq[j - from] = (j == from ? k : k - BandRows.Dot(ref lq[0], ref f[j * w + band - j + from], j - from)) * f[j * w + band];
                    }
                }

                for (int r = 0; r <= q; r++)
                {
                    double k = Coupled(ch, first + q, first + r, true);
                    s[3 * q + r] = s[3 * r + q] = wide == 0 ? k : k - BandRows.Dot(ref lq[0], ref l[r * wide], wide);
                    if (q != r) continue;
                    any |= s[4 * q] > least * k;
                    weak |= !(Alone(s, q) > WeakWay * k);
                }
            }

            if (!weak) return -1;
            for (int i = first; i < unit; i++)   // (asked one by one so far)
                if (ch.Dropped[i]) ch.Dropped[i] = false;
                else kept--;
            if (any)
            {
                OwnWays(s, v, m);
                if (ch.WayFrom.Length < ch.Count)
                {
                    ch.WayFrom = new int[ch.Units.Length];
                    ch.WayCount = new int[ch.Units.Length];
                    ch.Way = new double[3 * ch.Units.Length];
                    Array.Fill(ch.WayFrom, -1);
                }

                for (int i = 0; i < m; i++)
                {
                    (ch.WayFrom[first + i], ch.WayCount[first + i]) = (first, m);
                    for (int q = 0; q < 3; q++) ch.Way[3 * (first + i) + q] = q < m ? v[3 * q + i] : 0;
                }

                ch.Laid = true;
                LayUnits(ch, first);
            }

            ch.WasLaid[first] = true;
            for (int i = 0; i < m; i++)
            {
                int at = first + i, row = at * w + band - at;
                double k = Coupled(ch, at, at, true), holds = s[4 * i];
                for (int j = Math.Max(0, at - band); j < at; j++) f[row + j] = 0;
                f[row + at] = 1;
                if (ch.Closes[at]) ch.Pivot[at] = holds / k;
                ch.Dropped[at] = !(any && holds > (ch.Closes[at] ? Math.Max(least, ch.Window) : least) * k);
                if (ch.Dropped[at]) continue;
                kept++;
                f[row + at] = 1 / Math.Sqrt(holds);
                for (int j = 0; j < wide; j++)
                {
                    double sum = 0;
                    for (int q = 0; q < m; q++) sum += v[3 * q + i] * l[q * wide + j];
                    f[row + from + j] = sum;
                }
            }

            return last;

            // what the ones before it of its own joint leave of it
            static double Alone(Span<double> s, int q)
            {
                if (q == 0) return s[0];
                double a = s[4] - (s[0] > 0 ? s[1] * s[1] / s[0] : 0);
                if (q == 1) return a;
                double b = s[7] - (s[0] > 0 ? s[1] * s[6] / s[0] : 0);
                return s[8] - (s[0] > 0 ? s[6] * s[6] / s[0] : 0) - (a > 0 ? b * b / a : 0);
            }

            // one joint's, of one kind: a point's axes, or rows that turn, or rows that shift
            bool Beside(int a, int b)
            {
                if (a < 0 || b < 0) return a < 0 && b < 0 && (-a - 1) / 3 == (-b - 1) / 3;
                return _rows[a].Joint == _rows[b].Joint && _rows[a].Angular == _rows[b].Angular;
            }
        }

        /// <summary>The Jacobians of the units laid from <paramref name="first"/> on, from those of the rows and axes they are laid over.</summary>
        private void LayUnits(JointChain ch, int first)
        {
            int m = ch.WayCount[first];
            UnitJac a = ch.Jac[first], b = ch.Jac[first + 1], c = m > 2 ? ch.Jac[first + 2] : default;
            for (int i = first; i < first + m; i++)
            {
                double x = ch.Way[3 * i], y = ch.Way[3 * i + 1], z = ch.Way[3 * i + 2];
                ref var q = ref ch.Jac[i];
                q.LP = a.LP * x + b.LP * y + c.LP * z;
                q.AP = a.AP * x + b.AP * y + c.AP * z;
                q.LC = a.LC * x + b.LC * y + c.LC * z;
                q.AC = a.AC * x + b.AC * y + c.AC * z;
                q.IAP = q.MovesP ? _state[q.P].InvI * q.AP : Vec3.Zero;
                q.IAC = q.MovesC ? _state[q.C].InvI * q.AC : Vec3.Zero;
            }
        }

        /// <summary>A symmetric matrix's own ways (the columns of <paramref name="v"/>), the strongest first: cyclic Jacobi, three a row.</summary>
        private static void OwnWays(Span<double> s, Span<double> v, int m)
        {
            v.Clear();
            for (int i = 0; i < m; i++) v[4 * i] = 1;
            double scale = 0;
            for (int i = 0; i < m; i++) scale = Math.Max(scale, Math.Abs(s[4 * i]));
            for (int sweep = 0; sweep < 32; sweep++)
            {
                double off = 0;
                for (int p = 0; p < m - 1; p++)
                    for (int q = p + 1; q < m; q++)
                    {
                        double b = s[3 * p + q];
                        off = Math.Max(off, Math.Abs(b));
                        if (Math.Abs(b) <= 1e-17 * scale) continue;
                        double theta = (s[4 * q] - s[4 * p]) / (2 * b);
                        double t = (theta < 0 ? -1 : 1) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1)), c = 1 / Math.Sqrt(t * t + 1), d = t * c;
                        for (int k = 0; k < m; k++) (s[3 * k + p], s[3 * k + q]) = (c * s[3 * k + p] - d * s[3 * k + q], d * s[3 * k + p] + c * s[3 * k + q]);
                        for (int k = 0; k < m; k++) (s[3 * p + k], s[3 * q + k]) = (c * s[3 * p + k] - d * s[3 * q + k], d * s[3 * p + k] + c * s[3 * q + k]);
                        for (int k = 0; k < m; k++) (v[3 * k + p], v[3 * k + q]) = (c * v[3 * k + p] - d * v[3 * k + q], d * v[3 * k + p] + c * v[3 * k + q]);
                    }

                if (off <= 1e-16 * scale) break;
            }

            for (int i = 0; i < m - 1; i++)
                for (int j = m - 1; j > i; j--)
                {
                    if (!(s[4 * j] > s[4 * (j - 1)])) continue;
                    (s[4 * j], s[4 * (j - 1)]) = (s[4 * (j - 1)], s[4 * j]);
                    for (int k = 0; k < m; k++) (v[3 * k + j], v[3 * k + j - 1]) = (v[3 * k + j - 1], v[3 * k + j]);
                }
        }

        private static bool Lies(JointChain ch, int i) => ch.Laid && ch.WayFrom[i] >= 0;

        /// <summary>How far off a chain's unit is.</summary>
        private double ErrOf(JointChain ch, int i)
        {
            if (!Lies(ch, i)) return Of(ch.Units[i]);
            double sum = 0;
            for (int q = 0; q < ch.WayCount[i]; q++) sum += ch.Way[3 * i + q] * Of(ch.Units[ch.WayFrom[i] + q]);
            return sum;

            double Of(int u) => u >= 0 ? _rows[u].Err : Component(_points[(-u - 1) / 3].Err, (-u - 1) % 3);
        }

        /// <summary>The way a point's unit pushes its child.</summary>
        private static Vec3 PointWay(JointChain ch, int i)
        {
            if (!Lies(ch, i)) return Axis((-ch.Units[i] - 1) % 3);
            var sum = Vec3.Zero;
            for (int q = 0; q < ch.WayCount[i]; q++) sum += Axis((-ch.Units[ch.WayFrom[i] + q] - 1) % 3) * ch.Way[3 * i + q];
            return sum;
        }

        /// <summary>What a chain's unit carries so far.</summary>
        private double CarriedBy(JointChain ch, int i)
        {
            int u = ch.Units[i];
            if (u < 0) return Joints[_points[(-u - 1) / 3].Joint].PointImpulse.Dot(PointWay(ch, i));
            if (!Lies(ch, i)) return _rows[u].Acc;
            double sum = 0;
            for (int q = 0; q < ch.WayCount[i]; q++) sum += ch.Way[3 * i + q] * _rows[ch.Units[ch.WayFrom[i] + q]].Acc;
            return sum;
        }

        /// <summary>A push along a chain's unit, on its rows' and its joint's account; and on its bodies, unless they have moved by it already.</summary>
        private void PushUnit(JointChain ch, int i, double push, bool moves)
        {
            int u = ch.Units[i];
            if (u < 0)
            {
                ref var pr = ref _points[(-u - 1) / 3];
                var imp = PointWay(ch, i) * push;
                Joints[pr.Joint].PointImpulse += imp;
                if (moves) ApplyJointImpulse(pr.P, pr.C, pr.RP, pr.RC, imp);
                return;
            }

            if (!Lies(ch, i))
            {
                ref var r = ref _rows[u];
                r.Acc += push;
                if (moves) ApplyRow(ref r, push);
                return;
            }

            for (int q = 0; q < ch.WayCount[i]; q++) _rows[ch.Units[ch.WayFrom[i] + q]].Acc += ch.Way[3 * i + q] * push;
            if (!moves) return;
            ref var by = ref ch.Jac[i];
            if (by.MovesP)
            {
                ref var sp = ref _state[by.P];
                sp.V += by.LP * (push * sp.InvMass);
                sp.W += by.IAP * push;
                if (!by.MovesC) FromGround(by.P, by.LP * push, by.AP * push);   // [enerji-momentum]
            }

            if (!by.MovesC) return;
            ref var sc = ref _state[by.C];
            sc.V += by.LC * (push * sc.InvMass);
            sc.W += by.IAC * push;
            if (!by.MovesP) FromGround(by.C, by.LC * push, by.AC * push);
        }

        /// <summary>A laid unit's aim, its joint's worked out once for all of them.</summary>
        private double WayAim(JointChain ch, int i, double h)
        {
            int first = ch.WayFrom[i];
            if (ch.AimedFrom != first || ch.AimedTick != ch.AimTick)
            {
                (ch.AimedFrom, ch.AimedTick) = (first, ch.AimTick);
                ch.AimedBy = new Vec3(UnitAim(ch, ch.Units[first], h), UnitAim(ch, ch.Units[first + 1], h), ch.WayCount[i] > 2 ? UnitAim(ch, ch.Units[first + 2], h) : 0);
            }

            return ch.AimedBy.X * ch.Way[3 * i] + ch.AimedBy.Y * ch.Way[3 * i + 1] + ch.AimedBy.Z * ch.Way[3 * i + 2];
        }
    }
}
