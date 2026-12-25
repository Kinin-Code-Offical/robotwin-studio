using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-temas] What a cloth may touch soon, gathered once and gone through at each pass of its solve: a sheet goes a hair's breadth in a substep, and looking
    /// everywhere again took as long as solving it. The triangles near a body are kept from one substep to the next too, until something has gone further than they were gathered
    /// for. What is touched is worked out from the particles' places each time, in the particles' own order: when a list was
    /// made changes nothing.
    /// </summary>
    public sealed partial class ClothSheet
    {
        private readonly List<(int A, int B)> _pairs = new List<(int, int)>();   // its own particles, two that may meet
        private (int A, int B, int C, int By)[] _plates = new (int, int, int, int)[64];   // its triangles, each by a body (its place in _near)
        private int _plateCount;
        private readonly List<(SceneBody Body, CollisionShape? Shape, CollisionShape[]? Pieces, Vec3 X, Quat Q)> _gatheredBy = new List<(SceneBody, CollisionShape?, CollisionShape[]?, Vec3, Quat)>();   // the bodies, and where they were then
        private Vec3[] _local = Array.Empty<Vec3>();   // the particles in each near body's own frame
        private (SceneBody? Body, Vec3 Face)[] _on = Array.Empty<(SceneBody?, Vec3)>();   // the body, nowhere hollow, that each particle is on, and which way its face looks
        private Vec3[] _pairedAt = Array.Empty<Vec3>(), _gatheredAt = Array.Empty<Vec3>();
        private double _astray;   // how far a particle and a body may go between them before the triangles are gathered again
        private const double Ahead = 6;   // the substeps' ways they are gathered for

        /// <summary>The triangles near a body, from where the substep starts.</summary>
        private void Gather(double h)
        {
            if (_on.Length != _p.Length) (_on, _gatheredAt, _bears, _between) = (new (SceneBody?, Vec3)[_p.Length], new Vec3[_p.Length], new double[_p.Length], new byte[_p.Length]);
            if (_near.Count == 0)
            {
                _plateCount = 0;
                _gatheredBy.Clear();
                return;
            }

            double far = 0;
            for (int k = 0; k < _p.Length; k++)
                if (!_pinned[k]) far = Math.Max(far, (_y[k] - _p[k]).LengthSquared);
            double way = CollisionRadius + Math.Sqrt(far);
            if (way <= _astray && !Strayed()) return;
            _astray = Math.Max(way, Math.Min(Ahead * way, 0.1 * Math.Min(Dx, Dy)));
            GatherPlates();
        }

        private static bool Hollow(SceneBody b, CollisionShape s) =>
            b.Pieces is { Length: > 0 } || s.Kind is not (ShapeKind.Sphere or ShapeKind.Cylinder or ShapeKind.Box or ShapeKind.ConvexHull);

        private bool Strayed()
        {
            if (_near.Count == 0) return false;
            if (_near.Count != _gatheredBy.Count) return true;
            double far = 0, gone = 0;
            for (int i = 0; i < _near.Count; i++)
            {
                var b = _near[i];
                var (body, shape, pieces, x, q) = _gatheredBy[i];
                if (b != body || b.WireShape != shape || b.Pieces != pieces) return true;
                if (b.Position.Equals(x) && b.Orientation.Equals(q)) continue;
                var turn = q.Conjugate * b.Orientation;
                gone = Math.Max(gone, (b.Position - x).Length + 2 * Math.Sqrt(turn.X * turn.X + turn.Y * turn.Y + turn.Z * turn.Z) * shape!.BoundingRadius);
            }

            for (int k = 0; k < _p.Length; k++) far = Math.Max(far, (_p[k] - _gatheredAt[k]).LengthSquared);
            return !(gone + Math.Sqrt(far) <= _astray);
        }

        /// <summary>
        /// [h-kumas-masa] Its triangles as plates of its collision radius: particles resting on a table's top and hanging down its side have a triangle between them that
        /// cuts the table's edge (a 29 mm grid over a square edge cut 12 mm into it, the top showing through the cloth). A triangle pinned to a body does not touch that body.
        /// </summary>
        private void GatherPlates()
        {
            Array.Copy(_p, _gatheredAt, _p.Length);
            _plateCount = 0;
            _gatheredBy.Clear();
            foreach (var b in _near) _gatheredBy.Add((b, b.WireShape, b.Pieces, b.Position, b.Orientation));
            for (int i = 0; i + 1 < Nx; i++)
                for (int j = 0; j + 1 < Ny; j++)
                {
                    GatherPlate(Index(i, j), Index(i + 1, j), Index(i + 1, j + 1));
                    GatherPlate(Index(i, j), Index(i + 1, j + 1), Index(i, j + 1));
                }
        }

        private void GatherPlate(int a, int b, int c)
        {
            if (_pinned[a] && _pinned[b] && _pinned[c]) return;
            var mid = (_p[a] + _p[b] + _p[c]) / 3;
            double reach = Math.Sqrt(Math.Max((_p[a] - mid).LengthSquared, Math.Max((_p[b] - mid).LengthSquared, (_p[c] - mid).LengthSquared))) + CollisionRadius + 3 * _astray;
            for (int by = 0; by < _near.Count; by++)
            {
                var body = _near[by];
                if ((_pinned[a] && _pinBody[a] == body) || (_pinned[b] && _pinBody[b] == body) || (_pinned[c] && _pinBody[c] == body)) continue;
                var shape = body.WireShape!;
                var lm = body.Orientation.InverseRotate(mid - body.Position);
                double far = shape.LocalRadius + reach;
                if ((lm - shape.LocalCentre).LengthSquared > far * far || !body.SignedDistanceSolid(shape, lm, reach, out _, out _)) continue;
                if (_plateCount == _plates.Length) Array.Resize(ref _plates, 2 * _plateCount);
                _plates[_plateCount++] = (a, b, c, by);
            }
        }

        /// <summary>The particles that may meet, kept until one goes a tenth of a cell against the rest of the sheet: falling or carried as one it keeps them.</summary>
        private void GatherPairs()
        {
            int n = _p.Length;
            double cell = 2 * SelfRadius, slack = 0.15 * cell, near = cell + 2 * slack;
            if (_pairedAt.Length == n)
            {
                var all = Vec3.Zero;
                for (int k = 0; k < n; k++) all += _p[k] - _pairedAt[k];
                all /= n;
                double far = 0;
                for (int k = 0; k < n; k++) far = Math.Max(far, (_p[k] - _pairedAt[k] - all).LengthSquared);
                if (far <= slack * slack) return;
            }
            else
            {
                _pairedAt = new Vec3[n];
            }

            Array.Copy(_p, _pairedAt, n);
            _pairs.Clear();
            SortByCell(near);
            for (int k = 0; k < n; k++)
            {
                int ik = k / Ny, jk = k % Ny, first = _pairs.Count;
                var p = _p[k];
                long cx = (long)Math.Floor(p.X / near), cy = (long)Math.Floor(p.Y / near), cz = (long)Math.Floor(p.Z / near);
                for (long ox = -1; ox <= 1; ox++)
                    for (long oy = -1; oy <= 1; oy++)
                        for (long oz = -1; oz <= 1; oz++)
                        {
                            long key = Pack(cx + ox, cy + oy, cz + oz);
                            int slot = Slot(key);
                            for (int e = _slotStart[slot]; e < _slotStart[slot + 1]; e++)
                            {
                                int o = _slotItem[e];
                                if (o <= k || _cellKey[o] != key || (Math.Abs(o / Ny - ik) <= 2 && Math.Abs(o % Ny - jk) <= 2)) continue;
                                if ((_p[o] - p).LengthSquared < near * near) _pairs.Add((k, o));
                            }
                        }

                if (_pairs.Count - first > 1) _pairs.Sort(first, _pairs.Count - first, Comparer<(int, int)>.Default);
            }
        }
    }
}
