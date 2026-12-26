using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [gecis-basi] A substep is solved twice, once with what it is to come to and once for what it is left with, and the two seldom stand alike: with the car driving
    /// off, one of its four gears carries its wheel while its play closes and lets go of it after, and that wheel slides in the one and holds in the other. Each began from
    /// where the other had ended, found itself wrong in a tooth and a wheel, and worked out all that hung on them again, every substep. Each goes on now by what
    /// the same one went a substep ago. What a pass begins from is only where it looks first: what does not hold is found out as it always was.
    /// <para>
    /// [sikisik-mentese] And it is left where it leads away. How the walls that squeeze a part share that, and what rubs with it, no speed tells: what a pass went a substep
    /// ago need not fit what it begins with now, and gave a part that stood 1.6 m/s, for the rounds to stop. Where the speeds are farther after it from those this pass left
    /// than they were before it, it is taken back.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private sealed partial class JointChain
        {
            public readonly PassStart[] Began = { new PassStart(), new PassStart() };   // by pass: the first, the relaxation
            public bool Starts;   // nothing of this pass has been solved yet
            public readonly double[] AxisHad = new double[MostLaws * MostAxes];   // what its axes push with as a pass begins
            public byte[] DoesFirst = Array.Empty<byte>();   // and what its contacts do
            public uint LoadsOn;   // the loads last solved for in this pass (none: 0)

            private readonly PassStart[] _begun = { new PassStart(), new PassStart() };

            /// <summary>[kirbac-geri] What its passes go by as a step begins, for one that is taken back.</summary>
            public void KeepStarts()
            {
                for (int i = 0; i < 2; i++) _begun[i].Take(Began[i]);
            }

            public void TakeBackStarts()
            {
                for (int i = 0; i < 2; i++) Began[i].Take(_begun[i]);
            }
        }

        /// <summary>What a chain's pass came to, and by how much that was more than it began with.</summary>
        private sealed class PassStart
        {
            public int Axes, Touches;   // how many there were (none: not known)
            public double Step;   // the substep it was solved for
            public int Wide;   // of its speeds
            public double[] Speeds = Array.Empty<double>();   // its bodies' in the end
            public readonly double[] Slopes = new double[MostAxes];   // by axis: how it went against a push
            public readonly int[] Laws = new int[MostAxes];   // how many push along it
            public readonly double[] Pushes = new double[MostLaws * MostAxes];   // and by how much more
            public readonly sbyte[] Begins = new sbyte[MostLaws * MostAxes], Ends = new sbyte[MostLaws * MostAxes];   // whether each was at the least it has (−1), or the most (1), and came to it
            public long[] Keys = Array.Empty<long>();   // its contacts
            public double[] Loads = Array.Empty<double>();   // by how much more each pushed: along its normal and about it
            public Vec3[] Rubs = Array.Empty<Vec3>();   // and across it, sliding and rolling
            public byte[] Began = Array.Empty<byte>(), Slid = Array.Empty<byte>();   // what each did as it began, and in the end (<see cref="Does"/>)

            public void Take(PassStart o)
            {
                (Axes, Touches, Step, Wide) = (o.Axes, o.Touches, o.Step, o.Wide);
                if (!(Step > 0)) return;   // (not known: nothing goes by the rest)
                Same(ref Speeds, o.Speeds);
                Same(ref Keys, o.Keys);
                Same(ref Loads, o.Loads);
                Same(ref Rubs, o.Rubs);
                Same(ref Began, o.Began);
                Same(ref Slid, o.Slid);
                Array.Copy(o.Slopes, Slopes, Slopes.Length);
                Array.Copy(o.Laws, Laws, Laws.Length);
                Array.Copy(o.Pushes, Pushes, Pushes.Length);
                Array.Copy(o.Begins, Begins, Begins.Length);
                Array.Copy(o.Ends, Ends, Ends.Length);

                static void Same<T>(ref T[] to, T[] from)
                {
                    if (to.Length != from.Length) to = new T[from.Length];
                    Array.Copy(from, to, from.Length);
                }
            }
        }

        /// <summary>How an axis is taken to go against a push as a pass begins.</summary>
        private double SlopeAtStart(JointChain ch, int axis)
        {
            var was = ch.Began[_answersFirst ? 0 : 1];
            double had = was.Slopes[axis];
            bool known = StartsKnown(ch, !_answersFirst);
            if (known && had == 0) return 0;
            double now = Gives(ch, axis, _answersFirst);
            return !known || now > 0 && !double.IsInfinity(now) && !double.IsInfinity(had) ? now : had;
        }

        /// <summary>Whether what gives is as this pass had it last, and not as the pushes are now.</summary>
        private static bool StartsKnown(JointChain ch, bool relax) => ch.Began[relax ? 1 : 0].Axes == ch.AxisCount;

        /// <summary>
        /// A chain's contacts and axes go from the start by what this pass went a substep ago (of <paramref name="h"/> now): what it let go is let go, what slid slides with all it
        /// has, what began as it does now goes by as much more, and an axis that left its bound leaves it. How several places share a load, or a pull, no rigid pass can tell: it is
        /// what the first one's give left it, so a pass goes by what it went, never to where it ended, and of that by nothing that gave no speed (<see cref="KeepPass"/>). Taken from
        /// the relaxation's own last end that share drifted, until a car that pulled a train of blocks had no load on its wheels; gone by again whole, a geared cart's four wheels
        /// pushed one another harder at every substep, and it stopped in a quarter of its way.
        /// </summary>
        private void PushAsBefore(JointChain ch, int n, int w, double h, bool relax)
        {
            var was = ch.Began[relax ? 1 : 0];
            double scale = h == was.Step ? 1 : h / was.Step;
            bool known = was.Step > 0;
            if (n > 0 && known && was.Touches > 0)
            {
                if (ch.LiveCount > 0 && !ch.AllMet) KnowRows(ch);
                Span<byte> slid = stackalloc byte[Math.Min(n, MostLoads)];
                slid.Clear();
                for (int t = 0, next = 0; t < n; t++)
                {
                    ref var c = ref _contacts[ch.Touch[t]];
                    if (c.Pn < 0 || relax && c.Ahead) continue;
                    int s = -1;
                    for (int i = 0; i < was.Touches && s < 0; i++)
                        if ((next + i < was.Touches ? next + i : next + i - was.Touches) is var at && was.Keys[at] == c.Key) s = at;
                    if (s < 0) continue;
                    next = s + 1 < was.Touches ? s + 1 : 0;
                    int ends = was.Slid[s];
                    bool none = (ends & Bare) != 0;
                    if (!none && ch.DoesFirst[t] != was.Began[s]) continue;   // (it begins from elsewhere)
                    Vec3 rub = was.Rubs[2 * s] * scale, roll = was.Rubs[2 * s + 1] * scale;
                    More(t, 0, ref c.Pn, none ? -c.Pn : Math.Max(-c.Pn, was.Loads[2 * s] * scale));
                    More(t, 1, ref c.Pt1, none ? -c.Pt1 : rub.Dot(c.T1));
                    More(t, 2, ref c.Pt2, none ? -c.Pt2 : rub.Dot(c.T2));
                    More(t, 3, ref c.Pr1, none ? -c.Pr1 : roll.Dot(c.T1));
                    More(t, 4, ref c.Pr2, none ? -c.Pr2 : roll.Dot(c.T2));
                    More(t, 5, ref c.Ps, none ? -c.Ps : was.Loads[2 * s + 1] * scale);
                    if (t < slid.Length && !none) slid[t] = (byte)ends;
                }

                // what slides pushes with all it has now: its friction goes with its slip, and what it had a substep ago is a hair more or less
                for (int t = 0; t < slid.Length; t++)
                {
                    if ((slid[t] & (Slips | Spins)) == 0) continue;
                    ref var c = ref _contacts[ch.Touch[t]];
                    double load = LoadOn(in c), most = c.Mu * load;
                    if ((slid[t] & Slips) != 0 && most > 0 && (c.Pt1 != 0 || c.Pt2 != 0)) Slide(ch, t, c.Pt1, c.Pt2, w);
                    if ((slid[t] & Spins) != 0) More(t, 5, ref c.Ps, Math.Sign(c.Ps) * most * SpinArm(in c, load) - c.Ps);
                }

                if (ch.YieldCount > 0) TakeGivenAxes(ch, ch.Speed.AsSpan(6 * ch.BodyCount, ch.YieldCount));   // (what they gave to that is in what they went by)
            }

            known &= was.Axes == ch.AxisCount;
            int span = 6 * ch.BodyCount;
            for (int a = 0; a < ch.AxisCount; a++)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                bool goes = known && was.Laws[a] == ax.Count && !ch.AxisStuck[a];
                double more = 0;
                int q = a * MostLaws;
                if (ax.Coupling > 0)
                {
                    ref var r = ref _couplingRows[ax.Coupling - 1];
                    var c = r.Coupling;
                    double low = ch.AxisHad[q], high = ch.AxisHad[q + 1];
                    if (!goes || !(r.Half > 0)) continue;
                    if (was.Ends[q] < 0) low = 0;
                    else if (low == 0 && was.Begins[q] < 0) low = was.Pushes[q] * scale;
                    if (was.Ends[q + 1] < 0) high = 0;
                    else if (high == 0 && was.Begins[q + 1] < 0) high = was.Pushes[q + 1] * scale;
                    more = low - high - (c.Impulse - c.ImpulseHi);
                    (c.Impulse, c.ImpulseHi) = (low, high);
                    c.StepImpulse += more;
                }
                else
                    for (int i = ax.First; i >= 0; i = _axisNext[i], q++)
                    {
                        ref var r = ref _rows[i];
                        if (!goes) continue;
                        var (least, most) = BoundsOf(in r);
                        double to = r.Acc;
                        if (was.Ends[q] != 0) to = was.Ends[q] < 0 ? least : most;
                        else if (BoundOf(in r, to) is var at && at != 0 && at == was.Begins[q]) to = Math.Max(least, Math.Min(most, to + was.Pushes[q] * scale));
                        more += _axisSide[i] * (to - r.Acc);
                        r.Acc = to;
                    }

                if (more == 0) continue;
                GiveAxis(ch, a, more);
                BandRows.Take(ref ch.Speed[0], ref ch.Turns[a * span], -more, span);
            }

            void More(int t, int d, ref double push, double more)
            {
                if (more == 0 || !Pushes(in _contacts[ch.Touch[t]], d)) return;
                MassOf(ch, t, d);
                push += more;
                BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[(RowsOfContact * t + d) * w], -more, w);
            }
        }

        /// <summary>
        /// [en-az-tutus] What a chain was given to begin a pass with, taken back: all of it together moved nothing. Two corners of an arm pressed on a wall gave their load to and
        /// fro, one alone in the one pass and both in the other, and what of it the arm's joint held went a little further every time.
        /// </summary>
        private void StartOver(JointChain ch, int n, int w)
        {
            var had = ch.TouchHad;
            for (int t = 0, q = 0; t < n; t++, q += HadOfContact)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                Back(t, 0, ref c.Pn, had[q]);
                Back(t, 1, ref c.Pt1, had[q + 1]);
                Back(t, 2, ref c.Pt2, had[q + 2]);
                Back(t, 3, ref c.Pr1, had[q + 3]);
                Back(t, 4, ref c.Pr2, had[q + 4]);
                Back(t, 5, ref c.Ps, had[q + 5]);
            }

            int m = 6 * ch.BodyCount;
            if (ch.YieldCount > 0) TakeGivenAxes(ch, ch.Speed.AsSpan(m, ch.YieldCount));
            for (int a = 0; a < ch.AxisCount; a++)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                int q = a * MostLaws;
                double more = 0;
                if (ax.Coupling > 0)
                {
                    var c = _couplingRows[ax.Coupling - 1].Coupling;
                    more = ch.AxisHad[q] - ch.AxisHad[q + 1] - (c.Impulse - c.ImpulseHi);
                    (c.Impulse, c.ImpulseHi) = (ch.AxisHad[q], ch.AxisHad[q + 1]);
                    c.StepImpulse += more;
                }
                else
                    for (int i = ax.First; i >= 0; i = _axisNext[i], q++)
                    {
                        more += _axisSide[i] * (ch.AxisHad[q] - _rows[i].Acc);
                        _rows[i].Acc = ch.AxisHad[q];
                    }

                if (more != 0) GiveAxis(ch, a, more);
            }

            Array.Copy(ch.SpeedMet, ch.Speed, m);

            void Back(int t, int d, ref double push, double to)
            {
                if (push == to) return;
                BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[(RowsOfContact * t + d) * w], push - to, w);
                push = to;
            }
        }

        private const int Slips = 1, Spins = 2, Bare = 4;

        /// <summary>Whether a contact gives all its friction as it slides, or spins, and whether there is nothing on it.</summary>
        private byte Does(in Contact c)
        {
            if (c.Pn == 0 && c.Pt1 == 0 && c.Pt2 == 0 && c.Pr1 == 0 && c.Pr2 == 0 && c.Ps == 0) return Bare;
            double load = c.Mu > 0 && !(c.Drag > 0) ? LoadOn(in c) : 0, most = RubsAt * c.Mu * load;
            if (!(most > 0)) return 0;
            return (byte)((c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2 >= most * most ? Slips : 0) | (c.SpinR > 0 && Math.Abs(c.Ps) >= most * SpinArm(in c, load) ? Spins : 0));
        }

        /// <summary>Whether a row pushes with the least it has (−1) or the most (1).</summary>
        private static sbyte BoundOf(in Row r, double push) => BoundsOf(in r) is var (least, most) && push <= least ? (sbyte)-1 : push >= most ? (sbyte)1 : (sbyte)0;

        /// <summary>The least and the most a row can push with. (A stop's own fields say neither: it pushes one way, and with all it takes.)</summary>
        private static (double Least, double Most) BoundsOf(in Row r) => r.Type == RowType.Limit ? (0, double.PositiveInfinity) : (r.Lo, r.Hi);

        /// <summary>What a chain's contacts and axes do as a pass begins.</summary>
        private void KeepStart(JointChain ch, int n)
        {
            ch.LoadsOn = 0;
            Grow(ref ch.DoesFirst, n);
            for (int t = 0; t < n; t++) ch.DoesFirst[t] = Does(in _contacts[ch.Touch[t]]);
            for (int a = 0; a < ch.AxisCount; a++)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                if (ax.Coupling > 0) (ch.AxisHad[a * MostLaws], ch.AxisHad[a * MostLaws + 1]) = (_couplingRows[ax.Coupling - 1].Coupling.Impulse, _couplingRows[ax.Coupling - 1].Coupling.ImpulseHi);
                else
                    for (int i = ax.First, q = a * MostLaws; i >= 0; i = _axisNext[i], q++) ch.AxisHad[q] = _rows[i].Acc;
            }
        }

        /// <summary>What a pass came to, for the next one of its kind.</summary>
        private void KeepPass(JointChain ch, int n, double h, bool relax)
        {
            var to = ch.Began[relax ? 1 : 0];
            (to.Step, to.Axes, to.Touches) = (h, ch.AxisCount, n);
            Grow(ref to.Began, n);
            Array.Copy(ch.DoesFirst, to.Began, n);
            Array.Clear(to.Slopes, 0, ch.AxisCount);
            for (int i = 0; i < ch.YieldFound; i++) to.Slopes[ch.Yielding[i]] = ch.YieldOwn[i];
            for (int a = 0; a < ch.AxisCount; a++)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                to.Laws[a] = ax.Count;
                int q = a * MostLaws;
                if (ax.Coupling > 0)
                {
                    ref var r = ref _couplingRows[ax.Coupling - 1];
                    var c = r.Coupling;
                    (to.Pushes[q], to.Pushes[q + 1]) = (c.Impulse - ch.AxisHad[q], c.ImpulseHi - ch.AxisHad[q + 1]);
                    (to.Begins[q], to.Begins[q + 1]) = ((sbyte)(ch.AxisHad[q] == 0 ? -1 : 0), (sbyte)(ch.AxisHad[q + 1] == 0 ? -1 : 0));
                    (to.Ends[q], to.Ends[q + 1]) = ((sbyte)(c.Impulse == 0 ? -1 : 0), (sbyte)(c.ImpulseHi == 0 ? -1 : 0));
                }
                else
                    for (int i = ax.First; i >= 0; i = _axisNext[i], q++)
                    {
                        ref var r = ref _rows[i];
                        to.Pushes[q] = r.Acc - ch.AxisHad[q];
                        (to.Begins[q], to.Ends[q]) = (BoundOf(in r, ch.AxisHad[q]), BoundOf(in r, r.Acc));
                    }
            }

            Grow(ref to.Keys, n);
            Grow(ref to.Loads, 2 * n);
            Grow(ref to.Rubs, 2 * n);
            Grow(ref to.Slid, n);
            var had = ch.TouchHad;
            for (int t = 0, q = 0; t < n; t++, q += HadOfContact)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                if (c.Pn > c.MaxPn) c.MaxPn = c.Pn;
                (to.Keys[t], to.Slid[t]) = (c.Key, Does(in c));
                (to.Loads[2 * t], to.Loads[2 * t + 1]) = (c.Pn - had[q], c.Ps - had[q + 5]);
                (to.Rubs[2 * t], to.Rubs[2 * t + 1]) = (c.T1 * (c.Pt1 - had[q + 1]) + c.T2 * (c.Pt2 - had[q + 2]), c.T1 * (c.Pr1 - had[q + 3]) + c.T2 * (c.Pr2 - had[q + 4]));
            }

            DropIdle(ch, to, n, relax);
        }

        /// <summary>
        /// [en-az-tutus] Of what a pass's loads went by, what gives no speed is not theirs to go by again: nothing would find it out. An arm pressed on a wall, its joint's friction
        /// holding what the wall did not, pushed on it by a few thousandths more or less at every substep, till the friction came to its bound; then the wall had all of it at once.
        /// Nor in the first pass, where what gives under them says how they share it: there they come to it, and gone by that again they went past it.
        /// </summary>
        private void DropIdle(JointChain ch, PassStart to, int n, bool relax)
        {
            if (n > MostLoads)
            {
                Array.Clear(to.Loads, 0, 2 * n);   // (not looked into: they begin where the other pass left them)
                return;
            }

            uint on = ch.LoadsOn;
            bool goes = false, soft = false;
            for (int t = 0; t < n; t++)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                if (ch.LoadsOn == 0 && c.Pn > 0 && !(relax && c.Ahead)) on |= 1u << t;
                if ((on >> t & 1) == 0) continue;
                goes |= to.Loads[2 * t] != 0;
                soft |= ch.TouchSofter[t] > 0;
            }

            if (!goes) return;
            if (n == 1) FindHeld(ch, n, ch.Width, 0, true);
            var loads = ch.Loads;
            ulong key = soft ? on | 1ul << MostLoads : on;   // (as rigid as they are: not the set they were solved by)
            bool known = loads.Knows(key);
            Span<int> rows = stackalloc int[n];
            Span<double> p = stackalloc double[n], x = stackalloc double[n];
            int m = 0;
            double alone = 0;
            for (int t = 0; t < n; t++)
            {
                if ((on >> t & 1) == 0) continue;
                if (!known)
                {
                    MassOf(ch, t, 0);
                    alone = Math.Max(alone, ch.TouchAlone[RowsOfContact * t]);
                    if (double.IsNaN(loads.K[t * n])) LoadGives(ch, n, t, loads.K.AsSpan(t * n, n));
                }

                (rows[m], p[m++]) = (t, to.Loads[2 * t]);
            }

            if (!loads.Least(key, rows.Slice(0, m), NothingMoves * alone, p.Slice(0, m), x)) return;
            for (int i = 0; i < m; i++) to.Loads[2 * rows[i]] = x[i];
        }
    }
}
