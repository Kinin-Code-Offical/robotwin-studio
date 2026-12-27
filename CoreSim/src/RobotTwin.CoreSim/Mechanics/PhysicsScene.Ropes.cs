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
    /// angle the rope lies on it. [tel-halka] With no axis it is an eye: a hole the rope runs through, whichever way it goes on from there.
    /// </summary>
    public sealed partial class TetherWrap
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

        public SceneBody? Body { get; internal set; }

        public Vec3 LocalCentre { get; set; }

        public Vec3 LocalAxis { get; set; }

        public double Radius { get; set; }

        public int Side { get; set; }

        /// <summary>The rope's friction on it (μ); infinite: the rope never slips on it, 0: it slides freely.</summary>
        public double Friction { get; set; }

        /// <summary>[ip-sarim] The whole turns it is laid round it with, besides the arc from where it comes to where it goes.</summary>
        public int Turns { get; set; }

        /// <summary>The angle the rope lay on it at the last substep (rad), more than a turn where it winds on; 0 where it has come off it.</summary>
        public double Angle { get; internal set; }

        /// <summary>[ip-sarim] Whether it has been laid, its angle going on from there; whether the rope has come off it, and whether it lies on it the other way round.</summary>
        internal bool Laid, Off, Back;

        /// <summary>[ip-kesik] And whether it goes straight past, over the part's side, for as long as it is not clear of it.</summary>
        internal bool Past;

        /// <summary>The pull on the side towards end A and on the side towards end B, averaged over the last step (N).</summary>
        public double TensionA { get; internal set; }

        public double TensionB { get; internal set; }

        /// <summary>[bag-yuku] The two sides' impulses over the step so far (N·s).</summary>
        internal double GivenA, GivenB;
    }

    /// <summary>
    /// [dr-ip-makara] A tether wrapped round parts (<see cref="SceneTether.Wraps"/>) as the rigid solver sees it. Its way goes
    /// straight from end A to the first wrap, round each wrap on its arc, straight between wraps, to end B, each wrap's circle
    /// in its own plane (Mechanics/RopeRun.cs); it is laid anew each substep where the parts are, so the arcs move with them.
    /// Two kinds of rows: one for its length (one-sided, the tether's spring past its length), whose impulse is the pull all
    /// along it and acts on the ends and on each wrapped part (a pulley carries its load), and one at each wrap for no slip,
    /// the rope's flow onto it against its rim's speed there, whose impulse is the difference of the pulls on its two sides,
    /// turning the wrapped part, held to the capstan's limit. Rows of several bodies, solved one after the other each pass, as
    /// a coupling's are, with the island its parts are in, and in a blow with the joints and the contacts.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private sealed class RopeRow
        {
            public SceneTether Tether = null!;
            public int First;   // the tether's length row in _ropeRows
            public int Wrap;    // 0: the length row; j ≥ 1: no slip on the tether's wrap j
            public int Count, Island;
            public int[] B = new int[4];
            public Vec3[] L = new Vec3[4], A = new Vec3[4];
            public Vec3 GroundL, GroundA;   // the world's own part in it (about the origin)
            public double Mass, Err, Gamma, BiasCoef, MaxImp, Capstan, Acc;
        }

        private readonly List<RopeRow> _ropePool = new List<RopeRow>();
        private int _ropeCount;

        private RopeRow NextRopeRow()
        {
            if (_ropeCount == _ropePool.Count) _ropePool.Add(new RopeRow());
            var r = _ropePool[_ropeCount++];
            r.Count = r.Island = 0;
            r.Acc = 0;
            r.GroundL = r.GroundA = Vec3.Zero;
            return r;
        }

        private static void AddTerm(RopeRow r, int body, Vec3 l, Vec3 a)
        {
            if (body < 0)
            {
                r.GroundL += l;
                r.GroundA += a;
                return;
            }

            for (int i = 0; i < r.Count; i++)
                if (r.B[i] == body)
                {
                    r.L[i] += l;
                    r.A[i] += a;
                    return;
                }

            if (r.Count == r.B.Length)
            {
                Array.Resize(ref r.B, 2 * r.Count);
                Array.Resize(ref r.L, 2 * r.Count);
                Array.Resize(ref r.A, 2 * r.Count);
            }

            r.B[r.Count] = body;
            r.L[r.Count] = l;
            r.A[r.Count] = a;
            r.Count++;
        }

        /// <summary>
        /// [dr-ip-makara] The way of tether <paramref name="t"/> where its ends and parts are now: its straight runs, the arcs
        /// between them, its length, and its points for drawing it and for the API (the ends, and each arc in eight or more); false
        /// when it cannot be laid (an end inside a wrap, or two wraps overlapping). [ip-sarim] An arc goes on from what it was,
        /// turn after turn; a part it comes off is passed by until the straight run beside it bears on it again. [ip-kesik] So is a part one of its ends has come within the circle of,
        /// seen along its axis, however far to its side, or that another has run into. Such a rope could not be laid and held nothing: its ends flew on, and as they came out it was
        /// back, a metre too long, with 5 kJ in it.
        /// </summary>
        private static bool LayRope(SceneTether t)
        {
            int n = t.Wraps.Count;
            for (int round = 0; ; round++)
            {
                t.On.Clear();
                for (int i = 0; i < n; i++)
                    if (!t.Wraps[i].Off) t.On.Add(i);
                if (!LayRuns(t, out int off))
                {
                    if (off < 0 || round > 4 * n) return false;
                    (t.Wraps[off].Off, t.Wraps[off].Past, t.Wraps[off].Angle) = (true, true, 0);
                    continue;
                }

                if (round > 2 * n) break;   // (on and off by turns: a hair's breadth)
                if (off >= 0)
                {
                    (t.Wraps[off].Off, t.Wraps[off].Angle) = (true, 0);
                    continue;
                }

                int on = -1;
                for (int s = 0; s <= t.On.Count && on < 0; s++)
                    for (int i = s == 0 ? 0 : t.On[s - 1] + 1; i < (s == t.On.Count ? n : t.On[s]) && on < 0; i++)
                    {
                        var w = t.Wraps[i];
                        var round1 = new RopeCircle(w);
                        int bears = t.Runs[s].BearsOn(round1);
                        w.Past = !t.Runs[s].Clears(round1) && (w.Past || bears == 0);   // (across it, and not from its rim)
                        if (w.Past || bears == 0) continue;
                        on = i;
                        w.Back ^= bears < 0;
                    }

                if (on < 0) break;
                t.Wraps[on].Off = false;
            }

            // its points
            var way = t.WayPoints;
            way.Clear();
            way.Add(t.Runs[0].From);
            for (int s = 0; s < t.On.Count; s++)
            {
                var w = t.Wraps[t.On[s]];
                var round = new RopeCircle(w);
                Vec3 first = t.Runs[s].OutTo, across = round.N.Cross(first) * round.Side;
                int pieces = PiecesOf(w);   // (of many turns, the first and what is over)
                double arc = w.Angle - 2 * Math.PI * Math.Max(0, Math.Floor(w.Angle / (2 * Math.PI)) - 1);
                for (int q = 0; q <= pieces; q++) way.Add(round.C + (first * Math.Cos(arc * q / pieces) + across * Math.Sin(arc * q / pieces)) * round.R);
            }

            way.Add(t.Runs[t.On.Count].To);
            return true;
        }

        /// <summary>The pieces the arc on a wrap is drawn in.</summary>
        internal static int PiecesOf(TetherWrap w) => w.Angle < 2 * Math.PI ? 8 : 16;

        /// <summary>
        /// [ip-sarim] Where an end of the rope is: tied to a drum it winds on, within its circle, at the rim there, the way out to it a length of its own.
        /// </summary>
        private static Vec3 EndOf(SceneBody? body, Vec3 at, TetherWrap w, ref double path, out bool tied)
        {
            tied = false;
            if (body == null || !ReferenceEquals(body, w.Body)) return at;
            var on = new RopeCircle(w);
            var way = at - on.C;
            way -= on.N * way.Dot(on.N);
            double out1 = way.Length;
            if (!(out1 <= on.R * 1.001 + 1e-6) || out1 < 1e-9) return at;
            tied = true;
            path += Math.Max(0, on.R - out1);
            return at + way * (on.R / out1 - 1);
        }

        /// <summary>[ip-sarim] The runs round the wraps the rope lies on, and its length; <paramref name="off"/>: the wrap it has come off the most, or where it cannot be laid the one that is in the way, −1 none.</summary>
        private static bool LayRuns(SceneTether t, out int off)
        {
            int n = t.On.Count;
            if (t.Runs.Length != n + 1) t.Runs = new RopeRun[n + 1];
            off = -1;
            double path = 0, least = 0;
            Vec3 a = EndOf(t.A, t.WorldA, t.Wraps[0], ref path, out bool tiedA), b = EndOf(t.B, t.WorldB, t.Wraps[t.Wraps.Count - 1], ref path, out bool tiedB);
            var from = RopeCircle.At(a);
            for (int s = 0; s <= n; s++)
            {
                var to = s < n ? new RopeCircle(t.Wraps[t.On[s]]) : RopeCircle.At(b);
                if (tiedA && s == 0 && n > 0 && t.On[0] == 0) t.Runs[s] = RopeRun.None(a, to);
                else if (tiedB && s == n && n > 0 && t.On[n - 1] == t.Wraps.Count - 1) t.Runs[s] = RopeRun.None(b, from);
                else if (!RopeRun.Lay(from, to, out t.Runs[s]))
                {
                    // the wrap that is in the way (one it has never been laid on is a rope that is wrong from the start)
                    if (from.Holds(to.C)) off = t.On[s - 1];
                    else if (to.Holds(from.C) || to.Overlaps(from)) off = t.On[s];
                    if (off >= 0 && !t.Wraps[off].Laid) off = -1;
                    return false;
                }

                path += (t.Runs[s].To - t.Runs[s].From).Length;
                if (s > 0)
                {
                    // the arc from where the run before meets the wrap round to where this one leaves it, the rope's own way round
                    var w = t.Wraps[t.On[s - 1]];
                    Vec3 first = t.Runs[s - 1].OutTo, last = t.Runs[s].OutFrom;
                    double arc = Math.Atan2(from.Side * from.N.Dot(first.Cross(last)), first.Dot(last));
                    if (from.Side == 0) arc = Math.Atan2(t.Runs[s - 1].Along.Cross(t.Runs[s].Along).Length, t.Runs[s - 1].Along.Dot(t.Runs[s].Along));   // [tel-halka] a hole
                    else if (from.R == 0) arc = Math.Abs(arc);   // (an eye, which holds it whichever way it bends)
                    else if (w.Laid) arc += 2 * Math.PI * Math.Round((w.Angle - arc) / (2 * Math.PI));
                    else arc += 2 * Math.PI * (Math.Max(0, w.Turns) + (arc < -1e-9 ? 1 : 0));   // (running straight past, it lies on nothing)
                    (w.Laid, w.Angle) = (true, arc);
                    path += from.R * arc;
                    if (arc < least) (off, least) = (t.On[s - 1], arc);
                }

                from = to;
            }

            t.Path = path;
            return true;
        }

        /// <summary>
        /// [dr-ip-makara] The rows of tether <paramref name="t"/> wrapped round parts, its ends on bodies <paramref name="a"/> and
        /// <paramref name="b"/>; false when it pulls nothing (slack, cannot be laid, a wrap's part gone, nothing on it can move).
        /// </summary>
        private bool PrepareRope(SceneTether t, int a, int b, double h)
        {
            if (!LayRope(t)) return false;
            foreach (var w in t.Wraps)
                if (TetherSlot(w.Body) == -2) return false;   // a part it wraps is no longer in the scene
            int n = t.On.Count;
            var slot = Scratch(ref _ropeSlots, n + 2);
            (slot[0], slot[n + 1]) = (a, b);
            for (int i = 0; i < n; i++) slot[i + 1] = TetherSlot(t.Wraps[t.On[i]].Body);

            // nothing on it can move (all fixed, or all asleep): its rows wait
            bool moves = false;
            for (int i = 0; i < n + 2 && !moves; i++) moves = slot[i] >= 0 && !Bodies[slot[i]].IsStatic && !(slot[i] < _asleep.Length && _asleep[slot[i]]);
            if (!moves) return false;
            double over = t.Path - t.Length;
            double ks = Math.Max(0, t.Stiffness), kd = Math.Max(0, t.Damping), den = kd + h * ks;
            if (!(over > 0) || den <= 0) return false;

            // how fast run s and the arcs at its ends grow, on the solver bodies (a welded group's representative) with arms from their centres
            void Grows(RopeRow row, int s, double sign)
            {
                ref var run = ref t.Runs[s];
                One(slot[s], run.From, -run.Along * sign, run.TurnFrom * sign);
                One(slot[s + 1], run.To, run.Along * sign, run.TurnTo * sign);
                void One(int body, Vec3 at, Vec3 along, Vec3 turn)
                {
                    int on = body >= 0 && InWeldGroup(body) ? SolverIndex(body) : body;
                    var centre = body < 0 ? Vec3.Zero : on != body || InWeldGroup(body) ? _state[on].X : Bodies[body].Position;
                    AddTerm(row, on, along, (at - centre).Cross(along) + turn);
                }
            }

            double Weighs(RopeRow row)
            {
                double k = 0;
                for (int q = 0; q < row.Count; q++) k += Term(row.B[q], row.L[q], row.A[q]);
                return k;
            }

            var len = NextRopeRow();
            int firstRow = _ropeCount - 1;
            len.Tether = t;
            len.First = firstRow;
            len.Wrap = 0;
            for (int s = 0; s <= n; s++) Grows(len, s, 1);
            double all = Weighs(len);
            if (!(all > 1e-15))
            {
                _ropeCount = firstRow;
                return false;
            }

            len.Mass = 1 / all;
            len.Err = over;
            len.Gamma = 1 / (h * den);
            len.BiasCoef = ks / den;
            len.MaxImp = double.IsPositiveInfinity(t.MaxForce) ? double.PositiveInfinity : Math.Max(0, t.MaxForce) * h;

            // no slip at each wrap: as much rope as leaves the runs and arcs before it goes on to its rim
            for (int j = 1; j <= n; j++)
            {
                var w = t.Wraps[t.On[j - 1]];
                if (slot[j] < 0 && w.Friction <= 0) continue;   // a fixed, frictionless guide: nothing to hold
                var row = NextRopeRow();
                row.Tether = t;
                row.First = firstRow;
                row.Wrap = t.On[j - 1] + 1;
                for (int s = 0; s < j; s++) Grows(row, s, -1);
                double k = Weighs(row);
                if (!(k > 1e-15))
                {
                    _ropeCount--;
                    continue;
                }

                row.Mass = 1 / k;
                double mt = w.Friction * w.Angle;
                row.Capstan = double.IsNaN(mt) ? 1 : Math.Exp(Math.Min(50, Math.Max(0, mt)));   // e^(μθ)
            }

            // warm start: the impulses it ended its last substep with
            if (t.RopeImpulse.Length == t.Wraps.Count + 1)
                for (int q = firstRow; q < _ropeCount; q++) _ropePool[q].Acc = t.RopeImpulse[_ropePool[q].Wrap];
            return true;
        }

        private int[] _ropeSlots = Array.Empty<int>();

        /// <summary>
        /// [dr-ip-makara] The length of a wrapped tether's way where its ends and parts are now (m): what a rope laid just taut
        /// is long. Its way's points are kept as well.
        /// </summary>
        public double MeasureWrapped(SceneTether t)
        {
            if (t.Wraps.Count == 0) return (t.WorldB - t.WorldA).Length;
            double path = t.Path;
            bool laid = LayRope(t);
            (path, t.Path) = (t.Path, path);
            return laid ? path : 0;
        }

        /// <summary>[ip-darbe] The wrapped tethers' parts joined into one island each, and their rows numbered with it.</summary>
        private void JoinRopes()
        {
            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                int one = AnyMoving(_ropePool[r.First]);
                for (int q = 0; q < r.Count; q++) JoinIslands(one, r.B[q]);
            }
        }

        private void NumberRopes()
        {
            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                r.Island = r.First < i ? _ropePool[r.First].Island : Math.Max(0, IslandOf(AnyMoving(r), -1));
            }
        }

        private int AnyMoving(RopeRow r)
        {
            for (int q = 0; q < r.Count; q++)
                if (Moves(r.B[q])) return r.B[q];
            return -1;
        }

        /// <summary>[ip-darbe] Whether a wrapped tether pulls in island <paramref name="k"/> (all: −1).</summary>
        private bool Roped(int k)
        {
            for (int i = 0; i < _ropeCount; i++)
                if (k < 0 || _ropePool[i].Island == k) return true;
            return false;
        }

        private void PushRope(RopeRow r, double impulse)
        {
            for (int q = 0; q < r.Count; q++) Push(r.B[q], r.L[q], r.A[q], impulse, r.Island);
            if (r.GroundL.LengthSquared + r.GroundA.LengthSquared == 0) return;
            _groundLinear[r.Island + 1] -= r.GroundL * impulse;   // [defter-ada]
            _groundAngular[r.Island + 1] -= r.GroundA * impulse;
        }

        /// <summary>[dr-ip-makara] The warm start of island <paramref name="k"/>'s wrapped tethers: last substep's impulses applied again.</summary>
        private void WarmRopes(int k)
        {
            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                if (r.Acc != 0 && (k < 0 || r.Island == k)) PushRope(r, r.Acc);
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

        /// <summary>[dr-ip-makara] One pass over the rows of island <paramref name="k"/>'s wrapped tethers (all: −1).</summary>
        private void SolveRopes(int k)
        {
            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                if (k >= 0 && r.Island != k) continue;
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
                if (lambda != 0) PushRope(r, lambda);
            }
        }

        /// <summary>[dr-ip-makara] The impulses of island <paramref name="k"/>'s rows (all: −1) back to their tethers: the warm start.</summary>
        private void KeepRopes(int k)
        {
            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                if (k >= 0 && r.Island != k) continue;
                var t = r.Tether;
                if (t.RopeImpulse.Length != t.Wraps.Count + 1) t.RopeImpulse = new double[t.Wraps.Count + 1];
                if (r.Wrap == 0) Array.Clear(t.RopeImpulse, 0, t.RopeImpulse.Length);
                t.RopeImpulse[r.Wrap] = r.Acc;
            }
        }

        /// <summary>[dr-ip-makara] What the substep gave, a blow and its bounce with it, to the tethers' books: the pull, and the wraps' two sides.</summary>
        private void BookRopes()
        {
            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                if (r.Wrap == 0)
                {
                    r.Tether.StepImpulse -= r.Acc;
                    continue;
                }

                var w = r.Tether.Wraps[r.Wrap - 1];
                w.GivenB += RopePull(r, r.Wrap);
                w.GivenA += RopePull(r, r.Wrap - 1);
            }
        }
    }
}
