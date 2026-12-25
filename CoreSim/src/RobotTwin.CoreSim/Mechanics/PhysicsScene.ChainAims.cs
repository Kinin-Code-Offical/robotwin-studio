using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [zincir-kati] Where a chain's joints will be at the substep's end. Its joints are solved all at once, so nothing in it need give:
    /// each unit is asked for the speed that leaves it closed after the bodies have moved, and held to it with all it takes. The centres
    /// go straight; each body turns as a body turns that carries its angular momentum along (Mechanics/PhysicsScene.FreeSpin.cs), an arm by
    /// its arc and a hinge's axis by its own, and what of that the velocities do not say is the aim. The push acts where the joint was
    /// and leaves it closed where it will be; the relaxation's acts there and leaves its speed none (RATTLE, Andersen 1983): what a
    /// mechanism holds of energy goes up and down by the square of the substep, and by nothing that lasts.
    /// <para>
    /// As the soft step's springs (240 Hz, twice critically damped) the joints gave under what a turning link weighs, a hinge's axis under
    /// what it takes to turn a spinning part aside most of all, and the damping ate what the giving stored, whatever the substep: three
    /// links thrown about at 200 rad/s had lost up to a third of their energy after half a second at 0.5 ms, and at 31 µs were still
    /// from 6 % short to 3 % over. Now it is half a per cent at 0.5 ms and a two-thousandth at 0.125.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private long _aimSubstep;
        private long[] _turnsAt = Array.Empty<long>(), _aimInertiaAt = Array.Empty<long>();
        private Vec3[] _turnsBy = Array.Empty<Vec3>(), _turnsAside = Array.Empty<Vec3>();
        private Mat3[] _aimInertia = Array.Empty<Mat3>();
        private long[] _turnedAt = Array.Empty<long>();   // [bir-donus] by body: when its turn was last worked out; and that turn, with the one about its shaft before it
        private Quat[] _turned = Array.Empty<Quat>(), _turnedOn = Array.Empty<Quat>();

        private void MakeRoomForAims()
        {
            if (_turnsAt.Length >= Bodies.Count) return;
            int most = 2 * Bodies.Count;
            (_turnsAt, _aimInertiaAt, _turnsBy, _turnsAside, _aimInertia) = (new long[most], new long[most], new Vec3[most], new Vec3[most], new Mat3[most]);
            (_turnedAt, _turned, _turnedOn) = (new long[most], new Quat[most], new Quat[most]);
        }

        /// <summary>
        /// A chain's units aim at where they will be at the substep's end. The first pass aims at the velocities the substep starts
        /// with, before the warm start; the later ones at the velocities the passes leave, so the aim settles with them. Aimed
        /// in the first pass at velocities the warm start had just raised, the arc (∝ ω²) bent by what it pushed: a link
        /// warm-started from 38 to 1090 rad/s took a 1 N·s arc push that turned it at 9780 rad/s in the next pass, and a hinged
        /// chain folded onto itself went from 2 m/s to 10⁷⁵ in a substep. Aimed only once, before the warm start, a spinning
        /// wheel on a pivoted axle precessed 10 % slow (0.721 rad/s for 0.800): its arcs wanted the velocities it ends with.
        /// </summary>
        private void AimJointChain(JointChain ch, double h, bool before = false)
        {
            if (before) (ch.Settled, ch.Turned) = (false, 0);
            ch.AimTick = _aimSubstep * 4096 + (before ? 0 : ch.Aimed);
            ch.AimMoved = 0;
            if (!before && ch.Stacks.Count > 0 && !Nearing(ch, h)) return;   // [dr-zincir-temas] Mechanics/PhysicsScene.ChainContacts.cs
            double moved = 0;
            if (before) ch.Gyrates = false;
            for (int i = 0; i < ch.Count; i++)
            {
                double had = ch.Aim[i];
                ch.Aim[i] = ch.Dropped[i] ? 0 : AimOf(ch, i, h);
                moved = Math.Max(moved, Math.Abs(ch.Aim[i] - had));
                if (before && _rotors.Count > 0)
                {
                    int u = ch.Units[i];
                    var (p, c) = u >= 0 ? (_rows[u].P, _rows[u].C) : (_points[(-u - 1) / 3].P, _points[(-u - 1) / 3].C);
                    ch.Gyrates |= p >= 0 && _spinHeld[p] && _spinHeld[c];
                }

                if (before) ch.Turned = Math.Max(ch.Turned, Math.Abs(ch.Aim[i]));
            }

            for (int a = before ? ch.AxisCount : 0; a < ch.AxisCount; a++)   // (at first the couplings are not yet of any chain)
                if (_axes[ch.Axes[a]].Coupling is var g && g > 0 && _couplingRows[g - 1].Carried) _couplingRows[g - 1].Aim = CouplingAim(ch, _couplingRows[g - 1].Coupling, h);
            ch.AimMoved = moved;
        }

        /// <summary>
        /// [disli-donus] What a gear's, a rack's or a screw's two sides part by over the substep beyond what their speeds say, as they are when it begins. A slide's way is along a line its
        /// parent turns: on a body tumbling at 20 rad/s the rack was 2.7 mrad of its pinion behind at 1 ms, and what brought it back each substep was paid for in energy.
        /// </summary>
        private void AimCouplings()
        {
            if (_couplingCount > 0) MakeRoomForAims();
            for (int i = 0; i < _couplingCount; i++)
            {
                ref var r = ref _couplingRows[i];
                r.Carried = r.Gamma <= 0 && (Carries(r.Coupling.A) || Carries(r.Coupling.B));   // (a stretching one is a spring at both ends of the substep)
                if (!r.Carried) continue;
                for (int m = 0; m < r.Count; m++) Swap(Body(ref r, m));
                r.Aim = CouplingAim(NewAim(), r.Coupling, _couplingStep);
                for (int m = 0; m < r.Count; m++) Swap(Body(ref r, m));
            }

            bool Carries(SceneJoint j) => j.ParentSlot >= 0 && SolverIndex(j.ParentSlot) is var p && (Moves(p) || _state[p].V.LengthSquared + _state[p].W.LengthSquared > 0);

            void Swap(int i)
            {
                ref var st = ref _state[i];
                (st.V, st.V0, st.W, st.W0) = (st.V0, st.V, st.W0, st.W);
            }
        }

        /// <summary>One that is solved on its own, from its second pass on: at the velocities the passes leave.</summary>
        private void AimAgain(ref CouplingRow r)
        {
            if (r.Carried && r.Aimed) r.Aim = CouplingAim(NewAim(), r.Coupling, _couplingStep);
            r.Aimed = true;
        }

        [ThreadStatic] private static JointChain? _looseAim;

        private long _looseAims;

        private JointChain NewAim()
        {
            var ch = _looseAim ??= new JointChain();
            ch.AimTick = System.Threading.Interlocked.Decrement(ref _looseAims);   // (no chain's own: those count up)
            return ch;
        }

        private double CouplingAim(JointChain ch, SceneCoupling c, double h) => c.Ratio * JointAim(ch, c.A, h) - JointAim(ch, c.B, h);

        /// <summary>The same of a joint's own way along or about its axis, which its parent carries.</summary>
        private double JointAim(JointChain ch, SceneJoint j, double h)
        {
            int c = SolverIndex(j.ChildSlot), p = j.ParentSlot >= 0 ? SolverIndex(j.ParentSlot) : -1;
            Vec3 wc = _state[c].W, wp = p >= 0 ? _state[p].W : Vec3.Zero;
            if (wc.LengthSquared + wp.LengthSquared == 0) return 0;
            Vec3 axis = p >= 0 ? Bodies[j.ParentSlot].Orientation.Rotate(j.AxisP) : j.AxisP;
            if (j.Kind != JointKind.Slider) return TurnAim(ch, c, p, axis, h);
            Vec3 at = j.ChildBody.Position + j.ChildBody.Orientation.Rotate(j.AnchorC), v = _state[c].V + wc.Cross(at - CentreOf(c));
            if (p >= 0) v -= _state[p].V + wp.Cross(at - CentreOf(p));
            return GoesAlong(ch, j, c, p, axis, h) - axis.Dot(v);
        }

        /// <summary>
        /// [tek-zincir] Whether another pass over a chain that is all of its island would find anything to do: its rows stand and its joints held as they
        /// pushed, so only what they and its contacts aim at, at the speeds it has now, could ask for more. (Seen from the passes' changes alone it took one
        /// pass over to know, a fifth of a driving car's solve.)
        /// </summary>
        private bool AimsStand(JointChain ch, double h)
        {
            if (ch.Stacks.Count > 0) return false;
            ch.AimTick = _aimSubstep * 4096 + 3072 + ch.AimsAsked++;
            for (int i = 0; i < ch.Count; i++)
                if (!ch.Dropped[i] && !(Math.Abs(AimOf(ch, i, h) - ch.Aim[i]) < (ch.Units[i] is var u && u >= 0 && _rows[u].Angular ? SettledSpin : SettledSpeed))) return false;
            if (ch.TouchCount == 0) return true;
            Grow(ref ch.TouchAimed, ch.TouchCount);
            for (int t = 0; t < ch.TouchCount; t++) ch.TouchAimed[t] = ch.TouchAim[2 * t + 1];
            AimTouches(ch, h);
            for (int t = 0; t < ch.TouchCount; t++)
                if (!(Math.Abs(ch.TouchAim[2 * t + 1] - ch.TouchAimed[t]) < SettledSpeed)) return false;
            return true;
        }

        /// <summary>
        /// [dayama-iten] The first aim, at the velocities the substep began with: before its pushes as well as before the warm start. With the
        /// pushes in and nothing yet to hold them, 13 N on a 3 g slide told of links turning a radian in the substep; the arcs of that
        /// were still coming down four passes later, and the joints opened by two millimetres in their first quarter of one.
        /// </summary>
        private void AimFromStart(JointChain ch, double h)
        {
            for (int i = 0; i < ch.Count; i++)
            {
                if (_begun.Add(ch.Jac[i].C)) Swap(ch.Jac[i].C);
                if (ch.Jac[i].P >= 0 && _begun.Add(ch.Jac[i].P)) Swap(ch.Jac[i].P);
            }

            AimJointChain(ch, h, true);
            foreach (int i in _begun) Swap(i);
            _begun.Clear();

            void Swap(int i)
            {
                ref var st = ref _state[i];
                (st.V, st.V0, st.W, st.W0) = (st.V0, st.V, st.W0, st.W);
            }
        }

        private readonly HashSet<int> _begun = new HashSet<int>();

        private double AimOf(JointChain ch, int i, double h) => Lies(ch, i) ? WayAim(ch, i, h) : UnitAim(ch, ch.Units[i], h);   // [fazla-yon]

        private double UnitAim(JointChain ch, int u, double h)
        {
            if (u >= 0) return RowAim(ch, in _rows[u], h);
            int point = (-u - 1) / 3;
            if (ch.DriftOf != point || ch.DriftTick != ch.AimTick)   // once for its three axes
            {
                ref var pr = ref _points[point];
                ch.Drift = Arc(ch, pr.C, pr.OwnC, h);
                if (pr.P >= 0) ch.Drift -= Arc(ch, pr.P, pr.OwnP, h);
                (ch.DriftOf, ch.DriftTick) = (point, ch.AimTick);
            }

            return Component(ch.Drift, (-u - 1) % 3) / h;
        }

        /// <summary>How far an arm's end goes over the substep beyond what its body's spin says at its start.</summary>
        private Vec3 Arc(JointChain ch, int slot, Vec3 r, double h) => Turned(ch, slot, r, h) - r - _state[slot].W.Cross(r) * h + Aside(slot) * h;

        /// <summary>Where a body's turn over the substep takes an arm; a fast rotor turns about its shaft, and that with its frame (Mechanics/PhysicsScene.Rotors.cs).</summary>
        private Vec3 Turned(JointChain ch, int slot, Vec3 r, double h)
        {
            var by = TurnsBy(ch, slot, h);
            bool on = _onShaft[slot], known = _turnedAt[slot] == ch.AimTick;   // (once for all its arms)
            _turnedAt[slot] = ch.AimTick;
            var frame = !on ? by : _turnParent[slot] >= 0 ? TurnsBy(ch, _turnParent[slot], h) : Vec3.Zero;
            if (!known && on) _turnedOn[slot] = OnShaft(slot, by - frame, h);
            if (on) r = _turnedOn[slot].Rotate(r);
            double w = frame.Length;
            if (w * h < 1e-9) return r + frame.Cross(r) * h;
            if (!known) _turned[slot] = Quat.FromAxisAngle(frame / w, w * h);
            return _turned[slot].Rotate(r);
        }

        /// <summary>What a body goes by beyond its velocity: a frame and its fast rotors turn as one about their common centre.</summary>
        private Vec3 Aside(int slot) => slot >= 0 && _spinHeld[slot] ? _turnsAside[slot] : Vec3.Zero;

        /// <summary>A rigid row's aim: a hinge's axis off its parent's, a slide's anchor off its line, any other turn about a line its parent carries.</summary>
        private double RowAim(JointChain ch, in Row r, double h)
        {
            if (Apart(in r)) return 0;   // [ayrik-mentese]
            var j = Joints[r.Joint];
            Vec3 wc = _state[r.C].W, wp = r.P >= 0 ? _state[r.P].W : Vec3.Zero;
            if (wc.LengthSquared + wp.LengthSquared == 0) return 0;
            if (r.Angular)
            {
                var d = r.AC;
                if (j.Kind != JointKind.Hinge || r.Slot != RolePerp0 && r.Slot != RolePerp1) return TurnAim(ch, r.C, r.P, d, h);
                Vec3 ap = j.ParentSlot >= 0 ? Bodies[j.ParentSlot].Orientation.Rotate(j.AxisP) : j.AxisP, ac = Bodies[j.ChildSlot].Orientation.Rotate(j.AxisC);
                return ((r.P >= 0 ? Turned(ch, r.P, ap, h) : ap).Cross(Turned(ch, r.C, ac, h)) - ap.Cross(ac)).Dot(d) / h - (wc - wp).Dot(d);
            }

            Vec3 v = _state[r.C].V - (r.P >= 0 ? _state[r.P].V : Vec3.Zero);
            return GoesAlong(ch, j, r.C, r.P, r.LC, h) - (r.LC.Dot(v) + r.AC.Dot(wc) + r.AP.Dot(wp));
        }

        /// <summary>About a line the parent carries.</summary>
        private double TurnAim(JointChain ch, int c, int p, Vec3 line, double h)
        {
            Vec3 mc = TurnsBy(ch, c, h), mp = p >= 0 ? TurnsBy(ch, p, h) : Vec3.Zero;
            return (mc - mp).Dot(line + mp.Cross(line) * (0.5 * h)) - (_state[c].W - (p >= 0 ? _state[p].W : Vec3.Zero)).Dot(line);
        }

        /// <summary>How fast the child's anchor goes along a line the parent carries, both seen from the parent, over the whole substep.</summary>
        private double GoesAlong(JointChain ch, SceneJoint j, int c, int p, Vec3 line, double h)
        {
            var child = Bodies[j.ChildSlot];
            Vec3 at = child.Position + child.Orientation.Rotate(j.AnchorC), rc = at - CentreOf(c), far = p >= 0 ? at - CentreOf(p) : at;
            Vec3 v = _state[c].V - (p >= 0 ? _state[p].V : Vec3.Zero);
            var goes = far + (v + Aside(c) - Aside(p)) * h + Turned(ch, c, rc, h) - rc;
            double along = goes.Dot(p >= 0 ? Turned(ch, p, line, h) : line) - far.Dot(line);
            return along / h;
        }

        /// <summary>
        /// The spin a body of a chain turns by over the substep: its own at the middle of it, as <see cref="FreeTurn"/> takes it (a fast rotor
        /// and its frame, which turn by a rule of their own, by the one they have).
        /// </summary>
        private Vec3 TurnsBy(JointChain ch, int i, double h)
        {
            if (_turnsAt[i] == ch.AimTick) return _turnsBy[i];
            _turnsAt[i] = ch.AimTick;
            ref var st = ref _state[i];
            var free = _freeSpin[i];
            if (_spinHeld[i]) return Gyrates(ch, i, h);
            if (double.IsNaN(free.X) || st.InvMass == 0) return _turnsBy[i] = st.W;
            var w0 = free + (st.W - _spinGiven[i]);
            double turn = w0.Length * h;
            if (!(turn > 1e-6)) return _turnsBy[i] = st.W;
            if (_aimInertiaAt[i] != _aimSubstep) (_aimInertia[i], _aimInertiaAt[i]) = (InertiaOf(i), _aimSubstep);
            var inertia = _aimInertia[i];
            var carried = CarriedSpin(i);
            if (turn < 0.2)
            {
                // I·(Ω − ω₀) = ½k·(I·Ω + what it carries) × Ω, by putting in what comes out: each round leaves a part of the error as small as the turn
                var mid = w0;
                for (int round = 0; round < 12; round++)
                {
                    double half = 0.5 * h * mid.Length, k = h * (1 + half * half / 3 * (1 + 0.4 * half * half));
                    var next = w0 + st.InvI * (inertia * mid + carried).Cross(mid) * (0.5 * k);
                    double change = (next - mid).Length * h;
                    mid = next;
                    if (change < 1e-12) return _turnsBy[i] = mid;
                }
            }

            return _turnsBy[i] = FreeTurn(inertia, w0, h, out var by, out _, carried) ? by : w0;
        }

        /// <summary>The same of a fast rotor or a frame of some: halfway through what turning as one gyrostat is to give them.</summary>
        private Vec3 Gyrates(JointChain ch, int i, double h)
        {
            int frame = _turnParent[i] >= 0 ? _turnParent[i] : i;
            Gyration g = default;
            bool turns = false;
            foreach (var q in _rotors) turns |= q.Frame == frame;
            turns = turns && GyrostatTurn(frame, h, out g);
            (_turnsBy[i], _turnsAside[i]) = (_state[i].W, Vec3.Zero);
            if (!turns) return _turnsBy[i];
            Set(frame, Vec3.Zero);
            foreach (var q in _rotors)
                if (q.Frame == frame) Set(q.Rotor, q.Axis);
            return _turnsBy[i];

            void Set(int body, Vec3 axis)
            {
                var (w, v) = g.Goes(CentreOf(body) - g.Centre, axis, h);
                _turnsAt[body] = ch.AimTick;
                _turnsBy[body] = _state[body].W + w;
                _turnsAside[body] = v;
            }
        }
    }
}
