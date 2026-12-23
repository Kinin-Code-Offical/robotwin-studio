using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Jobs
{
    public static partial class StressJob
    {
        /// <summary>[darbe-yuku] What a blow did to a part, in words for its report.</summary>
        internal readonly struct BlowTold
        {
            public BlowTold(string words) => Words = words;

            public readonly string Words;
        }

        /// <summary>[darbe-yuku] How each blow pressed through time where the part struck gave way to it, by the body struck and when.</summary>
        internal sealed class BlowBook
        {
            private readonly System.Collections.Concurrent.ConcurrentDictionary<(string, long), Course> _pressed = new System.Collections.Concurrent.ConcurrentDictionary<(string, long), Course>();

            private static (string, long) Key(in LoadSample.Blow b) => (b.By ?? string.Empty, (long)Math.Round(b.At * 1e7));

            internal void Keep(in LoadSample.Blow b, Course course) => _pressed[Key(b)] = course;

            internal Course? Of(in LoadSample.Blow b) => b.By != null && _pressed.TryGetValue(Key(b), out var c) ? c : null;
        }

        /// <summary>One blow's push through time: its share of its rigid peak, and how far each mode is ahead of that share held.</summary>
        internal sealed class Course
        {
            private const int MostSteps = 200000, MostRows = 40000;

            private readonly double _from, _lasts;
            private readonly double[] _own, _held;   // each mode's ω, and where the peak held would keep it
            private readonly List<double[]>? _rows;   // marched while it is pressed: share, then each mode's way
            private readonly double _every;

            // [render-bellek] from the last row on nothing presses and each mode swings by itself: where it was then and its speed over ω say
            // the rest. Kept row by row to the end, a drone's 49 blows held 2.1 GB
            private double[] _way = Array.Empty<double>(), _speed = Array.Empty<double>();
            private bool _free;
            private int _freed;   // the row they stand at

            /// <summary>How many numbers it keeps.</summary>
            internal long Kept => (long)(_rows?.Count ?? 0) * (_own.Length + 1);

            /// <summary>Half a sine, whatever the part does.</summary>
            public Course(double from, double lasts, double[] own, double[] held)
            {
                (_from, _lasts, _own, _held) = (from, lasts, own, held);
                (Peak, Pressed, Until) = (1, lasts, from + lasts);
            }

            /// <summary>
            /// The part struck itself: a mass that comes at <paramref name="speed"/> on the contact's spring (the one that gives a rigid part
            /// its half a sine) in series with the part, its modes going with it and the rest of its give at once.
            /// </summary>
            public Course(double from, double lasts, double[] own, double[] held, double speed, double mass, double force, double give, double spring = 0, double back = double.NaN)
                : this(from, lasts, own, held)
            {
                int n = own.Length;
                var p = new double[n];   // the mode's share of a newton there: q̈ + ω²q = p·F
                if (!(spring > 0)) spring = force * force / (mass * speed * speed);
                double modal = 0, light = 1 / mass, fastest = 0;
                for (int i = 0; i < n; i++)
                {
                    p[i] = held[i] * own[i] * own[i] / force;
                    modal += p[i] * p[i] / (own[i] * own[i]);
                    light += p[i] * p[i];
                    fastest = Math.Max(fastest, own[i]);
                }

                double k = 1 / (1 / spring + Math.Max(0, give - modal));
                // what does not come back (the rigid push's own: it passed (1 + e)·m·v): the spring lets go stiffer, from where it was squeezed to
                back = Math.Max(0.2, Math.Min(1, double.IsNaN(back) ? lasts * 2 / Math.PI * force / (mass * speed) - 1 : back));
                double squeezed = 0;
                fastest = Math.Max(fastest, Math.Sqrt(k * light) / back);
                double until = 2 * Math.PI * Math.Sqrt(mass * (1 / spring + Math.Max(give, modal))) + (n > 0 ? 2 * Math.PI / own[0] : 0), h = 2 * Math.PI / fastest / 40;
                int steps = (int)Math.Min(MostSteps, Math.Ceiling(until / h)), keep = 1 + (steps - 1) / MostRows;
                _rows = new List<double[]> { new double[n + 1] };
                _every = keep * h;
                double x = 0, v = speed, most = 0, pressed = 0, passed = 0, reach = 0;
                bool touched = false;
                var q = new double[n];
                var qd = new double[n];
                for (int s = 1; s <= steps; s++)
                {
                    double deep = x;
                    for (int i = 0; i < n; i++) deep -= p[i] * q[i];
                    squeezed = Math.Max(squeezed, deep);
                    double f = k * Math.Max(0, Math.Min(deep, (deep - (1 - back * back) * squeezed) / (back * back)));
                    most = Math.Max(most, f);
                    if (f > 0) pressed += h;
                    touched |= f > 0;
                    passed += f * h;
                    v -= f / mass * h;
                    x += v * h;
                    for (int i = 0; i < n; i++)
                    {
                        qd[i] += (p[i] * f - own[i] * own[i] * q[i]) * h;
                        q[i] += qd[i] * h;
                    }

                    // it goes, and the part's swing does not reach it again
                    if (_free && f == 0 && v <= 0 && x + reach < (1 - back * back) * squeezed) break;
                    if (s % keep != 0) continue;
                    if (Put(s / keep, f / force, touched, q, qd, h))
                    {
                        reach = 0;
                        for (int i = 0; i < n; i++) reach += 1.1 * Math.Abs(p[i]) * (own[i] > 0 ? Math.Sqrt(_way[i] * _way[i] + _speed[i] * _speed[i]) : double.PositiveInfinity);
                    }

                    touched = false;
                }

                (Peak, Pressed, Until) = (most / force, pressed, from + steps * h);
                Passed = passed / force;
            }

            /// <summary>
            /// Another part's blow passed on: as long and as soft as that part's give made it, with the momentum this load had of it.
            /// </summary>
            public Course(double from, double lasts, double[] own, double[] held, Course given)
                : this(from, lasts, own, held)
            {
                int n = own.Length;
                double share = lasts * 2 / Math.PI / Math.Max(1e-300, given.Passed), fastest = n > 0 ? own.Max() : 0;
                double until = given.Until - given._from + (n > 0 && own[0] > 0 ? 2 * Math.PI / own[0] : 0);
                double h = Math.Min(given._every, fastest > 0 ? 2 * Math.PI / fastest / 40 : double.PositiveInfinity);
                int steps = (int)Math.Min(MostSteps, Math.Ceiling(until / h)), keep = 1 + (steps - 1) / MostRows;
                _rows = new List<double[]> { new double[n + 1] };
                _every = keep * h;
                bool touched = false;
                var q = new double[n];
                var qd = new double[n];
                for (int s = 1; s <= steps; s++)
                {
                    double f = share * given.Share(s * h);
                    touched |= f > 0;
                    for (int i = 0; i < n; i++)
                    {
                        qd[i] += own[i] * own[i] * (held[i] * f - q[i]) * h;
                        q[i] += qd[i] * h;
                    }

                    if (s % keep != 0) continue;
                    Put(s / keep, f, touched, q, qd, h);
                    if (_free && s * h >= (given._rows?.Count ?? 0) * given._every) break;
                    touched = false;
                }

                (Peak, Pressed, Until) = (share * given.Peak, given.Pressed, from + steps * h);
            }

            /// <summary>A row of the march; true when the push is over since the last and what follows needs none.</summary>
            private bool Put(int row, double share, bool touched, double[] q, double[] qd, double h)
            {
                int n = _own.Length;
                if (_free && !touched) return false;
                for (int k = _rows!.Count; k < row; k++)
                {
                    var between = new double[n + 1];
                    for (int i = 0; i < n; i++) between[i + 1] = Swing(i, (k - _freed) * _every);
                    _rows.Add(between);
                }

                var now = new double[n + 1];
                now[0] = share;
                Array.Copy(q, 0, now, 1, n);
                _rows.Add(now);
                if (_way.Length != n) (_way, _speed) = (new double[n], new double[n]);
                _freed = row;
                for (int i = 0; i < n; i++)
                {
                    // the speed of the march is half a step behind the way
                    double speed = qd[i] - _own[i] * _own[i] * q[i] * h / 2;
                    (_way[i], _speed[i]) = (q[i], _own[i] > 0 ? speed / _own[i] : speed);
                }

                return _free = !touched;
            }

            /// <summary>A mode's way <paramref name="since"/> the last row, with nothing pressing.</summary>
            private double Swing(int i, double since) =>
                _own[i] > 0 ? _way[i] * Math.Cos(_own[i] * since) + _speed[i] * Math.Sin(_own[i] * since) : _way[i] + _speed[i] * since;

            /// <summary>Adds each mode's way to <paramref name="into"/>, <paramref name="r"/> rows after the start; its share of the rigid peak then.</summary>
            private double Stand(double r, double[] into, int at)
            {
                int last = _rows!.Count - 1;
                if (r >= last)
                {
                    for (int i = 0; i < _own.Length; i++) into[at + i] += Swing(i, (r - last) * _every);
                    return r == last ? _rows[last][0] : 0;
                }

                int k = (int)r;
                double u = r - k;
                double[] a = _rows[k], b = _rows[k + 1];
                for (int i = 0; i < _own.Length; i++) into[at + i] += a[i + 1] + (b[i + 1] - a[i + 1]) * u;
                return a[0] + (b[0] - a[0]) * u;
            }

            /// <summary>Its share of the rigid peak <paramref name="since"/> its start.</summary>
            private double Share(double since)
            {
                double r = since / _every;
                if (_rows == null || !(r > 0) || r >= _rows.Count - 1) return 0;
                int k = (int)r;
                return _rows[k][0] + (_rows[k + 1][0] - _rows[k][0]) * (r - k);
            }

            /// <summary>The momentum it passed, over its rigid peak (s).</summary>
            private double Passed { get; }

            /// <summary>Its largest share of the rigid peak, how long it presses (s) and when there is no more of it to look at.</summary>
            public double Peak { get; }

            public double Pressed { get; }
            public double Until { get; }

            /// <summary>Adds the share and the modes' ways ahead of it at <paramref name="t"/> to <paramref name="into"/>, the share at <paramref name="at"/>, the modes from <paramref name="modes"/>.</summary>
            public void At(double t, double[] into, int at, int modes)
            {
                double since = t - _from;
                if (_rows == null)
                {
                    double g = into[at] = LoadSample.Pulse(since, _lasts);
                    for (int i = 0; i < _own.Length; i++) into[modes + i] += _held[i] * (BlowResponse.Swung(_own[i], _lasts, since) - g);
                    return;
                }

                double r = since / _every;
                if (!(r > 0)) return;
                double share = into[at] = Stand(r, into, modes);
                for (int i = 0; i < _own.Length; i++) into[modes + i] -= _held[i] * share;
            }

            /// <summary>Its share of the rigid peak and each mode's way <paramref name="since"/> the hardest blow's start; false before it starts.</summary>
            public bool Raw(double since, out double share, out double[] ways)
            {
                share = 0;
                ways = Array.Empty<double>();
                double r = (since - _from) / _every;
                if (_rows == null || !(r > 0)) return false;
                ways = new double[_own.Length];
                share = Stand(r, ways, 0);
                return true;
            }

            /// <summary>The moments a marched part holds most: the tops of the energy in its modes and its push.</summary>
            public IEnumerable<double> Tops()
            {
                if (_rows == null) yield break;
                double Energy(double[] row)
                {
                    double e = row[0] * row[0] * 1e-12;
                    for (int i = 0; i < _own.Length; i++) e += _own[i] * _own[i] * row[i + 1] * row[i + 1];
                    return e;
                }

                // past the last row the modes turn on, each by its own angle a row
                int n = _own.Length, rows = (int)Math.Floor((Until - _from) / _every * (1 + 1e-12));
                double[] turned = new double[n + 1], ahead = (double[])_speed.Clone(), cos = new double[n], sin = new double[n];
                Array.Copy(_way, 0, turned, 1, n);
                for (int i = 0; i < n; i++) (cos[i], sin[i]) = (Math.Cos(_own[i] * _every), Math.Sin(_own[i] * _every));
                double[] Row(int k)
                {
                    if (k < _rows.Count) return _rows[k];
                    for (int i = 0; i < n; i++) (turned[i + 1], ahead[i]) = (turned[i + 1] * cos[i] + ahead[i] * sin[i], ahead[i] * cos[i] - turned[i + 1] * sin[i]);
                    return turned;
                }

                var tops = new List<(double E, int K)>();
                double was = 0, now = Energy(_rows[0]);
                for (int k = 0; k < rows; k++)
                {
                    double next = Energy(Row(k + 1));
                    if (now >= was && now > next) tops.Add((now, k));
                    (was, now) = (now, next);
                }

                foreach (var (_, k) in tops.OrderByDescending(x => x.E).Take(300)) yield return _from + k * _every;
            }
        }

        /// <summary>
        /// [darbe-yuku] A part under a blow: each share of it half a sine of its own length, the part answering with its own modes.
        /// A push as short as a mode's swing strains the part up to 1.8 times as the same push held would, one much shorter less; and
        /// the part goes on swinging when the push is over. The strain at a moment is that of the loads as they stand, plus what
        /// each mode is ahead of them or behind (mode acceleration: the modes left out answer at once). The moment its largest
        /// stress is largest is given as loads with the part's swing (<see cref="SwingLoad"/>), a static problem again.
        /// </summary>
        internal sealed class BlowResponse
        {
            /// <summary>A push this many of a mode's swings long finds it standing as under a push held (half a sine of three: within a tenth).</summary>
            internal const double Slow = 3;

            /// <summary>How much lower a part's first frequency may be than the smooth shapes say (walls and arms bend easier).</summary>
            private const double Softer = 2;

            /// <summary>How near a mode's frequency squared is brought: a blow's strain changes by less.</summary>
            private const double Near = 1e-3;

            /// <summary>The share of the frequency asked for that will do.</summary>
            private const double Enough = 0.8;

            /// <summary>A part that keeps this much of a rigid one's push is as good as rigid.</summary>
            internal const double Stiff = 0.9;

            private const int MostModes = 40;

            /// <summary>Told how far its modes are, while they are looked for.</summary>
            public Action<double>? Progress { get; set; }

            internal const int MostMoments = 600;

            private readonly TetMesh _mesh;
            private readonly ElasticModel _model;
            private readonly bool _free;
            private readonly double _yield;
            private readonly bool[] _fixed;
            private readonly CancellationToken _cancel;
            private readonly object _gate = new object();
            private ModalResult? _modes;
            private double[][]? _strained;   // each mode's stresses
            private double _asked;           // the frequency they were asked up to
            private double[]? _smooth;       // its frequencies from above

            /// <param name="many">Other parts' are kept beside it (parts joined together): its factor then takes no more room than a narrow part's.</param>
            public BlowResponse(Solid solid, TetMesh mesh, ElasticModel model, bool free, Func<TetMesh, ElasticModel> on, double yield, AnalysisSettings s, CancellationToken cancel, bool many = false)
            {
                if (many) model.MostFactor = Numerics.SkylineCholesky.MaxEntries;
                // the modes a blow wakes are the part's long waves: where its mesh is too wide to factor, a coarser one has them as well
                for (int cells = 700; !model.PrepareDirect(free, cancel, s.Cores) && cells > 150; cells /= 2)
                {
                    var size = solid.Bounds.Size;
                    var coarse = TetMesh.FromSolid(solid, Math.Pow(Math.Max(1e-12, size.X * size.Y * size.Z) / cells, 1.0 / 3), 2);
                    if (coarse.Elements.Count == 0 || coarse.Nodes.Count >= mesh.Nodes.Count) continue;
                    (mesh, model) = (coarse, on(coarse));
                    if (many) model.MostFactor = Numerics.SkylineCholesky.MaxEntries;
                }

                _mesh = mesh;
                _model = model;
                _free = free && !model.HasUserSupports;
                _fixed = _free ? model.ThreeTwoOne() : model.Fixed;
                _yield = yield;
                _cancel = cancel;
            }

            public ElasticModel Beside() => _model.Beside();

            /// <summary>[render-bellek] Its model with the factor it has, where that is of <paramref name="mesh"/> and held the same way (null: another).</summary>
            public ElasticModel? Factored(TetMesh mesh, bool relief) => ReferenceEquals(_mesh, mesh) && _free == (relief && !_model.HasUserSupports) ? _model.Beside() : null;

            /// <summary>
            /// [montaj-kipleri] The part with its modes (null: rigid to the blow, though strained by what its joints pass), and a newton and a
            /// newton metre along each axis at each of its joints.
            /// </summary>
            public Anchored Anchored(Vec3[] places, ModalResult? modes) =>
                new Anchored(this, modes, modes?.Frequencies.Select(f => 2 * Math.PI * f).ToArray() ?? Array.Empty<double>(), places.Select(p => At(p, modes)).ToArray());

            /// <summary>The modes a push that long may find still swinging (null: it finds the part rigid).</summary>
            public ModalResult? ModesFor(double lasts) => Modes(lasts).Modes;

            /// <summary>Places nearer than this are one to a joint's load (m): what it is off by goes into the load's moment.</summary>
            internal const double SamePlace = 1e-5;

            private readonly List<(Vec3 Place, int Modes, HeldLoad Held)> _at = new List<(Vec3, int, HeldLoad)>();

            /// <summary>
            /// [render-bellek] A newton and a newton metre along each axis at a joint's place. A joint gives a few micrometres under a blow, and each
            /// blow's place was solved and kept as another: six fields the size of the part, every time (a drone's motors had 22 of them for their two).
            /// </summary>
            private HeldLoad At(Vec3 place, ModalResult? modes)
            {
                int count = modes?.Frequencies.Count ?? 0;
                lock (_at)
                    foreach (var (there, its, made) in _at)
                        if (its == count && (there - place).Length < SamePlace) return made;
                var cases = new FemLoadCase[6];
                for (int c = 0; c < 6; c++)
                {
                    var axis = c % 3 == 0 ? Vec3.UnitX : c % 3 == 1 ? Vec3.UnitY : Vec3.UnitZ;
                    cases[c] = new FemLoadCase { InertiaRelief = _free };
                    cases[c].Joints.Add(new JointLoad(place, c < 3 ? axis : Vec3.Zero, c < 3 ? Vec3.Zero : axis));
                }

                var held = Held(cases, modes);
                held.Place = place;
                lock (_at) _at.Add((place, count, held));
                return held;
            }

            /// <summary>A newton of a face's push (<paramref name="force"/>: the whole of it as given), held still.</summary>
            public HeldLoad HeldBy(TouchLoad touch, double force, ModalResult? modes)
            {
                var lc = new FemLoadCase { InertiaRelief = _free };
                lc.Touches.Add(touch.Times(1 / force));
                return Held(new[] { lc }, modes);
            }

            private HeldLoad Held(FemLoadCase[] cases, ModalResult? modes)
            {
                int n = cases.Length;
                var held = new HeldLoad { Force = new double[n][], Moved = new double[n][], Taken = new double[n][], Stress = new double[n][] };
                System.Threading.Tasks.Parallel.For(0, n, c =>
                {
                    var em = _model.Beside();
                    em.ThermalStrain = 0;
                    var f = held.Force[c] = em.LoadVector(cases[c], out _, out _);
                    var u = held.Moved[c] = em.Moved(f, _fixed, _cancel, out _);
                    held.Stress[c] = em.StressOf(u).Stress;
                    var taken = held.Taken[c] = new double[modes?.Shapes.Count ?? 0];
                    for (int i = 0; i < taken.Length; i++)
                    {
                        var shape = modes!.Shapes[i];
                        for (int d = 0; d < f.Length; d++) taken[i] += shape[d] * f[d];
                    }
                });
                return held;
            }

            /// <summary>The stress of these loads on the part held (or falling with them).</summary>
            public double[] StressOf(ElasticModel em, LoadSample loads) =>
                em.StressOf(em.Moved(em.LoadVector(CaseOf(loads, _free, joints: true), out _, out _), _fixed, _cancel, out _)).Stress;

            private ModalResult? _strainedOf;
            private double[][]? _strainedIn;

            private double[][] Strains(ModalResult modes)
            {
                var to = new double[modes.Shapes.Count][];
                System.Threading.Tasks.Parallel.For(0, to.Length, i =>
                {
                    var bare = _model.Beside();
                    bare.ThermalStrain = 0;
                    to[i] = bare.StressOf(Array.ConvertAll(modes.Shapes[i], v => (double)v)).Stress;
                });
                return to;
            }

            /// <summary>The stress each of these modes has, gone by one.</summary>
            public double[][] ModeStress(ModalResult? modes)
            {
                if (modes == null) return Array.Empty<double[]>();
                lock (_at)
                {
                    if (!ReferenceEquals(_strainedOf, modes))
                    {
                        (_strainedOf, _strainedIn) = (modes, Strains(modes));
                    }

                    return _strainedIn!;
                }
            }

            /// <summary>How the part swings where its modes are ahead of the loads by what stands in <paramref name="shares"/> from <paramref name="from"/> on.</summary>
            public SwingLoad Swing(ModalResult modes, double[] shares, int from)
            {
                var a = new double[3 * _mesh.Nodes.Count];
                for (int i = 0; i < modes.Shapes.Count; i++)
                {
                    double w = 2 * Math.PI * modes.Frequencies[i], q = -w * w * shares[from + i];
                    var shape = modes.Shapes[i];
                    for (int d = 0; d < a.Length; d++) a[d] += q * shape[d];
                }

                return new SwingLoad(_mesh, a);
            }

            /// <summary>The part's modes up to the ones a push of <paramref name="lasts"/> finds still, and the stress each has.</summary>
            private (ModalResult? Modes, double[][] Strained) Modes(double lasts)
            {
                lock (_gate)
                {
                    double top = Slow / lasts;
                    int start = 4;
                    if (_modes == null && _free)
                    {
                        _smooth ??= _model.FrequenciesAtMost(_cancel);
                        if (_smooth.Length > 0 && _smooth[0] > Softer * top) return (null, Array.Empty<double[]>());   // a compact part under a blow long for it: a steel ball's first mode is at 83 kHz
                        start = Math.Min(MostModes, Math.Max(4, _smooth.Count(f => f < top) + 2));
                    }

                    for (int count = start; _modes == null || _asked < Enough * top;)
                    {
                        if (_modes != null)
                        {
                            // a thin sheet under a short blow has hundreds under that: those past the ones found answer at once
                            double more = Math.Ceiling(_modes.Frequencies.Count * Math.Pow(top / _asked, 1.5)) + 2;
                            if (more > MostModes && _modes.Frequencies.Count >= MostModes / 2 || _modes.Frequencies.Count >= MostModes) break;
                            count = (int)Math.Min(MostModes, Math.Max(_modes.Frequencies.Count + 4, more));
                        }

                        var m = _model.NaturalFrequencies(count, _free ? null : _model.Fixed, _free, _cancel, Progress, Near, _modes);
                        _asked = m.Frequencies.Count < count ? double.PositiveInfinity : m.Frequencies[m.Frequencies.Count - 1];
                        _modes = m;
                        _strained = null;
                    }

                    if (_strained == null)
                    {
                        _strained = Strains(_modes);
                    }

                    return (_modes, _strained);
                }
            }

            /// <summary>A moment's blows, what each does to the part held, and how each presses through time.</summary>
            private sealed class Taken
            {
                public (double Time, double From, double Force, double Mass, double Speed)[] Blows = Array.Empty<(double, double, double, double, double)>();
                public double[] Before = Array.Empty<double>(), Own = Array.Empty<double>();
                public double[][] Pushed = Array.Empty<double[]>(), Strained = Array.Empty<double[]>();
                public Course[] Course = Array.Empty<Course>();
                public ModalResult? Modes;
                public double Held;
            }

            /// <summary>Writes how this moment's blows on the part press into <paramref name="book"/>: for the parts joined to it, at moments of their own.</summary>
            public void Keep(ElasticModel em, LoadSample ls, BlowBook book) => Take(em, ls, book);

            private Taken? Take(ElasticModel em, LoadSample ls, BlowBook? book)
            {
                var blows = ls.Blows.Where(b => b.Time > 0 && b.Force.LengthSquared > 0).GroupBy(b => (b.Time, b.From)).Select(g => (g.Key.Time, g.Key.From,
                    Force: g.Where(b => b.Mass > 0).Sum(b => b.Force.Length), Mass: g.Sum(b => b.Mass), Speed: g.Max(b => b.Speed))).OrderBy(b => b.From).ThenBy(b => b.Time).ToArray();
                if (blows.Length == 0) return null;
                double[] Moved(ElasticModel on, LoadSample loads, out double[] f)
                {
                    f = on.LoadVector(CaseOf(loads, _free, joints: true), out _, out _);
                    return on.Moved(f, _fixed, _cancel, out _);
                }

                var before = em.StressOf(Moved(em, ls.After(0, _ => 0), out _)).Stress;
                em.ThermalStrain = 0;   // the blow's own share, and the modes': without what the part's warmth strains
                int parts = blows.Length;
                var pushed = new double[parts][];
                var force = new double[parts][];
                var give = new double[parts];   // how far the part gives under each, the way it is pushed (its work over the push)
                for (int c = 0; c < parts; c++)
                {
                    var u = Moved(em, ls.BlowAlone(blows[c].Time, blows[c].From), out force[c]);
                    pushed[c] = em.StressOf(u).Stress;
                    if (blows[c].Force > 0) give[c] = Product(force[c], u) / (blows[c].Force * blows[c].Force);
                }

                double shortest = blows.Min(b => b.Time), held = 0;
                foreach (var b in blows) held = Math.Max(held, Largest(before, pushed, blows.Select(o => LoadSample.Pulse(b.From + b.Time / 2 - o.From, o.Time)).ToArray()));
                var own = Array.Empty<double>();
                var strained = Array.Empty<double[]>();
                ModalResult? modes = null;
                if (2 * held > HardFrom * _yield)   // what cannot reach a twentieth of its strength however it swings is not asked
                {
                    (modes, strained) = Modes(shortest);
                    own = modes?.Frequencies.Select(f => 2 * Math.PI * f).ToArray() ?? own;
                }

                var course = new Course[parts];
                for (int c = 0; c < parts; c++)
                {
                    var b = blows[c];
                    var at0 = new double[own.Length];
                    for (int i = 0; i < own.Length; i++)
                    {
                        double p = 0;
                        var shape = modes!.Shapes[i];
                        for (int d = 0; d < shape.Length; d++) p += shape[d] * force[c][d];
                        at0[i] = own[i] > 0 ? p / (own[i] * own[i]) : 0;
                    }

                    var its = ls.Blows.First(x => x.Time == b.Time && x.From == b.From && (b.Mass == 0 || x.Mass > 0));
                    if (own.Length > 0 && own[0] > 0 && b.Mass > 0 && b.Speed > 0)
                    {
                        course[c] = new Course(b.From, b.Time, own, at0, b.Speed, b.Mass, b.Force, give[c]);
                        book?.Keep(its, course[c]);
                    }
                    else course[c] = b.Mass == 0 && book?.Of(its) is { } softer && softer.Peak < Stiff ? new Course(b.From, b.Time, own, at0, softer) : new Course(b.From, b.Time, own, at0);
                }

                return new Taken { Blows = blows, Before = before, Pushed = pushed, Own = own, Strained = strained, Modes = modes, Course = course, Held = held };
            }

            public (LoadSample Loads, SwingLoad? Swing, BlowTold? Told) Worst(ElasticModel em, LoadSample ls, BlowBook? book = null)
            {
                if (Take(em, ls, book) is not { } taken) return (ls, null, null);
                var (blows, before, pushed, own, strained, modes, course) = (taken.Blows, taken.Before, taken.Pushed, taken.Own, taken.Strained, taken.Modes, taken.Course);
                int parts = blows.Length;
                double first = blows[0].From, shortest = blows.Min(b => b.Time), held = taken.Held;

                // the moments to look at: from the first push through the last and a swing of the slowest mode after it, and a struck part's own tops
                double fastest = own.Where(w => w * shortest < 2 * Math.PI * Slow).DefaultIfEmpty(0).Max(), until = course.Max(c => c.Until) - first + (own.Length > 0 ? 2 * Math.PI / own[0] : 0);
                double step = Math.Min(shortest / 24, fastest > 0 ? 2 * Math.PI / fastest / 24 : double.PositiveInfinity);
                int even = Math.Max(24, Math.Min(MostMoments, (int)Math.Ceiling(until / step)));
                var moments = Enumerable.Range(1, even).Select(k => first + until * k / even).Concat(course.SelectMany(c => c.Tops())).ToArray();
                var all = new double[parts + own.Length][];
                pushed.CopyTo(all, 0);
                strained.CopyTo(all, parts);
                double[] best = Array.Empty<double>();
                double most = -1, moment = first;
                var reached = new (double Stress, double[] Share)[moments.Length];
                System.Threading.Tasks.Parallel.For(0, moments.Length, k =>
                {
                    if (_cancel.IsCancellationRequested) return;
                    var share = new double[all.Length];
                    for (int c = 0; c < parts; c++) course[c].At(moments[k], share, c, parts);
                    reached[k] = (Largest(before, all, share), share);
                });
                _cancel.ThrowIfCancellationRequested();
                for (int k = 0; k < moments.Length; k++)
                    if (reached[k].Stress > most) (most, moment, best) = (reached[k].Stress, moments[k], reached[k].Share);

                // how the part swings then: each mode's own acceleration, −ω² of what it is ahead of the loads
                SwingLoad? swing = null;
                if (own.Length > 0)
                {
                    var a = new double[3 * _mesh.Nodes.Count];
                    for (int i = 0; i < own.Length; i++)
                    {
                        double q = -own[i] * own[i] * best[parts + i];
                        var shape = modes!.Shapes[i];
                        for (int d = 0; d < a.Length; d++) a[d] += q * shape[d];
                    }

                    swing = new SwingLoad(_mesh, a);
                }

                int hard = 0;
                var pushes = new double[parts];
                for (int c = 0; c < parts; c++)
                {
                    var push = Vec3.Zero;
                    foreach (var b in ls.Blows)
                        if (b.Time == blows[c].Time && b.From == blows[c].From && (b.Mass > 0 || blows[c].Mass == 0)) push += b.Force;
                    pushes[c] = push.Length;
                    if (pushes[c] * course[c].Peak > pushes[hard] * course[hard].Peak) hard = c;
                }

                static string N(double v) => SiValue.Format(v, "N");
                static string S(double v) => SiValue.Format(v, "s");
                string words = modes == null ? $"Darbe: {N(pushes[hard] * course[hard].Peak)}, {S(course[hard].Pressed)}; parça en çok {S(moment - first)} sonra zorlanıyor."
                    : course[hard].Peak > Stiff
                        ? $"Darbe: {N(pushes[hard])}, {S(blows[hard].Time)}; parça en çok {S(moment - first)} sonra zorlanıyor, kendi salınımıyla (ilk kipi {SiValue.Format(modes.Frequencies[0], "Hz")}) aynı yük dursaydı zorlanacağının {most / Math.Max(1e-300, held):0.00} katı."
                        : $"Darbe: {N(pushes[hard] * course[hard].Peak)}, {S(course[hard].Pressed)} (parça esnemese {N(pushes[hard])}, {S(blows[hard].Time)}); parça en çok {S(moment - first)} sonra zorlanıyor, ilk kipi {SiValue.Format(modes.Frequencies[0], "Hz")}.";
                var shareOf = new Dictionary<(double, double), double>();
                for (int c = 0; c < parts; c++) shareOf[(blows[c].Time, blows[c].From)] = best[c];
                return (ls.After(moment, b => shareOf.TryGetValue((b.Time, b.From), out double s) ? s : 0), swing, new BlowTold(words));
            }

            /// <summary>The largest von Mises stress of <paramref name="before"/> and <paramref name="share"/> of each of <paramref name="more"/>.</summary>
            internal static double Largest(double[] before, double[][] more, double[] share)
            {
                double most = 0;
                const int block = 192;   // six a node: kept in the cache
                var s = new double[block];
                for (int from = 0; from < before.Length; from += block)
                {
                    int size = Math.Min(block, before.Length - from);
                    Array.Copy(before, from, s, 0, size);
                    for (int m = 0; m < share.Length; m++)
                    {
                        double c = share[m];
                        if (c == 0) continue;
                        var add = more[m];
                        var by = new System.Numerics.Vector<double>(c);
                        int i = 0, wide = System.Numerics.Vector<double>.Count;
                        for (; i + wide <= size; i += wide) (new System.Numerics.Vector<double>(s, i) + by * new System.Numerics.Vector<double>(add, from + i)).CopyTo(s, i);
                        for (; i < size; i++) s[i] += c * add[from + i];
                    }

                    for (int i = 0; i < size; i += 6)
                    {
                        double x = s[i], y = s[i + 1], z = s[i + 2], a = s[i + 3], b = s[i + 4], d = s[i + 5];
                        most = Math.Max(most, 0.5 * ((x - y) * (x - y) + (y - z) * (y - z) + (z - x) * (z - x)) + 3 * (a * a + b * b + d * d));
                    }
                }

                return Math.Sqrt(most);
            }

            /// <summary>
            /// How far a mode of <paramref name="w"/> (rad/s) has gone at <paramref name="t"/> under half a sine that lasts <paramref name="lasts"/>, as a
            /// share of where its peak held would keep it. No damping: a blow's hardest moment comes within a swing or two.
            /// </summary>
            internal static double Swung(double w, double lasts, double t)
            {
                double big = Math.PI / lasts, r = big / w;
                double From(double x)
                {
                    if (!(x > 0)) return 0;
                    return Math.Abs(r - 1) < 1e-4 ? (Math.Sin(w * x) - w * x * Math.Cos(w * x)) / 2 : (Math.Sin(big * x) - r * Math.Sin(w * x)) / (1 - r * r);
                }

                return From(t) + From(t - lasts);   // half a sine is a sine from its start and another from its end
            }
        }
    }
}
