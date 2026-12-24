using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [dr-ip-makara] A part a tether wraps round on its way from end A to end B: a pulley, a drum, a peg, a bollard. Its
    /// rope-bearing surface is a circle of <see cref="Radius"/> about <see cref="LocalAxis"/> through
    /// <see cref="LocalCentre"/>, in the part's frame (the world's when <see cref="Body"/> is null); the rope goes round it
    /// counter-clockwise about the axis (<see cref="Side"/> +1) or clockwise (−1). What it can hold between its two sides is
    /// the capstan's: the tighter side at most e^(μθ) times the slacker, μ its <see cref="Friction"/> with the rope and θ the
    /// angle the rope lies on it.
    /// </summary>
    public sealed class TetherWrap
    {
        public TetherWrap(SceneBody? body, Vec3 localCentre, Vec3 localAxis, double radius, int side = 1, double friction = double.PositiveInfinity)
        {
            Body = body;
            LocalCentre = localCentre;
            LocalAxis = localAxis;
            Radius = radius;
            Side = side >= 0 ? 1 : -1;
            Friction = friction;
        }

        public SceneBody? Body { get; }

        public Vec3 LocalCentre { get; set; }

        public Vec3 LocalAxis { get; set; }

        public double Radius { get; set; }

        public int Side { get; set; }

        /// <summary>The rope's friction on it (μ); infinite: the rope never slips on it, 0: it slides freely.</summary>
        public double Friction { get; set; }

        /// <summary>The angle the rope lay on it at the last substep (rad).</summary>
        public double Angle { get; internal set; }

        /// <summary>The pull on the side towards end A and on the side towards end B, averaged over the last step (N).</summary>
        public double TensionA { get; internal set; }

        public double TensionB { get; internal set; }

        /// <summary>[bag-yuku] The two sides' impulses over the step so far (N·s).</summary>
        internal double GivenA, GivenB;
    }

    /// <summary>
    /// [dr-ip-makara] A tether wrapped round parts (<see cref="SceneTether.Wraps"/>) as the rigid solver sees it. Its way lies
    /// in the plane of its first wrap: straight from end A to the first wrap's tangent point, round each wrap on its arc,
    /// straight between wraps (their common tangent), to end B; the tangent points are worked out each substep where the
    /// parts are, so the arcs move with them. Two kinds of rows: one for its length (one-sided, the tether's spring past its
    /// length), whose impulse is the pull all along it and acts on the ends and on each wrapped part's centre (a pulley
    /// carries its load), and one at each wrap for no slip, the rope's flow onto it against its rim's speed there, whose
    /// impulse is the difference of the pulls on its two sides, turning the wrapped part, held to the capstan's limit. Rows of
    /// several bodies, solved one after the other each pass, as a coupling's are; a scene with a wrapped tether is solved as
    /// one island.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private const int MaxRopeBodies = 8;

        private sealed class RopeRow
        {
            public SceneTether Tether = null!;
            public int First;   // the tether's length row in _ropeRows
            public int Wrap;    // 0: the length row; j ≥ 1: no slip on wrap j
            public int Count;
            public readonly int[] B = new int[MaxRopeBodies];
            public readonly Vec3[] L = new Vec3[MaxRopeBodies], A = new Vec3[MaxRopeBodies];
            public double Mass, Err, Gamma, BiasCoef, MaxImp, Capstan, Acc;
        }

        private readonly List<RopeRow> _ropePool = new List<RopeRow>();
        private int _ropeCount;

        private RopeRow NextRopeRow()
        {
            if (_ropeCount == _ropePool.Count) _ropePool.Add(new RopeRow());
            var r = _ropePool[_ropeCount++];
            r.Count = 0;
            r.Acc = 0;
            return r;
        }

        private static void AddTerm(RopeRow r, int body, Vec3 l, Vec3 a)
        {
            if (body < 0) return;   // the world: nothing to move
            for (int i = 0; i < r.Count; i++)
                if (r.B[i] == body)
                {
                    r.L[i] += l;
                    r.A[i] += a;
                    return;
                }

            if (r.Count == MaxRopeBodies) return;
            r.B[r.Count] = body;
            r.L[r.Count] = l;
            r.A[r.Count] = a;
            r.Count++;
        }

        /// <summary>The 2-D way round the wraps: each segment's direction (in the plane) and its two tangent points.</summary>
        private static (double X, double Y) Plane(Vec3 p, Vec3 origin, Vec3 e1, Vec3 e2) => ((p - origin).Dot(e1), (p - origin).Dot(e2));

        /// <summary>
        /// [dr-ip-makara] The rows of tether <paramref name="t"/> (number <paramref name="k"/>) wrapped round parts; false when it
        /// cannot be laid (a wrap's part gone, ends inside a wrap), and the caller leaves it slack.
        /// </summary>
        private bool PrepareRope(SceneTether t, int a, int b, double h)
        {
            int n = t.Wraps.Count;
            if (n + 2 > MaxRopeBodies) return false;
            var pA = t.WorldA;
            var pB = t.WorldB;
            var centre = new Vec3[n];
            var slot = new int[n];
            for (int i = 0; i < n; i++)
            {
                var w = t.Wraps[i];
                centre[i] = w.Body != null ? w.Body.ToWorld(w.LocalCentre) : w.LocalCentre;
            }

            var first = t.Wraps[0];
            var normal = (first.Body != null ? first.Body.Orientation.Rotate(first.LocalAxis) : first.LocalAxis).Normalized();
            if (normal.LengthSquared < 0.5) return false;
            var e1 = (Math.Abs(normal.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0)).Cross(normal).Normalized();
            var e2 = normal.Cross(e1);   // e1 × e2 = the axis: counter-clockwise about it is the positive turn
            var origin = centre[0];

            // the circles in order: end A (a point), the wraps, end B
            int m = n + 2;
            var cx = new double[m];
            var cy = new double[m];
            var rho = new double[m];
            (cx[0], cy[0]) = Plane(pA, origin, e1, e2);
            (cx[m - 1], cy[m - 1]) = Plane(pB, origin, e1, e2);
            for (int i = 0; i < n; i++)
            {
                (cx[i + 1], cy[i + 1]) = Plane(centre[i], origin, e1, e2);
                rho[i + 1] = t.Wraps[i].Side * Math.Max(0, t.Wraps[i].Radius);
            }

            // each segment: its direction, where it leaves circle s and where it meets circle s + 1 (common tangent)
            var dir = new Vec3[m - 1];
            var leave = new (double X, double Y)[m - 1];
            var meet = new (double X, double Y)[m - 1];
            double path = 0;
            for (int s = 0; s < m - 1; s++)
            {
                double dx = cx[s + 1] - cx[s], dy = cy[s + 1] - cy[s], d = Math.Sqrt(dx * dx + dy * dy), delta = rho[s + 1] - rho[s];
                if (!(d > Math.Abs(delta) + 1e-9)) return false;   // inside a wrap, or two wraps overlapping
                double th = Math.Atan2(dy, dx) - Math.Asin(delta / d);
                double ux = Math.Cos(th), uy = Math.Sin(th), px = -uy, py = ux;
                leave[s] = (cx[s] - rho[s] * px, cy[s] - rho[s] * py);
                meet[s] = (cx[s + 1] - rho[s + 1] * px, cy[s + 1] - rho[s + 1] * py);
                dir[s] = e1 * ux + e2 * uy;
                path += dx * ux + dy * uy;
            }

            // the arcs: from where the rope meets a wrap round to where it leaves, its own way round; the way's points kept
            // for drawing it and for the API (the straight runs and each arc in eight)
            var way = t.WayPoints;
            way.Clear();
            way.Add(pA);
            for (int i = 0; i < n; i++)
            {
                var w = t.Wraps[i];
                double ain = Math.Atan2(meet[i].Y - cy[i + 1], meet[i].X - cx[i + 1]);
                double aout = Math.Atan2(leave[i + 1].Y - cy[i + 1], leave[i + 1].X - cx[i + 1]);
                double arc = w.Side * (aout - ain);
                arc -= 2 * Math.PI * Math.Floor(arc / (2 * Math.PI));
                w.Angle = arc;
                path += Math.Abs(rho[i + 1]) * arc;
                var lift = normal * (centre[i] - origin).Dot(normal);
                double rr = Math.Abs(rho[i + 1]);
                for (int q = 0; q <= 8; q++)
                {
                    double ang = ain + w.Side * arc * q / 8;
                    way.Add(origin + lift + e1 * (cx[i + 1] + rr * Math.Cos(ang)) + e2 * (cy[i + 1] + rr * Math.Sin(ang)));
                }
            }

            way.Add(pB);

            t.Path = path;
            for (int i = 0; i < n; i++)
            {
                slot[i] = TetherSlot(t.Wraps[i].Body);
                if (slot[i] == -2) return false;   // a part it wraps is no longer in the scene
            }

            // nothing on it can move (all fixed, or all asleep): its rows wait
            bool Still(int sl) => sl < 0 || Bodies[sl].IsStatic || (sl < _asleep.Length && _asleep[sl]);
            bool moves = !Still(a) || !Still(b);
            for (int i = 0; i < n && !moves; i++) moves = !Still(slot[i]);
            if (!moves) return false;
            double over = path - t.Length;
            double ks = Math.Max(0, t.Stiffness), kd = Math.Max(0, t.Damping), den = kd + h * ks;
            if (!(over > 0) || den <= 0) return false;

            // the ends on their solver bodies, with arms from their centres (a welded group's representative)
            int sa = a, sb = b;
            Vec3 rA = Vec3.Zero, rB = Vec3.Zero;
            if (a >= 0)
            {
                sa = InWeldGroup(a) ? SolverIndex(a) : a;
                rA = pA - (InWeldGroup(a) ? _state[sa].X : Bodies[a].Position);
            }

            if (b >= 0)
            {
                sb = InWeldGroup(b) ? SolverIndex(b) : b;
                rB = pB - (InWeldGroup(b) ? _state[sb].X : Bodies[b].Position);
            }

            var ws = new int[n];
            for (int i = 0; i < n; i++) ws[i] = slot[i] >= 0 && InWeldGroup(slot[i]) ? SolverIndex(slot[i]) : slot[i];

            // its length: d|segment|/dt summed; a wrap's centre moving along the bisector of its two sides lengthens it
            var len = NextRopeRow();
            int firstRow = _ropeCount - 1;
            len.Tether = t;
            len.First = firstRow;
            len.Wrap = 0;
            if (a >= 0) AddTerm(len, sa, -dir[0], rA.Cross(-dir[0]));
            if (b >= 0) AddTerm(len, sb, dir[m - 2], rB.Cross(dir[m - 2]));
            for (int i = 0; i < n; i++) AddTerm(len, ws[i], dir[i] - dir[i + 1], Vec3.Zero);
            double k = 0;
            for (int q = 0; q < len.Count; q++) k += Term(len.B[q], len.L[q], len.A[q]);
            if (!(k > 1e-15))
            {
                _ropeCount = firstRow;
                return false;
            }

            len.Mass = 1 / k;
            len.Err = over;
            len.Gamma = 1 / (h * den);
            len.BiasCoef = ks / den;
            len.MaxImp = double.IsPositiveInfinity(t.MaxForce) ? double.PositiveInfinity : Math.Max(0, t.MaxForce) * h;

            // no slip at each wrap: the rope's flow onto it (end A's speed towards it, less each earlier segment's
            // lengthening) against its rim's speed where the rope meets it, along the rope
            for (int j = 1; j <= n; j++)
            {
                var w = t.Wraps[j - 1];
                if (ws[j - 1] < 0 && w.Friction <= 0) continue;   // a fixed, frictionless guide: nothing to hold
                var row = NextRopeRow();
                row.Tether = t;
                row.First = firstRow;
                row.Wrap = j;
                if (a >= 0) AddTerm(row, sa, dir[0], rA.Cross(dir[0]));
                for (int q = 1; q < j; q++) AddTerm(row, ws[q - 1], dir[q] - dir[q - 1], Vec3.Zero);
                var at = origin + e1 * meet[j - 1].X + e2 * meet[j - 1].Y + normal * (centre[j - 1] - origin).Dot(normal);
                AddTerm(row, ws[j - 1], -dir[j - 1], -((at - centre[j - 1]).Cross(dir[j - 1])));
                double kk = 0;
                for (int q = 0; q < row.Count; q++) kk += Term(row.B[q], row.L[q], row.A[q]);
                if (!(kk > 1e-15))
                {
                    _ropeCount--;
                    continue;
                }

                row.Mass = 1 / kk;
                double mt = w.Friction * w.Angle;
                row.Capstan = double.IsNaN(mt) ? 1 : Math.Exp(Math.Min(50, Math.Max(0, mt)));   // e^(μθ)
            }

            // warm start: the impulses it ended its last substep with, where the rows are the same
            int rows = _ropeCount - firstRow;
            if (t.RopeImpulse.Length == rows)
                for (int q = 0; q < rows; q++)
                {
                    var r = _ropePool[firstRow + q];
                    r.Acc = t.RopeImpulse[q];
                }

            return true;
        }

        /// <summary>
        /// [dr-ip-makara] The length of a wrapped tether's way where its ends and parts are now (m): what a rope laid just taut
        /// is long. Its way's points are kept as well.
        /// </summary>
        public double MeasureWrapped(SceneTether t)
        {
            if (t.Wraps.Count == 0) return (t.WorldB - t.WorldA).Length;
            double keep = t.Length, path = t.Path;
            t.Length = double.MaxValue;   // slack: its geometry, no rows
            int rows = _ropeCount;
            PrepareRope(t, TetherSlot(t.A), TetherSlot(t.B), 1e-3);
            _ropeCount = rows;
            double measured = t.Path;
            t.Length = keep;
            t.Path = path;
            return measured;
        }

        /// <summary>[dr-ip-makara] The wrapped tethers' warm start: last substep's impulses applied again.</summary>
        private void WarmRopes()
        {
            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                if (r.Acc == 0) continue;
                for (int q = 0; q < r.Count; q++) Push(r.B[q], r.L[q], r.A[q], r.Acc);
            }
        }

        /// <summary>The pull (N·s of impulse) in the segment after wrap <paramref name="wrap"/> (0: after end A) of a rope's rows.</summary>
        private double RopePull(RopeRow row, int wrap)
        {
            double pull = -_ropePool[row.First].Acc;
            for (int i = row.First + 1; i < _ropeCount && _ropePool[i].First == row.First; i++)
                if (_ropePool[i].Wrap > wrap) pull += _ropePool[i].Acc;
            return pull;
        }

        /// <summary>[dr-ip-makara] One pass over the wrapped tethers' rows.</summary>
        private void SolveRopes()
        {
            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                double cdot = 0;
                for (int q = 0; q < r.Count; q++) cdot += Velocity(r.B[q], r.L[q], r.A[q]);
                double acc = r.Acc, next;
                if (r.Wrap == 0)
                {
                    // its length: one-sided, the tether's spring past it, its pull at most its MaxForce
                    next = acc - (cdot + r.BiasCoef * r.Err + r.Gamma * acc) / (1 / r.Mass + r.Gamma);
                    next = Math.Max(-r.MaxImp, Math.Min(0, next));
                }
                else
                {
                    // no slip, within the capstan: the side towards A at most e^(μθ) times the side towards B and at least
                    // its 1/e^(μθ); the row's impulse is the difference between them
                    double outside = Math.Max(0, RopePull(r, r.Wrap));
                    double hi = outside * (r.Capstan - 1), lo = -outside * (1 - 1 / r.Capstan);
                    next = Math.Max(lo, Math.Min(hi, acc - r.Mass * cdot));
                }

                double lambda = next - acc;
                r.Acc = next;
                if (lambda != 0)
                    for (int q = 0; q < r.Count; q++) Push(r.B[q], r.L[q], r.A[q], lambda);
            }
        }

        /// <summary>[dr-ip-makara] The rows' impulses back to their tethers (warm start, pull, the wraps' two sides).</summary>
        private void KeepRopes()
        {
            for (int i = 0; i < _ropeCount;)
            {
                var len = _ropePool[i];
                var t = len.Tether;
                int rows = 0;
                while (i + rows < _ropeCount && _ropePool[i + rows].First == len.First) rows++;
                if (t.RopeImpulse.Length != rows) t.RopeImpulse = new double[rows];
                for (int q = 0; q < rows; q++) t.RopeImpulse[q] = _ropePool[i + q].Acc;
                t.StepImpulse -= len.Acc;
                for (int q = 1; q < rows; q++)
                {
                    var r = _ropePool[i + q];
                    var w = t.Wraps[r.Wrap - 1];
                    w.GivenB += RopePull(r, r.Wrap);
                    w.GivenA += RopePull(r, r.Wrap - 1);
                }

                i += rows;
            }
        }
    }
}
