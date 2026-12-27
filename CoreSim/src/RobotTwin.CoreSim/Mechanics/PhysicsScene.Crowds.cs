using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [birlikte-temas] Many touches of few bodies, solved for what the bodies can do and not for what the touches push. Solved one after the other, or by which of them
    /// push, many that bear on the same few parts go on giving each other what they push: two assemblies set down in each other touch at a hundred places and can move in
    /// seven ways, and after a hundred and twenty-eight rounds the parts still changed their speed by metres a second a round; what that left was taken for a blow, the blow's rounds came to no end
    /// either, and one millisecond of it took ten seconds.
    /// <para>
    /// The bodies' speeds are the least of ½·|q|² + Σ φ(v), q their ways (the root of what a push gives them, their joints holding) and φ each touch's law: a spring's or a wall's one way
    /// (what it pushes grows with how fast it closes), and its friction with it, one cone. That is one convex question, its Hessian I + Gᵀ·D·G as wide as the ways alone, and Newton's method
    /// with the length of each step found on the line ends it in a few turns however many touches there are (E. Todorov, ICRA 2014, 6054; A. M. Castro et al., arXiv 2110.10107).
    /// What is rigid is given by steps of its own, each taken back by the next and a tenth of it (R. T. Rockafellar's proximal points). A cone alone would have what slides lift its
    /// load: by how much is taken off, as the step before had it (V. Acary, F. Cadoux, C. Lemaréchal, J. Malick, ZAMM 91, 2011, 155). A tread's grips and what resists rolling are bounded by
    /// the load of the step before.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>The most ways the bodies of a crowd may have together: its Hessian is solved whole, thirty times or so.</summary>
        private const int MostWays = 60;

        /// <summary>How much a rigid touch gives, of what a push there moves: all of it in the first step, a tenth of that in each after it, and this in the last ones. (At a tenth of it some of a hundred and sixty touches' solves ended metres a second off.)</summary>
        private const double LeastGives = 1e-3;

        /// <summary>What a push at a touch moves is taken for this share at least of what it would were nothing jointed: a joint may let it move nothing at all.</summary>
        private const double LeastOwn = 1e-2;

        /// <summary>The most steps, and the most turns of Newton's in each.</summary>
        private const int MostCrowdSteps = 6, MostCrowdTurns = 40;

        /// <summary>As near to its law as a touch has to come, in what counts as standing: a tenth of a millimetre a second, where a substep's weight is five of them.</summary>
        private const double CrowdMet = 100;

        private sealed class Crowd
        {
            public int Ways, Wide, Rows, Groups, Count;
            public double[] Go = new double[16], Start = new double[16], Grad = new double[16], Way = new double[16], Hess = new double[256];
            public double[] Gives = new double[256];   // by row: its speed for each of the ways
            public double[] Free = new double[64], Near = new double[64], Own = new double[64], Hard = new double[64], Soft = new double[64], Had = new double[64], Was = new double[64], Push = new double[64], Speed = new double[64], Along = new double[64];
            public int[] Of = new int[32], First = new int[32], Size = new int[32], Kind = new int[32], Normal = new int[32];   // by group: its contact, its first row, how many (1 or 2), what it is (−1 a load, 0 slip, 1 roll, 2 spin), its load's group
            public int[] A = new int[32], B = new int[32], OfA = new int[32], OfB = new int[32];   // and which ways it moves: from, how many, on each of its bodies
            public double[] Most = new double[32], Lets = new double[32], Aim = new double[32];   // the most it pushes; and of a load how fast its spring lets a part in, and what it aims at
            public int[] Mate = new int[32];   // of a load the slip it holds by, one cone with it (−1: none), of such a slip its load
            public double[] Mu = new double[32], Lifts = new double[32];   // and of such a load how steep the cone is, how fast its slip would lift it
            public double[] Mixed = new double[16];
            public int[] BlockOf = Array.Empty<int>(), Blocks = new int[16], BlockAt = new int[16];   // by body: its block (chain, or itself)
            public int BlockCount;
        }

        [ThreadStatic] private static Crowd? _crowd;

        private sealed partial class JointChain
        {
            public double[] Ways = Array.Empty<double>();   // by column: a way its bodies can go together, Ways·Waysᵀ what a push gives
            public int WaysLeft;
            public bool WaysKnown, Together;   // (Together: its touches are being solved in one)
        }

        /// <summary>The ways a chain's bodies can go, its joints holding: the root of what a push on them gives, by its stiffest left each time.</summary>
        private void FindWays(JointChain ch)
        {
            if (ch.WaysKnown && ch.MovedKnown) return;
            if (!ch.MovedKnown) KnowMoved(ch);
            int m = 6 * ch.BodyCount, w = ch.Width, k = 0;
            Grow(ref ch.Ways, m * m);
            var l = ch.Ways;
            Span<double> left = stackalloc double[m], least = stackalloc double[m];
            for (int b = 0, i = 0; b < ch.BodyCount; b++)
            {
                ref var s = ref _state[ch.Bodies[b]];
                for (int d = 0; d < 6; d++, i++)
                {
                    left[i] = ch.Moved[i * w + i];
                    least[i] = NothingMoves * (d < 3 ? s.InvMass : d == 3 ? s.InvI.M00 : d == 4 ? s.InvI.M11 : s.InvI.M22);
                }
            }

            for (; k < m; k++)
            {
                int at = -1;
                double most = 1;
                for (int i = 0; i < m; i++)
                    if (left[i] > most * least[i]) (at, most) = (i, left[i] / least[i]);
                if (at < 0) break;
                double over = 1 / Math.Sqrt(left[at]);
                ref double column = ref l[k * m];
                ch.Moved.AsSpan(at * w, m).CopyTo(l.AsSpan(k * m, m));
                for (int c = 0; c < k; c++) BandRows.Take(ref column, ref l[c * m], l[c * m + at], m);
                for (int i = 0; i < m; i++)
                {
                    l[k * m + i] *= over;
                    left[i] -= l[k * m + i] * l[k * m + i];
                }

                left[at] = 0;
            }

            (ch.WaysLeft, ch.WaysKnown) = (k, true);
        }

        /// <summary>Whether a chain's bodies can go few enough ways for its touches to be solved together.</summary>
        private bool FewWays(JointChain ch)
        {
            if (6 * ch.BodyCount > 4 * MostWays) return false;
            FindWays(ch);
            return ch.WaysLeft <= MostWays;
        }

        /// <summary>Where a body's ways stand in a crowd (−1: nothing moves it), found or added.</summary>
        private (int From, int Count) WaysOf(Crowd z, int body)
        {
            if (body < 0 || !Moves(body)) return (0, 0);
            var ch = _answers && _answerChain[body] >= 0 ? _jointChains[_answerChain[body]] : null;
            int key = ch != null ? -1 - _answerChain[body] : body;
            for (int b = 0; b < z.BlockCount; b++)
                if (z.Blocks[b] == key) return (z.BlockAt[b], ch != null ? ch.WaysLeft : 6);
            if (ch != null) FindWays(ch);
            if (z.Blocks.Length == z.BlockCount)
            {
                Array.Resize(ref z.Blocks, 2 * z.BlockCount);
                Array.Resize(ref z.BlockAt, 2 * z.BlockCount);
            }

            int count = ch != null ? ch.WaysLeft : 6, from = z.Ways;
            (z.Blocks[z.BlockCount], z.BlockAt[z.BlockCount++]) = (key, from);
            z.Ways += count;
            return (from, count);
        }

        private static void BeginCrowd(Crowd z) => (z.Ways, z.Rows, z.Groups, z.BlockCount, z.Count) = (0, 0, 0, 0, 0);

        /// <summary>The ways of all the bodies its contacts are on; whether they are few enough to be solved whole.</summary>
        private bool CrowdWays(Crowd z, in Contact c)
        {
            WaysOf(z, c.SA);
            WaysOf(z, c.SB);
            return z.Ways <= MostWays;
        }

        private static void RoomFor(Crowd z)
        {
            z.Wide = (z.Ways + 3) & ~3;
            if (z.Go.Length < z.Wide) (z.Go, z.Start, z.Grad, z.Way) = (new double[2 * z.Wide], new double[2 * z.Wide], new double[2 * z.Wide], new double[2 * z.Wide]);
            if (z.Mixed.Length < z.Wide) z.Mixed = new double[2 * z.Wide];
            if (z.Hess.Length < z.Wide * z.Wide) z.Hess = new double[2 * z.Wide * z.Wide];
            Array.Clear(z.Go, 0, z.Wide);
        }

        /// <summary>A contact's rows in a crowd: its load, aimed at <paramref name="bias"/> and as soft as <paramref name="soft"/>, letting a part in no faster than <paramref name="lets"/>; and all it holds with.</summary>
        private void LayCrowd(Crowd z, int i, double bias, double soft, double lets)
        {
            ref var c = ref _contacts[i];
            var (a, countA) = WaysOf(z, c.SA);
            var (b, countB) = WaysOf(z, c.SB);
            if (countB == 0) b = -1;   // (where it can go no way it is no body the other could share ways with)
            if (countA == 0) a = -1;
            int load = z.Groups;
            Lay(ref c, -1, 0, 1);
            z.Lets[load] = lets;
            z.Aim[load] = bias;
            if (c.Mu > 0 && c.Drag > 0)
            {
                Lay(ref c, 0, 1, 1);
                Lay(ref c, 1, 2, 1);
            }
            else if (c.Mu > 0)
            {
                Lay(ref c, 0, 1, 2);
                if (c.TreadCount == 0) (z.Mate[load], z.Mate[load + 1], z.Mu[load], z.Lifts[load]) = (load + 1, load, c.Mu, 0);
            }

            if (c.Rolling) Lay(ref c, 1, 3, 2);
            if (c.SpinR > 0) Lay(ref c, 2, 5, 1);

            void Lay(ref Contact c, int kind, int d, int size)
            {
                if (z.Of.Length == z.Groups)
                {
                    int to = 2 * z.Groups;
                    Array.Resize(ref z.Of, to);
                    Array.Resize(ref z.First, to);
                    Array.Resize(ref z.Size, to);
                    Array.Resize(ref z.Kind, to);
                    Array.Resize(ref z.Normal, to);
                    Array.Resize(ref z.A, to);
                    Array.Resize(ref z.B, to);
                    Array.Resize(ref z.OfA, to);
                    Array.Resize(ref z.OfB, to);
                    Array.Resize(ref z.Most, to);
                    Array.Resize(ref z.Lets, to);
                    Array.Resize(ref z.Aim, to);
                    Array.Resize(ref z.Mate, to);
                    Array.Resize(ref z.Mu, to);
                    Array.Resize(ref z.Lifts, to);
                }

                if (z.Free.Length < z.Rows + 2)
                {
                    int to = 2 * z.Free.Length;
                    Array.Resize(ref z.Free, to);
                    Array.Resize(ref z.Near, to);
                    Array.Resize(ref z.Own, to);
                    Array.Resize(ref z.Hard, to);
                    Array.Resize(ref z.Soft, to);
                    Array.Resize(ref z.Had, to);
                    Array.Resize(ref z.Was, to);
                    Array.Resize(ref z.Push, to);
                    Array.Resize(ref z.Speed, to);
                    Array.Resize(ref z.Along, to);
                }

                if (z.Gives.Length < (z.Rows + 2) * z.Wide) Array.Resize(ref z.Gives, 2 * (z.Rows + 2) * z.Wide);
                int g = z.Groups++;
                z.Mate[g] = -1;
                (z.Of[g], z.First[g], z.Size[g], z.Kind[g], z.Normal[g], z.A[g], z.OfA[g], z.B[g], z.OfB[g]) = (i, z.Rows, size, kind, load, a, countA, b, countB);
                for (int e = d; e < d + size; e++)
                {
                    int row = z.Rows++;
                    var l = e == 0 ? c.N : e == 1 ? c.T1 : e == 2 ? c.T2 : Vec3.Zero;
                    var ta = e == 0 ? c.RA.Cross(l) : e < 3 ? (c.RA + c.In).Cross(l) : e == 3 ? c.T1 : e == 4 ? c.T2 : c.N;
                    var tb = e == 0 ? -c.RB.Cross(l) : e < 3 ? -(c.RB + c.In).Cross(l) : -ta;
                    ref var sa = ref _state[c.SA];
                    double speed = l.Dot(sa.V) + ta.Dot(sa.W), alone = l.LengthSquared * sa.InvMass + ta.Dot(sa.InvI * ta);
                    if (c.B >= 0)
                    {
                        ref var sb = ref _state[c.SB];
                        speed += tb.Dot(sb.W) - l.Dot(sb.V);
                        alone += l.LengthSquared * sb.InvMass + tb.Dot(sb.InvI * tb);
                    }

                    var gives = z.Gives.AsSpan(row * z.Wide, z.Wide);
                    gives.Clear();
                    double had = e == 0 ? c.Pn : e == 1 ? c.Pt1 : e == 2 ? c.Pt2 : e == 3 ? c.Pr1 : e == 4 ? c.Pr2 : c.Ps, k = 0;
                    if (countA > 0) Along(c.SA, l, ta, gives.Slice(a, countA));
                    if (countB > 0) Along(c.SB, -l, tb, gives.Slice(b, countB));
                    for (int q = 0; q < z.Ways; q++)
                    {
                        k += gives[q] * gives[q];
                        z.Go[q] += gives[q] * had;
                    }

                    z.Soft[row] = e == 0 ? soft : e == 5 && k > 0 ? CreepOf(in c, 1 / k) : 0;
                    z.Own[row] = Math.Max(k, LeastOwn * alone) is > 0 and var own ? own : 1;
                    z.Free[row] = speed + (e == 0 ? bias : 0);
                    z.Had[row] = z.Was[row] = z.Push[row] = had;
                }
            }

            void Along(int body, Vec3 l, Vec3 turn, Span<double> to)
            {
                if (_answers && _answerChain[body] >= 0)
                {
                    var ch = _jointChains[_answerChain[body]];
                    int m = 6 * ch.BodyCount, at = 6 * _answerAt[body];
                    for (int q = 0; q < to.Length; q++, at += m)
                        to[q] += ch.Ways[at] * l.X + ch.Ways[at + 1] * l.Y + ch.Ways[at + 2] * l.Z + ch.Ways[at + 3] * turn.X + ch.Ways[at + 4] * turn.Y + ch.Ways[at + 5] * turn.Z;
                    return;
                }

                ref var s = ref _state[body];
                double r = Math.Sqrt(s.InvMass);
                (to[0], to[1], to[2]) = (to[0] + r * l.X, to[1] + r * l.Y, to[2] + r * l.Z);
                // (InvI = R·Rᵀ, R lower: the body's turning ways are Rᵀ·turn)
                var it = s.InvI;
                double r00 = Math.Sqrt(Math.Max(it.M00, 0)), r10 = r00 > 0 ? it.M10 / r00 : 0, r20 = r00 > 0 ? it.M20 / r00 : 0;
                double r11 = Math.Sqrt(Math.Max(it.M11 - r10 * r10, 0)), r21 = r11 > 0 ? (it.M21 - r20 * r10) / r11 : 0, r22 = Math.Sqrt(Math.Max(it.M22 - r20 * r20 - r21 * r21, 0));
                (to[3], to[4], to[5]) = (to[3] + r00 * turn.X + r10 * turn.Y + r20 * turn.Z, to[4] + r11 * turn.Y + r21 * turn.Z, to[5] + r22 * turn.Z);
            }
        }

        /// <summary>
        /// What a crowd's touches push, all together, into <see cref="Crowd.Push"/>; by how much that changed a touch's speed, of what counts as standing.
        /// </summary>
        private double SolveCrowd(Crowd z, bool relax)
        {
            int wide = z.Wide, ways = z.Ways, rows = z.Rows, groups = z.Groups;
            if (rows == 0 || ways == 0) return 0;
            Array.Copy(z.Go, z.Start, wide);
            for (int i = 0; i < rows; i++) z.Free[i] -= BandRows.Dot(ref z.Gives[i * wide], ref z.Go[0], wide);
            Speeds();
            double left = 0;   // how far off its law the worst of them is
            Bounds();
            for (int step = 0; step < MostCrowdSteps && (step == 0 || !Stands()); step++)   // (one at the least: what is near enough every time is off the same way every time)
            {
                if (step > 0) Bounds();
                Give(Math.Max(LeastGives, Math.Pow(0.1, step)));
                Settle();
                Array.Copy(z.Push, 0, z.Had, 0, rows);
            }

            Array.Copy(z.Had, 0, z.Push, 0, rows);   // (what the look at them made of it is not what they push)
            double most = 0;
            for (int g = 0; g < groups; g++)
                for (int i = z.First[g], end = i + z.Size[g]; i < end; i++)
                    most = Math.Max(most, Math.Abs(Row(g, i, z.Go) - Row(g, i, z.Start)) / Standing(g));
            return most;

            double Row(int g, int i, double[] by)
            {
                double s = z.OfA[g] > 0 ? BandRows.Dot(ref z.Gives[i * wide + z.A[g]], ref by[z.A[g]], z.OfA[g]) : 0;
                if (z.OfB[g] > 0 && z.B[g] != z.A[g]) s += BandRows.Dot(ref z.Gives[i * wide + z.B[g]], ref by[z.B[g]], z.OfB[g]);
                return s;
            }

            // how much a rigid row gives in this step, of what a push there moves
            void Give(double share)
            {
                for (int i = 0; i < rows; i++)
                {
                    double near = share * z.Own[i];
                    (z.Near[i], z.Hard[i]) = (z.Soft[i] > near ? 0 : near, near);
                }
            }

            void Speeds()
            {
                for (int g = 0; g < groups; g++)
                    for (int i = z.First[g], end = i + z.Size[g]; i < end; i++) z.Speed[i] = z.Free[i] + Row(g, i, z.Go);
            }

            // how fast what slides would lift its load, were the cone all there is to it
            double Lifting(int g)
            {
                int j = z.First[z.Mate[g]];
                return z.Mu[g] * Math.Sqrt(z.Speed[j] * z.Speed[j] + z.Speed[j + 1] * z.Speed[j + 1]);
            }

            double Standing(int g) => z.Kind[g] <= 0 || z.Kind[g] == 1 && z.Size[g] == 1 ? SettledSpeed : SettledSpin;

            // what each may push with, by the loads as they are now
            void Bounds()
            {
                for (int g = 0; g < groups; g++)
                    if (z.Kind[g] < 0) _contacts[z.Of[g]].Pn = z.Had[z.First[g]];
                for (int g = 0; g < groups; g++)
                {
                    ref var c = ref _contacts[z.Of[g]];
                    if (z.Kind[g] < 0)
                    {
                        z.Most[g] = relax && GivesNoMore(in c) ? c.MaxPn : double.PositiveInfinity;
                        if (z.Mate[g] < 0) continue;
                        z.Lifts[g] = Lifting(g);
                        continue;
                    }

                    if (z.Mate[g] >= 0) continue;   // (its load's cone has it)

                    z.Most[g] = MostGrip(in c, z.Kind[g], LoadOn(in c)) * Reckoned(in c, GripRow(in c, z.Kind[g]));
                }
            }

            // what each pushes at the speeds they have now
            void Pushes()
            {
                for (int g = 0; g < groups; g++)
                {
                    int i = z.First[g];
                    double most = z.Most[g];
                    if (z.Kind[g] < 0 && z.Mate[g] >= 0)
                    {
                        var (load, p1, p2, _, _) = Cone(g, i);
                        z.Push[i] = load;
                        i = z.First[z.Mate[g]];
                        (z.Push[i], z.Push[i + 1]) = (p1, p2);
                    }
                    else if (z.Mate[g] >= 0) continue;
                    else if (z.Kind[g] < 0) z.Push[i] = Math.Min(most, Math.Max(0, Loads(g, i, 0).Push));
                    else if (z.Size[g] == 1) z.Push[i] = Math.Max(-most, Math.Min(most, (z.Near[i] * z.Had[i] - z.Speed[i]) / (z.Soft[i] + z.Near[i])));
                    else
                    {
                        var (p1, p2, _) = Asks(i);
                        double len = Math.Sqrt(p1 * p1 + p2 * p2);
                        if (len > most) (p1, p2) = (p1 * most / len, p2 * most / len);
                        (z.Push[i], z.Push[i + 1]) = (p1, p2);
                    }
                }
            }

            // and what is left of the ways by that
            void Left()
            {
                Array.Copy(z.Go, z.Grad, wide);
                for (int g = 0; g < groups; g++)
                    for (int i = z.First[g], end = i + z.Size[g]; i < end; i++)
                    {
                        if (z.Push[i] == 0) continue;
                        if (z.OfA[g] > 0) BandRows.Take(ref z.Grad[z.A[g]], ref z.Gives[i * wide + z.A[g]], z.Push[i], z.OfA[g]);
                        if (z.OfB[g] > 0 && z.B[g] != z.A[g]) BandRows.Take(ref z.Grad[z.B[g]], ref z.Gives[i * wide + z.B[g]], z.Push[i], z.OfB[g]);
                    }
            }

            // what a load pushes with, and how much it gives: its spring, and from the speed on at which that may let a part in no faster, [darbe-yayi] a wall
            // (slip: what slides on it, by how fast it would lift it and what the cone gives, comes to the load)
            (double Push, double Gives) Loads(int g, int i, double lifts, double slips = 0, double steep = 0)
            {
                double speed = z.Speed[i] + lifts, gives = z.Soft[i] + z.Near[i];
                double push = (z.Near[i] * z.Had[i] - speed + slips) / (gives + steep);
                if (double.IsInfinity(z.Lets[g])) return (push, gives + steep);
                double held = (z.Hard[i] * z.Had[i] - (speed + z.Lets[g] - z.Aim[g]) + slips) / (z.Hard[i] + steep);
                return held > push ? (held, z.Hard[i] + steep) : (push, gives + steep);
            }

            // A load and the slip it holds, one cone (A. M. Castro et al., arXiv 2110.10107): 0 it lets go, 1 it holds, 2 it slides, 3 it slides under the most its load may be
            (double Load, double P1, double P2, double Gives, int How) Cone(int g, int i)
            {
                double mu = z.Mu[g], most = z.Most[g];
                var (a1, a2, near) = Asks(z.First[z.Mate[g]]);
                double len = Math.Sqrt(a1 * a1 + a2 * a2);
                var (push, gives) = Loads(g, i, z.Lifts[g]);
                if (push > most) (push, gives) = (most, double.PositiveInfinity);
                if (len <= mu * push) return (push, a1, a2, gives, 1);
                (push, gives) = Loads(g, i, z.Lifts[g], mu * near * len, mu * mu * near);
                if (!(push > 0)) return (0, 0, 0, 0, 0);
                int how = 2;
                if (push > most) (push, how) = (most, 3);
                double by = mu * push / len;
                return (push, by * a1, by * a2, gives, how);
            }

            // what two rows with one bound would push with to stand, and how much they give
            (double, double, double) Asks(int i)
            {
                double near = Math.Max(z.Near[i], z.Near[i + 1]);
                return (z.Had[i] - z.Speed[i] / near, z.Had[i + 1] - z.Speed[i + 1] / near, near);
            }

            // whether what they push now is what they would by the speeds they have: each looked at alone, a push off by what would change its own speed so much
            bool Stands()
            {
                Give(1);
                Speeds();
                for (int g = 0; g < groups; g++)
                    if (z.Kind[g] < 0 && z.Mate[g] >= 0) z.Lifts[g] = Lifting(g);
                Pushes();
                double off = 0;
                for (int g = 0; g < groups; g++)
                {
                    int i = z.First[g];
                    double by = z.Near[i], d = z.Push[i] - z.Had[i];
                    if (z.Size[g] == 1) off = Math.Max(off, (z.Soft[i] + by) * Math.Abs(d) / Standing(g));
                    else off = Math.Max(off, Math.Max(by, z.Near[i + 1]) * Math.Max(Math.Abs(d), Math.Abs(z.Push[i + 1] - z.Had[i + 1])) / Standing(g));
                }

                left = off;
                return off <= CrowdMet;
            }

            void Settle()
            {
                Speeds();
                Pushes();
                Left();
                for (int turn = 0; turn < MostCrowdTurns; turn++)
                {
                    Array.Clear(z.Hess, 0, ways * wide);
                    for (int q = 0; q < ways; q++) z.Hess[q * wide + q] = 1;
                    for (int g = 0; g < groups; g++)
                    {
                        int i = z.First[g];
                        double most = z.Most[g];
                        if (z.Kind[g] < 0 && z.Mate[g] >= 0)
                        {
                            int j = z.First[z.Mate[g]];
                            var (load, _, _, gives, how) = Cone(g, i);
                            if (how == 0) continue;
                            var (a1, a2, near) = Asks(j);
                            if (how == 1)
                            {
                                if (load > 0 && !double.IsInfinity(gives)) Stiffer(g, i, i, 1 / gives);
                                Stiffer(g, j, j, 1 / near);
                                Stiffer(g, j + 1, j + 1, 1 / near);
                                continue;
                            }

                            double len = Math.Sqrt(a1 * a1 + a2 * a2);
                            (a1, a2) = (a1 / len, a2 / len);
                            Mix(g, 0, i, -a2, j, a1, j + 1, z.Mu[g] * load / (len * near));   // (across its slip)
                            if (how == 2) Mix(g, 1, i, z.Mu[g] * a1, j, z.Mu[g] * a2, j + 1, 1 / gives);   // (and along it, with its load)
                        }
                        else if (z.Mate[g] >= 0) continue;
                        else if (z.Kind[g] < 0)
                        {
                            if (z.Push[i] > 0 && z.Push[i] < most) Stiffer(g, i, i, 1 / Loads(g, i, 0).Gives);
                        }
                        else if (z.Size[g] == 1)
                        {
                            if (Math.Abs(z.Push[i]) < most) Stiffer(g, i, i, 1 / (z.Soft[i] + z.Near[i]));
                        }
                        else if (most > 0)
                        {
                            var (p1, p2, near) = Asks(i);
                            double len = Math.Sqrt(p1 * p1 + p2 * p2), k = 1 / near;
                            if (len <= most)
                            {
                                Stiffer(g, i, i, k);
                                Stiffer(g, i + 1, i + 1, k);
                                continue;
                            }

                            (p1, p2, k) = (p1 / len, p2 / len, k * most / len);   // (what slides pushes against its slip: it gives across that alone)
                            Stiffer(g, i, i, k * p2 * p2);
                            Stiffer(g, i + 1, i + 1, k * p1 * p1);
                            Stiffer(g, i, i + 1, -k * p1 * p2);
                            Stiffer(g, i + 1, i, -k * p1 * p2);
                        }
                    }

                    for (int q = 0; q < wide; q++) z.Way[q] = q < ways ? -z.Grad[q] : 0;
                    Towards();
                    double slope = BandRows.Dot(ref z.Grad[0], ref z.Way[0], ways);
                    if (!(slope < 0)) break;
                    for (int g = 0; g < groups; g++)
                        for (int i = z.First[g], end = i + z.Size[g]; i < end; i++) z.Along[i] = Row(g, i, z.Way);

                    // as far that way as it leads down
                    double low = 0, high = double.PositiveInfinity, at = 0, to = 1, atLow = slope, atHigh = 0;
                    for (int look = 0; look < 30; look++)
                    {
                        BandRows.Take(ref z.Go[0], ref z.Way[0], at - to, ways);
                        BandRows.Take(ref z.Speed[0], ref z.Along[0], at - to, rows);
                        at = to;
                        Pushes();
                        double now = BandRows.Dot(ref z.Go[0], ref z.Way[0], ways) - BandRows.Dot(ref z.Push[0], ref z.Along[0], rows);   // (Left() along that way)
                        if (Math.Abs(now) <= 0.1 * -slope) break;
                        if (now < 0) (low, atLow) = (at, now);
                        else (high, atHigh) = (at, now);
                        to = double.IsInfinity(high) ? 4 * low : look % 3 == 2 ? 0.5 * (low + high) : low + (high - low) * Math.Clamp(-atLow / (atHigh - atLow), 0.05, 0.95);   // (what turns its push about gives less the farther it goes)
                    }

                    Left();
                    // (what they push grows ten thousand times as fast as the speeds: these stand when the pushes give them, not when they change no more)
                    double lets = Math.Max(1e-2, 1e-2 * left);
                    bool given = true;
                    for (int g = 0; g < groups && given; g++)
                        for (int i = z.First[g], end = i + z.Size[g]; i < end && given; i++) given = Math.Abs(Row(g, i, z.Grad)) < lets * Standing(g);
                    if (given) break;
                }

                for (int q = 0; q < ways; q++) z.Go[q] -= z.Grad[q];   // (and from here on they are what the pushes give)
            }

            // how many of the ways from one on a line of the Hessian is filled for: its factor takes what is left of the diagonal
            static int Below(int q, int from, int of) => Math.Min(of, (q - from + 4) & ~3);

            // rows i, j and k of one contact, so much of each, as one that gives
            void Mix(int g, double x, int i, double y, int j, double w, int k, double by)
            {
                if (by == 0) return;
                int a = z.A[g], b = z.B[g], na = z.OfA[g], nb = b != a || na == 0 ? z.OfB[g] : 0;
                for (int q = a; q < a + na; q++) z.Mixed[q] = x * z.Gives[i * wide + q] + y * z.Gives[j * wide + q] + w * z.Gives[k * wide + q];
                for (int q = b; q < b + nb; q++) z.Mixed[q] = x * z.Gives[i * wide + q] + y * z.Gives[j * wide + q] + w * z.Gives[k * wide + q];
                for (int q = a; q < a + na; q++) Line(q);
                for (int q = b; q < b + nb; q++) Line(q);

                void Line(int q)
                {
                    double s = -by * z.Mixed[q];
                    if (s == 0) return;
                    if (na > 0 && a <= q) BandRows.Take(ref z.Hess[q * wide + a], ref z.Mixed[a], s, Below(q, a, na));
                    if (nb > 0 && b <= q) BandRows.Take(ref z.Hess[q * wide + b], ref z.Mixed[b], s, Below(q, b, nb));
                }
            }

            void Stiffer(int g, int i, int j, double by)
            {
                if (by == 0) return;
                int a = z.A[g], b = z.B[g], na = z.OfA[g], nb = b != a || na == 0 ? z.OfB[g] : 0;
                for (int q = a; q < a + na; q++) Line(q);
                for (int q = b; q < b + nb; q++) Line(q);

                void Line(int q)
                {
                    double s = -by * z.Gives[i * wide + q];
                    if (s == 0) return;
                    if (na > 0 && a <= q) BandRows.Take(ref z.Hess[q * wide + a], ref z.Gives[j * wide + a], s, Below(q, a, na));
                    if (nb > 0 && b <= q) BandRows.Take(ref z.Hess[q * wide + b], ref z.Gives[j * wide + b], s, Below(q, b, nb));
                }
            }

            // Newton's way: the Hessian's factor by rows, 1 over its pivots on the diagonal
            void Towards()
            {
                double[] h = z.Hess, x = z.Way;
                for (int i = 0; i < ways; i++)
                {
                    ref double line = ref h[i * wide];
                    for (int j = 0; j <= i; j++)
                    {
                        ref double at = ref h[i * wide + j];
                        double s = at - (j > 0 ? BandRows.Dot(ref line, ref h[j * wide], j) : 0);
                        at = i == j ? 1 / Math.Sqrt(Math.Max(s, 1e-12)) : s * h[j * wide + j];
                    }

                    x[i] = (x[i] - (i > 0 ? BandRows.Dot(ref line, ref x[0], i) : 0)) * h[i * wide + i];
                }

                for (int i = ways - 1; i >= 0; i--)
                {
                    x[i] *= h[i * wide + i];
                    if (i > 0) BandRows.Take(ref x[0], ref h[i * wide], x[i], i);
                }
            }
        }

        /// <summary>From which round on the touches of what does not come to rest are solved together.</summary>
        internal int TogetherFrom { get; set; } = 16;

        /// <summary>And how many rounds more it then has: what is left is between them and the joints' own axes.</summary>
        private const int MostTogether = 16;

        private bool[] _crowded = new bool[8];   // by island: whether its touches are solved together from here on, this substep

        /// <summary>An island's touches: one after the other and by its chains, or all together where that has come to no end.</summary>
        private void SolveTouches(bool useBias, double biasRate, double massScale, double impulseScale, double h, bool relax, int k)
        {
            int at = Math.Max(0, k);
            if (_crowded[at] && TouchesTogether(k, useBias, biasRate, massScale, impulseScale, 1 / h, relax)) return;
            bool already = _crowded[at];
            SolveContacts(useBias, biasRate, massScale, impulseScale, h, relax, k);
            if (!already && _crowded[at]) _crowded[at] = TouchesTogether(k, useBias, biasRate, massScale, impulseScale, 1 / h, relax);   // (a chain in it came to no end: what it leaves, with all it touches)
        }

        /// <summary>[birlikte-temas] All that touches a chain and is solved with it, its friction too, in one; whether that changed how fast a touch goes.</summary>
        private bool LoadsTogether(JointChain ch, int n, int w, bool relax)
        {
            for (int b = 0, at = 0; b < ch.BodyCount; b++, at += 6)
            {
                ref var s = ref _state[ch.Bodies[b]];
                s.V = new Vec3(ch.Speed[at], ch.Speed[at + 1], ch.Speed[at + 2]);
                s.W = new Vec3(ch.Speed[at + 3], ch.Speed[at + 4], ch.Speed[at + 5]);
            }

            var z = _crowd ??= new Crowd();
            BeginCrowd(z);
            for (int t = 0; t < n; t++) CrowdWays(z, in _contacts[ch.Touch[t]]);
            RoomFor(z);
            for (int t = 0; t < n; t++)
                if (!(relax && _contacts[ch.Touch[t]].Ahead)) LayTouch(z, ch, t, relax);
            double moved = SolveCrowd(z, relax);
            for (int g = 0; g < z.Groups; g++)
            {
                int t = _touchAt[z.Of[g]];
                ref var c = ref _contacts[z.Of[g]];
                for (int e = 0, i = z.First[g]; e < z.Size[g]; e++, i++)
                {
                    int d = RowOfKind(in c, z.Kind[g]) + e;
                    double more = Take(ref c, d, z.Push[i], z.Was[i]);
                    if (more == 0) continue;
                    MassOf(ch, t, d);
                    BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[(RowsOfContact * t + d) * w], -more, w);
                }
            }

            return moved > 1;
        }

        /// <summary>One of a chain's contacts among those solved together, as its passes have it (<see cref="TouchBiases"/>).</summary>
        private void LayTouch(Crowd z, JointChain ch, int t, bool relax)
        {
            ref var c = ref _contacts[ch.Touch[t]];
            double softer = ch.TouchSofter[t], aim = ch.TouchAim[2 * t], turns = ch.TouchAim[2 * t + 1];
            bool holds = softer > 0 && HoldsBlows(in c) && !HeldTogether(ch, t, BlowsLeft);
            LayCrowd(z, ch.Touch[t], relax ? ch.TouchBias[3 * t] : aim + turns, softer, holds ? SpringGives + Math.Max(0, aim + (c.Carried > 0 ? softer * c.Carried : 0)) + turns : double.PositiveInfinity);
        }

        private static int RowOfKind(in Contact c, int kind) => kind < 0 ? 0 : 1 + GripRow(in c, kind);

        /// <summary>One of a contact's pushes, solved with others: what it is now, and by how much more than it <paramref name="was"/>.</summary>
        private static double Take(ref Contact c, int row, double push, double was)
        {
            (row == 0 ? ref c.Pn : ref row == 1 ? ref c.Pt1 : ref row == 2 ? ref c.Pt2 : ref row == 3 ? ref c.Pr1 : ref row == 4 ? ref c.Pr2 : ref c.Ps) = push;
            if (row == 0 && push > c.MaxPn) c.MaxPn = push;
            return push - was;
        }

        /// <summary>
        /// [birlikte-temas] All that touches in island <paramref name="k"/> (all: −1), between its chains and what stands alone too, in one. False: its bodies can go more ways than are solved
        /// together, or nothing touches (<see cref="SolveContacts"/> has it, and what a film holds apart).
        /// </summary>
        private bool TouchesTogether(int k, bool useBias, double biasRate, double massScale, double impulseScale, double invH, bool relax)
        {
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            var z = _crowd ??= new Crowd();
            BeginCrowd(z);
            for (int t = cf; t < ct; t++)
                if (_contacts[ci == null ? t : ci[t]].Film > 0 || !CrowdWays(z, in _contacts[ci == null ? t : ci[t]])) return false;
            if (z.Ways == 0) return false;
            RoomFor(z);
            int phase = relax ? 1 : useBias ? 2 : 3;
            for (int t = cf; t < ct; t++)
            {
                int i = ci == null ? t : ci[t];
                ref var c = ref _contacts[i];
                if (relax && c.Ahead) continue;
                if (_answers && _touchOf[i] >= 0)
                {
                    var ch = _jointChains[_touchOf[i]];
                    if (ch.TouchPhase != phase)
                    {
                        TouchBiases(ch, useBias, biasRate, massScale, impulseScale, invH, relax);
                        ch.Loads.Forget();
                        ch.RubKey = 0;
                        ch.TouchPhase = phase;
                    }

                    LayTouch(z, ch, _touchAt[i], relax);
                    continue;
                }

                double s = GapNow(in c, relax), bias = 0, soft = 0, lets = double.PositiveInfinity;
                if (s > (useBias ? Touching : 0)) bias = s * invH;
                else if (useBias && s < Touching - LinearSlop)
                {
                    var (rate, ms, isc) = c.Firm ? _firm : (biasRate, massScale, impulseScale);
                    bias = Math.Max(rate * (s + LinearSlop), -MaxPushout);
                    if (isc > 0) soft = isc / (ms * (c.MassG > 0 ? c.MassG : c.MassN));
                    if (isc > 0 && HoldsBlows(in c)) lets = LetsIn(in c, rate, isc / ms);
                }

                LayCrowd(z, i, bias, soft, lets);
            }

            SolveCrowd(z, relax);
            for (int g = 0; g < z.Groups; g++)
            {
                ref var c = ref _contacts[z.Of[g]];
                int d = RowOfKind(in c, z.Kind[g]), i = z.First[g];
                double p1 = Take(ref c, d, z.Push[i], z.Was[i]), p2 = z.Size[g] > 1 ? Take(ref c, d + 1, z.Push[i + 1], z.Was[i + 1]) : 0;
                if (p1 == 0 && p2 == 0) continue;
                if (d == 0) ApplyImpulse(c.SA, c.SB, c.RA, c.RB, c.N * p1);
                else if (d < 3) ApplyImpulse(c.SA, c.SB, c.RA + c.In, c.RB + c.In, d == 1 ? c.T1 * p1 + c.T2 * p2 : c.T2 * p1);
                else ApplyAngular(c.SA, c.SB, d == 3 ? c.T1 * p1 + c.T2 * p2 : c.N * p1);
            }

            return true;
        }
    }
}
