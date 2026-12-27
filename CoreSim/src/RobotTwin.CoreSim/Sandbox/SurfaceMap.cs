using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[bag-secim] What of a part's surface was taken hold of.</summary>
    public enum SurfaceSpotKind
    {
        /// <summary>A flat face.</summary>
        Face,

        /// <summary>A round wall: a hole's, a boss's, a rounded edge's.</summary>
        Wall,

        /// <summary>A straight edge.</summary>
        Edge,

        /// <summary>A round edge: the mouth of a hole, the rim of a boss.</summary>
        Rim,

        /// <summary>Where edges meet.</summary>
        Corner,

        /// <summary>The middle of a straight edge.</summary>
        Middle,

        /// <summary>The centre of a rim, a wall or a face.</summary>
        Centre
    }

    /// <summary>[bag-secim] What a pick may take.</summary>
    public enum SpotFilter
    {
        /// <summary>A corner or an edge right under the pointer, else the face.</summary>
        Any,
        Face,
        Edge,
        Axis,
        Point
    }

    /// <summary>[bag-secim] A face, a round wall, an edge or a point of a part's surface, in the surface's own frame (metres).</summary>
    public sealed class SurfaceSpot
    {
        public SurfaceSpotKind Kind { get; internal set; }

        /// <summary>A place on it: a face's middle, the axis at a wall's or an edge's middle, a rim's centre, the point itself.</summary>
        public Vec3 At { get; internal set; }

        /// <summary>A face's outward normal; a wall's, an edge's or a rim's axis.</summary>
        public Vec3 Direction { get; internal set; } = Vec3.UnitZ;

        /// <summary>A wall's or a rim's radius (m); 0 for the others.</summary>
        public double Radius { get; internal set; }

        /// <summary>A straight edge's or a wall's length (m); 0 for the others.</summary>
        public double Length { get; internal set; }

        /// <summary>A face's area (m²); 0 for the others.</summary>
        public double Area { get; internal set; }

        /// <summary>An edge's or a rim's corners in their order; a whole rim comes back to its first.</summary>
        public IReadOnlyList<Vec3> Line { get; internal set; } = Array.Empty<Vec3>();

        /// <summary>The triangles of a face or a wall, by their place in <see cref="SurfaceMap.Surface"/>.</summary>
        internal IReadOnlyList<int> Triangles { get; set; } = Array.Empty<int>();

        /// <summary>What a mate takes it as.</summary>
        public MateFeatureKind Feature => Kind switch
        {
            SurfaceSpotKind.Face => MateFeatureKind.Plane,
            SurfaceSpotKind.Wall or SurfaceSpotKind.Edge or SurfaceSpotKind.Rim => MateFeatureKind.Axis,
            _ => MateFeatureKind.Point
        };

        /// <summary>It as a mate's end on an object.</summary>
        public MateFeature Of(string objectId) => MateFeature.In(objectId, Feature, At, Direction);
    }

    /// <summary>
    /// [bag-secim] A part's surface by its faces: which triangles lie on one flat, which flats go round one axis, the edges
    /// between them and the corners where those meet. The mate and measure tools pick from it, the API lists it. Built once
    /// for a mesh.
    /// </summary>
    public sealed class SurfaceMap
    {
        /// <summary>Facets of one round wall turn by no more than this from one to the next (a hexagon's sides, 60°, are flats).</summary>
        private const double Turn = 35 * Math.PI / 180;

        /// <summary>What a wall or a rim must go round by at least to have an axis worth taking.</summary>
        private const double Least = 50 * Math.PI / 180;

        /// <summary>Two flats that meet by less than this are one smooth surface.</summary>
        private const double Smooth = 12 * Math.PI / 180;

        /// <summary>
        /// [delik-kaba] The same for a wall whose corners were moved (a print's mesh made lighter): first short of a chamfer's 45°, which ends the
        /// wall, then over it, for a wall of few facets.
        /// </summary>
        private static readonly double[] RoughTurns = { 40 * Math.PI / 180, 50 * Math.PI / 180 };

        private static readonly double CosTurn = Math.Cos(Turn), CosSmooth = Math.Cos(Smooth);

        private static readonly ConditionalWeakTable<MeshModel, SurfaceMap> Made = new ConditionalWeakTable<MeshModel, SurfaceMap>();

        private readonly MeshModel _m;
        private readonly double _size, _off;
        private readonly Vec3[] _normal;
        private readonly double[] _area;
        private readonly int[] _side;         // of each triangle's three sides: which side of the mesh it is
        private readonly int[] _sideStart;    // the triangles of each side
        private readonly int[] _sideTriangles;
        private readonly int[] _flat;         // the flat a triangle lies on, −1 for a splinter on its own
        private readonly List<int[]> _flats = new List<int[]>();
        private readonly Dictionary<int, Wall?> _walls = new Dictionary<int, Wall?>();
        private readonly Wall?[]?[] _rough = new Wall?[RoughTurns.Length][];        // of each triangle, once its region was looked at
        private readonly bool[]?[] _roughSeen = new bool[RoughTurns.Length][];
        private readonly List<(int A, int B, int[] Flats)> _sharp = new List<(int, int, int[])>();
        private readonly Dictionary<int, List<int>> _sharpAt = new Dictionary<int, List<int>>();
        private readonly Dictionary<int, List<int>> _sharpOf = new Dictionary<int, List<int>>();   // a flat's edges
        private readonly Dictionary<int, SurfaceSpot?> _edges = new Dictionary<int, SurfaceSpot?>();
        private readonly object _gate = new object();

        private sealed class Wall
        {
            public Vec3 Origin, Axis;
            public double Radius, Round, Length;
            public List<int> Triangles = new List<int>();
            public HashSet<int> Flats = new HashSet<int>();
        }

        /// <summary>The map of a mesh, made once and kept as long as the mesh is.</summary>
        public static SurfaceMap Of(MeshModel surface) => Made.GetValue(surface, m => new SurfaceMap(m));

        /// <summary>An object's surface as it is drawn: its own mesh, else its part's model, else its shape; null for one without any.</summary>
        public static SurfaceMap? Of(WorldObject o, Automation.IWorldGeometry geometry, Design.PartLibrary library) => SurfaceOf(o, geometry, library) is { TriangleCount: > 0 } surface ? Of(surface) : null;

        /// <summary>The mesh <see cref="Of(WorldObject, Automation.IWorldGeometry, Design.PartLibrary)"/> reads: the same one each time for the same part.</summary>
        public static MeshModel? SurfaceOf(WorldObject o, Automation.IWorldGeometry geometry, Design.PartLibrary library)
        {
            if (o.Kind == WorldObjectKind.Component || (o.Kind == WorldObjectKind.Body && (ReadyParts.Of(o) != null || DriveParts.Of(o) != null)))
                if (Models3D.WorldModels.Of(o, library) is { Count: 1 } drawn)
                    return Drawn.GetValue(drawn[0].Model, _ => new StrongBox<(double, MeshModel)>((drawn[0].Lift, Mesh(drawn[0])))) is { } kept && kept.Value.Item1 == drawn[0].Lift ? kept.Value.Item2 : Mesh(drawn[0]);
            return Automation.WorldDrawing.SurfaceOf(o, geometry);
        }

        private static readonly ConditionalWeakTable<Models3D.PartModel, StrongBox<(double Lift, MeshModel Mesh)>> Drawn = new ConditionalWeakTable<Models3D.PartModel, StrongBox<(double, MeshModel)>>();

        // a model's solid faces, its horn or shaft as it stands at rest (the light round a lamp is no surface)
        private static MeshModel Mesh(Models3D.StandingModel standing)
        {
            var model = standing.Model;
            var pieces = model.Faces.Select(f => f.Mesh).Concat(model.Lamps.Select(l => l.Mesh)).Concat(model.Moving.SelectMany(m => m.Faces.Select(f => f.Mesh))).ToList();
            foreach (var m in new[] { model.Body, model.Lens, model.Screen })
                if (m != null) pieces.Add(m);
            var mesh = new MeshModel();
            foreach (var piece in pieces)
            {
                int first = mesh.Vertices.Count;
                foreach (var p in piece.Positions) mesh.Vertices.Add(new Vec3(p.X * 1e-3, p.Y * 1e-3, (p.Z + standing.Lift) * 1e-3));
                foreach (int i in piece.Indices) mesh.Indices.Add(first + i);
            }

            return mesh;
        }

        public SurfaceMap(MeshModel surface)
        {
            Vec3 min = new Vec3(0, 0, 0), max = min;
            for (int i = 0; i < surface.Vertices.Count; i++)
            {
                var p = surface.Vertices[i];
                (min, max) = i == 0 ? (p, p) : (new Vec3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z)), new Vec3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z)));
            }

            _size = Math.Max(1e-12, (max - min).Length);
            _off = 3e-6 * _size;
            _m = surface.Weld(1e-6 * _size);
            int n = _m.TriangleCount;
            _normal = new Vec3[n];
            _area = new double[n];
            for (int t = 0; t < n; t++)
            {
                var (a, b, c) = _m.Triangle(t);
                var cross = (b - a).Cross(c - a);
                double twice = cross.Length;
                if (!(twice > 2e-14 * _size * _size)) continue;   // a splinter has no direction
                (_area[t], _normal[t]) = (twice / 2, cross / twice);
            }

            // the sides: the same two corners, whatever triangles share them
            var key = new long[3 * n];
            var at = new int[3 * n];
            for (int i = 0; i < 3 * n; i++)
            {
                int a = _m.Indices[i], b = _m.Indices[i % 3 == 2 ? i - 2 : i + 1];
                (key[i], at[i]) = (a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a, i);
            }

            Array.Sort(key, at);
            _side = new int[3 * n];
            _sideTriangles = new int[3 * n];
            var start = new List<int>();
            for (int i = 0; i < at.Length; i++)
            {
                if (i == 0 || key[i] != key[i - 1]) start.Add(i);
                _side[at[i]] = start.Count - 1;
                _sideTriangles[i] = at[i] / 3;
            }

            start.Add(at.Length);
            _sideStart = start.ToArray();

            _flat = Enumerable.Repeat(-1, n).ToArray();
            var largest = Enumerable.Range(0, n).ToArray();
            Array.Sort(_area.Select(a => -a).ToArray(), largest);
            foreach (int seed in largest)
            {
                if (_flat[seed] >= 0 || !(_area[seed] > 0)) continue;
                int flat = _flats.Count;
                var list = new List<int> { seed };
                _flat[seed] = flat;
                var (nn, on) = (_normal[seed], _m.Vertices[_m.Indices[3 * seed]].Dot(_normal[seed]));
                for (int i = 0; i < list.Count; i++)
                    foreach (int t in Beside(list[i]))
                    {
                        if (_flat[t] >= 0) continue;
                        double dot = _normal[t].Dot(nn);
                        if (dot <= 1 - 1e-6 && !((dot > 0.95 || _area[t] == 0) && Lies(t))) continue;
                        _flat[t] = flat;
                        list.Add(t);
                    }

                _flats.Add(list.ToArray());

                bool Lies(int t) => Math.Abs(_m.Vertices[_m.Indices[3 * t]].Dot(nn) - on) < _off && Math.Abs(_m.Vertices[_m.Indices[3 * t + 1]].Dot(nn) - on) < _off
                    && Math.Abs(_m.Vertices[_m.Indices[3 * t + 2]].Dot(nn) - on) < _off;
            }

            for (int s = 0; s + 1 < _sideStart.Length; s++)
            {
                if (!Sharp(s, out var flats)) continue;
                int t = at[_sideStart[s]], id = _sharp.Count;
                int a = _m.Indices[t], b = _m.Indices[t % 3 == 2 ? t - 2 : t + 1];
                _sharp.Add((a, b, flats));
                Note(_sharpAt, a, id);
                Note(_sharpAt, b, id);
                foreach (int f in flats) Note(_sharpOf, f, id);
            }

            static void Note(Dictionary<int, List<int>> lists, int k, int id)
            {
                if (!lists.TryGetValue(k, out var list)) lists.Add(k, list = new List<int>(4));
                list.Add(id);
            }
        }

        /// <summary>The surface with its doubled corners made one: what the spots' triangles are counted in.</summary>
        public MeshModel Surface => _m;

        /// <summary>The largest measure of the surface (m).</summary>
        public double Size => _size;

        private bool Sharp(int side, out int[] flats)
        {
            int from = _sideStart[side], to = _sideStart[side + 1];
            flats = Array.Empty<int>();
            if (to - from == 1)
            {
                if (_flat[_sideTriangles[from]] < 0) return false;
                flats = new[] { _flat[_sideTriangles[from]] };   // the rim of an open sheet
                return true;
            }

            var list = new List<int>(2);
            double least = 1;
            int first = -1, other = -1;
            for (int i = from; i < to; i++)
            {
                int f = _flat[_sideTriangles[i]];
                if (f < 0) continue;
                if (!list.Contains(f)) list.Add(f);
                for (int j = i + 1; j < to; j++)
                {
                    int g = _flat[_sideTriangles[j]];
                    if (g < 0 || g == f) continue;
                    double dot = _normal[_sideTriangles[i]].Dot(_normal[_sideTriangles[j]]);
                    if (dot < least) (least, first, other) = (dot, f, g);
                }
            }

            if (list.Count < 2 || least > CosSmooth) return false;
            if (least > CosTurn && (Round(first)?.Flats.Contains(other) == true || Round(other)?.Flats.Contains(first) == true)) return false;   // two facets of one coarse wall
            flats = list.ToArray();
            return true;
        }

        private IEnumerable<int> Beside(int t)
        {
            for (int k = 0; k < 3; k++)
            {
                int s = _side[3 * t + k];
                for (int i = _sideStart[s]; i < _sideStart[s + 1]; i++)
                    if (_sideTriangles[i] != t) yield return _sideTriangles[i];
            }
        }

        // ------------------------------------------------------------------ faces and walls

        /// <summary>The face at a place on the surface: the round wall it belongs to, else its flat. With <paramref name="outward"/> only one that looks that way.</summary>
        public SurfaceSpot? FaceAt(Vec3 at, Vec3? outward = null)
        {
            int t = Nearest(at, outward);
            if (t < 0) return null;
            lock (_gate) return Round(_flat[t]) is { } wall ? Spot(wall) : FlatSpot(_flat[t]);
        }

        /// <summary>The round wall at a place on the surface; null where it is flat, a cone, a ball or not there.</summary>
        public SurfaceSpot? WallAt(Vec3 at, Vec3? outward = null)
        {
            int t = Nearest(at, outward);
            if (t < 0) return null;
            lock (_gate) return Round(_flat[t]) is { } wall ? Spot(wall) : null;
        }

        /// <summary>An axis the part has of its own (a gear's, a wheel's: <see cref="WorldMates.AxisOf"/>), as long as the part is along it.</summary>
        public SurfaceSpot Along(Vec3 origin, Vec3 direction)
        {
            direction = direction.Normalized();
            double low = double.MaxValue, high = double.MinValue;
            foreach (var v in _m.Vertices)
            {
                double s = (v - origin).Dot(direction);
                (low, high) = (Math.Min(low, s), Math.Max(high, s));
            }

            return new SurfaceSpot { Kind = SurfaceSpotKind.Wall, At = origin + direction * ((low + high) / 2), Direction = direction, Length = high - low };
        }

        /// <summary>[tolerans-zinciri] The radius (m) of the round wall about an axis, the one nearest its place where a stepped shaft or hole has several; null for none.</summary>
        public double? RadiusAbout(Vec3 at, Vec3 direction)
        {
            direction = direction.Normalized();
            double? radius = null;
            double nearest = double.MaxValue;
            var walls = new List<SurfaceSpot>();
            var seen = new HashSet<Wall>();
            lock (_gate)
                for (int f = 0; f < _flats.Count; f++)
                    if (Round(f) is { } round && seen.Add(round)) walls.Add(Spot(round));
            foreach (var wall in walls)
            {
                if (!(wall.Radius > 0) || Math.Abs(wall.Direction.Dot(direction)) < 1 - 1e-5) continue;
                var off = wall.At - at;
                double along = Math.Abs(off.Dot(direction));
                if ((off - direction * off.Dot(direction)).Length > Math.Max(1e-6, 0.01 * wall.Radius) || along >= nearest - 1e-9) continue;
                (nearest, radius) = (along, wall.Radius);
            }

            return radius;
        }

        /// <summary>The triangle nearest a place, no further than a pick on a screen is off by; −1 for none.</summary>
        private int Nearest(Vec3 at, Vec3? outward)
        {
            int best = -1;
            double nearest = Math.Max(0.002, 0.01 * _size);   // a pick is good to a pixel; a place typed is on the wall
            var way = outward?.Normalized();
            for (int t = 0; t < _area.Length; t++)
            {
                if (_flat[t] < 0 || !(_area[t] > 0)) continue;
                if (Math.Abs((at - _m.Vertices[_m.Indices[3 * t]]).Dot(_normal[t])) >= nearest) continue;
                if (way is { } w && _normal[t].Dot(w) < 0.7) continue;
                var (a, b, c) = _m.Triangle(t);
                double far = Distance(at, a, b, c, _normal[t]);
                if (far >= nearest) continue;
                (nearest, best) = (far, t);
            }

            return best;
        }

        private SurfaceSpot FlatSpot(int flat)
        {
            var triangles = _flats[flat];
            double area = 0;
            var sum = new Vec3(0, 0, 0);
            var from = _m.Vertices[_m.Indices[3 * triangles[0]]];
            foreach (int t in triangles)
            {
                var (a, b, c) = _m.Triangle(t);
                area += _area[t];
                sum += ((a - from) + (b - from) + (c - from)) * (_area[t] / 3);
            }

            return new SurfaceSpot { Kind = SurfaceSpotKind.Face, At = from + sum / area, Direction = Own(_normal[triangles[0]]), Area = area, Triangles = triangles };
        }

        private static SurfaceSpot Spot(Wall w) =>
            new SurfaceSpot { Kind = SurfaceSpotKind.Wall, At = w.Origin, Direction = w.Axis, Radius = w.Radius, Length = w.Length, Triangles = w.Triangles };

        /// <summary>Along one of the part's own axes: exactly.</summary>
        private static Vec3 Own(Vec3 d)
        {
            foreach (var own in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
                if (Math.Abs(d.Dot(own)) > 1 - 1e-8) return own * Math.Sign(d.Dot(own));
            return d;
        }

        private static Vec3 Along(Vec3 axis)
        {
            axis = Own(axis);
            return axis.X + axis.Y + axis.Z < 0 ? -axis : axis;
        }

        /// <summary>The round wall a flat is a facet of; null where it is none's.</summary>
        private Wall? Round(int flat)
        {
            if (_walls.TryGetValue(flat, out var known)) return known;
            // the flat, and the facets that turn off it: each may be the next of a round wall
            var on = _flats[flat];
            var n = _normal[on[0]];
            var tried = new List<Vec3>();
            Wall? best = null;
            double most = Least;
            foreach (int f in on)
                for (int k = 0; k < 3; k++)
                {
                    int s = _side[3 * f + k];
                    for (int i = _sideStart[s]; i < _sideStart[s + 1]; i++)
                    {
                        int next = _sideTriangles[i];
                        if (_flat[next] < 0 || _flat[next] == flat) continue;
                        double cos = _normal[next].Dot(n);
                        if (cos > 1 - 1e-6 || cos < CosTurn) continue;
                        var axis = n.Cross(_normal[next]).Normalized();
                        var side = _m.Vertices[_m.Indices[3 * f + k]] - _m.Vertices[_m.Indices[3 * f + (k + 1) % 3]];
                        if (Math.Abs(side.Normalized().Dot(axis)) < 0.999) continue;   // a cylinder's facets meet along its axis
                        if (tried.Any(a => Math.Abs(a.Dot(axis)) > 0.9999)) continue;
                        tried.Add(axis);
                        if (Go(flat, next, axis) is { } wall && wall.Round > most) (most, best) = (wall.Round, wall);
                    }
                }

            // facets of a rough wall may pass for a piece of a true one: the wall that has more of them is meant
            bool rough = false;
            for (int pass = 0; pass < RoughTurns.Length; pass++)
                if (Rough(on[0], pass) is { } whole && (best == null || whole.Triangles.Count > best.Triangles.Count)) (best, rough) = (whole, true);
            _walls[flat] = best;
            if (best != null)
                foreach (int f in best.Flats)
                    if (rough || !_walls.TryGetValue(f, out var had) || had == null) _walls[f] = best;
            return best;
        }

        /// <summary>
        /// [delik-kaba] The round wall of a mesh made lighter: its facets are triangles that lie askew and its corners are a few hundredths off
        /// the circle, so no two facets start it. The triangles that turn into one another smoothly are taken together: they are a wall when their
        /// normals lie across one axis and their corners go all the way round it at one distance.
        /// </summary>
        private Wall? Rough(int seed, int pass)
        {
            var known = _rough[pass] ??= new Wall?[_area.Length];
            var seen = _roughSeen[pass] ??= new bool[_area.Length];
            if (seen[seed]) return known[seed];
            seen[seed] = true;
            double least = Math.Cos(RoughTurns[pass]);
            var all = new List<int> { seed };
            for (int i = 0; i < all.Count; i++)
                foreach (int t in Beside(all[i]))
                {
                    if (seen[t] || !(_area[t] > 0) || _normal[t].Dot(_normal[all[i]]) < least) continue;
                    seen[t] = true;
                    all.Add(t);
                }

            if (all.Count < 12 || Fit() is not { } wall) return null;
            foreach (int t in all) known[t] = wall;
            return wall;

            Wall? Fit()
            {
                var spread = new Mat3(0, 0, 0, 0, 0, 0, 0, 0, 0);
                double sum = all.Sum(t => _area[t]);
                foreach (int t in all) spread += Mat3.Outer(_normal[t], _normal[t]) * (_area[t] / sum);
                var (values, axes) = spread.SymmetricEigen();
                int low = values.X <= values.Y && values.X <= values.Z ? 0 : values.Y <= values.Z ? 1 : 2;
                double askew = low == 0 ? values.X : low == 1 ? values.Y : values.Z;
                if (askew > 0.03) return null;   // a free surface
                var axis = Along(new Vec3(axes[0, low], axes[1, low], axes[2, low]).Normalized());
                if (Math.Abs(all.Sum(t => _normal[t].Dot(axis) * _area[t]) / sum) > 0.03) return null;   // all off to one side: a cone
                foreach (var own in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
                    if (axis.Dot(own) > 0.9994) axis = own;   // such corners tell the axis to a degree or two: the part's own is meant
                var (u, v) = Square(axis);
                var corners = Corners(all);
                if (Circle(corners.Select(p => (p.Dot(u), p.Dot(v)))) is not { } c) return null;
                var off = corners.Select(p => Math.Sqrt((p.Dot(u) - c.X) * (p.Dot(u) - c.X) + (p.Dot(v) - c.Y) * (p.Dot(v) - c.Y)) / c.R - 1).ToList();
                if (off.Max(Math.Abs) > 0.08 || Math.Sqrt(off.Average(x => x * x)) > 0.03) return null;
                double from = corners.Min(p => p.Dot(axis)), to = corners.Max(p => p.Dot(axis));
                if (askew > Math.Max(0.01, Math.Pow(0.08 * c.R / (to - from), 2))) return null;   // 6° off, taken together; more on a short wide wall, whose corners tilt it more
                var angles = corners.Select(p => Math.Atan2(p.Dot(v) - c.Y, p.Dot(u) - c.X)).OrderBy(a => a).ToList();
                double gap = angles[0] + 2 * Math.PI - angles[angles.Count - 1];
                int apart = gap > 0.1 ? 1 : 0;
                for (int i = 1; i < angles.Count; i++)
                {
                    gap = Math.Max(gap, angles[i] - angles[i - 1]);
                    if (angles[i] - angles[i - 1] > 0.1) apart++;
                }

                // (a finely cut wall has no corners a tenth apart; an octagon has eight, and is no round wall)
                if (gap > RoughTurns[0] || (apart > 0 && apart < 10 && gap > 0.3)) return null;
                return new Wall
                {
                    Origin = u * c.X + v * c.Y + axis * ((from + to) / 2), Axis = axis, Radius = c.R, Length = to - from, Round = 2 * Math.PI, Triangles = all,
                    Flats = new HashSet<int>(all.Select(t => _flat[t]))
                };
            }
        }

        // the wall round an axis that the flat and the facet beside it start: every facet on their circle, then the circle through all their corners
        private Wall? Go(int flat, int next, Vec3 axis)
        {
            var (u, v) = Square(axis);
            var on = _flats[flat];
            var first = Corners(on.Append(next));
            if (Circle(first.Select(p => (p.Dot(u), p.Dot(v)))) is not { } start || Off(first, start) > 0.03 * start.R) return null;
            var seen = new HashSet<int> { next };
            var all = new List<int> { next };
            for (int i = 0; i < all.Count; i++)
                foreach (int t in Beside(all[i]))
                    if (!seen.Contains(t) && _area[t] > 0 && _normal[t].Dot(_normal[all[i]]) >= CosTurn && Math.Abs(_normal[t].Dot(axis)) < 0.01 && Off(Corners(new[] { t }), start) < 0.03 * start.R)
                    {
                        seen.Add(t);
                        all.Add(t);
                    }

            if (!on.All(t => _area[t] == 0 || seen.Contains(t))) return null;

            // their normals are all across the axis: the direction they have the least of
            var spread = new Mat3(0, 0, 0, 0, 0, 0, 0, 0, 0);
            double sum = all.Sum(t => _area[t]);
            foreach (int t in all) spread += Mat3.Outer(_normal[t], _normal[t]) * (_area[t] / sum);
            var (values, axes) = spread.SymmetricEigen();
            int low = values.X <= values.Y && values.X <= values.Z ? 0 : values.Y <= values.Z ? 1 : 2;
            axis = Along(new Vec3(axes[0, low], axes[1, low], axes[2, low]).Normalized());
            (u, v) = Square(axis);
            var corners = Corners(all);
            if (Circle(corners.Select(p => (p.Dot(u), p.Dot(v)))) is not { } circle || Off(corners, circle) > 0.03 * circle.R) return null;
            double from = corners.Min(p => p.Dot(axis)), to = corners.Max(p => p.Dot(axis));
            return new Wall
            {
                Origin = u * circle.X + v * circle.Y + axis * ((from + to) / 2), Axis = axis, Radius = circle.R, Length = to - from, Round = Going(corners, circle), Triangles = all,
                Flats = new HashSet<int>(all.Select(t => _flat[t]))
            };

            double Off(IEnumerable<Vec3> points, (double X, double Y, double R) c) =>
                points.Max(p => Math.Abs(Math.Sqrt((p.Dot(u) - c.X) * (p.Dot(u) - c.X) + (p.Dot(v) - c.Y) * (p.Dot(v) - c.Y)) - c.R));

            // how far round it goes: the whole turn less the widest gap between its corners
            double Going(List<Vec3> points, (double X, double Y, double R) c)
            {
                var angles = points.Select(p => Math.Atan2(p.Dot(v) - c.Y, p.Dot(u) - c.X)).OrderBy(a => a).ToList();
                double gap = angles[0] + 2 * Math.PI - angles[angles.Count - 1];
                for (int i = 1; i < angles.Count; i++) gap = Math.Max(gap, angles[i] - angles[i - 1]);
                return gap <= Turn * 1.01 ? 2 * Math.PI : 2 * Math.PI - gap;
            }
        }

        // ------------------------------------------------------------------ edges and corners

        /// <summary>The straight edge or the rim a sharp side is of; null on a free curve.</summary>
        private SurfaceSpot? EdgeOf(int sharp)
        {
            if (_edges.TryGetValue(sharp, out var known)) return known;
            var (sides, spot) = RimOf(sharp) ?? StraightOf(sharp);
            foreach (int s in sides) _edges[s] = spot;
            _edges[sharp] = spot;
            return spot;
        }

        private (List<int> Sides, SurfaceSpot? Spot) StraightOf(int sharp)
        {
            var sides = new List<int> { sharp };
            var line = new LinkedList<int>(new[] { _sharp[sharp].A, _sharp[sharp].B });
            for (int end = 0; end < 2; end++)
                while (true)
                {
                    int tip = end == 0 ? line.Last!.Value : line.First!.Value, back = end == 0 ? line.First!.Value : line.Last!.Value;
                    var d = (_m.Vertices[tip] - _m.Vertices[back]).Normalized();
                    int next = -1, to = -1;
                    foreach (int s in _sharpAt[tip])
                    {
                        if (sides.Contains(s) || !_sharp[s].Flats.Intersect(_sharp[sharp].Flats).Any()) continue;
                        int far = _sharp[s].A == tip ? _sharp[s].B : _sharp[s].A;
                        var way = _m.Vertices[far] - _m.Vertices[tip];
                        if (way.Normalized().Dot(d) < 0.99 || way.Cross(d).Length > _off) continue;
                        (next, to) = (s, far);
                        break;
                    }

                    if (next < 0) break;
                    sides.Add(next);
                    if (end == 0) line.AddLast(to);
                    else line.AddFirst(to);
                }

            Vec3 a = _m.Vertices[line.First!.Value], b = _m.Vertices[line.Last!.Value];
            if (sides.Count == 1 && Flows(sharp, _sharp[sharp].A) && Flows(sharp, _sharp[sharp].B)) return (sides, null);   // a piece of a free curve
            return (sides, new SurfaceSpot
            {
                Kind = SurfaceSpotKind.Edge, At = (a + b) / 2, Direction = Along((b - a).Normalized()), Length = (b - a).Length, Line = line.Select(i => _m.Vertices[i]).ToList()
            });
        }

        /// <summary>Whether an edge goes on smoothly past one of its ends.</summary>
        private bool Flows(int sharp, int end)
        {
            var (a, b, flats) = _sharp[sharp];
            var d = (_m.Vertices[end] - _m.Vertices[a == end ? b : a]).Normalized();
            foreach (int s in _sharpAt[end])
            {
                if (s == sharp || !_sharp[s].Flats.Intersect(flats).Any()) continue;
                var way = (_m.Vertices[_sharp[s].A == end ? _sharp[s].B : _sharp[s].A] - _m.Vertices[end]).Normalized();
                if (way.Dot(d) > CosTurn) return true;
            }

            return false;
        }

        private (List<int> Sides, SurfaceSpot? Spot)? RimOf(int sharp)
        {
            (List<int>, SurfaceSpot?)? best = null;
            double most = Least;
            foreach (int flat in _sharp[sharp].Flats)
                for (int end = 0; end < 2; end++)
                {
                    int tip = end == 0 ? _sharp[sharp].B : _sharp[sharp].A, back = end == 0 ? _sharp[sharp].A : _sharp[sharp].B;
                    if (Next(flat, sharp, tip, back) is not { } second) continue;
                    var (p0, p1, p2) = (_m.Vertices[back], _m.Vertices[tip], _m.Vertices[second.To]);
                    var n = (p1 - p0).Cross(p2 - p1);
                    if (!(n.Length > 1e-9 * (p1 - p0).Length * (p2 - p1).Length)) continue;
                    n = n.Normalized();
                    var (u, v) = Square(n);
                    if (Circle(new[] { p0, p1, p2 }.Select(p => (p.Dot(u), p.Dot(v)))) is not { } c) continue;
                    var centre = u * c.X + v * c.Y + n * p0.Dot(n);
                    var sides = new List<int> { sharp, second.Side };
                    var line = new LinkedList<int>(new[] { back, tip, second.To });
                    bool whole = false;
                    for (int way = 0; way < 2 && !whole; way++)
                        while (true)
                        {
                            int last = way == 0 ? line.Last!.Value : line.First!.Value, before = way == 0 ? line.Last!.Previous!.Value : line.First!.Next!.Value;
                            if (Next(flat, way == 0 ? sides[sides.Count - 1] : sharp, last, before, sides) is not { } on) break;
                            var p = _m.Vertices[on.To];
                            if (Math.Abs((p - centre).Dot(n)) > 2 * _off || Math.Abs((p - centre).Length - c.R) > 1e-3 * c.R + _off) break;
                            sides.Add(on.Side);
                            if (way == 0) line.AddLast(on.To);
                            else line.AddFirst(on.To);
                            if (line.First!.Value != line.Last!.Value) continue;
                            whole = true;
                            break;
                        }

                    if (sides.Count < 3) continue;
                    var corners = line.Select(i => _m.Vertices[i]).ToList();
                    if (Circle(corners.Select(p => (p.Dot(u), p.Dot(v)))) is not { } fit) continue;
                    double round = whole ? 2 * Math.PI : 0;
                    centre = u * fit.X + v * fit.Y + n * (corners.Sum(p => p.Dot(n)) / corners.Count);
                    for (int i = 1; i < corners.Count && !whole; i++) round += 2 * Math.Asin(Math.Min(1, (corners[i] - corners[i - 1]).Length / (2 * fit.R)));
                    if (round <= most) continue;
                    most = round;
                    best = (sides, new SurfaceSpot { Kind = SurfaceSpotKind.Rim, At = centre, Direction = Along(n), Radius = fit.R, Line = corners });
                }

            return best;
        }

        /// <summary>The edge of a flat that goes on from another's end, turning no more than a round wall's facets do.</summary>
        private (int Side, int To)? Next(int flat, int from, int tip, int back, List<int>? past = null)
        {
            var d = (_m.Vertices[tip] - _m.Vertices[back]).Normalized();
            (int, int)? best = null;
            double most = CosTurn;
            foreach (int s in _sharpAt[tip])
            {
                if (s == from || past?.Contains(s) == true || !_sharp[s].Flats.Contains(flat)) continue;
                int far = _sharp[s].A == tip ? _sharp[s].B : _sharp[s].A;
                double dot = (_m.Vertices[far] - _m.Vertices[tip]).Normalized().Dot(d);
                if (dot < most) continue;
                (most, best) = (dot, (s, far));
            }

            return best;
        }

        /// <summary>Whether edges meet at a corner of the mesh rather than go on through it.</summary>
        private bool IsCorner(int vertex)
        {
            if (!_sharpAt.TryGetValue(vertex, out var at) || at.Count < 2) return false;
            if (at.Count > 2) return true;
            Vec3 Way(int s) => (_m.Vertices[_sharp[s].A == vertex ? _sharp[s].B : _sharp[s].A] - _m.Vertices[vertex]).Normalized();
            return -Way(at[0]).Dot(Way(at[1])) < CosTurn;
        }

        // ------------------------------------------------------------------ picking

        /// <summary>
        /// What a ray takes hold of where it meets the surface. An edge or a corner is under the pointer when it passes within
        /// <paramref name="reach"/> of the ray (a few pixels at that depth) and is not behind the surface; a filter for edges, axes or
        /// points takes the nearest one of the face that is met, however far it is.
        /// </summary>
        public SurfaceSpot? Pick(SpotFilter filter, Vec3 from, Vec3 way, Vec3 at, Vec3 outward, double reach)
        {
            int t = Nearest(at, outward);
            if (t < 0) t = Nearest(at, null);
            return t < 0 ? null : Pick(filter, from, way, t, reach);
        }

        /// <summary>What a ray takes hold of on the triangle it meets (<see cref="Hits"/>).</summary>
        public SurfaceSpot? Pick(SpotFilter filter, Vec3 from, Vec3 way, int triangle, double reach)
        {
            way = way.Normalized();
            int t = triangle;
            if (_flat[t] < 0) return null;
            double across = way.Dot(_normal[t]);
            var at = Math.Abs(across) > 1e-9 ? from + way * ((_m.Vertices[_m.Indices[3 * t]] - from).Dot(_normal[t]) / across) : _m.Vertices[_m.Indices[3 * t]];
            lock (_gate)
            {
                var wall = Round(_flat[t]);
                var face = wall != null ? Spot(wall) : FlatSpot(_flat[t]);
                if (filter == SpotFilter.Face || (filter == SpotFilter.Axis && wall != null)) return face;
                var mine = wall != null ? wall.Flats.SelectMany(EdgesOf).Distinct().ToList() : EdgesOf(_flat[t]);
                double depth = (at - from).Dot(way);
                if (filter == SpotFilter.Point) return Point(mine, face, way, from);
                if (filter != SpotFilter.Any) return NearestEdge(mine, double.PositiveInfinity) ?? (filter == SpotFilter.Axis ? null : NearestEdge(Enumerable.Range(0, _sharp.Count), double.PositiveInfinity));

                int corner = -1;
                double near = 0.75 * reach;
                foreach (int v in _sharpAt.Keys)
                {
                    var p = _m.Vertices[v];
                    double off = OffRay(p) + 0.3 * Math.Max(0, (p - from).Dot(way) - depth);
                    if (off >= near || !IsCorner(v)) continue;
                    (near, corner) = (off, v);
                }

                if (corner >= 0) return new SurfaceSpot { Kind = SurfaceSpotKind.Corner, At = _m.Vertices[corner] };
                return NearestEdge(Enumerable.Range(0, _sharp.Count), reach) ?? face;

                double OffRay(Vec3 p) => (p - from).Cross(way).Length;

                SurfaceSpot? NearestEdge(IEnumerable<int> among, double within)
                {
                    var found = new List<(double Off, int Side)>();
                    foreach (int s in among)
                    {
                        double off = Pass(_m.Vertices[_sharp[s].A], _m.Vertices[_sharp[s].B], out double along);
                        off += 0.3 * Math.Max(0, along - depth);
                        if (off < within) found.Add((off, s));
                    }

                    found.Sort();
                    foreach (var (_, s) in found.Take(12))
                        if (EdgeOf(s) is { } edge) return edge;
                    return null;
                }

                // how near a piece of an edge comes to the ray, and how far along the ray
                double Pass(Vec3 a, Vec3 b, out double along)
                {
                    Vec3 pa = a - from - way * (a - from).Dot(way), pb = b - from - way * (b - from).Dot(way), d = pb - pa;
                    double u = d.Dot(d) > 1e-24 ? Math.Max(0, Math.Min(1, -pa.Dot(d) / d.Dot(d))) : 0;
                    along = (a + (b - a) * u - from).Dot(way);
                    return (pa + d * u).Length;
                }
            }
        }

        /// <summary>Where a ray goes through the surface, the nearest first: how far along it, and the triangle.</summary>
        public List<(double Far, int Triangle)> Hits(Vec3 from, Vec3 way)
        {
            way = way.Normalized();
            var list = new List<(double, int)>();
            for (int t = 0; t < _area.Length; t++)
            {
                if (_flat[t] < 0 || !(_area[t] > 0)) continue;
                double across = way.Dot(_normal[t]);
                if (Math.Abs(across) < 1e-9) continue;
                var a = _m.Vertices[_m.Indices[3 * t]];
                double far = (a - from).Dot(_normal[t]) / across;
                if (far <= 0) continue;
                var p = from + way * far;
                Vec3 b = _m.Vertices[_m.Indices[3 * t + 1]], c = _m.Vertices[_m.Indices[3 * t + 2]], n = _normal[t];
                double least = -1e-9 * _size * _size;
                if ((b - a).Cross(p - a).Dot(n) < least || (c - b).Cross(p - b).Dot(n) < least || (a - c).Cross(p - c).Dot(n) < least) continue;
                list.Add((far, t));
            }

            list.Sort();
            return list;
        }

        private List<int> EdgesOf(int flat) => _sharpOf.TryGetValue(flat, out var list) ? list : new List<int>();

        /// <summary>The point of a face nearest a ray: its corners, its edges' middles, its rims' centres, its own middle.</summary>
        private SurfaceSpot Point(List<int> edges, SurfaceSpot face, Vec3 way, Vec3 from)
        {
            var best = new SurfaceSpot { Kind = SurfaceSpotKind.Centre, At = face.At };
            double near = Off(face.At);
            foreach (int s in edges)
            {
                if (IsCorner(_sharp[s].A)) Try(SurfaceSpotKind.Corner, _m.Vertices[_sharp[s].A]);
                if (IsCorner(_sharp[s].B)) Try(SurfaceSpotKind.Corner, _m.Vertices[_sharp[s].B]);
                if (EdgeOf(s) is { } edge) Try(edge.Kind == SurfaceSpotKind.Rim ? SurfaceSpotKind.Centre : SurfaceSpotKind.Middle, edge.At);
            }

            return best;

            double Off(Vec3 p) => (p - from).Cross(way).Length;

            void Try(SurfaceSpotKind kind, Vec3 p)
            {
                double off = Off(p);
                if (off >= near) return;
                (near, best) = (off, new SurfaceSpot { Kind = kind, At = p });
            }
        }

        // ------------------------------------------------------------------ the whole list, and what a spot is drawn with

        /// <summary>Every flat face and round wall, the largest first; facets smaller than <paramref name="least"/> (m²) left out.</summary>
        public List<SurfaceSpot> Faces(double least = 0)
        {
            var list = new List<(double Area, SurfaceSpot Spot)>();
            var seen = new HashSet<Wall>();
            lock (_gate)
                for (int f = 0; f < _flats.Count; f++)
                {
                    if (Round(f) is { } wall)
                    {
                        if (seen.Add(wall)) list.Add((wall.Triangles.Sum(t => _area[t]), Spot(wall)));
                        continue;
                    }

                    var flat = FlatSpot(f);
                    list.Add((flat.Area, flat));
                }

            return list.Where(x => x.Area >= least).OrderByDescending(x => x.Area).Select(x => x.Spot).ToList();
        }

        /// <summary>Every straight edge and rim.</summary>
        public List<SurfaceSpot> Edges()
        {
            var list = new List<SurfaceSpot>();
            var seen = new HashSet<SurfaceSpot>();
            lock (_gate)
                for (int s = 0; s < _sharp.Count; s++)
                    if (EdgeOf(s) is { } edge && seen.Add(edge)) list.Add(edge);
            return list;
        }

        /// <summary>Every corner where edges meet.</summary>
        public List<SurfaceSpot> Corners() =>
            _sharpAt.Keys.Where(IsCorner).Select(v => new SurfaceSpot { Kind = SurfaceSpotKind.Corner, At = _m.Vertices[v] }).ToList();

        /// <summary>A face's or a wall's triangles as corners, three by three.</summary>
        public Vec3[] Fill(SurfaceSpot spot)
        {
            var list = new Vec3[3 * spot.Triangles.Count];
            for (int i = 0; i < spot.Triangles.Count; i++) (list[3 * i], list[3 * i + 1], list[3 * i + 2]) = _m.Triangle(spot.Triangles[i]);
            return list;
        }

        /// <summary>A face's or a wall's outline, or an edge itself, as pieces: two ends each.</summary>
        public Vec3[] Outline(SurfaceSpot spot)
        {
            var list = new List<Vec3>();
            for (int i = 1; i < spot.Line.Count; i++)
            {
                list.Add(spot.Line[i - 1]);
                list.Add(spot.Line[i]);
            }

            var mine = new HashSet<int>(spot.Triangles);
            foreach (int t in spot.Triangles)
                for (int k = 0; k < 3; k++)
                {
                    int s = _side[3 * t + k];
                    bool inside = false;
                    for (int i = _sideStart[s]; i < _sideStart[s + 1] && !inside; i++) inside = _sideTriangles[i] != t && mine.Contains(_sideTriangles[i]);
                    if (inside) continue;
                    list.Add(_m.Vertices[_m.Indices[3 * t + k]]);
                    list.Add(_m.Vertices[_m.Indices[3 * t + (k + 1) % 3]]);
                }

            return list.ToArray();
        }

        // ------------------------------------------------------------------ geometry

        private static (Vec3 U, Vec3 V) Square(Vec3 axis)
        {
            var u = (Math.Abs(axis.X) < 0.6 ? Vec3.UnitX : Vec3.UnitY).Cross(axis).Normalized();
            return (u, axis.Cross(u));
        }

        private List<Vec3> Corners(IEnumerable<int> triangles) =>
            triangles.SelectMany(t => new[] { _m.Indices[3 * t], _m.Indices[3 * t + 1], _m.Indices[3 * t + 2] }).Distinct().Select(i => _m.Vertices[i]).ToList();

        /// <summary>The circle nearest a set of points (x² + y² = a·x + b·y + c, least squares about their middle).</summary>
        private static (double X, double Y, double R)? Circle(IEnumerable<(double X, double Y)> points)
        {
            var p = points.ToList();
            double mx = p.Average(q => q.X), my = p.Average(q => q.Y);
            double xx = 0, xy = 0, yy = 0, xr = 0, yr = 0, rr = 0;
            foreach (var (px, py) in p)
            {
                double x = px - mx, y = py - my, r = x * x + y * y;
                xx += x * x;
                xy += x * y;
                yy += y * y;
                xr += x * r;
                yr += y * r;
                rr += r;
            }

            double det = xx * yy - xy * xy;
            if (!(det > 1e-9 * (xx + yy) * (xx + yy))) return null;   // in line
            double a = (xr * yy - yr * xy) / det / 2, b = (yr * xx - xr * xy) / det / 2;
            return (mx + a, my + b, Math.Sqrt(a * a + b * b + rr / p.Count));
        }

        private static double Distance(Vec3 p, Vec3 a, Vec3 b, Vec3 c, Vec3 n)
        {
            double above = (p - a).Dot(n);
            var q = p - n * above;
            if ((b - a).Cross(q - a).Dot(n) >= 0 && (c - b).Cross(q - b).Dot(n) >= 0 && (a - c).Cross(q - c).Dot(n) >= 0) return Math.Abs(above);
            return Math.Min(Line(a, b), Math.Min(Line(b, c), Line(c, a)));

            double Line(Vec3 s, Vec3 e)
            {
                var d = e - s;
                double u = Math.Max(0, Math.Min(1, (p - s).Dot(d) / d.Dot(d)));
                return (p - s - d * u).Length;
            }
        }
    }
}
