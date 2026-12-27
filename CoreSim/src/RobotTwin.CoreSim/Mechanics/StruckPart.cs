using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kirilma-salinim] A solid along one of its axes as rigid slices, each held to the next by the section between them: its pull,
    /// shear, twist and bending over the length that section stands for. Under a load that comes slowly what goes through a section is
    /// the rigid body's balance, whatever the springs are; under a blow it is what has had the time to bend.
    /// </summary>
    internal sealed class SectionChain
    {
        public Vec3 Axis;
        public double Length, Mass;
        public SolidSection[] Sections = Array.Empty<SolidSection>();

        /// <summary>Whether the solid may part there (not a stub's own end), and the length each section stands for (m).</summary>
        public bool[] Parts = Array.Empty<bool>();

        public double[] Long = Array.Empty<double>();

        /// <summary>The slices: one more than the sections, each its mass, its middle and its inertia about it (body frame).</summary>
        public double[] SliceMass = Array.Empty<double>();

        public Vec3[] SliceCentre = Array.Empty<Vec3>();
        public Mat3[] SliceInertia = Array.Empty<Mat3>();

        /// <summary>The length over the least bending stiffness, added up (1/(N·m)·…: ∫dx/I, per Young's modulus), and the bending wave's √(I/A) where it is thinnest.</summary>
        public double Bends { get; private set; }

        public double Gyration { get; private set; }

        /// <summary>
        /// How many sections a blow of <paramref name="lasts"/> seconds needs along it: the bending wave of its own length in ten, none nearer
        /// to the next than the section is thick.
        /// </summary>
        public int For(double lasts, double young, double density)
        {
            double wave = 2 * Math.PI * Math.Sqrt(Math.Sqrt(young / density) * Gyration * lasts / Math.PI);
            return (int)Math.Max(Fewest, Math.Min(96, Math.Min(10 * Length / wave, Length / (2 * Gyration))));
        }

        /// <summary>The sections of a first look at a part, and the fewest a blow is solved with.</summary>
        public const int Fewest = 24;

        /// <summary>The slice a point of the body is in: what is at a section itself is all on the one side of it.</summary>
        public int SliceAt(Vec3 p)
        {
            double at = p.Dot(Axis);
            int lo = 0, hi = Sections.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (at < Sections[mid].Centre.Dot(Axis) - 1e-7) hi = mid;
                else lo = mid + 1;
            }

            return lo;
        }

        /// <summary>
        /// A closed mesh (its body's frame) cut into <paramref name="count"/> + 1 slices across an axis; null where it has no such length, or
        /// none between two of them. Where it is struck and held (<paramref name="at"/>) its bending is the sharpest: the sections nearest
        /// to those points stand there.
        /// </summary>
        public static SectionChain? Of(MeshModel mesh, Vec3 axis, double mass, double density, int count, IReadOnlyList<Vec3>? at = null, IReadOnlyList<MassProperties>? riders = null)
        {
            if (SolidSections.Span(mesh, axis, density) is not { } span) return null;
            var (lo, hi, first, last) = span;
            var chain = new SectionChain
            {
                Axis = axis, Length = hi - lo, Mass = mass,
                Sections = new SolidSection[count], Parts = new bool[count], Long = new double[count],
                SliceMass = new double[count + 1], SliceCentre = new Vec3[count + 1], SliceInertia = new Mat3[count + 1]
            };
            double step = (last - first) / (count - 1);
            var where = new double[count];
            var moved = new bool[count];
            for (int k = 0; k < count; k++) where[k] = first + step * k;
            if (at != null)
                foreach (var p in at)
                {
                    double d = p.Dot(axis);
                    int k = (int)Math.Round((d - first) / step);
                    if (k <= 0 || k >= count - 1 || moved[k]) continue;
                    where[k] = d;
                    moved[k] = true;
                }

            chain.Gyration = double.PositiveInfinity;
            for (int k = 0; k < count; k++)
            {
                if (SolidSections.At(mesh, axis, where[k], density) is not { } s) return null;
                chain.Sections[k] = s.With(riders);
                chain.Parts[k] = Math.Min(where[k] - lo, hi - where[k]) >= 0.999 * SolidSections.Thin(s);
                chain.Long[k] = (k == count - 1 ? hi : (where[k] + where[k + 1]) / 2) - (k == 0 ? lo : (where[k - 1] + where[k]) / 2);
                double least = Least(s);
                if (!(least > 0)) return null;
                chain.Bends += chain.Long[k] / least;
                chain.Gyration = Math.Min(chain.Gyration, Math.Sqrt(least / s.Area));
            }

            // the slices are what lies beyond one section and not beyond the next; moments about the body's middle
            var all = MassProperties.FromMesh(mesh, density);
            double m = all.Mass;
            var c = all.CenterOfMass;
            var about = AboutOrigin(all.Inertia, m, c);
            foreach (var r in riders ?? Array.Empty<MassProperties>())   // [kart-agirlik]
                (m, c, about) = (m + r.Mass, (c * m + r.CenterOfMass * r.Mass) / (m + r.Mass), about + AboutOrigin(r.Inertia, r.Mass, r.CenterOfMass));
            for (int k = 0; k <= count; k++)
            {
                double m1 = k < count ? chain.Sections[k].Mass : 0;
                var c1 = k < count ? chain.Sections[k].MassCentre : Vec3.Zero;
                var about1 = k < count ? AboutOrigin(chain.Sections[k].Inertia, m1, c1) : Mat3.Zero;
                double own = m - m1;
                if (!(own > 0)) return null;
                var centre = (c * m - c1 * m1) / own;
                var inertia = about - about1 - AboutOrigin(Mat3.Zero, own, centre);
                // (a slice as thin as a sheet has next to none about its own lines: rounding may leave it less than that)
                double few = own * step * step * 1e-4;
                chain.SliceMass[k] = own;
                chain.SliceCentre[k] = centre;
                chain.SliceInertia[k] = (inertia + inertia.Transpose()) * 0.5 + Mat3.Identity * few;
                (m, c, about) = (m1, c1, about1);
            }

            return chain;
        }

        private static Mat3 AboutOrigin(Mat3 inertia, double m, Vec3 c) => inertia + (Mat3.Identity * c.LengthSquared - Mat3.Outer(c, c)) * m;

        /// <summary>A section's least second moment about any line through its middle.</summary>
        internal static double Least(SolidSection s)
        {
            double mean = (s.Iuu + s.Ivv) / 2, apart = (s.Iuu - s.Ivv) / 2;
            return mean - Math.Sqrt(apart * apart + s.Iuv * s.Iuv);
        }
    }

    /// <summary>
    /// [kirilma-salinim] A part struck: its slices (<see cref="SectionChain"/>), what is joined to it and what strikes it each as one
    /// rigid body, joints as ties and contacts as springs that only push. All of them are solved together through the blow and the part's
    /// own swing after it, counted from how they would have gone on had they not met; the first section past its strength is where it
    /// parts, and when.
    /// </summary>
    internal sealed class StruckPart
    {
        /// <summary>Newmark's γ a hair over a half: the swings the steps are too long for die out, one of the blow's own length keeps 0.998 of itself a turn.</summary>
        private const double Gamma = 0.505, Beta = (Gamma + 0.5) * (Gamma + 0.5) / 4;

        private const int Band = 11, Wide = Band + 1;

        /// <summary>Steps in a blow, the steps after which they grow, and the most of them.</summary>
        private const int InBlow = 30, Even = 2000, Most = 7000;

        /// <summary>How often the contacts that press are found all at once before it is one at a time.</summary>
        private const int Together = 8;

        /// <summary>One thing beside the part: rigid, of this mass, middle and inertia (the part's frame).</summary>
        internal readonly struct Other
        {
            public Other(double mass, Vec3 centre, Mat3 inertia)
            {
                Mass = mass;
                Centre = centre;
                Inertia = inertia;
            }

            public readonly double Mass;
            public readonly Vec3 Centre;
            public readonly Mat3 Inertia;
        }

        /// <summary>What an end of a tie or a contact is on: the part, one of the others (0…), or what does not move.</summary>
        internal const int Part = -1, Ground = -2;

        private sealed class Row
        {
            public int A, B;   // slices first, the others after them; −1: what does not move
            public readonly double[] Ja = new double[6], Jb = new double[6], Fa = new double[6], Fb = new double[6];
            public double Soft;          // m/N (a contact's spring), or a tie's share of its own give
            public bool Touch;
            public double Speed, Start, Back, Held;   // a contact's: how fast they close, when, what it gives back, its squeeze before
            public bool Struck, Begun;
            public double From, Closes, Deepest;
            public int Mode;             // 0 open, 1 squeezed further, 2 let go
            public double Was, Pushed, Share = 1;   // [sekme-adimi] how deep and how hard it was pressed as the step before ended; the share of its push a step it meets within takes

            // [sacma-gerilme] how far its push counts as the step's end has it, not half as the start had it (0: half and half, 1: the end's alone, for a contact
            // far too stiff for what it pushes on to be followed), and what of the push the next step still gets
            public double Late, Left;
            public double[] Moves = Array.Empty<double>();

            // [surtunme-yonu] the friction beside its push: how much of it, its way at both ends, how fast the two slid along that way as they met (against
            // it: under nought), whether it acts in this step, and how the push moves them all without it
            public double Rub, Slid;
            public readonly double[] Ta = new double[6], Tb = new double[6];
            public bool Rubs;
            public double[] Bare = Array.Empty<double>();
        }

        private readonly SectionChain _c;
        private readonly double _e, _g;
        private readonly PartingStrength _strength;
        private readonly double _least;   // [katman-dayanimi] what it bears along its weakest plane: a quick look has to be past that
        private readonly List<Other> _others;
        private readonly List<Row> _rows = new List<Row>();
        private readonly int _slices, _n;
        private readonly Mat3[] _pull, _bend;
        private Vec3[]? _calmForce, _calmMoment;

        public StruckPart(SectionChain chain, double young, double poisson, in PartingStrength strength, List<Other> others)
        {
            _c = chain;
            _e = young;
            _g = young / (2 * (1 + poisson));
            _strength = strength;
            _least = strength.Least;
            _others = others;
            _slices = chain.SliceMass.Length;
            _n = 6 * (_slices + others.Count);
            int k = chain.Sections.Length;
            _pull = new Mat3[k];
            _bend = new Mat3[k];
            for (int i = 0; i < k; i++)
            {
                var s = chain.Sections[i];
                double l = chain.Long[i], shear = 5.0 / 6 * _g * s.Area / l;
                _pull[i] = Mat3.Outer(s.Normal, s.Normal) * (_e * s.Area / l - shear) + Mat3.Identity * shear;
                var cross = Mat3.Outer(s.U, s.V);
                _bend[i] = Mat3.Outer(s.Normal, s.Normal) * (_g * s.Twist / l) + Mat3.Outer(s.U, s.U) * (_e * s.Iuu / l) + Mat3.Outer(s.V, s.V) * (_e * s.Ivv / l)
                    - (cross + cross.Transpose()) * (_e * s.Iuv / l);
            }
        }

        /// <summary>What went through the sections before the blow, and goes on through it.</summary>
        public void Carries(Vec3[] force, Vec3[] moment)
        {
            _calmForce = force;
            _calmMoment = moment;
        }

        private int On(int end, Vec3 point) => end == Part ? _c.SliceAt(point) : end == Ground ? -1 : _slices + end;

        private Vec3 MiddleOf(int on) => on < 0 ? Vec3.Zero : on < _slices ? _c.SliceCentre[on] : _others[on - _slices].Centre;

        private Row Add(int a, int b, Vec3 point, Vec3 way, Vec3 push)
        {
            var r = new Row { A = On(a, point), B = On(b, point) };
            void Put(double[] j, Vec3 w, int on)
            {
                var t = (point - MiddleOf(on)).Cross(w);
                (j[0], j[1], j[2], j[3], j[4], j[5]) = (w.X, w.Y, w.Z, t.X, t.Y, t.Z);
            }

            Put(r.Ja, way, r.A);
            Put(r.Jb, way, r.B);
            Put(r.Fa, push, r.A);
            Put(r.Fb, push, r.B);
            _rows.Add(r);
            return r;
        }

        /// <summary>Holds a point of one to the other along a direction.</summary>
        public void Tie(int a, int b, Vec3 point, Vec3 way) => Add(a, b, point, way, way);

        /// <summary>Holds one from turning against the other about a direction.</summary>
        public void Hold(int a, int b, Vec3 point, Vec3 about)
        {
            var r = Add(a, b, point, Vec3.Zero, Vec3.Zero);
            foreach (var j in new[] { r.Ja, r.Jb, r.Fa, r.Fb }) (j[3], j[4], j[5]) = (about.X, about.Y, about.Z);
        }

        /// <summary>
        /// A contact: <paramref name="normal"/> the way it pushes the first, <paramref name="push"/> its whole push over the push along the
        /// normal (its friction beside it); squeezed by <paramref name="held"/> newtons before, the two closing at <paramref name="speed"/> from
        /// <paramref name="start"/> on (0: they stood on each other), giving <paramref name="back"/> of that speed back. <paramref name="slides"/>: how fast
        /// the first slid over the second, the way its friction pushes it, as they met (m/s; under nought, for friction brakes).
        /// </summary>
        public void Touch(int a, int b, Vec3 point, Vec3 normal, Vec3 push, double spring, double held, double speed = 0, double start = 0, double back = 1, double slides = 0)
        {
            var r = Add(a, b, point, normal, push);
            r.Touch = true;
            r.Soft = 1 / spring;
            r.Held = held / spring;
            r.Deepest = r.Held;
            r.Speed = speed;
            r.Start = start;
            r.Struck = speed > 0;
            r.Back = Math.Max(0.2, Math.Min(1, back));
            var rub = push - normal * push.Dot(normal);
            if (!(rub.Length > 1e-9)) return;
            (r.Rub, r.Slid) = (rub.Length, Math.Min(0, slides));
            rub /= r.Rub;
            foreach (var (t, on) in new[] { (r.Ta, r.A), (r.Tb, r.B) })
            {
                var turns = (point - MiddleOf(on)).Cross(rub);
                (t[0], t[1], t[2], t[3], t[4], t[5]) = (rub.X, rub.Y, rub.Z, turns.X, turns.Y, turns.Z);
            }
        }

        /// <summary>What a blow did: the section most used and what it carried then, when (s from the blow's start), and whether the blow still pressed.</summary>
        internal readonly struct Outcome
        {
            public Outcome(SolidSection at, SolidSection.Load load, double when, bool pressed, double peak, int steps)
            {
                At = at;
                Load = load;
                When = when;
                Pressed = pressed;
                Peak = peak;
                Steps = steps;
            }

            public readonly SolidSection At;
            public readonly SolidSection.Load Load;
            public readonly double When;
            public readonly bool Pressed;

            /// <summary>The hardest the blow pushed (N), and the steps it took.</summary>
            public readonly double Peak;

            public readonly int Steps;
        }

        /// <summary>
        /// [esneme-sekme] What a blow leaves behind once it is over: how much faster the part as one rigid body and each of the others go than they went
        /// before it (the part's frame, its middle), and how long it pressed (s). What stays in the part's own swing is lost to them.
        /// </summary>
        internal sealed class After
        {
            public Vec3 Moves, Turns;
            public (Vec3 Moves, Vec3 Turns)[] Others = Array.Empty<(Vec3, Vec3)>();
            public double Lasts;
            public int Steps;
        }

        /// <summary>How long the part's own first swing takes as it is held (s).</summary>
        public double Swing
        {
            get
            {
                Slowest(out double own, out _);
                return own;
            }
        }

        /// <summary>The blow to its end in <paramref name="steps"/> steps a touch, whatever it does to the part; null when nothing strikes, or the two are still together when the part has swung.</summary>
        public After? Bounce(double shortest, int steps)
        {
            _steps = steps;
            _bounce = new After();
            Run(shortest, true);
            var after = _bounce;
            _bounce = null;
            return after.Lasts > 0 ? after : null;
        }

        private After? _bounce;
        private int _steps;

        private void Left(After after, double[] v, double lasts, int steps)
        {
            var (moves, turns) = AsRigid(v);
            (after.Moves, after.Turns, after.Lasts, after.Steps) = (moves, turns, lasts, steps);
            after.Others = new (Vec3, Vec3)[_others.Count];
            for (int i = 0; i < _others.Count; i++)
            {
                int at = 6 * (_slices + i);
                after.Others[i] = (new Vec3(v[at], v[at + 1], v[at + 2]), new Vec3(v[at + 3], v[at + 4], v[at + 5]));
            }
        }

        /// <summary>The slices' speeds as one rigid body's: their momentum over the mass, their angular momentum over the inertia, about the part's middle.</summary>
        private (Vec3 Moves, Vec3 Turns) AsRigid(double[] v)
        {
            Vec3 momentum = Vec3.Zero, turning = Vec3.Zero;
            var about = Mat3.Zero;
            for (int i = 0; i < _slices; i++)
            {
                int at = 6 * i;
                var p = new Vec3(v[at], v[at + 1], v[at + 2]) * _c.SliceMass[i];
                var c = _c.SliceCentre[i];
                momentum += p;
                turning += c.Cross(p) + _c.SliceInertia[i] * new Vec3(v[at + 3], v[at + 4], v[at + 5]);
                about += _c.SliceInertia[i] + (Mat3.Identity * c.LengthSquared - Mat3.Outer(c, c)) * _c.SliceMass[i];
            }

            return (momentum / _c.Mass, about.Inverse() * turning);
        }

        private double _h, _by;      // the step, and 1/(βh²)
        private double[] _band = Array.Empty<double>();
        private Mat3[] _turns = Array.Empty<Mat3>(), _sliceTurns = Array.Empty<Mat3>();      // the others' inverse inertias, and the slices'
        private double[,] _between = new double[0, 0], _slides = new double[0, 0];
        private double[] _lu = Array.Empty<double>();
        private double[] _y = Array.Empty<double>();
        private int[] _active = Array.Empty<int>(), _swap = Array.Empty<int>();
        private int _count = -1;

        /// <summary>The system of one step length, and how each tie and contact moves them all.</summary>
        private void Prepare(double h)
        {
            (_h, _by) = (h, 1 / (Beta * h * h));
            int n = 6 * _slices;
            _band = new double[n * Wide];
            for (int i = 0; i < _slices; i++)
            {
                PhysicsScene.AddBlock(_band, Wide, 6 * i, 6 * i, Mat3.Identity, _c.SliceMass[i] * _by);
                PhysicsScene.AddBlock(_band, Wide, 6 * i + 3, 6 * i + 3, _c.SliceInertia[i], _by);
            }

            for (int i = 0; i + 1 < _slices; i++)
            {
                Mat3 d = _pull[i], b = _bend[i], r1 = Mat3.Skew(_c.Sections[i].Centre - _c.SliceCentre[i]), r2 = Mat3.Skew(_c.Sections[i].Centre - _c.SliceCentre[i + 1]);
                Mat3 d1 = d * r1, d2 = d * r2, t2 = r2.Transpose();
                int one = 6 * i, two = one + 6;
                PhysicsScene.AddBlock(_band, Wide, one, one, d, 1);
                PhysicsScene.AddBlock(_band, Wide, one + 3, one, d1.Transpose(), -1);
                PhysicsScene.AddBlock(_band, Wide, one + 3, one + 3, r1.Transpose() * d1 + b, 1);
                PhysicsScene.AddBlock(_band, Wide, two, two, d, 1);
                PhysicsScene.AddBlock(_band, Wide, two + 3, two, d2.Transpose(), -1);
                PhysicsScene.AddBlock(_band, Wide, two + 3, two + 3, t2 * d2 + b, 1);
                PhysicsScene.AddBlock(_band, Wide, two, one, d, -1);
                PhysicsScene.AddBlock(_band, Wide, two, one + 3, d1, 1);
                PhysicsScene.AddBlock(_band, Wide, two + 3, one, t2 * d, 1);
                PhysicsScene.AddBlock(_band, Wide, two + 3, one + 3, t2 * d1 + b, -1);
            }

            PhysicsScene.CholeskyBand(_band, n, Band);
            if (_turns.Length != _others.Count)
            {
                _turns = new Mat3[_others.Count];
                for (int i = 0; i < _turns.Length; i++) _turns[i] = _others[i].Inertia.Inverse();
            }

            if (_sliceTurns.Length != _slices)
            {
                _sliceTurns = new Mat3[_slices];
                for (int i = 0; i < _slices; i++) _sliceTurns[i] = _c.SliceInertia[i].Inverse();
            }

            double[] Moves(Row r, double[] fa, double[] fb)
            {
                var moves = new double[_n];
                bool within = false;
                void Put(int on, double[] f, double sign)
                {
                    if (on < 0) return;
                    if (on < _slices)
                    {
                        within = true;
                        for (int k = 0; k < 6; k++) moves[6 * on + k] += sign * f[k];
                        return;
                    }

                    var o = _others[on - _slices];
                    double s = sign / (_by * o.Mass);
                    var t = _turns[on - _slices] * new Vec3(f[3], f[4], f[5]) * (sign / _by);
                    for (int k = 0; k < 3; k++) moves[6 * on + k] += s * f[k];
                    moves[6 * on + 3] += t.X;
                    moves[6 * on + 4] += t.Y;
                    moves[6 * on + 5] += t.Z;
                }

                Put(r.A, fa, 1);
                Put(r.B, fb, -1);
                if (within) PhysicsScene.SolveBand(_band, n, Band, moves);
                return moves;
            }

            foreach (var r in _rows)
            {
                r.Moves = Moves(r, r.Fa, r.Fb);
                r.Bare = r.Rub > 0 ? Moves(r, r.Ja, r.Jb) : r.Moves;
            }

            int c = _rows.Count;
            _between = new double[c, c];
            _slides = new double[c, c];
            for (int j = 0; j < c; j++) Column(j);
            for (int i = 0; i < c; i++)
                if (!_rows[i].Touch) _rows[i].Soft = 1e-5 * Math.Max(_between[i, i], 1e-300);
                else _rows[i].Late = Math.Max(0, 1 - _rows[i].Soft / Math.Max(_between[i, i], 1e-300));
            _count = -1;
        }

        /// <summary>How a row's push moves every row's two ends, with its friction or without it, whichever it has now.</summary>
        private void Column(int j)
        {
            var moves = Moved(_rows[j]);
            for (int i = 0; i < _rows.Count; i++)
            {
                _between[i, j] = Apart(_rows[i], moves);
                if (_rows[i].Rub > 0) _slides[i, j] = Along(_rows[i], moves);
            }
        }

        private static double[] Moved(Row r) => r.Rub > 0 && !r.Rubs ? r.Bare : r.Moves;

        /// <summary>How far a row's two ends have come apart along it.</summary>
        private static double Apart(Row r, double[] x) => Between(r, r.Ja, r.Jb, x);

        /// <summary>[surtunme-yonu] How far (or how fast) the first has slid over the second the way the friction pushes it.</summary>
        private static double Along(Row r, double[] x) => Between(r, r.Ta, r.Tb, x);

        private static double Between(Row r, double[] a, double[] b, double[] x)
        {
            double s = 0;
            if (r.A >= 0)
                for (int k = 0; k < 6; k++) s += a[k] * x[6 * r.A + k];
            if (r.B >= 0)
                for (int k = 0; k < 6; k++) s -= b[k] * x[6 * r.B + k];
            return s;
        }

        /// <summary>
        /// [surtunme-yonu] Friction only brakes: it acts on two that slide against it, and lets go of them where they would slide along with it. A push that
        /// always came with its friction drove what it should have held: a splinter's tip, light and far out from where it was pressed, got 33 times the
        /// energy at every step.
        /// </summary>
        private void Rub(int i, bool on)
        {
            _rows[i].Rubs = on;
            Column(i);
            _count = -1;
        }

        private static double SoftOf(Row r) => r.Touch ? OwnSoft(r) / ((1 + r.Late) * r.Share) : r.Soft;

        private static double OwnSoft(Row r) => r.Mode == 2 ? r.Soft * r.Back * r.Back : r.Soft;

        /// <summary>[sacma-gerilme] What a contact's spring presses with as the step ends (N), of the push the step takes of it.</summary>
        private static double Force(Row r, double push) => push / ((1 + r.Late) * r.Share);

        /// <summary>The pushes of the rows that act now, for how far apart they would be without them.</summary>
        private void Push(double[] want, double[] push)
        {
            int m = 0;
            bool same = _count >= 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Touch && _rows[i].Mode == 0) continue;
                int id = _rows[i].Touch ? 4 * i + _rows[i].Mode : 4 * i;
                if (m >= _active.Length) Array.Resize(ref _active, 2 * m + 8);
                same &= m < _count && _active[m] == id;
                _active[m++] = id;
            }

            Array.Clear(push, 0, push.Length);
            if (!same || m != _count)
            {
                _count = m;
                _lu = new double[m * m];
                _swap = new int[m];
                for (int i = 0; i < m; i++)
                {
                    for (int j = 0; j < m; j++) _lu[i * m + j] = _between[_active[i] / 4, _active[j] / 4];
                    _lu[i * m + i] += SoftOf(_rows[_active[i] / 4]);
                }

                for (int k = 0; k < m; k++)
                {
                    int p = k;
                    for (int i = k + 1; i < m; i++)
                        if (Math.Abs(_lu[i * m + k]) > Math.Abs(_lu[p * m + k])) p = i;
                    _swap[k] = p;
                    if (p != k)
                        for (int j = 0; j < m; j++) (_lu[k * m + j], _lu[p * m + j]) = (_lu[p * m + j], _lu[k * m + j]);
                    double d = _lu[k * m + k];
                    if (d == 0) d = _lu[k * m + k] = 1e-300;
                    for (int i = k + 1; i < m; i++)
                    {
                        double f = _lu[i * m + k] /= d;
                        if (f == 0) continue;
                        for (int j = k + 1; j < m; j++) _lu[i * m + j] -= f * _lu[k * m + j];
                    }
                }
            }

            if (_y.Length < m) _y = new double[m];
            var y = _y;
            for (int i = 0; i < m; i++) y[i] = want[_active[i] / 4];
            // [kacik-bag] all the rows' swaps first: what is below the diagonal was swapped along with them
            for (int k = 0; k < m; k++) (y[k], y[_swap[k]]) = (y[_swap[k]], y[k]);
            for (int k = 0; k < m; k++)
                for (int i = k + 1; i < m; i++) y[i] -= _lu[i * m + k] * y[k];

            for (int i = m - 1; i >= 0; i--)
            {
                for (int j = i + 1; j < m; j++) y[i] -= _lu[i * m + j] * y[j];
                y[i] /= _lu[i * m + i];
            }

            for (int i = 0; i < m; i++) push[_active[i] / 4] = y[i];
        }

        /// <summary>How long (s) the part's slowest swing is, held as it is, with what strikes it going along (<paramref name="with"/>) and by itself.</summary>
        private void Slowest(out double own, out double with)
        {
            // a uniform bar's first swing: free 22.4, on two supports π², held at one end 3.52 of √(E·I/(ρA·L⁴))
            double soft = _c.Bends * _c.Length * _c.Length / _e, heaviest = 0, next = 0, strikes = 0;
            bool tied = false, rests = false;
            foreach (var r in _rows)
            {
                // [sira-vurus] a contact names its two either way round
                bool first = r.A >= 0 && r.A < _slices;
                if (!first && !(r.B >= 0 && r.B < _slices)) continue;
                int beside = first ? r.B : r.A;
                double its = beside < 0 ? double.PositiveInfinity : beside < _slices ? 0 : _others[beside - _slices].Mass;
                if (!r.Touch)
                {
                    if (its < 0.1 * _c.Mass) continue;
                    tied = true;
                    if (its > heaviest) (heaviest, next) = (its, heaviest);
                    else if (its < heaviest && its > next) next = its;
                }
                else if (r.Struck) strikes = Math.Max(strikes, double.IsInfinity(its) ? _c.Mass : its);
                else rests = true;
            }

            double per = tied ? 3.52 : rests ? 9.87 : 22.4, loaded = _c.Mass + (tied && !double.IsInfinity(next) ? 4 * next : 0);
            own = 2 * Math.PI / per * Math.Sqrt(loaded * soft);
            double going = 2 * Math.PI * Math.Sqrt(strikes * soft / (tied ? 3 : 48));
            with = Math.Sqrt(own * own + going * going);
        }

        /// <summary>
        /// The blow and the part's swing after it. <paramref name="shortest"/>: how long the shortest blow lasts on a rigid part (s). Ends at the
        /// first section past its strength; else gives the section that came nearest.
        /// </summary>
        public Outcome? Run(double shortest, bool toTheEnd = false, bool watch = false)
        {
            Slowest(out double own, out double with);
            double first = double.PositiveInfinity, last = 0;
            foreach (var r in _rows)
                if (r.Struck) (first, last) = (Math.Min(first, r.Start), Math.Max(last, r.Start));
            if (double.IsInfinity(first)) return null;
            foreach (var r in _rows) r.Rubs = r.Rub > 0;
            Prepare(shortest / (_bounce != null ? _steps : InBlow));
            double end = last - first + shortest + (_bounce != null ? 2 : 0.75) * with, over = double.NaN;

            int rows = _rows.Count, k = _c.Sections.Length;
            double[] x = new double[_n], v = new double[_n], a = new double[_n], to = new double[_n], free = new double[_n], before = new double[_n], want = new double[rows], push = new double[rows], apart = new double[rows];
            foreach (var r in _rows)
            {
                r.Mode = r.Touch && r.Held > 0 ? 1 : 0;
                r.Begun = !(r.Struck && r.Start > first);
                r.Closes = r.Speed;
                r.From = 0;
                r.Deepest = r.Held;
                (r.Was, r.Pushed, r.Share, r.Left) = (r.Held, r.Held / r.Soft, 1, 0);
            }

            _ghost = new double[rows];

            // the sections' stress by each share of their load, for a quick look: the exact one only where that is past the most so far
            var bound = new (double Pull, double Mu, double Mv, double Across, double Twist)[k];
            for (int i = 0; i < k; i++)
            {
                var s = _c.Sections[i];
                double umax = 0, vmax = 0, det = s.Iuu * s.Ivv - s.Iuv * s.Iuv;
                foreach (var (pu, pv) in s.Outline) (umax, vmax) = (Math.Max(umax, Math.Abs(pu)), Math.Max(vmax, Math.Abs(pv)));
                bound[i] = (1 / s.Area, (s.Ivv * vmax + Math.Abs(s.Iuv) * umax) / det, (s.Iuu * umax + Math.Abs(s.Iuv) * vmax) / det, 1.5 / s.Area * 1.2, s.TwistModulus > 0 ? 1.4 / s.TwistModulus : 0);
                if (s.Cracks == null) continue;
                double more = 1;   // [yarim-catlak] a section with a crack in it gives under less
                foreach (var c in s.Cracks) more = Math.Max(more, c.Most * _least);
                bound[i] = (bound[i].Pull * more, bound[i].Mu * more, bound[i].Mv * more, bound[i].Across * more, bound[i].Twist * more);
            }

            var passes = Passes(bound);   // [darbe-hizi]

            Outcome? worst = null;
            double most = 0, peak = 0, t = 0, crossed = double.NaN;
            int steps = 0;
            while (t < end && steps < (_bounce != null ? 4 * Most : Most))
            {
                // (a blow told to its end comes back through the same contact: they grow once only)
                if (steps > 0 && steps % Even == 0 && (_bounce == null || steps == Even)) Prepare(_h * 2);
                steps++;
                t += _h;
                Ahead(x, v, a, to);
                for (int i = 0; i < _slices; i++)
                {
                    int at = 6 * i;
                    double m = _c.SliceMass[i] * _by;
                    var w = _c.SliceInertia[i] * new Vec3(to[at + 3], to[at + 4], to[at + 5]) * _by;
                    (free[at], free[at + 1], free[at + 2]) = (m * to[at], m * to[at + 1], m * to[at + 2]);
                    (free[at + 3], free[at + 4], free[at + 5]) = (w.X, w.Y, w.Z);
                }

                PhysicsScene.SolveBand(_band, 6 * _slices, Band, free);
                for (int i = 6 * _slices; i < _n; i++) free[i] = to[i];

                for (int i = 0; i < rows; i++)
                {
                    var r = _rows[i];
                    if (!r.Begun && t >= r.Start - first) Begin(r, x, v);
                    apart[i] = Apart(r, free);
                    if (r.Rub > 0 && r.Slid + Along(r, v) <= 0 != r.Rubs) Rub(i, !r.Rubs);
                }

                int rounds = Together + 4 * rows;
                bool plain = false;

                for (int round = 0; ; round++)
                {
                    for (int i = 0; i < rows; i++)
                    {
                        var r = _rows[i];
                        want[i] = Closed(r, t - first0(r)) - apart[i] - (r.Mode == 2 ? (1 - r.Back * r.Back) * r.Deepest : 0);
                    }

                    Push(want, push);
                    // (all that are wrong at once, and where that goes round in circles the first of them alone, which comes to an end)
                    bool changed = false, alone = round >= Together;
                    for (int i = 0; i < rows && !(alone && changed); i++)
                    {
                        var r = _rows[i];
                        if (!There(r)) continue;
                        if (r.Mode == 0)
                        {
                            double deep = Closed(r, t - first0(r)) - apart[i];
                            for (int j = 0; j < rows; j++) deep -= _between[i, j] * push[j];
                            if (deep <= (1 - r.Back * r.Back) * r.Deepest * (1 + 1e-9) + 1e-15) continue;
                            r.Mode = deep >= r.Deepest ? 1 : 2;
                            changed = true;
                        }
                        else if (push[i] < 0)
                        {
                            r.Mode = 0;
                            changed = true;
                        }
                        else if (r.Mode == 1 && Force(r, push[i]) * r.Soft < r.Deepest * (1 - 1e-9))
                        {
                            r.Mode = 2;
                            changed = true;
                        }
                        else if (r.Mode == 2 && Force(r, push[i]) * r.Soft > r.Deepest * (1 + 1e-9))
                        {
                            r.Mode = 1;
                            changed = true;
                        }
                    }

                    if (!changed)
                        for (int i = 0; i < rows; i++)
                        {
                            var r = _rows[i];
                            if (!r.Rubs || !(push[i] > 0)) continue;
                            double slides = r.Slid + Along(r, v) + _h * (1 - Gamma) * Along(r, a) + _h * Gamma * _by * (Along(r, free) - Along(r, to));
                            for (int j = 0; j < rows; j++) slides += _h * Gamma * _by * _slides[i, j] * push[j];
                            if (!(slides > 0)) continue;
                            Rub(i, false);
                            changed = true;
                            rounds++;
                        }

                    if (!changed) break;
                    if (round < rounds) continue;
                    if (plain) break;

                    // (what friction pushes sideways may leave them without an answer; without it there is always one)
                    plain = true;
                    rounds = round + Together + 4 * rows;
                    for (int i = 0; i < rows; i++)
                        if (_rows[i].Rubs) Rub(i, false);
                }

                bool within = Within(t, first, apart, want, push);
                bool pressing = false;
                double struck = 0;
                for (int i = 0; i < rows; i++)
                {
                    var r = _rows[i];
                    if (r.Touch)
                    {
                        if (push[i] < 0 && !(within && r.Mode == 0)) push[i] = 0;
                        if (r.Mode == 1) r.Deepest = Math.Max(r.Deepest, Force(r, push[i]) * r.Soft);
                        if (r.Struck)
                        {
                            pressing |= r.Mode != 0 || !r.Begun || r.Deepest <= r.Held;
                            struck += r.Mode == 0 ? push[i] : Force(r, push[i]);
                        }
                    }

                    double p = push[i];
                    if (p != 0) Add(Moved(r), p, free);
                }

                peak = Math.Max(peak, struck);
                if (_bounce == null) Array.Copy(x, before, _n);
                Arrive(free, to, x, v, a);
                for (int i = 0; i < rows; i++)
                {
                    var r = _rows[i];
                    if (!r.Touch) continue;
                    r.Pushed = r.Mode == 0 ? 0 : Force(r, push[i]);
                    r.Left = (1 - r.Late) * r.Pushed;
                    if (r.Left != push[i]) Leave(r, r.Left - push[i], a);
                }

                for (int i = 0; i < rows; i++)
                {
                    var r = _rows[i];
                    if (!r.Touch) continue;
                    if (r.Share != 1) (r.Share, _count) = (1, -1);
                    r.Was = There(r) ? Closed(r, t - first0(r)) - Apart(r, x) : 0;
                }

                // [canli-hasar] past its strength: watched on, for whether what struck it is gone or comes again
                if (!double.IsNaN(crossed))
                {
                    if (pressing) worst = new Outcome(worst!.Value.At, worst.Value.Load, worst.Value.When, true, peak, steps);
                    if (pressing || t > crossed + 0.5 * own) break;
                    continue;
                }

                if (pressing) over = double.NaN;
                else if (double.IsNaN(over)) over = t;
                if (_bounce != null)
                {
                    // [esneme-sekme] what it gives back is all given once the two have been apart for half the part's swing
                    if (double.IsNaN(over) || t <= over + 0.5 * own) continue;
                    Left(_bounce, v, over, steps);
                    break;
                }

                if (!double.IsNaN(over) && t > over + 0.5 * own) break;

                double soonest = 2;   // [kopma-ani] how far into this step the first section parts
                for (int i = 0; i < k; i++)
                {
                    if (!_c.Parts[i] || AtMost(passes, i, x) <= most * _least) continue;
                    var (force, moment) = Through(i, x);
                    if (_calmForce != null) (force, moment) = (force + _calmForce[i], moment + _calmMoment![i]);
                    var s = _c.Sections[i];
                    var b = bound[i];
                    double along = force.Dot(s.Normal), twist = moment.Dot(s.Normal);
                    double rough = Math.Abs(along) * b.Pull + Math.Abs(moment.Dot(s.U)) * b.Mu + Math.Abs(moment.Dot(s.V)) * b.Mv + (force - s.Normal * along).Length * b.Across + Math.Abs(twist) * b.Twist;
                    if (rough <= most * _least) continue;
                    var load = s.Of(force, moment, _strength);
                    if (load.Used <= most) continue;
                    if (load.Used > 1 && !toTheEnd)
                    {
                        var (at, then) = Parts(i, before, force, moment, load);
                        if (at >= soonest) continue;
                        (soonest, most) = (at, 1);
                        worst = new Outcome(s, then, first + t - (1 - at) * _h, pressing, peak, steps);
                        continue;
                    }

                    most = load.Used;
                    worst = new Outcome(s, load, first + t, pressing, peak, steps);
                }

                if (most < 1 || toTheEnd) continue;
                if (!watch || pressing) break;
                crossed = t;
            }

            return worst is { } o ? new Outcome(o.At, o.Load, o.When, o.Pressed, peak, steps) : (Outcome?)null;

            double first0(Row r) => r.Struck ? r.Start - first : 0;
        }

        /// <summary>
        /// [kopma-ani] How far into the step a section that held as it began reaches its strength, and what goes through it then: a hard thing on a splinter's tip
        /// presses, a step on, with a hundred times what the tip bears, and it has long parted by then.
        /// </summary>
        private (double At, SolidSection.Load Load) Parts(int i, double[] before, Vec3 force, Vec3 moment, SolidSection.Load after)
        {
            var (f0, m0) = Through(i, before);
            if (_calmForce != null) (f0, m0) = (f0 + _calmForce[i], m0 + _calmMoment![i]);
            var s = _c.Sections[i];
            SolidSection.Load At(double share) => s.Of(f0 + (force - f0) * share, m0 + (moment - m0) * share, _strength);
            double low = 0, high = 1, under = At(0).Used - 1, past = after.Used - 1;
            if (under >= 0) return (0, At(0));
            for (int turn = 0; turn < 30 && past > 1e-3; turn++)
            {
                double next = low + (high - low) * Math.Clamp(-under / (past - under), 0.02, 0.98);
                var load = At(next);
                if (load.Used >= 1) (high, past, after) = (next, load.Used - 1, load);
                else (low, under) = (next, load.Used - 1);
            }

            return (high, after);
        }

        private static double Closed(Row r, double since) => r.Touch ? r.Held + r.From + (since > 0 ? r.Closes * since : 0) : 0;

        /// <summary>
        /// [sekme-adimi] A touch begins and ends within a step. What a contact does in a step is its mean push over the way the two go in it, so one that meets
        /// with a share θ of the way left pushes θ/2 of what its spring has at the end, and one that parts with a share θ of the way done θ/2 of what it had
        /// at the start: just what the spring takes up, and gives back. [sacma-gerilme] All of it in that same step: what was too much was once taken back in
        /// the next as well, and a tip that swings many times within a step came towards that pull and got more from it at every touch.
        /// </summary>
        private bool Within(double t, double first, double[] apart, double[] want, double[] push)
        {
            bool any = false;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (!There(r) || (r.Mode == 0) == (r.Pushed == 0)) continue;
                double rests = (1 - r.Back * r.Back) * r.Deepest, deep = Closed(r, t - (r.Struck ? r.Start - first : 0)) - apart[i];
                for (int j = 0; j < _rows.Count; j++) deep -= _between[i, j] * push[j];
                double share;
                if (r.Mode == 0)
                {
                    double gone = r.Was - deep;
                    if (!(gone > 0)) continue;
                    share = Math.Max(0, (r.Was - rests) / gone) * r.Pushed / Math.Max(r.Left, 1e-300);
                }
                else
                {
                    // (how deep it goes with that share of its push, its own give and the bodies' together)
                    double way = deep + _between[i, i] * push[i] - rests, gap = Math.Max(0, rests - r.Was), stiff = 1 + _between[i, i] / OwnSoft(r);
                    if (!(way > 0) || gap == 0) continue;
                    double into = (way - gap + Math.Sqrt((way - gap) * (way - gap) + 4 * stiff * way * gap)) / (2 * stiff);
                    share = into / (into + gap) / (1 + r.Late);
                }

                if (!(share < 1)) continue;
                if (!any) Array.Clear(_ghost, 0, _ghost.Length);
                any = true;
                if (r.Mode == 0) _ghost[i] = -(1 - share) * r.Left;
                else (r.Share, _count) = (Math.Max(share, 1e-12), -1);
            }

            if (!any) return false;
            for (int i = 0; i < _rows.Count; i++)
                for (int j = 0; j < _rows.Count; j++) want[i] -= _between[i, j] * _ghost[j];
            Push(want, push);
            for (int i = 0; i < _rows.Count; i++)
                if (_rows[i].Touch && _rows[i].Mode == 0) push[i] = _ghost[i];
            return true;
        }

        /// <summary>A contact there now: met, or one that stood on the other before.</summary>
        private static bool There(Row r) => r.Touch && (r.Begun || r.Held > 0);

        /// <summary>[sacma-gerilme] More of a contact's push (N) in how its two ends speed up as the step ends: the next step's half of it.</summary>
        private void Leave(Row r, double push, double[] a)
        {
            bool rubs = r.Rub == 0 || r.Rubs;
            void Put(int on, double[] f, double by)
            {
                if (on < 0) return;
                var turns = (on < _slices ? _sliceTurns[on] : _turns[on - _slices]) * new Vec3(f[3], f[4], f[5]);
                double m = by / (on < _slices ? _c.SliceMass[on] : _others[on - _slices].Mass);
                int at = 6 * on;
                (a[at], a[at + 1], a[at + 2]) = (a[at] + m * f[0], a[at + 1] + m * f[1], a[at + 2] + m * f[2]);
                (a[at + 3], a[at + 4], a[at + 5]) = (a[at + 3] + by * turns.X, a[at + 4] + by * turns.Y, a[at + 5] + by * turns.Z);
            }

            Put(r.A, rubs ? r.Fa : r.Ja, push);
            Put(r.B, rubs ? r.Fb : r.Jb, -push);
        }

        private double[] _ghost = Array.Empty<double>();

        /// <summary>
        /// A contact that meets once others have: the speed it closes at is the engine's, which has the part's whole motion from the blows
        /// before it already; what it bends besides is added to it.
        /// </summary>
        private void Begin(Row r, double[] x, double[] v)
        {
            r.Begun = true;
            var (moves, turns) = AsRigid(v);
            var rigid = new double[_n];
            Array.Copy(v, rigid, _n);
            for (int i = 0; i < _slices; i++)
            {
                var u = moves + turns.Cross(_c.SliceCentre[i]);
                int at = 6 * i;
                (rigid[at], rigid[at + 1], rigid[at + 2], rigid[at + 3], rigid[at + 4], rigid[at + 5]) = (u.X, u.Y, u.Z, turns.X, turns.Y, turns.Z);
            }

            r.From = Apart(r, x);
            r.Closes = r.Speed + Apart(r, rigid);
        }

        /// <summary>[darbe-hizi] Rows and columns of one section in <see cref="Passes"/>: eight shares (two of them empty) of the twelve ways its two slices move, and the calm's.</summary>
        private const int Shares = 8, Ways = 13;

        /// <summary>
        /// [darbe-hizi] Each section's rough stress as shares of how its two slices move (its pull, its two bendings, its twist and its two shears, each with the most it makes
        /// of it): the look at every section of every step is a dozen columns added up, and only what may be the most so far is worked out.
        /// </summary>
        private double[] Passes((double Pull, double Mu, double Mv, double Across, double Twist)[] bound)
        {
            int k = _c.Sections.Length;
            var all = new double[k * Shares * Ways];
            var one = new double[12];
            for (int i = 0; i < k; i++)
            {
                var (s, b) = (_c.Sections[i], bound[i]);
                void Put(int way, Vec3 force, Vec3 moment)
                {
                    int at = (i * Ways + way) * Shares;
                    (all[at], all[at + 1], all[at + 2], all[at + 3]) = (force.Dot(s.Normal) * b.Pull, moment.Dot(s.U) * b.Mu, moment.Dot(s.V) * b.Mv, moment.Dot(s.Normal) * b.Twist);
                    (all[at + 4], all[at + 5]) = (force.Dot(s.U) * b.Across, force.Dot(s.V) * b.Across);
                }

                for (int j = 0; j < 12; j++)
                {
                    one[j] = 1;
                    var (force, moment) = Through(i, one, 0);
                    Put(j, force, moment);
                    one[j] = 0;
                }

                if (_calmForce != null) Put(12, _calmForce[i], _calmMoment![i]);
            }

            return all;
        }

        /// <summary>No less than the rough stress of a section now (Pa).</summary>
        private static double AtMost(double[] passes, int i, double[] x)
        {
            int one = 6 * i, wide = Vector<double>.Count;
            var columns = passes.AsSpan(i * Ways * Shares, Ways * Shares);
            Span<double> sum = stackalloc double[Shares];
            if (wide == 4)
            {
                var c = MemoryMarshal.Cast<double, Vector<double>>(columns);
                Vector<double> low = c[24], high = c[25];
                for (int j = 0; j < 12; j++)
                {
                    var by = new Vector<double>(x[one + j]);
                    low += by * c[2 * j];
                    high += by * c[2 * j + 1];
                }

                var both = MemoryMarshal.Cast<double, Vector<double>>(sum);
                (both[0], both[1]) = (low, high);
            }
            else
            {
                columns[(12 * Shares)..].CopyTo(sum);
                for (int j = 0; j < 12; j++)
                {
                    double by = x[one + j];
                    var c = columns.Slice(j * Shares, Shares);
                    for (int r = 0; r < 6; r++) sum[r] += by * c[r];
                }
            }

            // (a hair more: it is added up another way than the one that decides)
            return (1 + 1e-9) * (Math.Abs(sum[0]) + Math.Abs(sum[1]) + Math.Abs(sum[2]) + Math.Abs(sum[3]) + Math.Sqrt(sum[4] * sum[4] + sum[5] * sum[5]));
        }

        /// <summary>Where everything would be a step on were nothing to push it: to = x + h·v + h²·(½ − β)·a.</summary>
        private void Ahead(double[] x, double[] v, double[] a, double[] to)
        {
            double h = _h, half = _h * _h * (0.5 - Beta);
            int i = 0, wide = Vector<double>.Count;
            Vector<double> vh = new Vector<double>(h), vhalf = new Vector<double>(half);
            for (; i + wide <= _n; i += wide) (new Vector<double>(x, i) + vh * new Vector<double>(v, i) + vhalf * new Vector<double>(a, i)).CopyTo(to, i);
            for (; i < _n; i++) to[i] = x[i] + h * v[i] + half * a[i];
        }

        private void Add(double[] of, double by, double[] to)
        {
            int i = 0, wide = Vector<double>.Count;
            var vby = new Vector<double>(by);
            for (; i + wide <= _n; i += wide) (new Vector<double>(to, i) + vby * new Vector<double>(of, i)).CopyTo(to, i);
            for (; i < _n; i++) to[i] += by * of[i];
        }

        /// <summary>The step's end: a = (x′ − to)/(β·h²), v += h·((1 − γ)·a₀ + γ·a), x = x′.</summary>
        private void Arrive(double[] free, double[] to, double[] x, double[] v, double[] a)
        {
            int i = 0, wide = Vector<double>.Count;
            Vector<double> by = new Vector<double>(_by), h = new Vector<double>(_h), old = new Vector<double>(1 - Gamma), now = new Vector<double>(Gamma);
            for (; i + wide <= _n; i += wide)
            {
                var at = new Vector<double>(free, i);
                var next = (at - new Vector<double>(to, i)) * by;
                (new Vector<double>(v, i) + h * (old * new Vector<double>(a, i) + now * next)).CopyTo(v, i);
                next.CopyTo(a, i);
                at.CopyTo(x, i);
            }

            for (; i < _n; i++)
            {
                double next = (free[i] - to[i]) * _by;
                v[i] += _h * ((1 - Gamma) * a[i] + Gamma * next);
                a[i] = next;
                x[i] = free[i];
            }
        }

        private (Vec3 Force, Vec3 Moment) Through(int i, double[] x) => Through(i, x, 6 * i);

        /// <summary>What goes through a section: the far side's pull on the near one, and its moment at the section's middle; its two slices' moves from <paramref name="one"/> on.</summary>
        private (Vec3 Force, Vec3 Moment) Through(int i, double[] x, int one)
        {
            int two = one + 6;
            var at = _c.Sections[i].Centre;
            Vec3 t1 = new Vec3(x[one + 3], x[one + 4], x[one + 5]), t2 = new Vec3(x[two + 3], x[two + 4], x[two + 5]);
            var moved = new Vec3(x[two] - x[one], x[two + 1] - x[one + 1], x[two + 2] - x[one + 2]) + t2.Cross(at - _c.SliceCentre[i + 1]) - t1.Cross(at - _c.SliceCentre[i]);
            return (_pull[i] * moved, _bend[i] * (t2 - t1));
        }
    }
}
