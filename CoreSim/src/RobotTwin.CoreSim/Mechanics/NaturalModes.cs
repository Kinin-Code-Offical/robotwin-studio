using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [rezonans-uyari] A mechanism's natural frequencies where it stands: its joints' free coordinates q (a hinge's angle,
    /// a slider's travel, a ball joint's three turns), linearised as M·q̈ + K·q = 0. M is the bodies' kinetic energy in q
    /// (each body's mass and world inertia through its joints' Jacobians, a joint's axis and pivot where they are now);
    /// K is what holds it: the joints' springs, their position drives, a stiffness the caller adds (a hobby servo's
    /// position loop) and gravity's curvature (a pendulum's m·g·l, a mechanism hanging or standing on its joints).
    /// Solved as the generalised symmetric eigenproblem through M's Cholesky factor and Jacobi rotations.
    /// The bodies are the trees hanging from a static part or the world: a free-floating mechanism (a robot on wheels)
    /// and a joint closing a loop are left out, and so are gear couplings between joints.
    /// </summary>
    public static class NaturalModes
    {
        /// <summary>One mode: its frequency (Hz) and its shape over the coordinates (largest part 1).</summary>
        public sealed record Mode(double Frequency, double[] Shape, SceneJoint Joint);

        /// <summary>A free coordinate: the joint it belongs to, a turn about (or travel along) <see cref="Axis"/> through <see cref="Point"/>.</summary>
        public readonly record struct Coordinate(SceneJoint Joint, bool Turn, Vec3 Axis, Vec3 Point);

        /// <summary>The largest system solved (coordinates); a bigger mechanism gives no modes.</summary>
        public const int MaxCoordinates = 240;

        /// <summary>
        /// The scene's natural modes, lowest first, those with a positive stiffness (a free shaft has none).
        /// <paramref name="extraStiffness"/> adds a joint's own holding stiffness (N·m/rad or N/m) the scene's rows do not show.
        /// </summary>
        public static List<Mode> Of(PhysicsScene scene, Func<SceneJoint, double>? extraStiffness = null) => Of(scene, extraStiffness, out _);

        public static List<Mode> Of(PhysicsScene scene, Func<SceneJoint, double>? extraStiffness, out List<Coordinate> coordinates)
        {
            coordinates = new List<Coordinate>();
            var path = new Dictionary<SceneBody, List<int>>();
            var byBody = new Dictionary<SceneBody, List<SceneJoint>>();
            void Link(SceneBody? b, SceneJoint j)
            {
                if (b == null) return;
                if (!byBody.TryGetValue(b, out var l)) byBody[b] = l = new List<SceneJoint>();
                l.Add(j);
            }

            foreach (var j in scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                Link(j.ParentBody, j);
                Link(j.ChildBody, j);
            }

            // breadth first from what holds still: static bodies, and the world (a joint with no parent)
            var queue = new Queue<SceneBody>();
            var used = new HashSet<SceneJoint>();
            foreach (var j in scene.Joints)
            {
                if (!j.Enabled || j.Broken || j.ParentBody != null || j.ChildBody.IsStatic || path.ContainsKey(j.ChildBody)) continue;
                used.Add(j);
                path[j.ChildBody] = Coordinates(j, coordinates, new List<int>());
                queue.Enqueue(j.ChildBody);
            }

            foreach (var b in scene.Bodies)
                if (b.IsStatic && byBody.ContainsKey(b))
                {
                    path[b] = new List<int>();
                    queue.Enqueue(b);
                }

            while (queue.Count > 0)
            {
                var near = queue.Dequeue();
                if (!byBody.TryGetValue(near, out var joints)) continue;
                foreach (var j in joints)
                {
                    if (used.Contains(j)) continue;
                    var far = ReferenceEquals(j.ChildBody, near) ? j.ParentBody : j.ChildBody;
                    if (far == null || far.IsStatic || path.ContainsKey(far)) continue;   // the world, a static part, or a loop closed
                    used.Add(j);
                    path[far] = Coordinates(j, coordinates, path[near]);
                    queue.Enqueue(far);
                }
            }

            int n = coordinates.Count;
            var modes = new List<Mode>();
            if (n == 0 || n > MaxCoordinates) return modes;
            var m = new double[n, n];
            var k = new double[n, n];
            var g = scene.Gravity;
            foreach (var (b, p) in path)
            {
                if (b.IsStatic || p.Count == 0 || !(b.Mass > 0)) continue;
                var c = b.Position;
                var inertia = Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia);
                for (int x = 0; x < p.Count; x++)
                {
                    var ci = coordinates[p[x]];
                    var vi = ci.Turn ? ci.Axis.Cross(c - ci.Point) : ci.Axis;
                    var wi = ci.Turn ? ci.Axis : Vec3.Zero;
                    for (int y = x; y < p.Count; y++)
                    {
                        var cj = coordinates[p[y]];
                        var vj = cj.Turn ? cj.Axis.Cross(c - cj.Point) : cj.Axis;
                        var wj = cj.Turn ? cj.Axis : Vec3.Zero;
                        double mass = b.Mass * vi.Dot(vj) + wi.Dot(inertia * wj);
                        // gravity's curvature: the second derivative of the body's height through the nearer joint's turn
                        // of the farther one's (a turn carries everything beyond it round)
                        var second = !ci.Turn ? Vec3.Zero : cj.Turn ? ci.Axis.Cross(cj.Axis.Cross(c - cj.Point)) : ci.Axis.Cross(cj.Axis);
                        double stiff = -b.Mass * g.Dot(second);
                        int i0 = p[x], j0 = p[y];
                        m[i0, j0] += mass;
                        k[i0, j0] += stiff;
                        if (i0 != j0)
                        {
                            m[j0, i0] += mass;
                            k[j0, i0] += stiff;
                        }
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                var j = coordinates[i].Joint;
                double own = j.SpringStiffness + (j.Drive == JointDrive.Position ? j.Stiffness : 0) + (extraStiffness?.Invoke(j) ?? 0);
                if (j.Kind != JointKind.Ball || coordinates[i].Turn) k[i, i] += Math.Max(0, own);
            }

            // coordinates moving no mass (a weightless link) carry no mode: left out of the system
            var keep = Enumerable.Range(0, n).Where(i => m[i, i] > 1e-15).ToArray();
            int r = keep.Length;
            if (r == 0) return modes;
            var mr = new double[r, r];
            var kr = new double[r, r];
            for (int a = 0; a < r; a++)
                for (int b2 = 0; b2 < r; b2++)
                {
                    mr[a, b2] = m[keep[a], keep[b2]];
                    kr[a, b2] = k[keep[a], keep[b2]];
                }

            if (!Cholesky(mr, out var l)) return modes;
            // A = L⁻¹·K·L⁻ᵀ, symmetric; its eigenvalues are ω²
            var a1 = new double[r, r];
            for (int col = 0; col < r; col++)
            {
                var e = new double[r];
                for (int row = 0; row < r; row++) e[row] = kr[row, col];
                var z = Forward(l, e);
                for (int row = 0; row < r; row++) a1[row, col] = z[row];
            }

            var a2 = new double[r, r];
            for (int row = 0; row < r; row++)
            {
                var e = new double[r];
                for (int col = 0; col < r; col++) e[col] = a1[row, col];
                var z = Forward(l, e);
                for (int col = 0; col < r; col++) a2[row, col] = z[col];
            }

            for (int i = 0; i < r; i++)
                for (int j = i + 1; j < r; j++)
                    a2[i, j] = a2[j, i] = 0.5 * (a2[i, j] + a2[j, i]);
            var (values, vectors) = Jacobi(a2);
            double scale = 0;
            for (int i = 0; i < r; i++) scale = Math.Max(scale, Math.Abs(values[i]));
            for (int q = 0; q < r; q++)
            {
                double w2 = values[q];
                if (!(w2 > 1e-9 * Math.Max(1, scale)) || !double.IsFinite(w2)) continue;
                var y = new double[r];
                for (int i = 0; i < r; i++) y[i] = vectors[i, q];
                var v = Backward(l, y);   // q = L⁻ᵀ·y
                var shape = new double[n];
                double big = 0;
                int at = 0;
                for (int i = 0; i < r; i++)
                {
                    shape[keep[i]] = v[i];
                    // the coordinate it moves most by energy
                    double e = Math.Abs(v[i]) * Math.Sqrt(mr[i, i]);
                    if (e > big)
                    {
                        big = e;
                        at = keep[i];
                    }
                }

                double top = shape.Max(Math.Abs);
                if (top > 0)
                    for (int i = 0; i < n; i++) shape[i] /= top;
                modes.Add(new Mode(Math.Sqrt(w2) / (2 * Math.PI), shape, coordinates[at].Joint));
            }

            modes.Sort((x, y) => x.Frequency.CompareTo(y.Frequency));
            return modes;
        }

        /// <summary>A joint's coordinates (after <paramref name="before"/>, the joints between it and what holds still).</summary>
        private static List<int> Coordinates(SceneJoint j, List<Coordinate> into, List<int> before)
        {
            var list = new List<int>(before);
            var point = j.ParentBody != null ? j.ParentBody.Position + j.ParentBody.Orientation.Rotate(j.AnchorP) : j.AnchorP;
            var axis = j.WorldAxis.Normalized();
            switch (j.Kind)
            {
                case JointKind.Hinge:
                    list.Add(into.Count);
                    into.Add(new Coordinate(j, true, axis, point));
                    break;
                case JointKind.Slider:
                    list.Add(into.Count);
                    into.Add(new Coordinate(j, false, axis, point));
                    break;
                case JointKind.Ball:
                    foreach (var e in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
                    {
                        list.Add(into.Count);
                        into.Add(new Coordinate(j, true, e, point));
                    }

                    break;
            }

            return list;
        }

        private static bool Cholesky(double[,] a, out double[,] l)
        {
            int n = a.GetLength(0);
            l = new double[n, n];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j <= i; j++)
                {
                    double s = a[i, j];
                    for (int k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                    if (i == j)
                    {
                        if (!(s > 0)) return false;
                        l[i, i] = Math.Sqrt(s);
                    }
                    else
                    {
                        l[i, j] = s / l[j, j];
                    }
                }
            }

            return true;
        }

        /// <summary>L⁻¹·b.</summary>
        private static double[] Forward(double[,] l, double[] b)
        {
            int n = b.Length;
            var x = new double[n];
            for (int i = 0; i < n; i++)
            {
                double s = b[i];
                for (int k = 0; k < i; k++) s -= l[i, k] * x[k];
                x[i] = s / l[i, i];
            }

            return x;
        }

        /// <summary>L⁻ᵀ·b.</summary>
        private static double[] Backward(double[,] l, double[] b)
        {
            int n = b.Length;
            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                double s = b[i];
                for (int k = i + 1; k < n; k++) s -= l[k, i] * x[k];
                x[i] = s / l[i, i];
            }

            return x;
        }

        /// <summary>Eigenvalues and eigenvectors (columns) of a symmetric matrix by cyclic Jacobi rotations.</summary>
        internal static (double[] Values, double[,] Vectors) Jacobi(double[,] a)
        {
            int n = a.GetLength(0);
            var v = new double[n, n];
            for (int i = 0; i < n; i++) v[i, i] = 1;
            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0, diag = 0;
                for (int i = 0; i < n; i++)
                {
                    diag += a[i, i] * a[i, i];
                    for (int j = i + 1; j < n; j++) off += a[i, j] * a[i, j];
                }

                if (off <= 1e-30 * Math.Max(diag, 1e-300)) break;
                for (int p = 0; p < n - 1; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        double apq = a[p, q];
                        if (Math.Abs(apq) < 1e-300) continue;
                        double theta = (a[q, q] - a[p, p]) / (2 * apq);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0) t = 1;
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq;
                            a[k, q] = s * akp + c * akq;
                        }

                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk;
                            a[q, k] = s * apk + c * aqk;
                        }

                        for (int k = 0; k < n; k++)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = c * vkp - s * vkq;
                            v[k, q] = s * vkp + c * vkq;
                        }
                    }
            }

            var values = new double[n];
            for (int i = 0; i < n; i++) values[i] = a[i, i];
            return (values, v);
        }
    }
}
