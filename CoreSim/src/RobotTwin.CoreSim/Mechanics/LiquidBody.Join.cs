using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-iki-boy] Liquids whose particles are of two sizes. A solver for several takes one spacing, so what comes of one size into liquid of another becomes of that
    /// one's: a particle that touches one of the other size goes over to it where there is more of the other's about, whatever kinds they are of. A glass poured into a
    /// pool goes over to the pool's size as it lands, a drop off the pool into the glass to the glass's, and what is still on its way keeps its own.
    /// <para>
    /// It goes over at the surface, before it is in the other: the two do not push each other, and one let half in had to be lifted out again, a third more energy
    /// than there was where the layers were few. It is counted by size and not by liquid: oil on water, each pair for itself, went to the water's size and back.
    /// </para>
    /// <para>
    /// Mass and momentum that have come over wait until they make up a particle, which is put in the free place nearest to where the last came in; what is left when no
    /// more comes is shared out slowly over all of them. (Shared out at once it swelled the whole pool in a step: a 64 g splash gained a third in energy.)
    /// </para>
    /// <para>It becomes part of the liquid of its own kind it touches, else of one of its own kind at that spacing, which the solver for several takes with the others.</para>
    /// </summary>
    public sealed partial class LiquidBody
    {
        private double _grain;      // what a particle of it weighs when nothing has joined it since (kg)
        private double _owed;       // what has come over and is not in its particles yet (kg), its momentum, and for how long none has come (s)
        private Vec3 _owedMoves, _owedAt;
        private double _owedFor;

        private const double WaitsFor = 0.1, SharedIn = 0.25;   // (s)

        /// <summary>How near two particles touch, by the mean of their spacings.</summary>
        private const double Touches = 1.1;

        /// <summary>Whether what comes of one liquid to another of another spacing goes over: at one spacing they could be solved together.</summary>
        public static bool GoesOver(LiquidBody a, LiquidBody b) =>
            Math.Abs(a.Spacing - b.Spacing) > 1e-9 * a.Spacing && (a.Kind == b.Kind || Together(a) && Together(b));

        /// <summary>
        /// Particles of liquids of one spacing (<paramref name="a"/>) and of another (<paramref name="b"/>) that touch become of the size there is more of about them.
        /// <paramref name="partOf"/> gives the liquid that takes one's particles where another kind's are, at that one's spacing; <paramref name="over"/> is told what
        /// went over from which to which (kg). Returns whether any did.
        /// </summary>
        public static bool Meet(List<LiquidBody> a, List<LiquidBody> b, PhysicsScene scene, Func<LiquidBody, LiquidBody, LiquidBody> partOf, Action<LiquidBody, LiquidBody, double> over)
        {
            var ((al, ah), (bl, bh)) = (Round(a), Round(b));
            if (al.X > ah.X || bl.X > bh.X) return false;   // none of one of them
            double reach = Touches * (a[0].Spacing + b[0].Spacing) / 2;
            var lo = new Vec3(Math.Max(al.X, bl.X) - reach, Math.Max(al.Y, bl.Y) - reach, Math.Max(al.Z, bl.Z) - reach);
            var hi = new Vec3(Math.Min(ah.X, bh.X) + reach, Math.Min(ah.Y, bh.Y) + reach, Math.Min(ah.Z, bh.Z) + reach);
            if (lo.X > hi.X || lo.Y > hi.Y || lo.Z > hi.Z) return false;
            var m = t_meeting ??= new Meeting();
            m.Of(a, b, scene, lo, hi, reach);
            bool some = Join(m.A, m.B, partOf, over, m);
            return Join(m.B, m.A, partOf, over, m) | some;

            static (Vec3, Vec3) Round(List<LiquidBody> them)
            {
                Vec3 lo = new Vec3(1, 1, 1) * double.MaxValue, hi = lo * -1;
                foreach (var l in them)
                {
                    if (l.Count == 0) continue;
                    var (x, y) = l.Bounds();
                    lo = new Vec3(Math.Min(lo.X, x.X), Math.Min(lo.Y, x.Y), Math.Min(lo.Z, x.Z));
                    hi = new Vec3(Math.Max(hi.X, y.X), Math.Max(hi.Y, y.Y), Math.Max(hi.Z, y.Z));
                }

                return (lo, hi);
            }
        }

        /// <summary>Two liquids of one kind: the mass that went over from the first and from the second (kg).</summary>
        public static (double First, double Second) Meet(LiquidBody a, LiquidBody b, PhysicsScene scene)
        {
            double first = 0, second = 0;
            Meet(new List<LiquidBody> { a }, new List<LiquidBody> { b }, scene, (from, to) => throw new ArgumentException("two liquids of one kind", nameof(b)), (from, to, kg) =>
            {
                if (from == a) first += kg;
                else second += kg;
            });
            return (first, second);
        }

        [ThreadStatic] private static Meeting? t_meeting;

        /// <summary>The particles of liquids of one spacing in a box, by cells of two of it; its arrays are kept from one time to the next.</summary>
        private sealed class ByCells
        {
            private int[] _head = Array.Empty<int>(), _next = Array.Empty<int>(), _who = Array.Empty<int>();
            private double[] _x = Array.Empty<double>();
            private int _mask;
            private double _inv;

            public List<LiquidBody> Them = new List<LiquidBody>();
            public int Held { get; private set; }
            public double Spacing { get; private set; }

            public void Of(Vec3 lo, Vec3 hi)
            {
                (Spacing, Held) = (Them[0].Spacing, 0);
                _inv = 0.5 / Spacing;
                int all = 0;
                foreach (var l in Them) all += l.Count;
                int size = GridSize(all);
                if (_head.Length < size) _head = new int[size];
                _mask = size - 1;
                Array.Fill(_head, -1, 0, size);
                for (int w = 0; w < Them.Count; w++)
                {
                    var l = Them[w];
                    for (int i = 0; i < l.Count; i++)
                    {
                        double x = l._x[3 * i], y = l._x[3 * i + 1], z = l._x[3 * i + 2];
                        if (x >= lo.X && y >= lo.Y && z >= lo.Z && x <= hi.X && y <= hi.Y && z <= hi.Z) Add(new Vec3(x, y, z), w);
                    }
                }
            }

            public void Add(Vec3 p, int who)
            {
                int n = Held++;
                if (_next.Length <= n)
                {
                    int cap = Math.Max(256, 2 * n);
                    Array.Resize(ref _next, cap);
                    Array.Resize(ref _who, cap);
                    Array.Resize(ref _x, 3 * cap);
                }

                (_x[3 * n], _x[3 * n + 1], _x[3 * n + 2], _who[n]) = (p.X, p.Y, p.Z, who);
                int c = Hash(Cell(p.X), Cell(p.Y), Cell(p.Z)) & _mask;
                (_next[n], _head[c]) = (_head[c], n);
            }

            public Vec3 At(int k) => new Vec3(_x[3 * k], _x[3 * k + 1], _x[3 * k + 2]);

            public LiquidBody Whose(int k) => Them[_who[k]];

            private int Cell(double x) => (int)Math.Floor(x * _inv);

            /// <summary>Those within a distance of a place: how many, and into a list where one is given.</summary>
            public int Round(Vec3 p, double within, List<int>? into)
            {
                into?.Clear();
                double r2 = within * within;
                int found = 0;
                int x0 = Cell(p.X - within), x1 = Cell(p.X + within), y0 = Cell(p.Y - within), y1 = Cell(p.Y + within), z0 = Cell(p.Z - within), z1 = Cell(p.Z + within);
                for (int cz = z0; cz <= z1; cz++)
                for (int cy = y0; cy <= y1; cy++)
                for (int cx = x0; cx <= x1; cx++)
                    for (int i = _head[Hash(cx, cy, cz) & _mask]; i >= 0; i = _next[i])
                    {
                        double dx = _x[3 * i] - p.X, dy = _x[3 * i + 1] - p.Y, dz = _x[3 * i + 2] - p.Z;
                        if (dx * dx + dy * dy + dz * dz >= r2 || Cell(_x[3 * i]) != cx || Cell(_x[3 * i + 1]) != cy || Cell(_x[3 * i + 2]) != cz) continue;
                        found++;
                        into?.Add(i);
                    }

                return found;
            }
        }

        /// <summary>Liquids of two spacings and what is round where they can meet.</summary>
        private sealed class Meeting
        {
            private readonly Dictionary<(int, int, int), ByCells> _more = new Dictionary<(int, int, int), ByCells>();
            private List<SceneBody>? _walls;
            private double _round;   // how far round a place is counted (m)
            private Vec3 _lo, _hi;

            public readonly ByCells A = new ByCells(), B = new ByCells();
            public readonly List<int> Near = new List<int>();
            public readonly List<(int Nr, LiquidBody To)> Joined = new List<(int, LiquidBody)>();
            public PhysicsScene Scene = null!;
            public Vec3 Lo, Hi;
            public double Reach;

            public void Of(List<LiquidBody> a, List<LiquidBody> b, PhysicsScene scene, Vec3 lo, Vec3 hi, double reach)
            {
                (A.Them, B.Them, Scene, Lo, Hi, Reach, _walls) = (a, b, scene, lo, hi, reach, null);
                _more.Clear();
                _round = 3 * Math.Max(a[0].Spacing, b[0].Spacing);
                var by = new Vec3(_round, _round, _round);
                (_lo, _hi) = (lo - by, hi + by);
                Again(A);
                Again(B);
            }

            /// <summary>Takes the particles of one spacing anew: they are others now.</summary>
            public void Again(ByCells of) => of.Of(_lo, _hi);

            public List<SceneBody> Walls => _walls ??= WallsRound(Scene, A.Them, B.Them, _lo, _hi);

            /// <summary>Whether there is more of one spacing's than of the other's about a place, within three of the larger: one answer for each cell that wide.</summary>
            public bool MoreOf(ByCells which, Vec3 p)
            {
                double size = _round / 3;
                var cell = ((int)Math.Floor(p.X / size), (int)Math.Floor(p.Y / size), (int)Math.Floor(p.Z / size));
                if (!_more.TryGetValue(cell, out var more)) _more[cell] = more = A.Round(p, _round, null) * A.Them[0]._s3 >= B.Round(p, _round, null) * B.Them[0]._s3 ? A : B;
                return more == which;
            }
        }

        private static bool Join(ByCells ours, ByCells theirs, Func<LiquidBody, LiquidBody, LiquidBody> partOf, Action<LiquidBody, LiquidBody, double> over, Meeting m)
        {
            if (theirs.Held == 0 || ours.Held == 0) return false;
            var (lo, hi, joined, near) = (m.Lo, m.Hi, m.Joined, m.Near);
            bool some = false;
            foreach (var from in ours.Them)
            {
                joined.Clear();
                for (int i = 0; i < from.Count; i++)
                {
                    double x = from._x[3 * i], y = from._x[3 * i + 1], z = from._x[3 * i + 2];
                    if (x < lo.X || y < lo.Y || z < lo.Z || x > hi.X || y > hi.Y || z > hi.Z) continue;
                    var p = new Vec3(x, y, z);
                    if (theirs.Round(p, m.Reach, near) == 0 || !m.MoreOf(theirs, p)) continue;
                    LiquidBody? by = null;
                    double least = double.MaxValue;
                    foreach (int k in near)
                    {
                        var q = theirs.At(k);
                        double far = (q - p).LengthSquared;
                        if (far < least && GoesOver(from, theirs.Whose(k)) && !Behind(p, q, m.Walls)) (by, least) = (theirs.Whose(k), far);
                    }

                    if (by != null) joined.Add((i, by.Kind == from.Kind ? by : partOf(from, by)));
                }

                if (joined.Count == 0) continue;
                some = true;
                var gone = new bool[from.Count];
                foreach (var (i, _) in joined) gone[i] = true;
                while (joined.Count > 0)
                {
                    var to = joined[0].To;
                    var those = new List<int>();
                    foreach (var (i, by) in joined)
                        if (by == to) those.Add(i);
                    joined.RemoveAll(j => j.To == to);
                    to.Take(from, those, theirs, m);
                    over(from, to, those.Count * from.Mass);
                }

                from._dropReason = "taken";
                from.Compact(i => gone[i]);
                from._dropReason = "";
                from.Asleep = false;
            }

            if (some) m.Again(ours);
            return some;
        }

        private static List<SceneBody> WallsRound(PhysicsScene scene, List<LiquidBody> a, List<LiquidBody> b, Vec3 lo, Vec3 hi)
        {
            var list = new List<SceneBody>();
            foreach (var body in scene.Bodies)
            {
                if (!body.Collides || body.WireShape is not { HasSolid: true } shape || Ignored(a, body) || Ignored(b, body)) continue;
                double r = shape.BoundingRadius;
                var c = body.Position;
                if (shape.Kind == ShapeKind.Mesh || c.X + r > lo.X && c.X - r < hi.X && c.Y + r > lo.Y && c.Y - r < hi.Y && c.Z + r > lo.Z && c.Z - r < hi.Z) list.Add(body);
            }

            return list;

            static bool Ignored(List<LiquidBody> them, SceneBody body)
            {
                foreach (var l in them)
                    if (l.Ignore?.Contains(body) == true) return true;
                return false;
            }
        }

        private static bool Behind(Vec3 a, Vec3 b, List<SceneBody> walls)
        {
            var way = b - a;
            double len = way.Length;
            if (len < 1e-9) return false;
            foreach (var w in walls)
                if (w.RaycastSolid(w.WireShape!, w.Orientation.InverseRotate(a - w.Position), w.Orientation.InverseRotate(way / len), len, out _, out _)) return true;
            return false;
        }

        /// <summary>Takes particles of a liquid of another spacing: as many of its own as they make up, in the free places nearest to theirs, as fast as those about there were.</summary>
        private void Take(LiquidBody from, List<int> joined, ByCells its, Meeting m)
        {
            if (!(_grain > 0)) _grain = Count > 0 ? Mass : RestDensity / LatticeSum;
            double came = joined.Count * from.Mass;
            var moves = Vec3.Zero;
            foreach (int i in joined) moves += from.Velocity(i) * from.Mass;
            Book.Added += came;   // [enerji-momentum]
            Book.Carried += moves;
            _owed += came;
            _owedMoves += moves;
            _owedFor = 0;
            _owedAt = from.Position(joined[joined.Count - 1]);

            int more = (int)Math.Floor((_owed + (Count > 0 ? Count * (Mass - _grain) : 0)) / _grain + 1e-9);
            if (more <= 0) return;
            var places = RoomFor(from, joined, more, its, m);
            if (places.Count == 0) return;
            // each weighs what the others do; of what waited it takes as much as there is
            double takes = Math.Min(_owed, places.Count * _grain), had = Count * Mass, share = takes / _owed;
            var before = ParticlesMomentum();
            int first = Count;
            Place(places.ConvertAll(q => q.At), Vec3.Zero);
            Mass = (had + takes) / Count;
            var mean = Vec3.Zero;
            for (int j = first; j < Count; j++)
            {
                var v = SpeedAbout(from, joined, places[j - first].Of);
                (_v[3 * j], _v[3 * j + 1], _v[3 * j + 2]) = (v.X, v.Y, v.Z);
                mean += v / places.Count;
            }

            Push(first, _owedMoves / _owed - mean);
            Push(0, (before + _owedMoves * share - ParticlesMomentum()) / (Count * Mass));   // what is left of it by the change in weight
            _owed -= takes;
            _owedMoves -= _owedMoves * share;
            _crowded = true;
        }

        private bool _crowded;    // particles have been put among its others, closer than they would stand
        private double _slack;    // how much too dense is let be (of the density at rest): only while room is made

        /// <summary>
        /// New particles among others stand too close at first. They are moved apart where they are before the step, which gives them no speed: left to the step, the
        /// room they needed was made in a millisecond, and 40 g of water that went over 20 mm above a pool flew apart at 0.8 m/s. (What the liquid's own weight
        /// presses it together is let be.)
        /// </summary>
        private void MakeRoom(PhysicsScene scene, double h)
        {
            _crowded = false;
            int n = Count, mask = GridSize(n) - 1;
            double inv = 1 / _h, step = _lastLamStep;
            var last = (double[])_lastLam.Clone();
            _slack = 0.01;
            for (int round = 0; round < 12; round++)
            {
                _lastLamStep = 0;   // from nothing
                For(n, (from, to) =>
                {
                    Array.Copy(_x, 3 * from, _p, 3 * from, 3 * (to - from));
                    Array.Clear(_imp, 3 * Slots * from, 3 * Slots * (to - from));
                    Array.Clear(_corr, 3 * from, 3 * (to - from));
                    Array.Clear(_gstop, 3 * from, 3 * (to - from));
                    for (int i = from; i < to; i++)
                    {
                        Walls(scene, i, h, true);
                        PutInCell(i, inv, mask);
                    }
                });
                Neighbours(n);
                Project(n, Iterations);
                For(n, (from, to) =>
                {
                    for (int i = from; i < to; i++) Walls(scene, i, h, false);
                });
                double most = 0;
                for (int k = 0; k < 3 * n; k++) most = Math.Max(most, Math.Abs(_p[k] - _x[k]));
                Array.Copy(_p, _x, 3 * n);
                if (most < 0.01 * Spacing) break;
            }

            _slack = 0;
            _lastLamStep = step;
            Array.Copy(last, _lastLam, last.Length);
            if (_lastLam.Length > last.Length) Array.Clear(_lastLam, last.Length, _lastLam.Length - last.Length);
        }

        private void Push(int first, Vec3 dv)
        {
            for (int j = first; j < Count; j++)
            {
                _v[3 * j] += dv.X;
                _v[3 * j + 1] += dv.Y;
                _v[3 * j + 2] += dv.Z;
            }
        }

        /// <summary>The mean velocity of those that joined within a spacing of one of them.</summary>
        private Vec3 SpeedAbout(LiquidBody from, List<int> joined, Vec3 at)
        {
            var sum = Vec3.Zero;
            int n = 0;
            foreach (int i in joined)
            {
                if ((from.Position(i) - at).LengthSquared > Spacing * Spacing) continue;
                sum += from.Velocity(i);
                n++;
            }

            return sum / Math.Max(1, n);
        }

        /// <summary>What is left of what came over, less than a particle, is shared out over all of them once no more comes.</summary>
        private void ShareOut(double dt, Vec3 up)
        {
            if (!(_owed > 0)) return;
            if (Count > 0) (_restTime, Asleep) = (-1, false);
            if ((_owedFor += dt) < WaitsFor) return;
            if (Count == 0)
            {
                if (_owed < _grain / 4) return;   // too little to stand for itself at this spacing: it waits
                Place(new[] { _owedAt + up * (0.5 * Spacing) }, _owedMoves / _owed);
                (Mass, _owed, _owedMoves) = (_owed, 0, Vec3.Zero);
                return;
            }

            double part = _owed < 1e-3 * _grain ? 1 : Math.Min(1, dt / SharedIn), kg = _owed * part;
            var before = ParticlesMomentum();
            Mass += kg / Count;
            Push(0, (before + _owedMoves * part - ParticlesMomentum()) / (Count * Mass));
            _owed = part == 1 ? 0 : _owed - kg;
            _owedMoves = part == 1 ? Vec3.Zero : _owedMoves - _owedMoves * part;
        }

        private static Vec3 Up(PhysicsScene scene) => scene.Gravity.LengthSquared > 1e-12 ? scene.Gravity / -scene.Gravity.Length : Vec3.UnitZ;

        /// <summary>Where to look for room about a particle that was so many times as wide, the nearest first (by the spacing).</summary>
        private static Vec3[] PlacesAbout(int side)
        {
            lock (s_about)
            {
                if (s_about.TryGetValue(side, out var held)) return held;
                double reach = side == 1 ? 1.25 : 0.87 * side + 0.5;
                const double step = 0.5;
                int n = (int)Math.Ceiling(reach / step) + 1;
                var list = new List<Vec3>();
                for (int k = -n; k <= n; k++)
                for (int j = -n; j <= n; j++)
                for (int i = -n; i <= n; i++)
                {
                    var at = new Vec3(i * step, j * step, k * step);
                    if (at.Length <= reach) list.Add(at);
                }

                list.Sort((x, y) =>
                {
                    int by = Math.Round(x.LengthSquared, 6).CompareTo(Math.Round(y.LengthSquared, 6));
                    if (by == 0) by = x.Z.CompareTo(y.Z);
                    if (by == 0) by = x.Y.CompareTo(y.Y);
                    return by == 0 ? x.X.CompareTo(y.X) : by;
                });
                return s_about[side] = list.ToArray();
            }
        }

        private static readonly Dictionary<int, Vec3[]> s_about = new Dictionary<int, Vec3[]>();

        /// <summary>
        /// Free places for new particles where others joined, clear of all of this spacing and of the walls: the nearest, and where there is none from there up to the
        /// surface. Each with the place of the one it is for; those found count as taken.
        /// </summary>
        private List<(Vec3 At, Vec3 Of)> RoomFor(LiquidBody from, List<int> joined, int more, ByCells its, Meeting m)
        {
            var (scene, walls) = (m.Scene, m.Walls);
            int who = its.Them.IndexOf(this);
            if (who < 0)
            {
                who = its.Them.Count;
                its.Them.Add(this);
            }

            var found = new List<(Vec3, Vec3)>();
            foreach (var off in PlacesAbout(Math.Max(1, (int)Math.Ceiling(from.Spacing / Spacing - 1e-6))))   // a coarser one leaves room for a block of these
                if (!Look(off * Spacing)) return found;
            var up = Up(scene);
            for (int lift = 3; lift < 64; lift++)
                if (!Look(up * (0.5 * lift * Spacing))) return found;
            return found;

            bool Look(Vec3 off)
            {
                for (int o = 0; o < joined.Count && found.Count < more; o++)
                {
                    var start = from.Position(joined[(int)((o * 7919L + joined.Count / 2) % joined.Count)]);
                    if (!Free(start + off, start)) continue;
                    found.Add((start + off, start));
                    its.Add(start + off, who);
                }

                return found.Count < more;
            }

            bool Free(Vec3 p, Vec3 start)
            {
                if (its.Round(p, 0.8 * Spacing, null) > 0) return false;
                if (scene.GroundEnabled && p.Z < scene.GroundHeight(p.X, p.Y) + Radius) return false;
                foreach (var b in walls)
                    if (b.SignedDistanceSolid(b.WireShape!, b.Orientation.InverseRotate(p - b.Position), Radius, out double d, out _) && d < 0.9 * Radius) return false;
                return !Behind(start, p, walls);
            }
        }
    }
}
