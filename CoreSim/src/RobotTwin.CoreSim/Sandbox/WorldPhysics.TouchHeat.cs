using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [temas-isi] Parts that touch pass heat, joined or not: a block lying on another, a ball in a tray, a shaft in a vee. The
    /// path is the contact's own, from the load it carries now and the places it touches at:
    /// <list type="bullet">
    /// <item>two flat faces: the crowns of their flatness touch over Hertz's spot, its asperities conduct at the spot's pressure,
    /// the heat spreads out of it through each part, and the air across the gap carries the rest
    /// (<see cref="ContactConductance.Flat"/>);</item>
    /// <item>a ball, a corner: Hertz's circle, 2·k_s·a with its asperities in series, and the air round it, 2πkR·ln(1 + R/2M), M its
    /// rarefaction length and the surfaces' roughness;</item>
    /// <item>a cylinder along its side, an edge: Hertz's strip 2b wide, each part's two-dimensional constriction
    /// ln(1/sin(πb/2w))/(πkL) (Mikic), and the air beside it.</item>
    /// </list>
    /// In a part of one temperature the heat still has to spread from there: (1 − b/B)^1.5/(4kb) from a spot of radius b on a face
    /// of radius B, and a third of its thickness through it (a part with a temperature field spreads it in its cells); the ground is
    /// a half space at the room's temperature, 1/(4kb).
    /// A path comes and goes with its contact, it is an edge of the interaction graph, and what it covers of a surface gives
    /// nothing to the air. Parts with a joint between them keep their fastening's path. Until now only joined parts conducted: a
    /// copper block heated by 20 W left the aluminium one it lay on at the room's temperature.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class TouchPath
        {
            public readonly List<ThermalLink> Links = new List<ThermalLink>();
            public bool Now;

            /// <summary>How long they have touched (s).</summary>
            public double For;
        }

        private readonly Dictionary<(ThermalNode A, ThermalNode B), TouchPath> _touching = new Dictionary<(ThermalNode, ThermalNode), TouchPath>();
        private readonly Dictionary<(ThermalNode A, ThermalNode B), List<ContactSample>> _touchNow = new Dictionary<(ThermalNode, ThermalNode), List<ContactSample>>();
        private readonly HashSet<(string, string)> _touchJoined = new HashSet<(string, string)>();

        /// <summary>The side of the lattice of points a touching face is sampled at, for the cells it lies on.</summary>
        private const int TouchLattice = 8;

        private static (string, string) PairKey(ThermalNode a, ThermalNode b)
        {
            string x = a.Item.Object.Id.ToUpperInvariant(), y = b.Item.Object.Id.ToUpperInvariant();
            return string.CompareOrdinal(x, y) < 0 ? (x, y) : (y, x);
        }

        private void BuildTouching()
        {
            _touching.Clear();
            FindJoined();
        }

        /// <summary>The pairs whose heat goes through their joint.</summary>
        private void FindJoined()
        {
            _touchJoined.Clear();
            foreach (var l in _thermalLinks)
                if (!l.Radiation && !l.Touch && !ReferenceEquals(l.A.Item, l.B.Item)) _touchJoined.Add(PairKey(l.A, l.B));
        }

        /// <summary>Each touching pair's path as it is now; the paths of pairs apart taken away.</summary>
        private void UpdateTouching(double h)
        {
            DropLetGo();   // [bag-isisi]
            foreach (var list in _touchNow.Values) list.Clear();
            foreach (var list in _groundNow.Values) list.Clear();
            _contactScratch.Clear();
            Scene.CopyContacts(_contactScratch);
            foreach (var c in _contactScratch) Take(c);
            foreach (var c in RestingContacts()) Take(c);
            _contactScratch.Clear();

            foreach (var p in _touching.Values) p.Now = false;
            foreach (var n in _thermalNodes)
            {
                n.Covered = n.GGround = 0;
                if (n.GroundCells != null) Array.Clear(n.GroundCells, 0, n.GroundCells.Length);
                if (n.CoveredCells != null) Array.Clear(n.CoveredCells, 0, n.CoveredCells.Length);
            }

            foreach (var l in _thermalLinks)
            {
                if (!(l.Covers > 0)) continue;
                l.For += h;
                l.G = FaceConductance(l);
                CoverCell(l.A, l.CellA, l.Covers);
                CoverCell(l.B, l.CellB, l.Covers);
            }

            foreach (var (pair, list) in _touchNow)
                if (list.Count > 0) Touch(pair.A, pair.B, list, h);
            foreach (var (n, list) in _groundNow)
            {
                n.GroundFor = list.Count > 0 ? n.GroundFor + h : 0;
                if (list.Count > 0) TouchGround(n, list);
            }

            List<(ThermalNode, ThermalNode)>? gone = null;
            foreach (var (pair, path) in _touching)
            {
                if (path.Now) continue;
                foreach (var l in path.Links) Detach(l);
                (gone ??= new List<(ThermalNode, ThermalNode)>()).Add(pair);
            }

            if (gone != null)
                foreach (var k in gone)
                {
                    _touching.Remove(k);
                    _touchNow.Remove(k);
                }

            void Take(ContactSample c)
            {
                if (!(c.NormalForce > 0) || !_thermalByBody.TryGetValue(c.A, out var a)) return;
                if (c.B == null)
                {
                    if (!_groundNow.TryGetValue(a, out var under)) _groundNow[a] = under = new List<ContactSample>();
                    under.Add(c);
                    return;
                }

                if (!_thermalByBody.TryGetValue(c.B, out var b) || ReferenceEquals(a.Item, b.Item)) return;
                a = FaceToward(a, b);
                b = FaceToward(b, a);
                if (_touchJoined.Count > 0 && _touchJoined.Contains(PairKey(a, b))) return;
                // (a pair's contacts under one key whichever way round they come)
                if (_touchNow.TryGetValue((a, b), out var list)) list.Add(c);
                else if (_touchNow.TryGetValue((b, a), out list)) list.Add(c);
                else _touchNow[(a, b)] = new List<ContactSample> { c };
            }
        }

        private static void CoverCell(ThermalNode n, int cell, double area)
        {
            if (n.Item.StandIn) return;
            n.Covered += area;
            if (n.Field == null || cell < 0) return;
            if (n.CoveredCells?.Length != n.Field.Count) n.CoveredCells = new double[n.Field.Count];
            n.CoveredCells![cell] += area;
        }

        private void Detach(ThermalLink l)
        {
            _thermalLinks.Remove(l);
            l.A.Links.RemoveAll(x => ReferenceEquals(x.Link, l));
            l.B.Links.RemoveAll(x => ReferenceEquals(x.Link, l));
            if (l.A.CellLinks != null && l.CellA >= 0) l.A.CellLinks[l.CellA]?.RemoveAll(x => ReferenceEquals(x.Link, l));
            if (l.B.CellLinks != null && l.CellB >= 0) l.B.CellLinks[l.CellB]?.RemoveAll(x => ReferenceEquals(x.Link, l));
        }

        /// <summary>What a contact touches with: its curvature (1/m) across and along the line it may lie on, and that line's direction.</summary>
        private static (double Curve, bool Line, Vec3 Along, double Round) Surface(SceneBody? body, Vec3 n)
        {
            var shape = body is { Pieces: null } ? body.EffectiveShape : null;
            if (shape == null) return (0, false, Vec3.Zero, 0);
            if (body == null) return (0, false, Vec3.Zero, 0);
            if (shape.Kind == ShapeKind.Sphere) return (1 / shape.Radius, false, Vec3.Zero, 0);
            if (shape.Kind != ShapeKind.Cylinder) return (0, false, Vec3.Zero, 0);
            var axis = body.Orientation.Rotate(Vec3.UnitZ);
            double along = Math.Abs(axis.Dot(n));
            return along > 0.98 ? (0, false, Vec3.Zero, shape.Radius) : along < 0.2 ? (1 / shape.Radius, true, axis, 0) : (0, false, Vec3.Zero, 0);
        }

        private readonly List<(double X, double Y)> _touchHull = new List<(double, double)>();

        /// <summary>
        /// The conductance (W/K) of what part <paramref name="a"/> touches another solid with, its area, whether it is a face, and
        /// where: its middle and the two directions across its normal (<see cref="_touchHull"/> is its outline in them). False when
        /// nothing presses.
        /// </summary>
        private bool Conductance(ThermalNode a, ThermalNode? b, Analysis.Fem.StructuralMaterial mb, double acrossB, List<ContactSample> contacts, double age, out double g, out double area, out bool face, out Vec3 at, out Vec3 u, out Vec3 v)
        {
            double force = 0;
            var normal = Vec3.Zero;
            at = u = v = Vec3.Zero;
            g = area = 0;
            face = false;
            var first = contacts[0];
            foreach (var c in contacts)
            {
                double f = c.NormalForce;
                force += f;
                at += c.Point * f;
                normal += (ReferenceEquals(c.A, first.A) ? c.Normal : -c.Normal) * f;
            }

            if (!(force > 0) || !(normal.Length > 0)) return false;
            at /= force;
            normal = normal.Normalized();
            u = normal.AnyPerpendicular();
            v = normal.Cross(u);
            var (mid, across1, across2) = (at, u, v);

            var ma = a.Material;
            double ka = ma.Conductivity, kb = mb.Conductivity, ks = 2 * ka * kb / (ka + kb);
            double eStar = 1 / ((1 - ma.Nu * ma.Nu) / ma.E + (1 - mb.Nu * mb.Nu) / mb.E), hardness = 3 * Math.Min(Math.Max(ma.Yield, ma.Crushes), Math.Max(mb.Yield, mb.Crushes));   // [gevrek-olcut] (a stone's, by what it bears pressed)
            if (!(ks > 0) || !(eStar > 0) || !(hardness > 0)) return false;
            const double air = Sandbox.ContactConductance.AirConductivity;
            // the air's least gap beside a spot: its rarefaction length over the two surfaces' mean planes, three roughnesses apart
            const double rare = Sandbox.ContactConductance.AirRarefaction + 3 * 1.4142 * Sandbox.ContactConductance.MachinedSigma;
            var sa = Surface(first.A, normal);
            var sb = Surface(first.B, normal);
            double curve = sa.Curve + sb.Curve, patch;   // patch: the radius of the circle its heat spreads from
            bool crossed = sa.Line && sb.Line && Math.Abs(sa.Along.Dot(sb.Along)) < 0.98;
            bool line = (sa.Line || sb.Line) && !crossed && !(sa.Curve > 0 && !sa.Line) && !(sb.Curve > 0 && !sb.Line);
            (double lo, double hi) Extent(Vec3 d)
            {
                double least = double.PositiveInfinity, most = double.NegativeInfinity;
                foreach (var c in contacts)
                {
                    double x = (c.Point - mid).Dot(d);
                    least = Math.Min(least, x);
                    most = Math.Max(most, x);
                }

                return (least, most);
            }

            double Flat()
            {
                Hull(contacts, mid, across1, across2);
                double poly = Area(_touchHull);
                // (a round end's rim is kept as a few points of it: the disc itself where they lie round a whole one)
                double round = Math.Min(sa.Round > 0 ? sa.Round : double.PositiveInfinity, sb.Round > 0 ? sb.Round : double.PositiveInfinity);
                return double.IsFinite(round) && poly > 2.4 * round * round ? Math.PI * round * round : poly;
            }

            if (curve > 0 && line)
            {
                var d = sa.Line ? sa.Along : sb.Along;
                var (lo, hi) = Extent(d);
                double length = Math.Max(1e-4, hi - lo), r = 1 / curve;
                double half = Math.Max(1e-8, Math.Sqrt(4 * force * r / (Math.PI * length * eStar)));
                g = LineConductance(half, length, r);
                area = 2 * half * length;
                patch = Math.Sqrt(length * Math.Min(2 * r, 6 * Math.Sqrt(2 * r * (rare + Sandbox.ContactConductance.FlatnessK(length) / 2))) / Math.PI);
            }
            else if (curve > 0)
            {
                g = SpotConductance(1 / curve, out area);
                patch = Math.Min(1 / curve, 4 * Math.Sqrt(2 / curve * rare));
            }
            else
            {
                area = Flat();
                var across = Extent(u);
                var other = Extent(v);
                double width = Math.Min(across.hi - across.lo, other.hi - other.lo), longest = Math.Max(across.hi - across.lo, other.hi - other.lo);
                if (area > 1e-8 && area > 1e-3 * longest * longest)
                {
                    double span = 2 * Math.Sqrt(area / Math.PI);
                    var flat = Sandbox.ContactConductance.Flat(ka, kb, ma.E, ma.Nu, mb.E, mb.Nu, hardness, force, area, Sandbox.ContactConductance.FlatnessK(span), Sandbox.ContactConductance.MachinedSigma);
                    g = flat.Contact + flat.Air;
                    face = true;
                    patch = span / 2;
                }
                else if (longest > 1e-3)
                {
                    // two edges crossing a face between them, or an edge lying on a face: a strip, its edge broken as a machined one's (0.2 mm)
                    double half = Math.Max(1e-8, Math.Sqrt(4 * force * EdgeRadius / (Math.PI * longest * eStar)));
                    g = LineConductance(half, longest, EdgeRadius);
                    area = 2 * half * longest;
                    patch = Math.Sqrt(longest * 2 * EdgeRadius / Math.PI);
                }
                else
                {
                    g = SpotConductance(EdgeRadius, out area);
                    patch = EdgeRadius;
                }
            }

            // on into each part (from a face to the middles of the cells under it)
            double under = face ? area : 0;
            double Half(ThermalNode n, double k) => under > 0 && n.Item.Flex == null ? Reached(n, CellAcross(n, normal) / 2, age) / (k * under) : 0;
            double on = first.B == null ? 1 / (4 * kb * patch) : b!.Field != null ? Half(b, kb) : SpreadInto(ReferenceEquals(Node(first.A), a) ? first.B : first.A, normal, patch, kb);
            on += a.Field != null ? Half(a, ka) : SpreadInto(ReferenceEquals(Node(first.A), a) ? first.A : first.B!, normal, patch, ka);
            g = 1 / (1 / g + on);

            ThermalNode? Node(SceneBody body) => _thermalByBody.TryGetValue(body, out var n) ? FacesOf(n, a, b) : null;

            double SpotConductance(double r, out double spot)
            {
                double s = Math.Max(1e-8, Math.Cbrt(3 * force * r / (4 * eStar)));
                spot = Math.PI * s * s;
                var h = Sandbox.ContactConductance.Of(ka, kb, Sandbox.ContactConductance.MachinedSigma, Sandbox.ContactConductance.MachinedSigma, hardness, ma.E, ma.Nu, mb.E, mb.Nu, Math.Min(hardness, force / spot), air: false);
                double micro = 1 / Math.Max(1e-12, h.Solid * spot), macro = 1 / (2 * ks * s);
                return 1 / (micro + macro) + 2 * Math.PI * air * r * Math.Log(1 + r / (2 * rare));
            }

            double LineConductance(double half, double length, double r)
            {
                double strip = 2 * half * length;
                var h = Sandbox.ContactConductance.Of(ka, kb, Sandbox.ContactConductance.MachinedSigma, Sandbox.ContactConductance.MachinedSigma, hardness, ma.E, ma.Nu, mb.E, mb.Nu, Math.Min(hardness, force / strip), air: false);
                double Side(double across, double k)
                {
                    double w = Math.Max(2 * half, (across > 0 ? across : 0.01) / 2);
                    return Math.Log(1 / Math.Sin(Math.Min(Math.PI / 2, Math.PI * half / (2 * w)))) / (Math.PI * k * length);
                }

                double resistance = 1 / Math.Max(1e-12, h.Solid * strip) + Side(a.Across, ka) + Side(acrossB, kb);
                // the air beside it, ∫ dx/(x²/2r + M) out to r either side; along it the two are as far from straight as faces from flat
                double gap = rare + Sandbox.ContactConductance.FlatnessK(length) / 2, reach = Math.Sqrt(2 * r * gap);
                return 1 / resistance + air * length * 2 * (2 * r / reach) * Math.Atan(r / reach);
            }

            return g > 0;
        }

        /// <summary>A body's node as the path names it: a thermoelectric module's inner face is its body's too.</summary>
        private static ThermalNode FacesOf(ThermalNode n, ThermalNode a, ThermalNode? b) => ReferenceEquals(n.Item, a.Item) ? a : b != null && ReferenceEquals(n.Item, b.Item) ? b : n;

        /// <summary>The floor as a solid: its surface material's conductivity, its stiffness and strength a stone's where the material has none.</summary>
        private static Analysis.Fem.StructuralMaterial FloorSolid(string floor)
        {
            var m = Analysis.Fem.StructuralMaterial.IsKnown(floor) ? Analysis.Fem.StructuralMaterial.For(floor) : new Analysis.Fem.StructuralMaterial { E = 2e10, Nu = 0.2, Yield = 3e7 };
            m.Conductivity = floor switch
            {
                "concrete" => 1.4, "asphalt" => 0.75, "tile" => 1.1, "ice" => 2.2, "carpet" => 0.06, "grass" => 0.5, "sand" => 0.3, "regolith" => 0.05, "paper" => 0.08,
                _ => m.Conductivity
            };
            return m;
        }

        private readonly Dictionary<ThermalNode, List<ContactSample>> _groundNow = new Dictionary<ThermalNode, List<ContactSample>>();
        private readonly Dictionary<string, Analysis.Fem.StructuralMaterial> _floorSolids = new Dictionary<string, Analysis.Fem.StructuralMaterial>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// A part on the ground: its contact, then the ground itself, a half space at the room's temperature (4·k·b under a spot of
        /// radius b), in series.
        /// </summary>
        private void TouchGround(ThermalNode n, List<ContactSample> contacts)
        {
            string floor = Scene.GroundMaterialAt(contacts[0].Point.X, contacts[0].Point.Y);
            if (!_floorSolids.TryGetValue(floor, out var solid)) _floorSolids[floor] = solid = FloorSolid(floor);
            if (n.Item.StandIn) return;   // (nothing known of its shape: its datasheet says what it sheds)
            if (!Conductance(n, null, solid, 0.1, contacts, n.GroundFor, out double g, out double area, out bool face, out var at, out var u, out var v)) return;
            if (face) n.Covered += area;
            n.GGround = g;
            if (n.Field == null) return;
            if (n.GroundCells?.Length != n.Field.Count) n.GroundCells = new double[n.Field.Count];
            if (n.CoveredCells?.Length != n.Field.Count) n.CoveredCells = new double[n.Field.Count];
            var places = face ? Lattice(at, u, v) : new List<Vec3> { at };
            foreach (var p in places)
            {
                int cell = CellOf(n, n.Item.Body, p);
                if (cell < 0) continue;
                n.GroundCells[cell] += g / places.Count;
                if (face) n.CoveredCells[cell] += area / places.Count;
            }
        }

        /// <summary>Points spread evenly over the touching face's outline (its middle when it is too thin for them).</summary>
        private List<Vec3> Lattice(Vec3 at, Vec3 u, Vec3 v)
        {
            double x0 = _touchHull.Min(p => p.X), x1 = _touchHull.Max(p => p.X), y0 = _touchHull.Min(p => p.Y), y1 = _touchHull.Max(p => p.Y);
            var list = new List<Vec3>();
            for (int i = 0; i < TouchLattice; i++)
            for (int j = 0; j < TouchLattice; j++)
            {
                double x = x0 + (i + 0.5) / TouchLattice * (x1 - x0), y = y0 + (j + 0.5) / TouchLattice * (y1 - y0);
                if (Inside(_touchHull, x, y)) list.Add(at + u * x + v * y);
            }

            if (list.Count == 0) list.Add(at);
            return list;
        }

        private void Touch(ThermalNode a, ThermalNode b, List<ContactSample> contacts, double h)
        {
            bool known = _touching.TryGetValue((a, b), out var path);
            if (!Conductance(a, b, b.Material, b.Across, contacts, known ? path!.For + h : h, out double g, out double area, out bool face, out var at, out var u, out var v)) return;
            if (!known) _touching[(a, b)] = path = new TouchPath();
            path!.Now = true;
            path.For += h;
            if (face)
            {
                if (!a.Item.StandIn) a.Covered += area;
                if (!b.Item.StandIn) b.Covered += area;
            }

            // where in each part: the cells under it, a face's share of it each
            var shares = new Dictionary<(int, int), double>();
            if (a.Field == null && b.Field == null) shares[(-1, -1)] = 1;
            else if (!face) shares[(CellOf(a, a.Item.Body, at), CellOf(b, b.Item.Body, at))] = 1;
            else
            {
                var places = Lattice(at, u, v);
                foreach (var p in places)
                {
                    var key = (CellOf(a, a.Item.Body, p), CellOf(b, b.Item.Body, p));
                    shares[key] = (shares.TryGetValue(key, out double was) ? was : 0) + 1.0 / places.Count;
                }

                Cover(a, true);
                Cover(b, false);
                void Cover(ThermalNode n, bool left)
                {
                    if (n.Field == null) return;
                    if (n.CoveredCells?.Length != n.Field.Count) n.CoveredCells = new double[n.Field.Count];
                    foreach (var (k, share) in shares)
                    {
                        int cell = left ? k.Item1 : k.Item2;
                        if (cell >= 0) n.CoveredCells![cell] += share * area;
                    }
                }
            }

            bool same = path.Links.Count == shares.Count;
            for (int i = 0; i < path.Links.Count && same; i++) same = shares.ContainsKey((path.Links[i].CellA, path.Links[i].CellB));
            if (!same)
            {
                foreach (var l in path.Links) Detach(l);
                path.Links.Clear();
                foreach (var k in shares.Keys)
                {
                    var l = new ThermalLink { A = a, B = b, Touch = true, CellA = k.Item1, CellB = k.Item2 };
                    path.Links.Add(l);
                    _thermalLinks.Add(l);
                    Attach(a, l, true);
                    Attach(b, l, false);
                }
            }

            double under = face ? area : 0;
            var normal = u.Cross(v);
            double HalfOf(ThermalNode n) => under > 0 && n.Field != null && n.Item.Flex == null ? CellAcross(n, normal) / 2 : 0;
            double halfA = HalfOf(a), halfB = HalfOf(b);
            var (outA, sixthA) = OutOf(a, normal, at);
            var (outB, sixthB) = OutOf(b, normal, at);
            foreach (var l in path.Links)
            {
                double share = shares[(l.CellA, l.CellB)];
                (l.G, l.Face, l.For, l.HalfA, l.HalfB) = (g * share, under * share, path.For, halfA, halfB);
                (l.OutA, l.SixthA, l.OutB, l.SixthB) = (outA, sixthA, outB, sixthB);
            }
        }

        /// <summary>A machined part's edges and corners are broken by a fifth of a millimetre or so.</summary>
        private const double EdgeRadius = 2e-4;

        /// <summary>The contacts' convex outline in the plane across their normal, counter-clockwise.</summary>
        private void Hull(List<ContactSample> contacts, Vec3 at, Vec3 u, Vec3 v)
        {
            var points = contacts.Select(c => (X: (c.Point - at).Dot(u), Y: (c.Point - at).Dot(v))).OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            _touchHull.Clear();
            static double Turn((double X, double Y) o, (double X, double Y) p, (double X, double Y) q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
            for (int side = 0; side < 2; side++)
            {
                int start = _touchHull.Count;
                foreach (var p in points)
                {
                    while (_touchHull.Count >= start + 2 && Turn(_touchHull[^2], _touchHull[^1], p) <= 0) _touchHull.RemoveAt(_touchHull.Count - 1);
                    _touchHull.Add(p);
                }

                _touchHull.RemoveAt(_touchHull.Count - 1);
                points.Reverse();
            }
        }

        private static double Area(List<(double X, double Y)> hull)
        {
            double twice = 0;
            for (int i = 0; i < hull.Count; i++)
            {
                var p = hull[i];
                var q = hull[(i + 1) % hull.Count];
                twice += p.X * q.Y - q.X * p.Y;
            }

            return Math.Abs(twice) / 2;
        }

        private static bool Inside(List<(double X, double Y)> hull, double x, double y)
        {
            for (int i = 0; i < hull.Count; i++)
            {
                var p = hull[i];
                var q = hull[(i + 1) % hull.Count];
                if ((q.X - p.X) * (y - p.Y) - (q.Y - p.Y) * (x - p.X) < 0) return false;
            }

            return hull.Count >= 3;
        }
    }
}
