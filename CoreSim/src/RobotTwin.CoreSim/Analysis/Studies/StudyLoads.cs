using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>
    /// [part-study] A load on the part. [fem-yukler] Its kinds: on faces a total force, a pressure, a torque, a remote load
    /// (a force at a point off the part) or a pin's push on a round hole; at a place on the surface a point load over its
    /// radius; through the whole part an acceleration (g) or a steady spin.
    /// </summary>
    public sealed class StudyLoad
    {
        public const string Force = "kuvvet", Pressure = "basınç", Torque = "tork", Remote = "uzak", Point = "nokta", Bearing = "yatak",
            Acceleration = "ivme", Spin = "merkezkaç", Bolt = "cıvata";

        /// <summary>Taken from a simulation (<see cref="FromWorld"/>); not one to add by hand, so not among <see cref="Kinds"/>.</summary>
        public const string World = "dünya";

        /// <summary>Every kind, in the order they are offered.</summary>
        public static readonly string[] Kinds = { Force, Pressure, Torque, Remote, Point, Bearing, Bolt, Acceleration, Spin };

        /// <summary>The part mesh's face indices; none for a load through the whole part (<see cref="Whole"/>), and a point load may name the faces it stays on.</summary>
        public List<int> Faces { get; set; } = new List<int>();

        /// <summary>[analiz-yuzey] Where those faces are on the part, so they are found again when it changes (Modeling/PickedSurface.cs).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public PickedSurface? Surface { get; set; }

        /// <summary>
        /// <see cref="Force"/>: a total force spread over the faces along (X, Y, Z); <see cref="Pressure"/>: a pressure pushing
        /// on them; <see cref="Torque"/>: a torque about (X, Y, Z), right-handed; <see cref="Remote"/>: a force along (X, Y, Z)
        /// at <see cref="At"/>, off the part, carried to the faces with its moment; <see cref="Point"/>: a force at
        /// <see cref="At"/> on the surface, spread over <see cref="Radius"/>; <see cref="Bearing"/>: a pin pushing a round hole
        /// along (X, Y, Z), its pressure a cosine over the half it pushes; <see cref="Bolt"/>: a bolt through a round hole, tightened
        /// to <see cref="Magnitude"/>, clamping the part between its head and what is under it; <see cref="Acceleration"/>: every kilogram of the part
        /// pushed along (X, Y, Z) as gravity does; <see cref="Spin"/>: the part turning about the axis (X, Y, Z) through <see cref="At"/>.
        /// </summary>
        public string Kind { get; set; } = Force;

        /// <summary>Newtons for a force (remote, point and bearing loads and a bolt's clamping force too), pascals for a pressure, N·m for a torque, m/s² for an acceleration, rev/min for a spin.</summary>
        public double Magnitude { get; set; } = 10;

        /// <summary>The load's direction, or a torque's and a spin's axis (normalised when used); a pressure acts along each face's inward normal.</summary>
        public double X { get; set; }

        public double Y { get; set; }

        public double Z { get; set; } = -1;

        /// <summary>A remote or point load's place, or a point of a spin's axis (mm, the part's frame); null: the faces' middle, a spin through the part's centre of mass.</summary>
        public double[]? At { get; set; }

        /// <summary>A point load's radius (mm); 0: one and a half elements. A bolt's head's radius; 0: <see cref="BoltHead"/> times the hole's.</summary>
        public double Radius { get; set; }

        /// <summary>[fem-yukler] The load case it belongs to, where the study tells its loads into cases (<see cref="PartStudy.LoadCases"/>).</summary>
        public string Case { get; set; } = "1";

        /// <summary>[fem-yukler] A transient study's course of this load: its factor at each time, straight between the points and held after the last; null: the study's own (<see cref="PartStudy.Pulse"/>).</summary>
        public List<StudyLoadPoint>? History { get; set; }

        /// <summary>[fem-yukler] A world load's forces and moments of time.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public StudyWorldLoad? FromWorld { get; set; }

        /// <summary>It acts through the whole part, on no face chosen for it.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool Whole => Kind is Acceleration or Spin or World;

        /// <summary>It needs a direction or an axis.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool Directed => Kind is not (Pressure or World or Bolt);

        /// <summary>[civata-onyuk] A bolt head's bearing radius over its hole's: ISO 4014's for M3–M20 in medium holes (ISO 273) are 1.5 to 1.6.</summary>
        public const double BoltHead = 1.55;

        /// <summary>[civata-onyuk] The torque a bolt is tightened with over its force and its diameter (T = K·F·d): 0.2, dry steel.</summary>
        public const double NutFactor = 0.2;

        /// <summary>[civata-onyuk] A bolt's nominal diameter (m) in a hole of <paramref name="radiusMm"/>: a medium hole is a tenth wider.</summary>
        public static double BoltDiameter(double radiusMm) => 2 * radiusMm * 0.001 / 1.1;

        internal Vec3 Direction => new Vec3(X, Y, Z).Normalized();

        /// <summary><see cref="At"/> in metres.</summary>
        internal Vec3? Place => At is { Length: 3 } a ? new Vec3(a[0], a[1], a[2]) * 0.001 : (Vec3?)null;

        public StudyLoad Clone() => new StudyLoad { Faces = Faces.ToList(), Surface = Surface?.Clone(), Kind = Kind, Magnitude = Magnitude, X = X, Y = Y, Z = Z, At = (double[]?)At?.Clone(), Radius = Radius, Case = Case, FromWorld = FromWorld?.Clone(), History = History?.Select(h => new StudyLoadPoint(h.Ms, h.Factor)).ToList() };
    }

    /// <summary>[fem-yukler] A load's factor at a time (ms) from the start.</summary>
    public sealed class StudyLoadPoint
    {
        public StudyLoadPoint()
        {
        }

        public StudyLoadPoint(double ms, double factor)
        {
            Ms = ms;
            Factor = factor;
        }

        public double Ms { get; set; }

        public double Factor { get; set; }

        /// <summary>The course the points make (seconds → factor): straight between them, the first's before it and the last's after it.</summary>
        public static Func<double, double> Course(IReadOnlyList<StudyLoadPoint> points)
        {
            var p = points.OrderBy(x => x.Ms).Select(x => (T: x.Ms * 1e-3, K: x.Factor)).ToArray();
            return t =>
            {
                if (p.Length == 0) return 1;
                if (t <= p[0].T) return p[0].K;
                int lo = 0, hi = p.Length - 1;
                if (t >= p[hi].T) return p[hi].K;
                while (hi - lo > 1)
                {
                    int mid = (lo + hi) / 2;
                    if (p[mid].T <= t) lo = mid;
                    else hi = mid;
                }

                return p[lo].K + (p[hi].K - p[lo].K) * (t - p[lo].T) / Math.Max(1e-15, p[hi].T - p[lo].T);
            };
        }

        /// <summary>
        /// A table read from text: a time (ms) and a factor a line, apart by a comma, a semicolon, a tab or spaces; lines that are
        /// not two numbers (a heading) are left out. A comma is a decimal one where a semicolon, a tab or a space parts the two.
        /// </summary>
        public static List<StudyLoadPoint> Read(string text)
        {
            var list = new List<StudyLoadPoint>();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                bool wide = line.IndexOfAny(new[] { ';', '\t', ' ' }) >= 0;
                var parts = line.Split(wide ? new[] { ';', '\t', ' ' } : new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                bool Num(string t, out double v) => double.TryParse((wide ? t.Trim().TrimEnd(',').Replace(',', '.') : t.Trim()), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
                if (Num(parts[0], out double ms) && Num(parts[1], out double k) && ms >= 0) list.Add(new StudyLoadPoint(ms, k));
            }

            return list.OrderBy(x => x.Ms).ToList();
        }
    }

    /// <summary>[fem-yukler] A case's factor in a load combination.</summary>
    public sealed class StudyCaseFactor
    {
        public string Case { get; set; } = "1";

        public double Factor { get; set; } = 1;
    }

    /// <summary>[fem-yukler] Load cases put together, each times its factor (1.35 × the dead load + 1.5 × the live one); a case not named does not act.</summary>
    public sealed class StudyCombination
    {
        public string Name { get; set; } = string.Empty;

        public List<StudyCaseFactor> Factors { get; set; } = new List<StudyCaseFactor>();

        public double Of(string loadCase) => Factors.Where(f => f.Case == loadCase).Sum(f => f.Factor);

        public StudyCombination Clone() => new StudyCombination { Name = Name, Factors = Factors.Select(f => new StudyCaseFactor { Case = f.Case, Factor = f.Factor }).ToList() };
    }

    /// <summary>[fem-yukler] A static study's answer to one combination of its load cases (or one case on its own).</summary>
    public sealed class StudyCaseResult
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>The moment of the simulation its world load is of (s); NaN without one.</summary>
        public double Time { get; set; } = double.NaN;
        public double[] VonMises { get; set; } = Array.Empty<double>();
        public double[] Displacement { get; set; } = Array.Empty<double>();
        public double[] LifePulsating { get; set; } = Array.Empty<double>();
        public double[] LifeReversed { get; set; } = Array.Empty<double>();
        public double MaxVonMises { get; set; }
        public double P98 { get; set; }
        public double MaxDisplacement { get; set; }
        public double MinSafetyFactor { get; set; }
        public double TotalLoad { get; set; }

        /// <summary>[katman-calisma] As <see cref="PartStudyResult.Split"/> and <see cref="PartStudyResult.Used"/>.</summary>
        public double Split { get; set; }

        public double[] Used { get; set; } = Array.Empty<double>();
    }

    /// <summary>[fem-yukler] What a load put on the part: its kind, the total of its nodal forces (N) and their moment about the part's origin (N·m).</summary>
    public sealed class StudyApplied
    {
        public string Kind { get; set; } = string.Empty;

        public Vec3 Force { get; set; }

        public Vec3 Moment { get; set; }

        /// <summary>The mesh nodes it loads.</summary>
        public int Nodes { get; set; }

        /// <summary>A world load's: how far its forces, the part's weight and its inertia are from balancing (a share of their sizes; NaN for the others).</summary>
        public double Unbalanced { get; set; } = double.NaN;
    }

    /// <summary>[fem-yukler] The round wall a set of faces makes (a hole, a shaft): its axis, the axis' point nearest their middle (mm) and its radius (mm).</summary>
    public readonly struct RoundWall
    {
        internal RoundWall(Vec3 axis, Vec3 centre, double radius)
        {
            Axis = axis;
            Centre = centre;
            Radius = radius;
        }

        public Vec3 Axis { get; }
        public Vec3 Centre { get; }
        public double Radius { get; }

        /// <summary>
        /// The faces' round wall, null when they make none. Its axis is the direction their normals have the least of (a
        /// cylinder's are all across it) and its centre the point nearest the lines along their normals.
        /// </summary>
        public static RoundWall? Of(PolyMesh part, IEnumerable<int> faces)
        {
            var list = faces.Distinct().Where(f => f >= 0 && f < part.Faces.Count).Select(f => (At: part.FaceCenter(f), N: part.FaceNormal(f), Area: part.FaceArea(f))).Where(f => f.Area > 0).ToList();
            double area = list.Sum(f => f.Area);
            if (list.Count < 3 || !(area > 0)) return null;
            var spread = list.Aggregate(new Mat3(0, 0, 0, 0, 0, 0, 0, 0, 0), (m, f) => m + Mat3.Outer(f.N, f.N) * (f.Area / area));
            var (values, axes) = spread.SymmetricEigen();
            var v = new[] { values.X, values.Y, values.Z };
            int low = v[0] <= v[1] && v[0] <= v[2] ? 0 : v[1] <= v[2] ? 1 : 2;
            double next = Enumerable.Range(0, 3).Where(k => k != low).Min(k => v[k]);
            if (v[low] > 1e-3 || next < 0.02) return null;   // a cone or a ball has normals along the axis too; flat faces point one way
            var axis = new Vec3(axes[0, low], axes[1, low], axes[2, low]);
            var middle = list.Aggregate(Vec3.Zero, (s, f) => s + f.At * (f.Area / area));
            // Σ A (1 − n·nᵀ)(c − p) = 0 across the axis; along it, the middle
            var lhs = Mat3.Outer(axis, axis);
            var rhs = axis * axis.Dot(middle);
            foreach (var (at, n, a) in list)
            {
                var flat = (n - axis * n.Dot(axis)).Normalized();
                var side = axis.Cross(flat);
                var across = Mat3.Outer(side, side) * (a / area);
                lhs += across;
                rhs += across * at;
            }

            double det = lhs.Column(0).Dot(lhs.Column(1).Cross(lhs.Column(2)));
            if (Math.Abs(det) < 1e-9) return null;
            Vec3 c0 = lhs.Column(0), c1 = lhs.Column(1), c2 = lhs.Column(2);
            var centre = new Vec3(rhs.Dot(c1.Cross(c2)), c0.Dot(rhs.Cross(c2)), c0.Dot(c1.Cross(rhs))) / det;
            double Off((Vec3 At, Vec3 N, double Area) f)
            {
                var r = f.At - centre;
                return (r - axis * r.Dot(axis)).Length;
            }

            double radius = list.Sum(f => Off(f) * f.Area) / area;
            if (!(radius > 0) || list.Any(f => Math.Abs(Off(f) - radius) > 0.1 * radius)) return null;
            if (axis.X + axis.Y + axis.Z < 0) axis = -axis;
            return new RoundWall(axis, centre, radius);
        }
    }

    /// <summary>[part-study] The faces of a part on its mesh: the boundary nodes and the surface triangles that lie on chosen ones, and the loads put there.</summary>
    internal sealed class StudySurface
    {
        private readonly PolyMesh _part;
        private readonly TetMesh _mesh;

        public StudySurface(PolyMesh part, TetMesh mesh)
        {
            _part = part;
            _mesh = mesh;
        }

        private List<(Vec3 A, Vec3 B, Vec3 C, Vec3 Normal, int Face)>? _pieces;

        // the part's polygons as triangles (m), a hollow outline too (a fan from its first corner would cover what it leaves out)
        private List<(Vec3 A, Vec3 B, Vec3 C, Vec3 Normal, int Face)> Pieces()
        {
            if (_pieces != null) return _pieces;
            var mesh = _part.Triangulate(out int[] owner);
            _pieces = new List<(Vec3, Vec3, Vec3, Vec3, int)>();
            for (int t = 0; t < owner.Length; t++)
            {
                var (a, b, c) = mesh.Triangle(t);
                _pieces.Add((a * 0.001, b * 0.001, c * 0.001, (b - a).Cross(c - a).Normalized(), owner[t]));
            }

            // [acik-yuzey] what fills a gap is on none of the part's faces
            if (ClosedPart.Of(_part) is { Added.Count: > 0 } closed)
            {
                var filled = new HashSet<int>(closed.Added);
                var all = closed.Mesh.Triangulate(out int[] of);
                for (int t = 0; t < of.Length; t++)
                {
                    if (!filled.Contains(of[t])) continue;
                    var (a, b, c) = all.Triangle(t);
                    _pieces.Add((a * 0.001, b * 0.001, c * 0.001, (b - a).Cross(c - a).Normalized(), -1));
                }
            }

            return _pieces;
        }

        /// <summary>The faces' polygons as triangles (m).</summary>
        public List<(Vec3 A, Vec3 B, Vec3 C)> Triangles(IEnumerable<int> faces)
        {
            var on = new HashSet<int>(faces);
            return Pieces().Where(t => on.Contains(t.Face)).Select(t => (t.A, t.B, t.C)).ToList();
        }

        private int[]? _owner;

        /// <summary>
        /// [yuz-sahip] The part's face each of the mesh's surface triangles belongs to: the nearest one that looks the way it
        /// does. Every triangle has one and only one, so what is put on neighbouring faces meets at their edge, and a face is
        /// covered whole whatever the size of the elements on it (by a distance alone, fine elements beside a hole took the
        /// next faces' first rows along, and a part askew on the grid lost most of a face).
        /// </summary>
        private int[] Owner()
        {
            if (_owner != null) return _owner;
            var pieces = Pieces();
            var b = _mesh.Bounds();
            double cell = Math.Max(_mesh.ElementSize, b.Size.Length / 100);
            (int X, int Y, int Z) Cell(Vec3 p) => ((int)Math.Floor((p.X - b.Min.X) / cell), (int)Math.Floor((p.Y - b.Min.Y) / cell), (int)Math.Floor((p.Z - b.Min.Z) / cell));
            var grid = new Dictionary<(int, int, int), List<int>>();
            for (int t = 0; t < pieces.Count; t++)
            {
                var (p, q, r, _, _) = pieces[t];
                var lo = Cell(Vec3.Min(p, Vec3.Min(q, r)));
                var hi = Cell(Vec3.Max(p, Vec3.Max(q, r)));
                for (int x = lo.X; x <= hi.X; x++)
                for (int y = lo.Y; y <= hi.Y; y++)
                for (int z = lo.Z; z <= hi.Z; z++)
                {
                    // a large triangle askew fills a box of cells it mostly does not touch
                    var middle = b.Min + new Vec3(x + 0.5, y + 0.5, z + 0.5) * cell;
                    if (PartStudyRunner.TriangleDistance(middle, p, q, r) > 0.87 * cell) continue;
                    if (!grid.TryGetValue((x, y, z), out var list)) grid[(x, y, z)] = list = new List<int>();
                    list.Add(t);
                }
            }

            var owner = new int[_mesh.Surface.Count];
            for (int i = 0; i < owner.Length; i++)
            {
                var s = _mesh.Surface[i];
                var at = Middle(s);
                var cross = (_mesh.Nodes[s[1]] - _mesh.Nodes[s[0]]).Cross(_mesh.Nodes[s[2]] - _mesh.Nodes[s[0]]);
                double size = Math.Sqrt(Math.Max(1e-300, cross.Length));
                var n = cross.Normalized();
                var c = Cell(at);
                double best = double.MaxValue;
                int face = -1;
                bool found = false;
                var seen = new HashSet<int>();
                for (int ring = 1; ring <= 100 && (!found || ring == 1); ring++)
                    for (int x = c.X - ring; x <= c.X + ring; x++)
                    for (int y = c.Y - ring; y <= c.Y + ring; y++)
                    for (int z = c.Z - ring; z <= c.Z + ring; z++)
                    {
                        if (!grid.TryGetValue((x, y, z), out var list)) continue;
                        foreach (int t in list)
                        {
                            if (!seen.Add(t)) continue;
                            var p = pieces[t];
                            double cost = PartStudyRunner.TriangleDistance(at, p.A, p.B, p.C) / size + 0.5 * (1 - n.Dot(p.Normal));
                            if (cost >= best - 1e-9) continue;
                            best = cost;
                            face = p.Face;
                            found = true;
                        }
                    }

                owner[i] = face;
            }

            return _owner = owner;
        }

        /// <summary>The nodes on given faces: those of the mesh's surface triangles lying on them (one across the faces' edge, where the mesh cuts a corner, leaves its far node out).</summary>
        public List<int> NodesOn(IEnumerable<int> faces)
        {
            var list = faces.ToList();
            var nodes = FacesOn(list).SelectMany(s => s).Where(n => n >= 0).Distinct().OrderBy(n => n).ToList();
            var tris = Triangles(list);
            double far = 0.2 * _mesh.ElementSize;
            var near = nodes.Where(n => tris.Any(t => PartStudyRunner.TriangleDistance(_mesh.Nodes[n], t.A, t.B, t.C) <= far)).ToList();
            return near.Count >= 3 ? near : nodes;
        }

        /// <summary>The mesh's surface triangles lying on given faces; on faces smaller than the mesh's triangles, the ones nearest to them.</summary>
        public List<int[]> FacesOn(IEnumerable<int> faces)
        {
            var on = new HashSet<int>(faces);
            var owner = Owner();
            var list = Enumerable.Range(0, owner.Length).Where(i => on.Contains(owner[i])).Select(i => _mesh.Surface[i]).ToList();
            if (list.Count > 0) return list;
            foreach (int f in on.Where(f => f >= 0 && f < _part.Faces.Count))
            {
                Vec3 at = _part.FaceCenter(f) * 0.001, n = _part.FaceNormal(f);
                int[]? near = null;
                double best = double.MaxValue;
                foreach (var s in _mesh.Surface)
                {
                    var looks = (_mesh.Nodes[s[1]] - _mesh.Nodes[s[0]]).Cross(_mesh.Nodes[s[2]] - _mesh.Nodes[s[0]]);
                    double d = (Closest(at, _mesh.Nodes[s[0]], _mesh.Nodes[s[1]], _mesh.Nodes[s[2]]) - at).Length + 0.5 * (1 - n.Dot(looks.Normalized())) * Math.Sqrt(looks.Length);
                    if (d >= best) continue;
                    best = d;
                    near = s;
                }

                if (near != null && !list.Contains(near)) list.Add(near);
            }

            return list;
        }

        private Vec3 Middle(int[] s) => (_mesh.Nodes[s[0]] + _mesh.Nodes[s[1]] + _mesh.Nodes[s[2]]) * (1.0 / 3);

        /// <summary>The patch faces make on the mesh.</summary>
        private ElasticModel.SurfacePatch Patch(IEnumerable<int> faces) => ElasticModel.Patch(_mesh, FacesOn(faces));

        /// <summary>The faces' area (m²) and its middle (m), as the part's polygons have them.</summary>
        private (double Area, Vec3 Middle) Face(IEnumerable<int> faces)
        {
            double area = 0;
            var at = Vec3.Zero;
            foreach (var (a, b, c) in Triangles(faces))
            {
                double one = (b - a).Cross(c - a).Length / 2;
                area += one;
                at += (a + b + c) * (one / 3);
            }

            return (area, area > 0 ? at / area : at);
        }

        /// <summary>A load as a load case of its own (the part held by its supports, no inertia relief); what changed of it, into <paramref name="notes"/>.</summary>
        public FemLoadCase Case(StudyLoad l, Vec3 centreOfMass, List<(string Text, double Value)>? notes = null)
        {
            var lc = new FemLoadCase { InertiaRelief = false };
            var dir = l.Direction;
            if (l.Kind == StudyLoad.Acceleration)
            {
                lc.Gravity = dir * l.Magnitude;
                return lc;
            }

            if (l.Kind == StudyLoad.Spin)
            {
                lc.Spins.Add(new SpinLoad(dir * (l.Magnitude * 2 * Math.PI / 60), l.Place ?? centreOfMass));
                return lc;
            }

            {
                var f = new double[3 * _mesh.Nodes.Count];
                bool carried = true;
                if (l.Kind == StudyLoad.Pressure) Press(l, f);
                else if (l.Kind == StudyLoad.Force) Patch(l.Faces).Spread(f, dir * l.Magnitude, Vec3.Zero, Face(l.Faces).Middle);   // evenly, at the faces' own middle
                else if (l.Kind == StudyLoad.Torque)
                {
                    var patch = Patch(l.Faces);
                    carried = patch.Spread(f, Vec3.Zero, dir * l.Magnitude, patch.Middle);
                }
                else if (l.Kind == StudyLoad.Remote)
                {
                    var patch = Patch(l.Faces);
                    carried = patch.Spread(f, dir * l.Magnitude, Vec3.Zero, l.Place ?? patch.Middle);
                }
                else if (l.Kind == StudyLoad.Bearing)
                {
                    if (!(RoundWall.Of(_part, l.Faces) is { } wall)) throw new InvalidOperationException(NotRound);
                    carried = ElasticModel.Patch(_mesh, FacesOn(l.Faces)).Bearing(f, dir * l.Magnitude, wall.Axis, wall.Centre * 0.001);
                }
                else if (l.Kind == StudyLoad.Bolt)
                {
                    if (!(RoundWall.Of(_part, l.Faces) is { } hole)) throw new InvalidOperationException(NotRound);
                    carried = Clamp(l, hole, f);
                }
                else carried = PointLoad(l, f, notes);

                if (!carried) throw new InvalidOperationException("Yükün yüzeyi onu taşıyacak kadar geniş değil: eleman boyunu küçültün ya da daha çok yüz seçin.");
                double least = 1e-12 * f.Max(Math.Abs);   // an even load leaves its triangles' corners nothing but rounding
                for (int n = 0; n < _mesh.Nodes.Count; n++)
                {
                    var v = new Vec3(f[3 * n], f[3 * n + 1], f[3 * n + 2]);
                    if (v.Length > least) lc.NodeLoads.Add((n, v));
                }

                return lc;
            }
        }

        /// <summary>
        /// A pressure on the faces: on each of the mesh's triangles on them along its own inward normal. What the triangles
        /// leave short of the part's own faces (a hole's wall has more facets than they) is spread over them, so the total and its moment are those of
        /// the pressure on the part as it is drawn.
        /// </summary>
        private void Press(StudyLoad l, double[] f)
        {
            Vec3 force = Vec3.Zero, moment = Vec3.Zero;
            foreach (var (a, b, c) in Triangles(l.Faces))
            {
                var one = (b - a).Cross(c - a) * (-0.5 * l.Magnitude);
                force += one;
                moment += ((a + b + c) / 3).Cross(one);
            }

            var patch = Patch(l.Faces);
            var (put, turn) = patch.Press(f, l.Magnitude);
            patch.Spread(f, force - put, moment - turn, Vec3.Zero);
        }

        public const string NotRound = "Yatak yükü ve cıvata yuvarlak bir yüzey ister (bir delik ya da mil).";

        public const string NoSeat = "Cıvata deliğinin iki ucunda da başının oturacağı düz yüzey yok.";

        /// <summary>
        /// [civata-onyuk] A bolt tightened through a hole: its head presses the ring round the hole's one end and what the part
        /// is bolted to the ring round the other, each evenly and with the whole clamping force, against each other. A hole
        /// open at one end only holds the bolt by its thread: the thread pulls the hole's wall out towards the open end and
        /// the ring there is pressed back. Either way nothing is left over: a bolt clamps the part and does not push it.
        /// </summary>
        private bool Clamp(StudyLoad l, RoundWall hole, double[] f)
        {
            var axis = hole.Axis;
            var centre = hole.Centre * 0.001;
            double near = double.MaxValue, far = double.MinValue;
            foreach (int face in l.Faces.Distinct().Where(x => x >= 0 && x < _part.Faces.Count))
                foreach (var v in _part.FacePoints(face))
                {
                    double t = (v * 0.001 - centre).Dot(axis);
                    (near, far) = (Math.Min(near, t), Math.Max(far, t));
                }

            double h = _mesh.ElementSize, inner = hole.Radius * 0.001, head = l.Radius > 0 ? l.Radius * 0.001 : StudyLoad.BoltHead * inner;
            // the ring at an end: flat, facing out of the hole, from its edge to the head's; a ring narrower than an element takes the elements round the hole
            ElasticModel.SurfacePatch Ring(double end, Vec3 outward)
            {
                foreach (double wide in new[] { head, Math.Max(head, inner + h) })
                {
                    var patch = ElasticModel.Patch(_mesh, _mesh.Surface.Where(s => Math.Abs((Middle(s) - centre).Dot(axis) - end) < 0.1 * h), (p, n) =>
                    {
                        var r = p - centre;
                        return n.Dot(outward) > 0.95 && (r - axis * r.Dot(axis)).Length < wide ? 1 : 0;
                    });
                    if (patch.Count >= 3) return patch;
                }

                return new ElasticModel.SurfacePatch();
            }

            var low = Ring(near, -axis);
            var high = Ring(far, axis);
            if (low.Count == 0 && high.Count == 0) throw new InvalidOperationException(NoSeat);
            bool Press(ElasticModel.SurfacePatch ring, double end, Vec3 inward) => ring.Spread(f, inward * l.Magnitude, Vec3.Zero, centre + axis * end);
            if (low.Count > 0 && high.Count > 0) return Press(low, near, axis) && Press(high, far, -axis);
            bool top = high.Count > 0;
            var pull = top ? axis : -axis;
            return Press(top ? high : low, top ? far : near, -pull) && ElasticModel.Patch(_mesh, FacesOn(l.Faces)).Spread(f, pull * l.Magnitude, Vec3.Zero, centre + axis * ((near + far) / 2));
        }

        /// <summary>
        /// A force at a place on the surface, its pressure falling from the place to nothing at the radius as 1 − (d/R)², over
        /// the faces named or, with none, the surface facing as it does there (a thin part's other side is not loaded). The
        /// radius is at least an element: a smaller patch would be one node's force, whose stress grows without bound as the
        /// mesh is refined.
        /// </summary>
        private bool PointLoad(StudyLoad l, double[] f, List<(string Text, double Value)>? notes)
        {
            var faces = l.Faces.Count > 0 ? FacesOn(l.Faces) : _mesh.Surface;
            if (faces.Count == 0) return false;
            var at = l.Place ?? ElasticModel.Patch(_mesh, faces).Middle;
            var nearest = faces[0];
            var on = at;
            double best = double.MaxValue;
            foreach (var s in faces)
            {
                var p = Closest(at, _mesh.Nodes[s[0]], _mesh.Nodes[s[1]], _mesh.Nodes[s[2]]);
                double d = (p - at).Length;
                if (d >= best) continue;
                best = d;
                nearest = s;
                on = p;
            }

            double h = _mesh.ElementSize, asked = l.Radius > 0 ? l.Radius * 0.001 : 1.5 * h, radius = Math.Max(asked, h);
            if (radius > asked) notes?.Add(("Nokta yükünün yarıçapı bir eleman boyuna büyütüldü: {0:0.##} mm.", radius * 1000));
            var facing = (_mesh.Nodes[nearest[1]] - _mesh.Nodes[nearest[0]]).Cross(_mesh.Nodes[nearest[2]] - _mesh.Nodes[nearest[0]]).Normalized();
            var patch = ElasticModel.Patch(_mesh, faces.Where(s => _mesh.Nodes.Count > 0 && (Middle(s) - on).Length < radius + 2 * h), (p, n) =>
            {
                double d = (p - on).Length / radius;
                return d < 1 && (l.Faces.Count > 0 || n.Dot(facing) > 0.3) ? 1 - d * d : 0;
            });
            return patch.Spread(f, l.Direction * l.Magnitude, Vec3.Zero, on);
        }

        /// <summary>The point of the triangle a, b, c nearest to <paramref name="p"/> (Ericson).</summary>
        internal static Vec3 Closest(Vec3 p, Vec3 a, Vec3 b, Vec3 c)
        {
            Vec3 ab = b - a, ac = c - a, ap = p - a;
            double d1 = ab.Dot(ap), d2 = ac.Dot(ap);
            if (d1 <= 0 && d2 <= 0) return a;
            var bp = p - b;
            double d3 = ab.Dot(bp), d4 = ac.Dot(bp);
            if (d3 >= 0 && d4 <= d3) return b;
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
            var cp = p - c;
            double d5 = ab.Dot(cp), d6 = ac.Dot(cp);
            if (d6 >= 0 && d5 <= d6) return c;
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            double denom = 1 / (va + vb + vc);
            return a + ab * (vb * denom) + ac * (vc * denom);
        }
    }

    public static partial class PartStudyRunner
    {
        /// <summary>
        /// [fem-yukler] The combinations a study with load cases solves: its own, or with none each case on its own. The part's
        /// weight belongs to <see cref="PartStudy.GravityCase"/>.
        /// </summary>
        public static List<StudyCombination> Combinations(PartStudy study)
        {
            if (study.Combinations.Count > 0) return study.Combinations;
            return study.Cases().Select(c => new StudyCombination { Name = c, Factors = { new StudyCaseFactor { Case = c } } }).ToList();
        }

        /// <summary>The study's loads in a combination, a world load's at one of its moments.</summary>
        private static FemLoadCase Combine(PartStudy study, FemLoadCase loads, StudyCombination combination, int moment)
        {
            var lc = new FemLoadCase { InertiaRelief = study.Free, Gravity = study.Gravity ? new Vec3(0, 0, -9.81) * combination.Of(study.GravityCase) : Vec3.Zero };
            lc.Parts.AddRange(loads.Parts.Select(p => p.Moments.Count > 0 ? p.Moments[Math.Min(moment, p.Moments.Count - 1)] : p));   // as given, for what each put on
            for (int k = 0; k < study.Loads.Count; k++)
                if (combination.Of(study.Loads[k].Case) is double factor && factor != 0) lc.Include(lc.Parts[k], factor);
            return lc;
        }

        /// <summary>
        /// Every combination solved on the one mesh (the stiffness factored once for them all where it pays), the worst first
        /// named: the one with the highest von Mises stress.
        /// </summary>
        private static (int Worst, List<(StudyCombination Combination, FemLoadCase Loads, FemSolution Solution)> All) SolveCases(PartStudy study, ElasticModel model, FemLoadCase loads, CancellationToken cancel)
        {
            var all = new List<(StudyCombination, FemLoadCase, FemSolution)>();
            // without cases every load acts at once; a world load's moments are each solved with them
            var combinations = study.LoadCases ? Combinations(study) : new List<StudyCombination> { new StudyCombination { Factors = study.Cases().Select(c => new StudyCaseFactor { Case = c }).ToList() } };
            var moments = study.Moments;
            int steps = Math.Max(1, moments.Count);
            if (combinations.Count * steps > 2) model.PrepareDirect(study.Free, cancel);
            int worst = 0;
            foreach (var c in combinations)
                for (int m = 0; m < steps; m++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var lc = Combine(study, loads, c, m);
                    string name = steps < 2 ? c.Name : c.Name.Length > 0 ? c.Name + " · " + StudyWorldCase.Moment(moments[m]) : StudyWorldCase.Moment(moments[m]);
                    all.Add((new StudyCombination { Name = name, Factors = c.Factors }, lc, model.Solve(lc, cancel)));
                    if (all[all.Count - 1].Item3.MaxVonMises > all[worst].Item3.MaxVonMises) worst = all.Count - 1;
                }

            return (worst, all);
        }

        private static StudyCaseResult CaseResult(StructuralMaterial mat, WeakPlanes? weak, string name, FemSolution sol) => new StudyCaseResult
        {
            Name = name, VonMises = sol.VonMises, Displacement = sol.Displacement, LifePulsating = Fatigue.LifeMap(mat, sol.Stress, true, weak), LifeReversed = Fatigue.LifeMap(mat, sol.Stress, false, weak),
            Split = sol.Split, Used = sol.Used,
            MaxVonMises = sol.MaxVonMises, P98 = StressJob.P98(sol.VonMises.Select(v => (float)v).ToArray()), MaxDisplacement = sol.MaxDisplacement, MinSafetyFactor = sol.MinSafetyFactor, TotalLoad = sol.TotalLoad,
        };

        /// <summary>[fem-yukler] What each of the study's loads put on the mesh, as totals.</summary>
        private static List<StudyApplied> Applied(PartStudy study, ElasticModel model, FemLoadCase loads)
        {
            var list = new List<StudyApplied>();
            for (int k = 0; k < loads.Parts.Count && k < study.Loads.Count; k++)
            {
                var f = model.Loads(loads.Parts[k], out _, out _, out _);
                Vec3 force = Vec3.Zero, moment = Vec3.Zero;
                int nodes = 0;
                for (int n = 0; n < model.Mesh.Nodes.Count; n++)
                {
                    var v = new Vec3(f[3 * n], f[3 * n + 1], f[3 * n + 2]);
                    if (v.X == 0 && v.Y == 0 && v.Z == 0) continue;
                    force += v;
                    moment += model.Mesh.Nodes[n].Cross(v);
                    nodes++;
                }

                var applied = new StudyApplied { Kind = study.Loads[k].Kind, Force = force, Moment = moment, Nodes = nodes };
                if (study.Loads[k].FromWorld is { } world)
                {
                    var at = world.Used.OrderBy(m => Math.Abs(m.Time - loads.Parts[k].Time)).First();
                    applied.Nodes = loads.Parts[k].NodeLoads.Count;
                    applied.Unbalanced = StudyWorldCase.Unbalanced(at, world.Mass > 0 ? world.Mass : model.Mass, model, force, moment);
                }

                list.Add(applied);
            }

            return list;
        }

        /// <summary>
        /// [fem-yukler] The study's loads as they lie on its mesh: the nodes (m, the part's frame) and the force on each (N, 3 a
        /// node), one load's (<paramref name="load"/>) or all of them together (−1, with the part's own weight).
        /// </summary>
        public static (Vec3[] Nodes, double[] Force) LoadField(PolyMesh part, PartStudy study, int load = -1, CancellationToken cancel = default)
        {
            var (model, loads, mesh) = PrepareWith(part, study, null, study.ElementSize * 0.001, cancel);
            return (mesh.Nodes.ToArray(), model.Loads(load >= 0 ? loads.Parts[load] : loads, out _, out _, out _));
        }
    }
}
