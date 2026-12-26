using System;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [eksen] All that acts along one joint's axis is one question: its drive, its friction, its spring and its two stops share one
    /// speed, and each says what it pushes with at that speed: a spring or a servo by a straight line, friction up to its bound against
    /// the motion, a stop as much as it takes and only one way. Together they push less the faster the axis goes, so there is one speed
    /// at which what they push is what it takes to get there, and it is found at once. One after the other each took back what the one
    /// before had pushed: a drive leaning on a stop, a rotor behind a gear held by its brake.
    /// <para>
    /// A chain's axes are solved together, each with what a push on it turns the others by (the inverse of the chain's inertia in its
    /// joints' coordinates, from the chain's own factor): a sweep over them finds which of their rows give and which hold, a Cholesky
    /// solve of those that do the rest.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>The rows along one axis: the first (the others by <see cref="_axisNext"/>), and the chain that is solved with (−1: none, on its own).</summary>
        private struct JointAxis
        {
            public int First, Count, Chain, Place, Coupling;   // (Coupling: its row and one more; First is then −1)
        }

        /// <summary>What a row pushes with at an axis speed x: (At − x)/Gamma between Lo and Hi; with no Gamma, Hi below At, Lo above it, and any of them at it.</summary>
        private struct AxisLaw
        {
            public double At, Gamma, Lo, Hi, Push, Step;
        }

        private const int MostLaws = 8, MostAxes = 32, MostAxisRounds = 40;

        private JointAxis[] _axes = new JointAxis[8];
        private int _axisCount, _rowAxes;   // (those of rows; the couplings' after them)
        private int[] _axisOfRow = Array.Empty<int>(), _axisNext = Array.Empty<int>();
        private double[] _axisSide = Array.Empty<double>();   // by row: along its axis (1) or against it (−1)

        private sealed partial class JointChain
        {
            public int[] Axes = Array.Empty<int>();
            public int AxisCount;
            public double[] Turns = Array.Empty<double>();   // by axis: what a push on it gives the bodies (6 a body)
            public double[] Couple = Array.Empty<double>();   // and the axes
            public double[] Yield = Array.Empty<double>(), YieldL = Array.Empty<double>();   // how the axes give under a push on a body, and the factor of those that give
            public double[] GivenAxes = Array.Empty<double>();   // what the pushes on its bodies asked of its axes since they last took it
        }

        /// <summary>The substep's axes, once the chains are known.</summary>
        private void BuildAxes()
        {
            _axisCount = 0;
            Grow(ref _axisOfRow, _rowCount);
            Grow(ref _axisNext, _rowCount);
            Grow(ref _axisSide, _rowCount);
            for (int i = 0; i < _rowCount; i++)
            {
                _axisOfRow[i] = _axisNext[i] = -1;
                ref var r = ref _rows[i];
                if (r.Type == RowType.Equality || _flexBlockCount > 0 && _flexBlockOfRow[i] >= 0) continue;
                for (int a = _axisCount - 1; a >= 0 && r.Joint >= 0; a--)
                {
                    ref var ax = ref _axes[a];
                    ref var f = ref _rows[ax.First];
                    if (f.Joint != r.Joint) break;
                    double side = Same(in f, in r);
                    if (side == 0 || ax.Count == MostLaws) continue;
                    int at = ax.First;
                    while (_axisNext[at] >= 0) at = _axisNext[at];
                    _axisNext[at] = i;
                    _axisOfRow[i] = a;
                    _axisSide[i] = side;
                    ax.Count++;
                    break;
                }

                if (_axisOfRow[i] >= 0) continue;
                if (_axisCount == _axes.Length) Array.Resize(ref _axes, 2 * _axes.Length);
                _axes[_axisCount] = new JointAxis { First = i, Count = 1, Chain = -1 };
                _axisOfRow[i] = _axisCount++;
                _axisSide[i] = 1;
            }

            _rowAxes = _axisCount;

            static double Same(in Row f, in Row r)
            {
                if (f.P != r.P || f.C != r.C || f.PointPlus1 != r.PointPlus1) return 0;
                return Is(f.LC, r.LC, 1) && Is(f.AC, r.AC, 1) && Is(f.LP, r.LP, 1) && Is(f.AP, r.AP, 1) ? 1
                    : Is(f.LC, r.LC, -1) && Is(f.AC, r.AC, -1) && Is(f.LP, r.LP, -1) && Is(f.AP, r.AP, -1) ? -1 : 0;

                static bool Is(Vec3 a, Vec3 b, double by) => a.X == by * b.X && a.Y == by * b.Y && a.Z == by * b.Z;
            }
        }

        /// <summary>A row's law on its axis in this pass.</summary>
        private AxisLaw LawOf(int row, bool useBias, double biasRate, double invH)
        {
            ref var r = ref _rows[row];
            double side = _axisSide[row], at, gamma = 0, lo = r.Lo, hi = r.Hi;
            switch (r.Type)
            {
                case RowType.Limit:
                    // [machines] an end stop does not give: what is past it is pushed back out at full strength; [lastik-dayama] or it is a spring
                    (lo, hi) = (0, double.PositiveInfinity);
                    at = r.Gamma > 0 ? -r.BiasCoef * r.Err : -(r.Err > 0 ? r.Err * invH : useBias ? biasRate * r.Err : 0);
                    gamma = r.Gamma;
                    break;
                case RowType.Motor:
                    at = r.Target;
                    if (r.Firm)   // [dayama-sinirsiz]
                    {
                        double back = useBias ? biasRate : 0;
                        at = Math.Max(-StopLeaves(r.Err, invH, back), Math.Min(StopLeaves(r.BiasCoef, invH, back), at));
                    }

                    break;
                default:
                    at = r.Target - r.BiasCoef * r.Err;
                    gamma = r.Gamma;
                    break;
            }

            return side > 0 ? new AxisLaw { At = at, Gamma = gamma, Lo = lo, Hi = hi, Push = r.Acc }
                : new AxisLaw { At = -at, Gamma = gamma, Lo = -hi, Hi = -lo, Push = -r.Acc };
        }

        private static double PushAt(in AxisLaw l, double x, int side)
        {
            if (l.Gamma > 0) return Math.Max(l.Lo, Math.Min(l.Hi, (l.At - x) / l.Gamma));
            return x < l.At || x == l.At && side < 0 ? l.Hi : l.Lo;
        }

        /// <summary>
        /// The speed an axis comes to: now at <paramref name="x"/> under <paramref name="total"/> in all, a push of one turning it by
        /// <paramref name="k"/>. What each row then pushes with goes into its law.
        /// </summary>
        private static double SettleAxis(Span<AxisLaw> laws, double x, double total, double k)
        {
            double low = double.NegativeInfinity, high = double.PositiveInfinity, held = double.NaN;
            for (int i = 0; i < laws.Length && double.IsNaN(held); i++)
            {
                ref var l = ref laws[i];
                Try(l.Gamma > 0 ? l.At - l.Gamma * l.Hi : l.At, laws);
                if (l.Gamma > 0) Try(l.At - l.Gamma * l.Lo, laws);
            }

            void Try(double p, Span<AxisLaw> of)
            {
                if (!(p > low) || !(p < high) || double.IsInfinity(p) || !double.IsNaN(held)) return;
                double takes = total + (p - x) / k, below = 0, above = 0;
                foreach (ref var l in of)
                {
                    below += PushAt(in l, p, -1);
                    above += PushAt(in l, p, 1);
                }

                if (above > takes) low = p;
                else if (below < takes) high = p;
                else held = p;
            }

            double to;
            if (!double.IsNaN(held))
            {
                to = held;
                double left = total + (to - x) / k;
                foreach (ref var l in laws)
                {
                    if (l.Gamma <= 0 && l.At == to) continue;
                    l.Push = PushAt(in l, to, 1);
                    left -= l.Push;
                }

                foreach (ref var l in laws)
                {
                    if (l.Gamma > 0 || l.At != to) continue;
                    l.Push = Math.Max(l.Lo, Math.Min(l.Hi, left));
                    left -= l.Push;
                }

                return to;
            }

            // between two of the places where a row begins or ends to give: all straight lines
            double mid = double.IsInfinity(low) ? double.IsInfinity(high) ? x : high - 1 - Math.Abs(high) : double.IsInfinity(high) ? low + 1 + Math.Abs(low) : 0.5 * (low + high);
            double fixedPart = 0, slope = 0;
            foreach (ref var l in laws)
            {
                if (l.Gamma > 0 && (l.At - mid) / l.Gamma is var p && p > l.Lo && p < l.Hi)
                {
                    fixedPart += l.At / l.Gamma;
                    slope += 1 / l.Gamma;
                }
                else fixedPart += PushAt(in l, mid, 1);
            }

            to = Math.Max(low, Math.Min(high, (fixedPart - total + x / k) / (slope + 1 / k)));
            // [durdurucu-berabere] what does not give pushes the same all along the stretch: asked at its end, where rounding may put the speed to the bit, it answered for the far
            // side of it, and a slide that rubbed as it lay on its stop was held there by a push without end
            foreach (ref var l in laws) l.Push = PushAt(in l, l.Gamma > 0 ? to : mid, 1);
            return to;
        }

        /// <summary>How an axis gives at the speed its laws were settled at: 0 held or straight (<paramref name="slope"/> infinite: held), or not at all (0).</summary>
        private static void Gives(ReadOnlySpan<AxisLaw> laws, out double slope, out double at)
        {
            double sum = 0, to = 0;
            slope = 0;
            at = 0;
            foreach (ref readonly var l in laws)
            {
                if (!(l.Push > l.Lo && l.Push < l.Hi))
                {
                    to += l.Push;
                    continue;
                }

                if (l.Gamma <= 0)
                {
                    (slope, at) = (double.PositiveInfinity, l.At);
                    return;
                }

                sum += 1 / l.Gamma;
                to += l.At / l.Gamma;
            }

            if (sum <= 0) return;
            (slope, at) = (sum, to / sum);   // pushes (at − x)·slope in all
        }

        private double AxisSpeed(in Row r)
        {
            ref var sc = ref _state[r.C];
            double x = r.LC.Dot(sc.V) + r.AC.Dot(sc.W);
            if (r.P < 0) return x;
            ref var sp = ref _state[r.P];
            return x + r.LP.Dot(sp.V) + r.AP.Dot(sp.W);
        }

        /// <summary>
        /// Of the way to what the laws that give or hold on an axis are to push with (its speed then <paramref name="x"/>, the axis pushed by
        /// <paramref name="push"/> more), how much they can go before one comes to its bound; what each is to change by goes into its law.
        /// </summary>
        private static double Reach(Span<AxisLaw> laws, double x, double push, bool held)
        {
            double far = 1;
            foreach (ref var l in laws)
            {
                l.Step = 0;
                if (!(l.Push > l.Lo && l.Push < l.Hi) || held && l.Gamma > 0) continue;
                l.Step = held ? push : (l.At - x) / l.Gamma - l.Push;
                if (l.Push + l.Step > l.Hi) far = Math.Min(far, (l.Hi - l.Push) / l.Step);
                else if (l.Push + l.Step < l.Lo) far = Math.Min(far, (l.Lo - l.Push) / l.Step);
                if (held) push = 0;
            }

            return far;
        }

        /// <summary>That much of it done: what the axis is pushed by more. What came to its bound is at it, to the bit.</summary>
        private static double Go(Span<AxisLaw> laws, double far)
        {
            double sum = 0;
            foreach (ref var l in laws)
            {
                if (l.Step == 0) continue;
                double next = l.Push + far * l.Step, near = 1e-14 * Math.Abs(l.Step);
                if (next >= l.Hi - near) next = l.Hi;
                else if (next <= l.Lo + near) next = l.Lo;
                sum += next - l.Push;
                l.Push = next;
            }

            return sum;
        }

        /// <summary>An axis no chain holds.</summary>
        private void SolveAxis(int axis, bool useBias, double biasRate, double invH)
        {
            ref var ax = ref _axes[axis];
            ref var first = ref _rows[ax.First];
            if (!(first.Mass > 0))
            {
                // [tutulu-eksen] between two parts that do not move: a rotor behind it still meets a shaft that stands
                for (int i = ax.First; i >= 0; i = _axisNext[i])
                    if (LawOf(i, useBias, biasRate, invH) is { Gamma: > 0 } gives) _rows[i].Acc = _axisSide[i] * PushAt(in gives, AxisSpeed(in first), 1);
                return;
            }

            Span<AxisLaw> laws = stackalloc AxisLaw[ax.Count];
            double total = 0;
            for (int i = ax.First, n = 0; i >= 0; i = _axisNext[i], n++)
            {
                laws[n] = LawOf(i, useBias, biasRate, invH);
                total += laws[n].Push;
            }

            SettleAxis(laws, AxisSpeed(in first), total, 1 / first.Mass);
            double push = -total;
            for (int i = ax.First, n = 0; i >= 0; i = _axisNext[i], n++)
            {
                push += laws[n].Push;
                _rows[i].Acc = _axisSide[i] * laws[n].Push;
            }

            if (push != 0) PushRow(ref first, push);
        }

        [ThreadStatic] private static double[]? _axisWork;

        /// <summary>A chain's axes together, after the chain's own turn.</summary>
        private void SolveAxes(JointChain ch, double[] speed, bool useBias, double biasRate, double invH)
        {
            int n = ch.AxisCount;
            if (n == 0) return;
            var work = _axisWork ??= new double[MostAxes * (MostAxes + 6)];
            Span<AxisLaw> laws = stackalloc AxisLaw[MostLaws * n];
            Span<double> x = work.AsSpan(0, n), total = work.AsSpan(MostAxes, n), start = work.AsSpan(2 * MostAxes, n), rhs = work.AsSpan(3 * MostAxes, n), over = work.AsSpan(4 * MostAxes, n), to = work.AsSpan(5 * MostAxes, n);
            var l = work.AsSpan(6 * MostAxes);
            Span<int> given = stackalloc int[n];
            for (int a = 0; a < n; a++)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                total[a] = 0;
                for (int i = ax.First, q = a * MostLaws; i >= 0; i = _axisNext[i], q++)
                {
                    laws[q] = LawOf(i, useBias, biasRate, invH);
                    total[a] += laws[q].Push;
                }

                if (ax.Coupling > 0) total[a] = LawsOfCoupling(ax.Coupling - 1, laws.Slice(a * MostLaws, ax.Count), useBias, biasRate);
                start[a] = total[a];
                x[a] = ch.AxisFree[a] + AlongAxis(ch, a, ref speed[0]);
            }

            for (int round = 0; round < MostAxisRounds; round++)
            {
                ch.AxisRoundsDone++;
                double most = 0;
                for (int a = 0; a < n; a++)
                {
                    var of = laws.Slice(a * MostLaws, _axes[ch.Axes[a]].Count);
                    double k = ch.Couple[a * n + a], push = -total[a];
                    bool stuck = ch.AxisStuck[a];
                    if (stuck && round > 0) continue;
                    SettleAxis(of, x[a], total[a], k);
                    if (stuck)
                    {
                        // [tutulu-eksen] what gives (a motor's rotor behind a jammed shaft) pushes by the speed the axis has: taken to turn by the
                        // push, the rotor ran up behind it as if it were free, and a stalled motor drew a fifth of its current
                        foreach (ref var law in of)
                            if (law.Gamma > 0) law.Push = PushAt(in law, x[a], 1);
                        k = 0;
                    }

                    foreach (ref var law in of) push += law.Push;
                    total[a] += push;
                    // [eksen-yuvarlama] against what adds up to its speed, not the speed alone: gears that hold each other by pushes a thousand times
                    // what they turn by never came nearer than those pushes' own rounding, and went all forty rounds of it at every pass
                    if (Math.Abs(push * k) is var more && more > most * (1 + Math.Abs(x[a])))
                    {
                        double of1 = 1 + Math.Abs(x[a]);
                        for (int b = 0; b < n; b++) of1 += Math.Abs(ch.Couple[a * n + b] * total[b]);
                        most = Math.Max(most, more / of1);
                    }

                    for (int b = 0; b < n; b++)
                        if (b != a || !stuck) x[b] += ch.Couple[a * n + b] * push;
                }

                if (n == 1 || !(most > 1e-13)) break;
                // those that give or hold, all at once, as far as the first of them comes to its bound; then the others, to the end
                for (bool more = true; more;)
                {
                    int m = 0;
                    for (int q = 0; q < n; q++)
                    {
                        int a = q + ch.RowAxes < n ? q + ch.RowAxes : q + ch.RowAxes - n;   // (the gears first: what holds whatever comes)
                        if (ch.AxisStuck[a]) continue;
                        Gives(laws.Slice(a * MostLaws, _axes[ch.Axes[a]].Count), out double slope, out double at);
                        if (slope <= 0) continue;
                        given[m] = a;
                        over[m++] = double.IsInfinity(slope) ? 0 : 1 / slope;
                        to[a] = at;
                    }

                    m = FactorAxes(ch, given, over, l, m);
                    if (m == 0) break;
                    for (int i = 0; i < m; i++) rhs[i] = to[given[i]] - x[given[i]] - total[given[i]] * over[i];
                    for (int i = 0; i < m; i++)
                    {
                        double s = rhs[i];
                        for (int j = 0; j < i; j++) s -= l[i * m + j] * rhs[j];
                        rhs[i] = s * l[i * m + i];
                    }

                    for (int i = m - 1; i >= 0; i--)
                    {
                        double s = rhs[i];
                        for (int j = i + 1; j < m; j++) s -= l[j * m + i] * rhs[j];
                        rhs[i] = s * l[i * m + i];
                    }

                    double far = 1;
                    for (int i = 0; i < m; i++)
                    {
                        double goes = x[given[i]];
                        for (int j = 0; j < m; j++) goes += ch.Couple[given[j] * n + given[i]] * rhs[j];
                        far = Math.Min(far, Reach(laws.Slice(given[i] * MostLaws, _axes[ch.Axes[given[i]]].Count), goes, rhs[i], over[i] == 0));
                    }

                    for (int i = 0; i < m; i++)
                    {
                        double push = Go(laws.Slice(given[i] * MostLaws, _axes[ch.Axes[given[i]]].Count), far);
                        total[given[i]] += push;
                        for (int b = 0; b < n; b++) x[b] += ch.Couple[given[i] * n + b] * push;
                    }

                    more = far < 1;
                }
            }

            int span = 6 * ch.BodyCount;
            for (int a = 0; a < n; a++)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                double push = -start[a];
                for (int i = ax.First, q = a * MostLaws; i >= 0; i = _axisNext[i], q++)
                {
                    push += laws[q].Push;
                    _rows[i].Acc = _axisSide[i] * laws[q].Push;
                }

                if (ax.Coupling > 0) push = KeepCoupling(ax.Coupling - 1, laws.Slice(a * MostLaws, ax.Count));
                if (push == 0) continue;
                GiveAxis(ch, a, push);
                BandRows.Take(ref speed[0], ref ch.Turns[a * span], -push, span);
            }
        }

        /// <summary>A push along an axis into what its chain's bodies were given (and from the ground, where it leans on that).</summary>
        private void GiveAxis(JointChain ch, int axis, double push)
        {
            ch.Owes = true;
            for (int e = 0, q = MostMembers * axis; e < MostMembers; e++, q++)
            {
                int at = ch.AxisBody[q];
                if (at < 0) continue;
                ref var j = ref ch.AxisJac[6 * q];
                var l = new Vec3(j, Unsafe.Add(ref j, 1), Unsafe.Add(ref j, 2));
                var a = new Vec3(Unsafe.Add(ref j, 3), Unsafe.Add(ref j, 4), Unsafe.Add(ref j, 5));
                ch.GivenP[at / 6] += l * push;
                ch.GivenL[at / 6] += a * push;
                if (ch.AxisFixed[axis]) FromGround(ch.Bodies[at / 6], l * push, a * push);   // [enerji-momentum]
            }
        }

        /// <summary>
        /// The lower factor of the axes' couplings among the first <paramref name="m"/> of <paramref name="of"/>, each with what it gives itself; its
        /// diagonal inverted. An axis that the ones before it hold already goes to the end of them and is not counted: a cart's motor, four
        /// stiff axles and the four gears between them hold it twice over, and taken for a system with no answer they were all left out of it.
        /// </summary>
        private static int FactorAxes(JointChain ch, Span<int> of, Span<double> own, Span<double> l, int m)
        {
            int n = ch.AxisCount;
            for (bool whole = false; !whole;)
            {
                whole = true;
                for (int i = 0; i < m && whole; i++)
                    for (int j = 0; j <= i; j++)
                    {
                        double s = ch.Couple[of[i] * n + of[j]] + (i == j ? own[i] : 0), all = s;
                        for (int q = 0; q < j; q++) s -= l[i * m + q] * l[j * m + q];
                        if (i != j) l[i * m + j] = s * l[j * m + j];
                        else if (s > 1e-10 * all) l[i * m + i] = 1 / Math.Sqrt(s);
                        else
                        {
                            (int axis, double gives) = (of[i], own[i]);
                            m--;
                            for (int q = i; q < m; q++) (of[q], own[q]) = (of[q + 1], own[q + 1]);
                            (of[m], own[m]) = (axis, gives);
                            whole = false;
                        }
                    }
            }

            return m;
        }
    }
}
