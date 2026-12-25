using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [d4-11] Radiation between parts. Every part radiates over its whole surface; what of it reaches another part is its view
    /// factor F_ij, found by casting rays from points spread over its body's faces (its box: a box's own faces, a round or
    /// meshed body's bounding box) in cosine-weighted directions and counting the first part each ray meets, so a part
    /// behind another is shadowed and faces at any angle see each other. The ground and anything without a heat model count
    /// as the room. Two grey parts exchange σ·(T_i⁴ − T_j⁴) / [(1 − ε_i)/(ε_i·A_i) + 1/(A·F) + (1 − ε_j)/(ε_j·A_j)] (A·F the
    /// mean of A_i·F_ij and A_j·F_ji, which reciprocity makes equal; A_i, A_j the faces of each that see the other), shared
    /// out between the cells that see each other as their rays found them, as links in the network at their linearised
    /// conductance (solved with the rest of it, implicitly); what of each part's surface sees the others no longer
    /// radiates to the room (<see cref="ThermalNode.Shaded"/>). A part's own pieces do not see one another; a liquid neither
    /// takes nor gives radiation to the parts. The views are cast again every half second, and only while some part is more
    /// than half a kelvin from another or the room (with everything at one temperature nothing flows). [fizik-uyku] While no
    /// body has moved more than a tenth of a millimetre or turned more than a milliradian since they were cast, they stand:
    /// a world at rest casts them once (its rays were a third of a resting world's physics time). [isi-atis] The rays leave
    /// only from the parts more than a quarter kelvin from the room: two within it are less than half a kelvin apart, and
    /// between them nothing flows. A cooler part's share of its exchange with a warmer one is the warmer's view of it
    /// (A_i·F_ij = A_j·F_ji), its faces in the exchange those the warmer's rays landed on, and what of it sees the warmer no
    /// longer radiates to the room. A part warming past the quarter kelvin adds its own rays to the views that stand.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private const double Sigma = 5.670374419e-8;

        /// <summary>[d4-11] How often the views between parts are cast again (s).</summary>
        public const double ViewRecast = 0.5;

        private const int ViewGrid = 6, ViewDirections = 32;   // the largest face's grid of points; directions from each
        private const double ViewReach = 5;

        private sealed class RadiationPair
        {
            public ThermalNode A = null!, B = null!;
            public double AreaOverF;   // the pair's conductance over σ(T_a² + T_b²)(T_a + T_b) this step (m²)
            public double Watts;       // what passes from A to B now
            public double VisibleA, VisibleB;   // the area of A's faces that see B and of B's that see A (m²)
        }

        private readonly List<RadiationPair> _radiation = new List<RadiationPair>();
        private readonly List<ThermalLink> _radiationLinks = new List<ThermalLink>();
        // each pair's A·F, cell by cell (the cell its rays left from, the cell they landed in; −1 for a part of one temperature)
        private readonly Dictionary<(ThermalNode A, ThermalNode B), Dictionary<(int A, int B), double>> _viewAF = new Dictionary<(ThermalNode, ThermalNode), Dictionary<(int, int), double>>();
        private double _viewAge = double.PositiveInfinity;

        /// <summary>[fizik-uyku] How far a body may move (m) or turn (rad) before the views are cast again.</summary>
        private const double ViewStill = 1e-4, ViewTurn = 1e-3;

        /// <summary>[isi-gorus] How much of their distance two parts may move against each other (and how far turn, rad) before the views are cast again.</summary>
        private const double ViewShare = 0.01;

        /// <summary>
        /// [donen-gorus] How fast (rad/s) one part turns against another for its turn to be left out of the views: more than a
        /// turn between two casts (<see cref="ViewRecast"/>). Cast again, the views would be of whatever side it happened to
        /// show then, no nearer what it shows over the half second than the views that stand.
        /// </summary>
        internal const double ViewSpin = 2 * Math.PI / ViewRecast;

        // [fizik-uyku] the bodies' poses and the parts the views were last cast from (null: none stand)
        private readonly Dictionary<SceneBody, (Vec3 P, Quat Q)> _viewPoses = new Dictionary<SceneBody, (Vec3, Quat)>();
        private List<ThermalNode>? _viewNodes;

        /// <summary>[fizik-uyku] How many times the views between parts have been cast anew (a part warming adds its own rays without it).</summary>
        public int ViewCasts { get; private set; }

        /// <summary>[isi-atis] How far from the room (K) a part casts rays of its own; nearer, its share of any exchange is the others' view of it.</summary>
        private const double ViewWarm = 0.25;

        /// <summary>[isi-atis] One part's rays: what each landed on, cell by cell; the area of its faces that see each other part; the faces of each other part they landed on (a bit for each); their whole weight.</summary>
        private sealed class PartRays
        {
            public readonly Dictionary<ThermalNode, Dictionary<(int, int), double>> Hits = new Dictionary<ThermalNode, Dictionary<(int, int), double>>();
            public readonly Dictionary<ThermalNode, double> FaceSees = new Dictionary<ThermalNode, double>();
            public readonly Dictionary<ThermalNode, int> Landed = new Dictionary<ThermalNode, int>();
            public double Total;

            // [gorus-artimli] each face's rays as they were last cast (in the faces' order: twice the axis, one more on its
            // positive side), kept to be looked at again only where something has moved against the part
            public readonly FaceRays[] Faces = { new FaceRays(), new FaceRays(), new FaceRays(), new FaceRays(), new FaceRays(), new FaceRays() };
            public readonly bool[] Has = new bool[6];
            public bool Touched;   // [gorus-yayili] a cast is writing its faces: put together again when the cast ends
            // [isi-genlesme] how much larger its faces were than as drawn when they were cast (its expansion, squared)
            public double Grown = 1;
        }

        // [isi-atis] each part's rays since the views were last cast anew, while they stand; each shape's box the rays leave from
        private readonly Dictionary<ThermalNode, PartRays> _viewRays = new Dictionary<ThermalNode, PartRays>();
        private readonly Dictionary<CollisionShape, (Vec3 Middle, Vec3 Half)> _viewBoxes = new Dictionary<CollisionShape, (Vec3, Vec3)>();

        /// <summary>The views are cast as the parts stand once they warm or cool: nothing to set up when the world is built.</summary>
        private void BuildRadiation()
        {
            _radiation.Clear();
            _viewAF.Clear();
            _viewRays.Clear();
            _viewBoxes.Clear();
            _viewVersion++;
            _viewAge = double.PositiveInfinity;
            _viewNodes = null;
            _cast = null;
        }

        private static int _castTried;

        /// <summary>
        /// [ilk-gorus] One part's views cast and thrown away as the process's first run is built: the first cast of a run comes seconds
        /// into it, and the machine's own code for it was made there (150 methods, 40 ms of a drive's one step). It reads the
        /// scene and leaves nothing behind.
        /// </summary>
        private void TryCast()
        {
            var nodes = RadiatingNodes().FindAll(n => n.Item.Body.EffectiveShape != null);
            if (nodes.Count < 2 || System.Threading.Interlocked.Exchange(ref _castTried, 1) != 0) return;
            long version = _viewVersion, built = _radiationFor;
            foreach (var spread in new[] { true, false })
            {
                BeginCast(nodes, new List<ThermalNode> { nodes[0] }, again: false, whole: true, spread);
                if (_cast is { } c)
                {
                    ThrowRows(c, c.Rows.Count / 2);
                    _cast = null;
                }
            }

            BuildRadiationLinks();
            _radiationLinks.Clear();
            (LastCastRays, ViewCastsSpread) = (default, 0);
            BuildRadiation();
            (_viewVersion, _radiationFor) = (version, built);   // [ilk-gorus-iz] the count too: a process's first run had another digest than the same run after it
            foreach (var n in _thermalNodes) n.Shaded = 0;
        }

        /// <summary>[fizik-uyku] Whether the views cast last still stand: the same parts, and no body moved or turned since.</summary>
        private bool ViewsStand(List<ThermalNode> nodes)
        {
            if (_viewNodes == null || _viewNodes.Count != nodes.Count) return false;
            for (int i = 0; i < nodes.Count; i++)
                if (!ReferenceEquals(_viewNodes[i], nodes[i])) return false;
            var bodies = Scene.Bodies;
            if (bodies.Count != _viewPoses.Count) return false;
            foreach (var b in bodies)
                if (!_viewPoses.ContainsKey(b)) return false;

            // [isi-gorus] What the views hang on is where the parts stand against one another, not in the room (the ground is the
            // room's): a car driving off with its parts in one piece and its wheels turning on their axles cast them every half
            // second, a third of its run. Each pair as it stands to itself, a round part's turn about its own axis left out.
            for (int i = 0; i < bodies.Count; i++)
            {
                var a = bodies[i];
                if (a.EffectiveShape == null) continue;
                var (pa, qa) = _viewPoses[a];
                for (int j = i + 1; j < bodies.Count; j++)
                {
                    var b = bodies[j];
                    if (b.EffectiveShape == null) continue;
                    var (pb, qb) = _viewPoses[b];
                    if (!PairStands(a, pa, qa, b, pb, qb)) return false;
                }
            }

            return true;
        }

        /// <summary>[isi-gorus] How a part's shape turns into itself: 0 not, 1 about its own z axis (a cylinder), 2 about any (a ball).</summary>
        private static int RoundOf(SceneBody b) => b.EffectiveShape!.Kind switch
        {
            ShapeKind.Sphere => 2,
            ShapeKind.Cylinder => 1,
            _ => 0
        };

        /// <summary>
        /// [isi-gorus] Whether two parts stand to each other as they did when the views were cast (<paramref name="pa"/>, <paramref name="qa"/>
        /// and <paramref name="pb"/>, <paramref name="qb"/> then; their poses now): nearer than ten times their sizes, the one's place and
        /// turn as the other sees it, within <see cref="ViewStill"/> and <see cref="ViewTurn"/>. Farther, then and now, they hardly see each other.
        /// </summary>
        private static bool PairStands(SceneBody a, Vec3 pa, Quat qa, SceneBody b, Vec3 pb, Quat qb)
        {
            double reach = 10 * (a.EffectiveShape!.BoundingRadius + b.EffectiveShape!.BoundingRadius);
            Vec3 was = pb - pa, now = b.Position - a.Position;
            if (was.LengthSquared > reach * reach && now.LengthSquared > reach * reach) return true;
            int ra = RoundOf(a), rb = RoundOf(b);
            if (ra > rb)
            {
                // seen from the less round one
                (a, b, pa, pb, qa, qb, ra, rb) = (b, a, pb, pa, qb, qa, rb, ra);
                was = -was;
                now = -now;
            }

            // a hundredth of how far apart they are (of the smaller's size when nearer), well inside what the rays tell apart: a
            // knuckle giving a tenth of a degree under the drive cast them again; at rest, as close as before
            double size = Math.Min(a.EffectiveShape!.BoundingRadius, b.EffectiveShape!.BoundingRadius);
            double still = Math.Max(ViewStill, ViewShare * Math.Max(was.Length, size)), turn = Math.Max(ViewTurn, ViewShare);
            bool Near(double x, double y) => Math.Abs(x - y) <= still;
            bool Same(Vec3 x, Vec3 y) => Math.Acos(Math.Max(-1, Math.Min(1, x.Dot(y)))) <= turn;
            Vec3 axisAWas = qa.Rotate(Vec3.UnitZ), axisANow = a.Orientation.Rotate(Vec3.UnitZ);
            Vec3 axisBWas = qb.Rotate(Vec3.UnitZ), axisBNow = b.Orientation.Rotate(Vec3.UnitZ);
            if (ra == 0)
            {
                // the first keeps a frame: the other's place in it, and its turn (or its axis, or nothing) as it sees it
                if ((qa.InverseRotate(was) - a.Orientation.InverseRotate(now)).Length > still)
                {
                    // [donen-gorus] unless it is the first that spins on the second (a wheel listed before the body it turns on):
                    // then the second keeps the frame
                    return rb == 0 && Spinning(b, pb, qb, a, pa, qa, -was, -now, still, turn);
                }

                if (rb == 2) return true;
                if (rb == 1) return Same(qa.InverseRotate(axisBWas), a.Orientation.InverseRotate(axisBNow));
                var turnWas = qa.Conjugate * qb;
                var turnNow = a.Orientation.Conjugate * b.Orientation;
                double dot = Math.Abs(turnWas.W * turnNow.W + turnWas.X * turnNow.X + turnWas.Y * turnNow.Y + turnWas.Z * turnNow.Z);
                if (2 * Math.Acos(Math.Min(1, dot)) <= turn) return true;
                return Spinning(a, pa, qa, b, pb, qb, was, now, still, turn);
            }

            // both round: what stays when either turns about its own axis
            if (!Near(was.Length, now.Length)) return false;
            if (ra == 2) return true;   // two balls: how far apart
            if (!Near(axisAWas.Dot(was), axisANow.Dot(now))) return false;
            if (rb == 2) return true;   // a ball beside a cylinder: and how far along its axis
            return Near(axisBWas.Dot(was), axisBNow.Dot(now))
                   && Math.Abs(Math.Acos(Math.Max(-1, Math.Min(1, axisAWas.Dot(axisBWas)))) - Math.Acos(Math.Max(-1, Math.Min(1, axisANow.Dot(axisBNow))))) <= turn
                   && Near(axisAWas.Cross(axisBWas).Dot(was), axisANow.Cross(axisBNow).Dot(now));
        }

        /// <summary>
        /// The view factor between two aligned parallel rectangles a × b, a distance c apart (Hottel; Incropera, table 13.2).
        /// </summary>
        public static double ParallelViewFactor(double a, double b, double c)
        {
            if (!(a > 0 && b > 0 && c > 0)) return 0;
            double x = a / c, y = b / c, x2 = x * x, y2 = y * y;
            double s = Math.Log(Math.Sqrt((1 + x2) * (1 + y2) / (1 + x2 + y2)))
                       + x * Math.Sqrt(1 + y2) * Math.Atan(x / Math.Sqrt(1 + y2))
                       + y * Math.Sqrt(1 + x2) * Math.Atan(y / Math.Sqrt(1 + x2))
                       - x * Math.Atan(x) - y * Math.Atan(y);
            return Math.Max(0, Math.Min(1, 2 / (Math.PI * x * y) * s));
        }

        /// <summary>[d4-11] The heat radiating now from one part to another (W; negative: the other way), 0 when they do not see each other.</summary>
        public double RadiationBetween(string fromId, string toId)
        {
            double w = 0;
            foreach (var p in _radiation)
            {
                if (string.Equals(p.A.Item.Object.Id, fromId, StringComparison.OrdinalIgnoreCase) && string.Equals(p.B.Item.Object.Id, toId, StringComparison.OrdinalIgnoreCase)) w += p.Watts;
                else if (string.Equals(p.B.Item.Object.Id, fromId, StringComparison.OrdinalIgnoreCase) && string.Equals(p.A.Item.Object.Id, toId, StringComparison.OrdinalIgnoreCase)) w -= p.Watts;
            }

            return w;
        }

        /// <summary>
        /// [donen-gorus] Whether <paramref name="b"/> stands to <paramref name="a"/> as it did but for spinning on it: its place as
        /// <paramref name="a"/> sees it kept, turning against it at more than <see cref="ViewSpin"/>, about an axis that points for
        /// <paramref name="a"/> where it pointed (a wheel on its axle, a shaft, a propeller: whatever their shape). A car's wheels are
        /// meshes, not cylinders: once its motor had warmed half a kelvin, a drive cast the views anew every half second for
        /// their turning, 41 ms each time with the whole run waiting.
        /// </summary>
        private static bool Spinning(SceneBody a, Vec3 pa, Quat qa, SceneBody b, Vec3 pb, Quat qb, Vec3 was, Vec3 now, double still, double turn)
        {
            if ((qa.InverseRotate(was) - a.Orientation.InverseRotate(now)).Length > still) return false;
            var spin = b.AngularVelocity - a.AngularVelocity;
            double rate = spin.Length;
            if (rate < ViewSpin) return false;
            var axis = spin / rate;   // as it points now; in b it is the same line it was (b turns about it)
            var then = qb.Rotate(b.Orientation.InverseRotate(axis));
            return Math.Acos(Math.Max(-1, Math.Min(1, qa.InverseRotate(then).Dot(a.Orientation.InverseRotate(axis))))) <= turn;
        }

        /// <summary>This step's radiation links between parts, from their views and their temperatures now.</summary>
        private void UpdateRadiation(double h)
        {
            var nodes = RadiatingNodes();
            if (nodes.Count < 2)
            {
                if (_cast != null) DropCast();   // [gorus-yayili] fewer than two parts radiate: nothing to cast between
                ClearRadiated();
                _radiationLinks.Clear();
                if (_radiation.Count > 0) BuildRadiation();
                foreach (var n in _thermalNodes) n.Shaded = 0;
                return;
            }

            bool begins = double.IsPositiveInfinity(_viewAge);   // (the first look since the world was built, or put together anew)
            _viewAge += h;
            // [gorus-yayili] the cast under way has had its time (its rows thrown step by step, see ShareOfCast): it takes effect
            if (_cast is { } due && due.Age >= ViewLag - 1e-9)
            {
                ThrowRows(due, due.Rows.Count);
                _cast = null;
                EndCast(due);
            }

            if (_viewAge >= ViewRecast)
            {
                _viewAge = 0;
                if (_cast != null)
                {
                    // (a cast takes effect long before the next is due; one still under way is left to end)
                }
                else if (Uneven(nodes))
                {
                    var warm = nodes.FindAll(Warm);
                    if (!ViewsStand(nodes) || Regrown())
                    {
                        // [gorus-artimli] the same parts, some moved against others: only the rays that can tell the
                        // difference are looked at again. All of them anew every FullCastEvery casts, so parts that creep
                        // inside what counts as standing do not creep on for good.
                        bool again = !ViewsInFull && SameParts(nodes) && ++_castsSinceFull < FullCastEvery;
                        // [gorus-yayili] thrown over the steps that follow, from where the bodies stand now; only a cast at the
                        // run's own beginning is done at once (a world that starts with a hot part: its exchange begins with the run).
                        // [ilk-gorus] A car's first cast comes when its motor has warmed by half a kelvin, seconds into the drive:
                        // 45 to 85 ms in one step, the longest stop of the whole drive.
                        // (A car's parts are within half a kelvin of each other for its first seconds, and their views are
                        // let go; the cast that brings them back, 43 parts' 53 thousand rays, was 27 to 37 ms in one step.)
                        bool spread = ViewsSpread && !begins;
                        if (again)
                        {
                            foreach (var cold in _viewRays.Keys.Where(k => !warm.Contains(k)).ToList()) _viewRays.Remove(cold);
                            BeginCast(nodes, warm, again: true, whole: false, spread);
                            ViewCastsInPart++;
                        }
                        else
                        {
                            _castsSinceFull = 0;
                            BeginCast(nodes, warm, again: false, whole: true, spread);
                        }

                        ViewCasts++;
                        _viewNodes = nodes;
                        if (_cast != null) _cast.Standing = nodes;
                        _viewPoses.Clear();
                        _viewShapes.Clear();
                        _viewScales.Clear();
                        foreach (var b in Scene.Bodies)
                        {
                            _viewPoses[b] = (b.Position, b.Orientation);
                            _viewShapes[b] = b.EffectiveShape;
                            _viewScales[b] = ScaleOf(b);
                        }
                    }
                    else
                    {
                        // [isi-atis] a part warmed past the room's quarter kelvin since they were cast: its own rays, added to them
                        var newcomers = warm.FindAll(n => !_viewRays.ContainsKey(n));
                        // [gorus-yayili] (thrown over the steps too, as any cast is while views stand)
                        if (newcomers.Count > 0) BeginCast(nodes, newcomers, again: false, whole: false, spread: ViewsSpread);
                        if (_cast != null) _cast.Standing = _viewNodes;
                    }
                }
                else if (_viewNodes != null && !ViewsStand(nodes))
                {
                    // [isi-gorus] even, and the parts have moved since: nothing flows, and the old views would be wrong. Views that still
                    // stand are kept: a motor half a kelvin above the room, cooling and warming across it, cast them anew each half second.
                    _viewNodes = null;
                    _cast = null;
                    _viewAF.Clear();
                    _viewRays.Clear();
                    _viewVersion++;
                    _radiation.Clear();
                    foreach (var n in _thermalNodes) n.Shaded = 0;
                }
            }

            // [perf] The exchange between the parts at its own rate: each link's flow from its ends' temperatures, given to one
            // and taken from the other (so nothing is made or lost between them), every RadiationInterval and held between. A
            // cell or a part loses its excess to the others in tens of seconds; taken into every sweep of every step, 200
            // stacked blocks, some of them hot, walked 110 000 links eight times a step. Where one would lose more than a
            // fifth of it between two refreshes, they are every step.
            _radiationElapsed += h;
            bool rebuilt = _radiationFor != _viewVersion;
            if (rebuilt)
            {
                ClearRadiated();
                _radiationLinks.Clear();
                BuildRadiationLinks();
                _radiationFor = _viewVersion;
            }

            if (!rebuilt && _radiationElapsed < RadiationEvery - 1e-9 && !_radiationStiff) return;
            double since = _radiationElapsed;
            _radiationElapsed = 0;
            ClearRadiated();
            _radiatedG.Clear();
            int at = 0;
            foreach (var p in _radiation)
            {
                var a = p.A;
                var b = p.B;
                p.AreaOverF = 0;
                p.Watts = 0;
                if (!_viewAF.TryGetValue((a, b), out var cells)) continue;
                double af = 0;
                foreach (var v in cells.Values) af += v;
                if (!(af > 0)) continue;
                double ea = Math.Max(1e-3, Math.Min(1, a.Material.Emissivity)), eb = Math.Max(1e-3, Math.Min(1, b.Material.Emissivity));
                double resistance = (1 - ea) / (ea * Math.Max(af, p.VisibleA)) + 1 / af + (1 - eb) / (eb * Math.Max(af, p.VisibleB));
                double ta = a.T + 273.15, tb = b.T + 273.15;
                double g = Sigma * (ta * ta + tb * tb) * (ta + tb) / resistance;
                bool passes = g > 0 && double.IsFinite(g);
                if (passes) p.AreaOverF = 1 / resistance;
                // the pair's exchange shared out between the cells that see each other, as their rays found them
                for (int c = 0; c < cells.Count; c++)
                {
                    var link = _radiationLinks[at++];
                    link.G = passes ? g * link.Share / link.Af : 0;
                    if (!passes) continue;
                    double q = link.G * (TempOf(a, link.CellA) - TempOf(b, link.CellB));
                    Radiate(a, link.CellA, -q, link.G);
                    Radiate(b, link.CellB, q, link.G);
                    p.Watts += q;
                }
            }

            // what a refresh may take of any one's excess
            _radiationStiff = false;
            double step = Math.Max(Math.Min(since, 1), RadiationEvery);
            foreach (var ((n, cell), g) in _radiatedG)
                if (g * step > 0.2 * (cell >= 0 ? n.Field!.C[cell] : n.Capacity)) _radiationStiff = true;
        }

        /// <summary>[perf] How often the heat the parts radiate to each other is refreshed (s).</summary>
        public const double RadiationInterval = 0.02;

        /// <summary>[perf] The same for this world (0: every step).</summary>
        internal double RadiationEvery { get; set; } = RadiationInterval;

        private double _radiationElapsed = double.PositiveInfinity;
        private bool _radiationStiff;
        private readonly Dictionary<(ThermalNode, int), double> _radiatedG = new Dictionary<(ThermalNode, int), double>();

        private void ClearRadiated()
        {
            foreach (var n in _thermalNodes)
            {
                n.Radiated = 0;
                if (n.RadiatedCells != null) Array.Clear(n.RadiatedCells, 0, n.RadiatedCells.Length);
            }
        }

        private void Radiate(ThermalNode n, int cell, double watts, double g)
        {
            if (cell >= 0)
            {
                (n.RadiatedCells ??= new double[n.Field!.Count])[cell] += watts;
                _radiatedG[(n, cell)] = (_radiatedG.TryGetValue((n, cell), out double was) ? was : 0) + g;
            }
            else
            {
                n.Radiated += watts;
                _radiatedG[(n, -1)] = (_radiatedG.TryGetValue((n, -1), out double was) ? was : 0) + g;
            }
        }

        private long _viewVersion;      // [perf] raised when the views are cast or cleared: the links are made for one of them
        private long _radiationFor = -1;

        /// <summary>[perf] A link for each pair of cells that see each other, in the pairs' order (conductances set at each refresh).</summary>
        private void BuildRadiationLinks()
        {
            foreach (var p in _radiation)
            {
                var a = p.A;
                var b = p.B;
                if (!_viewAF.TryGetValue((a, b), out var cells)) continue;
                double af = 0;
                foreach (var v in cells.Values) af += v;
                if (!(af > 0)) continue;
                foreach (var ((ca, cb), share) in cells)
                    _radiationLinks.Add(new ThermalLink { A = a, B = b, Share = share, Af = af, Radiation = true, CellA = a.Field != null ? ca : -1, CellB = b.Field != null ? cb : -1 });
            }
        }


        /// <summary>The parts with a surface of their own: one node per body, not a part's inner one (a winding inside its can).</summary>
        private List<ThermalNode> RadiatingNodes()
        {
            var list = new List<ThermalNode>();
            var seen = new HashSet<ThermalNode>();
            foreach (var n in _thermalByBody.Values)
                if (!n.Inner && n.Item.Body != null && n.Material.Emissivity > 0 && seen.Add(n)) list.Add(n);
            return list;
        }

        /// <summary>[isi-atis] Whether a part is more than <see cref="ViewWarm"/> from the room, as a whole or anywhere in it.</summary>
        private bool Warm(ThermalNode n)
        {
            if (Math.Abs(n.T - _ambient) > ViewWarm) return true;
            if (n.Field is { } field)
                for (int c = 0; c < field.Count; c++)
                    if (Math.Abs(field.T[c] - _ambient) > ViewWarm) return true;
            return false;
        }

        /// <summary>Whether any part is more than half a kelvin from another or from the room.</summary>
        private bool Uneven(List<ThermalNode> nodes)
        {
            double lo = _ambient, hi = _ambient;
            foreach (var n in nodes)
            {
                lo = Math.Min(lo, n.T);
                hi = Math.Max(hi, n.T);
            }

            return hi - lo > 0.5;
        }

        /// <summary>[gorus-artimli] After how many casts in a row that looked only at what had moved all the rays are cast anew.</summary>
        internal const int FullCastEvery = 20;

        /// <summary>[gorus-artimli] On: every cast is of all the rays, as before (for the tests that hold the two alike).</summary>
        internal static bool ViewsInFull;

        /// <summary>[gorus-artimli] How many of <see cref="ViewCasts"/> looked only at the rays that parts moving against each other could change.</summary>
        public int ViewCastsInPart { get; private set; }

        /// <summary>[gorus-artimli] How many rays the last cast threw at the whole scene, how many it asked only of the bodies that had moved, and how many it left as they were.</summary>
        internal (int Anew, int Asked, int Kept) LastCastRays { get; private set; }

        private int _castsSinceFull;
        private readonly Dictionary<SceneBody, CollisionShape?> _viewShapes = new Dictionary<SceneBody, CollisionShape?>();   // beside _viewPoses: each body's shape then
        private readonly Dictionary<SceneBody, double> _viewScales = new Dictionary<SceneBody, double>();   // [isi-genlesme] and its growth then

        /// <summary>
        /// [isi-genlesme] How far (relative) a part may grow or shrink with its temperature before the views are cast again
        /// although nothing has moved: a thousandth, its faces' area right within two thousandths (a PLA plate warming by
        /// 15 K, a steel one by 80 K). Cast again only when something moved, a plate warmed in a still world kept the views
        /// of its size at the room's temperature.
        /// </summary>
        internal const double ViewGrowth = 1e-3;

        private double ScaleOf(SceneBody b) => _drawn.TryGetValue(b, out var d) ? d.Scale : 1;

        /// <summary>
        /// [isi-genlesme] Whether a part has grown or shrunk with its temperature by more than <see cref="ViewGrowth"/> since the
        /// views were cast: its faces stand elsewhere. Asked only while heat flows: a part cooled to the room and warmed again
        /// is back at the size it was cast at.
        /// </summary>
        private bool Regrown()
        {
            foreach (var b in Scene.Bodies)
                if (Math.Abs(ScaleOf(b) - (_viewScales.TryGetValue(b, out double then) ? then : 1)) > ViewGrowth) return true;
            return false;
        }

        /// <summary>[gorus-artimli] Whether the views cast last are of these parts and these bodies (wherever they stand now).</summary>
        private bool SameParts(List<ThermalNode> nodes)
        {
            if (_viewNodes == null || _viewNodes.Count != nodes.Count) return false;
            for (int i = 0; i < nodes.Count; i++)
                if (!ReferenceEquals(_viewNodes[i], nodes[i])) return false;
            var bodies = Scene.Bodies;
            if (bodies.Count != _viewPoses.Count) return false;
            foreach (var b in bodies)
                if (!_viewPoses.ContainsKey(b)) return false;
            return true;
        }

        /// <summary>
        /// [gorus-artimli] The bodies that do not stand to a part as they did when the views were last cast (null: one of them
        /// was not there then). Only they can change what its rays meet: one of them may have come into a ray's way, or left
        /// the place where a ray met it; every other body is where it was, as the part sees it.
        /// </summary>
        private HashSet<SceneBody>? MovedAgainst(ThermalNode n)
        {
            var body = n.Item.Body;
            if (body.EffectiveShape == null || !_viewPoses.TryGetValue(body, out var was)) return null;
            // (a part that has a new shape since, grown or shrunk with its temperature, has faces where it had none: its own
            // rays leave from other places, all thrown anew; as another's target it counts as moved)
            if (!_viewShapes.TryGetValue(body, out var own) || !ReferenceEquals(own, body.EffectiveShape)) return null;
            var moved = new HashSet<SceneBody>();
            foreach (var b in Scene.Bodies)
            {
                if (ReferenceEquals(b, body) || b.EffectiveShape == null) continue;
                if (!_viewPoses.TryGetValue(b, out var other)) return null;
                if (!_viewShapes.TryGetValue(b, out var shape) || !ReferenceEquals(shape, b.EffectiveShape) || !PairStands(body, was.P, was.Q, b, other.P, other.Q)) moved.Add(b);
            }

            return moved;
        }

        /// <summary>
        /// [gorus-yayili] How long after the poses they were cast from the views of a cast take effect (s of simulated time): its
        /// rays are thrown over the steps of that stretch, each step its share, instead of in the one step that asked for them. A
        /// driven car cast its views 33 to 35 times a minute, each cast 8 to 20 ms inside one step (20 to 32 ms when the parts
        /// that differ from the room had changed): every stop of a drive of a frame and more, and the frames that waited for
        /// that step came late. The views are cast every half second as it is; a twentieth of a second more does not show in
        /// what parts within a kelvin of each other exchange.
        /// </summary>
        public const double ViewLag = 0.05;

        /// <summary>[gorus-yayili] Off: a cast is thrown whole in the step that asks for it and takes effect there, as before.</summary>
        public bool ViewsSpread { get; set; } = true;

        /// <summary>
        /// [gorus-yayili] On: a cast's rays are all thrown in the step that asks for it, and still take effect <see cref="ViewLag"/>
        /// later (for the test that holds this and the spread cast alike: the rays read nothing that has moved on since).
        /// </summary>
        internal bool ViewsThrownAtOnce;

        /// <summary>[gorus-yayili] How many casts were thrown over the steps that followed them.</summary>
        public int ViewCastsSpread { get; private set; }

        /// <summary>[gorus-yayili] A cast under way: what it was prepared from in the step that asked for it, and how far it has got.</summary>
        private sealed class ViewCast
        {
            public List<ThermalNode> Nodes = null!, From = null!;
            public bool Whole;   // every part's rays anew: the rays that stood go when it takes effect
            public Dictionary<ThermalNode, (Vec3 Middle, Vec3 Half)> Boxes = null!;
            public Dictionary<SceneBody, (Vec3 P, Quat Q)> Poses = null!;   // where every body stood
            public PhysicsScene.BodyRays Rays = null!;
            public PartRays[] Parts = null!;
            public HashSet<SceneBody>?[] Moved = null!;
            public PhysicsScene.BodyRays?[] Among = null!;
            public double[] Grown = null!;   // [isi-genlesme] each part's faces' growth as the cast began (its rays leave from that shape)
            public readonly List<CastFace> Faces = new List<CastFace>();
            public readonly List<(int Face, int Row, int Column)> Rows = new List<(int, int, int)>();   // the pieces of work: a point of a face's grid
            public (int Anew, int Asked)[] Counts = Array.Empty<(int, int)>();
            public int Thrown;   // rows done
            public double Age;   // s since it was prepared
            public int Bodies, Parts0;   // the world's bodies and thermal parts then: a world that has others since drops the cast
            public List<ThermalNode>? Standing;   // the parts whose views stood when it began (they are the same list while they stand)
        }

        /// <summary>[gorus-yayili] One face of a part's box in a cast: its grid, and whether its rays as they were can be looked at again.</summary>
        private sealed class CastFace
        {
            public int Part, Axis, Side, Ni, Nj;
            public bool Kept;
            public Vec3 Mid, Box;
            public FaceRays Sheet = null!;
        }

        private ViewCast? _cast;

        /// <summary>
        /// Some parts' views of the others (<paramref name="from"/>), from where the bodies stand now: rays from a grid of points on
        /// each face of each one's body box, in cosine-weighted directions about the face's normal, each face weighted by its area;
        /// the first part a ray meets takes its share. Then the views put together again with every part's rays cast so far.
        /// [gorus-yayili] Prepared here; thrown and put together here too, or (<paramref name="spread"/>) over the steps of
        /// <see cref="ViewLag"/>.
        /// </summary>
        private void BeginCast(List<ThermalNode> nodes, List<ThermalNode> from, bool again, bool whole, bool spread)
        {
            var c = new ViewCast { Nodes = nodes, From = from, Whole = whole, Bodies = Scene.Bodies.Count, Parts0 = _thermalNodes.Count };
            c.Boxes = new Dictionary<ThermalNode, (Vec3 Middle, Vec3 Half)>();
            if (_viewBoxes.Count > 64 + 4 * Scene.Bodies.Count) _viewBoxes.Clear();   // (a part has a new shape with every step of its growth: the ones it had are let go)
            foreach (var n in nodes)
                if (n.Item.Body.EffectiveShape != null) c.Boxes[n] = ViewBox(n);
            c.Poses = new Dictionary<SceneBody, (Vec3 P, Quat Q)>(Scene.Bodies.Count);
            foreach (var b in Scene.Bodies) c.Poses[b] = (b.Position, b.Orientation);
            // [gorus-paralel] Each part's rays are its own (they read the scene, which stands while they are cast): the parts are
            // shared among the threads, and what each saw is put together afterwards in the parts' order, so the sums are the
            // ones a single thread made. A car of 53 parts cast its 366 thousand rays in 0.5 to 0.9 s on one thread, twice a
            // second while its steering moved. [isi-atis] The bodies stand while the rays are cast: put in a tree of boxes once, a
            // ray looks only at those it passes near (a car of 364 parts cast its 1.3 million rays with 6 s of processor time
            // instead of 14).
            // [gorus-yuz] Shared out face by face, among all the cores: a part's rays were one piece of work, so a cast took as
            // long as its slowest part (a car's front axle, 6144 rays at 4 to 5 µs: 25 to 31 ms of the 31 to 33 the whole cast
            // took, on the eight threads the solvers' short passes share), and the run stood still for it twice a second
            // while the steering moved. What each face's rays met is kept in their order and put together afterwards as one
            // thread would have summed it, to the last bit.
            // [gorus-artimli] ViewCast again because parts have moved against each other (a car's steering): a part's rays are kept,
            // and only the bodies that moved against that part are asked about them. A ray that met one of those is thrown
            // anew; any other is asked only whether one of those now comes before what it met. Nothing has moved against
            // most parts of a car when its front wheels steer, and their rays stand as they are. (What the faces met is
            // written into sheets each part keeps: a megabyte made anew at every cast brought the collector's long passes on.)
            c.Rays = Scene.RaysAmongBodies();
            c.Parts = new PartRays[from.Count];
            c.Moved = new HashSet<SceneBody>?[from.Count];
            c.Among = new PhysicsScene.BodyRays?[from.Count];
            c.Grown = new double[from.Count];
            for (int at = 0; at < from.Count; at++)
            {
                double grown = ScaleOf(from[at].Item.Body);
                c.Grown[at] = grown * grown;
                PartRays? kept = again && _viewRays.TryGetValue(from[at], out var has) ? has : null;
                if (kept != null && MovedAgainst(from[at]) is { } set)
                {
                    c.Parts[at] = kept;
                    if (set.Count == 0) continue;   // nothing has moved against it: its rays stand
                    c.Moved[at] = set;
                    c.Among[at] = Scene.RaysAmongBodies(set.Contains);
                }
                else c.Parts[at] = new PartRays();

                for (int axis = 0; axis < 3; axis++)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        int face = 2 * axis + (side > 0 ? 1 : 0);
                        var f = FaceOfCast(c, at, axis, side);
                        c.Parts[at].Has[face] = f != null;
                        c.Parts[at].Touched = true;
                        if (f == null) continue;
                        c.Faces.Add(f);
                        // [gorus-yayili] a point of the face's grid is a piece of work: its 32 rays, a tenth of a millisecond.
                        // (A row of the grid at a time, 192 rays, a step's share was eight pieces and took as long as its
                        // slowest: the heat's share of a drive rose from 23 to 40 ms a simulated second.)
                        for (int row = 0; row < f.Ni; row++)
                            for (int column = 0; column < f.Nj; column++) c.Rows.Add((c.Faces.Count - 1, row, column));
                    }
            }

            c.Counts = new (int, int)[c.Rows.Count];
            if (spread && c.Rows.Count > 0)
            {
                _cast = c;
                ViewCastsSpread++;
                if (!ViewsThrownAtOnce) return;
            }

            // (a team of every core for this job, milliseconds a piece; with no team to share with, one thread as before)
            var own = Mechanics.WorkTeam.Mine;
            if ((own ?? Mechanics.WorkTeam.Shared).Workers > 0) Mechanics.WorkTeam.Mine = Mechanics.WorkTeam.Wide(Environment.ProcessorCount);
            try
            {
                ThrowRows(c, c.Rows.Count);
            }
            finally
            {
                Mechanics.WorkTeam.Mine = own;
            }

            if (_cast == null) EndCast(c);   // (one held for its time takes effect then)
        }

        /// <summary>
        /// [gorus-yayili] The cast under way gets this physics step's share of its rows: as many as the time since it was
        /// prepared is of <see cref="ViewLag"/> (the heat is stepped every <see cref="ThermalStep"/>, the bodies a millisecond
        /// at a time: thrown from the heat's own step, the rows all fell into one). It takes effect at the heat's first step
        /// after <see cref="ViewLag"/> has passed.
        /// </summary>
        private void ShareOfCast(double h)
        {
            var c = _cast!;
            // the world has other bodies or parts than it was prepared from (a part broke, one was added): dropped, and the
            // next cast is of every ray (the sheets may be half written)
            if (Scene.Bodies.Count != c.Bodies || _thermalNodes.Count != c.Parts0 || !ReferenceEquals(_viewNodes, c.Standing))
            {
                DropCast();
                return;
            }

            c.Age += h;
            ThrowRows(c, c.Age >= ViewLag - 1e-9 ? c.Rows.Count : (int)(c.Rows.Count * (c.Age / ViewLag)));
        }

        /// <summary>[gorus-yayili] A cast under way is given up: the views that stand stay until the next cast, which is of every ray.</summary>
        private void DropCast()
        {
            _cast = null;
            _viewNodes = null;
            _viewRays.Clear();
        }

        /// <summary>[gorus-yayili] The cast's rows up to <paramref name="upTo"/> are thrown, shared among the team's threads.</summary>
        private void ThrowRows(ViewCast c, int upTo)
        {
            int first = c.Thrown, count = upTo - first;
            if (count <= 0) return;
            c.Thrown = upTo;
            Mechanics.WorkTeam.Each(count, i => ThrowRow(c, first + i));
        }

        /// <summary>[gorus-yayili] The rays are in: each part's put together from its faces, and the views from the parts'.</summary>
        private void EndCast(ViewCast c)
        {
            if (c.Whole) _viewRays.Clear();
            int anew = 0, asked = 0, stand = 0;
            foreach (var (a, q) in c.Counts)
            {
                anew += a;
                asked += q;
            }

            for (int at = 0; at < c.From.Count; at++)
            {
                var result = c.Parts[at];
                if (result.Touched)
                {
                    // put together again from its six faces, in their order
                    result.Touched = false;
                    result.Hits.Clear();
                    result.FaceSees.Clear();
                    result.Landed.Clear();
                    result.Total = 0;
                    for (int face = 0; face < 6; face++)
                        if (result.Has[face]) Take(result, result.Faces[face]);
                    // [isi-genlesme] its shape's growth when these rays were cast (a new shape is cast in full: kept rays are of the same one)
                    result.Grown = c.Grown[at];
                }
                else
                {
                    foreach (var sheet in result.Faces) stand += sheet.Count;
                }

                _viewRays[c.From[at]] = result;
            }

            LastCastRays = (anew, asked, stand);

            MergeViews(c.Nodes, c.Boxes);
        }

        /// <summary>The views from every part's rays cast so far: each pair's A·F, cell by cell, and what of each part sees the others.</summary>
        private void MergeViews(List<ThermalNode> nodes, Dictionary<ThermalNode, (Vec3 Middle, Vec3 Half)> boxes)
        {
            _viewAF.Clear();
            _viewVersion++;
            _radiation.Clear();
            foreach (var n in _thermalNodes) n.Shaded = 0;
            var visible = new Dictionary<(ThermalNode, ThermalNode), (double A, double B)>();
            var seen = new Dictionary<(ThermalNode, ThermalNode), (Dictionary<(int, int), double> Cells, int Sides)>();
            // [isi-genlesme] in the parts' names' order, not the world's: a pair's cells are summed and its sides ordered alike however
            // the world is written (in the order it was written in, the sums differed in their last digits)
            nodes = new List<ThermalNode>(nodes);
            nodes.Sort(ByName);
            var order = new Dictionary<ThermalNode, int>();
            for (int i = 0; i < nodes.Count; i++) order[nodes[i]] = i;
            for (int at = 0; at < nodes.Count; at++)
            {
                var n = nodes[at];
                if (!_viewRays.TryGetValue(n, out var r) || !(r.Total > 0)) continue;
                double taken = 0;
                foreach (var (other, byCell) in r.Hits)
                {
                    if (!order.TryGetValue(other, out int oi)) continue;
                    bool first = order[n] <= oi;
                    var key = first ? (n, other) : (other, n);
                    if (!seen.TryGetValue(key, out var entry)) entry = (new Dictionary<(int, int), double>(), 0);
                    var vis = visible.TryGetValue(key, out var vv) ? vv : (0.0, 0.0);
                    // [isi-atis] the other's faces in it: its own, where its rays were cast; else those these rays landed on
                    double mine = r.FaceSees[other], theirs = _viewRays.ContainsKey(other) ? (first ? vis.Item2 : vis.Item1) : LandedArea(r.Landed[other], boxes[other].Half);
                    visible[key] = first ? (mine, theirs) : (theirs, mine);
                    foreach (var ((mineCell, otherCell), sh) in byCell)
                    {
                        double f = sh / r.Total;   // F from this part (that cell of it) to the other (that cell of it)
                        taken += f;
                        var cells = first ? (mineCell, otherCell) : (otherCell, mineCell);
                        // [isi-genlesme] A·F of the part as it stands: rays from a grown shape share its grown faces (a PLA plate
                        // at 120 °C is 1.4 % larger), else a hot part's side of a pair fell that short of the other's
                        entry.Cells[cells] = (entry.Cells.TryGetValue(cells, out double was) ? was : 0) + n.Area * r.Grown * f;
                    }

                    seen[key] = (entry.Cells, entry.Sides + 1);
                }

                n.Shaded = n.Area * Math.Min(1, taken);
            }

            // reciprocity: the pair's A·F is the mean of what each side saw (one side's alone if the other saw none, or cast none)
            foreach (var (key, (cells, sides)) in seen)
            {
                if (sides > 1)
                    foreach (var c in new List<(int, int)>(cells.Keys)) cells[c] /= sides;
                _viewAF[key] = cells;
                var v = visible.TryGetValue(key, out var vis) ? vis : (0.0, 0.0);
                _radiation.Add(new RadiationPair { A = key.Item1, B = key.Item2, VisibleA = v.Item1, VisibleB = v.Item2 });
                // [isi-atis] a part that cast no rays: what of it the others see, A_j·F_ji = A_i·F_ij, no longer radiates to the room
                foreach (var side in new[] { key.Item1, key.Item2 })
                {
                    if (_viewRays.ContainsKey(side)) continue;
                    double af = 0;
                    foreach (var x in cells.Values) af += x;
                    side.Shaded = Math.Min(side.Area, side.Shaded + af);
                }
            }
        }

        /// <summary>[isi-genlesme] Parts by their names, a part's inner nodes by theirs.</summary>
        private static int ByName(ThermalNode a, ThermalNode b)
        {
            int c = string.CompareOrdinal(a.Item.Object.Id, b.Item.Object.Id);
            return c != 0 ? c : string.CompareOrdinal(a.Label, b.Label);
        }

        /// <summary>[isi-atis] The area of the faces of a part's box (half its sides) that a part's rays landed on (a bit for each).</summary>
        private static double LandedArea(int faces, Vec3 half)
        {
            double area = 0;
            for (int f = 0; f < 6; f++)
                if ((faces & (1 << f)) != 0)
                {
                    int axis = f / 2;
                    area += 4 * Of(half, (axis + 1) % 3) * Of(half, (axis + 2) % 3);
                }

            return area;
        }

        /// <summary>[isi-atis] The face of a part's box (its middle and half its sides) a point on it is on: twice the axis, one more on its positive side.</summary>
        private static int FaceOf(SceneBody body, Vec3 middle, Vec3 half, Vec3 world, Dictionary<SceneBody, (Vec3 P, Quat Q)> poses)
        {
            // [gorus-yayili] (where the body stood when the cast was prepared)
            var (at, turn) = poses.TryGetValue(body, out var stood) ? stood : (body.Position, body.Orientation);
            var p = turn.InverseRotate(world - at) - middle;
            double bx = half.X > 0 ? Math.Abs(p.X) / half.X : 0, by = half.Y > 0 ? Math.Abs(p.Y) / half.Y : 0, bz = half.Z > 0 ? Math.Abs(p.Z) / half.Z : 0;
            int axis = bx >= by && bx >= bz ? 0 : by >= bz ? 1 : 2;
            return 2 * axis + (Of(p, axis) > 0 ? 1 : 0);
        }

        /// <summary>
        /// The box a part's rays leave from, its middle in the body's frame and half its sides: its body's own box, a round or meshed
        /// body's bounding box. [isi-kutu] About the solid's own middle: a body's origin is its centre of mass, and of the 350
        /// hulls of a car 272 had their box's middle off it by more than a tenth of their size (up to a half), the rays leaving
        /// from faces that lay inside the part on one side and in the air beside it on the other.
        /// </summary>
        private (Vec3 Middle, Vec3 Half) ViewBox(ThermalNode n)
        {
            var shape = n.Item.Body.EffectiveShape!;
            if (shape.Kind == ShapeKind.Box) return (Vec3.Zero, shape.HalfExtents);
            if (!_viewBoxes.TryGetValue(shape, out var box))
            {
                var bounds = shape.WorldBounds(Vec3.Zero, Quat.Identity);
                _viewBoxes[shape] = box = ((bounds.Min + bounds.Max) * 0.5, HalfOf(bounds));
            }

            return box;
        }

        /// <summary>[gorus-yuz] What one face's rays met, in their order: the other part and the two cells of each (no part: it met none), and the face of the other it landed on.</summary>
        private sealed class FaceRays
        {
            public double Weight, FaceArea;   // each ray's share of the face's area (m²), and that area
            public int Count;                 // the face's rays
            public int Kept;                  // [gorus-artimli] how many rays the sheet holds of the last cast (0: none yet)
            public ThermalNode?[] Other = Array.Empty<ThermalNode?>();
            public (int From, int To)[] Cells = Array.Empty<(int, int)>();
            public int[] Landed = Array.Empty<int>();   // the other's face (−1: its box is not known)
            public SceneBody?[] Met = Array.Empty<SceneBody?>();   // [gorus-artimli] the body each met (a part of its own kind or not), and how far off
            public double[] Far = Array.Empty<double>();
        }

        /// <summary>
        /// [gorus-paralel] [gorus-yuz] One face of a part's box, made ready for its rays (null: the part has no box, or the face no
        /// area): its grid, its sheet sized for them, and whether the rays the sheet holds can be looked at again.
        /// </summary>
        private CastFace? FaceOfCast(ViewCast c, int part, int axis, int side)
        {
            var n = c.From[part];
            var result = c.Parts[part].Faces[2 * axis + (side > 0 ? 1 : 0)];
            result.Count = 0;
            var body = n.Item.Body;
            if (body.EffectiveShape == null || !c.Boxes.TryGetValue(n, out var own)) return null;
            var (mid, box) = own;
            double largest = Math.Max(Math.Max(box.Y * box.Z, box.X * box.Z), box.X * box.Y) * 4;
            double hb = Of(box, (axis + 1) % 3), hc = Of(box, (axis + 2) % 3);
            double faceArea = 4 * hb * hc;
            if (!(faceArea > 0)) return null;
            // a grid over the face, as fine along each side as that side is long against the largest face's
            int ni = Math.Max(1, (int)Math.Round(ViewGrid * Math.Sqrt(4 * hb * hb / largest))), nj = Math.Max(1, (int)Math.Round(ViewGrid * Math.Sqrt(4 * hc * hc / largest)));
            ni = Math.Min(ni, ViewGrid);
            nj = Math.Min(nj, ViewGrid);
            int count = ni * nj * ViewDirections;
            // (its rays as they were can be looked at again only if they are the same rays: the same grid on the same face)
            bool kept = c.Among[part] != null && c.Moved[part] != null && result.Met.Length >= count && result.Kept == count;
            result.Weight = faceArea / count;
            result.FaceArea = faceArea;
            result.Count = count;
            result.Kept = count;
            if (result.Other.Length < count)
            {
                result.Other = new ThermalNode?[count];
                result.Cells = new (int, int)[count];
                result.Landed = new int[count];
                result.Met = new SceneBody?[count];
                result.Far = new double[count];
                kept = false;
            }

            return new CastFace { Part = part, Axis = axis, Side = side, Ni = ni, Nj = nj, Kept = kept, Mid = mid, Box = box, Sheet = result };
        }

        /// <summary>
        /// [gorus-yayili] One point of a face's grid: its rays thrown from where the part stood when the cast was prepared, at
        /// the bodies as they stood then, each written to its own place in the face's sheet (so the points can be thrown in
        /// any order, in any step, by any thread).
        /// </summary>
        private void ThrowRow(ViewCast c, int at0)
        {
            var (faceAt, gi, gj) = c.Rows[at0];
            var f = c.Faces[faceAt];
            var n = c.From[f.Part];
            var result = f.Sheet;
            var rays = c.Rays;
            var among = c.Among[f.Part];
            var moved = c.Moved[f.Part];
            var body = n.Item.Body;
            var (p, q) = c.Poses.TryGetValue(body, out var stood) ? stood : (body.Position, body.Orientation);
            var mine = n.Solids;
            bool Other(SceneBody b) => !ReferenceEquals(b, body) && !mine.Contains(b);
            int axis = f.Axis, ni = f.Ni, nj = f.Nj;
            double ha = Of(f.Box, axis), hb = Of(f.Box, (axis + 1) % 3), hc = Of(f.Box, (axis + 2) % 3);
            var normal = Unit(axis) * f.Side;
            var t1 = Unit((axis + 1) % 3);
            var t2 = Unit((axis + 2) % 3);
            bool kept = f.Kept;
            (int Anew, int Asked) counts = default;
            int at = (gi * nj + gj) * ViewDirections;
            {
                var local = f.Mid + normal * ha + t1 * (((gi + 0.5) / ni * 2 - 1) * hb) + t2 * (((gj + 0.5) / nj * 2 - 1) * hc);
                var from = p + q.Rotate(local + normal * 1e-4);
                int fromCell = n.Field != null ? CellOf(n, body, from, c.Poses) : -1;
                for (int k = 0; k < ViewDirections; k++, at++)
                {
                    // a cosine-weighted direction: its radius √u on the disc, lifted to the hemisphere
                    double u = (k + 0.5) / ViewDirections, phi = k * 2.399963229728653 + (gi * nj + gj) * 0.7;
                    double rr = Math.Sqrt(u);
                    var dir = q.Rotate(t1 * (rr * Math.Cos(phi)) + t2 * (rr * Math.Sin(phi)) + normal * Math.Sqrt(1 - u));
                    SceneRayHit hit;
                    bool found;
                    if (kept)
                    {
                        var was = result.Met[at];
                        if (was != null && moved!.Contains(was))
                        {
                            // what it met has moved against the part: thrown anew
                            found = rays.Raycast(from, dir, ViewReach, out hit, Other, ground: true);
                            counts.Anew++;
                        }
                        else
                        {
                            // what it met stands (or it met nothing): whether something that moved now comes before it
                            found = among!.Raycast(from, dir, was != null ? result.Far[at] : ViewReach, out hit, Other, ground: true);
                            counts.Asked++;
                            if (!found || (hit.Body == null && was == null)) continue;   // nothing does: as it was
                            if (hit.Body != null && was != null && !(hit.Distance < result.Far[at])) continue;
                        }
                    }
                    else
                    {
                        found = rays.Raycast(from, dir, ViewReach, out hit, Other, ground: true);
                        counts.Anew++;
                    }

                    result.Other[at] = null;
                    result.Met[at] = null;
                    result.Far[at] = double.PositiveInfinity;
                    if (!found || hit.Body == null) continue;
                    result.Met[at] = hit.Body;
                    result.Far[at] = hit.Distance;
                    if (!_thermalByBody.TryGetValue(hit.Body, out var other) || ReferenceEquals(other, n) || other.Inner) continue;
                    result.Other[at] = other;
                    result.Cells[at] = (fromCell, other.Field != null ? CellOf(other, hit.Body, hit.Point, c.Poses) : -1);
                    // [isi-atis] the face of the other it landed on: the faces it shows this part, should it cast no rays
                    result.Landed[at] = c.Boxes.TryGetValue(other, out var ob) ? FaceOf(other.Item.Body, ob.Middle, ob.Half, hit.Point, c.Poses) : -1;
                }
            }

            c.Counts[at0] = counts;
        }

        /// <summary>[gorus-yuz] One face's rays added to its part's, ray by ray in the order they were cast.</summary>
        private static void Take(PartRays result, FaceRays face)
        {
            var hits = result.Hits;
            var faceSees = result.FaceSees;   // the area of its faces that see the other at all
            var sawHere = new HashSet<ThermalNode>();
            double total = result.Total, w = face.Weight;
            for (int at = 0; at < face.Count; at++)
            {
                total += w;
                if (face.Other[at] is not { } other) continue;
                if (!hits.TryGetValue(other, out var byCell)) hits[other] = byCell = new Dictionary<(int, int), double>();
                if (sawHere.Add(other)) faceSees[other] = (faceSees.TryGetValue(other, out double fs) ? fs : 0) + face.FaceArea;
                var pair = face.Cells[at];
                byCell[pair] = (byCell.TryGetValue(pair, out double s) ? s : 0) + w;
                if (face.Landed[at] >= 0) result.Landed[other] = (result.Landed.TryGetValue(other, out int faces) ? faces : 0) | 1 << face.Landed[at];
            }

            result.Total = total;
        }

        private static Vec3 HalfOf(Aabb box) => (box.Max - box.Min) * 0.5;
        private static Vec3 Unit(int axis) => axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;
    }
}
