using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>One end of a <see cref="CableRope"/>: plugged into a body (or fixed in the world) at a pin.</summary>
    public sealed class RopeEnd
    {
        /// <summary>Body the plug sits in; null = fixed in the world at <see cref="Local"/>.</summary>
        public SceneBody? Body { get; set; }

        /// <summary>Pin position in the body frame (world when <see cref="Body"/> is null).</summary>
        public Vec3 Local { get; set; }

        /// <summary>Direction the plug housing leaves the pin, body frame (headers: up).</summary>
        public Vec3 Exit { get; set; } = Vec3.UnitZ;

        /// <summary>False once the plug has been pulled out of its pin.</summary>
        public bool Attached { get; internal set; } = true;

        /// <summary>
        /// Axial cable force at this plug (N): the wire's own pull, low-pass filtered over a few ms, and the copper's once
        /// it is pulled straight (<see cref="CableRope.Tether"/>).
        /// </summary>
        public double Tension { get; internal set; }

        /// <summary>
        /// [d20-8] Soldered to its pad or terminal: it does not come out of a socket; pulled hard enough, the wire breaks at
        /// the joint instead.
        /// </summary>
        public bool Soldered { get; set; }

        /// <summary>[fis-kayma] How far the plug has slid out of its socket (m); at <see cref="CableRope.PlugTravel"/> it is out.</summary>
        public double Slid { get; internal set; }

        public Vec3 World => Body != null ? Body.ToWorld(Local) : Local;

        public Vec3 ExitWorld => Body != null ? Body.Orientation.Rotate(Exit) : Exit;

        /// <summary>[uc-serit] <see cref="World"/> and <see cref="ExitWorld"/> by the view the ropes have of the bodies.</summary>
        internal Vec3 Seen => Body != null ? Body.SeenPoint(Local) : Local;

        internal Vec3 SeenExit => Body != null ? Body.Seen.Orientation.Rotate(Exit) : Exit;
    }

    /// <summary>
    /// A cable as a physical rope (extended position based dynamics, XPBD): a chain of particles
    /// with the cable's real length and mass per metre, axial and bending stiffness from its
    /// gauge, gravity and air damping, collision with every body shape of a
    /// <see cref="PhysicsScene"/> and the ground (with Coulomb friction against the surface it
    /// lies on), both plugs pinned to their pins and following the bodies. A taut cable pulls on
    /// its connectors; above <see cref="PullOutForce"/> a plug comes out of its pin.
    /// </summary>
    public sealed class CableRope
    {
        private Vec3[] _x, _p, _v;
        private double[] _w, _lambda;
        private double _rest;   // [d20-8] a segment's rest length: its cut length, longer by the permanent stretch
        private Vec3[] _bendLambda;
        private readonly List<SceneBody> _near = new List<SceneBody>();
        private readonly int _pinned = 2;   // the plug housing (pin + one segment) is rigid
        private double _bendScale = 1;

        public CableRope(string id, RopeEnd a, RopeEnd b, double length, double awg)
        {
            Id = id;
            A = a;
            B = b;
            Awg = awg;
            double span = (a.World - b.World).Length;
            Length = Math.Max(Math.Max(0.02, length), span * 1.001);
            int n = (int)Math.Ceiling(Length / 0.010);
            Segments = Math.Max(6, Math.Min(64, n));
            SegmentLength = Length / Segments;

            double area = CrossSection(awg);
            ConductorArea = area;
            double rCu = Math.Sqrt(area / Math.PI);
            Radius = RadiusOf(awg);
            // Copper (8960 kg/m³) plus soft-PVC insulation (1400 kg/m³).
            LinearDensity = area * 8960 + Math.PI * (Radius * Radius - rCu * rCu) * 1400;
            // Elastic bending comes from the soft-PVC jacket (E ≈ 10 MPa for flexible jumper insulation);
            // annealed copper strands yield beyond a tiny curvature (κ ≈ 6 m⁻¹ for a 0.17 mm strand), so
            // they add only a little springback: 2 % of seven free strands (strand = d/3). Plastic set
            // (a wire keeping a bend) is not modelled.
            double rs = rCu / 3;
            BendStiffness = 0.02 * 7 * 117e9 * Math.PI * Math.Pow(rs, 4) / 4 + 10e6 * Math.PI * Math.Pow(Radius, 4) / 4;
            // Effective axial stiffness of a laid, slightly curled stranded wire (≈ 0.2 % of solid copper EA).
            AxialStiffness = Math.Max(15, 2.4e8 * area);
            // Dupont / header contacts let go at a few newtons; heavier leads are screwed or crimped.
            PullOutForce = awg >= 21 ? 3.5 : awg >= 19 ? 12 : 40;

            int count = Segments + 1;
            _x = new Vec3[count];
            _p = new Vec3[count];
            _v = new Vec3[count];
            _w = new double[count];
            _lambda = new double[Segments];
            _bendLambda = new Vec3[count];
            double m = LinearDensity * SegmentLength;
            for (int i = 0; i < count; i++) _w[i] = 1.0 / m;
            _rest = SegmentLength;
            Lay(null);
        }

        public string Id { get; }
        public RopeEnd A { get; }
        public RopeEnd B { get; }
        public double Awg { get; }

        /// <summary>Rest length (m).</summary>
        public double Length { get; }

        public int Segments { get; }
        public double SegmentLength { get; }

        /// <summary>Outer (jacket) radius (m).</summary>
        public double Radius { get; }

        /// <summary>Mass per metre (kg/m).</summary>
        public double LinearDensity { get; }

        /// <summary>Bending stiffness E·I (N·m²).</summary>
        public double BendStiffness { get; }

        /// <summary>Effective axial stiffness E·A (N).</summary>
        public double AxialStiffness { get; }

        /// <summary>Plug retention force (N): beyond it a plug comes out of its pin.</summary>
        public double PullOutForce { get; set; }

        /// <summary>
        /// [fis-kayma] How far a plug slides out of its socket before it is out (m): its contact grips the pin over that length with
        /// <see cref="PullOutForce"/>. A jerk that has less in it than that force over that way leaves it in, a little further out.
        /// </summary>
        public const double PlugTravel = 0.004;

        /// <summary>[fis-kayma] The wire free between the sockets (m): its length and what its plugs have slid out.</summary>
        private double Free => Length + A.Slid + B.Slid;

        /// <summary>Velocity damping (1/s): air and internal friction of the strands.</summary>
        public double Damping { get; set; } = 3.0;

        /// <summary>Jacket friction against parts and floor.</summary>
        public double Friction { get; set; } = 0.5;

        /// <summary>Substeps per <see cref="Step"/> call.</summary>
        public int Substeps { get; set; } = 1;

        public int Iterations { get; set; } = 4;

        /// <summary>Distance along the cable from each plug within which it may touch the part it is plugged into (m).</summary>
        public double PlugClearance { get; set; } = 0.025;

        /// <summary>Particle positions from end A to end B (world).</summary>
        public IReadOnlyList<Vec3> Points => _x;

        // [yan-kablo] where its bits stood when it was last handed over, for whoever draws it while it is stepped on another thread
        private Vec3[]? _shown, _shownNext;

        /// <summary>[yan-kablo] Its bits as they were last kept (<see cref="KeepShown"/>); as they are, when none were.</summary>
        public IReadOnlyList<Vec3> Shown => _shown ?? _x;

        /// <summary>[yan-kablo] Keeps its bits as they stand now for <see cref="Shown"/>: written aside and put in place at once.</summary>
        internal void KeepShown()
        {
            var next = _shownNext is { } free && free.Length == _x.Length ? free : new Vec3[_x.Length];
            Array.Copy(_x, next, _x.Length);
            _shownNext = _shown;
            _shown = next;
        }

        /// <summary>Largest penetration of a particle into a body or the floor after the last step (m).</summary>
        public double MaxPenetration
        {
            get
            {
                if (_scene == null) return 0;
                _scene.SeeBodies();
                return Penetration(_scene);
            }
        }

        /// <summary>True while the cable lies still and nothing near it moves (it is then not stepped).</summary>
        public bool Resting => _asleep;

        /// <summary>[phys] Carried with the rigid body it lies in (see <see cref="Carried"/>).</summary>
        public bool Carrying => _carry;

        /// <summary>Bodies close enough to touch the wire at its last step.</summary>
        public IReadOnlyList<SceneBody> NearBodies => _near;

        private PhysicsScene? _scene;
        private bool _asleep;

        /// <summary>
        /// [em-alan] Forces on the rope's particles from outside it (N each, held through the step), such as a field's push on
        /// the current it carries; null for none. A sleeping rope wakes when they change by more than a hundredth of a
        /// particle's weight.
        /// </summary>
        public Vec3[]? ExternalLoad
        {
            get => _load;
            set
            {
                if (value != null && value.Length != Segments + 1) throw new ArgumentException("one force a particle", nameof(value));
                _load = value;
            }
        }

        private Vec3[]? _load, _sleepLoad;
        private double _still;
        private Vec3 _lastA, _lastB;

        /// <summary>Raised when a plug is pulled out (end, force in N).</summary>
        public event Action<RopeEnd, double>? Unplugged;

        /// <summary>[d20-8] Raised when the wire breaks (the end it broke at, the pull in N).</summary>
        public event Action<RopeEnd, double>? Broke;

        /// <summary>
        /// [perf] While on (the cables stepped side by side on the cores), what the rope does to the scene waits, in order,
        /// for <see cref="Flush"/>: the forces on bodies and the plugs it pulls out. Its own motion is the same either way,
        /// and flushed rope by rope in the cables' order, every body gets the same forces added in the same order.
        /// </summary>
        internal bool Deferred { get; set; }

        private readonly List<(SceneBody Body, Vec3 Force, Vec3 At, Vec3 Torque)> _forces = new List<(SceneBody Body, Vec3 Force, Vec3 At, Vec3 Torque)>();
        private readonly List<(RopeEnd End, double Force, bool Broke)> _releases = new List<(RopeEnd End, double Force, bool Broke)>();

        /// <summary>
        /// [uc-serit] What the wire's copper sets for the solver (<see cref="Stretch"/>). It waits with the forces while <see cref="Deferred"/>:
        /// the solver reads the tether within its step, which may be under way on another thread.
        /// </summary>
        private struct Pulled
        {
            public bool Waits, Enabled;
            public double Length, Stiffness, MaxForce, GuideLength, CurlFrom, CurlStiffness;
            public Vec3? GuideA, GuideB;
        }

        private Pulled _pulled;

        /// <summary>[tel-halka] The openings a taut wire runs through, from plug A on (the part, and where on it): the copper pulls on their parts.</summary>
        private readonly List<(SceneBody Body, Vec3 At)> _through = new List<(SceneBody Body, Vec3 At)>(2);

        /// <summary>
        /// [tel-halka] The wire's own pull, its curl's, where it runs through openings on parts that can go: it pulls on them as on the plugs. Given to the plugs
        /// alone, a fifth of what a ring of 20 g weighs was pulled out of nothing.
        /// </summary>
        private SceneTether? _curl;

        /// <summary>
        /// How far the wire is pulled straight through its openings: 0 slack (what it does to its plugs and openings is what its bits push there), 1 with its curl
        /// out (all of it is the solver's, and its weight lies on them by the lever). Between, both in that share: from one to the other at once, the wire threw a
        /// ring lighter than itself.
        /// </summary>
        private double Strung => _curl != null && _through.Count > 0 && Pull > 0 ? Math.Min(1, Pull / CurlForce) : 0;

        private void SetTether(in Pulled set)
        {
            if (Tether is not { } t) return;
            if (Deferred)
            {
                _pulled = set;
                _pulled.Waits = true;
                return;
            }

            t.Enabled = set.Enabled;
            if (_curl != null) _curl.Enabled = set.Enabled && _through.Count > 0;
            if (!set.Enabled) return;
            t.Length = set.Length;
            t.Stiffness = set.Stiffness;
            t.MaxForce = set.MaxForce;
            t.GuideA = set.GuideA;
            t.GuideB = set.GuideB;
            t.GuideLength = set.GuideLength;
            bool same = t.Wraps.Count == _through.Count;
            for (int i = 0; i < _through.Count && same; i++) same = ReferenceEquals(t.Wraps[i].Body, _through[i].Body) && t.Wraps[i].LocalCentre.Equals(_through[i].At);
            if (_curl != null)
            {
                _curl.Length = set.CurlFrom;
                _curl.Stiffness = set.CurlStiffness;
                _curl.MaxForce = CurlForce;
            }

            if (same) return;
            t.Wraps.Clear();
            foreach (var (body, at) in _through) t.Wraps.Add(new TetherWrap(body, at, Vec3.Zero, 0, 1, 0));
            if (_curl == null) return;
            _curl.Wraps.Clear();
            foreach (var (body, at) in _through) _curl.Wraps.Add(new TetherWrap(body, at, Vec3.Zero, 0, 1, 0));
        }

        /// <summary>[perf] Hands the scene what waited while <see cref="Deferred"/>: the forces, then the plugs that came out.</summary>
        internal void Flush()
        {
            if (_pulled.Waits) SetTether(_pulled);
            _pulled = default;
            foreach (var (body, force, at, torque) in _forces) Give(body, force, at, torque);
            _forces.Clear();
            foreach (var (end, force, broke) in _releases)
            {
                if (!broke) PlugOut(ref ReferenceEquals(end, A) ? ref _endA : ref _endB);
                if (broke) Broke?.Invoke(end, force);
                else Unplugged?.Invoke(end, force);
            }

            _releases.Clear();
        }

        private readonly List<(SceneBody Body, Vec3 At)> _pushed = new List<(SceneBody Body, Vec3 At)>();   // whom it pushed in its last step

        /// <summary>
        /// [uc-serit] The largest share of the wire's own give a part it is plugged into, or pushed in its last step, has: by how much
        /// the part's answer to the wire's push asks the wire to push again. In a row the answer reaches the wire a step late and
        /// dies out below one; with the bodies stepped at the same time it comes later still (a' = -μ(2a - a₋₁), two steps on), and
        /// grows from 0.42 up.
        /// </summary>
        internal double AnswerOf(PhysicsScene scene)
        {
            double piece = LinearDensity * SegmentLength, most = 0;
            foreach (var end in new[] { A, B })
                if (end.Attached && end.Body is { } b) most = Math.Max(most, scene.GiveOf(b, end.World + end.ExitWorld.Normalized() * SegmentLength) * Math.Max(1, b.WirePlugs));
            foreach (var (b, at) in _pushed) most = Math.Max(most, scene.GiveOf(b, at));
            return most * piece;
        }

        private void Push(SceneBody body, Vec3 force, Vec3 at, Vec3 torque = default)
        {
            bool known = false;
            for (int i = _pushed.Count - 1; i >= 0 && !known; i--) known = ReferenceEquals(_pushed[i].Body, body);
            if (!known) _pushed.Add((body, at));
            if (Deferred) _forces.Add((body, force, at, torque));
            else Give(body, force, at, torque);
            if (_atEnds) return;
            int k = _leans.FindIndex(l => ReferenceEquals(l.Body, body));
            if (k < 0)
            {
                k = _leans.Count;
                _leans.Add((body, Vec3.Zero, Vec3.Zero));
            }

            _leans[k] = (body, _leans[k].Force + force, _leans[k].Torque + (at - body.Seen.Position).Cross(force) + torque);
        }

        /// <summary>
        /// [uyuyan-tel] What the wire lay on and against in its last step, how hard, and how that turned it about its centre: a wire at rest goes on doing so. Only its plugs did,
        /// and a part under it was let go the moment the wire fell asleep: a resistor of 0.1 g hopped up at 6 mm/s and woke it, four times a second.
        /// </summary>
        private readonly List<(SceneBody Body, Vec3 Force, Vec3 Torque)> _leans = new List<(SceneBody Body, Vec3 Force, Vec3 Torque)>();

        private bool _atEnds;   // what is handed over now is the plugs' and the strung wire's (Ends): asleep it does that itself

        /// <summary>The push of what it lies on while it sleeps; returns the impulse (N·s) all of it gives the wire.</summary>
        private Vec3 Lean(double dt)
        {
            var sum = Vec3.Zero;
            foreach (var (body, force, torque) in _leans)
            {
                if (Deferred) _forces.Add((body, force, body.Seen.Position, torque));
                else Give(body, force, body.Seen.Position, torque);
                sum -= force * dt;
            }

            return sum;
        }

        private static void Give(SceneBody body, Vec3 force, Vec3 at, Vec3 torque)
        {
            body.AddForceAtPoint(force, at);
            if (torque.LengthSquared > 0) body.AddTorque(torque);
        }

        public static double CrossSection(double awg)
        {
            double d = 0.127e-3 * Math.Pow(92.0, (36.0 - awg) / 39.0);
            return Math.PI * d * d / 4.0;
        }

        /// <summary>Default cable length when none is given: the distance between the pins plus slack (m).</summary>
        /// <summary>Outer radius of an insulated wire of the gauge (m): the copper plus 0.3 mm of PVC.</summary>
        public static double RadiusOf(double awg) => Math.Sqrt(CrossSection(awg) / Math.PI) + 0.0003;

        /// <summary>
        /// A wire cut to its run (the way between the pins, see <see cref="CableRouter"/>) with 10 % and 15 mm to spare:
        /// a few centimetres of extra lead bunched up in a crowded fuselage would be pressed into the parts around it.
        /// </summary>
        public static double DefaultLength(double span) => Math.Max(0.04, 1.1 * span + 0.015);

        /// <summary>A cable cut to its way and tied along it: 2 % and 4 mm of slack.</summary>
        public static double TiedLength(double run) => Math.Max(0.02, 1.02 * run + 0.004);

        // ================================================================ layout

        /// <summary>
        /// Lays the cable out as an arch above its pins (so it can fall and drape over whatever
        /// lies below) with the given length; <paramref name="previous"/> reuses an earlier shape.
        /// </summary>
        public void Lay(IReadOnlyList<Vec3>? previous)
        {
            SeeEnds();
            int count = Segments + 1;
            if (previous != null && previous.Count >= 2)
            {
                for (int i = 0; i < count; i++)
                {
                    double t = i / (double)Segments * (previous.Count - 1);
                    int k = Math.Min(previous.Count - 2, (int)Math.Floor(t));
                    double f = t - k;
                    _x[i] = previous[k] * (1 - f) + previous[k + 1] * f;
                    _v[i] = Vec3.Zero;
                }

                Pin();
                return;
            }

            LayBow(Vec3.UnitZ);
        }

        /// <summary>
        /// [route] Lays the wire along a path found through free space (world points from just past plug A to just past
        /// plug B, see <see cref="CableRouter"/>): a particle at each of its corners, the rest spread evenly between them, the slack
        /// left to settle. [tel-kose] Spread evenly over the whole way, a piece of the wire cut each corner short: it ran through the
        /// edge of the plate the way goes round and was given an opening there (<see cref="OpenPassages"/>), which held it for good.
        /// </summary>
        public void LayAlong(IReadOnlyList<Vec3> path)
        {
            SeeEnds();
            Pin();
            int count = Segments + 1;
            var pts = new List<Vec3>(path.Count + 2) { _x[1] };
            pts.AddRange(path);
            pts.Add(_x[count - 2]);
            var cum = new double[pts.Count];
            for (int k = 1; k < pts.Count; k++) cum[k] = cum[k - 1] + (pts[k] - pts[k - 1]).Length;
            double total = cum[pts.Count - 1];
            int pieces = pts.Count - 1, from = 1;
            if (pieces <= count - 3 && total > 1e-12)
            {
                for (int k = 1; k <= pieces; k++)
                {
                    int to = k == pieces ? count - 2 : Math.Min(count - 2 - (pieces - k), Math.Max(from + 1, 1 + (int)Math.Round((count - 3) * cum[k] / total)));
                    for (int i = from + 1; i <= to; i++) _x[i] = pts[k - 1] + (pts[k] - pts[k - 1]) * ((i - from) / (double)(to - from));
                    from = to;
                }
            }
            else
            {
                // more corners than particles between the plugs: a short wire follows them as nearly as it can
                int seg = 0;
                for (int i = 2; i <= count - 3; i++)
                {
                    double target = total * (i - 1) / (count - 2);
                    while (seg < pts.Count - 2 && cum[seg + 1] < target) seg++;
                    double l = cum[seg + 1] - cum[seg];
                    double f = l > 1e-12 ? (target - cum[seg]) / l : 0;
                    _x[i] = pts[seg] + (pts[seg + 1] - pts[seg]) * f;
                }
            }

            for (int i = 0; i < count; i++) _v[i] = Vec3.Zero;
        }

        /// <summary>
        /// [route] Solids the wire passes through as laid: a segment that enters a body and leaves it again, or a point
        /// deeper in one than the wire's radius, with how much wire is inside (m). The plug's own part near its pin
        /// (the plug housing) and propeller discs do not count, nor does a piece whose two ends lie outside and that dips under a
        /// rounded side between them by less than the wire's radius: the wire itself bends round that side. [tel-kose]
        /// </summary>
        public List<(SceneBody Body, double Inside)> Crossings(PhysicsScene scene)
        {
            scene.SeeBodies();
            Gather(scene, 0);
            var found = new Dictionary<SceneBody, double>();
            for (int k = 0; k < Segments; k++)
            {
                var p = _x[k];
                var q = _x[k + 1];
                double len = (q - p).Length;
                if (len < 1e-9) continue;
                foreach (var b in _near)
                {
                    if (AtPlug(b, k) || AtPlug(b, k + 1)) continue;
                    var shape = b.WireShape!;
                    var lp = b.Seen.Orientation.InverseRotate(p - b.Seen.Position);
                    var lq = b.Seen.Orientation.InverseRotate(q - b.Seen.Position);
                    if (PieceAtPassage(b, k, lp, lq)) continue;   // [gecit] at its opening in the part: no crossing
                    var dir = (lq - lp) / len;
                    if (!b.RaycastSolid(shape, lp, dir, len, out double t1, out var into)) continue;
                    if (!b.RaycastSolid(shape, lq, -dir, len, out double t2, out var outOf)) continue;
                    double inside = len - t1 - t2;
                    if (inside <= Radius || (t1 > 0 && t2 > 0 && into.Dot(outOf) > 0 && !Deeper(b, lp + dir * t1, lp + dir * (len - t2)))) continue;
                    found[b] = (found.TryGetValue(b, out double sum) ? sum : 0) + inside;
                }
            }

            return found.Select(kv => (kv.Key, kv.Value)).ToList();
        }

        /// <summary>Whether a line (in the body's frame) runs deeper under the body's surface than the wire's radius.</summary>
        private bool Deeper(SceneBody body, Vec3 from, Vec3 to)
        {
            for (int i = 1; i < 8; i++)
                if (body.SignedDistanceSolid(body.WireShape!, from + (to - from) * (i / 8.0), 0, out double d, out _) && d < -Radius) return true;
            return false;
        }

        /// <summary>The slack as a parabolic bow towards <paramref name="bow"/> (perpendicular to the pins' line).</summary>
        private void LayBow(Vec3 bow)
        {
            int count = Segments + 1;
            var a = A.Seen + A.SeenExit * SegmentLength;
            var b = B.Seen + B.SeenExit * SegmentLength;
            double span = (b - a).Length;
            double extra = Math.Max(0, Length - 2 * SegmentLength - span);
            // Parabolic arch whose arc length takes up the slack: s ≈ L + 8/3·d²/L.
            double rise = Math.Sqrt(Math.Max(0, 3.0 / 8.0 * Math.Max(span, 0.01) * extra));
            for (int i = 0; i < count; i++)
            {
                double t = i / (double)Segments;
                var p = a + (b - a) * t;
                _x[i] = p + bow * (4 * rise * t * (1 - t));
                _v[i] = Vec3.Zero;
            }

            Pin();
        }

        /// <summary>
        /// Lays the cable the way a person would route it: its slack bowed up, down or to either side, whichever runs
        /// through the fewest solids (a wire between two parts inside a closed fuselage stays inside it instead of
        /// arching through the lid and being pushed out over the wing).
        /// </summary>
        public void LayClear(PhysicsScene scene)
        {
            SeeEnds();
            scene.SeeBodies();
            var along = B.Seen - A.Seen;
            var side = along.Cross(Vec3.UnitZ);
            side = side.Length > 1e-9 ? side.Normalized() : Vec3.UnitX;
            Vec3 best = Vec3.UnitZ;
            double bestPen = double.MaxValue;
            foreach (var bow in new[] { Vec3.UnitZ, side, -side, -Vec3.UnitZ })
            {
                LayBow(bow);
                Gather(scene, 0.01);
                double pen = Penetration(scene) + Depth(scene) + 10 * KeepOutDepth();   // through a prop disc counts as much as through a solid
                if (pen < bestPen - 1e-6)
                {
                    bestPen = pen;
                    best = bow;
                }
            }

            LayBow(best);
        }

        /// <summary>Sum of how deep the free particles sit inside bodies and the floor (m), for choosing a lay.</summary>
        private double Depth(PhysicsScene scene)
        {
            double sum = 0;
            for (int i = 0; i < _x.Length; i++)
            {
                if (IsPinned(i)) continue;
                var x = _x[i];
                if (scene.GroundEnabled) sum += Math.Max(0, scene.GroundHeight(x.X, x.Y) + Radius - x.Z);
                foreach (var b in _near)
                {
                    if (Ignored(b, i)) continue;
                    var shape = b.WireShape!;
                    var local = b.Seen.Orientation.InverseRotate(x - b.Seen.Position);
                    if (local.LengthSquared > (shape.BoundingRadius + Radius) * (shape.BoundingRadius + Radius)) continue;
                    if (b.SignedDistanceSolid(shape, local, Radius, out double d, out _) && d < Radius) sum += Radius - d;
                }
            }

            return sum;
        }

        /// <summary>The two parts it is plugged into, as they stand (they may not be in a scene yet).</summary>
        private void SeeEnds()
        {
            A.Body?.See(0);
            B.Body?.See(0);
        }

        /// <summary>
        /// The plugs' bits put where their parts hold them; <paramref name="ahead"/> (s) later, by where a light part (<see cref="Holder"/>) is going of itself, past the wire's own way.
        /// </summary>
        private void Pin(double ahead = 0)
        {
            int last = Segments;
            if (A.Attached)
            {
                _x[0] = A.Seen;
                if (_pinned > 1) _x[1] = A.Seen + A.SeenExit.Normalized() * SegmentLength;
            }

            if (B.Attached)
            {
                _x[last] = B.Seen;
                if (_pinned > 1) _x[last - 1] = B.Seen + B.SeenExit.Normalized() * SegmentLength;
            }

            if (ahead <= 0) return;
            if (_giveA.On)
                for (int i = 0; i < _pinned; i++) _x[i] += (_giveA.Going + _giveA.Turns.Cross(_x[i] - _giveA.Centre)) * ahead;
            if (_giveB.On)
                for (int i = last + 1 - _pinned; i <= last; i++) _x[i] += (_giveB.Going + _giveB.Turns.Cross(_x[i] - _giveB.Centre)) * ahead;
        }

        private bool IsPinned(int i) =>
            (A.Attached && i < _pinned) || (B.Attached && i > Segments - _pinned);

        /// <summary>[em-alan] Whether particle <paramref name="i"/> is held in a plug's housing (it moves with the part).</summary>
        public bool PinnedAt(int i) => IsPinned(i);

        // ================================================================ stepping

        /// <summary>
        /// Advances the rope by <paramref name="dt"/> against the scene's current body poses.
        /// With <paramref name="couple"/> the plug tension is applied to the bodies (call before
        /// <see cref="PhysicsScene.Step"/>) and plugs pull out above <see cref="PullOutForce"/>.
        /// </summary>
        public void Step(PhysicsScene scene, double dt, bool couple)
        {
            scene.SeeBodies();
            StepSeen(scene, dt, couple);
        }

        /// <summary>[uc-serit] <see cref="Step"/> against the bodies as the scene last showed them (<see cref="PhysicsScene.SeeBodies"/>).</summary>
        internal void StepSeen(PhysicsScene scene, double dt, bool couple)
        {
            if (dt <= 0) return;
            _scene = scene;
            _coupleDt = couple ? dt : 0;
            if (couple && Sleeping(scene, dt))
            {
                // A cable at rest keeps pulling with the force it had (its weight on the plugs); its copper keeps count
                // of its stretch (a weight let down slowly onto it moves its plug less than the rope's sleep notices).
                var pullA = Book.PullA;
                var pullB = Book.PullB;
                Ends(scene);
                // [enerji-momentum] held at rest: its plugs push it as it pulls them, what it lies on holds it up, the ground holds the rest
                // of its weight; inside an assembly, the assembly does
                var gravity = scene.Gravity * (FreeMass() * dt);
                var borne = Lean(dt);   // [uyuyan-tel]
                Vec3 plugA, plugB;
                if (Internal)
                {
                    plugA = -(gravity + borne);
                    plugB = Vec3.Zero;
                    NetToFrame(plugA, Vec3.Zero, dt);
                }
                else
                {
                    plugA = -(Book.PullA - pullA);
                    plugB = -(Book.PullB - pullB);
                }

                Book.Gravity += gravity;
                Book.PlugA += plugA;
                Book.PlugB += plugB;
                Book.Bodies += borne;
                Book.Ground -= gravity + borne + plugA + plugB;
                return;
            }

            _pushed.Clear();
            _leans.Clear();
            var carriedFrom = Momentum;
            if (couple && Carried(scene, dt))
            {
                // [phys] at rest inside a moving rigid body: it moves with it. [enerji-momentum] What moved it beyond its weight
                // is the frame's push; the frame takes it back (the wire weighs on the part it lies in and pulls on it as it
                // turns)
                var weight = scene.Gravity * (FreeMass() * dt);
                var push = Momentum - carriedFrom - weight;
                Book.Gravity += weight;
                Book.Carried += push;
                if (A.Body != null && !A.Body.IsStatic) HandOver(push, Momentum - carriedFrom, dt, A.Seen);

                return;
            }

            var pinA0 = Book.PlugA;
            var pinB0 = Book.PlugB;
            var inside0 = Book.Inside;
            var held0 = Book.Held;

            Gather(scene, dt);
            NoteFar(dt);   // [uzak-govde]
            int subs = Math.Max(1, Substeps);
            double h = dt / subs;
            // [kelepce-yeri] the ties hold a wire to the body it is laid along, so it settles there without its weight: a rover's motor
            // wires hung down from their way to the ground, and rode with the car like that
            var g = !couple && HeldAlong && InternalTo != null ? Vec3.Zero : scene.Gravity;
            double keep = Math.Exp(-Damping * h);
            int count = Segments + 1;
            double tensionA = 0, tensionB = 0;
            Vec3 turnA = Vec3.Zero, turnB = Vec3.Zero;   // [fis-moment]
            _giveA = GiveOf(A, couple);
            _giveB = GiveOf(B, couple);
            // [phys] Damping is the jacket's own (material) loss: it acts on the wire's motion relative to its plugged ends,
            // not relative to the world, which would act as a drag of 3/s × speed (≈ 4 g on a wire inside a plane at
            // 12 m/s). The air's drag is separate and real: a cylinder across the flow (Cd ≈ 1.2) against the wind,
            // or against the air carried inside a closed fuselage when both plugs sit in it.
            var frame = InternalTo != null && A.Attached ? A.Body : null;
            var vA = A.Attached && A.Body != null ? A.Body.SeenVelocityAt(A.Seen) : Vec3.Zero;
            var vB = B.Attached && B.Body != null ? B.Body.SeenVelocityAt(B.Seen) : Vec3.Zero;
            double kAir = LinearDensity > 0 ? 0.5 * scene.AirDensity * 1.2 * (2 * Radius) / LinearDensity : 0;
            for (int s = 0; s < subs; s++)
            {
                for (int i = 0; i < count; i++)
                {
                    _p[i] = _x[i];
                    if (IsPinned(i)) continue;
                    double t = i / (double)Segments;
                    var u = vA * (1 - t) + vB * t;
                    var v0 = _v[i];
                    var v = v0 + (_load == null ? g : g + _load[i] * _w[i]) * h;
                    var v1 = v;
                    v = u + (v - u) * keep;
                    var v2 = v;
                    var air = frame != null ? frame.SeenVelocityAt(_x[i]) : scene.Wind;
                    var rel = v - air;
                    double rl = rel.Length;
                    if (rl > 1e-9 && kAir > 0) v = air + rel / (1 + kAir * rl * h);
                    _v[i] = v;
                    _x[i] += _v[i] * h;
                    if (_w[i] > 0)
                    {
                        // [enerji-momentum] the free motion's parts: gravity, a load, the jacket's damping, the air
                        double m = 1.0 / _w[i];
                        Book.Gravity += g * (m * h);
                        if (_load != null) Book.Load += _load[i] * h;
                        Book.Damping += (v2 - v1) * m;
                        Book.Air += (v - v2) * m;
                    }
                }

                bool gives = _giveA.On || _giveB.On;
                if (gives)
                {
                    if (_free.Length != _x.Length) _free = new Vec3[_x.Length];
                    Array.Copy(_x, _free, _x.Length);
                }

                Hold(scene, h, h);
                for (int i = 0; i < count; i++)
                {
                    if (IsPinned(i)) _v[i] = Vec3.Zero;
                    else _v[i] = (_x[i] - _p[i]) / h;
                }

                // [enerji-momentum] the substep's corrections, as impulses
                Book.PlugA += _mxPinA / h;
                Book.PlugB += _mxPinB / h;
                turnA += _mxTurnA / h;
                turnB += _mxTurnB / h;
                _mxTurnA = _mxTurnB = Vec3.Zero;
                Book.Ground += _mxGround / h;
                Book.Bodies += _mxBodies / h;
                Book.Fixed += _mxFixed / h;
                Book.Held += _mxHeld / h;
                Book.Inside += _mxInside / h;
                _mxPinA = _mxPinB = _mxGround = _mxBodies = _mxFixed = _mxHeld = _mxInside = Vec3.Zero;

                // Axial force next to each plug: −λ/h² of the first free segments.
                tensionA += SegmentTension(_pinned - 1, h);
                tensionB += SegmentTension(Segments - _pinned, h);
                if (gives) SitBack(scene, h);
                KeepTouches();
                NotePoses();
            }

            tensionA /= subs;
            tensionB /= subs;
            // [enerji-momentum] the plugs' push on the wire this step, to go back to their parts; a plug in a fixed part or the
            // world is held by it (the fixed row)
            _plugForceA = (Book.PlugA - pinA0) * (-1.0 / dt);
            _plugForceB = (Book.PlugB - pinB0) * (-1.0 / dt);
            _plugTorqueA = turnA * (-1.0 / dt);
            _plugTorqueB = turnB * (-1.0 / dt);
            if (couple) NetToFrame(Book.PlugA - pinA0 + Book.PlugB - pinB0 + Book.Inside - inside0, Momentum - carriedFrom - (Book.Held - held0), dt);
            if (!A.Attached || A.Body == null || A.Body.IsStatic)
            {
                Book.Fixed += Book.PlugA - pinA0;
                Book.PlugA = pinA0;
            }

            if (!B.Attached || B.Body == null || B.Body.IsStatic)
            {
                Book.Fixed += Book.PlugB - pinB0;
                Book.PlugB = pinB0;
            }
            if (couple) NoteRest(dt);
            double a = Math.Min(1, dt / 0.004);
            _pullA += ((A.Attached ? tensionA : 0) - _pullA) * a;
            _pullB += ((B.Attached ? tensionB : 0) - _pullB) * a;
            if (!couple)
            {
                A.Tension = A.Attached ? _pullA : 0;
                B.Tension = B.Attached ? _pullB : 0;
                return;
            }

            Ends(scene);
        }

        /// <summary>
        /// The plugs' side of a coupled step: their pull (the wire's own, and the copper's once it is pulled straight,
        /// carried by the solver through the tether), the wire's own pull on their parts, and what lets go: a plug pulled
        /// past what it holds, or the wire stretched to its elongation at break.
        /// </summary>
        private void Ends(PhysicsScene scene)
        {
            _atEnds = true;
            HandEnds(scene);
            _atEnds = false;
        }

        private void HandEnds(PhysicsScene scene)
        {
            bool gives = Stretch(scene);
            A.Tension = A.Attached ? Math.Max(RopePull(_pullA), Pull) : 0;
            B.Tension = B.Attached ? Math.Max(RopePull(_pullB), Pull) : 0;
            // the wire's own pull: its weight while slack, its curl's (the law's: a few passes of the rope do not carry a
            // pull along thirty segments) once it is pulled straight
            double own = Tether != null ? Math.Min(Pull, CurlForce) : 0;
            double strung = Strung;
            if (strung > 0)
            {
                if (strung < 1)
                {
                    Hand(A, _plugForceA, _plugTorqueA, 1 - strung);
                    Hand(B, _plugForceB, _plugTorqueB, 1 - strung);
                }

                BearWeight(scene, strung);
            }
            else
            {
                Couple(A, 0, _pinned, Math.Max(RopePull(_pullA), own));
                Couple(B, Segments, Segments - _pinned, Math.Max(RopePull(_pullB), own));
            }

            if (InternalTo != null) return;   // [weld] its tension is internal to the frame both plugs sit on
            if (Tether == null)
            {
                if (A.Attached && !A.Soldered && A.Tension > PullOutForce) Release(A, A.Tension);
                if (B.Attached && !B.Soldered && B.Tension > PullOutForce) Release(B, B.Tension);
                return;
            }

            if (gives)
            {
                Release(Weaker(), PullOutForce);   // [d20-8] the plug lets go before the copper carries more
                return;
            }

            if (!(PlasticStrain >= Conductor.Elongation) || Broken || !A.Attached || !B.Attached) return;
            // Stretched to its elongation at break: it breaks where it is pulled hardest, at a plug (the wire's weight
            // adds to the pull at the upper one; a soldered joint is where the stiff, solder-filled wire meets the free).
            PlasticStrain = Conductor.Elongation;
            var at = B.Tension > A.Tension ? B : A;
            Snap(at, Pull);
        }

        // ================================================================ stretch and breaking (d20-8)

        /// <summary>
        /// [d20-8] Strain the wire's curl and the bedding of its strands take before the copper carries the pull: a cut
        /// hook-up wire is never quite straight, and its strands settle into one another (a stranded conductor's
        /// constructional stretch).
        /// </summary>
        public const double CurlStrain = 0.005;

        /// <summary>[d20-8] The copper's hardening from its yield to its tensile strength, as the square root of the plastic strain.</summary>
        public const double HardeningExponent = 0.5;

        /// <summary>[d20-8] The conductor: annealed copper (the shared material table's).</summary>
        public StructuralMaterial Conductor { get; } = StructuralMaterial.For("BAKIR");

        /// <summary>The copper's cross-section (m²).</summary>
        public double ConductorArea { get; }

        /// <summary>[d20-8] The straightened wire's axial stiffness E·A (N).</summary>
        public double CopperStiffness => Conductor.E * ConductorArea;

        /// <summary>
        /// [d20-8] The pull at which the copper starts to flow (N). Annealed strands are ductile: they share the pull to the
        /// end, so the conductor holds its copper's whole strength (the 90 % rated strength of ASTM B8 is a hard-drawn
        /// conductor's, whose strands break one by one).
        /// </summary>
        public double YieldForce => Conductor.Yield * ConductorArea;

        /// <summary>[d20-8] The most the wire carries (N): pulled to it, it breaks.</summary>
        public double BreakingForce => Conductor.Ultimate * ConductorArea;

        /// <summary>[d20-8] The wire's own pull when its curl is straight (N): past it the copper carries the rest.</summary>
        public double CurlForce => AxialStiffness * CurlStrain;

        /// <summary>[d20-8] The permanent stretch of the wire (over its cut length): a wire pulled past its yield stays longer.</summary>
        public double PlasticStrain { get; private set; }

        /// <summary>[d20-8] Its way's length over its cut length, less one, at the last step (negative while slack).</summary>
        public double Strain { get; private set; }

        /// <summary>[d20-8] The pull along the wire at the last step (N).</summary>
        public double Pull { get; private set; }

        /// <summary>[d20-8] True once the wire has broken.</summary>
        public bool Broken { get; private set; }

        /// <summary>[d20-8] The wire as the rigid solver sees it once it is pulled straight (null until it is attached).</summary>
        public SceneTether? Tether { get; private set; }

        /// <summary>[d20-8] The pull the copper flows at with a permanent stretch of <paramref name="plastic"/> (N).</summary>
        public double FlowForce(double plastic)
        {
            double f = Math.Max(1e-6, Conductor.Elongation);
            double x = Math.Max(0, Math.Min(1, plastic / f));
            return YieldForce + (BreakingForce - YieldForce) * Math.Pow(x, HardeningExponent);
        }

        /// <summary>[d20-8] The pull of the wire stretched <paramref name="s"/> past its permanent stretch: its curl, then the copper.</summary>
        public double ElasticPull(double s)
        {
            if (!(s > 0)) return 0;
            return s <= CurlStrain ? AxialStiffness * s : CurlForce + CopperStiffness * (s - CurlStrain);
        }

        /// <summary>
        /// [d20-8] The pull at a stretch of the cut length (strain), as the copper gives it: elastic, or flowing at its flow
        /// stress, the permanent stretch grown until the elastic pull of what is left equals it (a return mapping).
        /// </summary>
        private double Load(double strain)
        {
            double t = ElasticPull(strain - PlasticStrain);
            if (t <= FlowForce(PlasticStrain)) return t;
            double lo = PlasticStrain, hi = strain;   // at hi nothing elastic is left
            for (int k = 0; k < 60; k++)
            {
                double mid = 0.5 * (lo + hi);
                if (ElasticPull(strain - mid) > FlowForce(mid)) lo = mid;
                else hi = mid;
            }

            PlasticStrain = 0.5 * (lo + hi);
            return FlowForce(PlasticStrain);
        }

        private double _pullA, _pullB;

        /// <summary>The wire's own pull at a plug: once the copper carries the rest (its tether), only up to the curl's.</summary>
        private double RopePull(double pull) => Tether != null ? Math.Min(pull, CurlForce) : pull;

        /// <summary>
        /// [d20-8] Hands the rigid solver a tether for the wire (sequentially, before the run): from then on the copper's
        /// pull is the solver's, implicit, whatever the masses at its ends. None for a wire inside one rigid body.
        /// </summary>
        public SceneTether? AttachTether(PhysicsScene scene)
        {
            if (Tether != null)
            {
                if (!scene.Tethers.Contains(Tether))
                {
                    scene.Tethers.Add(Tether);
                    PlugsIn();
                }

                AttachCurl(scene);
                return Tether;
            }

            if (InternalTo != null || (A.Body == null && B.Body == null && !(_passages?.Exists(hole => !hole.Body.IsStatic) ?? false))) return null;
            Tether = new SceneTether(A.Body, A.Local, B.Body, B.Local) { Enabled = A.Attached && B.Attached && !Broken };
            PlugsIn();
            scene.Tethers.Add(Tether);
            AttachCurl(scene);
            return Tether;
        }

        private void AttachCurl(PhysicsScene scene)
        {
            if (_curl == null)
            {
                if (!(_passages?.Exists(hole => !hole.Body.IsStatic) ?? false)) return;
                _curl = new SceneTether(A.Body, A.Local, B.Body, B.Local) { Enabled = false };
            }

            if (!scene.Tethers.Contains(_curl)) scene.Tethers.Add(_curl);
        }

        /// <summary>[d20-8] Takes the wire's tether out of the scene (the world's cables laid anew).</summary>
        public void DetachTether(PhysicsScene scene)
        {
            if (_curl != null) scene.Tethers.Remove(_curl);
            if (Tether == null || !scene.Tethers.Remove(Tether)) return;
            PlugsOut();
        }

        private (SceneBody? Of, double Kg, Vec3 Inertia) _endA, _endB;

        /// <summary>[tel-ucu] Its plugs go with the parts they are in: counted among their wires, their ends weighed on them.</summary>
        private void PlugsIn()
        {
            PlugsOut();
            _endA = PlugIn(A);
            _endB = PlugIn(B);
        }

        private void PlugsOut()
        {
            PlugOut(ref _endA);
            PlugOut(ref _endB);
        }

        /// <summary>[tel-ucu] A part one of its plugs is in is about to come apart: its plugs weigh on nothing until <see cref="PlugBack"/>. False when it has none there.</summary>
        internal bool LiftPlugs(SceneBody part)
        {
            if (!ReferenceEquals(_endA.Of, part) && !ReferenceEquals(_endB.Of, part)) return false;
            PlugsOut();
            return true;
        }

        /// <summary>[tel-ucu] Its plugs in what they are in now. What the pieces take on of them the whole had: nothing came or went.</summary>
        internal void PlugBack()
        {
            PlugsIn();
            _endA.Of?.BookItsMass();
            _endB.Of?.BookItsMass();
        }

        /// <summary>From this share of the part's own weight up a wire's end is weighed on it: less of a board of 25 g is nothing to it.</summary>
        internal const double WeighsFrom = 0.01;

        /// <summary>[tel-ucu] The wire's pieces held in the plug weigh on the part they go with (the wire's own steps leave them out).</summary>
        private (SceneBody? Of, double Kg, Vec3 Inertia) PlugIn(RopeEnd end)
        {
            if (end.Body is not { } b) return default;
            b.WirePlugs++;
            double piece = LinearDensity * SegmentLength, kg = piece * (_pinned - 0.5);
            if (!end.Attached || b.IsStatic || b.IsKinematic || !(kg >= WeighsFrom * b.OwnMass)) return (b, 0, default);
            var moments = Vec3.Zero;
            for (int i = 0; i < _pinned; i++)
            {
                var r = b.PrincipalAxes.InverseRotate(end.Local + end.Exit.Normalized() * (i * SegmentLength));
                moments += new Vec3(r.Y * r.Y + r.Z * r.Z, r.X * r.X + r.Z * r.Z, r.X * r.X + r.Y * r.Y) * (i == 0 ? piece / 2 : piece);
            }

            b.TakeWireEnd(kg, moments);
            return (b, kg, moments);
        }

        private static void PlugOut(ref (SceneBody? Of, double Kg, Vec3 Inertia) end)
        {
            if (end.Of is { } b)
            {
                b.WirePlugs--;
                if (end.Kg > 0) b.TakeWireEnd(-end.Kg, -end.Inertia);
            }

            end = default;
        }

        /// <summary>
        /// [d20-8] The copper's side of the step: its stretch from the wire's way pulled straight (<see cref="TautWay"/>),
        /// the pull and permanent stretch the copper gives it, and the tether set for the solver's next step (its spring
        /// from where the curl is straight, the copper's E·A over the cut length, at most the flow force and what the
        /// plugs hold, less the curl's pull the rope itself gives). A plug that holds less than the copper would carry slides
        /// out of its socket meanwhile (its pull is what it holds, and the copper takes no set from it); true when it is out.
        /// </summary>
        private bool Stretch(PhysicsScene scene)
        {
            if (Tether == null && !Deferred) AttachTether(scene);
            var t = Tether;
            if (t == null) return false;
            if (Broken || !A.Attached || !B.Attached)
            {
                SetTether(default);
                Pull = 0;
                return false;
            }

            var way = TautWay();
            Strain = way.Length / Free - 1;
            bool plugged = !A.Soldered || !B.Soldered;
            double hold = plugged ? PullOutForce : double.PositiveInfinity;
            bool gives = false;
            if (Math.Min(ElasticPull(Strain - PlasticStrain), FlowForce(PlasticStrain)) > hold) gives = true;
            else
            {
                Pull = Load(Strain);
                gives = Pull > hold;
            }

            if (gives)
            {
                // [fis-kayma] the plug slides as far as leaves the wire the pull the plug holds
                Pull = hold;
                double held = hold <= CurlForce ? hold / AxialStiffness : CurlStrain + (hold - CurlForce) / CopperStiffness;
                var end = Weaker();
                end.Slid += Math.Max(0, way.Length / (1 + PlasticStrain + held) - Free);
                gives = end.Slid >= PlugTravel;
            }

            _rest = Free / Segments * (1 + PlasticStrain);
            SetTether(new Pulled
            {
                Enabled = true,
                Length = Free * (1 + CurlStrain + PlasticStrain),
                Stiffness = CopperStiffness / Free,
                CurlFrom = Free * (1 + PlasticStrain),
                CurlStiffness = AxialStiffness / Free,
                MaxForce = Math.Max(0, Math.Min(FlowForce(PlasticStrain), hold) - CurlForce),
                GuideA = way.GuideA,
                GuideB = way.GuideB,
                GuideLength = way.Between,
            });
            return gives;
        }

        /// <summary>
        /// The plug that comes out first: the one that is not soldered; of two the one further out, and of two as far out the one pulled
        /// harder.
        /// </summary>
        private RopeEnd Weaker()
        {
            bool a = A.Attached && !A.Soldered, b = B.Attached && !B.Soldered;
            if (!(a && b)) return a ? A : B;
            return A.Slid != B.Slid ? (B.Slid > A.Slid ? B : A) : B.Tension > A.Tension ? B : A;
        }

        /// <summary>[tel-halka] Pulled straight through openings, each run's weight (and what else pushes the wire) lies on what holds its two ends, by the lever.</summary>
        private void BearWeight(PhysicsScene scene, double part)
        {
            Vec3 from = A.Seen, given = Vec3.Zero;
            double way = Threaded(from, B.Seen), along = 0;
            int i = 0;
            for (int run = 0; run <= _through.Count; run++)
            {
                var to = run < _through.Count ? _through[run].Body.SeenPoint(_through[run].At) : B.Seen;
                double length = (to - from).Length / Math.Max(way, 1e-9) * Segments;   // (in pieces)
                Vec3 near = given, far = Vec3.Zero;
                for (; i <= Segments && (i <= along + length || run == _through.Count); i++)
                {
                    if (IsPinned(i) || _w[i] <= 0) continue;
                    var force = (scene.Gravity * (LinearDensity * SegmentLength) + (_load?[i] ?? Vec3.Zero)) * part;
                    double share = length > 1e-9 ? Math.Min(1, (i - along) / length) : 0;
                    near += force * (1 - share);
                    far += force * share;
                }

                Bear(run == 0 ? A.Attached ? A.Body : null : _through[run - 1].Body, near, from, run == 0 ? 1 : 0);
                if (run == _through.Count) Bear(B.Attached ? B.Body : null, far, to, 2);
                given = far;
                along += length;
                from = to;
            }

            void Bear(SceneBody? on, Vec3 force, Vec3 at, int plug)
            {
                if (on == null || on.IsStatic || force.LengthSquared == 0) return;
                Push(on, force, at);
                if (plug == 1) Book.PullA += force * _coupleDt;
                else if (plug == 2) Book.PullB += force * _coupleDt;
            }
        }

        /// <summary>[kirik] A part the wire runs through came apart: each of its openings is on the piece it is in.</summary>
        internal void PartBroke(SceneBody part, Func<Vec3, (SceneBody On, Vec3 At)> piece)
        {
            if (_passages == null) return;
            foreach (var hole in _passages)
                if (ReferenceEquals(hole.Body, part)) (hole.Body, hole.At) = piece(hole.At);
        }

        /// <summary>
        /// [d20-8] The wire's way pulled straight: from plug A to plug B, past the parts it bends around. While the wire is
        /// slack it is the straight line (its sag and loops come out as it is pulled); taut (its own stretch past half the
        /// curl's), it runs through the points where it bends around a part, the part on the inside of the bend, as over a
        /// pulley. A wire lying on a part (the part on the outside of its bend, or the bend sideways) is not held there.
        /// </summary>
        private (double Length, Vec3? GuideA, Vec3? GuideB, double Between) TautWay()
        {
            var a = A.Seen;
            var b = B.Seen;
            double straight = (b - a).Length;
            _through.Clear();
            if (_near.Count == 0 && _passages == null) return (straight, null, null, 0);
            if (Threads()) return (Threaded(a, b), null, null, 0);
            double path = 0;
            for (int i = 0; i < Segments; i++) path += (_x[i + 1] - _x[i]).Length;
            if (path / (Free * (1 + PlasticStrain)) - 1 < CurlStrain / 2) return (straight, null, null, 0);
            int first = -1, last = -1;
            double between = 0;
            for (int i = _pinned; i <= Segments - _pinned; i++)
            {
                if (!Bends(i)) continue;
                if (first >= 0) between += (_x[i] - _x[last]).Length;
                else first = i;
                last = i;
            }

            if (first < 0) return (straight, null, null, 0);
            return ((_x[first] - a).Length + between + (b - _x[last]).Length, _x[first], _x[last], between);
        }

        /// <summary>
        /// [tel-halka] Notes the openings the wire is in, in their order along it. Pulled straight it runs from one to the next, and the copper
        /// carries what hangs on it there: held by the wire's own soft pull alone, a ring of 100 g sank 14 cm on a wire strung 12 cm, as on a
        /// rubber band.
        /// </summary>
        private bool Threads()
        {
            if (_passages == null) return false;
            double from = -1;
            while (_through.Count < MaxThreaded)
            {
                Passage? next = null;
                double at = double.PositiveInfinity;
                foreach (var hole in _passages)
                {
                    if (hole.Piece < 0) continue;
                    double along = hole.Piece + Nearest(hole, hole.Piece, out _);
                    if (along > from && along < at) (next, at) = (hole, along);
                }

                if (next == null) break;
                from = at;
                _through.Add((next.Body, next.At));
            }

            return _through.Count > 0;
        }

        private const int MaxThreaded = 6;   // what a tether's rows hold beside its two ends

        private double Threaded(Vec3 a, Vec3 b)
        {
            double way = 0;
            var at = a;
            foreach (var (body, local) in _through)
            {
                var hole = body.SeenPoint(local);
                way += (hole - at).Length;
                at = hole;
            }

            return way + (b - at).Length;
        }

        /// <summary>[d20-8] Whether the wire bends around a part at particle <paramref name="i"/>: it touches it, the part inside the bend.</summary>
        private bool Bends(int i)
        {
            if (i <= 0 || i >= Segments) return false;
            var k = _x[i - 1] - _x[i] * 2 + _x[i + 1];   // towards the bend's centre
            double kl = k.Length;
            if (kl < 1e-9) return false;
            double reach = Radius + 0.0005;
            foreach (var body in _near)
            {
                if (Ignored(body, i)) continue;
                var shape = body.WireShape;
                if (shape == null) continue;
                var local = body.Seen.Orientation.InverseRotate(_x[i] - body.Seen.Position);
                if (local.LengthSquared > (shape.BoundingRadius + reach) * (shape.BoundingRadius + reach)) continue;
                if (!body.SignedDistanceSolid(shape, local, reach, out double d, out var nl) || d > reach) continue;
                if (k.Dot(body.Seen.Orientation.Rotate(nl)) < -0.3 * kl) return true;   // out of the part, against the bend
            }

            return false;
        }

        /// <summary>[d20-8] The wire breaks at <paramref name="end"/>: it lets go of that plug, and the circuit through it opens.</summary>
        private void Snap(RopeEnd end, double force)
        {
            Broken = true;
            SetTether(default);
            end.Attached = false;
            end.Tension = 0;
            if (Deferred) _releases.Add((end, force, true));
            else Broke?.Invoke(end, force);
        }

        private bool _carry, _frameSeen;

        /// <summary>
        /// [tel-neden] Why the wire is stepped and not carried with the body it lies in ("": it is carried, or asleep): its two
        /// plugs are on parts that move against each other, a plug is out, it has not lain still yet, another part or the
        /// ground is within its reach, or what it feels would swing it. Where a world with wiring runs slowly this names the
        /// wires that cost the steps, and with <see cref="SteppedBy"/> the part that keeps one awake.
        /// </summary>
        public string SteppedBecause => _carry || _asleep ? string.Empty : _why;

        /// <summary>[tel-neden] The part within the wire's reach that keeps it from being carried (null: none, or another reason).</summary>
        public SceneBody? SteppedBy => _carry || _asleep || _why != WhyPart ? null : _whyBody;

        /// <summary>
        /// [tel-neden] How far that part's surface is from the wire's axis where it is nearest (m; negative: inside it), and how
        /// far along the wire that is (0 at end A, 1 at end B). NaN with another reason.
        /// </summary>
        public (double Gap, double Along) SteppedGap => SteppedBy == null ? (double.NaN, double.NaN) : (_whyGap, _x.Length > 1 ? _whyBit / (double)(_x.Length - 1) : 0);

        internal const string WhyTwoBodies = "two-bodies", WhyUnplugged = "unplugged", WhyMoving = "moving", WhyPart = "part-near", WhyGround = "ground-near", WhySwings = "swings";
        private string _why = WhyMoving;
        private SceneBody? _whyBody;
        private double _whyGap;
        private int _whyBit;

        /// <summary>[kablo-tasima] Whether the wire is carried with the rigid body it lies in, not stepped.</summary>
        internal bool CarriedNow => _carry;
        private double _relStill;
        private Vec3 _frameV, _gLocal, _gRest, _carryX;
        private Vec3 _frameAcc;
        private double _frameAt;

        /// <summary>[yumusak-ivme] Over how long (s) a body's acceleration is taken for the wires lying in it.</summary>
        internal const double FrameSmoothing = 0.02;
        private Quat _carryQ = Quat.Identity;

        /// <summary>
        /// [phys] The resting wire of a moving rigid body. A wire with both plugs on one rigid body (a fuselage and
        /// everything welded into it) and nothing else around it, lying still relative to that body, stays where it is as
        /// long as what it feels there does not change: gravity less the body's own acceleration, seen in the body's
        /// frame. While that holds within 15 % of g it is carried rigidly with the body instead of being stepped; a
        /// change beyond it (a pull-up, a landing, a crash) lets it move again until it settles anew. In steady flight
        /// the wiring of an aircraft costs nothing, as a still cable on a still bench already does.
        /// <para>[bagli-tasima] A wire held along its way with cable ties (<see cref="HeldAlong"/>) does not hang by its own
        /// weight: its ties hold it to the body, so once it has settled it rides with the body whatever the body does. The
        /// harness of a car pulling away at 0.4 g was let go and stepped as forty loose wires at every start, turn and stop.
        /// It is carried as soon as nothing but its body is at it (no wait for it to lie still), and let move only when
        /// something else reaches it (a door swung onto it), within a millimetre.</para>
        /// </summary>
        private bool Carried(PhysicsScene scene, double dt)
        {
            var frame = A.Body;
            if (InternalTo == null || frame == null || !A.Attached || !B.Attached)
            {
                _carry = false;
                _why = !A.Attached || !B.Attached ? WhyUnplugged : WhyTwoBodies;
                return false;
            }

            // [yumusak-ivme] The frame's acceleration as a wire answers it: over the time since it was last asked (a wire asleep is
            // not asked: its body's speed of two seconds ago, taken over one step, read as a thousand g on waking), and smoothed
            // over 20 ms. A jolt of one step (a wheel over a seam, the solver's own noise at rest: 0.15 g is 1.5 mm/s in a
            // millisecond) leaves a wire a millimetre a second and let it go all the same, to be stepped until it lay still again.
            double since = _frameSeen ? scene.SeenTime - _frameAt : 0;
            if (!(since > 0)) since = dt;
            var acc = _frameSeen ? (frame.Seen.Velocity - _frameV) / since : Vec3.Zero;
            _frameAcc += (acc - _frameAcc) * (1 - Math.Exp(-since / FrameSmoothing));
            _frameV = frame.Seen.Velocity;
            _frameAt = scene.SeenTime;
            _frameSeen = true;
            _gLocal = frame.Seen.Orientation.InverseRotate(scene.Gravity - _frameAcc);
            if (!_carry) return false;
            // [kaldirac] Let go when the change of the gravity it feels would swing it by more than SwingAllowed: a hanging wire
            // turns about the line through its two ends, so its deepest bit moves by its depth times the change. A flat 15 % of
            // g left a loop hanging 95 mm deep still where it should have swung 6 mm, and let a taut wire 5 mm deep go for nothing.
            _owed = HeldAlong ? 0 : Owed();
            bool swings = _owed > SwingAllowed;
            if (swings || !OnlyFrameNear(scene))
            {
                _carry = false;
                _relStill = 0;
                _unmoved = swings;
                // (a part it may have lain on: what it lay still under says nothing without it)
                if (!swings && _why == WhyPart && _whyGap < Radius + 0.0005) _tried.Clear();
                if (swings) _why = WhySwings;   // (else OnlyFrameNear has said which part, or the ground)
                return false;
            }

            var turn = frame.Seen.Orientation * _carryQ.Conjugate;
            for (int i = 0; i < _x.Length; i++)
            {
                _x[i] = frame.Seen.Position + turn.Rotate(_x[i] - _carryX);
                _v[i] = frame.SeenVelocityAt(_x[i]);
            }

            _carryX = frame.Seen.Position;
            _carryQ = frame.Seen.Orientation;
            Pin();
            NotePoses();
            return true;
        }

        /// <summary>After a stepped move: once the wire has lain still relative to its rigid body for 0.2 s, carry it.</summary>
        private void NoteRest(double dt)
        {
            var frame = A.Body;
            if (InternalTo == null || frame == null || !A.Attached || !B.Attached || !_frameSeen) return;
            double vmax = 0;
            for (int i = 0; i < _x.Length; i++)
            {
                if (IsPinned(i)) continue;
                vmax = Math.Max(vmax, (_v[i] - frame.SeenVelocityAt(_x[i])).LengthSquared);
            }

            _relStill = vmax < 1e-4 ? _relStill + dt : 0;   // under 1 cm/s
            if (_relStill == 0) _unmoved = false;
            // ([bagli-tasima] a tied wire is not waited for: its ties hold it where it was laid. Pressed between two parts of the
            // body it lies in, one never came to rest and was stepped for good, a tenth of a millisecond a step each)
            if (!HeldAlong && _relStill < StillFor())
            {
                // (let go for a swing a moment ago: that stays the reason until it has lain still again)
                if (_why != WhySwings || _relStill > 0) _why = WhyMoving;
                return;
            }

            _owed = 0;
            if (!OnlyFrameNear(_scene!)) return;
            _carry = true;
            _gRest = _gLocal;
            NoteTried(frame);
            _carryX = frame.Seen.Position;
            _carryQ = frame.Seen.Orientation;
            // [kaldirac] how deep it hangs: its farthest bit from the line through its two ends
            var from = _x[0];
            var line = _x[_x.Length - 1] - from;
            double l2 = line.LengthSquared;
            _restDepth = 0;
            foreach (var x in _x)
            {
                var d = x - from;
                if (l2 > 1e-18) d -= line * (d.Dot(line) / l2);
                _restDepth = Math.Max(_restDepth, d.Length);
            }
        }

        private double _restDepth;

        // [denenmis-ivme] the gravities (its body's frame) it has lain still under as it lies now, where its bits lay when the
        // first was tried, the body it lay in, how far the present one would move it, and whether it has not moved since let go
        private readonly List<Vec3> _tried = new List<Vec3>();
        private Vec3[] _seat = Array.Empty<Vec3>();
        private object? _triedIn;
        private double _owed;
        private bool _unmoved;
        private const int TriedMost = 12;

        /// <summary>[denenmis-ivme] Off: every change of gravity is tried anew, as before (for the tests that hold the two apart).</summary>
        internal static bool KeepTried = true;

        /// <summary>
        /// [kaldirac] How far (m) the gravity the wire feels now would move its deepest bit: its depth times the change.
        /// <para>[denenmis-ivme] The change is counted from the nearest gravity it is known to lie still under. A stiff short lead,
        /// or one that lies on a part, does not swing at all, and was let go all the same at every pull-away, turn and stop,
        /// to be stepped for a fifth of a second without moving. What it has lain still under is kept; and it lies still under
        /// every gravity between those too (what holds it, its own stiffness and the parts it presses on, takes a mixture of
        /// two loads with the same mixture of two pushes), so only one outside them is a change.</para>
        /// </summary>
        private double Owed()
        {
            double lever = _restDepth / Math.Max(1, _gRest.Length);
            var p = _gRest;
            double best = (_gLocal - p).Length;
            if (lever * best <= SwingAllowed || _tried.Count < 2 || !KeepTried) return lever * best;
            // the nearest place between them, by steps towards the one that lies farthest that way (any place on the way is
            // between them: never nearer than there is)
            foreach (var t in _tried)
                if ((_gLocal - t).Length is var d && d < best) (best, p) = (d, t);
            for (int n = 0; n < 24 && lever * best > 0.5 * SwingAllowed; n++)
            {
                var to = _gLocal - p;
                var s = p;
                double far = 0;
                foreach (var t in _tried)
                    if ((t - p).Dot(to) is var q && q > far) (far, s) = (q, t);
                if (far <= 1e-9) break;
                var along = s - p;
                p += along * Math.Min(1, far / along.LengthSquared);
                best = (_gLocal - p).Length;
            }

            return lever * best;
        }

        /// <summary>[denenmis-ivme] The wire has come to rest under the gravity it feels: kept, with the others if it lies where it lay under them.</summary>
        private void NoteTried(SceneBody frame)
        {
            bool same = ReferenceEquals(_triedIn, InternalTo) && _seat.Length == _x.Length && _tried.Count > 0;
            for (int i = 0; same && i < _x.Length; i++)
                same = (frame.Seen.Orientation.InverseRotate(_x[i] - frame.Seen.Position) - _seat[i]).LengthSquared <= 0.25 * SwingAllowed * SwingAllowed;
            if (!same)
            {
                _tried.Clear();
                _triedIn = InternalTo;
                if (_seat.Length != _x.Length) _seat = new Vec3[_x.Length];
                for (int i = 0; i < _x.Length; i++) _seat[i] = frame.Seen.Orientation.InverseRotate(_x[i] - frame.Seen.Position);
            }

            if (_tried.Count < TriedMost)
            {
                _tried.Add(_gLocal);
                return;
            }

            int near = 0;
            for (int n = 1; n < _tried.Count; n++)
                if ((_tried[n] - _gLocal).LengthSquared < (_tried[near] - _gLocal).LengthSquared) near = n;
            _tried[near] = _gLocal;
        }

        /// <summary>
        /// [denenmis-ivme] How long (s) the wire is to lie still before it is carried. One let go because it might swing is at its
        /// fastest a quarter of a swing later: not having moved by then (and half as long again), it does not swing.
        /// </summary>
        private double StillFor() =>
            _unmoved && KeepTried ? Math.Max(0.05, Math.Min(0.2, 0.75 * Math.PI * Math.Sqrt(_restDepth / Math.Max(1, _gLocal.Length)))) : 0.2;

        /// <summary>[kaldirac] How far (m) a carried wire's deepest bit may be owed a swing before the wire is let go and stepped.</summary>
        internal const double SwingAllowed = 0.003;

        /// <summary>[siper] Whether nothing but the body it lies in can reach the wire as it lies now (what lets it be carried), for the tests.</summary>
        internal bool OnlyItsBodyInReach(PhysicsScene scene)
        {
            Gather(scene, 0);
            return OnlyFrameNear(scene);
        }

        /// <summary>
        /// Whether nothing but the rigid body it is carried with can touch the wire: any other part near it (a servo horn
        /// swinging, a motor's rotor) is farther from it than it may swing now, and so is the floor.
        /// </summary>
        private bool OnlyFrameNear(PhysicsScene scene)
        {
            // ([bagli-tasima] a tied wire stays where it is until something reaches it: a loose one may swing 5 mm into a part beside
            // it, so a front wheel turning 4 mm from the headlight's leads kept them stepped all the way)
            // [denenmis-ivme] (and a loose one as far as it may swing now: at rest under the gravity it feels it stays as well as a
            // tied one, and a front wheel turning 2 mm from a lead kept it stepped through every bend)
            double clear = Radius + (HeldAlong ? 0.001 : KeepTried ? 0.001 + Math.Min(0.004, _owed) : 0.005);
            // [yakin-yabanci] the bodies near it that are not its own frame's, picked once for each gathering: a carried wire asked
            // its frame's set about every one of the hundred parts around it at every step, to pass over nearly all of them
            if (_foreignOf != _gathered || !ReferenceEquals(_foreignFrame, InternalTo))
            {
                _foreign.Clear();
                foreach (var b in _near)
                    if (!InternalTo!.Contains(b) && !(Ignore != null && Ignore.Contains(b))) _foreign.Add(b);
                _foreignOf = _gathered;
                _foreignFrame = InternalTo;
            }

            foreach (var b in _foreign)
            {
                // [kablo-tasima] a part held still on the frame this step (a shut door, the bonnet) moves with it: the wires lying
                // against it inside a car were stepped all the time, a third of the run, for doors that did not move
                if (A.Body != null && scene.SeenTogether(A.Body, b)) continue;
                var shape = b.WireShape!;
                double reach = shape.BoundingRadius + clear;
                for (int i = 0; i < _x.Length; i++)
                {
                    var x = _x[i];
                    if ((x - b.Seen.Position).LengthSquared > reach * reach) continue;
                    if (!b.SignedDistanceSolid(shape, b.Seen.Orientation.InverseRotate(x - b.Seen.Position), clear, out double d, out var away) || d >= clear) continue;
                    // [siper] behind a wall of the wire's own body it cannot be reached: a wheel 4 mm from the leads that lie on
                    // the inside of its arch kept them stepped for the whole drive
                    if (d > 0 && Shielded(x, x - b.Seen.Orientation.Rotate(away) * d)) continue;
                    _why = WhyPart;
                    _whyBody = b;
                    _whyGap = d;
                    _whyBit = i;
                    return false;
                }
            }

            // ([bagli-tasima] a wire tied along its way does not drop onto the floor under the body: in a 1:20 car, whose floor runs
            // 6 mm over the ground, every wire laid on it was within the centimetre asked here and never carried)
            if (!scene.GroundEnabled || HeldAlong) return true;
            // (the floor as any other part beside it. A centimetre was asked, and a wire on the floor pan of a 1:20 car,
            // 8 mm over the road with the pan between them, was never carried)
            foreach (var x in _x)
            {
                if (x.Z >= scene.GroundHeight(x.X, x.Y) + clear) continue;
                _why = WhyGround;
                return false;
            }

            return true;
        }

        /// <summary>
        /// [siper] Whether a part of the body the wire is carried with lies between a bit of the wire at <paramref name="from"/> and
        /// the nearest point <paramref name="to"/> of another part: the wire cannot swing through its own body's wall.
        /// </summary>
        private bool Shielded(Vec3 from, Vec3 to)
        {
            var d = to - from;
            double len = d.Length;
            if (len < 1e-9 || InternalTo == null) return false;
            var dir = d / len;
            foreach (var wall in _near)
            {
                if (!InternalTo.Contains(wall)) continue;
                var shape = wall.WireShape!;
                // (the ray's nearest point to the wall's sphere)
                var centre = wall.Seen.Position + wall.Seen.Orientation.Rotate(shape.LocalCentre);
                double along = Math.Max(0, Math.Min(len, (centre - from).Dot(dir)));
                if ((from + dir * along - centre).LengthSquared > shape.LocalRadius * shape.LocalRadius) continue;
                var lo = wall.Seen.Orientation.InverseRotate(from - wall.Seen.Position);
                var ld = wall.Seen.Orientation.InverseRotate(dir);
                if (wall.RaycastSolid(shape, lo, ld, len, out double t, out _) && t > 1e-6 && t < len) return true;
            }

            return false;
        }

        /// <summary>
        /// Lets the cable settle against frozen bodies (edit mode): gravity, contacts and strong
        /// damping, no forces on the bodies, no unplugging.
        /// </summary>
        public void Relax(PhysicsScene scene, int steps, double dt = 0.002) => RelaxPart(scene, 0, steps, steps, dt);

        /// <summary>
        /// [kablo-baslangic] Damping of the settling's stiff last fifth (1/s): near critical for a hanging jumper's slowest
        /// swing (1 to 2 Hz). The settled shape does not depend on it, only how soon it is reached; 30 to 46/s, as before,
        /// is overdamped: the sag crept with a half-second time constant, the settling ended short of rest, and the run
        /// swung the rest out for seconds.
        /// </summary>
        internal const double SettleDamping = 15;

        /// <summary>[perf] The settling schedule's next step (later when the rope was already still, see <see cref="RelaxPart"/>).</summary>
        private int _relaxNext;

        /// <summary>
        /// [perf] Steps <paramref name="from"/> … <paramref name="from"/> + <paramref name="count"/> of a
        /// <paramref name="total"/>-step <see cref="Relax"/> (the same schedule), so a layout can settle over several
        /// frames instead of holding one; the chunk that reaches <paramref name="total"/> leaves the rope at rest.
        /// </summary>
        public void RelaxPart(PhysicsScene scene, int from, int count, int total, double dt = 0.002)
        {
            scene.SeeBodies();
            if (from == 0) _relaxNext = 0;
            double damping = Damping;
            int subs = Substeps;
            Substeps = 2;
            int end = Math.Min(total, from + count);
            int quiet = 0;
            bool done = false;
            for (int k = Math.Max(from, _relaxNext); k < end; k++)
            {
                double f = k / (double)Math.Max(1, total - 1);
                Damping = f < 0.8 ? 6 + 40 * f * f : SettleDamping;
                // Dropped limp first (so it drapes instead of standing as a buckled arch), then stiffened.
                _bendScale = f < 0.5 ? 0.02 : Math.Min(1, 0.02 + (f - 0.5) / 0.3);
                StepSeen(scene, dt, false);

                // [perf] a rope that has come to rest has nothing left to settle: limp, it goes on to the stiffening; stiff
                // (the schedule's last fifth), it is done. Still is under 0.1 mm/s everywhere for 10 steps in a row.
                if (f >= 0.5 && f < 0.8) continue;
                double vmax = 0;
                foreach (var v in _v) vmax = Math.Max(vmax, v.LengthSquared);
                quiet = vmax < 1e-8 ? quiet + 1 : 0;
                if (quiet < 10) continue;
                quiet = 0;
                if (f < 0.5)
                {
                    _relaxNext = Math.Max(k + 1, total / 2);   // on to the stiffening (in this chunk or the next)
                    k = _relaxNext - 1;
                    continue;
                }

                done = true;
                _relaxNext = total;   // the later chunks of a split settling have nothing to do
                break;
            }

            _bendScale = 1;
            if (end >= total || done)
            {
                for (int i = 0; i < _v.Length; i++) _v[i] = Vec3.Zero;
            }

            Damping = damping;
            Substeps = subs;
        }

        /// <summary>[hafif-tel-ucu] How far (m) a plug may be from where it was as the wire fell asleep before the wire wakes.</summary>
        private const double SleepsThrough = 5e-6;

        private Vec3 _sleptA, _sleptB;

        /// <summary>
        /// Rope sleeping: once it has lain still for 0.2 s it is not stepped until a plug moves or
        /// a body next to it moves.
        /// </summary>
        /// <summary>[kablo-baslangic] Whether it lies asleep (not stepped until a plug or a body next to it moves).</summary>
        public bool Asleep => _asleep;

        private bool Sleeping(PhysicsScene scene, double dt)
        {
            var a = A.Attached ? A.Seen : _x[0];
            var b = B.Attached ? B.Seen : _x[Segments];
            bool endsStill = (a - _lastA).LengthSquared < 1e-12 && (b - _lastB).LengthSquared < 1e-12;
            _lastA = a;
            _lastB = b;
            // [hafif-tel-ucu] a plug that creeps moves less than that in every step and far in many: the wire lay as it was, and the pull it had not felt came in one blow as it woke
            if (_asleep && Math.Max((a - _sleptA).LengthSquared, (b - _sleptB).LengthSquared) > SleepsThrough * SleepsThrough) endsStill = false;
            bool nearStill = true;
            foreach (var body in _near)
            {
                if (!body.Goes) continue;   // [hareketli-yuz]
                double r = body.WireShape?.BoundingRadius ?? 0.05;
                if (body.Seen.Velocity.LengthSquared > 1e-6 || body.Seen.AngularVelocity.Length * r > 1e-3)
                {
                    nearStill = false;
                    break;
                }
            }

            if (endsStill && nearStill && _asleep && LoadMoved()) nearStill = false;
            if (!endsStill || !nearStill)
            {
                _asleep = false;
                _still = 0;
                return false;
            }

            if (_asleep) return true;
            double vmax = 0;
            if (_giveA.On || _giveB.On)
            {
                // [hafif-parca] by its places: its speed keeps what its parts would do to its push if nothing held them (SitBack)
                double h = dt / Math.Max(1, Substeps);
                for (int i = 0; i < _x.Length; i++)
                    if (!IsPinned(i)) vmax = Math.Max(vmax, (_x[i] - _p[i]).LengthSquared / (h * h));
            }
            else
                foreach (var v in _v) vmax = Math.Max(vmax, v.LengthSquared);
            _still = vmax < 4e-6 ? _still + dt : 0;
            if (_still < 0.2) return false;
            _asleep = true;
            _sleptA = a;
            _sleptB = b;
            if (!_giveA.On && !_giveB.On)
                for (int i = 0; i < _v.Length; i++) _v[i] = Vec3.Zero;   // (a light part's wire goes on as it was when it wakes)
            if (_load == null) _sleepLoad = null;
            else
            {
                _sleepLoad ??= new Vec3[_load.Length];
                Array.Copy(_load, _sleepLoad, _load.Length);
            }

            return true;
        }

        /// <summary>[em-alan] Whether the outside forces changed since the rope fell asleep by more than a hundredth of a particle's weight.</summary>
        private bool LoadMoved()
        {
            if (_load == null && _sleepLoad == null) return false;
            double weight = 9.81 * LinearDensity * SegmentLength, limit = 0.01 * weight * 0.01 * weight;
            for (int i = 0; i <= Segments; i++)
            {
                var a = _load?[i] ?? Vec3.Zero;
                var b = _sleepLoad?[i] ?? Vec3.Zero;
                if ((a - b).LengthSquared > limit) return true;
            }

            return false;
        }

        private double SegmentTension(int seg, double h)
        {
            if (seg < 0 || seg >= Segments) return 0;
            // Average over three segments to smooth the per-particle noise.
            double sum = 0;
            int n = 0;
            int dir = seg < Segments / 2 ? 1 : -1;
            for (int k = 0; k < 3; k++)
            {
                int s = seg + dir * k;
                if (s < 0 || s >= Segments) break;
                sum += Math.Max(0, -_lambda[s]) / (h * h);
                n++;
            }

            return n > 0 ? sum / n : 0;
        }

        /// <summary>
        /// The wire's own push on a plug's part. [enerji-momentum] The plug pushed the wire through the particles it holds (along
        /// the wire and across it: its housing holds the wire's end straight), and its part takes back exactly that, so the
        /// two are equal and opposite: an axial pull alone left a hanging wire's weight off the parts it hangs from, and a
        /// wire inside a welded assembly gave its frame nothing. Pulled straight, the copper's pull is the tether's between
        /// the parts and the wire's own stays its curl's along it, as before; a sleeping wire keeps its last push.
        /// </summary>
        private void Couple(RopeEnd end, int pin, int next, double pull)
        {
            if (!end.Attached || end.Body == null || end.Body.IsStatic) return;
            if (Internal) return;   // [enerji-momentum] its assembly takes the sum (NetToFrame)
            bool a = ReferenceEquals(end, A);
            Vec3 force, torque = Vec3.Zero;
            if (Tether != null && Pull > 0)
            {
                if (pull <= 0) return;
                var d = _x[next] - _x[pin];
                double len = d.Length;
                if (len < 1e-9) return;
                force = d / len * Math.Min(pull, PullOutForce * 1.2);
            }
            else
            {
                Hand(end, a ? _plugForceA : _plugForceB, a ? _plugTorqueA : _plugTorqueB, 1);
                return;
            }

            Hand(end, force, torque, 1);
        }

        private void Hand(RopeEnd end, Vec3 force, Vec3 torque, double part)
        {
            if (!end.Attached || end.Body == null || end.Body.IsStatic || Internal) return;
            double cap = PullOutForce * 1.2, fl = force.Length;
            if (fl > cap) part *= cap / fl;   // a blow on the plug past what it holds: it lets go (Ends), not the part
            force *= part;
            torque *= part;
            if (force.LengthSquared == 0 && torque.LengthSquared == 0) return;
            Push(end.Body, force, end.Seen, torque);
            if (ReferenceEquals(end, A)) Book.PullA += force * _coupleDt;
            else Book.PullB += force * _coupleDt;
        }

        /// <summary>
        /// [enerji-momentum] What the assembly a wire lies inside gave the wire over the step (its plugs and its parts),
        /// given back to it whole, at the wire's centre of mass, as a force over the step (on plug A's part: the assembly's
        /// joints carry it to the rest).
        /// </summary>
        private void NetToFrame(Vec3 given, Vec3 moved, double dt)
        {
            Book.Internal = Internal;
            if (!Internal || dt <= 0) return;
            HandOver(given, moved, dt, FreeCentre());
        }

        /// <summary>
        /// [enerji-momentum] The frame's push on the wire over the step, <paramref name="given"/>, back on the frame (plug A's
        /// part) at <paramref name="at"/>, less <paramref name="moved"/>, the wire's own momentum change and the keep-out's
        /// push: the frame takes the wire's weight and what pushes the wire from outside, the wire keeps its inertia
        /// (<see cref="Books.Kept"/>). Given to the frame, the keep-out's push (the prop discs', which hold no body) rolled
        /// the uncontrolled mini drone four times as fast as its wires' weight did (6.6 against 1.65 rad/s at 0.5 s). Its
        /// inertia, the wire's mass times the frame's acceleration, came back a step late against a frame that answers within
        /// it: on the mini drone, whose props spin past what its joints' soft step holds steady, it shook the motors (0.13 →
        /// 0.51 m/s, its bodies' cost up by half and more; smoothed over 20 ms, later still and worse, 1.43 m/s). A wire is a
        /// gram or two of a frame of tens.
        /// </summary>
        private void HandOver(Vec3 given, Vec3 moved, double dt, Vec3 at)
        {
            var take = moved - given;
            Book.Kept -= moved;
            if (take.LengthSquared == 0) return;
            Push(A.Body!, take / dt, at);
            Book.PullA += take;
        }

        private void Release(RopeEnd end, double force)
        {
            end.Attached = false;
            end.Tension = 0;
            SetTether(default);   // [d20-8] nothing holds the wire to that plug any more
            if (Deferred) _releases.Add((end, force, false));
            else
            {
                PlugOut(ref ReferenceEquals(end, A) ? ref _endA : ref _endB);
                Unplugged?.Invoke(end, force);
            }
        }

        /// <summary>Pulls a plug out by hand (or by a failure elsewhere).</summary>
        public void Detach(RopeEnd end)
        {
            if (end.Attached) Release(end, 0);
        }

        /// <summary>
        /// [hafif-parca] How a light part gives to a wire plugged into it while the wire is solved: its mass and inertia, shared out
        /// among its wires. Held as if the world held it, it took on in the next step a push that had to move far more than it
        /// weighs, answered it, and the two threw each other further each step: an RGB LED of 0.4 g on three wires went up
        /// seventeen metres. A part that gives less than <see cref="GivesFrom"/> of what the wire's own points do is held firm.
        /// <para>
        /// [hafif-tel-ucu] It is met where its speed takes it, not where it stands. Pulled back to where it stood by a wire far stiffer than it is heavy, a part swung through it as far as it had been
        /// off, each time (its next place y' = y + v', v' = v − y: nothing dies out), and one under 0.15 g hopped at 0.1 to 0.6 m/s for good. What else will push it in the step (its weight, the
        /// table, its other wires) is not guessed from the last one: they answer this wire's push, a step late, and a guess of more than half of it grew by up to ×1.15 a step wherever one of n
        /// wires holds the part alone, or the table at a slant; one of 0.05 g on three wires flew off.
        /// </para>
        /// </summary>
        private struct Holder
        {
            public bool On;
            public Vec3 Centre;
            public double Mass, Turning;   // inverse mass; the largest inverse moment of inertia
            public Mat3 Inertia;           // inverse inertia
            public Vec3 Going, Turns;      // [hafif-tel-ucu] how fast it goes, less how fast the wire's nearest bit went, and how fast it turns
        }

        /// <summary>
        /// Held firm, a part and its wire answer each other a step late, the other way each time, by the share its give is of the
        /// wire's: under one that dies out, over one it grows. Below this share it is held firm, and a wire at rest is still.
        /// </summary>
        internal const double GivesFrom = 0.7;

        private Holder _giveA, _giveB;

        private Holder GiveOf(RopeEnd end, bool couple)
        {
            var b = end.Body;
            if (!couple || !end.Attached || b == null || b.IsStatic || b.IsKinematic || Internal) return default;
            int wires = Math.Max(1, b.WirePlugs);
            double mass = wires / b.Mass, turning = wires / Math.Max(1e-18, Math.Min(b.Inertia.X, Math.Min(b.Inertia.Y, b.Inertia.Z)));
            double arm = (end.Seen + end.SeenExit.Normalized() * SegmentLength - b.Seen.Position).LengthSquared;
            if ((mass + arm * turning) * LinearDensity * SegmentLength < GivesFrom) return default;
            return new Holder
            {
                On = true, Centre = b.Seen.Position, Mass = mass, Turning = turning, Inertia = b.SeenInverseInertia() * (double)wires,
                Going = b.Seen.Velocity - _v[ReferenceEquals(end, A) ? _pinned : Segments - _pinned], Turns = b.Seen.AngularVelocity,
            };
        }

        private Vec3[] _free = Array.Empty<Vec3>();   // [tel-yuruyus] the bits as their own motion brought them, before anything held them

        /// <summary>
        /// [hafif-parca] The wire solved with parts that give lies where they will be once they have taken its push, a step from
        /// now. Its speed is right so; its place is where it lies against them as they stand, or the way still to come would be
        /// counted again in the next step and pushed for a second time. [tel-yuruyus] That place is the same step solved from the
        /// same start with the parts held firm, contacts and friction with it: drawn back from where it had gone by its length and
        /// stiffness alone, a bit lying on a table was rubbed on its way out and not on its way back, and by that ratchet the
        /// resistors of the ready lights walked over the table, 7 mm in a second and a half, and never came to rest.
        /// </summary>
        private void SitBack(PhysicsScene scene, double h)
        {
            var (giveA, giveB, couple) = (_giveA, _giveB, _coupleDt);
            _giveA = _giveB = default;
            _coupleDt = 0;   // a place, not a push: no part hears of it
            Array.Copy(_free, _x, _x.Length);
            Hold(scene, h);
            _mxPinA = _mxPinB = _mxTurnA = _mxTurnB = _mxGround = _mxBodies = _mxFixed = _mxHeld = _mxInside = Vec3.Zero;
            (_giveA, _giveB, _coupleDt) = (giveA, giveB, couple);
        }

        /// <summary>One substep's solve from where the bits' own motion brought them: plugs, length, stiffness, openings and contacts.</summary>
        private void Hold(PhysicsScene scene, double h, double ahead = 0)
        {
            Pin(ahead);
            Array.Clear(_lambda, 0, _lambda.Length);
            Array.Clear(_bendLambda, 0, _bendLambda.Length);
            if (_grip.Length != _x.Length) _grip = new WireGrip[_x.Length];
            else Array.Clear(_grip, 0, _grip.Length);
            if (_pieceGrip.Length != Segments) _pieceGrip = new WirePieceGrip[Segments];
            else Array.Clear(_pieceGrip, 0, _pieceGrip.Length);
            if (_passages != null)
                foreach (var hole in _passages) hole.Lambda = 0;
            for (int it = 0; it < Iterations; it++)
            {
                SolveStretch(h);
                SolveBend(h);
                HoldPassages(h);   // [gecit] with the wire's length and stiffness, so they settle together
                HoldTouches(h, it == 0);   // [tel-durulur] and with what it lies against
            }

            Collide(scene, h);
            // Collisions shift particles; one more length pass keeps the chain inextensible.
            SolveStretch(h);
            HoldGrips(h);   // [tel-tutus]
            HoldPieceGrips(h);   // [tel-kenar-surtunme]
            // That pass pulls a taut wire's chords back across the corners it wraps: the segments are kept out once
            // more (a hair of stretch is left to the next substep instead of a wire cutting through a part).
            HoldPassages(h);   // [gecit]
            CollideSegments(h);
            SweepAll(h);
        }

        private double GiveAt(int pinned, Vec3 n)
        {
            ref var g = ref (pinned < Segments / 2 ? ref _giveA : ref _giveB);
            if (!g.On) return 0;
            var turn = (_x[pinned] - g.Centre).Cross(n);
            return g.Mass + turn.Dot(g.Inertia * turn);
        }

        /// <summary>The same for the bend at particle <paramref name="i"/> (x₋ − 2x + x₊), whose held ones are told apart.</summary>
        private double GiveOfBend(int i, bool before, bool at, bool after)
        {
            double give = 0;
            for (int end = 0; end < 2; end++)
            {
                ref var g = ref (end == 0 ? ref _giveA : ref _giveB);
                if (!g.On) continue;
                var arm = Vec3.Zero;
                double share = 0;
                for (int k = -1; k <= 1; k++)
                {
                    if (!(k < 0 ? before : k > 0 ? after : at) || (i + k < Segments / 2) != (end == 0)) continue;
                    double part = k == 0 ? -2 : 1;
                    arm += (_x[i + k] - g.Centre) * part;
                    share += part;
                }

                give += share * share * g.Mass + arm.LengthSquared * g.Turning;
            }

            return give;
        }

        /// <summary>The plug's part moved by <paramref name="push"/> (kg·m) on its held particle: both of them go with it.</summary>
        private void Yield(int pinned, Vec3 push, ref Holder g)
        {
            if (!g.On) return;
            var move = push * g.Mass;
            var turn = g.Inertia * (_x[pinned] - g.Centre).Cross(push);
            int from = pinned < Segments / 2 ? 0 : Segments + 1 - _pinned;
            for (int k = from; k < from + _pinned; k++) _x[k] += move + turn.Cross(_x[k] - g.Centre);
        }

        private void SolveStretch(double h)
        {
            double alpha = SegmentLength / AxialStiffness / (h * h);
            double rest = _rest;   // [d20-8] longer by the permanent stretch
            for (int s = 0; s < Segments; s++)
            {
                int i = s, j = s + 1;
                double wi = IsPinned(i) ? 0 : _w[i], wj = IsPinned(j) ? 0 : _w[j];
                double ws = wi + wj;
                if (ws <= 0) continue;
                var d = _x[j] - _x[i];
                double len = d.Length;
                if (len < 1e-12) continue;
                double c = len - rest;
                var n = d / len;
                if (wi == 0) ws += GiveAt(i, n);
                else if (wj == 0) ws += GiveAt(j, n);
                double dl = (-c - alpha * _lambda[s]) / (ws + alpha);
                _lambda[s] += dl;
                _x[i] -= n * (dl * wi);
                _x[j] += n * (dl * wj);
                if (wi == 0 && wj > 0) BookPin(i, n * dl);   // [enerji-momentum] m_j·Δx_j
                else if (wj == 0 && wi > 0) BookPin(j, -n * dl);
            }
        }

        private void SolveBend(double h)
        {
            if (BendStiffness <= 0) return;
            double l = SegmentLength;
            double alpha = l * l * l / (BendStiffness * _bendScale) / (h * h);
            for (int i = 1; i < Segments; i++)
            {
                double w0 = IsPinned(i - 1) ? 0 : _w[i - 1], w1 = IsPinned(i) ? 0 : _w[i], w2 = IsPinned(i + 1) ? 0 : _w[i + 1];
                double ws = w0 + 4 * w1 + w2;
                if (ws <= 0) continue;
                var c = _x[i - 1] - _x[i] * 2 + _x[i + 1];
                if (w0 == 0 || w1 == 0 || w2 == 0) ws += GiveOfBend(i, w0 == 0, w1 == 0, w2 == 0);
                var dl = (c * -1 - _bendLambda[i] * alpha) / (ws + alpha);
                _bendLambda[i] += dl;
                _x[i - 1] += dl * w0;
                _x[i] -= dl * (2 * w1);
                _x[i + 1] += dl * w2;
                if (w0 == 0 || w1 == 0 || w2 == 0)
                {
                    // [enerji-momentum] the free particles' share, m·Δx: dl each end, −2dl the middle, nothing on a pinned one
                    // [fis-moment] each held particle at its own place: a plug holds two, and what bends the wire between them turns its part
                    if (w0 == 0) BookPin(i - 1, -dl);
                    if (w1 == 0) BookPin(i, dl * 2);
                    if (w2 == 0) BookPin(i + 1, -dl);
                }
            }
        }

        // ================================================================ collision

        private readonly List<SceneBody> _foreign = new List<SceneBody>();
        private long _gathered, _foreignOf = -1;
        private HashSet<SceneBody>? _foreignFrame;

        private void Gather(PhysicsScene scene, double dt)
        {
            _gathered++;
            _near.Clear();
            var lo = _x[0];
            var hi = _x[0];
            foreach (var p in _x)
            {
                lo = new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z));
                hi = new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z));
            }

            double pad = Radius + SegmentLength + 0.01;
            lo -= new Vec3(pad, pad, pad);
            hi += new Vec3(pad, pad, pad);
            foreach (var b in scene.Bodies)
            {
                if (!b.Collides || (Ignore != null && Ignore.Contains(b))) continue;
                var s = b.WireShape;
                if (s == null || !s.HasSolid) continue;
                // [perf] a mesh's BoundingRadius encloses its vertices too: a far mesh (a wing, the terrain's far side,
                // another part) is left out like any far body instead of being tested at every node and substep.
                double r = s.BoundingRadius + b.Seen.Velocity.Length * dt;
                var c = b.Seen.Position;
                if (c.X + r < lo.X || c.X - r > hi.X || c.Y + r < lo.Y || c.Y - r > hi.Y || c.Z + r < lo.Z || c.Z - r > hi.Z) continue;
                _near.Add(b);
            }

            // [perf] Each near body's tightest enclosing sphere in the world (its shape's own middle, not the body's
            // origin, which lies at a corner of many parts): the bodies stand still while the rope steps.
            if (_nearCentre.Length < _near.Count)
            {
                _nearCentre = new Vec3[_near.Count * 2];
                _nearRadius = new double[_near.Count * 2];
            }

            for (int k = 0; k < _near.Count; k++)
            {
                var b = _near[k];
                var shape = b.WireShape!;
                _nearCentre[k] = b.Seen.Position + b.Seen.Orientation.Rotate(shape.LocalCentre);
                _nearRadius[k] = shape.LocalRadius;
            }
        }

        private Vec3[] _nearCentre = new Vec3[8];
        private double[] _nearRadius = new double[8];

        // ---------------------------------------------------------------- [uzak-govde] the near bodies that are out of reach

        /// <summary>[uzak-govde] How far (m) the wire and a body may move against each other before the body is asked again.</summary>
        internal const double FarMargin = 0.004;

        /// <summary>[uzak-govde] Off: every near body is asked at every bit and piece of the wire, as before (for the tests that hold the two alike).</summary>
        internal static bool KeepFar = true;

        private SceneBody?[] _proofBody = Array.Empty<SceneBody?>();
        private Vec3[] _proofX = Array.Empty<Vec3>(), _proofAt = Array.Empty<Vec3>();
        private Quat[] _proofTurn = Array.Empty<Quat>();
        private bool[] _proofFar = Array.Empty<bool>(), _far = Array.Empty<bool>();
        private bool[] _bitFar = Array.Empty<bool>();   // bit i against near body k, at i·_proofNear + k
        private int _proofNear = -1, _proofPoints = -1;

        /// <summary>[uzak-govde] Whether bit <paramref name="i"/> cannot meet near body <paramref name="k"/> in this step.</summary>
        private bool Far(int i, int k) => _proofNear > 0 && (_far[k] && _bitFar[i * _proofNear + k] || _bitRoom[i * _proofNear + k] - Radius > _used[k] + RoomKept);

        /// <summary>[siki-kanit] Whether the piece from bit <paramref name="s"/> to the next cannot meet near body <paramref name="k"/> in this step.</summary>
        private bool FarPiece(int s, int k) => _proofNear > 0 && (_far[k] && _bitFar[s * _proofNear + k] && _bitFar[(s + 1) * _proofNear + k]
            || _pieceRoom[s * _proofNear + k] - Radius > _used[k] + RoomKept);

        /// <summary>
        /// [siki-kanit] The room (m) left between the wire and a part beyond what both can have moved, when a meeting is left out by
        /// how far they stood apart: as much as a part out of reach has left when it is asked again (half of <see cref="FarMargin"/>).
        /// </summary>
        internal const double RoomKept = 0.5 * FarMargin;

        // [siki-kanit] how far each bit stood from each near body's solid when it was asked (no more than it was asked to), the
        // least any point of the piece after it can have stood from it, and how far wire and body may have moved since (each at
        // i·_proofNear + k, the last by body)
        private float[] _bitRoom = Array.Empty<float>(), _pieceRoom = Array.Empty<float>();
        private double[] _used = Array.Empty<double>();
        private Vec3[] _lastX = Array.Empty<Vec3>();   // the bits as the last step left them, seen from the frame
        private int _lastCount = -1;
        private SceneBody? _lastFrame;

        /// <summary>[siki-kanit] How many of the pieces' meetings with near bodies this step leaves out, of how many.</summary>
        internal (int Far, int All) FarPieces { get; private set; }
        private SceneBody? _proofFrame;

        /// <summary>[uzak-govde] How many of the bits' meetings with near bodies this step leaves out, of how many.</summary>
        internal (int Far, int All) FarBits { get; private set; }

        /// <summary>
        /// [uzak-govde] Which near bodies each bit of the wire cannot meet in this step. A body is near by its bounding sphere: in an
        /// assembly most parts' spheres hold the whole wire, and each bit and each piece of it then asked each of them at every
        /// pass (a search down a panel's triangles to learn that it lies centimetres off). Each bit is asked once instead whether a
        /// body comes within a piece's half length, the wire's radius and <see cref="FarMargin"/> of it: where none does, the body
        /// is left out for that bit (and for a piece between two such bits) for as long as the wire and the body have moved
        /// against each other by less than the margin, seen from the part the wire is plugged in (a wire in a car moves with the
        /// car). Nothing it could have met is left out: every point of such a piece stays farther from the body than the wire's
        /// radius. A bit moving faster than the margin allows for a step is given the whole list.
        /// <para>[siki-kanit] That asks a bit to stand half a piece and the margin clear, a centimetre for a wire in centimetre
        /// pieces: inside a model car nearly every panel is nearer than that to a wire, and half of the pieces asked of a panel,
        /// with a ray along each and a search for its distance at every pass, lay more than 6 mm from it. So the distance found is
        /// kept, not only whether it was out of reach, and a piece's own is bounded from it: no point of the surface nearer than
        /// d₁ to one point and d₂ to another, h apart, comes nearer than (d₁ + d₂ − h)/2 to the line between them. A piece with an
        /// end in reach is asked once more at its middle, and is left out while that bound, less the wire's radius, exceeds what
        /// wire and body may have moved since by <see cref="RoomKept"/>. A bit is left out the same way by its own distance.</para>
        /// </summary>
        private void NoteFar(double dt)
        {
            int n = _near.Count, count = _x.Length;
            FarBits = default;
            FarPieces = default;
            if (_far.Length < n)
            {
                _far = new bool[2 * n];
                _used = new double[2 * n];
            }

            if (!KeepFar || n == 0)
            {
                Array.Clear(_far, 0, _far.Length);
                _proofNear = -1;
                return;
            }

            // The bits are where the wire's last step left them and the bodies have stepped since (a car at 11 m/s is 11 mm on):
            // a bit is seen from the frame, and asked about a body, as both stood then; how far a body has moved in the frame
            // since is seen as both stand now.
            var frame = A.Attached && A.Body is { IsStatic: false } ab ? ab : null;
            (Vec3 X, Quat Q) Then(SceneBody b) => _poses.TryGetValue(b, out var pose) && pose.Pass == _pass ? (pose.X, pose.Q) : (b.Seen.Position, b.Seen.Orientation);
            var (fx, fq) = frame != null ? Then(frame) : (Vec3.Zero, Quat.Identity);
            Vec3 nx = frame?.Seen.Position ?? Vec3.Zero;
            Quat nq = frame?.Seen.Orientation ?? Quat.Identity;
            bool same = _proofNear == n && _proofPoints == count && ReferenceEquals(_proofFrame, frame);
            for (int k = 0; same && k < n; k++) same = ReferenceEquals(_proofBody[k], _near[k]);
            double moved = 0, fastest = 0, longest = 0;
            // [siki-kanit] how far the bits went in the last step, seen from the frame: a wire being laid, or one the solver has
            // just pulled straight, moves millimetres in a step from a standstill, which its speed does not foretell
            bool known = _lastCount == count && ReferenceEquals(_lastFrame, frame);
            double lastMove = 0;
            if (_lastX.Length < count) _lastX = new Vec3[count];
            for (int i = 0; i < count; i++)
            {
                var seen = fq.InverseRotate(_x[i] - fx);
                if (known) lastMove = Math.Max(lastMove, (seen - _lastX[i]).LengthSquared);
                _lastX[i] = seen;
                if (same) moved = Math.Max(moved, (seen - _proofX[i]).LengthSquared);
                if (!IsPinned(i))   // (a plugged end rides with its part and is kept no speed of its own)
                {
                    var rel = frame != null ? _v[i] - frame.SeenVelocityAt(_x[i]) : _v[i];
                    fastest = Math.Max(fastest, rel.LengthSquared);
                }

                if (i > 0) longest = Math.Max(longest, (_x[i] - _x[i - 1]).LengthSquared);
            }

            _lastCount = count;
            _lastFrame = frame;
            moved = Math.Sqrt(moved);
            // what a step may add: twice the fastest bit's way at its speed now, and half a millimetre
            double step = 2 * Math.Sqrt(fastest) * dt + 0.0005;
            // ([siki-kanit] for what is left out by its room: twice the last step's way too, and not at all while the wire is
            // laid, or in the first step seen)
            bool roomy = known && _coupleDt > 0;
            double stepRoom = Math.Max(step, 2 * Math.Sqrt(lastMove) + 0.0005);
            if (!same || moved + step > 0.5 * FarMargin)
            {
                if (_proofBody.Length < n)
                {
                    _proofBody = new SceneBody?[2 * n];
                    _proofAt = new Vec3[2 * n];
                    _proofTurn = new Quat[2 * n];
                    _proofFar = new bool[2 * n];
                }

                if (_proofX.Length < count) _proofX = new Vec3[count];
                if (_bitFar.Length < count * n)
                {
                    _bitFar = new bool[2 * count * n];
                    _bitRoom = new float[2 * count * n];
                    _pieceRoom = new float[2 * count * n];
                }

                for (int i = 0; i < count; i++) _proofX[i] = fq.InverseRotate(_x[i] - fx);
                double reach = 0.5 * Math.Max(SegmentLength, Math.Sqrt(longest)) + Radius + FarMargin;
                for (int k = 0; k < n; k++)
                {
                    var b = _near[k];
                    var shape = b.WireShape!;
                    var (bx, bq) = Then(b);
                    _proofBody[k] = b;
                    _proofAt[k] = fq.InverseRotate(bx - fx);
                    _proofTurn[k] = fq.Conjugate * bq;
                    // (a shape with a face on the floor answers by the side a bit is on, not by how far: asked every time)
                    bool told = !shape.HasFloorFace && !(b.Pieces is { } pieces && Array.Exists(pieces, piece => piece.HasFloorFace));
                    double outer = shape.LocalRadius + reach;
                    var centre = shape.LocalCentre;
                    for (int i = 0; i < count; i++)
                    {
                        _bitRoom[i * n + k] = 0;
                        _pieceRoom[i * n + k] = 0;
                        if (!told) continue;
                        var local = bq.InverseRotate(_x[i] - bx);
                        double d = reach;
                        bool out0 = (local - centre).LengthSquared > outer * outer || !b.SignedDistanceSolid(shape, local, reach, out d, out _);
                        _bitFar[i * n + k] = out0;
                        _bitRoom[i * n + k] = Below(out0 ? reach : Math.Min(d, reach));
                    }

                    // [siki-kanit] each piece: out of reach at both ends it is that far less half its length; else asked at its middle
                    for (int i = 0; told && i + 1 < count; i++)
                    {
                        double da = _bitRoom[i * n + k], db = _bitRoom[(i + 1) * n + k];
                        double half = 0.5 * (_x[i + 1] - _x[i]).Length;
                        double room;
                        if (_bitFar[i * n + k] && _bitFar[(i + 1) * n + k]) room = reach - half;
                        else if (Math.Min(da, db) - Radius <= RoomKept) room = Math.Min(da, db);   // (too near at an end already: not asked)
                        else
                        {
                            var local = bq.InverseRotate((_x[i] + _x[i + 1]) * 0.5 - bx);
                            double dm = reach;
                            if ((local - centre).LengthSquared <= outer * outer && b.SignedDistanceSolid(shape, local, reach, out double d, out _)) dm = Math.Min(d, reach);
                            room = 0.5 * Math.Min(da + dm - half, dm + db - half);
                        }

                        _pieceRoom[i * n + k] = Below(room);
                    }

                    _proofFar[k] = told;
                }

                _proofNear = n;
                _proofPoints = count;
                _proofFrame = frame;
                moved = 0;
            }

            for (int k = 0; k < n; k++)
            {
                _far[k] = false;
                _used[k] = double.PositiveInfinity;
                if (!_proofFar[k]) continue;
                var b = _near[k];
                double shift = (nq.InverseRotate(b.Seen.Position - nx) - _proofAt[k]).Length;
                var turned = nq.Conjugate * b.Seen.Orientation;
                var was = _proofTurn[k];
                double dot = Math.Abs(turned.W * was.W + turned.X * was.X + turned.Y * was.Y + turned.Z * was.Z);
                double turn = 2 * Math.Sqrt(Math.Max(0, 1 - Math.Min(1, dot * dot)));   // 2·sin(θ/2), a little over
                double body = shift + turn * b.WireShape!.BoundingRadius;
                if (roomy) _used[k] = moved + stepRoom + body;
                if (moved + step + body >= FarMargin) continue;
                _far[k] = true;
            }

            int left = 0, leftPieces = 0;
            for (int k = 0; k < n; k++)
            {
                for (int i = 0; i < count; i++)
                {
                    if (Far(i, k)) left++;
                    if (i + 1 < count && FarPiece(i, k)) leftPieces++;
                }
            }

            FarBits = (left, n * count);
            FarPieces = (leftPieces, n * (count - 1));
        }

        /// <summary>[siki-kanit] A distance kept in single precision, never above what was found (a millionth of a millimetre under).</summary>
        private static float Below(double d) => (float)(d - Math.Abs(d) * 1e-6 - 1e-9);

        /// <summary>Whether a point (world) is farther than <paramref name="margin"/> from near body <paramref name="k"/>'s solid, by its sphere.</summary>
        private bool Beyond(int k, Vec3 x, double margin)
        {
            double reach = _nearRadius[k] + margin;
            return (x - _nearCentre[k]).LengthSquared > reach * reach;
        }

        /// <summary>
        /// Bodies the wire does not touch: propellers, whose body is the disc the blades sweep, not a solid. (A wire in a
        /// real prop disc would be struck and cut; that is not modelled: <see cref="KeepOut"/> keeps it out instead.)
        /// </summary>
        public HashSet<SceneBody>? Ignore { get; set; }

        /// <summary>
        /// Space the wire is kept out of although nothing solid is there (a propeller's swept disc, as cable ties keep a
        /// quad's leads under its props): the move that takes a point, with the wire's clearance, out of it; null when it
        /// is not in it. The wire is moved, nothing is pushed.
        /// </summary>
        public Func<Vec3, double, Vec3?>? KeepOut { get; set; }

        /// <summary>How deep the wire lies in its keep-out space, summed over its points (m; 0: clear).</summary>
        public double KeepOutDepth()
        {
            if (KeepOut == null) return 0;
            double sum = 0;
            for (int i = 0; i <= Segments; i++)
                if (KeepOut(_x[i], Radius) is { } push) sum += push.Length;
            return sum;
        }

        /// <summary>
        /// [weld] The rigid body both plugs sit on (its welded parts), when they do. The wire still lies on it, but the
        /// forces between them are internal: its pull on the plugs and its push on the frame cancel, so neither is
        /// applied (a lagging, filtered plug tension against an instant contact push used to kick the frame), and a
        /// fight between the wire's length and the frame it is laid through does not pull its plugs out.
        /// </summary>
        public HashSet<SceneBody>? InternalTo { get; set; }

        /// <summary>[bagli-tasima] Held along its way with cable ties: inside one rigid body it rides with it whatever the body's acceleration.</summary>
        public bool HeldAlong { get; set; }

        private double _coupleDt;

        /// <summary>[phys] Each nearby body's pose at the last collision pass, to see the wire's motion from the body.</summary>
        private readonly Dictionary<SceneBody, (Vec3 X, Quat Q, int Pass)> _poses = new Dictionary<SceneBody, (Vec3, Quat, int)>();
        private int _pass;

        /// <summary>
        /// [gecit] An opening for the wire in a part it was laid across, in the part's own frame: where it is, the way through it,
        /// and which piece of the wire is in it now (the one between bits Piece and Piece + 1; −1: none any more).
        /// </summary>
        private sealed class Passage
        {
            public SceneBody Body = null!;
            public Vec3 At, Along;
            public double Half;   // how far it reaches along its way either side of its middle (half the wall, the wire's radius and its room)
            public int Piece;
            public double Lambda;   // how hard its rim holds the wire this substep (XPBD)
        }

        private List<Passage>? _passages;

        /// <summary>[gecit] How much wider than the wire an opening is on either side (half of it, m): in it the wire does not meet the part.</summary>
        internal const double PassageRoom = 0.002;

        /// <summary>[gecit] How far from an opening's middle the wire's line may run (m): a grommet's play.</summary>
        private const double RimPlay = 0.0005;

        /// <summary>[gecit] What an opening's rim gives under the wire, of what a bit of the wire gives in a substep.</summary>
        private const double RimGive = 0.15;

        /// <summary>[gecit] How many openings the wire has in the parts it was laid across.</summary>
        public int Passages => _passages?.Count ?? 0;

        /// <summary>[gecit] Whether bit <paramref name="i"/> lies in an opening of a part now.</summary>
        public bool PassesAt(int i)
        {
            if (_passages == null || i < 0 || i >= _x.Length) return false;
            foreach (var hole in _passages)
                if (hole.Piece >= 0 && In(hole, hole.Body.Seen.Orientation.InverseRotate(_x[i] - hole.Body.Seen.Position))) return true;
            return false;
        }

        /// <summary>[gecit] Whether a place in the opening's part (its frame) is in the opening: as wide as the wire and twice its room, through the wall.</summary>
        private bool In(Passage hole, Vec3 local)
        {
            var d = local - hole.At;
            double along = d.Dot(hole.Along), wide = Radius + 2 * PassageRoom;
            return Math.Abs(along) <= hole.Half && (d - hole.Along * along).LengthSquared <= wide * wide;
        }

        /// <summary>[gecit] Whether a place on <paramref name="body"/> (its frame) is in an opening the wire has in it.</summary>
        private bool InPassage(SceneBody body, Vec3 local)
        {
            if (_passages == null) return false;
            foreach (var hole in _passages)
                if (hole.Piece >= 0 && ReferenceEquals(hole.Body, body) && In(hole, local)) return true;
            return false;
        }

        /// <summary>
        /// [gecit] Whether the piece from bit <paramref name="i"/> does not meet <paramref name="body"/> for an opening in it: the piece
        /// that is in the opening (held at its rim instead, <see cref="HoldPassages"/>), or one with an end in the opening on its
        /// way through (pushed off the wall whole, its end never got there).
        /// </summary>
        private bool PieceAtPassage(SceneBody body, int i, Vec3 la, Vec3 lb)
        {
            if (_passages == null) return false;
            foreach (var hole in _passages)
                if (hole.Piece >= 0 && ReferenceEquals(hole.Body, body) && Math.Abs(i - hole.Piece) <= 1)
                {
                    var d = lb - la;
                    double f = Math.Max(0, Math.Min(1, (hole.At - la).Dot(d) / Math.Max(d.LengthSquared, 1e-18))), wide = Radius + 2 * PassageRoom;
                    if ((la + d * f - hole.At).LengthSquared <= wide * wide || In(hole, la) || In(hole, lb)) return true;
                }
            return false;
        }

        private void Open(SceneBody body, Vec3 at, Vec3 along, int piece, double half = 0)
        {
            _passages ??= new List<Passage>(2);
            // (one crossing of a wall is one opening, also where a bit lies in the wall and the pieces either side of it both cross)
            double same = 0.5 * SegmentLength;
            foreach (var hole in _passages)
                if (ReferenceEquals(hole.Body, body) && (hole.At - at).LengthSquared < same * same) return;
            _passages.Add(new Passage { Body = body, At = at, Along = along, Half = half + Radius + PassageRoom, Piece = piece });
        }

        /// <summary>
        /// [gecit] Where the wire as it lies now crosses a part, the part has an opening for it from here on: a hole in the part's
        /// own frame, through its wall where the wire crosses it, as wide as the wire and a few millimetres. What of the wire
        /// lies in the hole does not meet that part; the rest of it does. A wire is laid across a part when there is no way round it (its plug
        /// sits behind the part's wall, a lamp's lead leaves through the panel the lamp is set in, a box has no cable hole): a
        /// real one has an opening there. Left to meet the part it crosses, it was pushed from both sides at every step for as
        /// long as the run lasted. The opening stays where it is in the part (<see cref="HoldPassages"/>): the wire hangs on it,
        /// slides through it when a plug is drawn away, and a hinged part carries it along. (Kept with the two bits alone, the
        /// crossing wandered along the wall with the wire's sag, 14 mm, went 44 mm with a plug carried along the wall, and a
        /// wire drawn back could not slide: the bit behind the two met the wall.) Asked once, after the wire is laid and before
        /// it settles.
        /// </summary>
        public void OpenPassages(PhysicsScene scene)
        {
            scene.SeeBodies();
            _passages = null;
            Gather(scene, 0);
            for (int k = 0; k < Segments; k++)
            {
                var p = _x[k];
                var q = _x[k + 1];
                double len = (q - p).Length;
                if (len < 1e-9) continue;
                foreach (var b in _near)
                {
                    if (AtPlug(b, k) || AtPlug(b, k + 1) || BesidePlug(b, p) || BesidePlug(b, q)) continue;
                    var shape = b.WireShape!;
                    var lp = b.Seen.Orientation.InverseRotate(p - b.Seen.Position);
                    var lq = b.Seen.Orientation.InverseRotate(q - b.Seen.Position);
                    var dir = (lq - lp) / len;
                    if (!b.RaycastSolid(shape, lp, dir, len, out double t1, out var face)) continue;
                    // (the way through is the wall's own, the face's normal taken the way the wire runs: the wire's slant there
                    // is its own business, and a plane leaning with it cut the wire again where it hung low on the far side)
                    var way = face.Dot(dir) < 0 ? face * -1.0 : face;
                    if (shape.TwoSided)
                    {
                        Open(b, lp + dir * t1, way, k);   // a surface is crossed wherever the piece meets it
                        continue;
                    }

                    // a solid, where more than the wire's own radius of it lies inside
                    if (!b.RaycastSolid(shape, lq, -dir, len, out double t2, out _) || len - t1 - t2 <= Radius) continue;
                    Open(b, lp + dir * (0.5 * (t1 + len - t2)), way, k, 0.5 * (len - t1 - t2) * Math.Abs(dir.Dot(way)));
                }
            }
        }

        /// <summary>
        /// [gecit] Each opening's piece and its hold on it. The piece in an opening is the one that comes nearest its middle; as
        /// the wire slides it is the next one along, never one further away (looked for where the wire crosses the wall's plane, it
        /// was found where a loop of it crossed that plane 60 mm off, and the wire was thrown there). The wire's line is held
        /// within <see cref="RimPlay"/> of the middle, square to itself, so it slides through: the opening's rim holds the wire
        /// as the edge of a hole does, each end of the piece moved by its share.
        /// </summary>
        private void HoldPassages(double h)
        {
            if (_passages == null) return;
            foreach (var hole in _passages)
            {
                if (hole.Piece < 0) continue;
                var body = hole.Body;
                int k = hole.Piece;
                double f = Nearest(hole, k, out var off);
                for (int step = -1; step <= 1; step += 2)
                {
                    int n = hole.Piece + step;
                    if (n < 0 || n >= Segments) continue;
                    double g = Nearest(hole, n, out var other);
                    if (other.LengthSquared < off.LengthSquared - 1e-18) (k, f, off) = (n, g, other);
                }

                hole.Piece = k;
                if ((k == 0 && f <= 0 && !A.Attached) || (k == Segments - 1 && f >= 1 && !B.Attached))
                {
                    hole.Piece = -1;   // a loose end has come through it: the wire is out of it
                    continue;
                }

                double far = off.Length;
                if (far < 1e-9 || (far <= RimPlay && hole.Lambda <= 0)) continue;
                // (a plug whose end is in the opening holds the wire there itself: held by the rim as well, the wire was folded
                // between the two; [tel-halka] a part that can go hangs on the plug's housing then, or it fell)
                bool onPlug = PlugIn(hole), hangs = _coupleDt > 0 && !body.IsStatic && !body.IsKinematic && !Inside(body);
                if (onPlug && !hangs) continue;
                int i = k, j = k + 1;
                bool pi = IsPinned(i) || onPlug, pj = IsPinned(j) || onPlug;
                double wi = pi ? 0 : 1 - f, wj = pj ? 0 : f, sum = wi * (1 - f) + wj * f;
                // The rim gives a little, as XPBD's constraints do: a crossing right at a plugged end leaves the free end no lever
                // on it (moved the whole way to bring it back it was thrown a metre), and two openings a wire's piece goes
                // through may ask for more than it can do.
                // The part gives too, by what it weighs against the wire: held as if the world held it, a washer lighter than the
                // wire's own piece took on a push meant for something heavy and was thrown off.
                var at = _x[i] * (1 - f) + _x[j] * f;
                double give = RimGive + GiveUnder(body, at, body.Seen.Orientation.Rotate(off * (1 / far)));
                double dl = Math.Max(-hole.Lambda, (far - RimPlay - give * hole.Lambda) / (sum + give));
                hole.Lambda += dl;
                var push = body.Seen.Orientation.Rotate(off * (-dl / far));
                var moved = Vec3.Zero;
                if (wi > 0)
                {
                    var di = push * wi;
                    _x[i] += di;
                    moved += di * (1.0 / _w[i]);
                }
                else if (hangs) OnPlug(i, push * (1 - f));

                if (wj > 0)
                {
                    var dj = push * wj;
                    _x[j] += dj;
                    moved += dj * (1.0 / _w[j]);
                }
                else if (hangs) OnPlug(j, push * f);

                // [tel-halka] what the plug's housing holds of it, the plug's part takes
                void OnPlug(int held, Vec3 share)
                {
                    var given = share * (LinearDensity * SegmentLength);
                    moved += given;
                    BookPin(held, given * -1);
                }

                BookContact(body, moved);   // [enerji-momentum]
                double loose = 1 - Strung;   // (pulled straight, the solver has its pull there: BearWeight)
                if (_coupleDt > 0 && !body.IsStatic && !Inside(body) && loose > 0)
                    Push(body, moved * (-loose / (h * h) * (h / _coupleDt)), at);   // where the rim is, or the part is turned by a push it never had
            }
        }

        /// <summary>[gecit] How far a part goes along <paramref name="n"/> at a place under a push that moves a piece's end by one; 0 for one that does not move.</summary>
        private double GiveUnder(SceneBody body, Vec3 at, Vec3 n)
        {
            if (_coupleDt <= 0 || body.IsStatic || body.IsKinematic || Inside(body)) return 0;
            var turn = (at - body.Seen.Position).Cross(n);
            return (1 / body.Mass + turn.Dot(body.SeenInverseInertia() * turn)) * LinearDensity * SegmentLength;
        }

        /// <summary>[gecit] Where piece <paramref name="k"/> comes nearest an opening's middle (0…1 along it), and from the middle to there, in the part's frame.</summary>
        private double Nearest(Passage hole, int k, out Vec3 off)
        {
            var body = hole.Body;
            var a = body.Seen.Orientation.InverseRotate(_x[k] - body.Seen.Position) - hole.At;
            var d = body.Seen.Orientation.InverseRotate(_x[k + 1] - _x[k]);
            double f = Math.Max(0, Math.Min(1, -a.Dot(d) / Math.Max(d.LengthSquared, 1e-18)));
            off = a + d * f;
            return f;
        }

        /// <summary>[gecit] Whether the housing of one of the wire's plugs is in an opening.</summary>
        private bool PlugIn(Passage hole)
        {
            bool There(int i) => IsPinned(i) && In(hole, hole.Body.Seen.Orientation.InverseRotate(_x[i] - hole.Body.Seen.Position));
            for (int n = 0; n < _pinned; n++)
                if (There(n) || There(Segments - n)) return true;
            return false;
        }

        private bool Ignored(SceneBody body, int i) =>
            AtPlug(body, i) || (_passages != null && InPassage(body, body.Seen.Orientation.InverseRotate(_x[i] - body.Seen.Position)));   // [gecit]

        /// <summary>
        /// [tel-kose] Whether a place is as near a plug in <paramref name="body"/> as a taut wire's bits that pass that part by: a wire laid
        /// with slack has more of itself there, and none of it needs an opening (it settles out of the part).
        /// </summary>
        private bool BesidePlug(SceneBody body, Vec3 at) =>
            (A.Attached && body == A.Body && (at - A.Seen).Length < PlugClearance) || (B.Attached && body == B.Body && (at - B.Seen).Length < PlugClearance);

        /// <summary>Whether bit <paramref name="i"/> is in the housing of a plug on <paramref name="body"/>.</summary>
        private bool AtPlug(SceneBody body, int i)
        {
            double arc = i * SegmentLength;
            if (A.Attached && body == A.Body && arc < PlugClearance) return true;
            if (B.Attached && body == B.Body && Length - arc < PlugClearance) return true;
            return false;
        }

        private void Collide(PhysicsScene scene, double h)
        {
            int count = Segments + 1;
            double r = Radius;
            SweepBounds();
            HoldPassages(h);   // [gecit]
            for (int i = 0; i < count; i++)
            {
                if (IsPinned(i)) continue;
                ref var x = ref _x[i];
                // Floor.
                if (scene.GroundEnabled)
                {
                    double gz = scene.GroundHeight(x.X, x.Y);
                    double pen = gz + r - x.Z;
                    if (pen > 0)
                    {
                        var n = scene.GroundNormal(x.X, x.Y);
                        var before = x;
                        x += n * pen;
                        _x[i] = x;
                        ApplyFriction(i, n, pen, Vec3.Zero, null);
                        x = _x[i];
                        if (_w[i] > 0) _mxGround += (x - before) * (1.0 / _w[i]);   // [enerji-momentum]
                    }
                }

                for (int k = 0; k < _near.Count; k++)
                {
                    if (Far(i, k)) continue;   // [uzak-govde]
                    var b = _near[k];
                    if (Ignored(b, i)) continue;
                    Sweep(k, b, ref x, i, h);
                    if (!Beyond(k, x, r)) PushOut(b, ref x, i, h, 1.0);
                }

                if (KeepOut != null && KeepOut(x, r) is { } push)
                {
                    x += push;
                    if (_w[i] > 0) _mxHeld += push * (1.0 / _w[i]);   // [enerji-momentum]
                }
            }

            CollideSegments(h);
        }

        /// <summary>[tel-durulur] A piece of the wire and a solid it was pushed out of in the last substep, or in this one.</summary>
        private struct Touch
        {
            public int Piece;
            public SceneBody Body;
            public CollisionShape Shape;
            public bool Hit;

            /// <summary>Where its two bits were last asked about (the part's frame) and how far from the part they were there; nought: not asked.</summary>
            public Vec3 At0, At1;
            public double Clear0, Clear1;
        }

        private readonly List<Touch> _touches = new List<Touch>();

        private void NoteTouch(int piece, SceneBody body, CollisionShape shape)
        {
            if (!Stands(body)) return;
            for (int n = 0; n < _touches.Count; n++)
            {
                var t = _touches[n];
                if (t.Piece != piece || !ReferenceEquals(t.Shape, shape) || !ReferenceEquals(t.Body, body)) continue;
                t.Hit = true;
                _touches[n] = t;
                return;
            }

            _touches.Add(new Touch { Piece = piece, Body = body, Shape = shape, Hit = true });
        }

        private void KeepTouches()
        {
            int kept = 0;
            for (int n = 0; n < _touches.Count; n++)
            {
                var t = _touches[n];
                if (!t.Hit) continue;
                t.Hit = false;
                _touches[kept++] = t;
            }

            _touches.RemoveRange(kept, _touches.Count - kept);
        }

        /// <summary>
        /// [tel-durulur] A bit put out of a part it is in, with the friction of what puts it out; whether it was. How far it was from
        /// the part, and where, is kept: it is no nearer than that less the way it has gone since, and a wheel of two hundred
        /// faces is asked again only when that may reach it.
        /// </summary>
        private bool HoldBit(int k, SceneBody b, int i, double h, ref Vec3 at, ref double clear)
        {
            if (IsPinned(i) || Far(i, k) || Ignored(b, i) || Beyond(k, _x[i], Radius)) return false;
            if (b.Pieces == null)
            {
                const double Ahead = 0.0003;
                var local = b.Seen.Orientation.InverseRotate(_x[i] - b.Seen.Position);
                if (clear > 0 && (local - at).Length + Radius < clear * (1 - 1e-9)) return false;
                bool near = FromSurface(ref _bitNear, b, b.WireShape!, i, local, Radius + Ahead, out double d, out var nl);
                clear = near ? d : Radius + Ahead;
                at = local;
                if (clear >= Radius) return false;
                PutOut(b, ref _x[i], i, h, d, nl, 1.0);
                return true;
            }

            return PushOut(b, ref _x[i], i, h, 1.0);
        }

        /// <summary>
        /// [tel-durulur] Whether a part stands as it is however the wire presses on it within a step: fixed, moved by hand, or of
        /// the body the wire lies in (which takes the wire's pushes as one). One that gives is met after the wire's solve alone:
        /// held against the wire's whole pull as if it were a wall, a washer of 0.3 g was thrown off its wire.
        /// </summary>
        private bool Stands(SceneBody b) => b.IsStatic || b.IsKinematic || Inside(b);

        /// <summary>
        /// [tel-durulur] What the wire lies against, asked in every pass of its own solve. Its length and its stiffness knew nothing
        /// of the part a taut wire goes round: they drew it millimetres into the part in every step, and the contacts afterwards
        /// put it back out, by one face in one step and by the next in another, so it shook against an edge for good and was
        /// never at rest, so never carried with the machine it lies in.
        /// </summary>
        private void HoldTouches(double h, bool first)
        {
            if (_touches.Count == 0) return;
            if (first) SweepBounds();
            for (int n = 0; n < _touches.Count; n++)
            {
                var t = _touches[n];
                int k = _near.IndexOf(t.Body);
                if (k < 0) continue;
                var b = t.Body;
                int i = t.Piece, j = i + 1;
                var la = b.Seen.Orientation.InverseRotate(_x[i] - b.Seen.Position);
                var lb = b.Seen.Orientation.InverseRotate(_x[j] - b.Seen.Position);
                if (PieceAtPassage(b, i, la, lb)) continue;
                // (its bits first, each with the friction of what pushes it, as the contacts afterwards take them: moved out by the
                // piece alone it had nothing left to be rubbed by there, and slid on a moving table as on ice)
                bool pushed = HoldBit(k, b, i, h, ref t.At0, ref t.Clear0);
                pushed |= HoldBit(k, b, j, h, ref t.At1, ref t.Clear1);
                _touches[n] = t;
                if (pushed)
                {
                    la = b.Seen.Orientation.InverseRotate(_x[i] - b.Seen.Position);
                    lb = b.Seen.Orientation.InverseRotate(_x[j] - b.Seen.Position);
                }

                if (!SegmentContact(b, t.Shape, i, j, IsPinned(i), IsPinned(j), h, la, lb, ReferenceEquals(t.Shape, b.WireShape) ? k : -1) && !pushed) continue;
                t.Hit = true;
                _touches[n] = t;
            }
        }

        /// <summary>
        /// Segments as capsules of the wire's radius, so a thin part (a wall's edge, a plate) cannot slip in between two
        /// particles, and is pushed off the way that frees the segment soonest: a wire drawn up against the top edge of a
        /// cable hole slides back into the hole instead of being squeezed through the wall above it.
        /// </summary>
        private void CollideSegments(double h)
        {
            double r = Radius;
            for (int s = 0; s < Segments; s++)
            {
                int i = s, j = s + 1;
                bool pi = IsPinned(i), pj = IsPinned(j);
                if (pi && pj) continue;
                for (int k = 0; k < _near.Count; k++)
                {
                    if (FarPiece(s, k)) continue;   // [uzak-govde] [siki-kanit]
                    var b = _near[k];
                    if (AtPlug(b, i) || AtPlug(b, j)) continue;
                    var shape = b.WireShape!;
                    var mid = (_x[i] + _x[j]) * 0.5;
                    double half = 0.5 * (_x[j] - _x[i]).Length;
                    if (Beyond(k, mid, r + half)) continue;
                    // [perf] the segment's ends in the body's frame, once for all its pieces (again after one pushed them)
                    var la = b.Seen.Orientation.InverseRotate(_x[i] - b.Seen.Position);
                    var lb = b.Seen.Orientation.InverseRotate(_x[j] - b.Seen.Position);
                    if (PieceAtPassage(b, s, la, lb)) continue;   // [gecit]
                    if (b.Pieces is { Length: > 0 } pieces)
                    {
                        // [kablo-aday] only the pieces within its reach (a wire on a car's chassis of 37 pieces asked each of them,
                        // ninety million times a simulated second, and nineteen in twenty were too far)
                        var reachable = PiecesNear(ref _segCand, s, b, pieces, (la + lb) * 0.5, 0.5 * (lb - la).Length + r);
                        for (int q = 0; q < reachable.Length; q++)
                        {
                            int at = reachable[q];
                            var piece = pieces[at];
                            if (piece.Kind is ShapeKind.ConvexHull or ShapeKind.Points)
                            {
                                double reach = 0.5 * (lb - la).Length + r + piece.LocalRadius;
                                if ((((la + lb) * 0.5) - piece.LocalCentre).LengthSquared > reach * reach) continue;
                            }

                            if (SegmentContact(b, piece, i, j, pi, pj, h, la, lb))
                            {
                                NoteTouch(s, b, piece);
                                la = b.Seen.Orientation.InverseRotate(_x[i] - b.Seen.Position);
                                lb = b.Seen.Orientation.InverseRotate(_x[j] - b.Seen.Position);
                                // pushed farther than its list allows: the pieces after this one, from where it is now
                                var again = PiecesNear(ref _segCand, s, b, pieces, (la + lb) * 0.5, 0.5 * (lb - la).Length + r);
                                if (!ReferenceEquals(again, reachable))
                                {
                                    reachable = After(again, at);
                                    q = -1;
                                }
                            }
                        }
                    }
                    else
                    {
                        if (SegmentContact(b, shape, i, j, pi, pj, h, la, lb, k)) NoteTouch(s, b, shape);
                    }
                }
            }
        }

        private int[] _boxReach = new int[32];

        /// <summary>
        /// [tel-ucuz] What of one part can matter to a piece of the wire where it lies, in the part's frame. Of an open surface the
        /// triangles near its middle, and those in the box its last moves stayed within, each with <see cref="TriangleMargin"/> to
        /// spare; of a hull its faces.
        /// </summary>
        private sealed class NearBy
        {
            public SceneBody Body = null!;
            public CollisionShape? Of;
            public readonly MeshBvh.NearSet Near = new MeshBvh.NearSet(), Close = new MeshBvh.NearSet();
            public Vec3 From, Lo, Hi;
            public Quat Q = Quat.Identity;
            public int[] InBox = new int[32];
            public readonly HullFaces.FewFaces Faces = new HullFaces.FewFaces();
            public int Boxed = -1;

            /// <summary>Whether a place lies in the box the triangles were taken for.</summary>
            public bool Holds(Vec3 p)
            {
                if (Boxed < 0) return false;
                p = Q.InverseRotate(p - From);
                return p.X >= Lo.X && p.X <= Hi.X && p.Y >= Lo.Y && p.Y <= Hi.Y && p.Z >= Lo.Z && p.Z <= Hi.Z;
            }

            /// <summary>The box along the piece from <paramref name="a"/> to <paramref name="b"/> that holds the four places and <paramref name="spare"/> about them.</summary>
            public void Along(Vec3 a, Vec3 b, Vec3 c, Vec3 d, double spare)
            {
                From = a;
                Q = Modeling.ModelReferences.ZTo(b - a);
                var p = Q.InverseRotate(b - a);
                var q = Q.InverseRotate(c - a);
                var r = Q.InverseRotate(d - a);
                var s = new Vec3(spare, spare, spare);
                Lo = Vec3.Min(Vec3.Min(Vec3.Zero, p), Vec3.Min(q, r)) - s;
                Hi = Vec3.Max(Vec3.Max(Vec3.Zero, p), Vec3.Max(q, r)) + s;
            }
        }

        private List<NearBy>?[] _pieceNear = Array.Empty<List<NearBy>?>(), _bitNear = Array.Empty<List<NearBy>?>();

        /// <summary>[tel-ucuz] Off: the whole surface is asked each time, as before (for the tests that hold the two alike).</summary>
        internal static bool KeepTriangles = true;

        /// <summary>[tel-ucuz] How far (m) a piece may move before the triangles kept about it are looked up again.</summary>
        private const double TriangleMargin = 0.0005;

        private const int ManyTriangles = 48;

        private NearBy Kept(ref List<NearBy>?[] table, int slot, SceneBody b, CollisionShape shape)
        {
            if (table.Length <= slot) Array.Resize(ref table, Math.Max(slot + 1, _x.Length));
            var list = table[slot] ??= new List<NearBy>(2);
            foreach (var e in list)
            {
                if (!ReferenceEquals(e.Body, b)) continue;
                if (ReferenceEquals(e.Of, shape)) return e;
                e.Of = shape;
                e.Near.Reach = e.Close.Reach = -1;
                e.Boxed = -1;
                e.Faces.Of = null;
                return e;
            }

            var made = new NearBy { Body = b, Of = shape };
            list.Add(made);
            return made;
        }

        /// <summary>
        /// [tel-ucuz] <see cref="CollisionShape.SignedDistance"/>, for an open surface of the triangles kept about the bit, or the
        /// middle of the piece, that asks.
        /// </summary>
        private bool FromSurface(ref List<NearBy>?[] table, SceneBody b, CollisionShape shape, int slot, Vec3 mid, double r, out double distance, out Vec3 normal)
        {
            if (!KeepTriangles || !shape.TwoSided || b.Pieces != null || shape.Bvh == null) return shape.SignedDistance(mid, r, out distance, out normal);
            var kept = Kept(ref table, slot, b, shape);
            var near = kept.Near;
            if ((mid - near.At).Length + r > near.Reach * (1 - 1e-9))
            {
                shape.Bvh.Near(mid, r + TriangleMargin, near);
                kept.Close.Reach = -1;
            }

            if (near.Count > ManyTriangles)
            {
                // (at a fine corner hundreds: those a fifth of the margin away, for a piece that hardly moves)
                var close = kept.Close;
                if ((mid - close.At).Length + r > close.Reach * (1 - 1e-9) && (mid - near.At).Length + r + 0.2 * TriangleMargin <= near.Reach * (1 - 1e-9))
                    shape.Bvh.Near(near, mid, r + 0.2 * TriangleMargin, close);
                if ((mid - close.At).Length + r <= close.Reach * (1 - 1e-9)) near = close;
            }

            return shape.SurfaceDistance(near, mid, r, out distance, out normal);
        }

        /// <summary>
        /// [tel-durulur] Where along a piece (0 its first bit, 1 its second) a solid of flat faces meets it when it is to go
        /// <paramref name="depth"/> to be out: of the stretch of it that is in the solid, the middle, and the more it leans
        /// (<paramref name="rise"/>: how much farther out its second end is) the nearer to the end that lies deeper.
        /// </summary>
        private static double MetAt(double from, double to, double rise, double depth)
        {
            if (to < from) return Math.Max(0, Math.Min(1, 0.5 * (from + to)));
            double lean = rise * (to - from) / Math.Max(depth, 1e-12);
            return 0.5 * (from + to) - 0.5 * (to - from) * Math.Max(-1, Math.Min(1, lean));
        }

        /// <summary>The stretch of a piece that is within <paramref name="r"/> of a box by its faces.</summary>
        private static void Within(Vec3 e, Vec3 la, Vec3 lb, double r, out double from, out double to)
        {
            double t0 = 0, t1 = 1;
            void Clip(double a, double b)   // how far each end is past a face, the wire's radius off it
            {
                if (a > 0 && b < a) t0 = Math.Max(t0, a / (a - b));
                if (b > 0 && a < b) t1 = Math.Min(t1, a / (a - b));
            }

            Clip(la.X - e.X - r, lb.X - e.X - r);
            Clip(-la.X - e.X - r, -lb.X - e.X - r);
            Clip(la.Y - e.Y - r, lb.Y - e.Y - r);
            Clip(-la.Y - e.Y - r, -lb.Y - e.Y - r);
            Clip(la.Z - e.Z - r, lb.Z - e.Z - r);
            Clip(-la.Z - e.Z - r, -lb.Z - e.Z - r);
            (from, to) = (t0, t1);
        }

        /// <summary>
        /// [acik-kabuk] A piece of wire that cuts a surface (its ends on either side of a panel's corner or rim, neither of which
        /// crossed the panel) goes back along its move of this substep to the last place it did not cut: a surface has no inside to
        /// push it out of, and left across it the piece is pushed from both sides at every step for good. As far back as six
        /// halvings find. False when it does not cut, or lay across already when the substep began.
        /// </summary>
        private bool CutBack(SceneBody b, CollisionShape shape, int near, int i, int j, bool pi, bool pj, double h, Vec3 la, Vec3 lb)
        {
            Vec3 where = default, way = default;
            bool Cuts(Vec3 a, Vec3 c)
            {
                var d = c - a;
                double len = d.Length;
                if (len <= 1e-12 || !b.RaycastSolid(shape, a, d / len, len, out double t, out var face)) return false;
                (where, way) = (a + d * (t / len), face.Dot(d) < 0 ? face * -1.0 : face);
                return true;
            }

            // its ends when the substep began, in the body's frame of then
            var a0 = _swQ0[near].InverseRotate(_p[i] - _swX0[near]);
            var b0 = _swQ0[near].InverseRotate(_p[j] - _swX0[near]);
            // [tel-ucuz] every place asked about lies between those four: the triangles there are looked up once, and the up to
            // eight ways asked of them alone (each went through the whole tree of a panel, 12 to 15 µs a contact)
            MeshBvh? tree = KeepTriangles && b.Pieces == null ? shape.Bvh : null;
            NearBy? about = null;
            if (tree != null)
            {
                about = Kept(ref _pieceNear, i, b, shape);
                if (!about.Holds(la) || !about.Holds(lb) || !about.Holds(a0) || !about.Holds(b0))
                {
                    var spare = new Vec3(TriangleMargin, TriangleMargin, TriangleMargin);
                    int near4 = tree.Within(Vec3.Min(Vec3.Min(la, lb), Vec3.Min(a0, b0)) - spare, Vec3.Max(Vec3.Max(la, lb), Vec3.Max(a0, b0)) + spare, ref _boxReach);
                    // (in a box along the piece itself: one that runs askew has a box of its own axes full of a panel it is nowhere near)
                    about.Along(la, lb, a0, b0, 0.5 * TriangleMargin);
                    about.Boxed = tree.Within(_boxReach, near4, about.From, about.Q, about.Lo, about.Hi, ref about.InBox);
                }

                if (about.Boxed == 0) return false;
            }

            bool Crosses(Vec3 a, Vec3 c) => tree == null ? Cuts(a, c) : (c - a).Length > 1e-12 && tree.Meets(a, c, about!.InBox, about.Boxed);

            if (!Crosses(la, lb)) return false;
            if (Crosses(a0, b0) && Cuts(a0, b0))
            {
                // across it already when the substep began, by no move this one can take back (two pushes from two panels in one
                // pass): the part has an opening for it there from now on, as where it was laid across one, and it is not pushed
                // from both sides
                Open(b, where, way, i);
                return false;
            }

            double lo = 0, hi = 1;
            for (int n = 0; n < 6; n++)
            {
                double m = 0.5 * (lo + hi);
                if (Crosses(a0 + (la - a0) * m, b0 + (lb - b0) * m)) hi = m;
                else lo = m;
            }

            var moved = Vec3.Zero;   // mass-weighted, as a push gives it
            if (!pi)
            {
                var to = b.Seen.Position + b.Seen.Orientation.Rotate(a0 + (la - a0) * lo);
                moved += (to - _x[i]) * (1.0 / _w[i]);
                _x[i] = to;
            }

            if (!pj)
            {
                var to = b.Seen.Position + b.Seen.Orientation.Rotate(b0 + (lb - b0) * lo);
                moved += (to - _x[j]) * (1.0 / _w[j]);
                _x[j] = to;
            }

            BookContact(b, moved);   // [enerji-momentum]
            if (_coupleDt > 0 && !b.IsStatic && !Inside(b))
                Push(b, moved * (-1.0 / (h * h) * (h / _coupleDt)), (_x[i] + _x[j]) * 0.5);
            return true;
        }

        /// <summary>
        /// The least push that takes a segment, a capsule of the wire's radius, out of one convex solid (body frame):
        /// separating axes of the solid's faces and of the segment crossed with its edges for polyhedra; the deepest point
        /// along the segment for round shapes. Applied to the segment's free particles; the body gets the reaction.
        /// </summary>
        /// <returns>Whether it pushed the segment.</returns>
        private bool SegmentContact(SceneBody b, CollisionShape shape, int i, int j, bool pi, bool pj, double h, Vec3 la, Vec3 lb, int near = -1)
        {
            double r = Radius;
            // Every point of the segment is within half its length of its middle: a solid farther than that (plus the
            // wire's radius) from the middle cannot touch it, which settles most pairs before the separating axes.
            double reach = 0.5 * (lb - la).Length + r;
            // [tel-ucuz] a hull of many faces: those that can matter to this piece, kept while it hardly moves
            HullFaces.FewFaces? few = null;
            if (near >= 0 && shape.ManyFaces && b.Pieces == null)
            {
                few = Kept(ref _pieceNear, i, b, shape).Faces;
                if (few.Of != shape.SideBySide || few.R != r || (la - few.A).Length > HullFaces.Slack || (lb - few.B).Length > HullFaces.Slack) shape.SideBySide.Near(la, lb, r, few);
            }

            if (shape.Kind != ShapeKind.Mesh && !(few != null && few.Sure < reach) && !shape.IsWithin((la + lb) * 0.5, reach)) return false;
            Vec3 pushLocal;
            double where = 0.5;   // [tel-durulur] where along the piece it is met, from its first bit (0) to its second (1)
            if (shape.Kind == ShapeKind.Box || shape.Kind == ShapeKind.ConvexHull || shape.Kind == ShapeKind.Points)
            {
                if (shape.Planes.Length == 0 && shape.Kind != ShapeKind.Box) return false;
                var d = lb - la;
                double len = d.Length;
                if (len < 1e-12) return false;
                var u = d / len;
                double best = double.MaxValue, from = 0, to = 1;
                var bestN = Vec3.Zero;
                bool Overlaps(Vec3 n)
                {
                    double nl = n.Length;
                    if (nl < 1e-9) return true;
                    n /= nl;
                    double lo, hi;
                    if (shape.Kind == ShapeKind.Box)
                    {
                        var e = shape.HalfExtents;
                        hi = e.X * Math.Abs(n.X) + e.Y * Math.Abs(n.Y) + e.Z * Math.Abs(n.Z);
                        lo = -hi;
                    }
                    else
                    {
                        shape.SideBySide.Reach(n, out lo, out hi);
                    }

                    double pa = la.Dot(n), pb = lb.Dot(n);
                    double smin = Math.Min(pa, pb) - r, smax = Math.Max(pa, pb) + r;
                    double up = hi - smin, down = smax - lo;
                    if (up <= 0 || down <= 0) return false;
                    if (up < best)
                    {
                        best = up;
                        bestN = n;
                    }

                    if (down < best)
                    {
                        best = down;
                        bestN = -n;
                    }

                    return true;
                }

                if (shape.Kind == ShapeKind.Box)
                {
                    if (!Overlaps(Vec3.UnitX) || !Overlaps(Vec3.UnitY) || !Overlaps(Vec3.UnitZ)) return false;
                }
                else
                {
                    if (!(few != null ? shape.SideBySide.Overlaps(few, la, lb, r, out best, out bestN, out from, out to) : shape.SideBySide.Overlaps(la, lb, r, out best, out bestN, out from, out to))) return false;
                }

                if (!Overlaps(u.Cross(Vec3.UnitX)) || !Overlaps(u.Cross(Vec3.UnitY)) || !Overlaps(u.Cross(Vec3.UnitZ))) return false;
                pushLocal = bestN * best;
                if (shape.Kind == ShapeKind.Box) Within(shape.HalfExtents, la, lb, r, out from, out to);
                where = MetAt(from, to, d.Dot(bestN), best);
            }
            else if (shape.Kind == ShapeKind.Mesh)
            {
                // (the cut is asked by a ray along the piece: asking how near the surface comes within the piece's whole reach
                // went through every triangle of a panel within half a centimetre, for each piece that runs along one)
                if (shape.TwoSided && near >= 0 && CutBack(b, shape, near, i, j, pi, pj, h, la, lb)) return true;
                var mid = (la + lb) * 0.5;
                if (!FromSurface(ref _pieceNear, b, shape, i, mid, r, out double dm, out var nm) || dm >= r) return false;
                pushLocal = nm * (r - dm);
            }
            else
            {
                // Round solid: the signed distance along a segment is convex, so its deepest point is found by bisection.
                double Dist(double t) => shape.SignedDistance(la + (lb - la) * t, double.MaxValue, out double dd, out _) ? dd : double.MaxValue;
                double a0 = 0, a1 = 1;
                for (int k = 0; k < 24; k++)
                {
                    double m1 = a0 + (a1 - a0) / 3, m2 = a1 - (a1 - a0) / 3;
                    if (Dist(m1) < Dist(m2)) a1 = m2;
                    else a0 = m1;
                }

                double tm = 0.5 * (a0 + a1);
                if (!shape.SignedDistance(la + (lb - la) * tm, r, out double dr, out var nr) || dr >= r) return false;
                pushLocal = nr * (r - dr);
                where = tm;
            }

            var push = b.Seen.Orientation.Rotate(pushLocal);
            if (push.LengthSquared > 0) push /= 1 + GiveUnder(b, _x[i] * (1 - where) + _x[j] * where, push.Normalized());
            var moved = Vec3.Zero;   // mass-weighted push given to the wire
            // (each end by its lever: the place met goes out by the push and no bit farther than that asks. Both moved by all of it, the
            // end that was not in the part was thrown up every time, and a free span beside an edge swung on that for good. One
            // whose other end is in a plug turns about it: moved by twice wherever it was met, a bit that was itself in the part
            // was put as far out of it as it had been in, fell back in the next step, and went on so)
            double ti = pi ? 0 : 1 - where, tj = pj ? 0 : where;
            if (pi || pj) (ti, tj) = (pi ? 0 : Math.Max(0.5, ti), pj ? 0 : Math.Max(0.5, tj));
            double all = ti * ti + tj * tj;
            KeepPieceGrip(i, j, b, push, where, ti / all, tj / all, h);
            var di = push * (ti / all);
            var dj = push * (tj / all);
            if (!pi)
            {
                _x[i] += di;
                moved += di * (1.0 / _w[i]);
            }

            if (!pj)
            {
                _x[j] += dj;
                moved += dj * (1.0 / _w[j]);
            }

            BookContact(b, moved);   // [enerji-momentum]
            if (_coupleDt > 0 && !b.IsStatic && !Inside(b))
            {
                // [phys] reaction on the body (its frame's: whole, NetToFrame), on the line the two ends' pushes add up to
                double mi = pi ? 0 : ti / _w[i], mj = pj ? 0 : tj / _w[j];
                Push(b, moved * (-1.0 / (h * h) * (h / _coupleDt)), (_x[i] * mi + _x[j] * mj) / (mi + mj));
            }
            return true;
        }

        /// <summary>[phys] Continuous collision again after the last length pass, which also moves particles.</summary>
        private void SweepAll(double h)
        {
            SweepBounds();
            for (int i = 0; i < _x.Length; i++)
            {
                if (IsPinned(i)) continue;
                var x = _x[i];
                // [acik-kabuk] stopped on one part, the bit is where no earlier part was asked about: asked again, until none stops
                // it (a bit between two panels was held off the second and left across the first, and a surface has no inside to
                // push it out of afterwards)
                for (int pass = 0; pass < 3; pass++)
                {
                    bool stopped = false;
                    for (int k = 0; k < _near.Count; k++)
                        if (!Far(i, k) && !Ignored(_near[k], i)) stopped |= Sweep(k, _near[k], ref x, i, h);
                    if (!stopped) break;
                }
            }
        }

        // [perf] each near body's pose at the substep's start (where it stood at the last pass, or where it stands), its
        // sphere's middle then and now, how far its origin went and the most it turned (2·sin(θ/2))
        private Vec3[] _swX0 = new Vec3[8], _swC0 = new Vec3[8], _swC1 = new Vec3[8];
        private Quat[] _swQ0 = new Quat[8];
        private double[] _swShift = new double[8], _swTurn = new double[8];

        /// <summary>[perf] The near bodies' poses for <see cref="Sweep"/>, taken once a pass instead of at every node.</summary>
        private void SweepBounds()
        {
            int n = _near.Count;
            if (_swX0.Length < n)
            {
                int cap = 2 * n;
                _swX0 = new Vec3[cap];
                _swC0 = new Vec3[cap];
                _swC1 = new Vec3[cap];
                _swQ0 = new Quat[cap];
                _swShift = new double[cap];
                _swTurn = new double[cap];
            }

            for (int k = 0; k < n; k++)
            {
                var b = _near[k];
                var mid = b.WireShape!.LocalCentre;
                Vec3 x1 = b.Seen.Position, x0 = x1;
                Quat q1 = b.Seen.Orientation, q0 = q1;
                if (_poses.TryGetValue(b, out var pose) && pose.Pass == _pass)
                {
                    x0 = pose.X;
                    q0 = pose.Q;
                }

                _swX0[k] = x0;
                _swQ0[k] = q0;
                _swC0[k] = x0 + q0.Rotate(mid);
                _swC1[k] = x1 + q1.Rotate(mid);
                _swShift[k] = (x1 - x0).Length;
                double dot = Math.Abs(q0.W * q1.W + q0.X * q1.X + q0.Y * q1.Y + q0.Z * q1.Z);
                double n0 = q0.W * q0.W + q0.X * q0.X + q0.Y * q0.Y + q0.Z * q0.Z, n1 = q1.W * q1.W + q1.X * q1.X + q1.Y * q1.Y + q1.Z * q1.Z;
                // |(I − R)·v| = 2·sin(θ/2)·|v|, sin(θ/2) = √(1 − cos²) for unit quaternions; a little over, never under
                double c = dot / Math.Sqrt(n0 * n1);
                _swTurn[k] = 2 * Math.Sqrt(Math.Max(0, 1 - c * c)) * 1.000001 + 1e-12;
            }
        }

        /// <summary>Where each nearby body stood at the end of this substep (the next one's start).</summary>
        private void NotePoses()
        {
            _pass++;
            foreach (var b in _near) _poses[b] = (b.Seen.Position, b.Seen.Orientation, _pass);
            if (A.Attached && A.Body is { IsStatic: false } frame) _poses[frame] = (frame.Seen.Position, frame.Seen.Orientation, _pass);   // [uzak-govde] the part the wire is seen from
        }

        /// <summary>
        /// [phys] Continuous collision. A bit of wire may not move into or through a solid within a substep, judged in the
        /// body's frame (the body may have moved too): a 1 cm move crosses a 2 mm wall in one step, and the push-out alone
        /// would then put the wire out on the far side. The move stops on the face it reached and keeps its slide along it;
        /// the push that stopped it acts back on the body.
        /// </summary>
        private bool Sweep(int k, SceneBody b, ref Vec3 x, int i, double h)
        {
            var shape = b.WireShape!;
            var start = _p[i];
            double reach = shape.LocalRadius + Radius;
            {
                // [perf] Settled in the world before the body's frame: the move seen from the body (ls → le below) is no
                // longer than the wire's own move, the body's shift and its turn at the start's lever; every point of it
                // is within half that of one end, and the ends lie |start − C₀| and |x − C₁| from the sphere's middle (a
                // rotation keeps lengths). Both farther than the sphere and half the move: the test below would find the
                // same, so it is not made (the drone's wires spent a third of their time turning points into its frame).
                double move = (x - start).Length + _swShift[k] + _swTurn[k] * (start - _swX0[k]).Length;
                double clear = reach * (1 + 1e-9) + 1e-12 + 0.5 * move;
                if ((start - _swC0[k]).LengthSquared > clear * clear && (x - _swC1[k]).LengthSquared > clear * clear) return false;
            }

            var ls = _swQ0[k].InverseRotate(start - _swX0[k]);
            var le = b.Seen.Orientation.InverseRotate(x - b.Seen.Position);
            var d = le - ls;
            double len = d.Length;
            if (len < 1e-7) return false;
            // [perf] The sphere about the shape's own middle holds all of it (a mesh's too): a move that stays outside
            // that sphere cannot reach it.
            var mid = shape.LocalCentre;
            double f = Math.Max(0, Math.Min(1, -(ls - mid).Dot(d) / (len * len)));
            if ((ls - mid + d * f).LengthSquared > reach * reach) return false;

            // A bit of wire that already started inside is pushed out by its nearest face instead.
            int[]? only = b.Pieces is { Length: > 0 } pieces ? PiecesNear(ref _sweepCand, i, b, pieces, ls, len) : null;   // [kablo-aday]
            if (b.Pieces == null && !shape.HasFloorFace)
            {
                // [perf] Asked up to the move's length: a start farther than that from the solid cannot reach it (the
                // distance a convex shape reports outside it never exceeds the true one), and the ray is not cast.
                if (!b.SignedDistanceSolid(shape, ls, len + 1e-9, out double far, out _) || far < 0) return false;
            }
            else if (b.SignedDistanceSolid(shape, ls, 0, out double ds, out _, only) && ds < 0)
            {
                return false;
            }
            var dir = d / len;
            if (!b.RaycastSolid(shape, ls, dir, len, out double t, out var nl, only)) return false;
            var hit = ls + dir * t;
            if (_passages != null && InPassage(b, hit)) return false;   // [gecit] through its opening in the part
            var stopped = le + nl * ((hit - le).Dot(nl) + Radius);   // on the face it reached, its radius off it
            if (shape.Kind == ShapeKind.Mesh)
            {
                // [acik-kabuk] a surface turns corners (a convex solid's face never leads into the solid): the slide along the face
                // it reached goes no farther than the next face lets it
                var first = hit + nl * Radius;
                var slide = stopped - first;
                double sl = slide.Length;
                if (sl > 1e-7 && b.RaycastSolid(shape, first, slide / sl, sl + Radius, out double t2, out _, only)) stopped = first + slide * (Math.Max(0, t2 - Radius) / sl);
            }
            var before = x;
            x = b.Seen.Position + b.Seen.Orientation.Rotate(stopped);
            _x[i] = x;
            if (_w[i] > 0) BookContact(b, (x - before) * (1.0 / _w[i]));   // [enerji-momentum]
            if (_coupleDt > 0 && !b.IsStatic && _w[i] > 0 && !Inside(b))
                Push(b, (before - x) * (1.0 / _w[i] / (h * h) * (h / _coupleDt)), x);
            return true;
        }

        /// <summary>
        /// [kablo-aday] The pieces of one body a bit of wire may reach, as their indices in order, kept in the body's frame: made
        /// again once the bit has moved, or its reach grown, by more than half <see cref="CandMargin"/>. A piece left out lay farther
        /// than its sphere and the reach and the margin then, so it cannot be reached now: what the wire meets is the same.
        /// </summary>
        private sealed class Candidates
        {
            public SceneBody Body = null!;
            public CollisionShape[] Of = null!;
            public Vec3 At;
            public double Reach;
            public int[] Pieces = Array.Empty<int>();
        }

        /// <summary>[kablo-aday] How much farther than its reach a bit of wire lists a body's pieces (m).</summary>
        private const double CandMargin = 0.003;

        private List<Candidates>?[] _segCand = Array.Empty<List<Candidates>?>(), _pushCand = Array.Empty<List<Candidates>?>(), _sweepCand = Array.Empty<List<Candidates>?>();

        /// <summary>[kablo-aday] Off: every piece is asked, as before (for the tests that hold the two alike).</summary>
        internal static bool KeepCandidates = true;

        private static int[] PiecesNear(ref List<Candidates>?[] table, int slot, SceneBody b, CollisionShape[] pieces, Vec3 local, double reach)
        {
            if (!KeepCandidates)
            {
                var all = new int[pieces.Length];
                for (int n = 0; n < all.Length; n++) all[n] = n;
                return all;
            }

            if (table.Length <= slot) Array.Resize(ref table, Math.Max(slot + 1, 2 * table.Length));
            var list = table[slot] ??= new List<Candidates>(4);
            Candidates? c = null;
            foreach (var e in list)
                if (ReferenceEquals(e.Body, b))
                {
                    c = e;
                    break;
                }

            if (c != null && ReferenceEquals(c.Of, pieces) && (local - c.At).Length + Math.Max(0, reach - c.Reach) <= 0.5 * CandMargin) return c.Pieces;
            if (c == null) list.Add(c = new Candidates { Body = b });
            var found = new List<int>(pieces.Length);
            for (int n = 0; n < pieces.Length; n++)
            {
                var p = pieces[n];
                if (p.Kind is ShapeKind.ConvexHull or ShapeKind.Points)
                {
                    double outer = p.LocalRadius + reach + CandMargin;
                    if ((local - p.LocalCentre).LengthSquared > outer * outer) continue;
                    // farther than the reach and the margin by its own measure (a face's plane or its nearest point, both of which
                    // change no faster than the bit moves): it says no to the bit anywhere within half the margin. A piece with a face
                    // on the floor answers by which side of it the bit is, and stays listed.
                    if (!p.HasFloorFace && !p.SignedDistance(local, reach + CandMargin, out _, out _)) continue;
                }

                found.Add(n);
            }

            c.Of = pieces;
            c.At = local;
            c.Reach = reach;
            c.Pieces = found.ToArray();
            return c.Pieces;
        }

        /// <summary>The indices of <paramref name="list"/> after <paramref name="index"/>.</summary>
        private static int[] After(int[] list, int index)
        {
            int from = 0;
            while (from < list.Length && list[from] <= index) from++;
            if (from == 0) return list;
            var rest = new int[list.Length - from];
            Array.Copy(list, from, rest, 0, rest.Length);
            return rest;
        }

        /// <returns>Whether it was in the part.</returns>
        private bool PushOut(SceneBody b, ref Vec3 x, int i, double h, double scale)
        {
            var shape = b.WireShape!;
            double r = Radius;
            if ((x - b.Seen.Position).LengthSquared > (shape.BoundingRadius + r) * (shape.BoundingRadius + r)) return false;
            var local = b.Seen.Orientation.InverseRotate(x - b.Seen.Position);
            var only = b.Pieces is { Length: > 0 } pieces ? PiecesNear(ref _pushCand, i, b, pieces, local, r) : null;   // [kablo-aday]
            double d;
            Vec3 nl;
            if (b.Pieces == null ? !FromSurface(ref _bitNear, b, shape, i, local, r, out d, out nl) : !b.SignedDistanceSolid(shape, local, r, out d, out nl, only)) return false;
            if (d >= r) return false;
            PutOut(b, ref x, i, h, d, nl, scale);
            return true;
        }

        /// <summary>A bit <paramref name="d"/> from a part's face, the wire's radius being more: out along the face, rubbed by it, and the part pushed back.</summary>
        private void PutOut(SceneBody b, ref Vec3 x, int i, double h, double d, Vec3 nl, double scale)
        {
            var n = b.Seen.Orientation.Rotate(nl);
            double pen = (Radius - d) * scale / (1 + GiveUnder(b, x, n));
            var before = x;
            x += n * pen;
            _x[i] = x;
            ApplyFriction(i, n, pen, b.SeenFaceVelocity(x) * h, b);
            x = _x[i];
            if (_w[i] > 0) BookContact(b, (x - before) * (1.0 / _w[i]));   // [enerji-momentum]
            // [phys] Newton's third law: the push that kept this bit of wire out of the body (and the friction that
            // dragged it along) pushes the body back, as an average force over the outer step.
            if (_coupleDt > 0 && !b.IsStatic && _w[i] > 0 && !Inside(b))
                Push(b, (before - x) * (1.0 / _w[i] / (h * h) * (h / _coupleDt)), x);
        }

        /// <summary>Positional Coulomb friction: tangential slip relative to the surface is cancelled up to μ·penetration.</summary>
        private void ApplyFriction(int i, Vec3 n, double pen, Vec3 surfaceMove, SceneBody? on)
        {
            var move = _x[i] - _p[i] - surfaceMove;
            var t = move - n * move.Dot(n);
            double tl = t.Length, max = Friction * pen;
            if (max > tl) KeepGrip(i, n, surfaceMove, on, max - tl);
            if (tl < 1e-12) return;
            _x[i] -= tl <= max ? t : t * (max / tl);
        }

        /// <summary>[tel-tutus] What friction a bit has not used yet in the substep's solve (m), and the face that gives it.</summary>
        private struct WireGrip
        {
            public double Left;
            public Vec3 N, Move;
            public SceneBody? On;   // (null: the ground)
        }

        private WireGrip[] _grip = Array.Empty<WireGrip>();

        private void KeepGrip(int i, Vec3 n, Vec3 surfaceMove, SceneBody? on, double left)
        {
            ref var g = ref _grip[i];
            if (g.Left > 0 && !ReferenceEquals(g.On, on))
            {
                if (g.Left >= left) return;
                g.Left = 0;
            }

            g.Left += left;
            g.N = n;
            g.Move = surfaceMove;
            g.On = on;
        }

        /// <summary>
        /// [tel-tutus] The length pass after the contacts slid a lying bit with nothing to rub it: 0.4 µm in every substep, always
        /// the way the wire's stiffness pushes, so a wire that friction could hold ten times over crept over the table at 1 mm/s,
        /// drew a light part along and never let it come to rest. What the bit's contacts have left of their friction holds it there too.
        /// </summary>
        private void HoldGrips(double h)
        {
            for (int i = 0; i < _grip.Length; i++)
            {
                ref var g = ref _grip[i];
                if (g.Left <= 0 || IsPinned(i)) continue;
                var move = _x[i] - _p[i] - g.Move;
                var t = move - g.N * move.Dot(g.N);
                double tl = t.Length;
                if (tl < 1e-12) continue;
                var back = tl <= g.Left ? -t : t * (-g.Left / tl);
                _x[i] += back;
                if (_w[i] <= 0) continue;
                var push = back * (1.0 / _w[i]);
                if (g.On == null)
                {
                    _mxGround += push;   // [enerji-momentum]
                    continue;
                }

                BookContact(g.On, push);
                if (_coupleDt > 0 && !g.On.IsStatic && !Inside(g.On)) Push(g.On, push * (-1.0 / (h * h) * (h / _coupleDt)), _x[i]);
            }
        }

        /// <summary>[tel-kenar-surtunme] The friction of the place where a piece's middle meets a part (m), where that is, and how its two bits go with it.</summary>
        private struct WirePieceGrip
        {
            public double Left, Where, First, Second;
            public Vec3 N, Move;
            public SceneBody? On;
        }

        private WirePieceGrip[] _pieceGrip = Array.Empty<WirePieceGrip>();

        private void KeepPieceGrip(int i, int j, SceneBody b, Vec3 push, double where, double first, double second, double h)
        {
            double pen = push.Length, left = Friction * pen;
            if (left < 1e-15) return;
            ref var g = ref _pieceGrip[i];
            if (g.Left > 0 && !ReferenceEquals(g.On, b))
            {
                if (g.Left >= left) return;
                g.Left = 0;
            }

            g.Left += left;
            (g.Where, g.First, g.Second) = (where, first, second);
            g.N = push / pen;
            g.Move = b.SeenFaceVelocity(_x[i] * (1 - where) + _x[j] * where) * h;
            g.On = b;
        }

        /// <summary>
        /// [tel-kenar-surtunme] A wire over an edge meets it with the middle of a piece, which nothing rubbed: 21 to 35 % of its length hung
        /// from a table before it slid off, where friction 0.5 holds 52 % (Euler–Eytelwein round the corner). Given once, after the
        /// solve, by all that pushed the piece out in it: rubbed in every pass, some wires shook for good.
        /// </summary>
        private void HoldPieceGrips(double h)
        {
            for (int i = 0; i < _pieceGrip.Length; i++)
            {
                ref var g = ref _pieceGrip[i];
                if (g.Left <= 0) continue;
                int j = i + 1;
                double w = g.Where;
                var move = (_x[i] - _p[i]) * (1 - w) + (_x[j] - _p[j]) * w - g.Move;
                var t = move - g.N * move.Dot(g.N);
                double tl = t.Length;
                if (tl < 1e-12) continue;
                var back = tl <= g.Left ? -t : t * (-g.Left / tl);
                var push = Vec3.Zero;
                if (!IsPinned(i))
                {
                    _x[i] += back * g.First;
                    push += back * (g.First / _w[i]);
                }

                if (!IsPinned(j))
                {
                    _x[j] += back * g.Second;
                    push += back * (g.Second / _w[j]);
                }

                BookContact(g.On!, push);   // [enerji-momentum]
                if (_coupleDt > 0 && !g.On!.IsStatic && !Inside(g.On)) Push(g.On, push * (-1.0 / (h * h) * (h / _coupleDt)), _x[i] * (1 - w) + _x[j] * w);
            }
        }

        private double Penetration(PhysicsScene scene)
        {
            double worst = 0;
            for (int i = 0; i < _x.Length; i++)
            {
                if (IsPinned(i)) continue;
                var x = _x[i];
                if (scene.GroundEnabled) worst = Math.Max(worst, scene.GroundHeight(x.X, x.Y) + Radius - x.Z);
                foreach (var b in _near)
                {
                    if (Ignored(b, i)) continue;
                    var shape = b.WireShape!;
                    var local = b.Seen.Orientation.InverseRotate(x - b.Seen.Position);
                    if (local.LengthSquared > (shape.BoundingRadius + Radius) * (shape.BoundingRadius + Radius)) continue;
                    if (b.SignedDistanceSolid(shape, local, Radius, out double d, out _) && d < Radius) worst = Math.Max(worst, Radius - d);
                }
            }

            return worst;
        }

        /// <summary>
        /// [enerji-momentum] The wire's own momentum books since <see cref="ResetBooks"/> (N·s): each impulse its free particles
        /// took, by source, and the pulls its plugs gave their parts. Its stretch and bending push particle on particle, equal
        /// and opposite, and are not in them; a correction against a plugged (pinned) particle is the plug's push on the wire.
        /// The third law at a plug: what the wire took from it plus what its part took from the wire (<see cref="Books.GapA"/>).
        /// </summary>
        public sealed class Books
        {
            /// <summary>Gravity; the jacket's own damping; the air; loads from outside (a field's pull).</summary>
            public Vec3 Gravity, Damping, Air, Load;
            /// <summary>The ground; moving parts it touches (their reactions are pushed to them, equal and opposite); fixed ones; a keep-out.</summary>
            public Vec3 Ground, Bodies, Fixed, Held;
            /// <summary>The plugs' push on the wire.</summary>
            public Vec3 PlugA, PlugB;
            /// <summary>The wire's pull on its plugs' parts.</summary>
            public Vec3 PullA, PullB;
            /// <summary>Carried by the part it lies in, at rest inside it.</summary>
            public Vec3 Carried;

            /// <summary>
            /// [enerji-momentum] Of <see cref="Bodies"/>, the pushes of the parts of the assembly both plugs sit on (a wire
            /// inside a welded or jointed frame): with its plugs' they come back to the assembly whole, not part by part.
            /// </summary>
            public Vec3 Inside;

            /// <summary>Whether the wire lies inside one assembly (both plugs on it): its plugs' and its parts' pushes are its frame's, whole.</summary>
            public bool Internal;

            /// <summary>
            /// What the frame a wire rides did not take (N·s, negative): the wire's own momentum change, its inertia staying the
            /// wire's, and the keep-out's push (nothing solid is there: the wire is moved, nothing is pushed). The frame takes
            /// the wire's weight and what pushes it from outside (<see cref="HandOver"/>).
            /// </summary>
            public Vec3 Kept;

            /// <summary>
            /// The third law at each plug: what the wire took plus what the part took (zero when they are equal and opposite);
            /// a wire carried at rest inside a part takes its push through plug A's part.
            /// </summary>
            public Vec3 GapA => Internal ? PlugA + PlugB + Inside + Carried + PullA + Kept : PlugA + Carried + PullA + Kept;
            public Vec3 GapB => Internal ? Vec3.Zero : PlugB + PullB;
        }

        /// <summary>[enerji-momentum] The books since they were last opened.</summary>
        public Books Book { get; private set; } = new Books();

        /// <summary>[enerji-momentum] Opens new books.</summary>
        public void ResetBooks() => Book = new Books();

        // a substep's mass-weighted moves (kg·m) by source, booked as impulses (÷ h) at its end
        private Vec3 _mxPinA, _mxPinB, _mxGround, _mxBodies, _mxFixed, _mxHeld, _mxInside;

        // [enerji-momentum] the plugs' push on the wire over the last step, as a force: given back to their parts
        private Vec3 _plugForceA, _plugForceB;

        /// <summary>[fis-moment] The wire's turning of its plugs' parts about the pins (N·m), and the substep's share of it (kg·m²).</summary>
        private Vec3 _plugTorqueA, _plugTorqueB, _mxTurnA, _mxTurnB;

        private void BookContact(SceneBody b, Vec3 massMove)
        {
            if (_coupleDt > 0 && !b.IsStatic)
            {
                _mxBodies += massMove;
                if (Inside(b)) _mxInside += massMove;
            }
            else _mxFixed += massMove;
        }

        /// <summary>[enerji-momentum] A part of the assembly the wire lies inside: its push on the wire goes back to the assembly whole.</summary>
        private bool Inside(SceneBody b) => InternalTo != null && InternalTo.Contains(b);

        /// <summary>
        /// [enerji-momentum] Whether both plugs sit on the assembly the wire lies inside. Its plugs and the parts it lies on
        /// push it part by part; given back part by part, each a step late against a wire that answers within the step, they
        /// shook the parts on their joints (the mini drone's motors, 0.27 → 0.47 m/s, its bodies' cost doubled). The assembly
        /// takes their sum instead, at the wire's centre of mass: its weight and what moved it, as one, the third law kept.
        /// </summary>
        private bool Internal => InternalTo != null && A.Attached && B.Attached && A.Body != null && B.Body != null
                                 && !A.Body.IsStatic && InternalTo.Contains(A.Body) && InternalTo.Contains(B.Body);

        /// <summary>The free particles' centre of mass (world).</summary>
        private Vec3 FreeCentre()
        {
            var sum = Vec3.Zero;
            double m = 0;
            for (int i = 0; i < _w.Length; i++)
            {
                if (IsPinned(i) || _w[i] <= 0) continue;
                sum += _x[i] * (1.0 / _w[i]);
                m += 1.0 / _w[i];
            }

            return m > 0 ? sum / m : (A.Seen + B.Seen) * 0.5;
        }

        /// <summary>A pinned particle's constraint moved a free one by <paramref name="massMove"/> (kg·m): that end's plug pushed it.</summary>
        private void BookPin(int pinned, Vec3 massMove)
        {
            bool a = pinned < Segments / 2;
            Yield(pinned, massMove * -1, ref a ? ref _giveA : ref _giveB);
            var moment = (_x[pinned] - (a ? A : B).Seen).Cross(massMove);
            if (a)
            {
                _mxPinA += massMove;
                _mxTurnA += moment;
            }
            else
            {
                _mxPinB += massMove;
                _mxTurnB += moment;
            }
        }

        /// <summary>The free particles' mass (kg).</summary>
        internal double FreeMass()
        {
            double m = 0;
            for (int i = 0; i < _w.Length; i++)
                if (!IsPinned(i) && _w[i] > 0) m += 1.0 / _w[i];
            return m;
        }

        /// <summary>Momentum of the wire's free particles (kg·m/s), for checking that its contacts act and react.</summary>
        public Vec3 Momentum
        {
            get
            {
                var sum = Vec3.Zero;
                for (int i = 0; i < _v.Length; i++)
                    if (!IsPinned(i) && _w[i] > 0) sum += _v[i] * (1.0 / _w[i]);
                return sum;
            }
        }

        /// <summary>Current length of the polyline (m); above <see cref="Length"/> when stretched.</summary>
        public double CurrentLength()
        {
            double len = 0;
            for (int i = 1; i < _x.Length; i++) len += (_x[i] - _x[i - 1]).Length;
            return len;
        }
    }
}
