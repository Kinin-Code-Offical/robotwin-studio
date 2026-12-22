using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    public static partial class Csg
    {
        /// <summary>Where a piece of one solid's surface lies on the other solid.</summary>
        private enum Place
        {
            Outside,
            Inside,

            /// <summary>On its surface, facing the same way.</summary>
            OnSame,

            /// <summary>On its surface, facing against it.</summary>
            OnOpposite
        }

        /// <summary>
        /// [kati-hiz] A closed solid's faces in a tree of boxes. A polygon of the other solid is cut by the faces that meet it and by no
        /// other, so its pieces are those the two surfaces have, and one ray says for each on which side it is. The tree of planes
        /// (<see cref="Build"/>) cut each polygon by the planes of faces far away too: on a round body that made slivers no weld joins, and
        /// its time grew with the square of the faces.
        /// </summary>
        private sealed class Solid
        {
            private struct Box
            {
                public Vec3 Lo, Hi;
                public int Next, First, Count;   // a leaf's faces are _order[First .. First + Count); else the children are this + 1 and Next
            }

            private const int Leaf = 4;
            private readonly List<Poly> _polys;
            private readonly double _eps, _room;
            private readonly int _turn;
            private readonly int[] _order;
            private readonly double[] _keys;
            private readonly List<Box> _boxes = new List<Box>();
            private readonly Stack<int> _look = new Stack<int>();
            private readonly List<Poly> _near = new List<Poly>(), _level = new List<Poly>(), _cut = new List<Poly>(), _pieces = new List<Poly>();
            private Node? _planes;

            /// <param name="turn">Other than 0: the same cuts in another order.</param>
            public Solid(List<Poly> polys, double eps, int turn)
            {
                _polys = polys;
                _eps = eps;
                _room = 4 * eps;
                _turn = turn;
                _order = new int[polys.Count];
                _keys = new double[polys.Count];
                for (int i = 0; i < _order.Length; i++) _order[i] = i;
                if (_order.Length > 0) Halve(0, _order.Length);
            }

            private void Halve(int first, int count)
            {
                Vec3 lo = new Vec3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity), hi = -lo, a = lo, b = hi;
                for (int i = first; i < first + count; i++)
                {
                    var p = _polys[_order[i]];
                    foreach (var v in p.V) (lo, hi) = (Least(lo, v), Most(hi, v));
                    (a, b) = (Least(a, p.C), Most(b, p.C));
                }

                int at = _boxes.Count;
                _boxes.Add(new Box { Lo = lo, Hi = hi, First = first, Count = count });
                var d = b - a;
                if (count <= Leaf || !(Math.Max(d.X, Math.Max(d.Y, d.Z)) > 0)) return;
                for (int i = first; i < first + count; i++)
                {
                    var c = _polys[_order[i]].C;
                    _keys[i] = d.X >= d.Y && d.X >= d.Z ? c.X : d.Y >= d.Z ? c.Y : c.Z;
                }

                Array.Sort(_keys, _order, first, count);
                Halve(first, count / 2);
                int next = _boxes.Count;
                Halve(first + count / 2, count - count / 2);
                _boxes[at] = new Box { Lo = lo, Hi = hi, Next = next };
            }

            private static Vec3 Least(Vec3 a, Vec3 b) => new Vec3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
            private static Vec3 Most(Vec3 a, Vec3 b) => new Vec3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

            /// <summary>The parts of the polygons that lie where <paramref name="keep"/> says; one that loses nothing comes back as it was.</summary>
            public List<Poly> Keep(List<Poly> polys, Func<Place, bool> keep)
            {
                var result = new List<Poly>();
                foreach (var p in polys)
                {
                    Meeting(p);
                    // [desen-tek] the faces its pieces can lie on: they were asked of every face that meets it, a plate's of all its bores'
                    _level.Clear();
                    foreach (var q in _near)
                        if (q.P.N.Cross(p.P.N).LengthSquared < 0.25) _level.Add(q);
                    if (_near.Count == 0)
                    {
                        if (keep(PlaceOf(p))) result.Add(p);
                        continue;
                    }

                    Cut(p);
                    int before = result.Count;
                    foreach (var piece in _pieces)
                        if (keep(PlaceOf(piece))) result.Add(piece);
                    if (result.Count - before != _pieces.Count || _pieces.Count == 1) continue;
                    result.RemoveRange(before, _pieces.Count);
                    result.Add(p);
                }

                return result;
            }

            // ------------------------------------------------------------------ which faces meet it

            private void Meeting(Poly p)
            {
                _near.Clear();
                if (_boxes.Count == 0) return;
                Vec3 lo = p.V[0], hi = lo, room = new Vec3(_eps, _eps, _eps);
                foreach (var v in p.V) (lo, hi) = (Least(lo, v), Most(hi, v));
                (lo, hi) = (lo - room, hi + room);
                _look.Clear();
                _look.Push(0);
                while (_look.Count > 0)
                {
                    int at = _look.Pop();
                    var b = _boxes[at];
                    if (b.Lo.X > hi.X || b.Hi.X < lo.X || b.Lo.Y > hi.Y || b.Hi.Y < lo.Y || b.Lo.Z > hi.Z || b.Hi.Z < lo.Z) continue;
                    if (b.Count == 0)
                    {
                        _look.Push(b.Next);
                        _look.Push(at + 1);
                        continue;
                    }

                    for (int i = b.First; i < b.First + b.Count; i++)
                        if (Meet(p, _polys[_order[i]], lo, hi)) _near.Add(_polys[_order[i]]);
                }
            }

            /// <summary>Whether two polygons touch, taken with the cutting's tolerance; one too many does no harm.</summary>
            private bool Meet(Poly p, Poly q, Vec3 lo, Vec3 hi)
            {
                if (q.C.X - q.R > hi.X || q.C.X + q.R < lo.X || q.C.Y - q.R > hi.Y || q.C.Y + q.R < lo.Y || q.C.Z - q.R > hi.Z || q.C.Z + q.R < lo.Z) return false;
                if (Math.Abs(p.P.N.Dot(q.C) - p.P.W) > q.R + _eps || Math.Abs(q.P.N.Dot(p.C) - q.P.W) > p.R + _eps) return false;
                var along = p.P.N.Cross(q.P.N);
                double sine = along.Length;
                if (sine < 1e-3) return Reaches(p.P, q) && Reaches(q.P, p);
                along /= sine;
                if (!Chord(q.P, p, along, out double a0, out double a1) || !Chord(p.P, q, along, out double b0, out double b1)) return false;
                double room = _room / sine;
                return a0 <= b1 + room && b0 <= a1 + room;
            }

            private bool Reaches(Plane plane, Poly p)
            {
                bool over = false, under = false;
                foreach (var v in p.V)
                {
                    double t = plane.N.Dot(v) - plane.W;
                    over |= t >= -_eps;
                    under |= t <= _eps;
                }

                return over && under;
            }

            /// <summary>The stretch of a plane's line across a polygon.</summary>
            private bool Chord(Plane plane, Poly p, Vec3 along, out double from, out double to)
            {
                (from, to) = (double.PositiveInfinity, double.NegativeInfinity);
                var last = p.V[p.V.Length - 1];
                double t0 = plane.N.Dot(last) - plane.W;
                foreach (var v in p.V)
                {
                    double t1 = plane.N.Dot(v) - plane.W;
                    if (Math.Abs(t1) <= _eps)
                    {
                        double s = along.Dot(v);
                        (from, to) = (Math.Min(from, s), Math.Max(to, s));
                    }
                    else if ((t0 > 0) != (t1 > 0))
                    {
                        double s = along.Dot(last + (v - last) * (t0 / (t0 - t1)));
                        (from, to) = (Math.Min(from, s), Math.Max(to, s));
                    }

                    (last, t0) = (v, t1);
                }

                return from <= to;
            }

            // ------------------------------------------------------------------ the cut

            /// <summary>The polygon in the pieces the faces that meet it make of it. A face lying in its plane cuts by its neighbours, which stand on their common edges.</summary>
            private void Cut(Poly p)
            {
                _pieces.Clear();
                _cut.Clear();
                foreach (var q in _near)
                    if (!Lies(q, p.P)) _cut.Add(q);
                var root = Build(_cut, _eps, _turn);
                if (root == null)
                {
                    _pieces.Add(p);
                    return;
                }

                var stack = new Stack<(Node? Node, List<Poly> Polys)>();
                stack.Push((root, new List<Poly> { p }));
                while (stack.Count > 0)
                {
                    var (node, list) = stack.Pop();
                    if (node == null)
                    {
                        _pieces.AddRange(list);
                        continue;
                    }

                    List<Poly> front = new List<Poly>(), back = new List<Poly>();
                    foreach (var piece in list) SplitPoly(node.Plane, piece, front, back, front, back, _eps);
                    if (back.Count > 0) stack.Push((node.Back, back));
                    if (front.Count > 0) stack.Push((node.Front, front));
                }
            }

            private bool Lies(Poly q, Plane plane)
            {
                foreach (var v in q.V)
                    if (Math.Abs(plane.N.Dot(v) - plane.W) > _eps) return false;
                return true;
            }

            // ------------------------------------------------------------------ which side

            /// <summary>Where a piece no face goes through lies: on a face, or by what a line from it meets first.</summary>
            private Place PlaceOf(Poly piece)
            {
                var c = Centroid(piece.V);
                foreach (var q in _level)
                    if (Lies(piece, q.P) && Within(q, c) >= -_eps) return q.P.N.Dot(piece.P.N) > 0 ? Place.OnSame : Place.OnOpposite;
                var leaf = Beside(c);
                for (int k = -leaf.Count; k < 16; k++)
                {
                    // towards the middle of a face beside it, of one that meets the polygon, then of others here and there
                    var aim = k < 0 ? _polys[_order[leaf.First - k - 1]] : k < _near.Count && k < 8 ? _near[k] : _polys[(int)((k * 2654435761L + 12345) % _polys.Count)];
                    if (First(c, Centroid(aim.V) - c) is { } side) return side;
                }

                // lines that only graze it: the tree of all its planes says
                _planes ??= Build(_polys, _eps, _turn);
                for (var node = _planes!; ;)
                {
                    double t = node.Plane.N.Dot(c) - node.Plane.W;
                    bool front = Lies(piece, node.Plane) ? node.Plane.N.Dot(piece.P.N) > 0 : t > 0;
                    if ((front ? node.Front : node.Back) is { } next) node = next;
                    else return front ? Place.Outside : Place.Inside;
                }
            }

            /// <summary>The leaf of the tree a point comes to by the nearer box each time.</summary>
            private Box Beside(Vec3 c)
            {
                int at = 0;
                while (_boxes[at].Count == 0) at = Off(_boxes[at + 1], c) <= Off(_boxes[_boxes[at].Next], c) ? at + 1 : _boxes[at].Next;
                return _boxes[at];

                static double Off(Box b, Vec3 c)
                {
                    double x = Math.Max(0, Math.Max(b.Lo.X - c.X, c.X - b.Hi.X)), y = Math.Max(0, Math.Max(b.Lo.Y - c.Y, c.Y - b.Hi.Y)), z = Math.Max(0, Math.Max(b.Lo.Z - c.Z, c.Z - b.Hi.Z));
                    return x * x + y * y + z * z;
                }
            }

            /// <summary>How far inside a convex face's edges a point of its plane is (negative: outside them).</summary>
            private static double Within(Poly q, Vec3 c)
            {
                double least = double.PositiveInfinity;
                for (int i = 0; i < q.V.Length; i++)
                {
                    var a = q.V[i];
                    var side = q.P.N.Cross(q.V[(i + 1) % q.V.Length] - a);
                    double length = side.Length;
                    if (length > 0) least = Math.Min(least, side.Dot(c - a) / length);
                }

                return least;
            }

            /// <summary>The side of the solid a point is on by the first face a line from it meets; null where the line passes too near an edge to tell.</summary>
            private Place? First(Vec3 c, Vec3 to)
            {
                double length = to.Length;
                if (!(length > _room)) return null;
                to /= length;
                double nearest = double.PositiveInfinity, unsure = double.PositiveInfinity;
                bool leaves = false;
                _look.Clear();
                _look.Push(0);
                while (_look.Count > 0)
                {
                    int at = _look.Pop();
                    var b = _boxes[at];
                    if (!Crosses(b, c, to, Math.Min(nearest, unsure))) continue;
                    if (b.Count == 0)
                    {
                        _look.Push(b.Next);
                        _look.Push(at + 1);
                        continue;
                    }

                    for (int i = b.First; i < b.First + b.Count; i++)
                    {
                        var q = _polys[_order[i]];
                        // the ball round the face, first
                        var off = q.C - c;
                        double by = off.Dot(to);
                        if ((off - to * by).LengthSquared > (q.R + _room) * (q.R + _room) || by < -q.R - _room) continue;
                        double speed = q.P.N.Dot(to), high = q.P.N.Dot(c) - q.P.W;
                        if (Math.Abs(speed) < 1e-4)
                        {
                            if (Math.Abs(high) <= _room + 1e-4 * (Math.Abs(by) + q.R)) unsure = Math.Min(unsure, Math.Max(0, by - q.R));
                            continue;
                        }

                        double s = -high / speed;
                        if (s < -_room / Math.Abs(speed) || s > nearest) continue;
                        double inside = Within(q, c + to * s);
                        if (inside < -_room) continue;
                        if (inside < _room || Math.Abs(high) <= _room) unsure = Math.Min(unsure, Math.Max(0, s));
                        else if (s > 0) (nearest, leaves) = (s, speed > 0);
                    }
                }

                // what is unsure and lies behind the first face does not matter
                return nearest < unsure - _room ? leaves ? Place.Inside : Place.Outside : (Place?)null;
            }

            private bool Crosses(Box b, Vec3 c, Vec3 to, double reach)
            {
                double t0 = 0, t1 = reach + _room;
                return Slab(b.Lo.X - _room, b.Hi.X + _room, c.X, to.X, ref t0, ref t1)
                    && Slab(b.Lo.Y - _room, b.Hi.Y + _room, c.Y, to.Y, ref t0, ref t1)
                    && Slab(b.Lo.Z - _room, b.Hi.Z + _room, c.Z, to.Z, ref t0, ref t1);
            }

            private static bool Slab(double lo, double hi, double c, double to, ref double t0, ref double t1)
            {
                if (Math.Abs(to) < 1e-15) return c >= lo && c <= hi;
                double a = (lo - c) / to, b = (hi - c) / to;
                t0 = Math.Max(t0, Math.Min(a, b));
                t1 = Math.Min(t1, Math.Max(a, b));
                return t0 <= t1;
            }
        }
    }
}
