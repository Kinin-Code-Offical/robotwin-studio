using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [agir-kule] A stack of more points than are solved by their rows (Mechanics/PhysicsScene.ContactStacks.cs). What it has to find is how its bodies go, six numbers
    /// each, not what its hundreds of rows push: with K = G·Gᵀ, G a row's hold on its two bodies, each over the root of its mass, the impulses K·x = b asks for at
    /// the least are x = G·(Gᵀ·G + ε)⁻²·Gᵀ·b. Gᵀ·G joins only bodies that touch, so with the bodies in the order of the faces its factor has little beside its diagonal: a
    /// pile of twenty boxes is as many small steps, where its rows' factor was a hundred times the work. A point that gives as a spring is one unknown more.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>ε as a share of GᵀG's largest row: directions under about that much are left out (four corners hold three ways, a load slides where it slides).</summary>
        private const double LargeShift = 1e-8;

        /// <summary>
        /// Rounds in which a large stack's points let go, push again and slide before it is swept instead: where a heap's faces rub one another to and fro, one set of
        /// them led to the next for a thousand rounds a step and to none in the end.
        /// </summary>
        private const int LargeRounds = 20;

        /// <summary>A body with more faces than this is one that many others touch.</summary>
        private const int ManyFaces = 4;

        private long _stackSolves;

        /// <summary>[agir-kule] How often a large stack was solved for a set of its points, by the points of each (for tests).</summary>
        internal long LargeStackWork => _stackSolves;

        [ThreadStatic] private static PatchWork? _largeWork;

        private static PatchWork LargeWork(int points) => _largeWork != null && _largeWork.S >= 3 * points ? _largeWork : _largeWork = new PatchWork(Math.Max(300, 6 * points), false);

        private int[] _unitRoom = new int[16];   // by a stack's root: how many points it may have
        private bool[] _unitFree = new bool[16];   // and whether nothing in it hangs from a joint

        /// <summary>How many points each stack may have: where a load is heavy those that bear it and the nearest, up to <see cref="MaxStack"/> if they are no more.</summary>
        private void FindRooms(bool heavy)
        {
            for (int u = 0; u < _unitCount; u++) (_unitRoom[u], _unitFree[u]) = (MostHeavyPoints, true);
            for (int u = 0; u < _unitCount; u++)
            {
                int r = Root(u);
                if (heavy && _unitHeavy[u]) _unitRoom[r] = MaxStack;
                if (Hung(_unitA[u]) || _unitB[u] >= 0 && Hung(_unitB[u])) _unitFree[r] = false;
            }

            for (int r = 0; r < _unitCount; r++)
                if (_unitChained.Length > r && _unitChained[r]) _unitRoom[r] = MostChainPoints;
                else if (!_unitFree[r]) _unitRoom[r] = MaxStack;
        }

        /// <summary>
        /// Whether a stack is struck harder than it is loaded. Where its faces then come to no end together it is not swept as a heap at rest is: how the blow goes through it is for the
        /// blow's own rounds. The splinters of a glass strip about the ball that shattered it, a thousand points that slide, open and close, took twenty seconds for that one step.
        /// </summary>
        private bool Struck(ContactStack st)
        {
            double blow = 0, bears = 0;
            for (int q = 0; q < st.N; q++)
            {
                ref readonly var c = ref _contacts[st.Contacts[q]];
                bears = Math.Max(bears, c.Carried);
                if (c.Vn0 < -SpringGives && c.Sep < 1e-5 - 2 * c.Vn0 * _h) blow = Math.Max(blow, -c.Vn0 * c.MassN);
            }

            return blow > bears;
        }

        /// <summary>A stack that came to no end: its faces are solved each on its own from here on, this substep.</summary>
        private void TakeApart(ContactStack st)
        {
            for (int q = 0; q < st.N; q++) _stackOf[st.Contacts[q]] = -1;
        }

        private bool HangsAny(ContactStack st)
        {
            for (int i = 0; i < st.BodyCount; i++)
                if (Hung(st.Bodies[i])) return true;
            return false;
        }

        /// <summary>
        /// Puts a large stack's bodies and its points' springs in the order of its faces, each face followed by those it shares a body with. What many others touch, a
        /// plate on its piles, goes last and joins no two faces: among them, it would tie all that comes after it to all before it.
        /// </summary>
        private void TakeLarge(ContactStack st)
        {
            var large = st.Large = st.Kept ??= new LargeStack();
            int units = st.Units, count = 0, size = 0;
            large.Take(st.N, st.BodyCount);
            if (_faces.Length < units) (_faces, _faceNear, _faceHad, _faceOn) = (new int[2 * units], new int[2 * units], new bool[2 * units], new int[4 * units]);
            var first = large.First;
            for (int u = 0; u < units; u++)
            {
                ref var c = ref _contacts[st.Contacts[st.UnitStart[u]]];
                (_faceOn[2 * u], _faceOn[2 * u + 1]) = (Find(c.SA), c.B >= 0 ? Find(c.SB) : -1);
                (_faceNear[u], _faceHad[u]) = (0, false);
                for (int e = 0; e < 2; e++)
                    if (_faceOn[2 * u + e] >= 0) first[_faceOn[2 * u + e]]++;
            }

            if (_faceMany.Length < st.BodyCount) _faceMany = new bool[2 * st.BodyCount];
            for (int i = 0; i < st.BodyCount; i++)
            {
                _faceMany[i] = first[i] > ManyFaces;
                first[i] = _faceMany[i] ? -2 : -1;
            }

            for (int u = 0; u < units; u++)
                for (int v = 0; v < u; v++)
                    if (Meet(u, v))
                    {
                        _faceNear[u]++;
                        _faceNear[v]++;
                    }

            for (int at = 0; at < units; at++)
            {
                if (at == count)   // (one with the fewest neighbours: an end of a pile)
                {
                    int end = -1;
                    for (int u = 0; u < units; u++)
                        if (!_faceHad[u] && (end < 0 || _faceNear[u] < _faceNear[end])) end = u;
                    _faceHad[end] = true;
                    _faces[count++] = end;
                }

                for (int u = 0; u < units; u++)
                    if (!_faceHad[u] && Meet(_faces[at], u))
                    {
                        _faceHad[u] = true;
                        _faces[count++] = u;
                    }
            }

            for (int at = 0; at < units; at++)
            {
                int u = _faces[at];
                for (int q = st.UnitStart[u]; q < st.UnitStart[u] + st.UnitLength[u]; q++) large.Own[q] = size++;
                for (int e = 0; e < 2; e++)
                    if (_faceOn[2 * u + e] is var i && i >= 0 && first[i] == -1)
                    {
                        first[i] = size;
                        size += 6;
                    }
            }

            for (int i = 0; i < st.BodyCount; i++)
                if (first[i] == -2)
                {
                    first[i] = size;
                    size += 6;
                }

            for (int u = 0; u < units; u++)
                for (int q = st.UnitStart[u]; q < st.UnitStart[u] + st.UnitLength[u]; q++)
                    for (int e = 0; e < 2; e++) large.At[2 * q + e] = _faceOn[2 * u + e] is var i && i >= 0 ? first[i] : -1;
            large.Room(size);
            for (int u = 0; u < units; u++)
                for (int e = 0; e < 2; e++)
                    if (_faceOn[2 * u + e] is var i && (i < 0 || _faceMany[i])) _faceOn[2 * u + e] = -1;
            large.TakeFaces(_faceOn, units);

            int Find(int body)
            {
                if (!Moves(body)) return -1;
                int i = 0;
                while (st.Bodies[i] != body) i++;
                return i;
            }

            bool Meet(int u, int v)
            {
                for (int e = 0; e < 2; e++)
                    if (_faceOn[2 * u + e] is var i && i >= 0 && first[i] != -2 && (i == _faceOn[2 * v] || i == _faceOn[2 * v + 1])) return true;
                return false;
            }
        }

        private int[] _faces = new int[32], _faceNear = new int[32], _faceOn = new int[64];   // (by face and side: the stack's body)
        private bool[] _faceHad = new bool[32], _faceMany = new bool[32];

        /// <summary>The substep's rows: what a push of one along each gives its two bodies, by the roots of their masses.</summary>
        private void LayLines(ContactStack st, LargeStack large)
        {
            int n = st.N;
            for (int r = 0; r < 3 * n; r++)
            {
                var d = StackDirection(st, r, out int q);
                ref var c = ref _contacts[st.Contacts[q]];
                var at = r < n ? Vec3.Zero : c.In;
                if (large.At[2 * q] >= 0) Lay(c.SA, d, (c.RA + at).Cross(d), 12 * r);
                if (large.At[2 * q + 1] >= 0) Lay(c.SB, -d, -(c.RB + at).Cross(d), 12 * r + 6);
            }

            large.Ready = true;

            void Lay(int body, Vec3 along, Vec3 turn, int to)
            {
                ref var s = ref _state[body];
                double root = Math.Sqrt(s.InvMass);
                (large.Line[to], large.Line[to + 1], large.Line[to + 2]) = (along.X * root, along.Y * root, along.Z * root);
                // (InvI = L·Lᵀ; what may not turn about a line has nought there)
                double l00 = Math.Sqrt(Math.Max(0, s.InvI.M00)), l10 = l00 > 0 ? s.InvI.M10 / l00 : 0, l20 = l00 > 0 ? s.InvI.M20 / l00 : 0;
                double p11 = s.InvI.M11 - l10 * l10, l11 = p11 > 1e-14 * s.InvI.M11 ? Math.Sqrt(p11) : 0, l21 = l11 > 0 ? (s.InvI.M21 - l20 * l10) / l11 : 0;
                double p22 = s.InvI.M22 - l20 * l20 - l21 * l21, l22 = p22 > 1e-14 * s.InvI.M22 ? Math.Sqrt(p22) : 0;
                large.Line[to + 3] = l00 * turn.X + l10 * turn.Y + l20 * turn.Z;
                large.Line[to + 4] = l11 * turn.Y + l21 * turn.Z;
                large.Line[to + 5] = l22 * turn.Z;
            }
        }

        private sealed class LargeStack
        {
            public bool Ready;
            public int Rounds;

            /// <summary>
            /// Its pushes are looked for as a whole, the least that do, and not the least change of those before: what its faces rubbed one another with in each substep stayed in the
            /// next, till 107 of the 285 points of a heap at rest were found to slide, and a step of it took 150 ms.
            /// </summary>
            public bool Whole;
            public int N, SetCount;

            /// <summary>By body of the stack the first of its six unknowns, by point its spring's, and by point and side the first of that body's (−1: it moves nothing there).</summary>
            public int[] First = Array.Empty<int>(), Own = Array.Empty<int>(), At = Array.Empty<int>();

            /// <summary>By row, six for each of its two bodies.</summary>
            public double[] Line = Array.Empty<double>();

            /// <summary>By point: how much it gives as a spring (1/kg) in the system being solved.</summary>
            public double[] Soft = Array.Empty<double>();

            private int _size;
            private double[] _goes = Array.Empty<double>(), _z = Array.Empty<double>();   // how the bodies go for the step's impulses; the solve's
            private double[] _own = Array.Empty<double>();   // and by point what its own spring gives it
            private readonly Factor[] _sets = new Factor[MostRowSets];

            private sealed class Factor
            {
                public int N;
                public int[] Rows = Array.Empty<int>(), From = Array.Empty<int>(), Start = Array.Empty<int>();   // (by unknown: the first of its row in the factor, and where nought of it is)
                public double[] Lower = Array.Empty<double>();
                public bool Ok;
            }

            public void Take(int points, int bodies)
            {
                (Ready, SetCount, N) = (false, 0, points);
                if (Own.Length < points)
                    (Own, At, Line, Soft, _own) = (new int[2 * points], new int[4 * points], new double[72 * points], new double[2 * points], new double[2 * points]);
                if (First.Length < bodies) First = new int[2 * bodies];
                Array.Clear(First, 0, bodies);
                Array.Clear(Line, 0, 36 * points);
            }

            public void Room(int size)
            {
                _size = size;
                if (_goes.Length < size) (_goes, _z) = (new double[2 * size], new double[2 * size]);
            }

            private int[] _on = Array.Empty<int>(), _leads = Array.Empty<int>();   // by face its two bodies, by body its face furthest out of place

            /// <summary>By face: how far the furthest of its points is out of place (nought: none is), and which one that is.</summary>
            public double[] Out = Array.Empty<double>();
            public int[] Worst = Array.Empty<int>();

            public void TakeFaces(int[] on, int faces)
            {
                if (Out.Length < faces) (Out, Worst, _on) = (new double[2 * faces], new int[2 * faces], new int[4 * faces]);
                Array.Copy(on, _on, 2 * faces);
                if (_leads.Length < First.Length) _leads = new int[First.Length];
            }

            /// <summary>
            /// Whether a face is the furthest out of place of all that share a body with it. Those are set right at once: one after the other a plate's nine
            /// piles took a thousand rounds; all of them at once, a floor let go or slid because of what stood on it.
            /// </summary>
            public bool Leads(int face) => Out[face] > 0 && (_on[2 * face] < 0 || _leads[_on[2 * face]] == face) && (_on[2 * face + 1] < 0 || _leads[_on[2 * face + 1]] == face);

            public bool FindLeads(int faces)
            {
                bool any = false;
                for (int u = 0; u < 2 * faces; u++)
                    if (_on[u] >= 0) _leads[_on[u]] = -1;
                for (int u = 0; u < faces; u++)
                {
                    if (!(Out[u] > 0)) continue;
                    any = true;
                    for (int e = 0; e < 2; e++)
                        if (_on[2 * u + e] is var i && i >= 0 && (_leads[i] < 0 || Out[u] > Out[_leads[i]])) _leads[i] = u;
                }

                return any;
            }

            /// <summary>How the bodies go for impulses <paramref name="step"/>.</summary>
            public void Carry(double[] step, int rows)
            {
                Array.Clear(_goes, 0, _size);
                Array.Clear(_own, 0, N);
                for (int r = 0; r < rows; r++)
                    if (step[r] != 0) Push(r, step[r]);
            }

            public void Push(int row, double by)
            {
                int q = Point(row);
                if (row < N) _own[row] += Soft[q] * by;
                Add(At[2 * q], 12 * row, by, _goes);
                Add(At[2 * q + 1], 12 * row + 6, by, _goes);
            }

            /// <summary>How fast a row goes for it.</summary>
            public double Speed(int row)
            {
                int q = Point(row);
                return (row < N ? _own[row] : 0) + Of(At[2 * q], 12 * row, _goes) + Of(At[2 * q + 1], 12 * row + 6, _goes);
            }

            /// <summary>What a push of one along one row of a point gives another of its rows.</summary>
            public double Between(int r, int other)
            {
                int q = Point(r);
                double k = r == other && r < N ? Soft[q] : 0;
                for (int i = 0; i < 6; i++)
                {
                    if (At[2 * q] >= 0) k += Line[12 * r + i] * Line[12 * other + i];
                    if (At[2 * q + 1] >= 0) k += Line[12 * r + 6 + i] * Line[12 * other + 6 + i];
                }

                return k;
            }

            private int Point(int row) => row < N ? row : (row - N) / 2;

            private void Add(int at, int line, double by, double[] to)
            {
                if (at < 0) return;
                for (int i = 0; i < 6; i++) to[at + i] += Line[line + i] * by;
            }

            private double Of(int at, int line, double[] goes)
            {
                if (at < 0) return 0;
                double v = 0;
                for (int i = 0; i < 6; i++) v += Line[line + i] * goes[at + i];
                return v;
            }

            /// <summary>The least impulses (<c>X</c>) that give the rows in <c>Map</c> the speeds in <c>B</c>, as near as they can be.</summary>
            public bool Solve(PatchWork w, int m)
            {
                var f = FactorOf(w, m);
                if (!f.Ok) return false;
                Array.Clear(w.X, 0, m);
                for (int turn = 0; turn < 3; turn++)   // (again for what is left: the weak directions' ε)
                {
                    if (turn > 0) Gather(w, m, w.X);
                    for (int a = 0; a < m; a++) w.Eig[a] = turn > 0 ? w.B[a] - Given(w.Map[a], w.X[a]) : w.B[a];
                    Gather(w, m, w.Eig);
                    Back(f);
                    Back(f);
                    for (int a = 0; a < m; a++)
                    {
                        int r = w.Map[a], q = Point(r);
                        w.X[a] += Of(At[2 * q], 12 * r, _z) + Of(At[2 * q + 1], 12 * r + 6, _z) + (r < N && Soft[q] > 0 ? Math.Sqrt(Soft[q]) * _z[Own[q]] : 0);
                        if (!double.IsFinite(w.X[a])) return false;
                    }
                }

                return true;
            }

            /// <summary>Asks of the rows in <c>Map</c> what the impulses in <c>X</c> give them, in place of <c>B</c>.</summary>
            public void LetGo(PatchWork w, int m)
            {
                Gather(w, m, w.X);
                for (int a = 0; a < m; a++) w.Rhs[w.Map[a]] += Given(w.Map[a], w.X[a]) - w.B[a];
            }

            // z = Gᵀ·x over the rows in Map (a spring's own is √soft times its push)
            private void Gather(PatchWork w, int m, double[] x)
            {
                Array.Clear(_z, 0, _size);
                for (int a = 0; a < m; a++)
                {
                    int r = w.Map[a], q = Point(r);
                    Add(At[2 * q], 12 * r, x[a], _z);
                    Add(At[2 * q + 1], 12 * r + 6, x[a], _z);
                    if (r < N && Soft[q] > 0) _z[Own[q]] = Math.Sqrt(Soft[q]) * x[a];
                }
            }

            private double Given(int r, double x)
            {
                int q = Point(r);
                return Of(At[2 * q], 12 * r, _z) + Of(At[2 * q + 1], 12 * r + 6, _z) + (r < N ? Soft[q] * x : 0);
            }

            // z becomes (GᵀG + ε)⁻¹·z
            private void Back(Factor f)
            {
                var l = f.Lower;
                for (int i = 0; i < _size; i++)
                {
                    int from = f.From[i], at = f.Start[i];
                    double v = _z[i];
                    if (i > from) v -= BandRows.Dot(ref l[at + from], ref _z[from], i - from);
                    _z[i] = v / l[at + i];
                }

                for (int i = _size - 1; i >= 0; i--)
                {
                    int from = f.From[i], at = f.Start[i];
                    double v = _z[i] /= l[at + i];
                    if (i > from) BandRows.Take(ref _z[from], ref l[at + from], v, i - from);
                }
            }

            /// <summary>[yigin-carpan] A stack comes to the same few sets of rows in each of its passes: each is factored once a substep.</summary>
            private Factor FactorOf(PatchWork w, int m)
            {
                for (int i = 0; i < Math.Min(SetCount, MostRowSets); i++)
                {
                    var had = _sets[i];
                    if (had.N != m) continue;
                    int a = 0;
                    while (a < m && had.Rows[a] == Key(w.Map[a])) a++;
                    if (a == m) return had;
                }

                var f = _sets[SetCount++ % MostRowSets] ??= new Factor();
                if (f.Rows.Length < m) f.Rows = new int[m];
                if (f.From.Length < _size) (f.From, f.Start) = (new int[2 * _size], new int[2 * _size]);
                f.N = m;
                for (int a = 0; a < m; a++) f.Rows[a] = Key(w.Map[a]);
                f.Ok = Make(f, w, m);
                return f;
            }

            private int Key(int row) => row < N && Soft[row] > 0 ? ~row : row;

            private bool Make(Factor f, PatchWork w, int m)
            {
                var (from, start) = (f.From, f.Start);
                for (int i = 0; i < _size; i++) from[i] = i;
                for (int a = 0; a < m; a++)
                {
                    int r = w.Map[a], q = Point(r), one = At[2 * q], two = At[2 * q + 1];
                    int own = r < N && Soft[q] > 0 ? Own[q] : -1, first = Math.Min(one >= 0 ? one : int.MaxValue, Math.Min(two >= 0 ? two : int.MaxValue, own >= 0 ? own : int.MaxValue));
                    for (int i = 0; i < 6; i++)
                    {
                        if (one >= 0) from[one + i] = Math.Min(from[one + i], first);
                        if (two >= 0) from[two + i] = Math.Min(from[two + i], first);
                    }

                    if (own >= 0) from[own] = Math.Min(from[own], first);
                }

                int room = 0;
                for (int i = 0; i < _size; i++)
                {
                    start[i] = room - from[i];
                    room += i - from[i] + 1;
                }

                if (f.Lower.Length < room) f.Lower = new double[room + room / 4];
                var l = f.Lower;
                Array.Clear(l, 0, room);
                Span<int> at = stackalloc int[13];
                Span<double> g = stackalloc double[13];
                for (int a = 0; a < m; a++)
                {
                    int r = w.Map[a], q = Point(r), count = 0;
                    for (int e = 0; e < 2; e++)
                        for (int i = 0; i < 6 && At[2 * q + e] >= 0; i++)
                            if (Line[12 * r + 6 * e + i] != 0) (at[count], g[count++]) = (At[2 * q + e] + i, Line[12 * r + 6 * e + i]);
                    if (r < N && Soft[q] > 0) (at[count], g[count++]) = (Own[q], Math.Sqrt(Soft[q]));
                    for (int i = 0; i < count; i++)
                        for (int j = 0; j < count; j++)
                            if (at[j] <= at[i]) l[start[at[i]] + at[j]] += g[i] * g[j];
                }

                double most = 0;
                Array.Clear(_z, 0, _size);
                for (int i = 0; i < _size; i++)
                    for (int j = from[i]; j <= i; j++)
                    {
                        double k = Math.Abs(l[start[i] + j]);
                        _z[i] += k;
                        if (j < i) _z[j] += k;
                    }

                for (int i = 0; i < _size; i++) most = Math.Max(most, _z[i]);
                if (!(most > 0) || !double.IsFinite(most)) return false;
                double shift = LargeShift * most;
                for (int i = 0; i < _size; i++)
                {
                    int row = start[i];
                    for (int j = from[i]; j <= i; j++)
                    {
                        int first = Math.Max(from[i], from[j]);
                        double sum = l[row + j] + (i == j ? shift : 0);
                        if (j > first) sum -= BandRows.Dot(ref l[row + first], ref l[start[j] + first], j - first);
                        if (i != j) l[row + j] = sum / l[start[j] + j];
                        else if (sum > 0) l[row + i] = Math.Sqrt(sum);
                        else return false;
                    }
                }

                return true;
            }

            /// <summary>[agir-yuk] Its normals swept one after the other until none changes, each as large as its gap asks and never pulling.</summary>
            public bool SweepNormals(PatchWork w, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    w.Next[i] = Math.Max(0, w.Acc[i]);
                    w.Step[i] = w.Next[i] - w.Acc[i];
                }

                Carry(w.Step, n);
                for (int sweep = 0; sweep < 400; sweep++)
                {
                    double most = 0;
                    for (int i = 0; i < n; i++)
                    {
                        double k = Between(i, i);
                        if (!(k > 0)) continue;
                        double next = Math.Max(0, w.Next[i] + (w.Rhs[i] - Speed(i)) / k), by = next - w.Next[i];
                        if (!double.IsFinite(next)) return false;
                        w.Next[i] = next;
                        Push(i, by);
                        most = Math.Max(most, Math.Abs(by) * k);
                    }

                    if (most < 1e-6) break;   // m/s
                }

                return true;
            }
        }
    }
}
