using System;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [zincir-yanit] What pushes a part that joints hold pushes all that is joined to it. A joint's drive, its friction, its spring and
    /// its stops, and the contacts of a chain's parts, are rows of their own beside the chain's system. Each took its part for a free
    /// one: a motor's row turned the shaft by what the shaft alone weighs, the chain's turn then took most of that back, and so a pass
    /// after a pass. A SCARA arm's motors came 11 % nearer to what they were told in a pass, a car's wheels to their loads 16 %: after
    /// all sixteen passes the arm stood 2 mm from where the same step solved to its end puts it.
    /// <para>
    /// A push on a body of a chain now moves every body of it at once, as the joints let them move: by M⁻¹ less M⁻¹·Gᵀ·K⁻¹·G·M⁻¹, G the
    /// chain's rows and K = G·M⁻¹·Gᵀ (its Schur complement, by the chain's own factor), and a row's mass is what it then feels. The
    /// joints' share of it is kept by body and handed to their rows on the chain's next turn, so impulses and speeds always belong
    /// together, and what the passes settle to is what it was; they come to it in a few passes. A chain whose joints give in the soft
    /// step's way answers with that much less (<see cref="_answerSoft"/>). And its drives, its friction and its stops, which are solved with it
    /// (Mechanics/PhysicsScene.Axes.cs), answer too: a wheel its motor holds is as hard to turn as the motor and all behind it.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>Most bodies of a chain whose answer is kept whole (6 rows and columns each).</summary>
        private const int MostAnswering = 16;

        /// <summary>
        /// [dayama-zincir] An axis that turns by less than this of what its two parts alone would is one the joints hold: what is left is
        /// rounding. A gram of a link that turns a kilogram behind it comes to a millionth, and is worked out as it is: taken for a hundredth,
        /// its stop and its drive came an eighth nearer to each other in a pass, and it shook at its stop.
        /// </summary>
        private const double AxisHeld = 1e-9;

        /// <summary>
        /// A contact gives as a spring of its own frequency with the mass it feels; behind parts their joints hold still that would be any mass,
        /// and parts drawn into each other push with any force. No more than this many times what they weigh there by themselves: a shaft drawn 1.4 mm into its bore pushes with 0.3 kN, not with 2.9.
        /// </summary>
        private const double Heaviest = 2;

        /// <summary>What a contact may weigh at most for its softness, times what its two bodies do there by themselves: no more than that where they are built into each other, and part gently.</summary>
        private static double MostWeight(in Contact c) => c.Began > BuiltIn ? 1 : Heaviest;

        private int[] _answerChain = Array.Empty<int>(), _answerAt = Array.Empty<int>();   // by body: its chain (−1: none answers) and its place there
        private double _answerSoft;   // of what the chain holds
        private bool _answers, _answersFirst;

        private sealed partial class JointChain
        {
            public int[] Bodies = Array.Empty<int>();
            public int BodyCount, Island;
            public double[] Answer = Array.Empty<double>(), Whitened = Array.Empty<double>();
            public Vec3[] GivenP = Array.Empty<Vec3>(), GivenL = Array.Empty<Vec3>();   // what its bodies were given since its last turn
            public bool Owes;
            public double[] TouchAimed = Array.Empty<double>();
            public bool Alone, Stands, Loose;   // [tek-zincir] it is all of its island; its rows stood when last solved; and only as nearly as aims that are still to come ask for
            public readonly int[] Yielding = new int[MostAxes];   // the axes (by place) that give or hold as a push comes
            public int YieldCount, YieldFound, RowAxes;   // (those worked into its answer; with those that they hold already; its axes that are no gears)
            public readonly double[] YieldOwn = new double[MostAxes];   // and how, when its answer was worked out
            public double[] Rigid = Array.Empty<double>();   // its answer without them
            public int[] Beside = Array.Empty<int>();   // the contacts on its parts that are not solved with it (a face on a face, a stack's)
            public int BesideCount;
        }

        /// <summary>Each chain's answer to a push on its bodies, and the masses of what pushes them. After the chains are factored; <paramref name="soft"/>: the soft step's share.</summary>
        private void PrepareAnswers(double soft)
        {
            _answers = false;
            _answersFirst = soft < 1;
            _axisCount = _rowAxes;   // (without the couplings' of before)
            for (int i = 0; i < _couplingCount; i++) _couplingRows[i].InChain = false;
            if (_jointChainCount == 0) return;
            int count = Bodies.Count;
            if (_answerChain.Length < count) (_answerChain, _answerAt) = (new int[2 * count], new int[2 * count]);
            Array.Fill(_answerChain, -1, 0, count);
            _answerSoft = 1;
            for (int k = 0; k < _jointChainCount; k++)
            {
                var ch = _jointChains[k];
                ch.BodyCount = ch.AxisCount = ch.YieldCount = ch.YieldFound = ch.BesideCount = 0;   // [bayat-eksen] (another chain's axes that gave: one without any was struck as that one)
                ch.Starts = true;
                if (ch.Count == 0) continue;
                for (int i = 0; i < ch.Count; i++)
                {
                    ref var q = ref ch.Jac[i];
                    if (q.MovesP) Take(q.P);
                    if (q.MovesC) Take(q.C);
                }

                void Take(int body)
                {
                    if (_answerChain[body] == k) return;
                    _answerChain[body] = k;
                    if (ch.Bodies.Length == ch.BodyCount) Array.Resize(ref ch.Bodies, Math.Max(4, 2 * ch.BodyCount));
                    _answerAt[body] = ch.BodyCount;
                    ch.Bodies[ch.BodyCount++] = body;
                }

                ch.Island = _islandCount > 1 ? _islandOfRoot[IslandRoot(ch.Bodies[0])] : 0;
            }

            for (int k = 0; k < _jointChainCount; k++)
            {
                var ch = _jointChains[k];
                if (ch.Count == 0) continue;
                bool pushed = ch.Drives.Count > 0;
                for (int i = 0; i < _contactCount && !pushed; i++)
                    pushed = _answerChain[_contacts[i].SA] == k || _contacts[i].SB >= 0 && _answerChain[_contacts[i].SB] == k;
                for (int i = 0; i < _couplingCount && !pushed; i++) pushed = PushesChain(ref _couplingRows[i], k);   // [yalniz-disli]
                if (pushed && ch.BodyCount <= MostAnswering)
                {
                    FindAnswer(ch);
                    _answers = true;
                    continue;
                }

                for (int b = 0; b < ch.BodyCount; b++) _answerChain[ch.Bodies[b]] = -1;
            }

            if (!_answers) return;
            for (int a = 0; a < _axisCount; a++)
            {
                ref var ax = ref _axes[a];
                ref var r = ref _rows[ax.First];
                ax.Chain = -1;
                if (r.PointPlus1 > 0 || !Answers(r.P) && !Answers(r.C)) continue;
                int k = Answers(r.P) ? _answerChain[r.P] : _answerChain[r.C];
                var ch = _jointChains[k];
                if (ch.AxisCount == MostAxes || Moves(r.P) && _answerChain[r.P] != k || Moves(r.C) && _answerChain[r.C] != k) continue;
                if (ch.Axes.Length == ch.AxisCount) Array.Resize(ref ch.Axes, Math.Max(4, 2 * ch.AxisCount));
                (ax.Chain, ax.Place) = (k, ch.AxisCount);
                ch.Axes[ch.AxisCount++] = a;
            }

            for (int k = 0; k < _jointChainCount; k++) _jointChains[k].RowAxes = _jointChains[k].AxisCount;
            TakeCouplings();   // [zincir-disli] Mechanics/PhysicsScene.ChainCouplings.cs
            for (int k = 0; k < _jointChainCount; k++)
                if (_jointChains[k].Count > 0 && _answerChain[_jointChains[k].Bodies[0]] == k) YieldWithAxes(_jointChains[k]);
            for (int a = 0; a < _axisCount; a++)
            {
                if (_axes[a].Chain >= 0) continue;
                ref var r = ref _rows[_axes[a].First];
                if (r.PointPlus1 > 0 || !Answers(r.P) && !Answers(r.C)) continue;
                double k = Coupled(r.P, r.LP, r.AP, r.C, r.LC, r.AC, r.P, r.LP, r.AP, r.C, r.LC, r.AC);
                r.Mass = Felt(k, Alone(r.P, r.LP, r.AP) + Alone(r.C, r.LC, r.AC));
            }

            FindTouching(_answersFirst);   // [zincir-satir] Mechanics/PhysicsScene.ChainRows.cs
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (_touchOf[i] >= 0) continue;
                bool a = Answers(c.SA), b = Answers(c.SB);
                if (!a && !b) continue;
                if (a) Next(_jointChains[_answerChain[c.SA]], i);
                if (b && !(a && _answerChain[c.SA] == _answerChain[c.SB])) Next(_jointChains[_answerChain[c.SB]], i);
                MassesThrough(i);
            }

            static void Next(JointChain ch, int contact)
            {
                if (ch.Beside.Length == ch.BesideCount) Array.Resize(ref ch.Beside, Math.Max(8, 2 * ch.BesideCount));
                ch.Beside[ch.BesideCount++] = contact;
            }
        }

        /// <summary>What a contact on a chain's part feels, one that is not solved with the chain's own.</summary>
        private void MassesThrough(int i)
        {
            ref var c = ref _contacts[i];
            Vec3 na = c.RA.Cross(c.N), nb = -c.RB.Cross(c.N);
            double alone = Alone(c.SA, c.N, na) + Alone(c.SB, -c.N, nb), most = MostWeight(in c) / alone;
            c.MassN = Math.Min(Along(in c, c.RA, c.RB, c.N), most);
            c.MassG = Math.Min(Felt(Coupled(c.SA, c.N, na, c.SB, -c.N, nb, c.SA, c.N, na, c.SB, -c.N, nb, true), alone), most);
            if (c.Mu > 0)
            {
                c.MassT1 = Along(in c, c.RA + c.In, c.RB + c.In, c.T1);
                c.MassT2 = Along(in c, c.RA + c.In, c.RB + c.In, c.T2);
            }

            if (c.Rolling)
            {
                c.MassR1 = About(in c, c.T1);
                c.MassR2 = About(in c, c.T2);
            }

            if (c.MassS > 0) c.MassS = About(in c, c.N);
            if (i < _patchOf.Length && _patchOf[i] >= 0) _patchPool[_patchOf[i]].Ready = false;
            if (_stackCount > 0 && _stackOf[i] >= 0)
            {
                var st = _stackPool[_stackOf[i]];
                st.Answered = st.Chains.Count == 0;   // [zincir-yigin] its contacts on a chain's part feel what the chain does
                st.Full.Ready = st.Normals.Ready = false;
                st.SetCount = 0;
            }

            double Along(in Contact c, Vec3 ra, Vec3 rb, Vec3 d)
            {
                Vec3 a = ra.Cross(d), b = -rb.Cross(d);
                return Felt(Coupled(c.SA, d, a, c.SB, -d, b, c.SA, d, a, c.SB, -d, b), Alone(c.SA, d, a) + Alone(c.SB, d, b));
            }

            double About(in Contact c, Vec3 d)
            {
                return Felt(Coupled(c.SA, Vec3.Zero, d, c.SB, Vec3.Zero, -d, c.SA, Vec3.Zero, d, c.SB, Vec3.Zero, -d), Alone(c.SA, Vec3.Zero, d) + Alone(c.SB, Vec3.Zero, d));
            }
        }

        /// <summary>A row's mass, from what it feels (<paramref name="k"/>) and what it would feel of its parts alone.</summary>
        private static double Felt(double k, double alone) => k > AxisHeld * alone ? 1 / k : alone > 0 ? 100 / alone : 0;   // (held altogether: it turns nothing, whatever pushes)

        private bool Answers(int body) => body >= 0 && _answerChain[body] >= 0;

        /// <summary>−M⁻¹·Gᵀ·K⁻¹·G·M⁻¹ over a chain's bodies, −Wᵀ·W with L·W = G·M⁻¹ and L the chain's factor.</summary>
        private void FindAnswer(JointChain ch)
        {
            int n = ch.Count, b = ch.Band, w = b + 1, m = 6 * ch.BodyCount;
            if (ch.Whitened.Length < n * m) ch.Whitened = new double[2 * n * m];
            if (ch.Answer.Length < m * m) ch.Answer = new double[m * m];
            if (ch.GivenP.Length < ch.BodyCount) (ch.GivenP, ch.GivenL) = (new Vec3[2 * ch.BodyCount], new Vec3[2 * ch.BodyCount]);
            Array.Clear(ch.GivenP, 0, ch.BodyCount);
            Array.Clear(ch.GivenL, 0, ch.BodyCount);
            ch.Owes = false;
            var white = ch.Whitened;
            var answer = ch.Answer;
            Array.Clear(white, 0, n * m);
            Array.Clear(answer, 0, m * m);
            for (int i = 0; i < n; i++)
            {
                if (ch.Dropped[i]) continue;
                ref var q = ref ch.Jac[i];
                int at = i * m, row = i * w + b - i;
                if (q.MovesP) Put(at + 6 * _answerAt[q.P], q.LP * q.InvMassP, q.IAP);
                if (q.MovesC) Put(at + 6 * _answerAt[q.C], q.LC * q.InvMassC, q.IAC);
                int from = Math.Max(0, i - b);
                BandRows.TakeRows(ref white[at], ref white[from * m], ref ch.Factor[row + from], i - from, m);
                double over = ch.Factor[row + i];
                BandRows.Scale(ref white[at], over, m);
            }

            BandRows.TakeSquare(ref answer[0], ref white[0], n, m);

            void Put(int at, Vec3 l, Vec3 a)
            {
                white[at] += l.X;
                white[at + 1] += l.Y;
                white[at + 2] += l.Z;
                white[at + 3] += a.X;
                white[at + 4] += a.Y;
                white[at + 5] += a.Z;
            }
        }

        /// <summary>
        /// Each of a chain's axes' own answer (the bodies' speeds and the axes' for a push along it, the joints holding), and with them how the
        /// chain gives to a push from outside: less by what the axes that hold or give straight take of it, as they stood when last solved.
        /// </summary>
        private void YieldWithAxes(JointChain ch)
        {
            int n = ch.AxisCount, m = 6 * ch.BodyCount;
            var answer = ch.Answer;
            double soft = _answerSoft;
            if (n == 0)
            {
                BandRows.Scale(ref answer[0], soft, m * m);
                ch.MovedKnown = false;
                return;
            }

            Grow(ref ch.Turns, n * m);
            Grow(ref ch.Couple, n * n);
            Grow(ref ch.Yield, n * m);
            Grow(ref ch.YieldL, n * n);
            Grow(ref ch.GivenAxes, n);
            Grow(ref ch.AxisStuck, n);
            Grow(ref ch.HeldBy, n);
            Array.Fill(ch.HeldBy, NoRow, 0, n);
            LayAxes(ch);
            for (int a = 0; a < n; a++)
            {
                int at = a * m;
                Array.Clear(ch.Turns, at, m);
                double raw = 0;
                for (int e = 0, q = MostMembers * a; e < MostMembers; e++, q++)
                {
                    int to = ch.AxisBody[q];
                    if (to < 0) continue;
                    ref var j = ref ch.AxisJac[6 * q];
                    BandRows.Add(ref ch.Turns[at], ref answer[to * m], ref j, 6, m);
                    ref var s = ref _state[ch.Bodies[to / 6]];
                    var t = new Vec3(Unsafe.Add(ref j, 3), Unsafe.Add(ref j, 4), Unsafe.Add(ref j, 5));
                    var it = s.InvI * t;
                    for (int c = 0; c < 3; c++)
                    {
                        double v = Unsafe.Add(ref j, c);
                        ch.Turns[at + to + c] += v * s.InvMass;
                        raw += v * v * s.InvMass;
                    }

                    ch.Turns[at + to + 3] += it.X;
                    ch.Turns[at + to + 4] += it.Y;
                    ch.Turns[at + to + 5] += it.Z;
                    raw += t.Dot(it);
                }

                for (int b = 0; b <= a; b++) ch.Couple[a * n + b] = ch.Couple[b * n + a] = AlongAxis(ch, b, ref ch.Turns[at]);
                ch.AxisStuck[a] = !(ch.Couple[a * n + a] > AxisHeld * raw);
                if (ch.AxisStuck[a]) ch.Couple[a * n + a] = 0.01 * raw;   // (one the joints hold altogether turns nothing, whatever pushes)
            }

            BandRows.Scale(ref answer[0], soft, m * m);
            int count = 0;
            for (int q = 0; q < n; q++)
                if (((q + ch.RowAxes) % n) is var a && SlopeAtStart(ch, a) > 0) ch.Yielding[count++] = a;   // [gecis-basi] Mechanics/PhysicsScene.PassStarts.cs
            if (count > 0)
            {
                if (ch.Rigid.Length < m * m) ch.Rigid = new double[m * m];
                Array.Copy(answer, ch.Rigid, m * m);
            }

            Yields(ch, count, true);
        }

        /// <summary>How an axis goes against a push, its rows pushing with what they do (<paramref name="first"/>: with what the substep before left them, before they have it).</summary>
        private double Gives(JointChain ch, int axis, bool first)
        {
            ref var ax = ref _axes[ch.Axes[axis]];
            double slope = ax.Coupling > 0 ? SlopeOfCoupling(ax.Coupling - 1) : 0;
            for (int i = ax.First; i >= 0; i = _axisNext[i]) slope += first ? Slope(in _rows[i], RowImpulse(_rows[i]), RubsAt) : Slope(in _rows[i], _rows[i].Acc);
            return slope;
        }

        private const int NoRow = int.MinValue;

        /// <summary>Which of its rows an axis is held by: a stop's before any other's (−1, −2: the one flank of a gear's teeth and the other; −3: nothing that can change over).</summary>
        private int HolderOf(JointChain ch, int axis)
        {
            ref var ax = ref _axes[ch.Axes[axis]];
            if (ax.Coupling > 0) return _couplingRows[ax.Coupling - 1] is { Half: > 0 } r ? r.Coupling.Impulse > r.Coupling.ImpulseHi ? -1 : -2 : -3;
            int by = -3;
            for (int i = ax.First; i >= 0; i = _axisNext[i])
            {
                ref var r = ref _rows[i];
                double slope = Slope(in r, r.Acc);
                if (r.Type == RowType.Limit && slope > 0) return i;
                if (by < 0 && double.IsInfinity(slope)) by = i;
            }

            return by;
        }

        /// <summary>
        /// [iki-dayama] Whether an axis has gone over from what held it to something else, and that not for the first time in the pass. A light part whirled on its hinge from one
        /// stop to the other within a substep: its corner on the floor was pushed as if the first held it, that push left the first and met the second, the other corner's left
        /// that one again, and as the rounds ended the floor pushed a corner that was leaving it at 27 m/s: 3.8 J became 18.7. Taken for free from then on,
        /// what holds it and what touches it are solved in turn, and that settles.
        /// </summary>
        private bool ChangedOver(JointChain ch, int axis, ref ulong begun)
        {
            int by = HolderOf(ch, axis), was = ch.HeldBy[axis];
            ch.HeldBy[axis] = by;
            if (was == NoRow || was == by) return false;
            if ((begun >> axis & 1) != 0) return true;
            begun |= 1ul << axis;
            return false;
        }

        /// <summary>The first <paramref name="count"/> of its <see cref="JointChain.Yielding"/> axes into a chain's answer.</summary>
        private void Yields(JointChain ch, int count, bool starts)
        {
            int m = 6 * ch.BodyCount;
            var answer = ch.Answer;
            ch.MovedKnown = false;
            Span<double> own = stackalloc double[count];
            for (int i = 0; i < count; i++)
            {
                double slope = starts ? SlopeAtStart(ch, ch.Yielding[i]) : Gives(ch, ch.Yielding[i], false);
                own[i] = double.IsInfinity(slope) ? 0 : 1 / slope;
            }

            ch.YieldFound = count;
            ch.YieldCount = count = FactorAxes(ch, ch.Yielding, own, ch.YieldL, count);
            for (int i = 0; i < ch.YieldFound; i++) ch.YieldOwn[i] = own[i] > 0 ? 1 / own[i] : double.PositiveInfinity;
            Array.Clear(ch.GivenAxes, 0, count);
            if (count == 0) return;

            for (int i = 0; i < count; i++)
            {
                Array.Copy(ch.Turns, ch.Yielding[i] * m, ch.Yield, i * m, m);
                for (int j = 0; j < i; j++) BandRows.Take(ref ch.Yield[i * m], ref ch.Yield[j * m], ch.YieldL[i * count + j], m);
                BandRows.Scale(ref ch.Yield[i * m], ch.YieldL[i * count + i], m);
            }

            BandRows.TakeSquare(ref answer[0], ref ch.Yield[0], count, m);
        }

        /// <summary>
        /// After a chain's axes were solved: those its answer counts on that give no more (a stop left, a drive at its bound, a gear in its
        /// play) taken out of it. A push from outside met what they had held, and moved the chain by more than it was worked out from, and a
        /// pass after a pass by more: a car of 4 g gears and wheels threw itself off the floor in two milliseconds. [disli-tutar] And those that
        /// begin to give put into it, once each a pass (a gear that took up its play as the car drove off, its tooth now holding whatever
        /// comes: counted as going on freely, it and the loads went after each other for up to eight rounds, in half of all passes).
        /// </summary>
        private bool Reyield(JointChain ch, ref ulong begun, bool begins)
        {
            int count = 0, m = 6 * ch.BodyCount, had = ch.YieldCount;
            Span<int> held = stackalloc int[had];
            Span<double> gave = stackalloc double[had];
            ch.Yielding.AsSpan(0, had).CopyTo(held);
            ch.YieldOwn.AsSpan(0, had).CopyTo(gave);
            bool gone = false, more = false;
            ulong known = 0;
            for (int i = 0; i < ch.YieldFound; i++)
            {
                int a = ch.Yielding[i];
                if (Gives(ch, a, false) >= ch.YieldOwn[i] * (1 - 1e-9) && !ChangedOver(ch, a, ref begun))
                {
                    known |= 1ul << a;
                    (ch.Yielding[count], ch.YieldOwn[count++]) = (a, ch.YieldOwn[i]);
                }
                else gone |= i < ch.YieldCount;
            }

            int room = ch.Width - m;
            begins &= ch.BesideCount == 0;   // (what touches it from outside the chain is solved with it by turns: its give changed at every turn, and two arms pressed together never came to rest)
            for (int q = 0; begins && q < ch.AxisCount && count < room; q++)
            {
                int a = q + ch.RowAxes < ch.AxisCount ? q + ch.RowAxes : q + ch.RowAxes - ch.AxisCount;
                if (((known | begun) >> a & 1) != 0 || ch.AxisStuck[a] || !(Gives(ch, a, false) > 0)) continue;
                begun |= 1ul << a;
                if (ch.YieldFound == 0 && count == 0)
                {
                    if (ch.Rigid.Length < m * m) ch.Rigid = new double[m * m];
                    Array.Copy(ch.Answer, ch.Rigid, m * m);
                }

                ch.Yielding[count++] = a;
                ch.HeldBy[a] = HolderOf(ch, a);
                more = true;
            }

            ch.YieldFound = count;
            if (!gone && !more) return false;
            for (int i = 0, gears = 0; i < count; i++)   // (the gears first, as at the start: FreeGrips)
            {
                if (ch.Yielding[i] < ch.RowAxes) continue;
                var (a, own) = (ch.Yielding[i], ch.YieldOwn[i]);
                for (int q = i; q > gears; q--) (ch.Yielding[q], ch.YieldOwn[q]) = (ch.Yielding[q - 1], ch.YieldOwn[q - 1]);
                (ch.Yielding[gears], ch.YieldOwn[gears++]) = (a, own);
            }

            Array.Copy(ch.Rigid, ch.Answer, m * m);
            Yields(ch, count, false);
            // (what holds already holds that too. As many are not the same ones, a gear goes before them; nor do the same ones hold as they did)
            if (!gone && ch.Yielding.AsSpan(0, ch.YieldCount).SequenceEqual(held) && ch.YieldOwn.AsSpan(0, ch.YieldCount).SequenceEqual(gave)) return false;
            Array.Clear(ch.TouchMass, 0, RowsOfContact * ch.TouchCount);
            ch.AllMet = false;
            ch.LoadsKnown = ch.GripsKnown = false;
            for (int i = 0; i < ch.BesideCount; i++) MassesThrough(ch.Beside[i]);
            return true;
        }

        /// <summary>
        /// How a row goes against a push while it pushes with <paramref name="imp"/>: 0 not at all (at its bound, or past <paramref name="near"/> of it), infinite when it holds.
        /// [kayan-surtunme] What was left by the substep before is taken for at its bound from a thousandth under it, as what a contact rubs with is: a bearing's friction goes
        /// with its load, and one that slid, its bound a hair higher now, counted as holding until it was solved, and all that was worked out from that again.
        /// </summary>
        private static double Slope(in Row r, double imp, double near = 1)
        {
            bool stop = r.Type == RowType.Limit;
            if (!(imp > (stop ? 0 : near * r.Lo)) || !stop && !(imp < near * r.Hi)) return 0;
            return r.Gamma > 0 && r.Type != RowType.Motor ? 1 / r.Gamma : double.PositiveInfinity;
        }

        /// <summary>An axis's speed for its chain's bodies' speeds (6 each).</summary>
        private static double AlongAxis(JointChain ch, int axis, ref double speeds)
        {
            double x = 0;
            for (int e = 0, q = MostMembers * axis; e < MostMembers; e++, q++)
                if (ch.AxisBody[q] is var at && at >= 0) x += BandRows.Dot(ref ch.AxisJac[6 * q], ref Unsafe.Add(ref speeds, at), 6);
            return x;
        }

        /// <summary>J·M⁻¹·J'ᵀ between two rows on at most two bodies each, less what their chains take of it (<paramref name="free"/>: their joints alone, all their axes free).</summary>
        private double Coupled(int p, Vec3 lp, Vec3 ap, int c, Vec3 lc, Vec3 ac, int p2, Vec3 lp2, Vec3 ap2, int c2, Vec3 lc2, Vec3 ac2, bool free = false)
            => Between(p, lp, ap, p2, lp2, ap2, free) + Between(p, lp, ap, c2, lc2, ac2, free) + Between(c, lc, ac, p2, lp2, ap2, free) + Between(c, lc, ac, c2, lc2, ac2, free);

        private double Alone(int body, Vec3 l, Vec3 a) => Moves(body) ? l.LengthSquared * _state[body].InvMass + a.Dot(_state[body].InvI * a) : 0;

        private double Between(int x, Vec3 lx, Vec3 ax, int y, Vec3 ly, Vec3 ay, bool free)
        {
            if (!Moves(x) || !Moves(y)) return 0;
            double k = 0;
            if (x == y)
            {
                ref var s = ref _state[x];
                k = lx.Dot(ly) * s.InvMass + ax.Dot(s.InvI * ay);
            }

            int chain = _answers ? _answerChain[x] : -1;
            if (chain < 0 || chain != _answerChain[y]) return k;
            var ch = _jointChains[chain];
            int m = 6 * ch.BodyCount, at = 6 * _answerAt[x] * m + 6 * _answerAt[y];
            var a = free && ch.YieldFound > 0 ? ch.Rigid : ch.Answer;
            double Row(int r) => a[at + r * m] * ly.X + a[at + r * m + 1] * ly.Y + a[at + r * m + 2] * ly.Z + a[at + r * m + 3] * ay.X + a[at + r * m + 4] * ay.Y + a[at + r * m + 5] * ay.Z;
            return k + lx.X * Row(0) + lx.Y * Row(1) + lx.Z * Row(2) + ax.X * Row(3) + ax.Y * Row(4) + ax.Z * Row(5);
        }

        /// <summary>What a push (an impulse and its moment about the body's centre) on a body of a chain gives the chain's bodies through its joints.</summary>
        private void Hand(int body, Vec3 p, Vec3 l)
        {
            if (!_answers || body < 0 || _answerChain[body] < 0) return;
            var ch = _jointChains[_answerChain[body]];
            int at = _answerAt[body], m = 6 * ch.BodyCount;
            ch.GivenP[at] += p * _answerSoft;
            ch.GivenL[at] += l * _answerSoft;
            ch.Owes = true;
            for (int i = 0, q = 6 * at; i < ch.YieldCount; i++, q += m)
                ch.GivenAxes[i] += ch.Yield[q] * p.X + ch.Yield[q + 1] * p.Y + ch.Yield[q + 2] * p.Z + ch.Yield[q + 3] * l.X + ch.Yield[q + 4] * l.Y + ch.Yield[q + 5] * l.Z;
            var a = ch.Answer;
            int r0 = 6 * at * m;
            for (int b = 0; b < ch.BodyCount; b++)
            {
                ref var s = ref _state[ch.Bodies[b]];
                int c = r0 + 6 * b;
                s.V += Three(c);
                s.W += Three(c + 3);
            }

            Vec3 Three(int c) => new Vec3(
                a[c] * p.X + a[c + m] * p.Y + a[c + 2 * m] * p.Z + a[c + 3 * m] * l.X + a[c + 4 * m] * l.Y + a[c + 5 * m] * l.Z,
                a[c + 1] * p.X + a[c + m + 1] * p.Y + a[c + 2 * m + 1] * p.Z + a[c + 3 * m + 1] * l.X + a[c + 4 * m + 1] * l.Y + a[c + 5 * m + 1] * l.Z,
                a[c + 2] * p.X + a[c + m + 2] * p.Y + a[c + 2 * m + 2] * p.Z + a[c + 3 * m + 2] * l.X + a[c + 4 * m + 2] * l.Y + a[c + 5 * m + 2] * l.Z);
        }

        /// <summary>The joints' share of what their chain's bodies were given, into the joints' rows (the bodies have moved by it already).</summary>
        private void TakeGiven(JointChain ch)
        {
            if (!ch.Owes) return;
            TakeGivenAxes(ch, ch.GivenAxes);
            ch.Owes = false;
            int n = ch.Count;
            for (int i = 0; i < n; i++)
            {
                ref var q = ref ch.Jac[i];
                double s = 0;
                if (!ch.Dropped[i])
                {
                    if (q.MovesP) s += q.LP.Dot(ch.GivenP[_answerAt[q.P]]) * q.InvMassP + q.IAP.Dot(ch.GivenL[_answerAt[q.P]]);
                    if (q.MovesC) s += q.LC.Dot(ch.GivenP[_answerAt[q.C]]) * q.InvMassC + q.IAC.Dot(ch.GivenL[_answerAt[q.C]]);
                }

                ch.R[i] = s;
            }

            Array.Clear(ch.GivenP, 0, ch.BodyCount);
            Array.Clear(ch.GivenL, 0, ch.BodyCount);
            Substitute(ch, ch.R, ch.X);
            for (int i = 0; i < n; i++)
            {
                double d = -ch.X[i];
                if (ch.Dropped[i] || d == 0) continue;
                PushUnit(ch, i, d, false);
                ref var q = ref ch.Jac[i];
                if (!q.MovesP) FromGround(q.C, q.LC * d, q.AC * d);   // [enerji-momentum]
                else if (!q.MovesC) FromGround(q.P, q.LP * d, q.AP * d);
            }
        }

        /// <summary>The axes' share, into their rows and into what the chain's joints have to hold of it.</summary>
        private void TakeGivenAxes(JointChain ch, Span<double> z)
        {
            int m = ch.YieldCount;
            if (m == 0) return;
            for (int i = m - 1; i >= 0; i--)
            {
                double s = z[i];
                for (int j = i + 1; j < m; j++) s -= ch.YieldL[j * m + i] * z[j];
                z[i] = s * ch.YieldL[i * m + i];
            }

            for (int i = 0; i < m; i++)
            {
                double d = -z[i];
                z[i] = 0;
                if (d == 0) continue;
                int first = _axes[ch.Axes[ch.Yielding[i]]].First, holds = -1;
                GiveAxis(ch, ch.Yielding[i], d);
                if (_axes[ch.Axes[ch.Yielding[i]]].Coupling is var g && g > 0)
                {
                    PushCoupling(g - 1, d);
                    continue;
                }

                double sum = 0;
                for (int r = first; r >= 0 && holds < 0; r = _axisNext[r])
                {
                    double slope = Slope(in _rows[r], _rows[r].Acc);
                    if (double.IsInfinity(slope)) holds = r;
                    else sum += slope;
                }

                if (holds < 0 && sum <= 0) holds = first;
                if (holds >= 0) _rows[holds].Acc += _axisSide[holds] * d;
                else
                    for (int r = first; r >= 0; r = _axisNext[r]) _rows[r].Acc += _axisSide[r] * d * Slope(in _rows[r], _rows[r].Acc) / sum;
            }
        }

        /// <summary>
        /// [en-az-tutus] Whether the axes a chain's answer counts on can hold all that they were given since they were solved. What they take moves nothing, so no speed tells: a contact
        /// that let go of its friction left it to the joint, and that held by a few hundredths more than it can.
        /// </summary>
        private bool AxesHold(JointChain ch, Span<double> z)
        {
            TakeGivenAxes(ch, z);
            for (int k = 0; k < ch.YieldCount; k++)
            {
                ref var ax = ref _axes[ch.Axes[ch.Yielding[k]]];
                for (int i = ax.First; i >= 0; i = _axisNext[i])
                {
                    ref var r = ref _rows[i];
                    var (least, most) = BoundsOf(in r);
                    if (r.Acc < least - HoldsPast * Math.Abs(least) || r.Acc > most + HoldsPast * Math.Abs(most)) return false;
                }
            }

            return true;
        }

        private const double HoldsPast = 1e-6;   // of what it can hold: no more than that past it

        /// <summary>After the passes over an island (all: −1): what its chains were given last, into their joints' rows.</summary>
        private void TakeAllGiven(int k)
        {
            if (!_answers) return;
            for (int c = 0; c < _jointChainCount; c++)
                if (_jointChains[c].Count > 0 && (k < 0 || _jointChains[c].Island == k)) TakeGiven(_jointChains[c]);
        }
    }
}
