using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Geometry
{
    /// <summary>
    /// Closed triangle mesh (frame offset subtracted): the distance by BVH, inside by the nearest face's normal; where the
    /// nearest place is an edge or a corner, whose faces may each say otherwise, by the first face a ray towards it meets. [ic-ice] Where
    /// bodies drawn into one model run through each other, by how many times the mesh goes round the place (MeshSolid.Sides.cs).
    /// </summary>
    public sealed partial class MeshSolid : Solid
    {
        private readonly MeshBvh _bvh;
        private readonly MeshModel _mesh;
        private readonly Vec3 _offset;
        private readonly Aabb _bounds;
        private readonly Vec3[] _normals;
        private readonly double[] _areas;
        private readonly bool _closed, _shared;
        private List<(int Axis, double At, double Area)>? _flats;

        public MeshSolid(MeshModel mesh, Vec3 offset)
        {
            var topology = mesh.AnalyzeTopology();
            _closed = topology.Encloses;
            _shared = _closed && topology.NonManifoldEdges > 0;
            if (_closed && InsideOut(mesh)) mesh = Turned(mesh);
            _bvh = new MeshBvh(mesh);
            _mesh = mesh;
            _offset = offset;
            _bounds = new Aabb(_bvh.Bounds.Min - offset, _bvh.Bounds.Max - offset);
            _normals = new Vec3[mesh.TriangleCount];
            _areas = new double[mesh.TriangleCount];
            for (int t = 0; t < _normals.Length; t++)
            {
                var (a, b, c) = mesh.Triangle(t);
                var n = (b - a).Cross(c - a);
                _areas[t] = n.Length / 2;
                _normals[t] = _areas[t] > 0 ? n / (2 * _areas[t]) : Vec3.Zero;
            }

            _silent = new Lazy<bool[]?>(FindSilent);
        }

        /// <summary>[ters-yuz] A closed model whose faces all look in, as some files have it: read as it came, all the room round it was the part and none of it was meshed.</summary>
        private static bool InsideOut(MeshModel mesh)
        {
            double six = 0;
            var from = mesh.Vertices[mesh.Indices[0]];
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                var (a, b, c) = mesh.Triangle(t);
                six += (a - from).Dot((b - from).Cross(c - from));
            }

            return six < 0;
        }

        private static MeshModel Turned(MeshModel mesh)
        {
            var turned = new MeshModel();
            turned.Vertices.AddRange(mesh.Vertices);
            for (int t = 0; t < mesh.TriangleCount; t++) turned.AddTriangle(mesh.Indices[3 * t], mesh.Indices[3 * t + 2], mesh.Indices[3 * t + 1]);
            return turned;
        }

        public override Aabb Bounds => _bounds;

        /// <summary>[tabaka-ag] Its triangles as they came, and how far its frame lies from theirs (a point p of it is p + <see cref="Offset"/> in them).</summary>
        internal MeshModel Model => _mesh;

        internal Vec3 Offset => _offset;

        public override bool SameAs(Solid other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (!(other is MeshSolid o) || o._mesh.Vertices.Count != _mesh.Vertices.Count || o._mesh.Indices.Count != _mesh.Indices.Count) return false;
            for (int i = 0; i < _mesh.Indices.Count; i++)
                if (_mesh.Indices[i] != o._mesh.Indices[i]) return false;
            for (int i = 0; i < _mesh.Vertices.Count; i++)
                if (!SamePoint(_mesh.Vertices[i] - _offset, o._mesh.Vertices[i] - o._offset)) return false;
            return true;
        }

        internal override bool SidesHold => _closed;

        public override double Distance(Vec3 p)
        {
            var q = p + _offset;
            double reach = (_bounds.Size.Length + 1e-3) * 2;
            if (!_bvh.ClosestPoint(q, reach, out var c, out var fn, out double dist, out int face)) return reach;
            var silent = _silent.Value;
            if (silent != null && silent[face] && dist > 0 && Winding(q) is { } round) return round != 0 ? -dist : dist;
            var d = q - c;
            double off = fn.Dot(d);
            bool inside = off < 0;
            if (_closed && Math.Abs(off) < 0.9999 * dist && dist > 0)
            {
                // [isaret-kenar] on an edge's line, or round a sharp one, the nearest face alone does not tell the side: the plane of a
                // notch's floor carried on into the part read as outside there
                if (!_bvh.Raycast(q, -d + new Vec3(0.013, -0.007, 0.011) * dist, reach, out var hit)) inside = false;
                else if (silent != null && silent[hit.Triangle] && Winding(q) is { } times) inside = times != 0;
                else
                {
                    double facing = _normals[hit.Triangle].Dot(hit.Point - q);
                    if (Math.Abs(facing) > 1e-6 * hit.Distance) inside = facing > 0;
                }
            }

            return inside ? -dist : dist;
        }

        public override IReadOnlyList<(int Axis, double At, double Area)> Flats
        {
            get
            {
                if (_flats != null) return _flats;
                var list = new List<(int Axis, double At, double Area)>();
                double near = 1e-6 * _bounds.Size.Length;
                for (int axis = 0; axis < 3; axis++)
                {
                    var on = new List<(double At, double Area)>();
                    for (int t = 0; t < _normals.Length; t++)
                        if (Math.Abs(Of(_normals[t], axis)) > 0.999999) on.Add((Of(_mesh.Triangle(t).Item1 - _offset, axis), _areas[t]));
                    foreach (var (at, area) in on.OrderBy(x => x.At))
                    {
                        int last = list.Count - 1;
                        if (last >= 0 && list[last].Axis == axis && at - list[last].At < near) list[last] = (axis, list[last].At, list[last].Area + area);
                        else list.Add((axis, at, area));
                    }
                }

                return _flats = list;
            }
        }

        private static double Of(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        /// <summary>
        /// [donel-ag] Whether its faces are those of a part turned about the axis through <paramref name="on"/> along <paramref name="axis"/>: each looks
        /// out from the axis or along it, none round it by more than <paramref name="askew"/> (the sine), but for slivers (a hundred-thousandth of it).
        /// </summary>
        internal bool FacesTurned(Vec3 on, Vec3 axis, double askew)
        {
            double total = 0, aside = 0;
            for (int t = 0; t < _normals.Length; t++)
            {
                var (a, b, c) = _mesh.Triangle(t);
                var p = (a + b + c) / 3 - _offset - on;
                var radial = p - axis * p.Dot(axis);
                total += _areas[t];
                if (radial.Length < 1e-9) continue;
                if (Math.Abs(_normals[t].Dot(axis.Cross(radial).Normalized())) > askew) aside += _areas[t];
            }

            return aside <= 1e-5 * total;
        }

        /// <summary>[ag-cerceve] The share of what lies askew that must come square before the grid is turned to the part (a round wall's few facets do not).</summary>
        private const double WorthTurning = 0.3;

        public override (Solid Solid, Mat3 Turn)? Aligned()
        {
            double total = _areas.Sum();
            if (!(total > 0)) return null;
            double Square(Mat3 turn)
            {
                // a face square to an axis whole, one along an axis (a round wall's) by half
                double s = 0;
                for (int t = 0; t < _normals.Length; t++)
                {
                    var n = turn * _normals[t];
                    double x = Math.Abs(n.X), y = Math.Abs(n.Y), z = Math.Abs(n.Z);
                    if (Math.Max(x, Math.Max(y, z)) > 0.999999) s += _areas[t];
                    else if (Math.Min(x, Math.Min(y, z)) < 1e-3) s += _areas[t] / 2;
                }

                return s / total;
            }

            double now = Square(Mat3.Identity);
            if (now > 0.999) return null;

            // the ways its faces look, each with the area that looks so (a face and the one opposite together), the larger first
            var ways = new Dictionary<(int, int, int), (Vec3 Sum, double Area)>();
            for (int t = 0; t < _normals.Length; t++)
            {
                var n = _normals[t];
                if (n.X < -1e-3 || Math.Abs(n.X) <= 1e-3 && (n.Y < -1e-3 || Math.Abs(n.Y) <= 1e-3 && n.Z < 0)) n = -n;
                var key = ((int)Math.Round(n.X * 500), (int)Math.Round(n.Y * 500), (int)Math.Round(n.Z * 500));
                ways[key] = ways.TryGetValue(key, out var w) ? (w.Sum + n * _areas[t], w.Area + _areas[t]) : (n * _areas[t], _areas[t]);
            }

            var order = ways.Values.OrderByDescending(w => w.Area).Select(w => w.Sum.Normalized()).ToList();
            var first = order[0];
            var second = order.FirstOrDefault(v => Math.Abs(v.Dot(first)) < 1e-3);
            if (second.LengthSquared < 0.5)
            {
                // nothing flat across it (a turned part): the axis nearest to lying across
                second = new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }.OrderBy(a => Math.Abs(a.Dot(first))).First();
            }

            second = (second - first * first.Dot(second)).Normalized();
            var own = new List<Vec3> { first, second, first.Cross(second) };

            // each of them onto the axis it lies nearest, so a part a little askew is turned a little
            var rows = new Vec3[3];
            var free = new List<int> { 0, 1, 2 };
            foreach (var v in own)
            {
                int axis = free.OrderByDescending(a => Math.Abs(Of(v, a))).First();
                free.Remove(axis);
                rows[axis] = Of(v, axis) < 0 ? -v : v;
            }

            if (rows[0].Cross(rows[1]).Dot(rows[2]) < 0)
            {
                // the one that says least about its way looks the other way
                int weakest = Enumerable.Range(0, 3).OrderBy(a => Math.Abs(Of(rows[a], a))).First();
                rows[weakest] = -rows[weakest];
            }

            var to = new Mat3(rows[0].X, rows[0].Y, rows[0].Z, rows[1].X, rows[1].Y, rows[1].Z, rows[2].X, rows[2].Y, rows[2].Z);
            if (Square(to) < now + Math.Max(0.002, WorthTurning * (1 - now))) return null;
            var mesh = new MeshModel();
            foreach (var v in _mesh.Vertices) mesh.Vertices.Add(to * (v - _offset));
            for (int t = 0; t < _mesh.TriangleCount; t++) mesh.AddTriangle(_mesh.Indices[3 * t], _mesh.Indices[3 * t + 1], _mesh.Indices[3 * t + 2]);
            return (new MeshSolid(mesh, Vec3.Zero), to);
        }
    }
}
