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
    /// a world at rest casts them once (its rays were a third of a resting world's physics time).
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

        // [fizik-uyku] the bodies' poses and the parts the views were last cast from (null: none stand)
        private readonly Dictionary<SceneBody, (Vec3 P, Quat Q)> _viewPoses = new Dictionary<SceneBody, (Vec3, Quat)>();
        private List<ThermalNode>? _viewNodes;

        /// <summary>[fizik-uyku] How many times the views between parts have been cast.</summary>
        public int ViewCasts { get; private set; }

        /// <summary>The views are cast as the parts stand once they warm or cool: nothing to set up when the world is built.</summary>
        private void BuildRadiation()
        {
            _radiation.Clear();
            _viewAF.Clear();
            _viewVersion++;
            _viewAge = double.PositiveInfinity;
            _viewNodes = null;
        }

        /// <summary>[fizik-uyku] Whether the views cast last still stand: the same parts, and no body moved or turned since.</summary>
        private bool ViewsStand(List<ThermalNode> nodes)
        {
            if (_viewNodes == null || _viewNodes.Count != nodes.Count) return false;
            for (int i = 0; i < nodes.Count; i++)
                if (!ReferenceEquals(_viewNodes[i], nodes[i])) return false;
            int count = 0;
            foreach (var b in Scene.Bodies)
            {
                if (!_viewPoses.TryGetValue(b, out var was)) return false;
                count++;
                if ((b.Position - was.P).Length > ViewStill) return false;
                var q = b.Orientation;
                double dot = Math.Abs(q.W * was.Q.W + q.X * was.Q.X + q.Y * was.Q.Y + q.Z * was.Q.Z);
                if (2 * Math.Acos(Math.Min(1, dot)) > ViewTurn) return false;
            }

            return count == _viewPoses.Count;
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

        /// <summary>This step's radiation links between parts, from their views and their temperatures now.</summary>
        private void UpdateRadiation(double h)
        {
            var nodes = RadiatingNodes();
            if (nodes.Count < 2)
            {
                ClearRadiated();
                _radiationLinks.Clear();
                if (_radiation.Count > 0) BuildRadiation();
                foreach (var n in _thermalNodes) n.Shaded = 0;
                return;
            }

            _viewAge += h;
            if (_viewAge >= ViewRecast)
            {
                _viewAge = 0;
                if (Uneven(nodes))
                {
                    if (!ViewsStand(nodes))
                    {
                        CastViews(nodes);
                        ViewCasts++;
                        _viewNodes = nodes;
                        _viewPoses.Clear();
                        foreach (var b in Scene.Bodies) _viewPoses[b] = (b.Position, b.Orientation);
                    }
                }
                else
                {
                    _viewNodes = null;
                    _viewAF.Clear();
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

        /// <summary>
        /// Each part's view of the others: rays from a grid of points on each face of its body's box, in cosine-weighted
        /// directions about the face's normal, each face weighted by its area; the first part a ray meets takes its share.
        /// </summary>
        private void CastViews(List<ThermalNode> nodes)
        {
            _viewAF.Clear();
            _viewVersion++;
            _radiation.Clear();
            foreach (var n in _thermalNodes) n.Shaded = 0;
            var visible = new Dictionary<(ThermalNode, ThermalNode), (double A, double B)>();
            var seen = new Dictionary<(ThermalNode, ThermalNode), (Dictionary<(int, int), double> Cells, int Sides)>();
            var order = new Dictionary<ThermalNode, int>();
            for (int i = 0; i < nodes.Count; i++) order[nodes[i]] = i;
            foreach (var n in nodes)
            {
                var body = n.Item.Body;
                var shape = body.EffectiveShape;
                if (shape == null) continue;
                var box = shape.Kind == ShapeKind.Box ? shape.HalfExtents : HalfOf(shape.WorldBounds(Vec3.Zero, Quat.Identity));
                var q = body.Orientation;
                var mine = n.Solids;
                bool Other(SceneBody b) => !ReferenceEquals(b, body) && !mine.Contains(b);
                double total = 0, largest = Math.Max(Math.Max(box.Y * box.Z, box.X * box.Z), box.X * box.Y) * 4;
                var hits = new Dictionary<ThermalNode, Dictionary<(int, int), double>>();
                var faceSees = new Dictionary<ThermalNode, double>();   // the area of its faces that see the other at all
                for (int axis = 0; axis < 3; axis++)
                {
                    double ha = Of(box, axis), hb = Of(box, (axis + 1) % 3), hc = Of(box, (axis + 2) % 3);
                    double faceArea = 4 * hb * hc;
                    if (!(faceArea > 0)) continue;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var normal = Unit(axis) * side;
                        var t1 = Unit((axis + 1) % 3);
                        var t2 = Unit((axis + 2) % 3);
                        // a grid over the face, as fine along each side as that side is long against the largest face's
                        int ni = Math.Max(1, (int)Math.Round(ViewGrid * Math.Sqrt(4 * hb * hb / largest))), nj = Math.Max(1, (int)Math.Round(ViewGrid * Math.Sqrt(4 * hc * hc / largest)));
                        ni = Math.Min(ni, ViewGrid);
                        nj = Math.Min(nj, ViewGrid);
                        double w = faceArea / (ni * nj * ViewDirections);
                        var sawHere = new HashSet<ThermalNode>();
                        for (int gi = 0; gi < ni; gi++)
                            for (int gj = 0; gj < nj; gj++)
                            {
                                var local = normal * ha + t1 * (((gi + 0.5) / ni * 2 - 1) * hb) + t2 * (((gj + 0.5) / nj * 2 - 1) * hc);
                                var from = body.Position + q.Rotate(local + normal * 1e-4);
                                int fromCell = n.Field != null ? CellOf(n, body, from) : -1;
                                for (int k = 0; k < ViewDirections; k++)
                                {
                                    // a cosine-weighted direction: its radius √u on the disc, lifted to the hemisphere
                                    double u = (k + 0.5) / ViewDirections, phi = k * 2.399963229728653 + (gi * nj + gj) * 0.7;
                                    double rr = Math.Sqrt(u);
                                    var dir = q.Rotate(t1 * (rr * Math.Cos(phi)) + t2 * (rr * Math.Sin(phi)) + normal * Math.Sqrt(1 - u));
                                    total += w;
                                    if (!Scene.Raycast(from, dir, ViewReach, out var hit, Other, ground: true) || hit.Body == null) continue;
                                    if (!_thermalByBody.TryGetValue(hit.Body, out var other) || ReferenceEquals(other, n) || other.Inner) continue;
                                    if (!hits.TryGetValue(other, out var byCell)) hits[other] = byCell = new Dictionary<(int, int), double>();
                                    if (sawHere.Add(other)) faceSees[other] = (faceSees.TryGetValue(other, out double fs) ? fs : 0) + faceArea;
                                    var pair = (fromCell, other.Field != null ? CellOf(other, hit.Body, hit.Point) : -1);
                                    byCell[pair] = (byCell.TryGetValue(pair, out double s) ? s : 0) + w;
                                }
                            }
                    }
                }

                if (!(total > 0)) continue;
                double taken = 0;
                foreach (var (other, byCell) in hits)
                {
                    if (!order.TryGetValue(other, out int oi)) continue;
                    bool first = order[n] <= oi;
                    var key = first ? (n, other) : (other, n);
                    if (!seen.TryGetValue(key, out var entry)) entry = (new Dictionary<(int, int), double>(), 0);
                    var vis = visible.TryGetValue(key, out var vv) ? vv : (0.0, 0.0);
                    visible[key] = first ? (faceSees[other], vis.Item2) : (vis.Item1, faceSees[other]);
                    foreach (var ((mineCell, otherCell), s) in byCell)
                    {
                        double f = s / total;   // F from this part (that cell of it) to the other (that cell of it)
                        taken += f;
                        var cells = first ? (mineCell, otherCell) : (otherCell, mineCell);
                        entry.Cells[cells] = (entry.Cells.TryGetValue(cells, out double was) ? was : 0) + n.Area * f;
                    }

                    seen[key] = (entry.Cells, entry.Sides + 1);
                }

                n.Shaded = n.Area * Math.Min(1, taken);
            }

            // reciprocity: the pair's A·F is the mean of what each side saw (one side's alone if the other saw none)
            foreach (var (key, (cells, sides)) in seen)
            {
                if (sides > 1)
                    foreach (var c in new List<(int, int)>(cells.Keys)) cells[c] /= sides;
                _viewAF[key] = cells;
                var v = visible.TryGetValue(key, out var vis) ? vis : (0.0, 0.0);
                _radiation.Add(new RadiationPair { A = key.Item1, B = key.Item2, VisibleA = v.Item1, VisibleB = v.Item2 });
            }
        }

        private static Vec3 HalfOf(Aabb box) => (box.Max - box.Min) * 0.5;
        private static Vec3 Unit(int axis) => axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;
    }
}
