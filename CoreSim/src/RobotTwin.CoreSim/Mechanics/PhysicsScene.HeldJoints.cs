using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneJoint
    {
        /// <summary>
        /// [tutulan-eklem] Held still this step by what holds it (its drive at rest, its stop, its friction): it rides with the
        /// rigid body it hangs on, as a weld, until its load is more than they hold.
        /// </summary>
        public bool Held { get; internal set; }

        /// <summary>[tutulan-eklem] How long (s) it has not moved.</summary>
        internal double StillFor;

        /// <summary>[tutulan-eklem] Whether it carried its load in its group's tree this step (a joint closing a loop carries none).</summary>
        internal bool Carried;

        /// <summary>[tutulan-takim] Its place among the joints that can be held (−1: none).</summary>
        internal int HoldNode = -1;

        /// <summary>[tutulan-takim] While held: the load it carried in its group's tree, and its drive's push, as last weighed.</summary>
        internal double HeldLoad, HeldPush;

        /// <summary>[tutulan-takim] How finely that load is known: the rounding of what its train carries.</summary>
        internal double HeldNoise;

        /// <summary>[tutulan-takim] Parts that cannot move (the ground) push on what hangs beyond it, and what of its load is theirs.</summary>
        internal bool Grounded;
        internal double GroundLoad;

        /// <summary>[tutulan-takim] Where the ground meets what hangs beyond it: how far from its axis (a wheel's radius; 0 for a slider), and from its group's centre (m).</summary>
        internal double GroundArm, GroundLever;

        /// <summary>
        /// [tutulan-takim] Held with the ground under it: its load without the ground's part, what all but the ground asked of its
        /// group, and what holds its train, as they were when it was taken to stand; and its drive's torque as last solved.
        /// </summary>
        internal bool HeldBased;
        internal double HeldOther, HeldHolds, HeldDrive, HeldBodyMass;
        internal int HeldStops;

        /// <summary>[tutulan-takim] What its drive and its friction gave together (N·m) as last solved, and whether it still gives that: its train stands on the ground as it stood.</summary>
        internal double HeldGiven;
        internal bool StandsAsSolved;
        internal Vec3 HeldOtherForce, HeldOtherTorque;

        /// <summary>[tutulan-takim] A train's first joint: how long it stands before it is held, whether it was let go by its loads and has not gone since, and for how long it has moved since.</summary>
        internal double HoldWait, MovedFor;
        internal bool Tried;
    }

    /// <summary>
    /// [tutulan-eklem] A hinge or a slider that stands still where something holds it — its drive asking for no speed, its stop,
    /// its friction — moves as part of the rigid body it hangs on: a car's closed doors and bonnet, held shut by their drives,
    /// were seven joints more in the system its chassis was solved with each substep, and made it run at half the speed. Its
    /// load comes from the group's inverse dynamics like a weld's; the step that load passes what holds it that way (the drive's
    /// torque, the friction; a stop holds without end on its own side) it is let go and solved as a joint again, from rest. A
    /// joint sprung, pushed by a constant torque or breakable is never held.
    /// <para>
    /// [tutulan-takim] Joints that cannot move without each other stand or go as one train: those a gear, a belt or a screw ties,
    /// and those that turn the same rigid parts about one line side by side (a motor's shaft and the hinge drawn for the piece
    /// fixed on it). Held one by one they were wrong both ways. A geared joint was never held, so a standing car's four wheels,
    /// its shaft and its belted steering were solved every substep. And the hinge beside a held motor stood inside the motor's
    /// rigid body, so the wheels geared to it were locked to the car: no pull on them reached the motor, which carried nothing
    /// and was never turned back. A train is held when every joint of it has stood still, and while there are pulls its teeth
    /// can pass that leave each joint's load within what holds that joint: a rigid mesh passes any pull, one with play only
    /// where a flank touches and only the way that flank pushes, a stretched belt what its stretch gives, and a mesh that
    /// loses a share of what it passes holds that share itself (a fine screw holds its nut). The step no such pulls are left
    /// the whole train is let go. A drive that is a damper toward a speed pushes at rest with that speed's torque: a servo
    /// short of its place, pushing with less than its own gears' friction, stands held, and is let go as its push grows.
    /// </para>
    /// <para>
    /// What the ground gives is no load. A wheel's share of its car's weight and grip is whatever the ground's push on four
    /// wheels happens to be: with the wheels held it settles at a self-balanced pattern, 0.3 mN·m about an axle whose bearing
    /// holds 0.08, that is gone the moment the wheel may turn. So a train with a part on the ground (or on anything that cannot
    /// move) is not weighed joint by joint: it stood when it was taken, and it stands until something other than the ground
    /// changes (a joint's load without the ground's part, what all but the ground ask of its body by more than its joints on
    /// the ground hold there themselves, what holds it, a drive's push). Then it is let go and the solver says whether it moves. A train let go that did not move is taken again after
    /// twice the wait, up to 3.2 s.
    /// </para>
    /// </summary>
    public sealed partial class SceneBody
    {
        /// <summary>[adim-basi-tarti] What pushed it from outside in the step its train was last weighed (N, N·m).</summary>
        internal Vec3 WeighedForce, WeighedTorque;
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>Joints at rest are held as part of the body they ride on (default). Off: every joint is solved each substep.</summary>
        public bool HoldJoints { get; set; } = true;

        /// <summary>How long (s) a joint stands still before it is held.</summary>
        private const double HoldAfter = 0.05;

        /// <summary>The speed (rad/s; a slider's m/s at a tenth) under which a joint stands still, and how near its stop it is at it.</summary>
        private const double HoldStill = 1e-3, HoldNear = 2e-3;

        /// <summary>[tutulan-takim] How near a flank of its play a mesh passes a pull (rad or m), and the share of what holds a joint within which its load is held.</summary>
        private const double HoldTouch = 1e-5, HoldSlack = 1e-6;

        /// <summary>[tutulan-takim] The share of the most a train's joints carry that is rounding in the load of each.</summary>
        private const double HoldRounding = 1e-12;

        /// <summary>[tutulan-takim] The change, as a share, that lets a train standing on the ground go: of what holds it for a joint's load, of its body's load for that.</summary>
        private const double HoldJointChange = 1e-3, HoldBodyChange = 1e-4;

        // [tutulan-takim] The joints that can be held (nodes), what ties two of them (links: a coupling, or null for two side by
        // side) and the trains they make, each a run of _hOrder breadth first from its first. Kept while what they were found
        // from stands (SameTrains): the joints that can be held and the fixed welds, in their order, with their two places, the
        // couplings and whether each is solved.
        private int _holdNodes, _holdLinks, _holdTrains;
        private SceneJoint?[] _kJoint = new SceneJoint?[16];
        private long[] _kPlaces = new long[16];
        private SceneCoupling?[] _kCoupling = new SceneCoupling?[4];
        private bool[] _kSolved = new bool[4];
        private int _kJoints = -1, _kCouplings, _kBodies;
        private SceneJoint[] _hJoint = new SceneJoint[8];
        private int[] _hHead = new int[8], _hTrain = new int[8], _hOrder = new int[8], _hUp = new int[8], _tStart = new int[9];
        private bool[] _hBlocked = new bool[8], _tHoldable = new bool[8];
        private int[] _hNext = new int[16], _hTo = new int[16];   // by half link: 2k from its A, 2k + 1 from its B
        private SceneCoupling?[] _lCoupling = new SceneCoupling?[8];
        private int[] _lA = new int[8], _lB = new int[8];
        private double[] _lSide = new double[8];
        private double[] _hLo = new double[8], _hHi = new double[8], _hSumLo = new double[8], _hSumHi = new double[8], _hNeed = new double[8], _hGiven = new double[8];
        private double[] _lMLo = new double[8], _lMHi = new double[8], _lGLo = new double[8], _lGHi = new double[8], _lG = new double[8];
        private int[] _rigidUf = new int[16];
        private readonly Dictionary<long, int> _hBetween = new Dictionary<long, int>();

        /// <summary>Which joints are held this step (before the welded groups are gathered).</summary>
        private void ChooseHeld(double dt)
        {
            if (!HoldJoints)
            {
                if (_kJoints < 0 && _holdNodes == 0) return;
                foreach (var j in Joints)
                {
                    j.Held = false;
                    j.StillFor = 0;
                    j.HoldNode = -1;
                }

                _kJoints = -1;
                _holdNodes = _holdTrains = 0;
                return;
            }

            if (SameTrains()) WeighAhead();
            else FindTrains();

            for (int t = 0; t < _holdTrains; t++)
            {
                int from = _tStart[t], to = _tStart[t + 1];
                bool may = _tHoldable[t], all = true, any = false, pushed = false, ahead = false;
                double holds = 0;
                for (int q = from; q < to && may; q++)
                {
                    var j = _hJoint[_hOrder[q]];
                    may = MayHold(j);
                    HoldsUpTo(j, out double up, out double down);
                    holds += up + down;
                    all &= j.Held;
                    any |= j.Held;
                    pushed |= j.Held && PushOf(j) != j.HeldPush;
                    ahead |= j.Held && _groupOf[j.ChildSlot] is { Ahead: true };
                }

                var first = _hJoint[_hOrder[from]];
                if (!may || !(holds > 0))
                {
                    LetGo(t);
                    first.Tried = false;
                    first.HoldWait = 0;
                    continue;
                }

                if (all)
                {
                    // until its load lets it go (ReleaseHeld), or a drive's push has changed since its loads were weighed
                    if (pushed && !(first.HeldBased ? PushesWithin(t) : TrainHolds(t, false)) || ahead && !(first.HeldBased ? StandsOnGround(t, first) : TrainHolds(t, false))) LetGo(t, true);
                    continue;
                }

                if (any) LetGo(t);   // a train stands or goes as one
                bool ready = true, moved = false;
                double wait = Math.Max(HoldAfter, first.HoldWait);
                for (int q = from; q < to; q++)
                {
                    var j = _hJoint[_hOrder[q]];
                    double still = j.Kind == JointKind.Slider ? 0.1 * HoldStill : HoldStill;
                    j.StillFor = Math.Abs(j.Speed) < still ? j.StillFor + dt : 0;
                    ready &= j.StillFor >= wait;
                    moved |= j.StillFor == 0;
                }

                if (first.Tried && moved && (first.MovedFor += dt) >= HoldAfter)
                {
                    // let go, it went (a wheel easing the ground's grip jumps for a few steps; this is longer): taken again as any train that comes to rest
                    first.Tried = false;
                    first.HoldWait = 0;
                }

                if (!ready) continue;
                if (first.Tried) first.HoldWait = Math.Min(2 * wait, 64 * HoldAfter);   // let go, it stood: the next wait is twice this one
                first.Tried = false;
                first.HeldBased = false;
                for (int q = from; q < to; q++)
                {
                    var j = _hJoint[_hOrder[q]];
                    j.Held = true;
                    j.HeldLoad = 0;
                    j.HeldPush = PushOf(j);
                    j.HeldDrive = j.DriveTorque;
                    j.HeldGiven = _h > 0 ? (j.Impulse[RoleDrive] + j.Impulse[RoleFriction]) / _h : 0;
                    j.StandsAsSolved = false;
                }
            }
        }

        /// <summary>
        /// [adim-basi-tarti] What the held joints will carry in this step, before it: what pushes from outside is known as it begins, and by as much as
        /// that has changed since they were weighed the loads change with it. Weighed only as a step ends, a train a load came to stood that step still and
        /// went the next: a millisecond late, 0.3 % of its way after 0.7 s.
        /// </summary>
        private void WeighAhead()
        {
            foreach (var g in _weldGroups)
            {
                g.Ahead = false;
                if (!g.Weighed || Asleep(g.Rep)) continue;
                int m = g.Members.Count;
                Vec3 force = Vec3.Zero, torque = Vec3.Zero;
                for (int n = 0; n < m; n++)
                {
                    var b = Bodies[g.Members[n]];
                    Vec3 f = b.ExternalForce - b.WeighedForce, t = b.ExternalTorque - b.WeighedTorque;
                    if (f.LengthSquared == 0 && t.LengthSquared == 0) continue;
                    g.Ahead = true;
                    force += f;
                    torque += t + (b.Position - g.X).Cross(f);
                }

                if (!g.Ahead) continue;
                bool stands = g.Anchored;   // (on the ground it stands until it is let go)
                foreach (var j in g.Welds) stands |= j.Held && j.Grounded;
                Vec3 a = stands ? Vec3.Zero : force / g.Mass, turn = stands ? Vec3.Zero : GroupInertia(g).Inverse() * torque;
                var q = Mat3.FromQuat(g.Q);
                var back = q.Transpose();
                Vec3[] subF = g.Force, subT = g.Torque;   // each part's, then with all beyond it; the torques about the group's centre
                if (g.Anchored) (subF[m], subT[m]) = (Vec3.Zero, Vec3.Zero);
                for (int n = 0; n < m; n++)
                {
                    var b = Bodies[g.Members[n]];
                    var at = b.Position - g.X;
                    var f = (a + turn.Cross(at)) * b.Mass - (b.ExternalForce - b.WeighedForce);
                    subF[n] = f;
                    subT[n] = q * (g.Own[n] * (back * turn)) - (b.ExternalTorque - b.WeighedTorque) + at.Cross(f);
                }

                for (int i = g.Reached - 1; i > 0; i--)
                {
                    int v = g.Order[i], u = g.Parent[v];
                    var j = g.Edge[v]!;
                    if (j.Held)
                    {
                        var axis = j.WorldAxis.Normalized() * (j.ChildSlot == g.Members[v] ? 1 : -1);
                        double more = j.Kind == JointKind.Slider ? subF[v].Dot(axis) : (subT[v] - (j.WorldAnchor - g.X).Cross(subF[v])).Dot(axis);
                        j.HeldLoad += more;
                        j.HeldNoise += HoldRounding * (j.Kind == JointKind.Slider ? subF[v].Length : subT[v].Length + (j.WorldAnchor - g.X).Length * subF[v].Length);
                    }

                    subF[u] += subF[v];
                    subT[u] += subT[v];
                }

                g.OtherForce += force;
                g.OtherTorque += torque;
            }
        }

        /// <summary>A joint between two parts that move: the only kind held.</summary>
        private bool CanBeHeld(SceneJoint j)
        {
            if (!j.Enabled || j.Broken || j.B == null || j.Kind is not (JointKind.Hinge or JointKind.Slider)) return false;
            int p = j.ParentSlot, c = j.ChildSlot;
            return p >= 0 && c >= 0 && p != c && !Bodies[p].IsStatic && !Bodies[c].IsStatic;
        }

        /// <summary>Whether what acts in the joint now leaves it to be held: nothing in it that pushes whatever its speed, bends or breaks.</summary>
        private static bool MayHold(SceneJoint j)
        {
            if (!double.IsPositiveInfinity(j.BreakForce) || !double.IsPositiveInfinity(j.BreakTorque)) return false;
            if (j.MotorTorque != 0 || j.SpringStiffness != 0 || j.YieldTorque > 0) return false;
            if (j.Drive == JointDrive.Position) return false;
            // a drive that holds its speed whatever it takes, asked to turn; one that is a damper toward a speed only pushes (PushOf)
            return !(j.RigidDrive && Math.Abs(j.TargetSpeed) > (j.Kind == JointKind.Slider ? 0.1 * HoldStill : HoldStill));
        }

        /// <summary>
        /// [tutulan-takim] What its drive gives the child at rest (N·m or N): a damper toward a speed pushes with that speed's
        /// torque, an inertia behind the drive [rotor-satir] with what turns it, each up to the drive's most.
        /// </summary>
        private static double PushOf(SceneJoint j) =>
            j.Drive != JointDrive.Velocity || j.RigidDrive ? 0
            : Math.Max(-j.MaxTorque, Math.Min(j.MaxTorque, j.DriveInertia > 0 ? j.DriveInertia * j.DriveGain : j.Damping * j.TargetSpeed));

        /// <summary>The most the joint's holders give the child turning it each way about the axis (or along it): N·m or N.</summary>
        private static void HoldsUpTo(SceneJoint j, out double up, out double down)
        {
            double both = j.Friction + j.BearingFriction + j.FitFriction + (j.RigidDrive ? j.MaxTorque : 0);
            up = down = both;
            double near = j.Kind == JointKind.Slider ? 0.1 * HoldNear : HoldNear;
            if (j.Lower is double lo && j.Angle <= lo + near) up = double.PositiveInfinity;   // its stop pushes it back up
            if (j.Upper is double hi && j.Angle >= hi - near) down = double.PositiveInfinity;
        }

        /// <summary>Lets go of the held trains whose loads passed what holds them (after the welds' loads are known).</summary>
        private void ReleaseHeld()
        {
            for (int t = 0; t < _holdTrains; t++)
            {
                int from = _tStart[t], to = _tStart[t + 1];
                if (!_hJoint[_hOrder[from]].Held) continue;
                bool ok = true;
                for (int q = from; q < to && ok; q++)
                {
                    var j = _hJoint[_hOrder[q]];
                    ok = SameWeldGroup(j.ParentSlot, j.ChildSlot);
                }

                double force = 0, torque = 0;
                for (int q = from; q < to && ok; q++)
                {
                    int v = _hOrder[q];
                    var j = _hJoint[v];
                    if (j.Carried)
                    {
                        force = Math.Max(force, j.ReactionForce.Length);
                        torque = Math.Max(torque, j.ReactionTorque.Length);
                        var axis = j.WorldAxis.Normalized();
                        j.HeldLoad = j.Kind == JointKind.Slider ? j.ReactionForce.Dot(axis) : j.ReactionTorque.Dot(axis);
                    }
                    else
                    {
                        // closing a loop it has no load of its own: the one beside it carries what both turn, another's is not known
                        j.HeldLoad = 0;
                        ok = BesideCarried(v);
                    }
                }

                if (!ok)
                {
                    LetGo(t);
                    continue;
                }

                bool grounded = false;
                for (int q = from; q < to; q++)
                {
                    // a wheel nothing holds and nothing loads is weighed at the rounding of its train's loads (1e-26 N·m beside
                    // 2 mN·m): asked to be nothing at all, it had the train let go the step it was taken, for good
                    var j = _hJoint[_hOrder[q]];
                    grounded |= j.Grounded;
                    double arm = (Bodies[j.ChildSlot].Position - j.WorldAnchor).Length + (Bodies[j.ParentSlot].Position - j.WorldAnchor).Length;
                    j.HeldNoise = HoldRounding * (j.Kind == JointKind.Slider ? force + (arm > 0 ? torque / arm : 0) : torque + force * arm);
                }

                var first = _hJoint[_hOrder[from]];
                for (int q = from; q < to; q++) _hJoint[_hOrder[q]].StandsAsSolved = grounded;
                if (!grounded)
                {
                    first.HeldBased = false;
                    if (!TrainHolds(t, true)) LetGo(t, true);
                    continue;
                }

                if (!StandsOnGround(t, first))
                {
                    LetGo(t, true);
                    continue;
                }

                for (int q = from; q < to; q++)
                {
                    // nothing has changed since it was solved: its drives give what they gave then
                    var j = _hJoint[_hOrder[q]];
                    j.Speed = 0;
                    j.DriveTorque = j.Drive != JointDrive.Velocity ? 0 : !j.RigidDrive ? PushOf(j) : j.HeldDrive;
                }
            }
        }

        /// <summary>
        /// [tutulan-takim] A held train on the ground whose drives' pushes have changed: whether each such joint's own holders take
        /// its push with its load (then nothing passes on to the train, which stands as it stood).
        /// </summary>
        private bool PushesWithin(int t)
        {
            for (int q = _tStart[t]; q < _tStart[t + 1]; q++)
            {
                var j = _hJoint[_hOrder[q]];
                double push = PushOf(j);
                if (push == j.HeldPush) continue;
                HoldsUpTo(j, out double up, out double down);
                double need = j.HeldLoad + (j.Grounded ? j.GroundLoad : 0) - push;
                double slack = HoldSlack * (Math.Abs(push) + (double.IsInfinity(up) ? 0 : up) + (double.IsInfinity(down) ? 0 : down)) + j.HeldNoise
                    + j.DriveSoft * (j.Kind == JointKind.Slider ? 0.1 * HoldStill : HoldStill);
                if (need > up + slack || -need > down + slack) return false;
                j.HeldPush = push;
            }

            return true;
        }

        /// <summary>
        /// [tutulan-takim] A held train with a part on the ground: whether all but the ground's push is as it was when the train
        /// was taken to stand (the first step it is asked, that is what is kept).
        /// </summary>
        private bool StandsOnGround(int t, SceneJoint first)
        {
            int from = _tStart[t], to = _tStart[t + 1];
            double holds = 0;   // what holds it, as far as that is a number,
            int stops = 0;   // and the sides a stop holds without end
            for (int q = from; q < to; q++)
            {
                HoldsUpTo(_hJoint[_hOrder[q]], out double up, out double down);
                if (double.IsInfinity(up)) stops++; else holds += up;
                if (double.IsInfinity(down)) stops++; else holds += down;
            }

            // a body that other trains have joined or left since is another body: its loads are taken anew
            for (int q = from; q < to && first.HeldBased; q++)
            {
                var j = _hJoint[_hOrder[q]];
                first.HeldBased = _groupOf[j.ChildSlot]!.Mass == j.HeldBodyMass;
            }

            if (!first.HeldBased)
            {
                first.HeldBased = true;
                first.HeldHolds = holds;
                first.HeldStops = stops;
                for (int q = from; q < to; q++)
                {
                    var j = _hJoint[_hOrder[q]];
                    var g = _groupOf[j.ChildSlot]!;
                    j.HeldOther = j.HeldLoad + (j.Grounded ? j.GroundLoad : 0);
                    j.HeldOtherForce = g.OtherForce;
                    j.HeldOtherTorque = g.OtherTorque;
                    j.HeldBodyMass = g.Mass;
                }

                return true;
            }

            // What holds it is the measure of a joint's load that matters, and of its own loss too: a gearbox holds by what it
            // carries, which on four wheels is never the same to the last digit. (Let go for a billionth less of it, a standing
            // car's wheels, shaft and motor were taken, let go the next step and solved for all but a step of every wait.)
            if (stops < first.HeldStops || first.HeldHolds - holds > HoldJointChange * 0.5 * first.HeldHolds) return false;
            // And what a change in what its body is asked can do: the ground passes it on to the joints standing on it, each of
            // which holds, of a force at the ground, its own holders over its arm there (a wheel's bearing friction over its
            // radius), all of them together since they roll together; of a torque, that times how far from the body's centre it stands.
            double bodyForce = 0, bodyTorque = 0;
            for (int q = from; q < to; q++)
            {
                var j = _hJoint[_hOrder[q]];
                HoldsUpTo(j, out double up, out double down);
                if (!j.Grounded) continue;
                double own = Math.Min(up, down) / (j.Kind == JointKind.Slider ? 1 : Math.Max(1e-4, j.GroundArm));
                bodyForce += own;
                bodyTorque += own * j.GroundLever;
            }

            for (int q = from; q < to; q++)
            {
                var j = _hJoint[_hOrder[q]];
                var g = _groupOf[j.ChildSlot]!;
                double other = j.HeldLoad + (j.Grounded ? j.GroundLoad : 0);
                if (Math.Abs(other - j.HeldOther) > HoldJointChange * 0.5 * holds + 1e-12) return false;
                double force = j.HeldOtherForce.Length;
                if ((g.OtherForce - j.HeldOtherForce).Length > bodyForce + HoldBodyChange * force + 1e-9) return false;
                if ((g.OtherTorque - j.HeldOtherTorque).Length > bodyTorque + HoldBodyChange * (j.HeldOtherTorque.Length + force * g.Reach) + 1e-12) return false;
            }

            return true;
        }

        private bool BesideCarried(int v)
        {
            for (int e = _hHead[v]; e >= 0; e = _hNext[e])
                if (_lCoupling[e >> 1] == null && _hJoint[_hTo[e]].Carried) return true;
            return false;
        }

        /// <summary>Lets a train go. <paramref name="tried"/>: by its loads, so whether it then moves is watched (a train that did not waits longer).</summary>
        private void LetGo(int t, bool tried = false)
        {
            for (int q = _tStart[t]; q < _tStart[t + 1]; q++)
            {
                var j = _hJoint[_hOrder[q]];
                j.Held = false;
                j.StillFor = 0;
            }

            if (!tried) return;
            var first = _hJoint[_hOrder[_tStart[t]]];
            first.Tried = true;
            first.MovedFor = 0;
        }

        /// <summary>
        /// [tutulan-takim] Whether the train's joints stand under their loads, from its ends inward: each joint's load, less its
        /// drive's push, less what its own holders give, is left to the link toward the train's first joint; a link passes what
        /// its mesh can (<see cref="Mesh"/>). With <paramref name="write"/> (a step's end) the joints' speeds and drives and the
        /// couplings' loads are set to the standing train's, each mesh carrying the least that does.
        /// </summary>
        private bool TrainHolds(int t, bool write)
        {
            int from = _tStart[t], to = _tStart[t + 1];
            for (int q = from; q < to; q++) _hSumLo[_hOrder[q]] = _hSumHi[_hOrder[q]] = 0;
            bool holds = true;
            for (int q = to - 1; q >= from && holds; q--)
            {
                int v = _hOrder[q];
                var j = _hJoint[v];
                HoldsUpTo(j, out double up, out double down);
                double push = PushOf(j), need = j.HeldLoad - push;
                // within a millionth of what holds it; and a damper's push is its speed's: creeping under the speed that counts as still, it stands
                double slack = HoldSlack * (Math.Abs(push) + (double.IsInfinity(up) ? 0 : up) + (double.IsInfinity(down) ? 0 : down)) + j.HeldNoise;
                if (push != 0) slack += j.DriveSoft * (j.Kind == JointKind.Slider ? 0.1 * HoldStill : HoldStill);
                // what the link toward the first joint must give it
                double lo = need - _hSumHi[v] - up - slack, hi = need - _hSumLo[v] + down + slack;
                _hNeed[v] = need;
                _hLo[v] = lo;
                _hHi[v] = hi;
                int k = _hUp[v];
                if (k < 0)
                {
                    holds = lo <= 0 && hi >= 0;
                    break;
                }

                Mesh(k, out double least, out double most, out double ratio, out double loss);
                double mlo, mhi, glo, ghi;
                if (_lB[k] == v)
                {
                    // the pull m is −m on this joint, ratio·m on the other, more or less the mesh's own friction
                    mlo = Math.Max(-hi, least);
                    mhi = Math.Min(-lo, most);
                    Span(mlo, mhi, ratio, out double xlo, out double xhi);
                    glo = Math.Min(Less(xlo, loss), Less(xhi, loss));
                    ghi = Math.Max(More(xlo, loss), More(xhi, loss));
                }
                else if (ratio == 0)
                {
                    // a cam at the top of its lift: no pull along it turns this joint
                    holds = lo <= 0 && hi >= 0;
                    mlo = least;
                    mhi = most;
                    glo = -mhi;
                    ghi = -mlo;
                }
                else
                {
                    // ratio·m on this joint, more or less the mesh's friction, which acts here; −m on the other
                    double xlo = double.IsNegativeInfinity(lo) ? lo : lo > 0 ? lo / (1 + loss) : loss < 1 ? lo / (1 - loss) : double.NegativeInfinity;
                    double xhi = double.IsPositiveInfinity(hi) ? hi : hi < 0 ? hi / (1 + loss) : loss < 1 ? hi / (1 - loss) : double.PositiveInfinity;
                    Span(xlo, xhi, 1 / ratio, out mlo, out mhi);
                    mlo = Math.Max(mlo, least);
                    mhi = Math.Min(mhi, most);
                    glo = -mhi;
                    ghi = -mlo;
                }

                if (!(mlo <= mhi)) holds = false;
                _lMLo[k] = mlo;
                _lMHi[k] = mhi;
                _lGLo[k] = glo;
                _lGHi[k] = ghi;
                int p = _lA[k] == v ? _lB[k] : _lA[k];
                _hSumLo[p] += glo;
                _hSumHi[p] += ghi;
            }

            if (!write) return holds;
            if (!holds)
            {
                // let go from rest, each joint's drive at what its own load asked of it
                for (int q = from; q < to; q++)
                {
                    var j = _hJoint[_hOrder[q]];
                    Stand(j, j.HeldLoad - PushOf(j));
                }

                return false;
            }

            for (int q = from; q < to; q++)
            {
                int v = _hOrder[q];
                var j = _hJoint[v];
                HoldsUpTo(j, out double up, out double down);
                double asked = _hNeed[v] - (_hUp[v] < 0 ? 0 : _hGiven[v]), sum = 0;
                // its links away from the first joint each give the least they can; its own holders the rest, as far as they go
                for (int e = _hHead[v]; e >= 0; e = _hNext[e])
                {
                    int k = e >> 1;
                    if (_hUp[_hTo[e]] != k || k == _hUp[v]) continue;
                    _lG[k] = Math.Max(_lGLo[k], Math.Min(_lGHi[k], 0));
                    sum += _lG[k];
                }

                double own = Math.Max(-down, Math.Min(up, asked - sum)), left = asked - sum - own;
                for (int e = _hHead[v]; e >= 0; e = _hNext[e])
                {
                    int k = e >> 1, w = _hTo[e];
                    if (_hUp[w] != k || k == _hUp[v]) continue;
                    if (left != 0)
                    {
                        double more = left > 0 ? Math.Min(left, _lGHi[k] - _lG[k]) : Math.Max(left, _lGLo[k] - _lG[k]);
                        if (!double.IsNaN(more))
                        {
                            _lG[k] += more;
                            left -= more;
                        }
                    }

                    Mesh(k, out _, out _, out double ratio, out double loss);
                    double g = _lG[k], m;
                    if (_lB[k] == w)
                    {
                        Span(_lMLo[k], _lMHi[k], ratio, out double xlo, out double xhi);
                        double x = Math.Max(xlo, Math.Min(xhi, g));
                        if (Math.Abs(g - x) > loss * Math.Abs(x))
                        {
                            // past the pulls' own range: one whose friction reaches it
                            if (!double.IsInfinity(xhi) && Math.Abs(g - xhi) <= loss * Math.Abs(xhi)) x = xhi;
                            else if (!double.IsInfinity(xlo) && Math.Abs(g - xlo) <= loss * Math.Abs(xlo)) x = xlo;
                        }

                        m = ratio != 0 ? x / ratio : Math.Max(_lMLo[k], Math.Min(_lMHi[k], 0));
                        _hGiven[w] = -m;
                    }
                    else
                    {
                        m = -g;
                        _hGiven[w] = Math.Max(_hLo[w], Math.Min(_hHi[w], ratio * m));
                    }

                    if (_lCoupling[k] is { } c) Carry(c, m);
                }

                Stand(j, own);
                j.HeldPush = PushOf(j);
            }

            return true;
        }

        /// <summary>A held joint's readings: at rest, its drive giving <paramref name="own"/> of what holds it (a stop takes its own side's whole).</summary>
        private static void Stand(SceneJoint j, double own)
        {
            j.Speed = 0;
            if (j.Drive != JointDrive.Velocity) j.DriveTorque = 0;
            else if (!j.RigidDrive) j.DriveTorque = PushOf(j);
            else
            {
                HoldsUpTo(j, out double up, out double down);
                bool stop = (own > 0 && double.IsPositiveInfinity(up)) || (own < 0 && double.IsPositiveInfinity(down));
                j.DriveTorque = stop ? 0 : own;
            }
        }

        /// <summary>A held coupling's load: what its mesh carries in the standing train, and the impulse it starts from when let go.</summary>
        private void Carry(SceneCoupling c, double m)
        {
            if (double.IsNaN(m) || double.IsInfinity(m)) return;
            (c.Load, c.PushOnA, c.PushOnB) = (m, c.Ratio * m, -m);
            double h = c.WarmStep > 0 ? c.WarmStep : _couplingStep;   // its impulses are that substep's (Mechanics/PhysicsScene.WarmStarts.cs)
            if (c.Backlash > 0 && c.Stiffness <= 0)
            {
                c.Impulse = Math.Max(0, m) * h;
                c.ImpulseHi = Math.Max(0, -m) * h;
            }
            else
            {
                c.Impulse = m * h;
                c.ImpulseHi = 0;
            }
        }

        /// <summary>
        /// [tutulan-takim] What a link passes at rest: the pull m (ratio·m on its A, −m on its B, as the solver's row) between
        /// <paramref name="least"/> and <paramref name="most"/>, and the share of it its own friction holds on its A
        /// (<paramref name="loss"/>: 1/η − 1). Two joints side by side pass any pull, a rigid mesh too; one with play none inside
        /// it and at a flank only that flank's push; a stretching one what its stretch gives.
        /// </summary>
        private void Mesh(int k, out double least, out double most, out double ratio, out double loss)
        {
            least = double.NegativeInfinity;
            most = double.PositiveInfinity;
            loss = 0;
            var c = _lCoupling[k];
            if (c == null)
            {
                ratio = _lSide[k];
                return;
            }

            ratio = c.Ratio;
            if (c.Efficiency < 1) loss = 1 / c.Efficiency - 1;
            double err = c.Ratio * c.A.Angle - c.B.Angle - c.Offset, half = Math.Max(0, c.Backlash) / 2;
            if (c.Stiffness > 0)
            {
                least = most = -c.Stiffness * (err - Math.Max(-half, Math.Min(half, err)));
                return;
            }

            if (half <= 0) return;
            double touch = Math.Min(HoldTouch, 0.1 * half);
            if (err > -half + touch) most = 0;    // the lower flank, which pushes the gap open (m > 0), is not touching
            if (err < half - touch) least = 0;    // nor the upper
        }

        private static void Span(double a, double b, double by, out double lo, out double hi)
        {
            double x = Times(a, by), y = Times(b, by);
            lo = Math.Min(x, y);
            hi = Math.Max(x, y);
        }

        private static double Times(double x, double by) => by == 0 ? 0 : x * by;

        /// <summary>The least and the most a pull x and the friction it brings (up to loss·|x| either way) give together.</summary>
        private static double Less(double x, double loss) => x >= 0 ? Times(x, 1 - loss) : Times(x, 1 + loss);

        private static double More(double x, double loss) => x >= 0 ? Times(x, 1 + loss) : Times(x, 1 - loss);

        private static long Places(SceneJoint j, int kind) => ((long)j.ParentSlot << 34) ^ ((long)j.ChildSlot << 2) ^ kind;

        private static bool Solved(SceneCoupling c) => c.A.Enabled && !c.A.Broken && c.B.Enabled && !c.B.Broken;

        /// <summary>[tutulan-takim] Whether the trains are those last found: the same joints to hold and fixed welds between the same places, the same couplings solved.</summary>
        private bool SameTrains()
        {
            if (_kJoints < 0 || _kBodies != Bodies.Count || _kCouplings != Couplings.Count) return false;
            int n = 0;
            foreach (var j in Joints)
            {
                int kind = CanBeHeld(j) ? 1 : IsFixedWeld(j) ? 2 : 0;
                if (kind == 0) continue;
                if (n >= _kJoints || !ReferenceEquals(_kJoint[n], j) || _kPlaces[n] != Places(j, kind)) return false;
                n++;
            }

            if (n != _kJoints) return false;
            int k = 0;
            foreach (var c in Couplings)
            {
                if (!ReferenceEquals(_kCoupling[k], c) || _kSolved[k] != Solved(c)) return false;
                k++;
            }

            return true;
        }

        private int RigidFind(int i)
        {
            while (_rigidUf[i] != i)
            {
                _rigidUf[i] = _rigidUf[_rigidUf[i]];
                i = _rigidUf[i];
            }

            return i;
        }

        /// <summary>[tutulan-takim] The joints that can be held, what ties them, and the trains: found anew when <see cref="SameTrains"/> says they have changed.</summary>
        private void FindTrains()
        {
            int count = Bodies.Count;
            if (_rigidUf.Length < count) _rigidUf = new int[Math.Max(count, 2 * _rigidUf.Length)];
            for (int i = 0; i < count; i++) _rigidUf[i] = i;
            int n = 0, seen = 0;
            foreach (var j in Joints)
            {
                j.HoldNode = -1;
                int kind = CanBeHeld(j) ? 1 : IsFixedWeld(j) ? 2 : 0;
                if (kind != 0)
                {
                    if (seen == _kJoint.Length)
                    {
                        Array.Resize(ref _kJoint, 2 * seen);
                        Array.Resize(ref _kPlaces, 2 * seen);
                    }

                    _kJoint[seen] = j;
                    _kPlaces[seen++] = Places(j, kind);
                }

                if (kind == 1)
                {
                    if (n == _hJoint.Length) GrowNodes(2 * n);
                    j.HoldNode = n;
                    _hJoint[n] = j;
                    _hHead[n] = -1;
                    _hBlocked[n] = false;
                    _hTrain[n] = -1;
                    n++;
                    continue;
                }

                j.Held = false;
                j.StillFor = 0;
                if (!IsFixedWeld(j)) continue;
                int a = RigidFind(j.ParentSlot), b = RigidFind(j.ChildSlot);
                if (a != b) _rigidUf[a] = b;
            }

            Array.Clear(_kJoint, seen, _kJoint.Length - seen);
            _kJoints = seen;
            _kBodies = count;
            _kCouplings = Couplings.Count;
            if (_kCoupling.Length < _kCouplings)
            {
                _kCoupling = new SceneCoupling?[2 * _kCouplings];
                _kSolved = new bool[2 * _kCouplings];
            }

            Array.Clear(_kCoupling, 0, _kCoupling.Length);
            _holdNodes = n;
            _holdLinks = 0;
            int at = 0;
            foreach (var c in Couplings)
            {
                _kCoupling[at] = c;
                _kSolved[at++] = Solved(c);
                if (!Solved(c)) continue;   // not solved: it ties nothing
                int a = c.A.HoldNode, b = c.B.HoldNode;
                if (a >= 0 && b >= 0 && a != b) Link(c, a, b, 0);
                else
                {
                    // tied to a joint that is never held (one to the ground)
                    if (a >= 0) _hBlocked[a] = true;
                    if (b >= 0) _hBlocked[b] = true;
                }
            }

            // side by side: two joints between the same two rigid parts, turning about one line (sliding along one direction)
            _hBetween.Clear();
            for (int v = 0; v < n; v++)
            {
                var j = _hJoint[v];
                int a = RigidFind(j.ParentSlot), b = RigidFind(j.ChildSlot);
                if (a == b) continue;
                long between = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (!_hBetween.TryGetValue(between, out int u))
                {
                    _hBetween[between] = v;
                    continue;
                }

                double side = SideBySide(_hJoint[u], j, RigidFind(_hJoint[u].ParentSlot) == a);
                if (side != 0) Link(null, u, v, side);
            }

            int trains = 0, filled = 0;
            if (_tStart.Length < n + 1)
            {
                _tStart = new int[n + 1];
                _tHoldable = new bool[n];
            }

            for (int s = 0; s < n; s++)
            {
                if (_hTrain[s] >= 0) continue;
                int from = filled, halves = 0;
                bool blocked = false;
                _tStart[trains] = from;
                _hTrain[s] = trains;
                _hUp[s] = -1;
                _hOrder[filled++] = s;
                for (int q = from; q < filled; q++)
                {
                    int u = _hOrder[q];
                    blocked |= _hBlocked[u];
                    for (int e = _hHead[u]; e >= 0; e = _hNext[e])
                    {
                        halves++;
                        int w = _hTo[e];
                        if (_hTrain[w] >= 0) continue;
                        _hTrain[w] = trains;
                        _hUp[w] = e >> 1;
                        _hOrder[filled++] = w;
                    }
                }

                // a train whose ties close on themselves has no one way to stand: it is solved, as before
                _tHoldable[trains] = !blocked && halves / 2 == filled - from - 1;
                trains++;
            }

            _tStart[trains] = filled;
            _holdTrains = trains;
        }

        private void GrowNodes(int n)
        {
            Array.Resize(ref _hJoint, n);
            Array.Resize(ref _hHead, n);
            Array.Resize(ref _hTrain, n);
            Array.Resize(ref _hOrder, n);
            Array.Resize(ref _hUp, n);
            Array.Resize(ref _hBlocked, n);
            Array.Resize(ref _hLo, n);
            Array.Resize(ref _hHi, n);
            Array.Resize(ref _hSumLo, n);
            Array.Resize(ref _hSumHi, n);
            Array.Resize(ref _hNeed, n);
            Array.Resize(ref _hGiven, n);
        }

        private void Link(SceneCoupling? c, int a, int b, double side)
        {
            int k = _holdLinks++;
            if (k == _lA.Length)
            {
                int n = 2 * k;
                Array.Resize(ref _lCoupling, n);
                Array.Resize(ref _lA, n);
                Array.Resize(ref _lB, n);
                Array.Resize(ref _lSide, n);
                Array.Resize(ref _lMLo, n);
                Array.Resize(ref _lMHi, n);
                Array.Resize(ref _lGLo, n);
                Array.Resize(ref _lGHi, n);
                Array.Resize(ref _lG, n);
                Array.Resize(ref _hNext, 2 * n);
                Array.Resize(ref _hTo, 2 * n);
            }

            _lCoupling[k] = c;
            _lA[k] = a;
            _lB[k] = b;
            _lSide[k] = side;
            _hTo[2 * k] = b;
            _hNext[2 * k] = _hHead[a];
            _hHead[a] = 2 * k;
            _hTo[2 * k + 1] = a;
            _hNext[2 * k + 1] = _hHead[b];
            _hHead[b] = 2 * k + 1;
        }

        /// <summary>
        /// [tutulan-takim] Two joints between the same two rigid parts move as one when both are hinges about one line or both
        /// sliders along one direction: +1 where the second's speed is the first's, −1 where it is its opposite, 0 where they
        /// lock each other (nothing to hold together).
        /// </summary>
        private static double SideBySide(SceneJoint first, SceneJoint second, bool sameParent)
        {
            if (first.Kind != second.Kind) return 0;
            Vec3 a = first.WorldAxis.Normalized(), b = second.WorldAxis.Normalized();
            if (a.Cross(b).Length > 1e-4) return 0;
            if (first.Kind == JointKind.Hinge)
            {
                var d = second.WorldAnchor - first.WorldAnchor;
                if ((d - a * d.Dot(a)).Length > 1e-5) return 0;
            }

            return (a.Dot(b) > 0) == sameParent ? 1 : -1;
        }
    }
}
