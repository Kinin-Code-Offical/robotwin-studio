using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [em-alan] The world's magnetic field, superposed from every source in it: each cable carrying a current (its rope's
    /// pieces as straight wires, Biot–Savart's exact field of each, the current from end A to end B as the circuit solves
    /// it), each coil (a solenoid of its turns × current over its height, its winding's mean radius) and each permanent
    /// magnet (a uniformly magnetised cylinder: a sheet current Br/μ0 round its side), all along their parts' own Z axes,
    /// and the Earth's field of the environment. A cable's current feels I·dl × B on each piece from every other source:
    /// two cables pull together with their currents alike and push apart with them opposed, as Ampère found, and a magnet
    /// or a coil is pushed back as much (at its centre, with the twist the pieces' arms give). The magnetometers read the
    /// same field where they sit. A wire's field from the others is kept per ampere where they lie and made again only when
    /// they have moved enough to change its push by a thousandth of its weight (wires at rest cost nothing). Limits: a wire's
    /// own field on itself (its hoop force) is left out; an iron core's gathering of a coil's field is not in it (the coil
    /// is in air); two magnets still meet as magnet and steel; a pair whose largest possible push is under a thousandth of
    /// the lighter wire's weight (far apart or a few milliamps: under what the rope's few constraint passes resolve) is
    /// skipped.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private List<MagnetSource>? _fieldSources;
        private SensingEnvironment? _sensingEnv;
        private static readonly SensingEnvironment DefaultSensing = new SensingEnvironment();

        /// <summary>One cable's current and pieces this step.</summary>
        private sealed class FieldWire
        {
            public CableLink Link = null!;
            public double Current, Effective;   // [darbe-cekme] its mean, and its root mean square with that sign
            public Vec3 Lo, Hi;      // the box round its points, once one has asked for it in this step
            public bool Boxed;
            public double Length;
            public double Weight;    // its whole weight (N)
            public double Core;      // its copper's radius (m)
            public bool FeelsEarth;
            public bool Kept;        // kept as a source of the wire being sorted out
            public int Order;        // its place among this step's field wires
            public readonly List<FieldWire> Near = new List<FieldWire>();
            public readonly List<MagnetSource> Magnets = new List<MagnetSource>();
            public readonly FieldKernel Kernel = new FieldKernel();
        }

        private readonly List<FieldWire> _fieldWires = new List<FieldWire>();
        private readonly Dictionary<string, Vec3> _cableFieldForce = new Dictionary<string, Vec3>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The Earth's field in the world (T; +X east, +Y north, +Z up), from the environment.</summary>
        public Vec3 EarthField
        {
            get
            {
                var (x, y, z) = (_sensingEnv ?? DefaultSensing).MagneticField();
                return new Vec3(x, y, z) * 1e-6;
            }
        }

        /// <summary>The magnetic flux density at <paramref name="p"/> (T, world frame): every cable, coil and magnet, and the Earth's field with <paramref name="earth"/>.</summary>
        public Vec3 MagneticFieldAt(Vec3 p, bool earth = true) => (earth ? EarthField : Vec3.Zero) + SourcesField(p, null);

        /// <summary>The field of the world's cables, coils and magnets at <paramref name="p"/> (T), without the Earth's.</summary>
        public Vec3 MagneticSourcesAt(Vec3 p) => SourcesField(p, null);

        /// <summary>[em-alan] The field's last push on a cable's current (N, the whole wire), zero when it carries none.</summary>
        public Vec3 MagneticForceOnCable(string cableId) => _cableFieldForce.TryGetValue(cableId, out var f) ? f : Vec3.Zero;

        /// <summary>Whether the world has a source of its own (a magnet, a coil or a cable).</summary>
        public bool HasFieldSources => _fieldSources != null || _cables.Count > 0;

        /// <summary>[render-yeni-fizik] Whether it has magnets or coils (a field worth recording through a run; a cable's alone is not).</summary>
        public bool HasMagnetSources => _fieldSources is { Count: > 0 };

        private Vec3 SourcesField(Vec3 p, CableLink? except)
        {
            var b = Vec3.Zero;
            foreach (var c in _cables)
            {
                if (ReferenceEquals(c, except)) continue;
                double i = CableCurrent(c);
                if (i == 0) continue;
                var pts = c.Rope.Points;
                double core = Math.Sqrt(c.Rope.ConductorArea / Math.PI);
                for (int k = 0; k + 1 < pts.Count; k++) b += MagneticField.Segment(pts[k], pts[k + 1], i, p, core);
            }

            if (_fieldSources != null)
                foreach (var m in _fieldSources) b += SourceField(m, p);
            return b;
        }

        private double CableCurrent(CableLink c) => CurrentIn(c).Mean;

        private (double Mean, double Effective) CurrentIn(CableLink c) =>
            _circuit == null || c.Rope.Broken || !_circuit.CableDevices.TryGetValue(c.Cable.Id, out var wire) ? (0, 0) : CurrentOf(wire);

        /// <summary>[darbe-cekme] The current of a wire or a winding over the circuit's steps since the last step of the bodies.</summary>
        private (double Mean, double Effective) CurrentOf(Analog.Devices.Resistor d)
        {
            var i = _booksKept ? _circuitBooks.Carried(d, d.Current) : (Mean: d.Current, Effective: d.Current);
            return double.IsFinite(i.Mean) && double.IsFinite(i.Effective) ? i : (0, 0);
        }

        /// <summary>A magnet's or a coil's sheet current now (ampere-turns a metre, its field along +Z inside).</summary>
        private double Sheet(MagnetSource m) =>
            m.Permanent ? m.Br / MagneticField.Mu0 : m.Coil != null && m.FieldHalf > 0 ? m.Turns * CurrentOf(m.Coil).Mean / (2 * m.FieldHalf) : 0;

        private (Vec3 Centre, Vec3 Axis)? Frame(MagnetSource m)
        {
            if (PoseOf(m.Item) is not { } pose) return null;
            return (m.Item.Body.Position, pose.Orientation.Rotate(new Vec3(0, 0, 1)));
        }

        private Vec3 SourceField(MagnetSource m, Vec3 p)
        {
            double sheet = Sheet(m);
            if (sheet == 0 || !double.IsFinite(sheet) || Frame(m) is not { } f) return Vec3.Zero;
            return MagneticField.Solenoid(f.Centre, f.Axis, m.FieldRadius, m.FieldHalf, sheet, p);
        }

        /// <summary>
        /// [em-alan] A wire's field kernel: its pieces' Gauss points as it lay, and the field there per ampere of each wire
        /// near it (but for the pieces within <see cref="TouchReach"/>, taken each step as they lie) and per unit sheet
        /// current of each magnet and coil, as they lay. The push each step is the currents now times it; it is made again
        /// when they have moved enough to change the push by its floor.
        /// </summary>
        private sealed class FieldKernel
        {
            public readonly List<FieldWire> Sources = new List<FieldWire>();
            public readonly List<MagnetSource> Magnets = new List<MagnetSource>();
            public readonly List<int> Piece = new List<int>();
            public readonly List<Vec3> Share = new List<Vec3>();   // the point's part of dl (its part's dl × its Gauss weight)
            public readonly List<Vec3> Point = new List<Vec3>();
            public readonly List<Vec3[]> PerAmp = new List<Vec3[]>();     // [source][piece]: dl × B summed over its points, per ampere of both
            public readonly List<Vec3[]> PerSheet = new List<Vec3[]>();   // [magnet][piece]: the same per unit sheet current
            public readonly List<Vec3[]> Moment = new List<Vec3[]>();     // [magnet][piece]: Σ point × (dl × B), for the magnet's twist
            public Vec3[] Target = Array.Empty<Vec3>();
            public readonly List<Vec3[]> SourcePoints = new List<Vec3[]>();
            public readonly List<(Vec3 Centre, Vec3 Axis)> MagnetPoses = new List<(Vec3, Vec3)>();
            public double[] Clear = Array.Empty<double>();   // each piece's clearance from the kept sources when made (m)
            public int[] Nearest = Array.Empty<int>();       // each piece's nearest kept source (−1: a magnet or coil)
            public Vec3[] Push = Array.Empty<Vec3>();        // each piece's kept push last step (N)
            public readonly List<(int Piece, int Source, int Segment)> Touch = new List<(int, int, int)>();

            // [perf] each touching piece's push as it was last taken (its first entry in Touch, the push, the points it was
            // taken at: the piece's ends, then each touching segment's, and its gap and length then)
            public readonly List<int> TouchStart = new List<int>();
            public readonly List<Vec3> TouchForce = new List<Vec3>();
            public readonly List<Vec3[]> TouchAt = new List<Vec3[]>();
            public readonly List<double> TouchScale = new List<double>();
            public double[] Reach = Array.Empty<double>();   // [source]: Σ of its near pieces' length / the cores' contact gap (folded in)
            public bool Made;
        }

        private readonly Dictionary<CableLink, FieldWire> _wireOf = new Dictionary<CableLink, FieldWire>();
        private readonly List<FieldWire> _rebuild = new List<FieldWire>();
        private readonly List<(double Bound, FieldWire Wire)> _nearBound = new List<(double, FieldWire)>();
        private readonly Dictionary<MagnetSource, (Vec3 Centre, Vec3 Axis, double Sheet)> _magnetNow = new Dictionary<MagnetSource, (Vec3, Vec3, double)>();
        private double[] _movedOf = new double[8];

        /// <summary>The smallest push (N) a pair is kept for, and a kernel kept to: a thousandth of the wire's weight.</summary>
        private const double FieldFloor = 1e-3;

        /// <summary>
        /// A source's piece nearer than this (m) to a wire's piece is taken each step as it lies (a crossing's field changes
        /// fast with the gap): those within twice it when the kernel is made, and the kernel is made again when another could
        /// have come within it and push it by its floor.
        /// </summary>
        private const double TouchReach = 0.003;

        /// <summary>
        /// The most one straight pass of a source carrying <paramref name="amps"/> can push a piece <paramref name="length"/>
        /// long carrying <paramref name="current"/> at <paramref name="gap"/>: I·ℓ·μ0·I'/(2π·gap), an infinite line's field.
        /// </summary>
        private static double PassPush(double current, double length, double amps, double gap) => Math.Abs(current) * length * 2e-7 * amps / gap;

        /// <summary>
        /// [gecerlilik-uyari] The most a wire's own field could push it where it is folded on itself (not taken): each piece
        /// as one straight pass of the pieces past its neighbours within <see cref="TouchReach"/> twice over, at their gap.
        /// Nought for a wire laid without folds.
        /// </summary>
        public static double SelfPush(IReadOnlyList<Vec3> points, double current, double core)
        {
            double sum = 0;
            int n = points.Count;
            for (int i = 0; i + 1 < n; i++)
            {
                double gap = double.PositiveInfinity;
                for (int j = 0; j + 1 < n; j++)
                {
                    if (Math.Abs(j - i) < 3) continue;   // its own neighbours bend with it: a fold is three pieces off or more
                    gap = Math.Min(gap, MagneticField.DistanceBetweenPieces(points[i], points[i + 1], points[j], points[j + 1]));
                }

                if (gap < 2 * TouchReach) sum += PassPush(current, (points[i + 1] - points[i]).Length, Math.Abs(current), Math.Max(2 * core, gap));
            }

            return sum;
        }

        /// <summary>
        /// What a kernel's folded near pieces could push its wire, at the currents now: each as one straight pass with the
        /// cores touching (0 when they are taken each step).
        /// </summary>
        private static double FoldedReach(FieldWire w)
        {
            var k = w.Kernel;
            double most = 0;
            for (int s = 0; s < k.Reach.Length; s++) most += Math.Abs(w.Effective) * 2e-7 * Math.Abs(k.Sources[s].Effective) * k.Reach[s];
            return most;
        }

        /// <summary>
        /// [em-alan] The field's push on every cable that carries a current, put on its rope's particles (its plugs' share on
        /// the parts they sit in), and back on the magnets and coils. Before the ropes step: they move with it this step.
        /// </summary>
        private void StepField()
        {
            _cableFieldForce.Clear();
            if (_cables.Count == 0) return;
            _fieldWires.Clear();
            foreach (var c in _cables)
            {
                var (i, effective) = CurrentIn(c);
                var rope = c.Rope;
                if (i == 0 && effective == 0)
                {
                    rope.ExternalLoad = null;
                    continue;
                }

                if (!_wireOf.TryGetValue(c, out var w)) _wireOf[c] = w = new FieldWire { Link = c };
                (w.Current, w.Effective) = (i, effective);
                w.Order = _fieldWires.Count;
                w.Boxed = false;
                w.Length = rope.Length;
                w.Weight = 9.81 * rope.LinearDensity * rope.Length;
                w.Core = Math.Sqrt(rope.ConductorArea / Math.PI);
                _fieldWires.Add(w);
            }

            if (_fieldWires.Count == 0) return;
            _magnetNow.Clear();
            if (_fieldSources != null)
                foreach (var m in _fieldSources)
                {
                    double sheet = Sheet(m);
                    if (sheet != 0 && double.IsFinite(sheet) && Frame(m) is { } f) _magnetNow[m] = (f.Centre, f.Axis, sheet);
                }

            var earth = EarthField;
            double earthB = earth.Length;
            _rebuild.Clear();
            foreach (var w in _fieldWires)
            {
                double floor = FieldFloor * w.Weight;
                // the sources that can matter to it: their largest field anywhere along it (every piece of theirs at the
                // boxes' gap), times its current and length
                w.Near.Clear();
                // [em-alan] the most each can push it: its pieces all at the boxes' gap, or one straight pass of it along the
                // whole wire with their cores touching, whichever is less; those that together could not push it by a
                // quarter of its floor are left out, the weakest first (a rover's signal wires along each other)
                _nearBound.Clear();
                foreach (var o in _fieldWires)
                {
                    if (ReferenceEquals(o, w)) continue;
                    // [seri-kisim] with their cores touching all along: under it (a signal wire's milliamperes) where they lie does not matter
                    double least = FieldFloor * Math.Min(w.Weight, o.Weight);
                    if (Math.Abs(w.Effective) * w.Length * (2e-7 * Math.Abs(o.Effective) / (w.Core + o.Core)) < least) continue;
                    Box(w);
                    Box(o);
                    double d = Math.Max(w.Core + o.Core, Gap(w.Lo, w.Hi, o.Lo, o.Hi));
                    double bound = Math.Abs(w.Effective) * w.Length * Math.Min(1e-7 * Math.Abs(o.Effective) * o.Length / (d * d), 2e-7 * Math.Abs(o.Effective) / d);
                    if (bound >= least) _nearBound.Add((bound, o));
                }

                _nearBound.Sort((x, y) => x.Bound.CompareTo(y.Bound));
                double left = 0;
                foreach (var (bound, o) in _nearBound)
                {
                    left += bound;
                    o.Kept = left >= 0.25 * floor;
                }

                foreach (var (_, o) in _nearBound)
                    if (o.Kept) w.Near.Add(o);
                if (w.Near.Count > 1) w.Near.Sort((x, y) => x.Order.CompareTo(y.Order));   // in the wires' order, as the kernel keeps them

                w.Magnets.Clear();
                foreach (var kv in _magnetNow)
                {
                    var m = kv.Key;
                    if (Math.Abs(w.Current) * w.Length * (MagneticField.Mu0 * Math.Abs(kv.Value.Sheet)) < floor) continue;
                    Box(w);
                    double size = Math.Sqrt(m.FieldRadius * m.FieldRadius + m.FieldHalf * m.FieldHalf);
                    double d = Math.Max(w.Core, Gap(w.Lo, w.Hi, kv.Value.Centre - new Vec3(size, size, size), kv.Value.Centre + new Vec3(size, size, size)));
                    double sheet = Math.Abs(kv.Value.Sheet);
                    double moment = sheet * Math.PI * m.FieldRadius * m.FieldRadius * 2 * m.FieldHalf;
                    double bound = Math.Min(MagneticField.Mu0 * sheet, 2e-7 * moment / (d * d * d));
                    if (Math.Abs(w.Current) * w.Length * bound >= floor) w.Magnets.Add(m);
                }

                w.FeelsEarth = Math.Abs(w.Current) * w.Length * earthB >= floor;
                if (w.Near.Count == 0 && w.Magnets.Count == 0)
                {
                    w.Kernel.Made = false;
                    continue;
                }

                if (Stale(w, floor)) _rebuild.Add(w);
            }

            if (_rebuild.Count > 1 && WorkTeam.Shared.Workers > 0) WorkTeam.Each(_rebuild.Count, i => MakeKernel(_rebuild[i]));
            else foreach (var w in _rebuild) MakeKernel(w);

            foreach (var w in _fieldWires)
            {
                var rope = w.Link.Rope;
                var pts = rope.Points;
                int count = pts.Count;
                bool kernel = w.Near.Count > 0 || w.Magnets.Count > 0;
                if (!kernel && !w.FeelsEarth)
                {
                    rope.ExternalLoad = null;
                    continue;
                }

                var load = rope.ExternalLoad ?? new Vec3[count];
                Array.Clear(load, 0, count);
                var total = Vec3.Zero;
                if (kernel)
                {
                    var k = w.Kernel;
                    int pieces = k.Clear.Length;
                    for (int piece = 0; piece < pieces; piece++)
                    {
                        var f = Vec3.Zero;
                        for (int s = 0; s < k.Sources.Count; s++) f += k.PerAmp[s][piece] * k.Sources[s].Effective;
                        f *= w.Effective;
                        for (int s = 0; s < k.Magnets.Count; s++) f += k.PerSheet[s][piece] * (_magnetNow[k.Magnets[s]].Sheet * w.Current);
                        load[piece] += f * 0.5;
                        load[piece + 1] += f * 0.5;
                        k.Push[piece] = f;
                        total += f;
                    }

                    // the magnets and coils are pushed back as much (the field's force on a current is mutual), with the twist
                    // of the pieces' arms about their centres: Σ (point − centre) × (−f)
                    for (int s = 0; s < k.Magnets.Count; s++)
                    {
                        var body = k.Magnets[s].Item.Body;
                        if (body.IsStatic) continue;
                        double scale = _magnetNow[k.Magnets[s]].Sheet * w.Current;
                        var force = Vec3.Zero;
                        var moment = Vec3.Zero;
                        for (int piece = 0; piece < pieces; piece++)
                        {
                            force += k.PerSheet[s][piece];
                            moment += k.Moment[s][piece];
                        }

                        force *= scale;
                        moment *= scale;
                        body.AddForce(-force);
                        body.AddTorque(-(moment - body.Position.Cross(force)));
                    }

                    total += TouchPush(w, load, FieldFloor * w.Weight);
                }

                if (w.FeelsEarth)
                    for (int n = 0; n + 1 < count; n++)
                    {
                        // a uniform field: I·dl × B exactly
                        var f = (pts[n + 1] - pts[n]).Cross(earth) * w.Current;
                        load[n] += f * 0.5;
                        load[n + 1] += f * 0.5;
                        total += f;
                    }

                // a plug's share goes to the part it sits in; the rope moves the rest
                for (int n = 0; n < count; n++)
                    if (rope.PinnedAt(n)) HandToPlug(n < count / 2 ? rope.A : rope.B, load, n);
                rope.ExternalLoad = load;
                _cableFieldForce[w.Link.Cable.Id] = total;
            }
        }

        /// <summary>
        /// The push of the sources' pieces within <see cref="TouchReach"/> of a wire's pieces, as they lie now: each of its
        /// pieces split until its parts are as short as its gap from them, four Gauss points a part. Into
        /// <paramref name="load"/>; returns the total.
        /// <para>
        /// [perf] A piece's push is taken again only when it could have changed: it depends on where the piece and its
        /// touching segments lie against each other, not on where they are (a drone's wires flying with it), and a move of
        /// δ against each other changes it by at most about push × δ / gap (a turn of them all, push × δ / length). The
        /// pieces are kept while those changes sum under a quarter of the wire's floor, the most changed taken first: the
        /// rule the wire's kernel is kept by. Taken every step, the mini drone's eight wires spent 60 % of its time on it.
        /// [akicilik-olcum] No more than an eighth of them (<see cref="TouchTurns"/>) are taken in one step, the most changed first:
        /// wires shaken against each other went past the quarter every step, and all of them were taken again for a push that
        /// is a hundredth of the wires' weight. A wire at rest is there in eight steps.
        /// </para>
        /// </summary>
        private static Vec3 TouchPush(FieldWire w, Vec3[] load, double floor)
        {
            var k = w.Kernel;
            var pts = w.Link.Rope.Points;
            if (k.TouchStart.Count == 0 && k.Touch.Count > 0)
            {
                for (int at = 0; at < k.Touch.Count;)
                {
                    int piece = k.Touch[at].Piece, end = at;
                    while (end < k.Touch.Count && k.Touch[end].Piece == piece) end++;
                    k.TouchStart.Add(at);
                    k.TouchForce.Add(Vec3.Zero);
                    k.TouchAt.Add(new Vec3[2 + 2 * (end - at)]);
                    k.TouchScale.Add(double.NaN);   // not taken yet
                    at = end;
                }
            }

            int groups = k.TouchStart.Count;
            var change = new double[groups];
            double sum = 0;
            bool fresh = false;
            for (int g = 0; g < groups; g++)
            {
                if (double.IsNaN(k.TouchScale[g]))
                {
                    change[g] = double.PositiveInfinity;   // not taken yet: taken now
                    fresh = true;
                    continue;
                }

                int at = k.TouchStart[g], end = g + 1 < groups ? k.TouchStart[g + 1] : k.Touch.Count;
                int piece = k.Touch[at].Piece;
                var was = k.TouchAt[g];
                var shift = pts[piece] - was[0];
                double moved = (pts[piece + 1] - was[1] - shift).LengthSquared;
                for (int x = at; x < end; x++)
                {
                    var src = k.Sources[k.Touch[x].Source].Link.Rope.Points;
                    int j = k.Touch[x].Segment, slot = 2 + 2 * (x - at);
                    moved = Math.Max(moved, Math.Max((src[j] - was[slot] - shift).LengthSquared, (src[j + 1] - was[slot + 1] - shift).LengthSquared));
                }

                // no more than it could push at all (each touching segment one straight pass with the cores touching) and
                // what it pushed: the push cannot change by more than that, however its gap went
                double most = k.TouchForce[g].Length;
                double len = (pts[piece + 1] - pts[piece]).Length;
                for (int x = at; x < end; x++)
                {
                    var o = k.Sources[k.Touch[x].Source];
                    most += PassPush(w.Effective, len, Math.Abs(o.Effective), w.Core + o.Core);
                }

                change[g] = Math.Min(most, 2 * k.TouchForce[g].Length * Math.Sqrt(moved) / k.TouchScale[g]);
                sum += change[g];
            }

            if (fresh || sum > 0.25 * floor)
            {
                // the most changed first, until what is kept could not have changed by more than a quarter of the floor
                var order = new int[groups];
                for (int g = 0; g < groups; g++) order[g] = g;
                Array.Sort(order, (x, y) => change[y].CompareTo(change[x]) != 0 ? change[y].CompareTo(change[x]) : x.CompareTo(y));
                int turns = Math.Max(2, groups / TouchTurns);
                foreach (int g in order)
                {
                    bool due = double.IsInfinity(change[g]);
                    if (!due && (sum <= 0.25 * floor || turns-- <= 0)) break;   // the rest stay as they were taken
                    if (!due) sum -= change[g];
                    TakeTouch(w, g);
                }
            }

            var total = Vec3.Zero;
            for (int g = 0; g < groups; g++)
            {
                int piece = k.Touch[k.TouchStart[g]].Piece;
                var f = k.TouchForce[g];
                load[piece] += f * 0.5;
                load[piece + 1] += f * 0.5;
                total += f;
            }

            return total;
        }

        /// <summary>A touching piece's push taken where it and its touching segments lie now (<see cref="TouchPush"/>).</summary>
        private static void TakeTouch(FieldWire w, int group)
        {
            var k = w.Kernel;
            var pts = w.Link.Rope.Points;
            int at = k.TouchStart[group], end = group + 1 < k.TouchStart.Count ? k.TouchStart[group + 1] : k.Touch.Count;
            {
                int piece = k.Touch[at].Piece;
                var a = pts[piece];
                var b = pts[piece + 1];
                double len = (b - a).Length;
                double gap = double.PositiveInfinity;
                var was = k.TouchAt[group];
                was[0] = a;
                was[1] = b;
                for (int x = at; x < end; x++)
                {
                    var src = k.Sources[k.Touch[x].Source].Link.Rope.Points;
                    int j = k.Touch[x].Segment;
                    gap = Math.Min(gap, MagneticField.DistanceBetweenPieces(a, b, src[j], src[j + 1]));
                    was[2 + 2 * (x - at)] = src[j];
                    was[3 + 2 * (x - at)] = src[j + 1];
                }

                k.TouchScale[group] = Math.Max(w.Core, Math.Min(Math.Max(gap, w.Core), Math.Max(len, 1e-9)));
                // [perf] each touching segment's field integrated along the piece in parts as short as its own gap from it
                // (the fields add): one crossing segment split every one of up to seventeen others as finely as itself
                var f = Vec3.Zero;
                for (int x = at; x < end; x++)
                {
                    var o = k.Sources[k.Touch[x].Source];
                    var src = o.Link.Rope.Points;
                    int j = k.Touch[x].Segment;
                    int parts = Parts(len, TouchPart * Math.Max(MagneticField.DistanceBetweenPieces(a, b, src[j], src[j + 1]), w.Core));
                    var step = (b - a) / parts;
                    for (int p = 0; p < parts; p++)
                    {
                        var c = a + step * (p + 0.5);
                        var sum = Vec3.Zero;
                        for (int g = 0; g < 4; g++)
                            sum += MagneticField.Segment(src[j], src[j + 1], o.Effective, c + step * (0.5 * MagneticField.GaussX[g]), o.Core) * (0.5 * MagneticField.GaussW[g]);
                        f += step.Cross(sum) * w.Effective;
                    }
                }

                k.TouchForce[group] = f;
            }
        }

        /// <summary>How many steps the touching pieces of a wire in motion are taken again in, at most.</summary>
        private const int TouchTurns = 8;

        /// <summary>
        /// How long a part of a touching piece may be for its gap from the source. The field along it has its poles a gap off the
        /// line: four Gauss points over 2.5 gaps are within 3 in 1000 of it (over one gap, 1 in 100 000), and the push itself is
        /// about a hundredth of the wire's weight.
        /// </summary>
        private const double TouchPart = 2.5;

        /// <summary>How many parts a piece <paramref name="len"/> long is split into for a source <paramref name="gap"/> away: none past its length, at most 64.</summary>
        private static int Parts(double len, double gap) => gap >= len ? 1 : (int)Math.Min(64, Math.Ceiling(len / gap));

        private static void Box(FieldWire w)
        {
            if (w.Boxed) return;
            w.Boxed = true;
            var pts = w.Link.Rope.Points;
            var lo = pts[0];
            var hi = pts[0];
            foreach (var q in pts)
            {
                lo = new Vec3(Math.Min(lo.X, q.X), Math.Min(lo.Y, q.Y), Math.Min(lo.Z, q.Z));
                hi = new Vec3(Math.Max(hi.X, q.X), Math.Max(hi.Y, q.Y), Math.Max(hi.Z, q.Z));
            }

            w.Lo = lo;
            w.Hi = hi;
        }

        /// <summary>The gap (m) between two boxes, zero where they overlap.</summary>
        private static double Gap(Vec3 aLo, Vec3 aHi, Vec3 bLo, Vec3 bHi)
        {
            double dx = Math.Max(0, Math.Max(bLo.X - aHi.X, aLo.X - bHi.X));
            double dy = Math.Max(0, Math.Max(bLo.Y - aHi.Y, aLo.Y - bHi.Y));
            double dz = Math.Max(0, Math.Max(bLo.Z - aHi.Z, aLo.Z - bHi.Z));
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// Whether a wire's kernel must be made again: its sources changed, a source's piece came within
        /// <see cref="TouchReach"/> of one of its pieces outside the ones taken each step, or it and they moved so far that the
        /// kept push (piece by piece) could have changed by its floor.
        /// </summary>
        private bool Stale(FieldWire w, double floor)
        {
            var k = w.Kernel;
            if (!k.Made || k.Sources.Count != w.Near.Count || k.Magnets.Count != w.Magnets.Count) return true;
            for (int s = 0; s < k.Sources.Count; s++)
                if (!ReferenceEquals(k.Sources[s], w.Near[s])) return true;
            for (int s = 0; s < k.Magnets.Count; s++)
                if (!ReferenceEquals(k.Magnets[s], w.Magnets[s])) return true;
            var pts = w.Link.Rope.Points;
            if (pts.Count != k.Target.Length) return true;
            if (_movedOf.Length < k.Sources.Count) _movedOf = new double[k.Sources.Count * 2];
            double magnets = 0;
            // [perf] the pushes between wires go with where they lie against each other: a shift they all share (a drone's
            // wires flying with it) changes none, so the moves are weighed less the wire's own mean shift. Made again at
            // every step otherwise, the mini drone's eight wires spent a third of its time making kernels. With a magnet or a
            // coil the moves are taken as they are (its twist is kept about where it stood).
            var shift = Vec3.Zero;
            if (k.Magnets.Count == 0)
            {
                for (int i = 0; i < pts.Count; i++) shift += pts[i] - k.Target[i];
                shift /= pts.Count;
            }

            for (int s = 0; s < k.Sources.Count; s++) _movedOf[s] = Moved(k.SourcePoints[s], k.Sources[s].Link.Rope.Points, shift);
            for (int s = 0; s < k.Magnets.Count; s++)
            {
                var m = k.Magnets[s];
                var now = _magnetNow[m];
                var was = k.MagnetPoses[s];
                double size = Math.Max(m.FieldRadius, m.FieldHalf);
                magnets = Math.Max(magnets, (now.Centre - was.Centre).Length + (now.Axis - was.Axis).Length * size);
            }

            // each piece's kept push goes as the inverse of its clearance: moved by δ (its own ends and its nearest kept
            // source) it can have changed by push × δ / (clearance − δ); summed along the wire, against the floor. A source
            // that is not its nearest is farther: it moved less than its clearance allows, or it came within reach of it.
            // [em-alan] Coming within reach, or past the clearance, a wire's source can push the piece by at most one
            // straight pass at the gap left: weighed against the floor too, not made again outright. Made again outright,
            // the 20 wires of a rover standing still, carrying a few tens of milliamperes 6 mm apart and pushed a
            // ten-thousandth of their floors, were made again twice a step and took 5 s of compute a simulated second.
            // Near a magnet or a coil the kernel is made again as before.
            double change = 2 * FoldedReach(w);
            if (change > floor) return true;
            double most = 0, amps = 0, core = double.PositiveInfinity;
            for (int s = 0; s < k.Sources.Count; s++)
            {
                most = Math.Max(most, _movedOf[s]);
                amps += Math.Abs(k.Sources[s].Effective);
                core = Math.Min(core, k.Sources[s].Core);
            }

            for (int piece = 0; piece < k.Clear.Length; piece++)
            {
                double own = Math.Max((pts[piece] - k.Target[piece] - shift).Length, (pts[piece + 1] - k.Target[piece + 1] - shift).Length);
                double moved = own + (k.Nearest[piece] >= 0 ? _movedOf[k.Nearest[piece]] : magnets);
                double reach = own + Math.Max(most, magnets);
                double room = k.Clear[piece] - moved;
                // any source moving into its reach: the farthest any moved against its clearance less the reach
                bool within = reach >= k.Clear[piece] - TouchReach && k.Clear[piece] > TouchReach;
                if (within || room <= 0)
                {
                    if (k.Magnets.Count > 0) return true;
                    change += PassPush(w.Effective, (pts[piece + 1] - pts[piece]).Length, amps, Math.Max(w.Core + core, k.Clear[piece] - reach));
                }
                else change += k.Push[piece].Length * moved / room;
                if (change > floor) return true;
            }

            return false;
        }

        private static double Moved(Vec3[] was, IReadOnlyList<Vec3> now, Vec3 shift)
        {
            if (was.Length != now.Count) return double.PositiveInfinity;
            double most = 0;
            for (int i = 0; i < was.Length; i++) most = Math.Max(most, (now[i] - was[i] - shift).LengthSquared);
            return Math.Sqrt(most);
        }

        /// <summary>Makes a wire's kernel where it and its sources lie now (reads the ropes and magnets only: side by side safe).</summary>
        /// <summary>[em-alan] How many wire kernels the run has made (a measure of the field's cost).</summary>
        public int FieldKernelsMade => _kernelsMade;

        private int _kernelsMade;

        private void MakeKernel(FieldWire w)
        {
            System.Threading.Interlocked.Increment(ref _kernelsMade);
            double floor = FieldFloor * w.Weight;
            var k = w.Kernel;
            var keptSources = new List<FieldWire>(k.Sources);
            k.Sources.Clear();
            k.Sources.AddRange(w.Near);
            k.Magnets.Clear();
            k.Magnets.AddRange(w.Magnets);
            k.Piece.Clear();
            k.Share.Clear();
            k.Point.Clear();
            k.SourcePoints.Clear();
            k.MagnetPoses.Clear();
            // [perf] the touching pieces as they were: their pushes are kept if the same pieces touch the same segments of
            // the same sources (the rest of the kernel moved on, they did not)
            var touchWas = new List<(int Piece, int Source, int Segment)>(k.Touch);
            k.Touch.Clear();
            var pts = w.Link.Rope.Points;
            k.Target = new Vec3[pts.Count];
            for (int i = 0; i < pts.Count; i++) k.Target[i] = pts[i];
            foreach (var o in k.Sources)
            {
                var op = o.Link.Rope.Points;
                var copy = new Vec3[op.Count];
                for (int i = 0; i < op.Count; i++) copy[i] = op[i];
                k.SourcePoints.Add(copy);
            }

            foreach (var m in k.Magnets)
            {
                var now = _magnetNow[m];
                k.MagnetPoses.Add((now.Centre, now.Axis));
            }

            int pieces = k.Target.Length - 1;
            if (k.Clear.Length != pieces)
            {
                k.Clear = new double[pieces];
                k.Nearest = new int[pieces];
                k.Push = new Vec3[pieces];
            }

            // [em-alan] the sources' pieces within reach: taken each step if, touching, they could push it by a quarter of
            // its floor; folded into the kernel as they lie if not (the rover's signal and sensor wires, 1 to 300 mA along
            // each other: 1600 pieces taken each step for pushes under a microgram)
            if (k.Reach.Length != k.Sources.Count) k.Reach = new double[k.Sources.Count];
            Array.Clear(k.Reach, 0, k.Reach.Length);
            for (int piece = 0; piece < pieces; piece++)
            {
                var a = k.Target[piece];
                var b = k.Target[piece + 1];
                for (int s = 0; s < k.SourcePoints.Count; s++)
                {
                    var op = k.SourcePoints[s];
                    for (int j = 0; j + 1 < op.Length; j++)
                        if (MagneticField.DistanceBetweenPieces(a, b, op[j], op[j + 1]) < 2 * TouchReach)
                        {
                            k.Reach[s] += (b - a).Length / (w.Core + k.Sources[s].Core);
                            break;
                        }
                }
            }

            bool fold = k.Magnets.Count == 0 && 2 * FoldedReach(w) < 0.25 * floor;
            if (!fold) Array.Clear(k.Reach, 0, k.Reach.Length);

            // each piece: the sources' pieces within reach are taken each step; its clearance from the rest splits it
            // into parts no longer than that, four Gauss points a part
            var touching = new HashSet<(int Piece, int Source, int Segment)>();
            for (int piece = 0; piece < pieces; piece++)
            {
                var a = k.Target[piece];
                var b = k.Target[piece + 1];
                double len = (b - a).Length;
                double clear = double.PositiveInfinity;
                int nearest = -1;
                for (int s = 0; s < k.SourcePoints.Count; s++)
                {
                    var op = k.SourcePoints[s];
                    for (int j = 0; j + 1 < op.Length; j++)
                    {
                        double d = MagneticField.DistanceBetweenPieces(a, b, op[j], op[j + 1]);
                        if (d < 2 * TouchReach && fold) continue;   // folded: neither taken each step nor its clearance
                        if (d < 2 * TouchReach)   // twice the reach: what moves a little stays on its side
                        {
                            k.Touch.Add((piece, s, j));
                            touching.Add((piece, s, j));
                        }
                        else if (d < clear)
                        {
                            clear = d;
                            nearest = s;
                        }
                    }
                }

                var mid = (a + b) * 0.5;
                foreach (var m in k.Magnets)
                {
                    double size = Math.Sqrt(m.FieldRadius * m.FieldRadius + m.FieldHalf * m.FieldHalf);
                    double c = Math.Max((mid - _magnetNow[m].Centre).Length - size - 0.5 * len, w.Core);
                    if (c < clear)
                    {
                        clear = c;
                        nearest = -1;
                    }
                }

                k.Clear[piece] = double.IsInfinity(clear) ? 1 : clear;
                k.Nearest[piece] = nearest;
                k.Push[piece] = Vec3.Zero;
                int parts = Parts(len, Math.Max(k.Clear[piece], w.Core));
                var step = (b - a) / parts;
                for (int p = 0; p < parts; p++)
                {
                    var c = a + step * (p + 0.5);
                    for (int g = 0; g < 4; g++)
                    {
                        k.Point.Add(c + step * (0.5 * MagneticField.GaussX[g]));
                        k.Share.Add(step * (0.5 * MagneticField.GaussW[g]));
                        k.Piece.Add(piece);
                    }
                }
            }

            // each piece's dl × B over its points, per ampere of the source (and of itself): the push is these times the
            // currents, as long as the kernel holds
            k.PerAmp.Clear();
            for (int s = 0; s < k.Sources.Count; s++)
            {
                var op = k.SourcePoints[s];
                double core = k.Sources[s].Core;
                var per = new Vec3[pieces];
                for (int n = 0; n < k.Point.Count; n++)
                {
                    int piece = k.Piece[n];
                    var sum = Vec3.Zero;
                    for (int j = 0; j + 1 < op.Length; j++)
                        if (touching.Count == 0 || !touching.Contains((piece, s, j))) sum += MagneticField.Segment(op[j], op[j + 1], 1, k.Point[n], core);
                    per[piece] += k.Share[n].Cross(sum);
                }

                k.PerAmp.Add(per);
            }

            k.PerSheet.Clear();
            k.Moment.Clear();
            foreach (var m in k.Magnets)
            {
                var now = _magnetNow[m];
                var per = new Vec3[pieces];
                var moment = new Vec3[pieces];
                for (int n = 0; n < k.Point.Count; n++)
                {
                    var f = k.Share[n].Cross(MagneticField.Solenoid(now.Centre, now.Axis, m.FieldRadius, m.FieldHalf, 1, k.Point[n]));
                    per[k.Piece[n]] += f;
                    moment[k.Piece[n]] += k.Point[n].Cross(f);
                }

                k.PerSheet.Add(per);
                k.Moment.Add(moment);
            }

            bool same = touchWas.Count == k.Touch.Count && keptSources.Count == k.Sources.Count;
            for (int i = 0; same && i < keptSources.Count; i++) same = ReferenceEquals(keptSources[i], k.Sources[i]);
            for (int i = 0; same && i < touchWas.Count; i++) same = touchWas[i] == k.Touch[i];
            if (!same)
            {
                k.TouchStart.Clear();
                k.TouchForce.Clear();
                k.TouchAt.Clear();
                k.TouchScale.Clear();
            }

            k.Made = true;
        }

        private static void HandToPlug(RopeEnd end, Vec3[] load, int index)
        {
            if (!end.Attached) return;
            if (end.Body != null && !end.Body.IsStatic) end.Body.AddForceAtPoint(load[index], end.World);
            load[index] = Vec3.Zero;
        }

        /// <summary>
        /// [em-alan] Field lines for drawing: traced both ways from seeds through each magnet and coil (a ring inside it) and
        /// round each cable carrying a current (beside its middle), along the field of the world's sources (the Earth's too
        /// with <paramref name="earth"/>), each until it closes, fades below a nanotesla or leaves the sources' region.
        /// </summary>
        public List<IReadOnlyList<Vec3>> MagneticFieldLines(int perSource = 8, bool earth = false, int maxPoints = 600)
        {
            var lines = new List<IReadOnlyList<Vec3>>();
            var seeds = new List<(Vec3 Seed, double Step)>();
            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            void Grow(Vec3 p, double r)
            {
                lo = new Vec3(Math.Min(lo.X, p.X - r), Math.Min(lo.Y, p.Y - r), Math.Min(lo.Z, p.Z - r));
                hi = new Vec3(Math.Max(hi.X, p.X + r), Math.Max(hi.Y, p.Y + r), Math.Max(hi.Z, p.Z + r));
            }

            if (_fieldSources != null)
                foreach (var m in _fieldSources)
                {
                    if (Sheet(m) == 0 || Frame(m) is not { } f) continue;
                    double size = Math.Max(m.FieldRadius, m.FieldHalf);
                    Grow(f.Centre, 12 * size);
                    var u = Perpendicular(f.Axis);
                    var v = f.Axis.Cross(u);
                    for (int k = 0; k < perSource; k++)
                    {
                        double a = 2 * Math.PI * k / perSource;
                        seeds.Add((f.Centre + (u * Math.Cos(a) + v * Math.Sin(a)) * (0.6 * m.FieldRadius), size / 10));
                    }
                }

            foreach (var c in _cables)
            {
                if (CableCurrent(c) == 0) continue;
                var pts = c.Rope.Points;
                foreach (var q in pts) Grow(q, 0.05);
                int mid = pts.Count / 2;
                var along = (pts[Math.Min(mid + 1, pts.Count - 1)] - pts[Math.Max(mid - 1, 0)]).Normalized();
                var u = Perpendicular(along);
                for (int k = 0; k < perSource; k++)
                {
                    double r = c.Rope.Radius + 0.002 * (1 << Math.Min(k, 4));
                    double a = 2 * Math.PI * k / perSource;
                    var v = along.Cross(u);
                    seeds.Add((pts[mid] + (u * Math.Cos(a) + v * Math.Sin(a)) * r, r / 8));
                }
            }

            if (seeds.Count == 0) return lines;
            Vec3 Dir(Vec3 p)
            {
                var b = MagneticFieldAt(p, earth);
                double l = b.Length;
                return l > 1e-9 ? b / l : Vec3.Zero;
            }

            foreach (var (seed, h) in seeds)
            {
                var back = Trace(seed, -h);
                var ahead = Trace(seed, h);
                var line = new List<Vec3>(back.Count + ahead.Count);
                for (int k = back.Count - 1; k >= 1; k--) line.Add(back[k]);
                line.AddRange(ahead);
                if (line.Count > 1) lines.Add(line);
            }

            return lines;

            List<Vec3> Trace(Vec3 start, double step)
            {
                var pts = new List<Vec3> { start };
                var p = start;
                double h0 = Math.Abs(step);
                for (int n = 0; n < maxPoints / 2; n++)
                {
                    // fourth-order Runge–Kutta along the field's direction
                    var k1 = Dir(p);
                    if (k1.LengthSquared == 0) break;
                    var k2 = Dir(p + k1 * (step / 2));
                    var k3 = Dir(p + k2 * (step / 2));
                    var k4 = Dir(p + k3 * step);
                    p += (k1 + k2 * 2 + k3 * 2 + k4) * (step / 6);
                    pts.Add(p);
                    if (p.X < lo.X || p.Y < lo.Y || p.Z < lo.Z || p.X > hi.X || p.Y > hi.Y || p.Z > hi.Z) break;
                    if (n > 8 && (p - start).Length < 0.75 * h0)
                    {
                        pts.Add(start);   // closed on itself
                        break;
                    }
                }

                return pts;
            }
        }

        /// <summary>
        /// [em-alan] The field over a plane, for a strength map or arrows: <paramref name="nu"/> × <paramref name="nv"/> points from
        /// <paramref name="corner"/> along <paramref name="u"/> and <paramref name="v"/> (each the whole side), [i, j] at corner + u·i/(nu−1) + v·j/(nv−1).
        /// </summary>
        public Vec3[,] MagneticFieldSlice(Vec3 corner, Vec3 u, Vec3 v, int nu, int nv, bool earth = true)
        {
            nu = Math.Max(2, nu);
            nv = Math.Max(2, nv);
            var grid = new Vec3[nu, nv];
            for (int i = 0; i < nu; i++)
                for (int j = 0; j < nv; j++)
                    grid[i, j] = MagneticFieldAt(corner + u * (i / (double)(nu - 1)) + v * (j / (double)(nv - 1)), earth);
            return grid;
        }
    }
}
