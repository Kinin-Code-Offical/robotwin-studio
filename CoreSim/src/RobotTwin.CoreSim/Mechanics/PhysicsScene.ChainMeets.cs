using System;
using System.Runtime.CompilerServices;
#if NET7_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [satir-satir] How fast each row of a chain's contacts goes for a push along each other. The loads, what holds and what rubs are each solved together,
    /// and each asked it pair by pair, as it came to need one: some three hundred pairs an answer for a driving car, at the price of ten sums each. Here a
    /// row's push gives the speed along all of them at once, four rows at a time, for what six pairs had cost. The rows lie as they are used: every contact's
    /// normal first, then what each rubs, rolls and spins with, those of one pair of bodies in a run.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private sealed partial class JointChain
        {
            public int[] LiveAt = Array.Empty<int>(), LiveRow = Array.Empty<int>();   // by row (six a contact): its place among those that push anything (−1: it never does); by place: its row
            public int LiveCount, LiveWide, RunCount;   // (LiveWide: with room for a last four)
            public int[] Run = Array.Empty<int>();   // by run: its first row, the one after its last, where its two bodies' speeds stand (−1: it moves nothing)
            public double[] LiveLines = Array.Empty<double>();   // by line (six on either body) and row
            public double[] Meets = Array.Empty<double>();   // by row pushed and row
            public double[] LiveBy = Array.Empty<double>(), LiveSpeed = Array.Empty<double>();   // by place: as Reckoned; the speed along it, when last asked (RowSpeeds)
            public bool[] Met = Array.Empty<bool>();   // by row pushed: worked out
            public double[] Moved = Array.Empty<double>();   // what a push of one on each of its bodies' six gives them all, their own share with the joints' and the axes that hold; and those axes (Width)
            public bool MovedKnown, AllMet;   // (AllMet: every row has been worked out for the answer as it is; one that turned since, Met has)
            public double[] FourGive = Array.Empty<double>();   // (what the rows a last four has too many give)
        }

        /// <summary>The places of a chain's rows, its contacts known.</summary>
        private void LayLiveRows(JointChain ch)
        {
            int n = ch.TouchCount, count = 0;
            ch.LiveCount = ch.RunCount = 0;
            Grow(ref ch.LiveAt, RowsOfContact * n);
            Array.Fill(ch.LiveAt, -1, 0, RowsOfContact * n);
            if (n > MostLoads) return;
            Grow(ref ch.Run, 8 * n);
            Grow(ref ch.LiveRow, RowsOfContact * n);
            for (int t = 0; t < n; t++) Place(t, 0);
            for (int t = 0; t < n; t++)
                for (int d = 1; d < RowsOfContact; d++)
                    if (Pushes(in _contacts[ch.Touch[t]], d)) Place(t, d);

            ch.LiveCount = count;
            ch.LiveWide = (count + 6) & ~3;
            Grow(ref ch.LiveLines, 12 * ch.LiveWide);
            Grow(ref ch.Meets, count * ch.LiveWide);
            Grow(ref ch.LiveBy, count);
            Grow(ref ch.LiveSpeed, ch.LiveWide);
            Grow(ref ch.Met, count);
            ch.AllMet = false;
            for (int at = 0; at < count; at++)
            {
                int row = ch.LiveRow[at], d = row % RowsOfContact;
                ch.LiveBy[at] = d == 0 ? 1 : Reckoned(in _contacts[ch.Touch[row / RowsOfContact]], d - 1);
            }

            void Place(int t, int d)
            {
                int a = ch.TouchBody[2 * t], b = ch.TouchBody[2 * t + 1], r = 4 * ch.RunCount - 4;
                if (r < 0 || ch.Run[r + 2] != a || ch.Run[r + 3] != b)
                {
                    r += 4;
                    ch.RunCount++;
                    (ch.Run[r], ch.Run[r + 2], ch.Run[r + 3]) = (count, a, b);
                }

                ch.LiveRow[count] = RowsOfContact * t + d;
                ch.LiveAt[RowsOfContact * t + d] = count++;
                ch.Run[r + 1] = count;
            }
        }

        /// <summary>Whether a contact's row ever pushes: its normal; its friction, its rolling, its spin where it has them.</summary>
        private static bool Pushes(in Contact c, int d) => d == 0 || (d < 3 ? c.Mu > 0 : d < 5 ? c.Rolling : c.SpinR > 0 || c.Nearer > 0);

        /// <summary>A row's lines, as <see cref="Lines"/> has just worked them out.</summary>
        private static void LayLine(JointChain ch, int row)
        {
            int at = ch.LiveAt[row];
            if (at < 0) return;
            for (int q = 0, j = 12 * row; q < 12; q++, j++) ch.LiveLines[q * ch.LiveWide + at] = ch.TouchJac[j];
        }

        /// <summary>A row goes another way now.</summary>
        private static void RowTurned(JointChain ch, int row)
        {
            ch.TouchMass[row] = 0;
            LayLine(ch, row);
            int at = ch.LiveAt[row], t = row / RowsOfContact;
            if (at < 0) return;
            ch.Met[at] = false;
            for (int l = 0; l < ch.LiveCount; l++)   // (what the others give it)
                if (ch.AllMet && ch.Met[l]) ch.Meets[l * ch.LiveWide + at] = Across(ch.TouchJac, 12 * row, ch.TouchBody[2 * t], ch.TouchBody[2 * t + 1], ref ch.TouchGives[ch.LiveRow[l] * ch.Width]);
            ch.Grips.Forget();
            ch.Eased.Forget();   // [bayat-kolay] (by lines a face no longer had, what its corners pushed against each other was let go into its parts: twice as much each round)
        }

        /// <summary>The speed along each row for its chain's bodies' speeds.</summary>
        private static void Along(JointChain ch, ref double speeds, ref double to)
        {
            int wide = ch.LiveWide;
            ref double lines = ref ch.LiveLines[0];
            for (int k = 0; k < ch.RunCount; k++)
            {
                int from = ch.Run[4 * k], end = ch.Run[4 * k + 1], a = ch.Run[4 * k + 2], b = ch.Run[4 * k + 3];
#if NET7_0_OR_GREATER
                for (int r = from; r < end; r += 4)
                {
                    var s = Vector256<double>.Zero;
                    if (a >= 0)
                        for (int q = 0; q < 6; q++) s += Vector256.Create(Unsafe.Add(ref speeds, a + q)) * Vector256.LoadUnsafe(ref lines, (nuint)(q * wide + r));
                    if (b >= 0)
                        for (int q = 0; q < 6; q++) s += Vector256.Create(Unsafe.Add(ref speeds, b + q)) * Vector256.LoadUnsafe(ref lines, (nuint)((q + 6) * wide + r));
                    s.StoreUnsafe(ref to, (nuint)r);   // (past its run's end: the next one's, that comes after it)
                }
#else
                for (int r = from; r < end; r++)
                {
                    double s = 0;
                    if (a >= 0)
                        for (int q = 0; q < 6; q++) s += Unsafe.Add(ref speeds, a + q) * Unsafe.Add(ref lines, q * wide + r);
                    if (b >= 0)
                        for (int q = 0; q < 6; q++) s += Unsafe.Add(ref speeds, b + q) * Unsafe.Add(ref lines, (q + 6) * wide + r);
                    Unsafe.Add(ref to, r) = s;
                }
#endif
            }
        }

        /// <summary>The speed along each row as its chain's bodies go (as <see cref="SpeedOf"/>).</summary>
        private static double[] RowSpeeds(JointChain ch)
        {
            Along(ch, ref ch.Speed[0], ref ch.LiveSpeed[0]);
            for (int at = 0; at < ch.LiveCount; at++) ch.LiveSpeed[at] += ch.TouchFree[ch.LiveRow[at]];
            return ch.LiveSpeed;
        }

        /// <summary>The speed along the row <paramref name="r"/> for a push of one along the row <paramref name="l"/> (both by place).</summary>
        private double Meet(JointChain ch, int l, int r) => !ch.AllMet ? KnowRow(ch, l)[r] : ch.Met[l] ? ch.Meets[l * ch.LiveWide + r] : ch.Met[r] ? ch.Meets[r * ch.LiveWide + l] : KnowRow(ch, l)[r];

        /// <summary>[dorder-dorder] All its rows at once, four by four: what each gives the bodies, and the speed along every other for that. Each entry as one row alone has it.</summary>
        private void KnowRows(JointChain ch)
        {
            if (!ch.MovedKnown) KnowMoved(ch);
            int w = ch.Width, wide = ch.LiveWide, count = ch.LiveCount;
            Grow(ref ch.FourGive, w);
            Grow(ref ch.Meets, (count + 3) * wide);
            ref double lines = ref ch.LiveLines[0];
            for (int k = 0; k < ch.RunCount; k++)
            {
                int end = ch.Run[4 * k + 1], a = ch.Run[4 * k + 2], b = ch.Run[4 * k + 3];
                for (int l = ch.Run[4 * k]; l < end; l += 4)
                {
                    ref double g0 = ref Row(l), g1 = ref Row(l + 1), g2 = ref Row(l + 2), g3 = ref Row(l + 3);
                    if (a >= 0) BandRows.FourRows(ref g0, ref g1, ref g2, ref g3, ref ch.Moved[a * w], ref Unsafe.Add(ref lines, l), wide, w, false);
                    if (b >= 0) BandRows.FourRows(ref g0, ref g1, ref g2, ref g3, ref ch.Moved[b * w], ref Unsafe.Add(ref lines, 6 * wide + l), wide, w, a >= 0);
                    for (int i = l; i < l + 4 && i < end; i++)
                    {
                        if (a < 0 && b < 0) Array.Clear(ch.TouchGives, ch.LiveRow[i] * w, w);
                        Weigh(ch, ch.LiveRow[i]);
                        ch.Met[i] = true;
                    }

                    ref double to = ref ch.Meets[l * wide];   // (past its run's end: the next one's rows, that come after it)
                    for (int o = 0; o < ch.RunCount; o++)
                    {
                        int from = ch.Run[4 * o], last = ch.Run[4 * o + 1], c = ch.Run[4 * o + 2], d = ch.Run[4 * o + 3];
                        if (c >= 0) Sums(ref to, ref g0, ref g1, ref g2, ref g3, ref lines, c, false);
                        if (d >= 0) Sums(ref to, ref g0, ref g1, ref g2, ref g3, ref Unsafe.Add(ref lines, 6 * wide), d, c >= 0);

                        void Sums(ref double t, ref double h0, ref double h1, ref double h2, ref double h3, ref double line, int body, bool more)
                            => BandRows.FourSums(ref t, ref Unsafe.Add(ref t, wide), ref Unsafe.Add(ref t, 2 * wide), ref Unsafe.Add(ref t, 3 * wide),
                                ref Unsafe.Add(ref h0, body), ref Unsafe.Add(ref h1, body), ref Unsafe.Add(ref h2, body), ref Unsafe.Add(ref h3, body), ref line, wide, from, last, more);
                    }

                    ref double Row(int at) => ref at < end ? ref ch.TouchGives[ch.LiveRow[at] * w] : ref ch.FourGive[0];
                }
            }

            ch.AllMet = true;
        }

        /// <summary>Every row's speed for a push of one along the row <paramref name="l"/> (by place).</summary>
        private Span<double> KnowRow(JointChain ch, int l)
        {
            if (!ch.AllMet) KnowRows(ch);
            if (!ch.Met[l])
            {
                int row = ch.LiveRow[l];
                MassOf(ch, row / RowsOfContact, row % RowsOfContact);
                Along(ch, ref ch.TouchGives[row * ch.Width], ref ch.Meets[l * ch.LiveWide]);
                ch.Met[l] = true;
            }

            return ch.Meets.AsSpan(l * ch.LiveWide, ch.LiveCount);
        }

        /// <summary>[bir-toplam] A chain's answer with each body's own give in it, and what the axes that hold take: a row's push is one sum over it.</summary>
        private void KnowMoved(JointChain ch)
        {
            int m = 6 * ch.BodyCount, w = ch.Width, y = ch.YieldCount;
            Grow(ref ch.Moved, m * w);
            for (int r = 0; r < m; r++)
            {
                var row = ch.Moved.AsSpan(r * w, w);
                ch.Answer.AsSpan(r * m, m).CopyTo(row);
                for (int i = 0; i < y; i++) row[m + i] = ch.Yield[i * m + r];
                row.Slice(m + y).Clear();
            }

            for (int b = 0, at = 0; b < ch.BodyCount; b++, at += 6 * w + 6)
            {
                ref var s = ref _state[ch.Bodies[b]];
                for (int d = 0; d < 3; d++) ch.Moved[at + d * (w + 1)] += s.InvMass;
                ref double i0 = ref ch.Moved[at + 3 * (w + 1)];
                Put(ref i0, s.InvI.M00, s.InvI.M01, s.InvI.M02);
                Put(ref Unsafe.Add(ref i0, w), s.InvI.M10, s.InvI.M11, s.InvI.M12);
                Put(ref Unsafe.Add(ref i0, 2 * w), s.InvI.M20, s.InvI.M21, s.InvI.M22);
            }

            ch.MovedKnown = true;
            ch.WaysKnown = false;

            static void Put(ref double to, double a, double b, double c)
            {
                to += a;
                Unsafe.Add(ref to, 1) += b;
                Unsafe.Add(ref to, 2) += c;
            }
        }

        /// <summary>The place of a grip's row (five a contact).</summary>
        private static int GripAt(JointChain ch, int k) => ch.LiveAt[RowsOfContact * (k / 5) + 1 + k % 5];
    }
}
