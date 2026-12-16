using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneJoint
    {
        /// <summary>
        /// [esnek-birlikte] The flexible body whose material this joint is (its number, above 0): the springs and points of one
        /// body are solved together (Mechanics/PhysicsScene.FlexBlocks.cs); 0: a joint between parts.
        /// </summary>
        public int FlexBody { get; set; }

        /// <summary>
        /// [esnek-birlikte] How stiff the material is at a flexible body's shared point, along the joint's three axes (N/m); zero: the
        /// point is held. A plate bent into a saddle stretches in its own plane: with its points held it could not bend so at all,
        /// and its twist rose with its amplitude, 103 Hz to 158.
        /// </summary>
        public Vec3 PointStiffness { get; set; }
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [esnek-birlikte] A flexible body's pieces with the springs and the shared points between them, solved as one system in
        /// each pass: one after another, a stiff body's springs settle only when the substep follows its lightest piece's own
        /// swing (a 300 mm steel ruler: 12 substeps a millisecond alone, 48 touching something), and more passes do not help.
        /// In the pieces' velocities: A·δ = r, A = M + Σ Jᵀ·J/Γ (the springs, implicit) + Σ κ·PᵀP (the points, κ a large multiple
        /// of what each one sees, their impulses kept and corrected pass by pass: an augmented Lagrangian, which a lattice's
        /// repeated points do not upset as they would a system in the impulses). A is banded along the body; its Cholesky factor
        /// is made once for the passes and once for the relaxation. What else touches the pieces (contacts, other joints) takes
        /// turns with it as with any row.
        /// </summary>
        private sealed class FlexBlock
        {
            public int Bodies, Units, Band, Leader;
            public int[] Slots = Array.Empty<int>();          // the moving solver bodies, in the order that keeps the band narrow
            public FlexUnit[] Joint = Array.Empty<FlexUnit>();
            public double[] A = Array.Empty<double>();        // the lower band by columns: (i, j) at j·(Band + 1) + i − j
            public double[] X = Array.Empty<double>();
            public Vec3[] V = Array.Empty<Vec3>(), W = Array.Empty<Vec3>();   // as its last solve left them
            public bool Settled;
            public bool Exact;   // springs only: one solve leaves nothing
        }

        /// <summary>One joint of a flexible body: its springs' rows (turns only) and its point.</summary>
        private struct FlexUnit
        {
            public int P, C;                     // in the block; −1: it does not move
            public int Row0, Row1, Row2, Point;   // −1: none
            public double KappaTurn;
            public double Target0, Target1, Target2;
            public Vec3 Turn0, Turn1, Turn2, Push;   // this pass's share before the pieces move

            /// <summary>
            /// Where its anchors' arcs take them beyond the substep's velocities (PointDrift / h), at the velocities the block's
            /// last solve left, at first those the substep starts with: at what a contact had just given a light piece, the arc
            /// (∝ ω²) pushed the piece further, pass after pass, to 10⁵ m/s in one substep.
            /// </summary>
            public Vec3 Arc;

            public Vec3 RP, RC, SlipP, SlipC;   // its point's arms as the factor has them, and from each to the body's own anchor

            public bool Gives;          // its point stretches: Hold·(v⁺ − PointAim) + PointPull over the substep
            public Mat3 Hold;           // κ, or the stretch's own
            public Vec3 PointAim, PointPull;
        }

        /// <summary>Solves each flexible body's springs and points together (off: one after another, as any joint's).</summary>
        internal bool FlexBlocksOn { get; set; } = true;

        /// <summary>How much of a spring's force goes with the mean of the substep's speeds rather than the last (¼: a beam keeps its pitch to (ω·h)²/12 and loses nothing), and the share that damps what the substep cannot follow.</summary>
        internal static double FlexMean = 0.25, FlexLoss = 0.01;

        /// <summary>
        /// [esnek-dikis] The share of a body that touches something. Springs taken by the mean of the speeds keep a mode however fast it is, and a
        /// contact that holds a piece where it is feeds the ones far faster than the substep, a little each time: a strip on a stand went
        /// from 6 MPa to 600 the better its passes settled. At this share 4 passes and 60 give the same, and a first mode (ω·h of a hundredth) loses
        /// a thousandth of its swing a turn.
        /// </summary>
        internal static double FlexTouchLoss = 0.25;

        private bool[] _flexTouched = Array.Empty<bool>();   // by solver body, in this substep

        private const double FlexPointStiffness = 1e5;

        /// <summary>What a block leaves for the next substep: its pieces moved by less than this since its last solve (m/s, rad/s).</summary>
        private const double FlexStill = 1e-8;

        private const double FlexBlockWork = 1e9;   // a plate of 40 × 40 cells

        /// <summary>Whether a body of so many pieces, each joined to ones at most <paramref name="wide"/> places off, is solved together.</summary>
        internal bool FlexBlockFits(int pieces, int wide)
        {
            double band = 6 * wide + 5;
            return 6 * pieces * band * band <= FlexBlockWork;
        }

        private readonly List<FlexBlock> _flexBlocks = new List<FlexBlock>();
        private int _flexBlockCount;
        private int[] _flexBlockOfRow = new int[8], _flexBlockOfPoint = new int[8];

        internal int FlexBlockCount => _flexBlockCount;

        private void BuildFlexBlocks(double h)
        {
            bool any = false;
            for (int i = 0; i < _rowCount && !any && FlexBlocksOn; i++) any = _rows[i].Joint >= 0 && Joints[_rows[i].Joint].FlexBody > 0;
            if (!any)
            {
                _flexBlockCount = 0;
                _flexSignature = 0;
                return;
            }

            // the same joints on the same bodies as in the last substep make the same blocks
            long now = FlexSignature();
            if (now != _flexSignature)
            {
                _flexSignature = now;
                _flexBlockCount = 0;
                if (_flexBlockOfRow.Length < _rowCount) _flexBlockOfRow = new int[2 * _rowCount];
                if (_flexBlockOfPoint.Length < _pointCount) _flexBlockOfPoint = new int[2 * _pointCount];
                for (int i = 0; i < _rowCount; i++) _flexBlockOfRow[i] = -1;
                for (int i = 0; i < _pointCount; i++) _flexBlockOfPoint[i] = -1;
                FindFlexBlocks();
            }

            if (_flexTouched.Length < Bodies.Count) _flexTouched = new bool[2 * Bodies.Count];
            Array.Clear(_flexTouched, 0, Bodies.Count);
            for (int i = 0; i < _contactCount; i++)
            {
                _flexTouched[_contacts[i].SA] = true;
                if (_contacts[i].SB >= 0) _flexTouched[_contacts[i].SB] = true;
            }

            for (int k = 0; k < _flexBlockCount; k++)
            {
                _flexBlocks[k].Settled = false;
                AimFlexBlock(_flexBlocks[k], h);
                FactorFlexBlock(_flexBlocks[k]);
            }

            // a limit or a drive about a point the block holds is a plain row, as a chain's is
            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                if (r.PointPlus1 <= 0 || _flexBlockOfPoint[r.PointPlus1 - 1] < 0) continue;
                r.PointPlus1 = 0;
                r.Mass = RowMass(r.P, r.C, r.LP, r.AP, r.LC, r.AC);
            }
        }

        private long _flexSignature;

        private long FlexSignature()
        {
            unchecked
            {
                long s = 1469598103934665603;
                void Take(long v) => s = (s ^ v) * 1099511628211;
                Take(_rowCount);
                Take(_pointCount);
                for (int i = 0; i < _rowCount; i++)
                {
                    ref var r = ref _rows[i];
                    if (r.Joint < 0) continue;
                    bool bound = !(double.IsNegativeInfinity(r.Lo) && double.IsPositiveInfinity(r.Hi));
                    Take(((long)r.Joint << 8) + ((long)r.Type << 4) + (r.Angular ? 1 : 0) + (bound ? 2 : 0) + (r.PointPlus1 > 0 ? 4 : 0) + (Joints[r.Joint].FlexBody > 0 ? 8 : 0));
                    Take(((long)r.P << 32) ^ (uint)r.C ^ (Moves(r.P) ? 1L << 62 : 0) ^ (Moves(r.C) ? 1L << 61 : 0));
                }

                for (int i = 0; i < _pointCount; i++)
                {
                    ref var p = ref _points[i];
                    Take(p.Joint);
                    Take(((long)p.P << 32) ^ (uint)p.C ^ (Moves(p.P) ? 1L << 62 : 0) ^ (Moves(p.C) ? 1L << 61 : 0));
                }

                return s == 0 ? 1 : s;
            }
        }

        private readonly Dictionary<int, int> _flexPlace = new Dictionary<int, int>();   // a solver body → its group's first unit
        private readonly List<FlexUnit> _flexUnits = new List<FlexUnit>();
        private readonly List<int> _flexGroup = new List<int>();
        private readonly HashSet<int> _flexApart = new HashSet<int>();
        private readonly Dictionary<int, int> _flexUnitOfJoint = new Dictionary<int, int>();

        private int FlexRoot(int u)
        {
            while (_flexGroup[u] != u) u = _flexGroup[u] = _flexGroup[_flexGroup[u]];
            return u;
        }

        private void FindFlexBlocks()
        {
            // the joints with their rows, as units between solver bodies
            _flexUnits.Clear();
            _flexUnitOfJoint.Clear();
            _flexApart.Clear();
            for (int i = 0; i < _rowCount; i++)
                if (_rows[i].Joint >= 0 && _rows[i].Type == RowType.Equality && !_rows[i].Angular) _flexApart.Add(_rows[i].Joint);   // a slide stays rows of its own
            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                if (r.Joint < 0 || _flexApart.Contains(r.Joint)) continue;
                bool spring = Joints[r.Joint].FlexBody > 0 && r.Type == RowType.Spring && double.IsNegativeInfinity(r.Lo) && double.IsPositiveInfinity(r.Hi);
                if (!r.Angular || !(spring || r.Type == RowType.Equality) || r.PointPlus1 > 0) continue;   // a limited one too
                int at = UnitOf(r.Joint, r.P, r.C);
                var u = _flexUnits[at];
                if (u.Row0 < 0) u.Row0 = i;
                else if (u.Row1 < 0) u.Row1 = i;
                else if (u.Row2 < 0) u.Row2 = i;
                else continue;
                _flexUnits[at] = u;
            }

            for (int t = 0; t < _pointCount; t++)
            {
                int j = _points[t].Joint;
                if (_flexApart.Contains(j)) continue;
                int at = UnitOf(j, _points[t].P, _points[t].C);
                var u = _flexUnits[at];
                u.Point = t;
                _flexUnits[at] = u;
            }

            int UnitOf(int joint, int p, int c)
            {
                if (_flexUnitOfJoint.TryGetValue(joint, out int at)) return at;
                _flexUnitOfJoint[joint] = at = _flexUnits.Count;
                _flexUnits.Add(new FlexUnit { P = p, C = c, Row0 = -1, Row1 = -1, Row2 = -1, Point = -1 });
                return at;
            }

            // those that share a moving body make one block
            _flexGroup.Clear();
            _flexPlace.Clear();
            for (int u = 0; u < _flexUnits.Count; u++)
            {
                _flexGroup.Add(u);
                Meet(_flexUnits[u].P, u);
                Meet(_flexUnits[u].C, u);
            }

            void Meet(int body, int u)
            {
                if (!Moves(body)) return;
                if (_flexPlace.TryGetValue(body, out int first)) _flexGroup[FlexRoot(u)] = FlexRoot(first);
                else _flexPlace[body] = u;
            }

            var members = new Dictionary<int, List<int>>();
            for (int u = 0; u < _flexUnits.Count; u++)
            {
                if (!Moves(_flexUnits[u].P) && !Moves(_flexUnits[u].C)) continue;
                int root = FlexRoot(u);
                if (!members.TryGetValue(root, out var list)) members[root] = list = new List<int>();
                list.Add(u);
            }

            foreach (var list in members.Values)
            {
                // the joints that hang on a flexible body are its block's too: a weight thirty times its last piece, its joint
                // taking turns with the block, threw the piece further each pass
                bool flexible = false;
                foreach (int u in list) flexible |= Joints[JointOf(u)].FlexBody > 0;
                if (flexible) MakeFlexBlock(list);
            }

            int JointOf(int u) => _flexUnits[u].Row0 >= 0 ? _rows[_flexUnits[u].Row0].Joint : _points[_flexUnits[u].Point].Joint;
        }

        private void MakeFlexBlock(List<int> units)
        {
            var place = new Dictionary<int, int>();
            var slots = new List<int>();
            void Take(int body)
            {
                if (!Moves(body) || place.ContainsKey(body)) return;
                place[body] = 0;
                slots.Add(body);
            }

            foreach (int u in units)
            {
                Take(_flexUnits[u].P);
                Take(_flexUnits[u].C);
            }

            int Width()
            {
                for (int i = 0; i < slots.Count; i++) place[slots[i]] = i;
                int wide = 0;
                foreach (int u in units)
                    if (Moves(_flexUnits[u].P) && Moves(_flexUnits[u].C)) wide = Math.Max(wide, Math.Abs(place[_flexUnits[u].P] - place[_flexUnits[u].C]));
                return wide;
            }

            // the order the pieces were made in, or the one the joints meet them in: whichever keeps the band narrower
            int met = Width();
            var asMet = new List<int>(slots);
            slots.Sort();
            int wide = Width();
            if (met < wide)
            {
                slots.Clear();
                slots.AddRange(asMet);
                wide = Width();
            }

            int n = 6 * slots.Count, band = 6 * wide + 5, leader = -1;
            if (!FlexBlockFits(slots.Count, wide)) return;
            foreach (int u in units)
                if (_flexUnits[u].Row0 >= 0 && (leader < 0 || _flexUnits[u].Row0 < leader)) leader = _flexUnits[u].Row0;
            if (leader < 0) return;
            if (_flexBlockCount == _flexBlocks.Count) _flexBlocks.Add(new FlexBlock());
            var b = _flexBlocks[_flexBlockCount];
            b.Bodies = slots.Count;
            b.Units = units.Count;
            b.Band = band;
            b.Leader = leader;
            b.Settled = false;
            if (b.Slots.Length < b.Bodies)
            {
                b.Slots = new int[b.Bodies];
                b.V = new Vec3[b.Bodies];
                b.W = new Vec3[b.Bodies];
                b.X = new double[n];
            }

            if (b.A.Length < n * (band + 1)) b.A = new double[n * (band + 1)];
            if (b.Joint.Length < b.Units) b.Joint = new FlexUnit[b.Units];
            for (int i = 0; i < b.Bodies; i++) b.Slots[i] = slots[i];
            for (int i = 0; i < b.Units; i++)
            {
                var u = _flexUnits[units[i]];
                u.P = Moves(u.P) ? place[u.P] : -1;
                u.C = Moves(u.C) ? place[u.C] : -1;
                if (u.Row0 >= 0) _flexBlockOfRow[u.Row0] = _flexBlockCount;
                if (u.Row1 >= 0) _flexBlockOfRow[u.Row1] = _flexBlockCount;
                if (u.Row2 >= 0) _flexBlockOfRow[u.Row2] = _flexBlockCount;
                if (u.Point >= 0) _flexBlockOfPoint[u.Point] = _flexBlockCount;
                b.Joint[i] = u;
            }

            _flexBlockCount++;
        }

        /// <summary>
        /// The springs' rows for the substep: the force −k·x − c·v⁺ − h·k·(¼·(v⁺ − v) + loss·v⁺) over it, x where it starts: the mean of
        /// the substep's speeds takes the spring there, so a mode keeps its energy whatever the substep, and the loss takes what
        /// is faster than the substep. With the last speed alone (v⁺ in full) a beam lost ω·h/2 of itself a radian.
        /// </summary>
        private void AimFlexBlock(FlexBlock b, double h)
        {
            b.Exact = true;
            double loss = FlexLoss;
            for (int i = 0; i < b.Bodies && loss < FlexTouchLoss; i++)
                if (_flexTouched[b.Slots[i]]) loss = FlexTouchLoss;
            for (int i = 0; i < b.Units; i++)
            {
                ref var u = ref b.Joint[i];
                Aim(u.Row0, ref u.Target0);
                Aim(u.Row1, ref u.Target1);
                Aim(u.Row2, ref u.Target2);
                if (u.Point >= 0)
                {
                    ref var t = ref _points[u.Point];
                    TakeArms(ref u);
                    u.Gives = false;
                    if (Joints[t.Joint].PointStiffness is var stretch && stretch.X > 0)
                    {
                        // the force where the substep ends, −K·(x + h·v⁺): far faster than any substep (a steel cell of 30 mm: 10⁵ rad/s
                        // and more), it goes straight to where it balances. By the mean of the speeds, as the springs below, it rang on
                        // from substep to substep
                        var k = AlongAxes(Joints[t.Joint], stretch);
                        u.Gives = true;
                        u.Hold = k * (h * h);
                        u.PointAim = PointDrift(ref t, h) * (-1 / h);
                        u.PointPull = k * t.Err * h;
                    }
                    else
                    {
                        u.Hold = Mat3.Identity * (FlexPointStiffness * t.Mass.Trace / 3);
                        u.Arc = PointDrift(ref t, h) * (1 / h);
                    }
                }

                double most = 0;
                Stiff(u.Row0);
                Stiff(u.Row1);
                Stiff(u.Row2);
                u.KappaTurn = FlexPointStiffness * most;
                if (most > 0 || (u.Point >= 0 && !u.Gives)) b.Exact = false;

                void Stiff(int k)
                {
                    if (k >= 0 && _rows[k].Type == RowType.Equality) most = Math.Max(most, _rows[k].Mass);
                }
            }

            static Mat3 AlongAxes(SceneJoint j, Vec3 k)
            {
                var (x, y, z) = AxesOf(j);
                return Mat3.Outer(x, x) * k.X + Mat3.Outer(y, y) * k.Y + Mat3.Outer(z, z) * k.Z;
            }

            static (Vec3 X, Vec3 Y, Vec3 Z) AxesOf(SceneJoint j)
            {
                var f = (j.ParentBody?.Orientation ?? Quat.Identity) * j.FrameP;
                return (f.Rotate(Vec3.UnitX), f.Rotate(Vec3.UnitY), f.Rotate(Vec3.UnitZ));
            }

            void Aim(int k, ref double target)
            {
                if (k < 0) return;
                ref var r = ref _rows[k];
                target = r.Target;
                if (r.Type == RowType.Equality && Joints[r.Joint] is { FlexBody: > 0, AngularDriveStiffnessAxes: { } along } j)
                {
                    // a section's stiff way, held as rigid (a strip on edge): its own stiffness, taken where the substep ends as the
                    // points' is. Held by κ it carried what hangs thirty pieces further out, and closed by 3 % a pass
                    var (x, y, z) = AxesOf(j);
                    double dx = Math.Abs(r.AC.Dot(x)), dy = Math.Abs(r.AC.Dot(y)), dz = Math.Abs(r.AC.Dot(z));
                    double hold = dx >= dy && dx >= dz ? along.X : dy >= dz ? along.Y : along.Z;
                    if (!(hold > 0)) return;
                    r.Type = RowType.Spring;
                    r.Gamma = 1 / (h * h * hold);
                    r.BiasCoef = 1 / h;
                    target = 0;
                    return;
                }

                if (r.Type != RowType.Spring) return;
                double den = 1 / (h * r.Gamma), ks = r.BiasCoef * den, hk = h * ks, kd = Math.Max(0, den - hk);
                double now = kd + (FlexMean + loss) * hk;
                if (!(now > 0)) return;
                // the last substep's speed along this axis as it stood then: the axis has turned with the parent since. Taken along the
                // axis now, a ruler spun at 100 rad/s fed its own twist until it flew apart
                var turning = _state[r.C].W0;
                if (r.P >= 0)
                {
                    var wp = _state[r.P].W0;
                    turning -= wp;
                    double rate = wp.Length;
                    if (rate * h > 1e-9) turning = Quat.FromAxisAngle(wp / rate, rate * h).Rotate(turning);
                }

                double v0 = r.AC.Dot(turning);
                target = (kd * r.Target + FlexMean * hk * v0) / now;
                r.Gamma = 1 / (h * now);
                r.BiasCoef = ks / now;
            }
        }

        private void RefactorFlexBlocks()
        {
            for (int k = 0; k < _flexBlockCount; k++)
            {
                // springs alone were solved for where the substep ends already: only what pushes the pieces in the relaxation is
                // left to answer, by the same factor
                var b = _flexBlocks[k];
                if (b.Exact) continue;
                for (int i = 0; i < b.Units; i++)
                    if (b.Joint[i].Point >= 0) TakeArms(ref b.Joint[i]);
                FactorFlexBlock(b);
                b.Settled = false;
            }
        }

        private void TakeArms(ref FlexUnit u)
        {
            ref var t = ref _points[u.Point];
            u.RP = t.RP;
            u.RC = t.RC;
            u.SlipP = t.P >= 0 ? t.OwnP - t.RP : Vec3.Zero;
            u.SlipC = t.P >= 0 ? t.OwnC - t.RC : Vec3.Zero;
        }

        private void FactorFlexBlock(FlexBlock b)
        {
            int n = 6 * b.Bodies, w = b.Band + 1;
            var a = b.A;
            Array.Clear(a, 0, n * w);
            for (int i = 0; i < b.Bodies; i++)
            {
                ref var s = ref _state[b.Slots[i]];
                double m = 1 / s.InvMass;
                int at = 6 * i;
                for (int k = 0; k < 3; k++) a[(at + k) * w] += m;
                AddBlock(a, w, at + 3, at + 3, s.InvI.Inverse(), 1);
            }

            for (int i = 0; i < b.Units; i++)
            {
                ref var u = ref b.Joint[i];
                int p = 6 * u.P, c = 6 * u.C;
                var g = Mat3.Zero;
                Spring(u.Row0, u.KappaTurn, ref g);
                Spring(u.Row1, u.KappaTurn, ref g);
                Spring(u.Row2, u.KappaTurn, ref g);
                Mat3 pp = g, cc = g, cross = g * -1.0;
                if (u.Point >= 0)
                {
                    var k = u.Hold;
                    var sp = Mat3.Skew(u.RP);
                    var sc = Mat3.Skew(u.RC);
                    // P's rows of the point: [−1, [rP]×], C's: [1, −[rC]×]
                    if (u.P >= 0)
                    {
                        AddBlock(a, w, p, p, k, 1);
                        AddBlock(a, w, p + 3, p, sp * k, 1);
                        pp += sp.Transpose() * (k * sp);
                    }

                    if (u.C >= 0)
                    {
                        AddBlock(a, w, c, c, k, 1);
                        AddBlock(a, w, c + 3, c, sc * k, 1);
                        cc += sc.Transpose() * (k * sc);
                    }

                    if (u.P >= 0 && u.C >= 0)
                    {
                        // CᵀP: [−1, sp; −sc, sc·sp]
                        if (u.C > u.P)
                        {
                            AddBlock(a, w, c, p, k, -1);
                            AddBlock(a, w, c, p + 3, k * sp, 1);
                            AddBlock(a, w, c + 3, p, sc * k, -1);
                        }
                        else
                        {
                            AddBlock(a, w, p, c, k, -1);
                            AddBlock(a, w, p + 3, c, (k * sp).Transpose(), 1);
                            AddBlock(a, w, p, c + 3, (sc * k).Transpose(), -1);
                        }

                        cross += sc * (k * sp);
                    }
                }

                if (u.P >= 0) AddBlock(a, w, p + 3, p + 3, pp, 1);
                if (u.C >= 0) AddBlock(a, w, c + 3, c + 3, cc, 1);
                if (u.P < 0 || u.C < 0) continue;
                if (u.C > u.P) AddBlock(a, w, c + 3, p + 3, cross, 1);
                else AddBlock(a, w, p + 3, c + 3, cross.Transpose(), 1);
            }

            void Spring(int k, double kappa, ref Mat3 g)
            {
                if (k < 0) return;
                ref var r = ref _rows[k];
                g += Mat3.Outer(r.AC, r.AC) * (r.Type == RowType.Equality ? kappa : 1 / r.Gamma);
            }

            CholeskyBand(a, n, b.Band);
        }

        /// <summary>
        /// The band's Cholesky factor in place, a piece's six columns at a time: each column within the six, then all six taken off
        /// each column after them in one go. Element by element in one order, so the same whatever the machine's vectors.
        /// </summary>
        internal static void CholeskyBand(double[] a, int n, int band)
        {
            int w = band + 1;
            for (int from = 0; from < n; from += 6)
            {
                for (int j = from; j < from + 6; j++)
                {
                    int at = j * w, len = Math.Min(band, n - 1 - j);
                    double d = Math.Sqrt(Math.Max(1e-300, a[at])), inv = 1 / d;
                    a[at] = d;
                    for (int k = 1; k <= len; k++) a[at + k] *= inv;
                    for (int c = j + 1; c < from + 6; c++)
                        if (c - j <= len) Less(a, at + c - j, a, c * w, len - (c - j) + 1, a[at + c - j]);
                }

                // rows down to the first column's end have all six; the few below it those of the columns that reach them
                int last = Math.Min(n - 1, from + 5 + band), full = Math.Min(n - 1, from + band);
                for (int c = from + 6; c <= last; c++)
                {
                    int to = c * w;
                    if (c <= full) LessSix(a, from * w + c - from, w - 1, a, to, full - c + 1);
                    for (int j = from + 1; j < from + 6; j++)
                    {
                        int end = Math.Min(n - 1, j + band), start = Math.Max(c, full + 1);
                        if (c > end || start > end) continue;
                        Less(a, j * w + start - j, a, to + start - c, end - start + 1, a[j * w + c - j]);
                    }
                }
            }
        }

        /// <summary>to[…] −= Σ of six neighbouring columns, each times its first element here; <paramref name="step"/> from one column to the next along a row.</summary>
        private static void LessSix(double[] of, int at, int step, double[] to, int into, int count)
        {
            int a0 = at, a1 = at + step, a2 = a1 + step, a3 = a2 + step, a4 = a3 + step, a5 = a4 + step;
            double l0 = of[a0], l1 = of[a1], l2 = of[a2], l3 = of[a3], l4 = of[a4], l5 = of[a5];
            int k = 0, v = Vector<double>.Count;
            if (count >= v)
            {
                Vector<double> m0 = new Vector<double>(l0), m1 = new Vector<double>(l1), m2 = new Vector<double>(l2);
                Vector<double> m3 = new Vector<double>(l3), m4 = new Vector<double>(l4), m5 = new Vector<double>(l5);
                var sum = MemoryMarshal.Cast<double, Vector<double>>(to.AsSpan(into, count));
                var s0 = MemoryMarshal.Cast<double, Vector<double>>(of.AsSpan(a0, count))[..sum.Length];
                var s1 = MemoryMarshal.Cast<double, Vector<double>>(of.AsSpan(a1, count))[..sum.Length];
                var s2 = MemoryMarshal.Cast<double, Vector<double>>(of.AsSpan(a2, count))[..sum.Length];
                var s3 = MemoryMarshal.Cast<double, Vector<double>>(of.AsSpan(a3, count))[..sum.Length];
                var s4 = MemoryMarshal.Cast<double, Vector<double>>(of.AsSpan(a4, count))[..sum.Length];
                var s5 = MemoryMarshal.Cast<double, Vector<double>>(of.AsSpan(a5, count))[..sum.Length];
                for (int i = 0; i < sum.Length; i++) sum[i] = sum[i] - m0 * s0[i] - m1 * s1[i] - m2 * s2[i] - m3 * s3[i] - m4 * s4[i] - m5 * s5[i];
                k = sum.Length * v;
            }

            for (; k < count; k++)
                to[into + k] = to[into + k] - l0 * of[a0 + k] - l1 * of[a1 + k] - l2 * of[a2 + k] - l3 * of[a3 + k] - l4 * of[a4 + k] - l5 * of[a5 + k];
        }

        /// <summary>Adds s·m to the band at (row, column), its lower part only.</summary>
        internal static void AddBlock(double[] a, int w, int row, int col, in Mat3 m, double s)
        {
            Put(0, 0, m.M00);
            Put(1, 0, m.M10);
            Put(2, 0, m.M20);
            Put(0, 1, m.M01);
            Put(1, 1, m.M11);
            Put(2, 1, m.M21);
            Put(0, 2, m.M02);
            Put(1, 2, m.M12);
            Put(2, 2, m.M22);

            void Put(int i, int j, double v)
            {
                if (row + i >= col + j) a[(col + j) * w + row + i - col - j] += s * v;
            }
        }

        /// <summary>to[…] −= by·of[…].</summary>
        private static void Less(double[] of, int from, double[] to, int at, int count, double by)
        {
            int k = 0, v = Vector<double>.Count;
            if (count >= v)
            {
                var m = new Vector<double>(by);
                for (; k + v <= count; k += v) (new Vector<double>(to, at + k) - m * new Vector<double>(of, from + k)).CopyTo(to, at + k);
            }

            for (; k < count; k++) to[at + k] -= by * of[from + k];
        }

        /// <summary>A·x = x, in place: four running sums on the way back, always the same four.</summary>
        internal static void SolveBand(double[] a, int n, int band, double[] x)
        {
            int w = band + 1;
            for (int j = 0; j < n; j++)
            {
                int at = j * w;
                double y = x[j] = x[j] / a[at];
                if (y != 0) Less(a, at + 1, x, j + 1, Math.Min(band, n - 1 - j), y);
            }

            for (int j = n - 1; j >= 0; j--)
            {
                int at = j * w, len = Math.Min(band, n - 1 - j), k = 0;
                double s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                for (; k + 4 <= len; k += 4)
                {
                    s0 += a[at + 1 + k] * x[j + 1 + k];
                    s1 += a[at + 2 + k] * x[j + 2 + k];
                    s2 += a[at + 3 + k] * x[j + 3 + k];
                    s3 += a[at + 4 + k] * x[j + 4 + k];
                }

                double s = s0 + s1 + (s2 + s3);
                for (; k < len; k++) s += a[at + 1 + k] * x[j + 1 + k];
                x[j] = (x[j] - s) / a[at];
            }
        }

        /// <summary>One pass over a flexible body: all its springs and points at once, with what the others did to its pieces since the last.</summary>
        private void SolveFlexBlock(FlexBlock b, bool useBias, double biasRate, double h)
        {
            if (b.Settled)
            {
                bool same = true;
                for (int i = 0; i < b.Bodies && same; i++)
                {
                    ref var s = ref _state[b.Slots[i]];
                    same = (s.V - b.V[i]).LengthSquared < FlexStill * FlexStill && (s.W - b.W[i]).LengthSquared < FlexStill * FlexStill;
                }

                if (same) return;   // nothing pushed its pieces since, and there was nothing left to do
            }

            var x = b.X;
            int n = 6 * b.Bodies;
            Array.Clear(x, 0, n);
            double invH = 1 / h, worst = 0;
            for (int i = 0; i < b.Units; i++)
            {
                ref var u = ref b.Joint[i];
                var twist = Vec3.Zero;
                Row(u.Row0, u.Target0, u.KappaTurn, ref u.Turn0, ref twist);
                Row(u.Row1, u.Target1, u.KappaTurn, ref u.Turn1, ref twist);
                Row(u.Row2, u.Target2, u.KappaTurn, ref u.Turn2, ref twist);
                var push = Vec3.Zero;
                if (u.Point >= 0)
                {
                    ref var pr = ref _points[u.Point];
                    ref var sc = ref _state[pr.C];
                    var cdot = sc.V + sc.W.Cross(u.RC + u.SlipC);
                    if (pr.P >= 0)
                    {
                        ref var sp = ref _state[pr.P];
                        cdot -= sp.V + sp.W.Cross(u.RP + u.SlipP);
                    }

                    if (u.Gives)
                    {
                        push = u.Push = u.Hold * (u.PointAim - cdot) - u.PointPull - Joints[pr.Joint].PointImpulse;
                    }
                    else
                    {
                        if (useBias) cdot += u.Arc + pr.Err * biasRate;
                        worst = Math.Max(worst, cdot.LengthSquared);
                        push = u.Push = u.Hold * cdot * -1.0;
                    }

                    if (u.P >= 0) Give(u.P, -push, twist * -1.0 - u.RP.Cross(push));
                    if (u.C >= 0) Give(u.C, push, twist + u.RC.Cross(push));
                }
                else
                {
                    if (u.P >= 0) Give(u.P, Vec3.Zero, twist * -1.0);
                    if (u.C >= 0) Give(u.C, Vec3.Zero, twist);
                }
            }

            void Give(int body, Vec3 f, Vec3 t)
            {
                int at = 6 * body;
                x[at] += f.X;
                x[at + 1] += f.Y;
                x[at + 2] += f.Z;
                x[at + 3] += t.X;
                x[at + 4] += t.Y;
                x[at + 5] += t.Z;
            }

            // (a turn's share is kept along its axis: X the impulse's change before the pieces move, Y 1/Γ or κ)
            void Row(int k, double target, double kappa, ref Vec3 turn, ref Vec3 twist)
            {
                if (k < 0) return;
                ref var r = ref _rows[k];
                double cdot = r.AC.Dot(_state[r.C].W);
                if (r.P >= 0) cdot += r.AP.Dot(_state[r.P].W);
                double g, s;
                if (r.Type == RowType.Equality)
                {
                    g = kappa;
                    s = -g * (cdot + (useBias ? biasRate * r.Err : 0));
                }
                else
                {
                    g = 1 / r.Gamma;
                    s = -g * (cdot - target + r.BiasCoef * r.Err) - r.Acc;
                }

                turn = new Vec3(s, g, 0);
                twist += r.AC * s;
            }

            SolveBand(b.A, n, b.Band, x);
            double most = 0;
            for (int i = 0; i < b.Bodies; i++)
            {
                int at = 6 * i;
                ref var s = ref _state[b.Slots[i]];
                var dv = new Vec3(x[at], x[at + 1], x[at + 2]);
                most = Math.Max(most, dv.LengthSquared);
                s.V += dv;
                s.W += new Vec3(x[at + 3], x[at + 4], x[at + 5]);
                b.V[i] = s.V;
                b.W[i] = s.W;
            }

            for (int i = 0; i < b.Units; i++)
            {
                ref var u = ref b.Joint[i];
                Vec3 vp = u.P >= 0 ? At(6 * u.P) : Vec3.Zero, wp = u.P >= 0 ? At(6 * u.P + 3) : Vec3.Zero;
                Vec3 vc = u.C >= 0 ? At(6 * u.C) : Vec3.Zero, wc = u.C >= 0 ? At(6 * u.C + 3) : Vec3.Zero;
                var twist = Vec3.Zero;
                Keep(u.Row0, u.Turn0);
                Keep(u.Row1, u.Turn1);
                Keep(u.Row2, u.Turn2);
                void Keep(int k, Vec3 turn)
                {
                    if (k < 0) return;
                    ref var r = ref _rows[k];
                    double change = turn.X - turn.Y * r.AC.Dot(wc - wp);
                    r.Acc += change;
                    twist += r.AC * change;
                }

                var push = Vec3.Zero;
                Vec3 arm = Vec3.Zero, armP = Vec3.Zero;
                if (u.Point >= 0)
                {
                    ref var pr = ref _points[u.Point];
                    arm = u.RC;
                    armP = u.RP;
                    push = u.Push - u.Hold * (vc + wc.Cross(arm) - vp - wp.Cross(armP));
                    Joints[pr.Joint].PointImpulse += push;
                    if (useBias && Joints[pr.Joint].FlexBody == 0) u.Arc = PointDrift(ref pr, h) * invH;
                }

                // [enerji-momentum] what a still piece or the world gives
                if (u.P < 0) FromGround(b.Slots[u.C], push, twist + arm.Cross(push));
                else if (u.C < 0) FromGround(b.Slots[u.P], -push, twist * -1.0 - armP.Cross(push));
            }

            Vec3 At(int at) => new Vec3(x[at], x[at + 1], x[at + 2]);

            b.Settled = b.Exact || (worst < FlexStill * FlexStill && most < FlexStill * FlexStill);
        }
    }
}
