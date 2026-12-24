using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [rotor-girdap] A fast rotor on a hinge (a prop on its motor, a flywheel, a disc on a frame) turns with the frame it rides
    /// on across its axis and spins about it: the two are a gyrostat. Stepped as a free body, its own gyroscopic step turned
    /// its momentum by its own spin, precessing it at nearly its spin rate (a radian a substep at 2000 rad/s), and the hinge
    /// dragged it back to the frame a substep late. The frame's turning across the rotor's axis died away (a 30 g drone's
    /// 5 rad/s roll lost to 0.06 rad/s in a second with its props turning) or, with a heavy rotor, grew without end (a 1 kg
    /// frame's 3.2 rad/s tumble past 150 rad/s with a 0.3 kg disc at 2000 rad/s).
    /// <para>
    /// A rotor whose spin turns it more than <see cref="FastRotorAngle"/> a substep relative to its frame is stepped as a
    /// gyrostat's: its own gyroscopic step is left out, and its whole angular momentum L_r is turned by the frame's turning
    /// instead. The frame and its rotors turn as one about their centre of mass (the rotors with the frame across their axes,
    /// not about them: a free hinge passes no torque along its axis) under τ = L_r × Ω, by the implicit midpoint rule
    /// Ω₁ = (I − ½h·S)⁻¹(I + ½h·S)·Ω₀ with S = [ΣL_r]×, which keeps ½Ωᵀ·I·Ω: the gyrostat's nutation neither dies nor grows.
    /// After the solve the rotor turns with its frame and then about its hinge, and its spin is turned with the frame's turn,
    /// so it stays about its shaft and the hinge has nothing to drag back. On a still frame (or the world) the hinge takes it all.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>[rotor-girdap] How far a hinged rotor's spin relative to its frame turns it in a substep (rad) to be stepped as a gyrostat's.</summary>
        public const double FastRotorAngle = 0.02;

        /// <summary>
        /// [doner-top] The spin, over the soft joints' own rate (<see cref="JointHertz"/>), from which a rotor's hinge is held without their
        /// give. A joint's give is a spring of 240 Hz on what it holds, and a centre off the shaft pulls with m·ω²: past 1508 rad/s it pulled
        /// harder than the spring, and what turned there swung out of its bearing.
        /// </summary>
        private const double WhirlShare = 0.2;

        private bool[] _spinHeld = new bool[16];
        private readonly List<(int Frame, int Rotor, Vec3 Axis)> _rotors = new List<(int, int, Vec3)>();
        private readonly List<(SceneJoint Joint, Vec3 V, Vec3 L, int On)> _rotorHeld = new List<(SceneJoint, Vec3, Vec3, int)>();   // [ai-katman] beside _rotors: its hinge, its motion before; what it is fixed on (−1: its hinge)
        private readonly List<SceneJoint> _fixedTies = new List<SceneJoint>();   // [hizli-sabit] the fixed joints that are solved: those that can break
        private int[] _turnParent = new int[16];   // by solver body: the frame a fast rotor turns with, else −1
        private Quat[] _turn = new Quat[16];
        private bool[] _onShaft = new bool[16];   // [mil-donusu] by solver body: a fast rotor or what is fixed on one, on a still frame too; its shaft, a point of it and whether its hinge gives
        private (Vec3 Axis, Vec3 At, bool Whirls)[] _shaft = new (Vec3, Vec3, bool)[16];
        private bool _shafts;
        private readonly List<(int Rotor, SceneJoint Joint)> _bearings = new List<(int, SceneJoint)>();   // [iki-yatak] the hinges of the rotors that turn with a frame
        private bool[] _mid = new bool[16];   // by solver body: moved by the midpoint of its velocities (a frame and its rotors)
        private Vec3[] _midV = new Vec3[16], _midW = new Vec3[16];

        /// <summary>
        /// Before the bodies' velocities are integrated: the fast hinged rotors, their own gyroscopic step left out. Of the
        /// hinge's two bodies the rotor is the one spinning about the axis (a prop on its frame, a flywheel on a light cradle,
        /// whichever the hinge names its child).
        /// </summary>
        private void FindFastRotors(int count, double h)
        {
            if (_spinHeld.Length < count)
            {
                int n = Math.Max(count, 2 * _spinHeld.Length);
                _spinHeld = new bool[n];
                _turnParent = new int[n];
                _turn = new Quat[n];
                _onShaft = new bool[n];
                _shaft = new (Vec3, Vec3, bool)[n];
                _mid = new bool[n];
                _midV = new Vec3[n];
                _midW = new Vec3[n];
            }

            Array.Clear(_spinHeld, 0, count);
            Array.Clear(_mid, 0, count);
            Array.Clear(_onShaft, 0, count);
            _shafts = false;
            _rotors.Clear();
            _rotorHeld.Clear();
            _fixedTies.Clear();
            _bearings.Clear();
            foreach (var j in Joints)
            {
                j.Whirls = false;
                if (j.Kind == JointKind.Fixed && j.Enabled && !j.Broken && j.ChildSlot >= 0 && j.ParentSlot >= 0 && !SameWeldGroup(j.ParentSlot, j.ChildSlot)) _fixedTies.Add(j);
                if (!j.Enabled || j.Broken || j.Kind != JointKind.Hinge || j.ChildSlot < 0) continue;
                int c = j.ChildSlot, p = j.ParentSlot;
                if (SameWeldGroup(p, c)) continue;
                var child = Bodies[c];
                if (child.IsStatic || Asleep(c)) continue;
                int sc = SolverIndex(c), sp = p >= 0 ? SolverIndex(p) : -1;
                var axis = child.Orientation.Rotate(j.AxisC).Normalized();
                var wc = SpinOf(sc);
                bool still = sp < 0 || Bodies[p].IsStatic || Asleep(p) || _groupOf[p] is { Anchored: true };
                var wp = still ? Vec3.Zero : SpinOf(sp);
                if (Math.Abs((wc - wp).Dot(axis)) * h < FastRotorAngle) continue;
                if (!still && Math.Abs(wp.Dot(axis)) > Math.Abs(wc.Dot(axis))) (sc, sp) = (sp, sc);   // the parent spins
                // [eklem-momentum] it takes the frame for slow beside its rotor: two parts tumbling at 60 rad/s with a hinge turning
                // at 20 between them lost 4 % of their angular momentum to it in a second
                if (!still && Math.Abs((wc - wp).Dot(axis)) < 4 * SpinOf(sp).Length) continue;
                // the rule is a round rotor's, its momentum along its shaft: a lopsided one's it bent away (a
                // third of it in a second), and that turns by its own momentum as any other body
                if (!still && Math.Abs((wc - wp).Dot(axis)) * h < 0.2 && !RoundAbout(sc, axis)) continue;   // (a propeller at thousands of rad/s is round on the whole)
                if (!still && OffCentre(sc, axis, j.WorldAnchor)) continue;   // [ekli-firil] nor one whose middle goes round it
                _spinHeld[sc] = true;
                j.Whirls = Math.Abs((wc - wp).Dot(axis)) > WhirlShare * 2 * Math.PI * JointHertz;
                _onShaft[sc] = _shafts = true;
                _shaft[sc] = (sc == SolverIndex(c) ? axis : Bodies[p].Orientation.Rotate(j.AxisP).Normalized(), j.WorldAnchor, j.Whirls);
                if (still) continue;
                _spinHeld[sp] = true;   // the frame's own momentum is turned with its rotors'
                _bearings.Add((sc, j));
                if (TurnsWith(sp, sc)) continue;   // [iki-yatak] in another bearing of it already
                _rotors.Add((sp, sc, axis));
                _rotorHeld.Add((j, Vec3.Zero, Vec3.Zero, -1));
            }

            while (_shafts && TieToRotors()) { }

            for (int i = 0; i < count; i++) _turnParent[i] = -1;
            foreach (var (frame, rotor, _) in _rotors) _turnParent[rotor] = _turnParent[rotor] == -1 ? frame : -2;
        }

        private bool TurnsWith(int frame, int rotor)
        {
            foreach (var q in _rotors)
                if (q.Rotor == rotor && q.Frame == frame) return true;
            return false;
        }

        /// <summary>
        /// [hizli-sabit] What is fixed on a fast rotor by a joint that can break, round about the same shaft, turns with it as if they were one. Left to its own
        /// gyroscopic step it went round by its own spin while the shaft went with the frame, and the joint dragged it back: a 28 g ball at
        /// 3065 rad/s on a floating 0.2 kg frame lost half of its spin in 0.3 s. True: it took one in.
        /// </summary>
        private bool TieToRotors()
        {
            bool any = false;
            for (int t = _fixedTies.Count - 1; t >= 0; t--)
            {
                var j = _fixedTies[t];
                int a = SolverIndex(j.ParentSlot), b = SolverIndex(j.ChildSlot);
                if (_onShaft[a] == _onShaft[b]) continue;
                _fixedTies.RemoveAt(t);
                var (rotor, body) = _onShaft[a] ? (a, b) : (b, a);
                if (_spinHeld[body] || Bodies[body].IsStatic || Asleep(body) || _groupOf[body] is { Anchored: true }) continue;
                var (axis, at, whirls) = _shaft[rotor];
                if (!RoundAbout(body, axis) || OffCentre(body, axis, at)) continue;
                _spinHeld[body] = _onShaft[body] = any = true;
                _shaft[body] = _shaft[rotor];
                j.Whirls = whirls;
                for (int k = 0; k < _rotors.Count; k++)
                {
                    if (_rotors[k].Rotor != rotor) continue;
                    _rotors.Add((_rotors[k].Frame, body, _rotors[k].Axis));
                    _rotorHeld.Add((j, Vec3.Zero, Vec3.Zero, k));
                    break;
                }
            }

            return any;
        }

        /// <summary>Whether a body turns alike whichever way its shaft <paramref name="axis"/> has turned it: its inertia across it the same all round, within a tenth, and the axis one of its own.</summary>
        private bool RoundAbout(int solver, Vec3 axis)
        {
            var inertia = InertiaOf(solver);
            var u = axis.AnyPerpendicular();
            var v = axis.Cross(u);
            double uu = u.Dot(inertia * u), vv = v.Dot(inertia * v), uv = u.Dot(inertia * v), along = (inertia * axis).Cross(axis).Length;
            return Math.Abs(uu - vv) + 2 * Math.Abs(uv) < 0.1 * (uu + vv) && along < 0.05 * (uu + vv);
        }

        /// <summary>
        /// After the solve: each frame and its fast rotors turned as one by the rotors' angular momentum. Their positions then
        /// move by the midpoint of their velocities, as the rule turns them by it: moved by the new ones, the rotors' momentum
        /// would be turned by one spin and carried round by another, ½h·σI_a·τ/I a substep apart (under a steady 0.05 N·m a
        /// disc's axis went 7 mrad aside in a second at 0.5 ms).
        /// </summary>
        private void CoupleRotors(double h)
        {
            if (_rotors.Count == 0) return;
            for (int k = 0; k < _rotors.Count; k++)
            {
                int r = _rotors[k].Rotor;
                _rotorHeld[k] = (_rotorHeld[k].Joint, _state[r].V, InertiaOf(r) * _state[r].W, _rotorHeld[k].On);
            }

            for (int k = 0; k < _rotors.Count; k++)
            {
                int frame = _rotors[k].Frame;
                bool first = true;
                for (int q = 0; q < k && first; q++)
                    if (_rotors[q].Frame == frame) first = false;
                if (!first) continue;

                if (!GyrostatTurn(frame, h, out var g)) continue;
                Carry(frame, Vec3.Zero);
                for (int q = k; q < _rotors.Count; q++)
                    if (_rotors[q].Frame == frame) Carry(_rotors[q].Rotor, _rotors[q].Axis);

                void Carry(int body, Vec3 axis)
                {
                    ref var st = ref _state[body];
                    var r = CentreOf(body) - g.Centre;
                    var (w, v) = g.Goes(r, axis, h);
                    _mid[body] = true;
                    _midW[body] = st.W + w;
                    _midV[body] = st.V + v;
                    st.W += Across(g.W1 - g.W0, axis);
                    st.V += g.W1.Cross(g.Turn.Rotate(r)) - g.W0.Cross(r);
                }
            }
        }

        /// <summary>
        /// How a frame and its fast rotors turn as one over a substep: about their common centre, from the spin <see cref="W0"/>, by
        /// <see cref="By"/> (their orientations) to <see cref="W1"/>.
        /// </summary>
        private readonly struct Gyration
        {
            public readonly Vec3 Centre, W0, By, W1;
            public readonly Quat Turn;

            public Gyration(Vec3 centre, Vec3 w0, Vec3 by, Vec3 w1, Quat turn) => (Centre, W0, By, W1, Turn) = (centre, w0, by, w1, turn);

            /// <summary>What a part whose middle is at <paramref name="r"/> turns and goes by beyond its own velocities; a rotor not about its shaft (a free hinge passes no torque along it).</summary>
            public (Vec3 W, Vec3 V) Goes(Vec3 r, Vec3 axis, double h) => (Across(By - W0, axis), (Turn.Rotate(r) - r) / h - W0.Cross(r));
        }

        private static Vec3 Across(Vec3 w, Vec3 axis) => w - axis * w.Dot(axis);

        /// <summary>
        /// A frame's and its fast rotors' turn as one gyrostat, as the velocities stand: by it once they are solved, and by the joints' aim
        /// while they are (Mechanics/PhysicsScene.ChainAims.cs). Their angular momentum L stands in space while they turn under it,
        /// I·Ω̇ = L × Ω as they see it: the implicit midpoint rule in the frame's own axes, the spin it ends with turned along with it, keeps
        /// L and ½Ωᵀ·I·Ω to the last digit. With the inertia left in space as the substep began and L as it began, a light
        /// frame that its rotor swings half a radian in the substep had L aside of its turning: a thin axle was spun about itself by a
        /// wheel round on it (2 rad/s in 12 ms, 220 in 100), which nothing on it can do, and a tumbling pair's momentum went off by
        /// 0.3 % in a second.
        /// </summary>
        private bool GyrostatTurn(int frame, double h, out Gyration turns)
        {
            double mass = MassOf(frame);
            var centre = CentreOf(frame) * mass;
            foreach (var q in _rotors)
                if (q.Frame == frame)
                {
                    mass += MassOf(q.Rotor);
                    centre += CentreOf(q.Rotor) * MassOf(q.Rotor);
                }

            centre /= mass;
            // the rotors turn with the frame across their axes, not about them
            var w0 = _state[frame].W;
            var orbit = Carried(MassOf(frame), CentreOf(frame) - centre);
            var inertia = InertiaOf(frame);
            var momentum = inertia * w0 + CarriedSpin(frame);   // [rotor-tepki] and its drives' rotors'
            foreach (var q in _rotors)
            {
                if (q.Frame != frame) continue;
                int r = q.Rotor;
                var I = InertiaOf(r);
                var a = q.Axis;
                inertia = inertia + I - Mat3.Outer(a, a) * a.Dot(I * a);
                orbit += Carried(MassOf(r), CentreOf(r) - centre);
                momentum += I * _state[r].W;
            }

            inertia += orbit;
            momentum += orbit * w0;
            var by = w0;
            for (int round = 0; round < 24; round++)
            {
                double half = 0.5 * h * by.Length, k = 0.5 * h * (1 + half * half / 3 * (1 + 0.4 * half * half));   // (½h·tan(½θ)/½θ: the turn is by the angle, not its tangent)
                var s = Mat3.Skew(momentum + inertia * (by - w0)) * k;
                var next = (inertia - s).Inverse() * (inertia * w0);
                double change = (next - by).Length;
                by = next;
                if (!(change > 1e-14 * by.Length)) break;   // NaN too
            }

            var turn = Quat.Identity.Spun(by, h);
            turns = new Gyration(centre, w0, by, turn.Rotate(by * 2 - w0), turn);
            return double.IsFinite(by.X) && double.IsFinite(by.Y) && double.IsFinite(by.Z);
        }

        /// <summary>
        /// After the solve: a fast rotor turns as its frame does and then about its hinge by the difference,
        /// exp(ω_P·h)·(its turn beside its frame), as a tree of joints moves, so its shaft stays on the hinge's axis. Turned by its own
        /// spin, exp(ω_C·h), a rotor turning a radian a substep on a frame turning across it turned about an axis tilted off
        /// its shaft.
        /// </summary>
        private void PlanRotorTurns(int count, double h)
        {
            if (!_shafts) return;
            for (int i = 0; i < count; i++)
            {
                if (!_onShaft[i]) continue;
                int p = _turnParent[i];
                var wp = p >= 0 ? Turning(p) : Vec3.Zero;
                _turn[i] = (Quat.Identity.Spun(wp, h) * OnShaft(i, Turning(i) - wp, h)).Normalized();
            }
        }

        /// <summary>
        /// [mil-donusu] A fast rotor's turn beside its frame: about its shaft, and then what little its joint turns it aside. As one turn about the sum of the two
        /// what it is turned aside by went round with the spin; past 1.7 rad a substep (3500 rad/s) what the joint asked for
        /// moved the shaft another way than it was asked to, further each round, and a ball on a motor's shaft left it.
        /// </summary>
        private Quat OnShaft(int i, Vec3 by, double h)
        {
            var axis = _shaft[i].Axis;
            var about = axis * by.Dot(axis);
            return Quat.Identity.Spun(by - about, h) * Quat.Identity.Spun(about, h);
        }

        /// <summary>
        /// After the positions: a fast rotor's spin turned with its frame's turn, so it stays about its shaft (its momentum
        /// carried round with the frame, which <see cref="CoupleRotors"/> took from the frame's turning). Its own spin about
        /// the shaft stays what it was: a free hinge turns nothing about it.
        /// </summary>
        private void TurnRotorSpins(double h)
        {
            foreach (var (frame, rotor, axis) in _rotors)
            {
                if (_turnParent[rotor] != frame) continue;
                var wp = _state[frame].W;
                var wr = _state[rotor].W;
                var turn = Quat.Identity.Spun(Turning(frame), h);
                var across = wr - wp - axis * (wr - wp).Dot(axis);
                var shaft = turn.Rotate(axis);
                _state[rotor].W = wp + turn.Rotate(across) + shaft * (wr.Dot(axis) - wp.Dot(shaft));
            }
        }

        /// <summary>
        /// [ai-katman] What each fast rotor's bearing carries for being turned with its frame: the push that takes its middle
        /// round, and the moment that turns its angular momentum with the frame's turn (a prop's gyroscopic moment on its shaft).
        /// The rows of the hinge have none of it, so its reaction, its welds' loads and its breaking had none either.
        /// </summary>
        private void NoteRotorLoads()
        {
            foreach (var held in _rotorHeld) held.Joint.RotorForce = held.Joint.RotorTorque = Vec3.Zero;
            foreach (var b in _bearings) b.Joint.RotorForce = b.Joint.RotorTorque = Vec3.Zero;
            for (int k = 0; k < _rotors.Count; k++)
            {
                var (_, v, l, _) = _rotorHeld[k];
                int r = _rotors[k].Rotor;
                if (_turnParent[r] != _rotors[k].Frame) continue;
                var push = (_state[r].V - v) * MassOf(r);
                var turn = InertiaOf(r) * _state[r].W - l;
                // (what is fixed on a rotor hangs on its joint, and on all between it and the frame)
                int on = k;
                for (; _rotorHeld[on].On >= 0; on = _rotorHeld[on].On) Bears(_rotorHeld[on].Joint, _rotors[on].Rotor, push, turn + (CentreOf(r) - _rotorHeld[on].Joint.WorldAnchor).Cross(push));
                Share(_rotors[on].Rotor, _rotors[on].Axis, CentreOf(r), push, turn);
            }

            void Bears(SceneJoint j, int rotor, Vec3 push, Vec3 turn)
            {
                double sign = SolverIndex(j.ChildSlot) == rotor ? 1 : -1;
                j.RotorForce += push * sign;
                j.RotorTorque += turn * sign;
            }

            // [iki-yatak] bearings apart on one shaft take what turns it aside by pushing against each other
            void Share(int rotor, Vec3 axis, Vec3 at, Vec3 push, Vec3 turn)
            {
                int n = 0;
                Vec3 middle = Vec3.Zero;
                foreach (var b in _bearings)
                    if (b.Rotor == rotor) (n, middle) = (n + 1, middle + b.Joint.WorldAnchor);
                if (n == 0) return;
                middle *= 1.0 / n;
                double apart = 0;
                foreach (var b in _bearings)
                    if (b.Rotor == rotor) apart += (b.Joint.WorldAnchor - middle).LengthSquared;
                turn += (at - middle).Cross(push);
                var by = apart > 1e-12 ? Across(turn, axis) * (1 / apart) : Vec3.Zero;
                turn -= by * apart;
                foreach (var b in _bearings)
                    if (b.Rotor == rotor) Bears(b.Joint, rotor, (push * (1.0 / n)) + by.Cross(b.Joint.WorldAnchor - middle), turn * (1.0 / n));
            }
        }

        /// <summary>A solver body's spin as the positions take it (a lone body's frozen axes left out, as the step does).</summary>
        private Vec3 Turning(int i)
        {
            var w = _mid[i] ? _midW[i] : _state[i].W;
            return InWeldGroup(i) || Bodies[i].IsStatic ? w : RigidBody.Unlocked(w, Bodies[i].LockRotation);
        }

        /// <summary>A solver body's velocity as the positions take it.</summary>
        private Vec3 Moving(int i) => _mid[i] ? _midV[i] : _state[i].V;

        /// <summary>The rotation vector of a turn (its axis × its angle, the short way round).</summary>
        private static Vec3 RotationVector(Quat q)
        {
            if (q.W < 0) q = new Quat(-q.W, -q.X, -q.Y, -q.Z);
            var v = new Vec3(q.X, q.Y, q.Z);
            double s = v.Length;
            return s < 1e-12 ? v * 2 : v * (2 * Math.Atan2(s, q.W) / s);
        }

        private Vec3 SpinOf(int solver) => InWeldGroup(solver) ? _groupOf[solver]!.W : Bodies[solver].AngularVelocity;

        private Mat3 InertiaOf(int solver) => InWeldGroup(solver) ? GroupInertia(_groupOf[solver]!) : InertiaWorld(Bodies[solver]);

        private double MassOf(int solver) => InWeldGroup(solver) ? _groupOf[solver]!.Mass : Bodies[solver].Mass;

        private Vec3 CentreOf(int solver) => InWeldGroup(solver) ? _groupOf[solver]!.X : Bodies[solver].Position;

        /// <summary>A mass's inertia about a point <paramref name="r"/> from it: m·(|r|²·1 − r·rᵀ).</summary>
        private static Mat3 Carried(double m, Vec3 r) => (Mat3.Identity * r.LengthSquared - Mat3.Outer(r, r)) * m;
    }
}
