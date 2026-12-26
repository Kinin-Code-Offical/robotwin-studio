using System;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yuk-surtunme] What slides rubs with its load. A contact at the most its friction holds pushes against its slip with a share of what stands on
    /// it: its load's change is its friction's too. Loads worked out with the friction as it was, and the friction then with the loads as they had
    /// become, each round gave back a third to a half of what it took: a car driving off with its wheels slipping, 16 contacts of them, went eight to
    /// eleven rounds a pass for that alone. Here the friction of what slides goes along with the loads as they are solved: one unknown more for each
    /// place that rubs (a tread, a corner), what stands on it. Where it slips to turns little by that, so what is left for the next round is little.
    /// <para>
    /// [yuk-tutus] And what holds holds whatever stands on it. Of four wheels geared together three slip a little as the car drives and one holds: each
    /// change of the loads slid that one, and what then held it again tipped the car and changed the loads. What the holding places push so as to stay
    /// where they are is worked into what the loads give (as the axes that hold are into what the chain does), and goes with them, as long as it is within
    /// what they can hold: one that would pass that is left out, and the loads are worked out again. Only what keeps it from slipping: the ground's rolling
    /// resistance is little, and taken to hold whatever comes it kept a standing cart from pitching at all, and one wheel left its load to the others.
    /// </para>
    /// <para>
    /// Both only while it stands on no new place: where one comes down, the loads come first and what rubs after them, as they always did. (A cart
    /// that stood on two wheels and came down on four was held by those two alone while the loads moved: what they pushed against each other stayed in its gears.)
    /// [sikisik-mentese] Where one lifts, what holds holds on: a part squeezed between two walls with 5 kN, and by that alone held up, left the floor by some
    /// micrometres; with nothing that rubs the walls had no reason to push, let go of it, and it fell or was thrown out.
    /// </para>
    /// <para>
    /// [kayma-geri] And what cannot hold slides against its push. A car that comes to rest in a bend leans two wheels of one shaft against the other two, each near
    /// the most it holds: neither of a pair could hold, both were let go at once, and the four of them went along with what pushed them, 4 mm/s of it, where one that
    /// lets go is all it takes. The friction after the loads held them again, the loads after that let go again: 72 000 times in 10 ms of a car that stopped, half a
    /// second of work. Where one would go with its push, the loads are worked out again with those that cannot hold left as they push, for the friction to settle.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private const int RubRows = RowsOfContact - 1;   // its two of friction, its two of rolling, its spin

        /// <summary>How near the most it can hold a contact pushes to be one that slides (the rounds' mixing leaves it a little short).</summary>
        private const double RubsAt = 1 - 1e-3;

        /// <summary>The least pivot of what the rubs give each other's loads: under it friction would wind the loads up on themselves, and they are left to the rounds.</summary>
        private const double RubsStand = 0.05;

        private sealed partial class JointChain
        {
            public readonly int[] RubAt = new int[MostLoads], RubOf = new int[2 * MostLoads];   // by contact: the place that rubs with its load (−1: none); by place: its contact
            public readonly double[] RubBy = new double[2 * RubRows * MostLoads], RubLoad = new double[MostLoads];   // by place: each row's push for a load of one (as Reckoned); the load it was last pushed with
            public double[] RubAcross = Array.Empty<double>();   // by place and contact: the speed along the contact's normal from what a load of one there gives by its friction
            public double[] RubTakes = Array.Empty<double>(), RubBase = Array.Empty<double>(), RubMatrix = Array.Empty<double>();   // by place: the loads that take that back; and what is left to solve
            public readonly double[] TurnEases = new double[MostLoads], TurnSlip = new double[MostLoads], TurnPush = new double[MostLoads];   // [yon-yuk] by place whose slip may turn: the speed across it for a push of one there; that speed now; the push so far
            public double[] TurnGives = Array.Empty<double>();   // by what rubs or turns, and such a place: the speed across its slip
            public int TurnCount;
            public int RubCount, RubWas;   // (RubWas: how many places RubTakes was worked out for)
            public ulong RubKey;   // (and with which loads; 0: none)
            public bool RubFresh, RubEased;   // (and with the friction as it goes now; and RubMatrix is the factor of RubBase with how easily each slip turns now)
            public readonly int[] HeldRows = new int[2 * MostGrips];   // what holds: its rows (five a contact)
            public readonly double[] HeldPush = new double[2 * MostGrips], HeldStop = new double[2 * MostGrips];   // what they push for the loads' change; and what stopped them before it
            public double[] HeldGives = Array.Empty<double>(), HeldTakes = Array.Empty<double>();   // by contact and held row: the speed along its normal from a push there; what is pushed there for a load of one
            public double[] HeldRubs = Array.Empty<double>();   // by place that rubs: the same for a load of one on it
            public int HeldCount;
            public uint Begun;   // [kayma-basi] what was found not to hold as the loads were solved: it slides from now
            public bool AsPushed;   // [kayma-geri] that went with its push, in this pass: what cannot hold is left as it pushes
            public double[] LoadsWere = Array.Empty<double>();   // and what to go back to: by contact, then the speeds
            public readonly double[] SlideWay = new double[2 * MostGrips];   // and which way it pushed for all it had
            public ulong HeldKey;
        }

        /// <summary>
        /// What holds among a chain's contacts, stopped where it slips; what each load is held back by there. What holds is as it was found last: within the most it can push
        /// (what slides is at it), and still so once stopped; <paramref name="free"/>: the contacts that are not to be taken for it. <paramref name="slides"/>: what cannot slides from now.
        /// </summary>
        private void FindHeld(JointChain ch, int n, int w, uint free, bool slides)
        {
            int count = 0, m = 0;
            ulong key = 0;
            Span<int> set = stackalloc int[2 * MostGrips];
            Span<double> most = stackalloc double[2 * MostGrips], r = stackalloc double[2 * MostGrips], x = stackalloc double[2 * MostGrips];
            if (n <= MostGrips) RowSpeeds(ch);
            for (int t = 0; t < n && n <= MostGrips; t++)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                double load = LoadOn(in c);
                if (!(load > 0) || ((free | ch.Begun) >> t & 1) != 0) continue;
                for (int kind = 0; kind < (c.Drag > 0 ? 2 : 1); kind++)
                {
                    double bound = MostGrip(in c, kind, load);
                    if (!(bound > 0)) continue;
                    var (p1, p2) = Grip(in c, kind);
                    int at = 1 + GripRow(in c, kind);
                    if (Math.Sqrt(p1 * p1 + p2 * p2) >= RubsAt * bound && p1 * ch.LiveSpeed[ch.LiveAt[RowsOfContact * t + at]] + (Paired(in c, kind) ? p2 * ch.LiveSpeed[ch.LiveAt[RowsOfContact * t + at + 1]] : 0) < 0) continue;   // (it slides)
                    most[count] = bound;
                    set[count++] = GripsOfContact * t + kind;
                }
            }

            var rows = ch.HeldRows;
            double alone = 0;
            while (count > 0)
            {
                (m, key, alone) = (0, 0, 0);
                double fastest = 0;
                for (int i = 0; i < count; i++)
                {
                    int t = set[i] / GripsOfContact, kind = set[i] % GripsOfContact;
                    ref var c = ref _contacts[ch.Touch[t]];
                    key |= 1ul << set[i];
                    for (int d = GripRow(in c, kind), end = d + (Paired(in c, kind) ? 2 : 1); d < end; d++)
                    {
                        double by = Reckoned(in c, d);
                        MassOf(ch, t, 1 + d);
                        alone = Math.Max(alone, by * by * ch.TouchAlone[RowsOfContact * t + 1 + d]);
                        r[m] = -by * SpeedOf(ch, t, 1 + d);
                        fastest = Math.Max(fastest, Math.Abs(r[m]));
                        rows[m++] = 5 * t + d;
                    }
                }

                KnowGrips(ch, n, key, rows.AsSpan(0, m));
                Array.Clear(ch.HeldStop, 0, m);
                if (fastest < 1e-4 * SettledSpeed) break;   // (they stand where they are)
                ch.Grips.Solve(key, rows.AsSpan(0, m), default, NothingMoves * alone, r, x);
                int left = 0;
                for (int i = 0, o = 0; i < count; i++)
                {
                    ref var c = ref _contacts[ch.Touch[set[i] / GripsOfContact]];
                    int kind = set[i] % GripsOfContact, wide = Paired(in c, kind) ? 2 : 1;
                    var (p1, p2) = Grip(in c, kind);
                    double n1 = p1 + x[o], n2 = wide > 1 ? p2 + x[o + 1] : 0;
                    o += wide;
                    if (Math.Sqrt(n1 * n1 + n2 * n2) < most[i] * (1 - 1e-12)) (set[left], most[left++]) = (set[i], most[i]);
                    else if (wide > 1 && slides) Slide(ch, set[i] / GripsOfContact, n1, n2, w);
                }

                if (left == count)
                {
                    for (int g = 0; g < m; g++) PushGrip(ch, rows[g], ch.HeldStop[g] = x[g], w);
                    break;
                }

                count = left;
            }

            if (count == 0) (m, key) = (0, 0);
            if (key == ch.HeldKey && ch.LoadsKnown) return;
            (ch.HeldKey, ch.HeldCount) = (key, m);
            ch.Loads.Start(n);
            ch.LoadsKnown = true;
            ch.RubKey = 0;
            if (m == 0) return;
            Grow(ref ch.HeldGives, n * m);
            Grow(ref ch.HeldTakes, n * m);
            for (int g = 0; g < m; g++)
            {
                int l = GripAt(ch, rows[g]);
                var gives = KnowRow(ch, l);
                for (int t = 0; t < n; t++) ch.HeldGives[t * m + g] = ch.LiveBy[l] * gives[t];
            }

            for (int t = 0; t < n; t++)
            {
                for (int g = 0; g < m; g++) r[g] = -ch.HeldGives[t * m + g];

                ch.Grips.Solve(key, rows.AsSpan(0, m), default, NothingMoves * alone, r, ch.HeldTakes.AsSpan(t * m, m));
            }
        }

        /// <summary>[kayma-basi] A contact that cannot hold, needing (<paramref name="p1"/>, <paramref name="p2"/>) for it: it pushes that way with all it has, and slides.</summary>
        private void Slide(JointChain ch, int t, double p1, double p2, int w)
        {
            ref var c = ref _contacts[ch.Touch[t]];
            double by = c.Mu * LoadOn(in c) / Math.Sqrt(p1 * p1 + p2 * p2);
            PushGrip(ch, 5 * t, by * p1 - c.Pt1, w);
            PushGrip(ch, 5 * t + 1, by * p2 - c.Pt2, w);
            ch.Begun |= 1u << t;
        }

        /// <summary>[kayma-geri] Whether one of those that slide from now goes with its push, not against it: it did not have to.</summary>
        private bool GoesWithPush(JointChain ch, int n)
        {
            if (ch.Begun == 0) return false;
            var speeds = RowSpeeds(ch);
            for (int t = 0; t < n; t++)
            {
                if ((ch.Begun >> t & 1) == 0) continue;
                ref var c = ref _contacts[ch.Touch[t]];
                int at = ch.LiveAt[RowsOfContact * t + 1];
                if (c.Pt1 * speeds[at] + c.Pt2 * speeds[at + 1] > SettledSpeed * Math.Sqrt(c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2)) return true;
            }

            return false;
        }

        private const int LoadsNoted = 7;   // a contact's six pushes, and the most it pushed

        private void NoteLoads(JointChain ch, int n, int w)
        {
            Grow(ref ch.LoadsWere, LoadsNoted * n + w);
            var were = ch.LoadsWere;
            for (int t = 0, q = 0; t < n; t++, q += LoadsNoted)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                (were[q], were[q + 1], were[q + 2], were[q + 3], were[q + 4], were[q + 5], were[q + 6]) = (c.Pn, c.Pt1, c.Pt2, c.Pr1, c.Pr2, c.Ps, c.MaxPn);
            }

            Array.Copy(ch.Speed, 0, were, LoadsNoted * n, w);
        }

        private void TakeLoadsBack(JointChain ch, int n, int w)
        {
            var were = ch.LoadsWere;
            for (int t = 0, q = 0; t < n; t++, q += LoadsNoted)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                (c.Pn, c.Pt1, c.Pt2, c.Pr1, c.Pr2, c.Ps, c.MaxPn) = (were[q], were[q + 1], were[q + 2], were[q + 3], were[q + 4], were[q + 5], were[q + 6]);
            }

            Array.Copy(were, LoadsNoted * n, ch.Speed, 0, w);
        }

        /// <summary>One of the grips' rows, pushed by <paramref name="by"/> more (as <see cref="Reckoned"/>).</summary>
        private void PushGrip(JointChain ch, int row, double by, int w)
        {
            if (by == 0) return;
            int t = row / 5, d = row % 5;
            ref var c = ref _contacts[ch.Touch[t]];
            by *= Reckoned(in c, d);
            BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[(RowsOfContact * t + 1 + d) * w], -by, w);
            (d == 0 ? ref c.Pt1 : ref d == 1 ? ref c.Pt2 : ref d == 2 ? ref c.Pr1 : ref d == 3 ? ref c.Pr2 : ref c.Ps) += by;
        }

        /// <summary>What the holding rows push for the loads' change from <paramref name="was"/>. Those of them it takes past what they can hold go into <paramref name="free"/>, and it is true.</summary>
        private bool PastHolding(JointChain ch, int n, Span<double> was, ref uint free)
        {
            int m = ch.HeldCount;
            if (m == 0) return false;
            Array.Clear(ch.HeldPush, 0, m);
            for (int t = 0; t < n; t++)
                if (_contacts[ch.Touch[t]].Pn - was[t] is var more && more != 0) BandRows.Take(ref ch.HeldPush[0], ref ch.HeldTakes[t * m], -more, m);
            for (int s = 0; s < ch.RubCount; s++)
                if (LoadOn(in _contacts[ch.Touch[ch.RubOf[s]]]) - ch.RubLoad[s] is var more && more != 0) BandRows.Take(ref ch.HeldPush[0], ref ch.HeldRubs[s * m], -more, m);
            for (int j = 0; j < ch.TurnCount; j++)
                if (ch.TurnPush[j] != 0) BandRows.Take(ref ch.HeldPush[0], ref ch.HeldRubs[(ch.RubCount + j) * m], -ch.TurnPush[j], m);
            bool past = false;
            for (int g = 0; g < m; g++)
            {
                int t = ch.HeldRows[g] / 5, d = ch.HeldRows[g] % 5;
                ref var c = ref _contacts[ch.Touch[t]];
                double load = LoadOn(in c), p1 = (d == 0 ? c.Pt1 : c.Pt2) + ch.HeldPush[g], p2 = 0, most = c.Drag > 0 && d == 1 ? c.Drag * load : c.Mu * load;
                if (!(c.Drag > 0)) p2 = c.Pt2 + ch.HeldPush[++g];
                if (p1 * p1 + p2 * p2 <= most * most) continue;
                free |= 1u << t;
                past = true;
                if (!(c.Drag > 0)) (ch.SlideWay[2 * t], ch.SlideWay[2 * t + 1]) = (p1, p2);
            }

            return past;
        }

        /// <summary>The places a chain stands on: its contacts that can rub, with more than a millionth of all it carries on them.</summary>
        private uint StandsOn(JointChain ch, int n)
        {
            double all = 0;
            for (int t = 0; t < n; t++) all += _contacts[ch.Touch[t]].Pn;
            uint on = 0;
            for (int t = 0; t < n; t++)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                if (c.Mu > 0 && LoadOn(in c) > 1e-6 * all) on |= 1u << t;
            }

            return on;
        }

        private double LoadOn(in Contact c) => c.TreadCount > 0 ? TreadLoad(in c) : c.Pn;

        /// <summary>The places among a chain's contacts that slide, and what a load on each gives by its friction.</summary>
        private void FindRubs(JointChain ch, int n, int w, bool turn)
        {
            int count = 0;
            bool same = true;   // (the places that rubbed the last time)
            Span<int> at = stackalloc int[n];
            at.Fill(-1);
            int turns = 0;   // [yon-yuk]
            Span<int> of = stackalloc int[n];
            Span<double> ways = stackalloc double[2 * n];
            for (int t = 0; t < n; t++)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                double load = LoadOn(in c);
                if (!(load > 0) || !(c.Mu > 0 || c.Rolling)) continue;
                var by = ch.RubBy.AsSpan(RubRows * count, RubRows);
                by.Clear();
                bool any = false;
                if (c.Drag > 0)
                {
                    any |= Slides(1, c.Pt1, 0, c.Mu * load, false, by);
                    any |= Slides(2, c.Pt2, 0, c.Drag * load, false, by);
                }
                else if (c.Mu > 0) any |= Slides(1, c.Pt1, c.Pt2, c.Mu * load, true, by, (ch.Begun >> t & 1) != 0);
                if (c.Rolling) any |= Slides(3, c.Pr1, c.Pr2, c.Crr * c.RollR * load, true, by);
                if (c.SpinR > 0) any |= Slides(5, c.Ps, 0, c.Mu * load * SpinArm(in c, load), false, by);
                if (!any) continue;
                for (int d = 0; d < RubRows; d++)
                    if (by[d] != 0) by[d] /= load * Reckoned(in c, d);
                same &= ch.RubOf[count] == t;
                (ch.RubOf[count], ch.RubLoad[count], at[t]) = (t, load, count);
                if (turn && c.Mu > 0 && !(c.Drag > 0) && (by[0] != 0 || by[1] != 0))
                {
                    double l = Math.Sqrt(by[0] * by[0] + by[1] * by[1]) * load, d1 = by[0] * load / l, d2 = by[1] * load / l;
                    double s1 = ch.LiveSpeed[ch.LiveAt[RowsOfContact * t + 1]], s2 = ch.LiveSpeed[ch.LiveAt[RowsOfContact * t + 2]];
                    (of[turns], ways[2 * turns], ways[2 * turns + 1]) = (t, -d2, d1);
                    (ch.TurnEases[turns], ch.TurnSlip[turns], ch.TurnPush[turns]) = (Math.Max(0, -(d1 * s1 + d2 * s2)) / l, d1 * s2 - d2 * s1, 0);
                    turns++;
                }

                for (int i = c.TreadFirst; i < c.TreadFirst + c.TreadCount; i++)
                    if (_touchOf[i] == _touchOf[ch.Touch[t]]) at[_touchAt[i]] = count;
                count++;

                bool Slides(int d, double p1, double p2, double most, bool two, Span<double> by, bool begun = false)
                {
                    if (!(most > 0) || !(p1 * p1 + p2 * p2 >= RubsAt * RubsAt * most * most)) return false;
                    double slip = p1 * ch.LiveSpeed[ch.LiveAt[RowsOfContact * t + d]] + (two ? p2 * ch.LiveSpeed[ch.LiveAt[RowsOfContact * t + d + 1]] : 0);
                    if (!(slip < 0) && !begun) return false;   // (it holds, or is about to)
                    by[d - 1] = p1;
                    if (two) by[d] = p2;
                    return true;
                }
            }

            (ch.RubCount, ch.TurnCount) = (count, turns);
            if (count == 0) return;
            for (int j = 0; j < turns; j++)
            {
                var by = ch.RubBy.AsSpan(RubRows * (count + j), RubRows);
                by.Clear();
                (by[0], by[1]) = (ways[2 * j], ways[2 * j + 1]);
                same &= ch.RubOf[count + j] == of[j];
                ch.RubOf[count + j] = of[j];
            }

            count += turns;
            for (int t = 0; t < n; t++)
            {
                same &= ch.RubAt[t] == at[t];
                ch.RubAt[t] = at[t];
            }

            if (!same || ch.RubWas != count) ch.RubKey = 0;
            ch.RubFresh = ch.RubEased = false;
            Grow(ref ch.RubAcross, n * count);
            Array.Clear(ch.RubAcross, 0, n * count);
            for (int s = 0; s < count; s++)
                for (int d = 0; d < RubRows; d++)
                    if (ch.RubBy[RubRows * s + d] is var by && by != 0)
                    {
                        int l = ch.LiveAt[RowsOfContact * ch.RubOf[s] + 1 + d];
                        BandRows.Take(ref ch.RubAcross[s * n], ref KnowRow(ch, l)[0], -by * ch.LiveBy[l], n);
                    }

            int m = ch.HeldCount;
            if (m > 0) HoldRubs(ch, n, count);
            if (turns == 0) return;
            Grow(ref ch.TurnGives, count * turns);
            for (int j = 0; j < turns; j++)
            {
                int l = ch.LiveAt[RowsOfContact * of[j] + 1];
                Span<double> first = KnowRow(ch, l), second = KnowRow(ch, l + 1);   // (its friction's two rows lie next to each other)
                double w1 = ways[2 * j], w2 = ways[2 * j + 1];
                for (int e = 0; e < count; e++)
                {
                    double gives = 0;
                    for (int d = 0, at0 = RowsOfContact * ch.RubOf[e] + 1; d < RubRows; d++)
                        if (ch.RubBy[RubRows * e + d] is var by && by != 0 && ch.LiveAt[at0 + d] is var r) gives += by * ch.LiveBy[r] * (w1 * first[r] + w2 * second[r]);
                    double alone = gives;
                    for (int h = 0; h < m; h++)
                        if (GripAt(ch, ch.HeldRows[h]) is var r) gives += ch.HeldRubs[e * m + h] * ch.LiveBy[r] * (w1 * first[r] + w2 * second[r]);
                    ch.TurnGives[e * turns + j] = gives;
                    if (e == count - turns + j && !(gives > AllButBalanced * alone)) ch.TurnEases[j] = alone / NothingMoves;   // [kilit-sikisma] (what holds keeps it from turning)
                }
            }
        }

        /// <summary>[yuk-tutus] What holds, against what each place gives as it rubs and turns.</summary>
        private void HoldRubs(JointChain ch, int n, int count)
        {
            int m = ch.HeldCount;
            Grow(ref ch.HeldRubs, count * m);
            Span<double> r = stackalloc double[m];
            double alone = 0;
            for (int g = 0; g < m; g++)
            {
                int row = ch.HeldRows[g];
                double by = Reckoned(in _contacts[ch.Touch[row / 5]], row % 5);
                alone = Math.Max(alone, by * by * ch.TouchAlone[RowsOfContact * (row / 5) + 1 + row % 5]);
            }

            for (int s = 0; s < count; s++)
            {
                r.Clear();
                for (int d = 0; d < RubRows; d++)
                    if (ch.RubBy[RubRows * s + d] is var by && by != 0)
                        for (int g = 0; g < m; g++) r[g] -= by * GripGives(ch, 5 * ch.RubOf[s] + d, ch.HeldRows[g]);

                var x = ch.HeldRubs.AsSpan(s * m, m);
                ch.Grips.Solve(ch.HeldKey, ch.HeldRows.AsSpan(0, m), default, NothingMoves * alone, r, x);
                for (int i = 0; i < n; i++) ch.RubAcross[s * n + i] += BandRows.Dot(ref ch.HeldGives[i * m], ref x[0], m);
            }
        }

        /// <summary>
        /// The change <paramref name="x"/> of the loads <paramref name="rows"/>, found with the friction as it is, for the friction that goes with it: with K the loads'
        /// own, C what a load at each place gives by its friction and S which loads stand there, x = K⁻¹·(r − C·S·x), so S·x of (1 + S·K⁻¹·C)·S·x = S·K⁻¹·r. False: that does not stand.
        /// Where the same places rub under the same loads as the last time, its C is taken for this one's: they turn little from round to round, and what is left is worked out again
        /// against this one's (<see cref="SolveLoads"/>), with its own where that does not come to nothing. Only how easily a slip turns is always this one's: a slow one's
        /// speed may double from round to round, and stands on the small matrix's diagonal alone.
        /// </summary>
        private bool WithRubs(JointChain ch, ulong key, Span<int> rows, Span<double> own, double least, Span<double> x, Span<double> turned)
        {
            int m = rows.Length, rubs = ch.RubCount, turns = ch.TurnCount, q = rubs + turns, n = ch.TouchCount;
            bool known = ch.RubKey == key;
            if (!known)
            {
                ch.RubKey = 0;
                ch.RubEased = false;
                Grow(ref ch.RubTakes, q * m);
                Grow(ref ch.RubBase, q * q);
                Grow(ref ch.RubMatrix, q * q);
                Span<double> c = stackalloc double[m];
                Array.Clear(ch.RubBase, 0, q * q);
                for (int s = 0; s < q; s++)
                {
                    var z = ch.RubTakes.AsSpan(s * m, m);
                    for (int i = 0; i < m; i++) c[i] = ch.RubAcross[s * n + rows[i]];
                    ch.Loads.Solve(key, rows, own, least, c, z);
                    for (int i = 0; i < m; i++) if (ch.RubAt[rows[i]] is var at && at >= 0) ch.RubBase[at * q + s] += z[i];
                    for (int j = 0; j < turns; j++)   // (what turns: the speed across its slip)
                    {
                        double gives = ch.TurnGives[s * turns + j];
                        for (int i = 0; i < m; i++) gives -= ch.RubAcross[(rubs + j) * n + rows[i]] * z[i];
                        ch.RubBase[(rubs + j) * q + s] = gives;
                    }

                    if (s < rubs) ch.RubBase[s * q + s] += 1;
                }
            }

            if (!ch.RubEased)
            {
                Array.Copy(ch.RubBase, ch.RubMatrix, q * q);
                for (int j = 0; j < turns; j++) ch.RubMatrix[(rubs + j) * q + rubs + j] += ch.TurnEases[j];
                for (int a = 0; a < q; a++)   // (its factors, in its place: no order is better than another where friction gives back less than it is given)
                {
                    double pivot = ch.RubMatrix[a * q + a];
                    if (!(pivot > RubsStand * (a < rubs ? 1 : ch.TurnEases[a - rubs] + ch.TurnGives[a * turns + a - rubs])))
                    {
                        ch.RubKey = 0;
                        return known && WithRubs(ch, key, rows, own, least, x, turned);   // (as it rubs now, then)
                    }

                    for (int b = a + 1; b < q; b++)
                    {
                        double f = ch.RubMatrix[b * q + a] /= pivot;
                        if (f != 0 && a + 1 < q) BandRows.Take(ref ch.RubMatrix[b * q + a + 1], ref ch.RubMatrix[a * q + a + 1], f, q - a - 1);
                    }
                }

                (ch.RubKey, ch.RubWas, ch.RubEased, ch.RubFresh) = (key, q, true, ch.RubFresh || !known);
            }

            Span<double> stands = stackalloc double[q];
            stands.Clear();
            for (int i = 0; i < m; i++) if (ch.RubAt[rows[i]] is var at && at >= 0) stands[at] += x[i];
            for (int j = 0; j < turns; j++)
            {
                double left = -ch.TurnSlip[j] - ch.TurnEases[j] * ch.TurnPush[j];
                for (int i = 0; i < m; i++) left -= ch.RubAcross[(rubs + j) * n + rows[i]] * x[i];
                stands[rubs + j] = left;
            }

            for (int a = 1; a < q; a++)
                for (int b = 0; b < a; b++) stands[a] -= ch.RubMatrix[a * q + b] * stands[b];
            for (int a = q - 1; a >= 0; a--)
            {
                for (int b = a + 1; b < q; b++) stands[a] -= ch.RubMatrix[a * q + b] * stands[b];
                stands[a] /= ch.RubMatrix[a * q + a];
            }

            double had = 0, asked = 0, stand = 0;
            for (int i = 0; i < m; i++)
            {
                asked = Math.Max(asked, Math.Abs(x[i]));
                stand += _contacts[ch.Touch[rows[i]]].Pn;
            }

            for (int s = 0; s < q; s++)
                if (stands[s] != 0) BandRows.Take(ref x[0], ref ch.RubTakes[s * m], stands[s], m);
            for (int i = 0; i < m; i++) had = Math.Max(had, Math.Abs(x[i]));
            // [kayma-sarmasi] asked for more than the trust allows and more than all it stands under: friction winding the loads up, no load
            if (had > stand && had > asked / RubsStand) return false;
            for (int j = 0; j < turns; j++) turned[j] = stands[rubs + j];
            return true;
        }

        /// <summary>
        /// [yon-ici] How fast what slides goes across the way it is rubbed, the loads just solved: a slip's turn is worked out along a line, and leaves the square of itself. A car
        /// turning on the floor had some 4 µm/s of it left each time, and went another whole round for that, its axes and its grips too; the loads alone, their factors known, take it back.
        /// </summary>
        private double SlipsAside(JointChain ch)
        {
            if (ch.TurnCount == 0) return 0;
            double most = 0;
            var speeds = RowSpeeds(ch);
            for (int j = 0; j < ch.TurnCount; j++)
            {
                int t = ch.RubOf[ch.RubCount + j], at = ch.LiveAt[RowsOfContact * t + 1];
                ref var c = ref _contacts[ch.Touch[t]];
                double by = Math.Sqrt(c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2);
                if (by > 0) most = Math.Max(most, Math.Abs(c.Pt1 * speeds[at + 1] - c.Pt2 * speeds[at]) / by);
            }

            return most;
        }

        private const double TurnsMet = 0.1 * SettledSpeed;
        private const int MostTurns = 3;

        /// <summary>The friction of what slides, with the loads as they are now.</summary>
        private void PushRubs(JointChain ch, int w)
        {
            for (int s = 0; s < ch.RubCount; s++)
            {
                ref var c = ref _contacts[ch.Touch[ch.RubOf[s]]];
                double load = LoadOn(in c), more = load - ch.RubLoad[s];
                if (more == 0) continue;
                ch.RubLoad[s] = load;
                for (int d = 0; d < RubRows; d++) PushGrip(ch, 5 * ch.RubOf[s] + d, ch.RubBy[RubRows * s + d] * more, w);
            }

            for (int j = 0; j < ch.TurnCount; j++)   // [yon-yuk]
            {
                int t = ch.RubOf[ch.RubCount + j];
                ref var c = ref _contacts[ch.Touch[t]];
                double push = ch.TurnPush[j], most = Math.Sqrt(c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2);
                if (push == 0 || !(most > 0)) continue;
                double p1 = c.Pt1 + push * ch.RubBy[RubRows * (ch.RubCount + j)], p2 = c.Pt2 + push * ch.RubBy[RubRows * (ch.RubCount + j) + 1], by = most / Math.Sqrt(p1 * p1 + p2 * p2);
                PushGrip(ch, 5 * t, p1 * by - c.Pt1, w);
                PushGrip(ch, 5 * t + 1, p2 * by - c.Pt2, w);
            }
        }
    }
}
