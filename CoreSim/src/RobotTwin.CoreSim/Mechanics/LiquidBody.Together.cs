using System;
using System.Collections.Generic;
#if NET7_0_OR_GREATER
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
#endif

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-karismaz] Liquids that can touch, solved as one: a solver of its own holds all their particles, each knowing whose it is, and every liquid gives it
    /// their places and speeds before a step and has them back after it. Each keeps its mass, temperature, pushes on the bodies and books.
    /// <para>
    /// All stand at one spacing, so their particles fill the same sum of the kernel; what differs is how heavy each is and how much room it takes. The unknown is
    /// the pressure: with V the volume and m the mass of a particle, r the first liquid's, λ_i = V_i²·Λ_i/(V_r²·ρ_r) and Λ = −p·h² a pair moves by
    /// Δx_i = (m_r/m_i)·Σ V_r·(λ_i + λ_j)·∇W, equal and opposite in m·Δx, and what each is held to is V_r·ΣW = V_r/V_i.
    /// </para>
    /// </summary>
    public sealed partial class LiquidBody
    {
        private LiquidBody[]? _members;                       // whose particles a solver of several holds (null: a liquid with its own)
        private byte[] _of = Array.Empty<byte>(), _spareOf = Array.Empty<byte>();   // whose each is
        private int[] _firstId = Array.Empty<int>(), _held = Array.Empty<int>();    // where each liquid's lasting numbers begin here, and how many it had after the last step
        private double[] _rests = Array.Empty<double>(), _lights = Array.Empty<double>();   // V_r/V and m_r/m of each
        private double[] _nus = Array.Empty<double>(), _sigmas = Array.Empty<double>(), _kappas = Array.Empty<double>(), _pairs = Array.Empty<double>();
        private float[] _bonds = Array.Empty<float>();        // how hard a pair of two of them pulls over one of the first's own (by first · Kinds + second)
        private bool[] _meets = Array.Empty<bool>();          // which of them have particles near one another with no wall between (by first · Kinds + second)
        private bool _unlike;                                 // they are not all as heavy

        private int Kinds => _members?.Length ?? 1;

        /// <summary>How far apart two liquids' particles pull each other (spacings).</summary>
        public const double TouchReach = PullReach;

        /// <summary>The most liquids solved as one.</summary>
        public const int MostTogether = 255;

        /// <summary>Whether two liquids can be solved as one: at the same spacing, by the same means.</summary>
        public static bool Alike(LiquidBody a, LiquidBody b) => Math.Abs(a.Spacing - b.Spacing) <= 1e-9 * a.Spacing && Together(a) && Together(b);

        /// <summary>Whether a liquid's own means are those of the solver for several.</summary>
        public static bool Together(LiquidBody l) => !l.DivergenceFree && l.Tension == TensionModel.Pair;

        /// <summary>A solver for liquids that can touch (<see cref="Alike"/> each).</summary>
        public static LiquidBody Together(IReadOnlyList<LiquidBody> members)
        {
            if (members.Count is < 2 or > MostTogether) throw new ArgumentException("two liquids or more, " + MostTogether + " at most", nameof(members));
            var all = new LiquidBody("together", members[0].Kind, members[0].Spacing) { _members = new LiquidBody[members.Count] };
            int n = members.Count;
            for (int m = 0; m < n; m++)
            {
                if (!Alike(members[0], members[m])) throw new ArgumentException("their spacings differ", nameof(members));
                all._members[m] = members[m];
                foreach (var (body, field) in members[m]._fields) all._fields[body] = field;
            }

            foreach (var l in members) l._fields = all._fields;   // the same spacing sees a body the same
            (all._firstId, all._held, all._meets) = (new int[n], new int[n], new bool[n * n]);
            (all._rests, all._lights, all._nus, all._sigmas, all._kappas, all._pairs, all._bonds) = (new double[n], new double[n], new double[n], new double[n], new double[n], new double[n], new float[n * n]);
            return all;
        }

        /// <summary>Steps the liquids this holds (<see cref="Step"/>).</summary>
        public void StepMembers(PhysicsScene scene, double dt)
        {
            foreach (var l in _members!) l.ShareOut(dt, Up(scene));   // [sivi-iki-boy]
            Span<Vec3> had = stackalloc Vec3[_members.Length];
            for (int m = 0; m < had.Length; m++) had[m] = _members[m].Unexplained;
            Load();
            long before = _substeps;
            Step(scene, dt);
            Store(_substeps != before);
            if (_substeps != before) BookOthers(had);
        }

        /// <summary>What its books do not explain of the momentum it has.</summary>
        private Vec3 Unexplained => Momentum() - Book.Impulses;

        /// <summary>
        /// What each took from the others over the step: what its own impulses leave of its change. The pushes between them are equal and opposite, so what all of them
        /// together leave is the solver's error, and each keeps its share of that by its mass.
        /// </summary>
        private void BookOthers(Span<Vec3> had)
        {
            var error = Vec3.Zero;
            for (int m = 0; m < had.Length; m++) error += had[m] = _members![m].Unexplained - had[m];
            error /= Math.Max(1e-300, MassOfAll());
            for (int m = 0; m < had.Length; m++) _members![m].Book.Others += had[m] - error * _members[m].TotalMass;
        }

        /// <summary>Brings the liquids this holds to rest (<see cref="Settle"/>).</summary>
        public void SettleMembers(PhysicsScene scene, double maxTime = 0.4)
        {
            Load();
            Settle(scene, maxTime);
            Store(true);
        }

        private double LongestAsked()
        {
            if (_members == null) return MaxStep;
            double least = double.MaxValue;
            foreach (var l in _members) least = Math.Min(least, l.MaxStep);
            return least;
        }

        private double MassOfAll()
        {
            double kg = 0;
            foreach (var l in _members!) kg += l.TotalMass;
            return kg;
        }

        private Vec3 MomentumOfAll()
        {
            var sum = Vec3.Zero;
            for (int i = 0; i < Count; i++) sum += new Vec3(_v[3 * i], _v[3 * i + 1], _v[3 * i + 2]) * _members![_of[i]].Mass;
            foreach (var l in _members!) sum += l._owedMoves;
            return sum;
        }

        private void BookGravity(int n, Vec3 gh)
        {
            if (_members == null) Book.Gravity += gh * (n * Mass);
            else
                foreach (var l in _members) l.Book.Gravity += gh * (l.Count * l.Mass);
        }

        /// <summary>Takes the liquids' particles in, with what each knew of its pressure and its edges.</summary>
        private void Load()
        {
            var members = _members!;
            int n = 0;
            bool changed = false, awake = false;
            for (int m = 0; m < members.Length; m++)
            {
                var l = members[m];
                _firstId[m] = n;
                n += l.Count;
                changed |= l.Count != _held[m] || l._restTime < 0;
                awake |= !l.Asleep;
                (_crowded, l._crowded) = (_crowded | l._crowded, false);
            }

            var first = members[0];
            Mass = first.Mass;
            _densityFactor = first._densityFactor;
            (Iterations, MaxIterations, CompressionTolerance, MaxStep, Cores) = (first.Iterations, first.MaxIterations, first.CompressionTolerance, LongestAsked(), first.Cores);
            (SleepEnabled, AirDrag, Smagorinsky, ContactHoldFactor, RestWindow) = (first.SleepEnabled, first.AirDrag, first.Smagorinsky, first.ContactHoldFactor, first.RestWindow);
            _unlike = false;
            Ignore?.Clear();
            _lastLamStep = 0;
            for (int m = 0; m < members.Length; m++)
            {
                var l = members[m];
                double room = l.Mass / l.RestDensity / (Mass / RestDensity);
                _rests[m] = 1 / room;
                _lights[m] = Mass / l.Mass;
                _unlike |= Math.Abs(_lights[m] - 1) > 1e-3;
                Iterations = Math.Max(Iterations, l.Iterations);
                CompressionTolerance = Math.Min(CompressionTolerance, l.CompressionTolerance);
                SleepEnabled &= l.SleepEnabled;
                _lastLamStep = Math.Max(_lastLamStep, l._lastLamStep);
                if (l.Ignore != null) (Ignore ??= new HashSet<SceneBody>()).UnionWith(l.Ignore);
            }

            Count = 0;
            Grow(n);
            if (_of.Length < _x.Length / 3) _of = new byte[_x.Length / 3];
            if (_lastLam.Length < n) Array.Resize(ref _lastLam, n + n / 4);
            if (_leftOver.Length < n) (_leftOver, _usual) = (new double[n + n / 4], new double[n + n / 4]);
            if (_leapt.Length < n) _leapt = new byte[n + n / 4];
            _leaps = 0;
            if (_edges.Length < Edges * n) Array.Resize(ref _edges, Edges * (n + n / 4));
            int had = _shapes.Length;
            if (had < n) Array.Resize(ref _shapes, n + n / 4);
            for (int m = 0, at = 0; m < members.Length; at += members[m].Count, m++)
            {
                var l = members[m];
                int c = l.Count, id0 = _firstId[m];
                Array.Copy(l._x, 0, _x, 3 * at, 3 * c);
                Array.Copy(l._v, 0, _v, 3 * at, 3 * c);
                double scale = Room(m) * Room(m) * l.RestDensity / RestDensity, step = l._lastLamStep > 0 ? _lastLamStep * _lastLamStep / (l._lastLamStep * l._lastLamStep) : 0;
                for (int i = 0; i < c; i++)
                {
                    int id = l._id[i];
                    _of[at + i] = (byte)m;
                    _id[at + i] = id0 + id;
                    _lastLam[id0 + id] = id < l._lastLam.Length ? l._lastLam[id] * scale * step : 0;
                    (_leftOver[id0 + id], _usual[id0 + id]) = id < l._leftOver.Length ? (l._leftOver[id] * _rests[m], l._usual[id] * _rests[m]) : (0, 0);
                    _leaps += _leapt[id0 + id] = id < l._leapt.Length ? l._leapt[id] : (byte)0;
                    _shapes[id0 + id] = id < l._shapes.Length ? l._shapes[id] : 1;
                    for (int e = 0; e < Edges; e++) _edges[Edges * (id0 + id) + e] = Edges * id + e < l._edges.Length ? l._edges[Edges * id + e] : default;
                }
            }

            Count = n;
            _poses.Clear();
            foreach (var l in members)
                foreach (var (body, pose) in l._poses) _poses[body] = pose;
            if (changed) _restTime = -1;
            if (awake) Asleep = false;
        }

        private double Room(int m) => 1 / _rests[m];

        /// <summary>
        /// Gives each liquid its particles back, in the order they lie here, and what is read off it between steps. Where they slept (not
        /// <paramref name="moved"/>) nothing went: their neighbours and walls are the last step's, each liquid's own.
        /// </summary>
        private void Store(bool moved)
        {
            var members = _members!;
            if (!moved)
            {
                Resting();
                return;
            }

            Span<int> at = stackalloc int[members.Length];
            at.Clear();
            foreach (var l in members)
            {
                if (l._lastLam.Length < l.Count) l._lastLam = new double[l._x.Length / 3];
                if (l._leftOver.Length < l.Count) (l._leftOver, l._usual) = (new double[l._x.Length / 3], new double[l._x.Length / 3]);
                if (l._leapt.Length < l.Count) l._leapt = new byte[l._x.Length / 3];
                l._leaps = 0;
                if (l._shapes.Length < l.Count)
                {
                    l._shapes = new double[l._x.Length / 3];
                    for (int i = l.Count; i < l._shapes.Length; i++) l._shapes[i] = 1;
                }

                if (l._edges.Length < Edges * l.Count) l._edges = new Edge[Edges * (l._x.Length / 3)];
            }

            for (int i = 0; i < Count; i++)
            {
                int m = _of[i], id0 = _firstId[m], id = _id[i] - id0, w = at[m]++;
                var l = members[m];
                for (int c = 0; c < 3; c++)
                {
                    l._x[3 * w + c] = _x[3 * i + c];
                    l._v[3 * w + c] = _v[3 * i + c];
                }

                l._id[w] = id;
                l._rho[w] = _rho[i] / (RestDensity * _rests[m]) * l.RestDensity;
                l._nbCount[w] = _nbCount[i];
                Array.Copy(_wb, i * Slots, l._wb, w * Slots, Slots);
                l._lastLam[id] = _lastLam[_id[i]] / (Room(m) * Room(m) * l.RestDensity / RestDensity);
                (l._leftOver[id], l._usual[id]) = _id[i] < _leftOver.Length ? (_leftOver[_id[i]] / _rests[m], _usual[_id[i]] / _rests[m]) : (0, 0);
                l._leaps += l._leapt[id] = _id[i] < _leapt.Length ? _leapt[_id[i]] : (byte)0;
                l._shapes[id] = _shapes[_id[i]];
                for (int e = 0; e < Edges; e++) l._edges[Edges * id + e] = _edges[Edges * _id[i] + e];
            }

            FindMeetings();
            foreach (var l in members)
            {
                l._near.Clear();
                l._near.AddRange(_near);
                l._lastLamStep = _lastLamStep;
                l._substeps = _substeps;
            }

            Resting();
        }

        private void Resting()
        {
            for (int m = 0; m < _members!.Length; m++)
            {
                var l = _members[m];
                l._poses.Clear();
                foreach (var (body, pose) in _poses) l._poses[body] = pose;
                l._wetStep++;
                l.Goes(Ahead);
                l._restTime = _restTime;
                l.Asleep = Asleep;
                (l.LastSubsteps, l.LastIterations, l.LastMaxSpeed, l.LastBodyMotion, l.SuggestedStep, l.LastSettleSeconds) = (LastSubsteps, LastIterations, LastMaxSpeed, LastBodyMotion, SuggestedStep, LastSettleSeconds);
                _held[m] = l.Count;
                l.CullFallen();
            }
        }

        private void CullFallen()
        {
            _dropReason = "fallen";
            Compact(i => _x[3 * i + 2] < -20);
            _dropReason = "";
        }

        /// <summary>
        /// How much a particle's own λ of one gives it back of its compression: Σ over all it moves, itself the more the lighter it is, of the square of
        /// what they are to it over what they weigh.
        /// </summary>
        private double Gives(int i, double around, double own)
        {
            double mine = _lights[_of[i]], sum = mine * (around + own);
            if (!_unlike) return sum;
            for (int a = i * MaxNeighbours, all = a + _nbCount[i]; a < all; a++)
            {
                int j = _nb[a];
                if (_of[j] == _of[i] || _nbw[a] == 0) continue;
                double x = _p[3 * i] - _p[3 * j], y = _p[3 * i + 1] - _p[3 * j + 1], z = _p[3 * i + 2] - _p[3 * j + 2];
                sum += (_lights[_of[j]] - mine) * _nbw[a] * _nbw[a] * (x * x + y * y + z * z);
            }

            return sum;
        }

        private double[] _meet = Array.Empty<double>();   // how much of each two of them lies against each other (m²), by first · Kinds + second
        private double _faceCarries;                          // what the pairs across a flat face carry for each particle on it

        /// <summary>How much of two of these liquids lies against each other (m²): a flat face its area, liquids run into each other the more.</summary>
        public double MeetingArea(int a, int b) => a == b || _meet.Length == 0 ? 0 : _meet[a * Kinds + b];

        /// <summary>
        /// The faces between them, from the pairs of particles across: Σ |W′|·r/(r² + η²), what carries heat across in a sum over particles, over what it is for each
        /// particle on a flat face between two halves of a lattice.
        /// </summary>
        private void FindMeetings()
        {
            int kinds = Kinds;
            if (_meet.Length != kinds * kinds) _meet = new double[kinds * kinds];
            Array.Clear(_meet, 0, _meet.Length);
            double eta2 = 0.01 * _l * _l;
            double Carries(double r2)
            {
                double r = Math.Sqrt(r2);
                return -Wd(r) * r / (r2 + eta2);
            }

            if (_faceCarries == 0)
                for (int x = -3; x <= 3; x++)
                    for (int y = -3; y <= 3; y++)
                        for (int z = 1; z <= 3; z++) _faceCarries += z * Carries((x * x + y * y + z * z) * Spacing * Spacing);

            for (int i = 0; i < Count; i++)
            {
                int a = _of[i];
                for (int e = i * MaxNeighbours, all = e + _nbCount[i]; e < all; e++)
                {
                    int j = _nb[e], b = _of[j];
                    if (b == a) continue;
                    double x = _x[3 * i] - _x[3 * j], y = _x[3 * i + 1] - _x[3 * j + 1], z = _x[3 * i + 2] - _x[3 * j + 2];
                    _meet[a * kinds + b] += Carries(x * x + y * y + z * z);
                }
            }

            double scale = Spacing * Spacing / _faceCarries;
            for (int a = 0; a < kinds; a++)
                for (int b = 0; b < a; b++) _meet[a * kinds + b] = _meet[b * kinds + a] = 0.5 * scale * (_meet[a * kinds + b] + _meet[b * kinds + a]);
        }

        private readonly Dictionary<long, (double Z, int Of)> _tops = new Dictionary<long, (double, int)>();

        /// <summary>How much of each is open to the air above (m²): the columns it is topmost in (<see cref="FootprintArea"/>).</summary>
        public void OpenAreas(double[] each)
        {
            Array.Clear(each, 0, Kinds);
            _tops.Clear();
            double inv = 1 / Spacing;
            for (int m = 0; m < _members!.Length; m++)
            {
                var l = _members[m];
                for (int i = 0; i < l.Count; i++)
                {
                    long at = PairKeys.Way((int)Math.Floor(l._x[3 * i] * inv), (int)Math.Floor(l._x[3 * i + 1] * inv));
                    double z = l._x[3 * i + 2];
                    if (!_tops.TryGetValue(at, out var top) || z > top.Z) _tops[at] = (z, m);
                }
            }

            foreach (var (_, of) in _tops.Values) each[of] += Spacing * Spacing;
        }

        private double Lightest()
        {
            double most = 1;
            if (_members != null)
                foreach (double light in _lights) most = Math.Max(most, light);
            return most;
        }

        private static void Lighten(Span<float> pushes, float by)
        {
            if (by == 1) return;
            for (int a = 0; a < pushes.Length; a++) pushes[a] *= by;
        }

        /// <summary>Each liquid's viscosity and tension now, and how hard two of them pull each other. The greatest of either.</summary>
        private (double Nu, double Sigma) Properties()
        {
            var members = _members!;
            int n = members.Length;
            double nu = 0, sigma = 0;
            for (int m = 0; m < n; m++)
            {
                var l = members[m];
                _nus[m] = l.Kind.KinematicViscosity * l.ViscosityFactor;
                _sigmas[m] = l.Sigma;
                _kappas[m] = _sigmas[m] / (Spacing * _pullLack * l.Mass);
                _pairs[m] = 2 * _sigmas[m] * 945 / (32 * Math.PI * Math.Pow(_pullH, 5)) * Spacing * Spacing / (l.Mass * _pullLack);
                (nu, sigma) = (Math.Max(nu, _nus[m]), Math.Max(sigma, _sigmas[m]));
            }

            // (those a wall keeps apart do not pull each other through it)
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                    _bonds[a * n + b] = (float)(_sigmas[a] > 0 && (a == b || _meets[a * n + b]) ? 0.5 * (_sigmas[a] + _sigmas[b] - LiquidKind.TensionBetween(members[a].Kind, members[b].Kind)) / _sigmas[a] : 0);
            return (nu, sigma);
        }

        /// <summary>The viscosity between two liquids' particles over the first's density (m²/s): the harmonic mean, as of two layers, so that both pass on the same stress; their eddies' the plain one.</summary>
        private double Between(int i, int j)
        {
            LiquidBody a = _members![_of[i]], b = _members[_of[j]];
            double ma = _nus[_of[i]] * a.RestDensity, mb = _nus[_of[j]] * b.RestDensity;
            return ((ma + mb > 0 ? 2 * ma * mb / (ma + mb) : 0) + 0.5 * (_nut[i] * a.RestDensity + _nut[j] * b.RestDensity)) / a.RestDensity;
        }

        [ThreadStatic] private static float[]? t_pullQ;

        /// <summary>How hard each of the particles <see cref="Places"/> lists pulls one of liquid <paramref name="its"/>, over one of its own; false where all pull alike.</summary>
        private bool Weighed(int ix, int iy, int iz, int mask, int its, int length, ref float[] cq)
        {
            if (cq.Length < length) t_pullQ = cq = new float[length];
            int count = 0, n = Kinds;
            bool apart = false;
            for (int z = iz - 2; z <= iz + 2; z++)
            for (int y = iy - 2; y <= iy + 2; y++)
            for (int x = ix - 2; x <= ix + 2; x++)
            {
                int c = Hash(x, y, z) & mask, end = _cellStart[c + 1];
                for (int a = _cellStart[c]; a < end; a++)
                {
                    int j = _sorted[a];
                    if (!Stands(j, x, y, z)) continue;
                    float by = _bonds[its * n + _of[j]];
                    apart |= by != 1;
                    cq[count++] = by;
                }
            }

            while (count % Lanes != 0) cq[count++] = 0;
            return apart;
        }

        /// <summary><see cref="Pulls(float[],float[],float[],float[],int,float,float,float,float,float,out double,out double,out double)"/> with each place's own strength.</summary>
        private static void Pulls(float[] cx, float[] cy, float[] cz, float[]? ct, float[] cq, int count, float px, float py, float pz, float own, float h2, out double sx, out double sy, out double sz)
        {
            Span<float> x = stackalloc float[Lanes], y = stackalloc float[Lanes], z = stackalloc float[Lanes];
            x.Clear();
            y.Clear();
            z.Clear();
#if NET7_0_OR_GREATER
            if (SimdReady)
            {
                ref float x0 = ref MemoryMarshal.GetArrayDataReference(cx), y0 = ref MemoryMarshal.GetArrayDataReference(cy), z0 = ref MemoryMarshal.GetArrayDataReference(cz), q0 = ref MemoryMarshal.GetArrayDataReference(cq);
                Vector256<float> vx = Vector256.Create(px), vy = Vector256.Create(py), vz = Vector256.Create(pz), one = Vector256<float>.One, inv = Vector256.Create(h2);
                Vector256<float> ax = Vector256<float>.Zero, ay = ax, az = ax, mine = Vector256.Create(ct != null ? own : 1);
                for (int a = 0; a < count; a += Lanes)
                {
                    var dx = vx - Vector256.LoadUnsafe(ref x0, (nuint)a);
                    var dy = vy - Vector256.LoadUnsafe(ref y0, (nuint)a);
                    var dz = vz - Vector256.LoadUnsafe(ref z0, (nuint)a);
                    var u = one - (dx * dx + dy * dy + dz * dz) * inv;
                    u &= Vector256.GreaterThan(u, Vector256<float>.Zero);
                    u *= u * Vector256.LoadUnsafe(ref q0, (nuint)a);
                    if (ct != null) u *= mine + Vector256.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(ct), (nuint)a);
                    ax += u * dx;
                    ay += u * dy;
                    az += u * dz;
                }

                ax.CopyTo(x);
                ay.CopyTo(y);
                az.CopyTo(z);
                (sx, sy, sz) = (Sum(x), Sum(y), Sum(z));
                return;
            }
#endif
            for (int a = 0; a < count; a++)
            {
                float dx = px - cx[a], dy = py - cy[a], dz = pz - cz[a], u = 1 - (dx * dx + dy * dy + dz * dz) * h2;
                if (!(u > 0)) continue;
                u *= u * cq[a];
                if (ct != null) u *= own + ct[a];
                int lane = a % Lanes;
                x[lane] += u * dx;
                y[lane] += u * dy;
                z[lane] += u * dz;
            }

            (sx, sy, sz) = (Sum(x), Sum(y), Sum(z));
        }
    }
}
