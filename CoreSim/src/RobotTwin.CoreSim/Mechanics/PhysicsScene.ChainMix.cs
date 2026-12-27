using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [tur-karisim] Where a chain's rounds are going. A car in a bend leans on its outer wheels, they rub harder for it, and what they rub
    /// tips it further: each round over its axes, its loads and its friction (Mechanics/PhysicsScene.ChainRows.cs) leaves half of what the one
    /// before it left, whatever the order they are taken in, and it took twelve to sixteen to stand. While the same contacts hold and slide,
    /// a round is a linear map of the pushes and the speeds they give, so of the last few rounds' ends the mixture whose changes come nearest
    /// to nothing is as far on as the map's slowest ways allow (Anderson's mixing). Speeds and pushes are mixed alike and go on belonging to each
    /// other; a push past its bound is brought back to it, and the round that follows takes the mixture as it would take any other start.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>Ends of rounds kept to mix.</summary>
        private const int MostMixed = 4;

        /// <summary>
        /// [karisim-uzak] As many rounds as a mixture may stand for: those a pass has; one that would go further goes that far. A part wedged between a wall and
        /// a step pushes on both as hard as it likes and nothing moves for it: the rounds let it go by the same little each time, its speeds told nothing of that,
        /// and the mixture that suited them took its pushes a million rounds on. A part at rest was squeezed by 816 kN from then on, and thrown out at 12 km/s as one
        /// of its contacts changed.
        /// </summary>
        private const double MostAhead = 4 * RoundsToStand;

        /// <summary>
        /// [pervane-defteri] How many times over the rounding between speeds and pushes may grow before the mixing starts afresh. Mixed alike they go on belonging to each other
        /// but for rounding, and a mixture that goes so many changes on takes that so many times over: where the rounds did not settle (a propeller's
        /// blade drawn on into the wall by its own friction) it grew sevenfold a round, and a frame of 125 g was given 3 mN·s that nothing had pushed it with.
        /// </summary>
        private const double MostDrift = 1e7;

        private sealed partial class JointChain
        {
            public double[] Mixed = Array.Empty<double>();   // by round: what it changed (the bodies' speeds, weighed), then its end: speeds, contacts' pushes, axes'
            public int MixCount, MixAt, MixWide;   // rounds kept, where the newest is, and how wide their ends are
            public double[] PushedWas = Array.Empty<double>();   // its contacts' pushes and its axes' as the round began
            public double MixLeft;   // the newest's change, squared
            public double MixDrift;   // [pervane-defteri] how many times over what rounding left between speeds and pushes may have grown since the oldest kept
            public long RoundsDone, AxisRoundsDone, LoadsDone;   // over its rows, and over its axes in them; and how often what it stands on was worked out
        }

        /// <summary>[tur-karisim] Tests: how many rounds the chains' rows have taken since the scene began, and their axes' in them.</summary>
        internal (long Rows, long Axes) ChainRounds
        {
            get
            {
                (long rows, long axes) = (0, 0);
                foreach (var ch in _jointChains) (rows, axes) = (rows + (ch?.RoundsDone ?? 0), axes + (ch?.AxisRoundsDone ?? 0));
                return (rows, axes);
            }
        }

        /// <summary>[durus-kalkis] Tests: how many times what the chains stand on was worked out since the scene began.</summary>
        internal long ChainLoads
        {
            get
            {
                long loads = 0;
                foreach (var ch in _jointChains) loads += ch?.LoadsDone ?? 0;
                return loads;
            }
        }

        /// <summary>What a chain's contacts and its axes push, one after the other.</summary>
        private void PushesOf(JointChain ch, int n, Span<double> to)
        {
            for (int t = 0, q = 0; t < n; t++, q += 6)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                (to[q], to[q + 1], to[q + 2], to[q + 3], to[q + 4], to[q + 5]) = (c.Pn, c.Pt1, c.Pt2, c.Pr1, c.Pr2, c.Ps);
            }

            to.Slice(6 * n, MostLaws * ch.AxisCount).Clear();
            for (int a = 0, q = 6 * n; a < ch.AxisCount; a++, q += MostLaws)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                if (ax.Coupling > 0) (to[q], to[q + 1]) = (_couplingRows[ax.Coupling - 1].Coupling.Impulse, _couplingRows[ax.Coupling - 1].Coupling.ImpulseHi);
                else
                    for (int i = ax.First, k = q; i >= 0; i = _axisNext[i], k++) to[k] = _rows[i].Acc;
            }
        }

        private sealed partial class JointChain
        {
            public double[] NearestRound = Array.Empty<double>();   // its speeds, what its contacts and its axes push; by contact the most it pushed and where its friction acts
        }

        /// <summary>
        /// [en-yakin-tur] The round a pass came nearest to standing in: the one that changed the least. Some never stand (Coulomb's friction has places where no push answers it): of two
        /// parts put together 19 mm inside each other, jammed with 8.5 kN and sliding in every place they touch, one went from 13 to 680 m/s in a round, and where the pass ended was
        /// where its thirty-second happened to be. Where it has wound itself up, it ends with the nearest; the relaxation, with what it began with.
        /// <para>[bekleyen-pay] What the axes that give way were given and have not taken yet goes to them first: gone back to after another had come to hold, or to give way, it was the wrong
        /// one's, or no one's, and 5 µN·s of a machine's push on the world was in no book.</para>
        /// </summary>
        private void KeepRound(JointChain ch, int n, int w)
        {
            int q = w + 6 * n + MostLaws * ch.AxisCount;
            Grow(ref ch.NearestRound, q + 4 * n);
            var to = ch.NearestRound;
            if (ch.YieldCount > 0) TakeGivenAxes(ch, ch.Speed.AsSpan(6 * ch.BodyCount, ch.YieldCount));
            Array.Copy(ch.Speed, to, w);
            PushesOf(ch, n, to.AsSpan(w, q - w));
            for (int t = 0; t < n; t++, q += 4)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                (to[q], to[q + 1], to[q + 2], to[q + 3]) = (c.MaxPn, c.In.X, c.In.Y, c.In.Z);
            }
        }

        private void TakeRound(JointChain ch, int n, int w)
        {
            var was = ch.NearestRound;
            Array.Copy(was, ch.Speed, w);
            int q = w;
            for (int t = 0, o = w + 6 * n + MostLaws * ch.AxisCount; t < n; t++, q += 6, o += 4)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                (c.Pn, c.Pt1, c.Pt2, c.Pr1, c.Pr2, c.Ps, c.MaxPn) = (was[q], was[q + 1], was[q + 2], was[q + 3], was[q + 4], was[q + 5], was[o]);
                var at = new Vec3(was[o + 1], was[o + 2], was[o + 3]);
                if (at.Equals(c.In)) continue;
                c.In = at;
                for (int d = 1; d < 3; d++)
                {
                    Lines(ch, t, d, in c);
                    RowTurned(ch, RowsOfContact * t + d);
                }

                if (ch.HeldCount > 0) ch.LoadsKnown = false;
            }

            for (int a = 0; a < ch.AxisCount; a++, q += MostLaws)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                double more = 0;
                if (ax.Coupling > 0)
                {
                    var c = _couplingRows[ax.Coupling - 1].Coupling;
                    more = was[q] - was[q + 1] - (c.Impulse - c.ImpulseHi);
                    (c.Impulse, c.ImpulseHi) = (was[q], was[q + 1]);
                    c.StepImpulse += more;
                }
                else
                    for (int i = ax.First, k = q; i >= 0; i = _axisNext[i], k++)
                    {
                        more += _axisSide[i] * (was[k] - _rows[i].Acc);
                        _rows[i].Acc = was[k];
                    }

                if (more != 0) GiveAxis(ch, a, more);   // [tur-payi] (what the joints and the ground hold of it goes back with it)
            }
        }

        /// <summary>
        /// After a round that has not settled: where they are going, once two of them tell. <paramref name="moved"/>: the round moved what the pushes act on
        /// (a face's middle, an axis that let go), and says nothing of the ones before it. Whether it mixed.
        /// </summary>
        private bool MixRounds(JointChain ch, int n, int m, int w, bool moved)
        {
            int axes = ch.AxisCount, wide = w + 6 * n + MostLaws * axes, slot = m + wide;
            if (moved || wide != ch.MixWide) ch.MixCount = 0;
            ch.MixWide = wide;
            Grow(ref ch.Mixed, MostMixed * slot);
            int now = ch.MixCount == 0 ? 0 : (ch.MixAt + 1) % MostMixed;
            (ch.MixAt, ch.MixCount) = (now, Math.Min(ch.MixCount + 1, MostMixed));
            var speed = ch.Speed;
            var change = ch.Mixed.AsSpan(now * slot, m);
            var end = ch.Mixed.AsSpan(now * slot + m, wide);
            double left = 0;
            for (int i = 0; i < m; i++)
            {
                double d = (speed[i] - ch.SpeedWas[i]) * (i % 6 < 3 ? 1 / SettledSpeed : 1 / SettledSpin);
                change[i] = d;
                left += d * d;
            }

            speed.AsSpan(0, w).CopyTo(end);
            PushesOf(ch, n, end.Slice(w));
            double had = ch.MixLeft;
            ch.MixLeft = left;
            if (left < StillMet * StillMet)
            {
                ch.MixCount = 0;   // (they stand: what is left between them is rounding, and goes nowhere)
                return false;
            }

            if (ch.MixCount > 1 && !(left < 4 * had)) ch.MixCount = 1;   // (what held slides now, or the other way: they went another way before)
            if (ch.MixCount == 1) ch.MixDrift = 1;
            int older = ch.MixCount - 1;
            if (older < 1) return false;

            // the least of |change − Σ share·(change − change of an older one)|
            Span<double> k2 = stackalloc double[MostMixed * MostMixed], share = stackalloc double[MostMixed], own = stackalloc double[MostMixed];
            Span<int> of = stackalloc int[MostMixed];
            int rank = 0;
            for (int o = 1; o <= older; o++)
            {
                var past = ch.Mixed.AsSpan((now - o + MostMixed) % MostMixed * slot, m);
                double sum = 0, all = 0;
                for (int i = 0; i < m; i++)
                {
                    double d = change[i] - past[i];
                    all += d * d;
                    sum += d * change[i];
                }

                for (int j = 0; j < rank; j++)
                {
                    var other = ch.Mixed.AsSpan(of[j] * slot, m);
                    double s = 0;
                    for (int i = 0; i < m; i++) s += (change[i] - past[i]) * (change[i] - other[i]);
                    for (int q = 0; q < j; q++) s -= k2[rank * MostMixed + q] * k2[j * MostMixed + q];
                    k2[rank * MostMixed + j] = s * k2[j * MostMixed + j];
                }

                double pivot = all;
                for (int q = 0; q < rank; q++) pivot -= k2[rank * MostMixed + q] * k2[rank * MostMixed + q];
                if (!(pivot > 1e-8 * all)) continue;   // (it says nothing the others do not)
                k2[rank * MostMixed + rank] = 1 / Math.Sqrt(pivot);
                for (int q = 0; q < rank; q++) sum -= k2[rank * MostMixed + q] * own[q];
                own[rank] = sum * k2[rank * MostMixed + rank];
                of[rank++] = (now - o + MostMixed) % MostMixed;
            }

            if (rank == 0) return false;
            for (int j = rank - 1; j >= 0; j--)
            {
                double s = own[j];
                for (int q = j + 1; q < rank; q++) s -= k2[q * MostMixed + j] * share[q];
                share[j] = s * k2[j * MostMixed + j];
            }

            // how far that takes the pushes, by what each moves, against what the round just done did to them
            double ahead = 0, went = 0;
            for (int q = 0; q < wide - w; q++)
            {
                double by = Back(w + q, end, share, of), did = end[w + q] - ch.PushedWas[q];
                if (by == 0 && did == 0) continue;
                double gives = q < 6 * n ? 1 / MassOf(ch, q / 6, q % 6) : ch.Couple[(q - 6 * n) / MostLaws * (axes + 1)];
                ahead += by * by * gives;
                went += did * did * gives;
            }

            if (ahead > MostAhead * MostAhead * went)
            {
                double part = MostAhead * Math.Sqrt(went / ahead);
                for (int j = 0; j < rank; j++) share[j] *= part;
            }

            double far = 0;
            for (int j = 0; j < rank; j++) far += Math.Abs(share[j]);
            ch.MixDrift = 1 + 2 * far * ch.MixDrift;
            if (ch.MixDrift > MostDrift)
            {
                (ch.MixCount, ch.MixDrift) = (1, 1);
                return false;
            }

            for (int i = 0; i < w; i++) speed[i] -= Back(i, end, share, of);
            for (int t = 0, q = w; t < n; t++, q += 6)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                if (c.Pn > 0 || Back(q, end, share, of) != 0)
                {
                    double pn = c.Pn - Back(q, end, share, of);
                    if (pn < 0) BandRows.Take(ref speed[0], ref ch.TouchGives[RowsOfContact * t * w], pn, w);
                    c.Pn = Math.Max(0, pn);
                }

                c.Pt1 -= Back(q + 1, end, share, of);
                c.Pt2 -= Back(q + 2, end, share, of);
                c.Pr1 -= Back(q + 3, end, share, of);
                c.Pr2 -= Back(q + 4, end, share, of);
                c.Ps -= Back(q + 5, end, share, of);
            }

            int span = 6 * ch.BodyCount;
            for (int a = 0, q = w + 6 * n; a < axes; a++, q += MostLaws)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                double more = 0, over = 0;   // what it pushes more, and what of that went past a bound
                if (ax.Coupling > 0)
                {
                    ref var r = ref _couplingRows[ax.Coupling - 1];
                    var c = r.Coupling;
                    double lo = c.Impulse - Back(q, end, share, of), hi = c.ImpulseHi - Back(q + 1, end, share, of);
                    double keptLo = r.Half > 0 && lo * c.Impulse <= 0 ? 0 : lo, keptHi = r.Half > 0 && hi * c.ImpulseHi <= 0 ? 0 : hi;
                    more = keptLo - keptHi - (c.Impulse - c.ImpulseHi);
                    over = lo - hi - (keptLo - keptHi);
                    (c.Impulse, c.ImpulseHi) = (keptLo, keptHi);
                    c.StepImpulse += more;
                }
                else
                    for (int i = ax.First, k = q; i >= 0; i = _axisNext[i], k++)
                    {
                        ref var r = ref _rows[i];
                        double by = Back(k, end, share, of);
                        if (by == 0) continue;
                        bool stop = r.Type == RowType.Limit;
                        double to = r.Acc - by, kept = Math.Max(stop ? 0 : r.Lo, stop ? to : Math.Min(r.Hi, to));
                        more += _axisSide[i] * (kept - r.Acc);
                        over += _axisSide[i] * (to - kept);
                        r.Acc = kept;
                    }

                if (more != 0) GiveAxis(ch, a, more);
                if (over != 0) BandRows.Take(ref speed[0], ref ch.Turns[a * span], over, span);
            }

            return true;

            double Back(int i, Span<double> end, Span<double> share, Span<int> of)
            {
                double s = 0;
                for (int j = 0; j < rank; j++) s += share[j] * (end[i] - ch.Mixed[of[j] * slot + m + i]);
                return s;
            }
        }
    }
}
