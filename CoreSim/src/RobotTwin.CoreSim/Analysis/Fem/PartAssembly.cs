using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [montaj-kipleri] Parts joined together as one elastic thing, for a blow on one of them: each part has its motions as a whole and
    /// its own free modes, with what it gives besides them at its joints and where it is struck (free-interface component modes with
    /// residual flexibility: MacNeal, Computers &amp; Structures 1, 581, 1971; Rubin, AIAA J. 13, 995, 1975), and the joints hold the
    /// places together that they hold together. A hard ball under a thin plate is pressed by the plate's bending, not by the car's whole
    /// weight; a rigid sum of the two had it so.
    /// </summary>
    internal sealed class PartAssembly
    {
        /// <summary>One part, its axes the world's as it stands.</summary>
        internal sealed class Member
        {
            public double Mass;
            public Vec3 Centre;

            /// <summary>Its principal axes (world) and the moments of inertia about them (kg·m²).</summary>
            public Vec3[] Axes = { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ };

            public Vec3 Inertia;

            /// <summary>Its own modes (rad/s); none for a part as good as rigid.</summary>
            public double[] Own = Array.Empty<double>();

            /// <summary>What each of its modes takes of a newton along x, y, z and a newton metre about them at each of its joints.</summary>
            public Dictionary<int, double[][]> Taken { get; } = new Dictionary<int, double[][]>();

            /// <summary>How far it gives besides its modes at one joint (first) under a newton or a newton metre at another (6 × 6, m or rad).</summary>
            public Dictionary<(int, int), double[,]> Give { get; } = new Dictionary<(int, int), double[,]>();
        }

        /// <summary>What holds two parts (or one to the world) at a place.</summary>
        internal readonly struct Tie
        {
            public Tie(int a, int b, Vec3 at, JointKind kind, Vec3 axis)
            {
                A = a;
                B = b;
                At = at;
                Kind = kind;
                Axis = axis;
            }

            /// <summary>The parts: A's place pushes B's (A −1: the world).</summary>
            public readonly int A, B;

            public readonly Vec3 At, Axis;
            public readonly JointKind Kind;
        }

        /// <summary>The blow: on which part, where, which way it pushes it (world, of size one), and what the part makes of it.</summary>
        internal sealed class Struck
        {
            public int Member;
            public Vec3 At, Push;

            /// <summary>Its moment about <see cref="At"/> for a newton (a face's corners pushed unevenly).</summary>
            public Vec3 Turn;

            /// <summary>What each of the part's modes takes of a newton of it.</summary>
            public double[] Taken = Array.Empty<double>();

            /// <summary>How far the part gives besides its modes: at the blow itself, and at each of its joints.</summary>
            public double Own;

            public Dictionary<int, double[]> AtTie { get; } = new Dictionary<int, double[]>();
        }

        /// <summary>One blow on the assembly: what each of its modes takes of it, and what each joint and part has of it.</summary>
        internal sealed class Blow
        {
            private readonly PartAssembly _all;
            private readonly double[] _still, _heldByPush;

            internal Blow(PartAssembly all, Struck struck)
            {
                _all = all;
                int size = all._size, rows = all._rows.Count;
                var m = all._members[struck.Member];
                int at = all._first[struck.Member];
                var p = new double[size];
                Array.Copy(Whole(m, struck.At, struck.Push, struck.Turn), 0, p, at, 6);
                Array.Copy(struck.Taken, 0, p, at + 6, struck.Taken.Length);
                var push = new double[rows];
                for (int r = 0; r < rows; r++)
                {
                    var (t, way) = all._rows[r];
                    foreach (var (n, sign) in Sides(all._ties[t]))
                        if (n == struck.Member && struck.AtTie.TryGetValue(t, out var there)) push[r] += sign * Dot(way, there);
                }

                // what the joints bear of it at once, and what that makes of it for the rest
                _heldByPush = new double[rows];
                double own = struck.Own;
                for (int r = 0; r < rows; r++)
                {
                    for (int o = 0; o < rows; o++) _heldByPush[r] -= all._inverse[r, o] * push[o];
                    own += push[r] * _heldByPush[r];
                    for (int q = 0; q < size; q++) p[q] += all._apart[r, q] * _heldByPush[r];
                }

                double light = 0, give = Math.Max(0, own);
                _still = new double[size];
                Taken = new double[all.Own.Length];
                for (int k = 0; k < size; k++)
                {
                    double taken = 0, w2 = all._lambda[k];
                    for (int q = 0; q < size; q++) taken += all._phi[q, k] * p[q];
                    if (w2 < all._free) light += taken * taken;   // one of the motions as a whole, or of a mechanism's
                    else
                    {
                        give += taken * taken / w2;
                        int woken = all._woken.IndexOf(k);
                        if (woken >= 0) Taken[woken] = taken;
                        else
                            for (int q = 0; q < size; q++) _still[q] += all._phi[q, k] * taken / w2;
                    }
                }

                Mass = light > 0 ? 1 / light : double.PositiveInfinity;
                Give = give;
            }

            /// <summary>The mass the blow has to stop (kg), what each woken mode takes of a newton of it, and how far the assembly gives there in all (m/N).</summary>
            public double Mass { get; }

            public double[] Taken { get; }
            public double Give { get; }

            /// <summary>What a joint bears on its B (force, then moment about its place, world axes) for a newton of the blow, besides what the woken modes bring.</summary>
            public double[] Borne(int tie) => _all.At(tie, _still, _heldByPush);

            /// <summary>How far a part's own modes go for a newton of the blow, besides what the woken modes bring.</summary>
            public double[] Swung(int member) => _all.OwnOf(member, _still);
        }

        private readonly IReadOnlyList<Member> _members;
        private readonly IReadOnlyList<Tie> _ties;
        private readonly int[] _first;   // each member's first coordinate: its six motions, then its modes
        private readonly int _size;
        private readonly List<(int Tie, double[] Way)> _rows = new List<(int, double[])>();
        private readonly double[,] _apart, _inverse, _held, _phi;   // how far the joints' two places part; what they give, inverted; what they bear
        private readonly double[] _lambda;
        private readonly double _free;
        private readonly List<int> _woken = new List<int>();

        /// <summary>The assembly's own modes (rad/s, lowest first) a blow can wake.</summary>
        public double[] Own { get; }

        /// <param name="members">The parts.</param>
        /// <param name="ties">What holds them.</param>
        /// <param name="top">The frequency (rad/s) past which what moves is there at once.</param>
        public PartAssembly(IReadOnlyList<Member> members, IReadOnlyList<Tie> ties, double top)
        {
            (_members, _ties) = (members, ties);
            _first = new int[members.Count + 1];
            for (int m = 0; m < members.Count; m++) _first[m + 1] = _first[m] + 6 + members[m].Own.Length;
            int size = _size = _first[members.Count];
            for (int t = 0; t < ties.Count; t++)
                foreach (var way in Ways(ties[t])) _rows.Add((t, way));

            int rows = _rows.Count;
            var d = _apart = new double[rows, size];
            var g = new double[rows, rows];
            for (int r = 0; r < rows; r++)
            {
                var (t, way) = _rows[r];
                foreach (var (m, sign) in Sides(ties[t]))
                {
                    var taken = AllTaken(m, t, ties[t].At);
                    for (int q = 0; q < taken.Length; q++) d[r, _first[m] + q] += sign * Dot(way, taken[q]);
                    for (int o = 0; o < rows; o++)
                    {
                        var (u, other) = _rows[o];
                        foreach (var (n, its) in Sides(ties[u]))
                            if (n == m && members[m].Give.TryGetValue((t, u), out var give))
                                for (int i = 0; i < 6; i++)
                                    for (int j = 0; j < 6; j++) g[r, o] += sign * its * way[i] * give[i, j] * other[j];
                    }
                }

                // two rigid parts held rigidly: far stiffer than anything the blow can wake
                bool turns = way[0] == 0 && way[1] == 0 && way[2] == 0;
                double light = double.PositiveInfinity;
                foreach (var (m, _) in Sides(ties[t])) light = Math.Min(light, turns ? Math.Max(members[m].Inertia.X, Math.Max(members[m].Inertia.Y, members[m].Inertia.Z)) : members[m].Mass);
                g[r, r] += 1 / (light * 900 * top * top);
            }

            // what the joints bear: −G⁻¹·D·q
            _inverse = Inverse(g, rows);
            _held = new double[rows, size];
            for (int r = 0; r < rows; r++)
                for (int o = 0; o < rows; o++)
                {
                    double v = _inverse[r, o];
                    if (v == 0) continue;
                    for (int q = 0; q < size; q++) _held[r, q] -= v * d[o, q];
                }

            var s = new double[size * size];
            var one = new double[size * size];
            for (int i = 0; i < size; i++)
            {
                one[i * size + i] = 1;
                for (int j = 0; j <= i; j++)
                {
                    double v = 0;
                    for (int r = 0; r < rows; r++) v -= d[r, i] * _held[r, j];
                    s[i * size + j] = s[j * size + i] = v;
                }
            }

            for (int m = 0; m < members.Count; m++)
                for (int i = 0; i < members[m].Own.Length; i++)
                {
                    int k = _first[m] + 6 + i;
                    s[k * size + k] += members[m].Own[i] * members[m].Own[i];
                }

            _lambda = new double[size];
            _phi = new double[size, size];
            if (!ElasticModel.GeneralisedEigen(s, one, size, _lambda, _phi)) throw new InvalidOperationException("The parts' modes did not join.");
            _free = Math.Pow(1e-4 * top, 2);
            for (int k = 0; k < size; k++)
                if (_lambda[k] >= _free && _lambda[k] < top * top) _woken.Add(k);
            Own = _woken.Select(k => Math.Sqrt(_lambda[k])).ToArray();
        }

        public Blow Strike(Struck struck) => new Blow(this, struck);

        /// <summary>What a joint bears on its B (force, then moment about its place, world axes) for each woken mode gone by one.</summary>
        public double[][] Borne(int tie) => _woken.Select(k => At(tie, Way(k), null)).ToArray();

        /// <summary>How far a part's own modes go for each woken mode gone by one.</summary>
        public double[][] Swung(int member) => _woken.Select(k => OwnOf(member, Way(k))).ToArray();

        private double[] Way(int k)
        {
            var way = new double[_size];
            for (int q = 0; q < _size; q++) way[q] = _phi[q, k];
            return way;
        }

        private double[] OwnOf(int member, double[] way)
        {
            var own = new double[_members[member].Own.Length];
            Array.Copy(way, _first[member] + 6, own, 0, own.Length);
            return own;
        }

        private double[] At(int tie, double[] way, double[]? more)
        {
            var f = new double[6];
            for (int r = 0; r < _rows.Count; r++)
            {
                if (_rows[r].Tie != tie) continue;
                double v = more?[r] ?? 0;
                for (int q = 0; q < way.Length; q++) v += _held[r, q] * way[q];
                for (int i = 0; i < 6; i++) f[i] += v * _rows[r].Way[i];
            }

            return f;
        }

        /// <summary>The parts a joint is on, with the sign of what it bears: B is pushed, A pushes back.</summary>
        private static IEnumerable<(int Member, double Sign)> Sides(Tie t)
        {
            if (t.A >= 0) yield return (t.A, -1);
            if (t.B >= 0) yield return (t.B, 1);
        }

        /// <summary>What a joint bears, one way a row: forces along it, moments about it.</summary>
        private static IEnumerable<double[]> Ways(Tie t)
        {
            static double[] F(Vec3 v) => new[] { v.X, v.Y, v.Z, 0, 0, 0 };
            static double[] M(Vec3 v) => new[] { 0, 0, 0, v.X, v.Y, v.Z };
            var along = t.Axis.LengthSquared > 0 ? t.Axis.Normalized() : Vec3.UnitZ;
            var u = along.AnyPerpendicular().Normalized();
            var w = along.Cross(u);
            if (t.Kind != JointKind.Slider) yield return F(along);
            yield return F(u);
            yield return F(w);
            if (t.Kind == JointKind.Ball) yield break;
            if (t.Kind != JointKind.Hinge) yield return M(along);
            yield return M(u);
            yield return M(w);
        }

        private double[][] AllTaken(int m, int tie, Vec3 at)
        {
            var member = _members[m];
            var all = new double[6 + member.Own.Length][];
            for (int q = 0; q < all.Length; q++) all[q] = new double[6];
            for (int c = 0; c < 6; c++)
            {
                var axis = c % 3 == 0 ? Vec3.UnitX : c % 3 == 1 ? Vec3.UnitY : Vec3.UnitZ;
                var whole = Whole(member, at, c < 3 ? axis : Vec3.Zero, c < 3 ? Vec3.Zero : axis);
                for (int q = 0; q < 6; q++) all[q][c] = whole[q];
                for (int q = 0; q < member.Own.Length; q++) all[6 + q][c] = member.Taken[tie][c][q];
            }

            return all;
        }

        /// <summary>What a part's six motions as a whole (of mass one) take of a force and a moment at a place.</summary>
        private static double[] Whole(Member m, Vec3 at, Vec3 force, Vec3 moment)
        {
            double light = 1 / Math.Sqrt(m.Mass);
            var turn = (at - m.Centre).Cross(force) + moment;
            return new[]
            {
                force.X * light, force.Y * light, force.Z * light, turn.Dot(m.Axes[0]) / Math.Sqrt(m.Inertia.X), turn.Dot(m.Axes[1]) / Math.Sqrt(m.Inertia.Y), turn.Dot(m.Axes[2]) / Math.Sqrt(m.Inertia.Z)
            };
        }

        private static double Dot(double[] a, double[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }

        /// <summary>The inverse of a symmetric positive matrix (rows of newtons and of newton metres: scaled to a diagonal of one first).</summary>
        private static double[,] Inverse(double[,] g, int n)
        {
            var scale = new double[n];
            for (int i = 0; i < n; i++) scale[i] = 1 / Math.Sqrt(g[i, i]);
            var l = new double[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j <= i; j++)
                {
                    double s = 0.5 * (g[i, j] + g[j, i]) * scale[i] * scale[j];
                    for (int k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                    l[i, j] = i == j ? Math.Sqrt(Math.Max(s, 1e-12)) : s / l[j, j];
                }

            var inverse = new double[n, n];
            var x = new double[n];
            for (int c = 0; c < n; c++)
            {
                for (int i = 0; i < n; i++)
                {
                    double s = i == c ? 1 : 0;
                    for (int k = 0; k < i; k++) s -= l[i, k] * x[k];
                    x[i] = s / l[i, i];
                }

                for (int i = n - 1; i >= 0; i--)
                {
                    double s = x[i];
                    for (int k = i + 1; k < n; k++) s -= l[k, i] * x[k];
                    x[i] = s / l[i, i];
                }

                for (int i = 0; i < n; i++) inverse[i, c] = x[i] * scale[i] * scale[c];
            }

            return inverse;
        }
    }
}
