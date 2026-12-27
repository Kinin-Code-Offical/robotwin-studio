using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [acisal-momentum] A body nothing holds (no contact, joint or rope pushed it in the substep) turns free: its energy
    /// ½ωᵀIω and its angular momentum Iω in the world both stay what they were. The implicit gyroscopic step the solver's
    /// velocities need kept only the energy (the size of ω was put back, its direction was not), so a body tumbling about its
    /// middle axis changed its angular momentum, by 8 % in ten seconds, with nothing to give or take it.
    /// <para>
    /// For such a body the substep's turn is taken again by the implicit midpoint rule on Euler's equations,
    /// I·(Ω₁ − Ω₀) = k·(I·Ω_m) × Ω_m with Ω_m = ½(Ω₀ + Ω₁), which keeps every quadratic invariant, ½Ω·IΩ and |IΩ|² both. In
    /// the body's frame it is IΩ₁ = cay(kΩ_m)ᵀ·IΩ₀, so the body turned by that same rotation keeps Iω as a vector in the world.
    /// The Cayley turn of k is 2·atan(½k|Ω_m|); k = h·tan(½h|Ω_m|)/(½h|Ω_m|) makes it h·|Ω_m|, the turn a steady spin takes.
    /// </para>
    /// <para>
    /// A body only contacts pushed turns the same way from the spin their impulses leave it: they give it I₀·Δω of angular
    /// momentum, which the turn keeps (the solver's velocities had the gyroscopic term of the spin before the blow: a body
    /// knocked into a new spin lost up to 0.4 % of it). What the relaxation and the bounce give after the positions is taken
    /// to the inertia the body has then. [eklem-momentum] So does a body on a joint or a rope, its joints' impulses among those:
    /// kept at the solver's spin, two parts tumbling on a joint at 60 rad/s lost a third of their angular momentum in a second,
    /// and a door on an axis askew to its own turned 5 % slower after two, with nothing to brake it.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private Vec3[] _freeSpin = new Vec3[16];   // by solver body: the spin with the substep's torques and no gyroscopic term (X NaN: not to be turned free)
        private Vec3[] _spinGiven = new Vec3[16];   // the spin the solver was given: unchanged after the solve, nothing pushed the body

        /// <summary>[firil-kiymik] How far (rad) a body turns in a substep to be nothing like where its contacts were found.</summary>
        private const double FarTurn = 0.5;

        private bool[] _far = new bool[16];
        private Vec3[] _solvedSpin = new Vec3[16];   // the spin the solve left it, before it turned
        private readonly List<(int Contact, double Pt1, double Pt2, double Pr1, double Pr2, double Ps)> _farContacts = new List<(int, double, double, double, double, double)>();

        private void BeginFreeSpins(int count)
        {
            if (_freeSpin.Length < count)
            {
                int n = Math.Max(count, 2 * _freeSpin.Length);
                _freeSpin = new Vec3[n];
                _spinGiven = new Vec3[n];
                _far = new bool[n];
                _solvedSpin = new Vec3[n];
            }

            var none = new Vec3(double.NaN, 0, 0);
            for (int i = 0; i < count; i++) _freeSpin[i] = none;
        }

        /// <summary>
        /// [firil-kiymik] Before the solve: a body that will turn far, and that no joint holds, is pushed at the spin it has. The solver's own, turned on by the
        /// gyroscopic term, points anywhere after a radian, and a push that slowed the one sped up the other.
        /// </summary>
        private void GiveFarSpins(int count, double h)
        {
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                _far[i] = !double.IsNaN(_freeSpin[i].X) && !InWeldGroup(i) && _freeSpin[i].Length * h > FarTurn;
                any |= _far[i];
            }

            if (!any) return;
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                if (j.ParentSlot >= 0) _far[j.ParentSlot] = false;
                if (j.ChildSlot >= 0) _far[j.ChildSlot] = false;
            }

            for (int i = 0; i < count; i++)
                if (_far[i]) Bodies[i].AngularVelocity = _spinGiven[i] = _freeSpin[i];
        }

        /// <summary>After the solve, before the positions: the bodies turn by the midpoint of their spin, with what pushed them.</summary>
        private void TurnFreeSpins(int count, double h)
        {
            for (int i = 0; i < count; i++)
            {
                var w0 = _freeSpin[i];
                if (double.IsNaN(w0.X) || _mid[i] || _turnParent[i] != -1) continue;
                ref var st = ref _state[i];
                _solvedSpin[i] = st.W;
                var given = _spinGiven[i];
                if (st.InvMass == 0) continue;
                var pushed = st.W - given;
                bool free = pushed.X == 0 && pushed.Y == 0 && pushed.Z == 0;
                if (!(st.W.Length * h > 1e-6)) continue;
                var inertia = InertiaOf(i);
                if (FreeTurn(inertia, free ? w0 : w0 + pushed, h, out var mid, out var w1, CarriedSpin(i)))
                {
                    _mid[i] = true;
                    _midV[i] = st.V;
                    _midW[i] = mid;
                    st.W = w1;
                }

            }
        }

        /// <summary>
        /// [iz-donus] After the positions: a cylinder lying on its side touches along its axis, which has turned with it; how far it has rolled
        /// about it moves no point of the line. Its spin about the axis as it is now, taken along the line as it was, drove one end of a
        /// turning car's wheel into the floor and the other out of it, 170 µm/s at 10 rad/s: no push of the wheels' could hold all of them,
        /// one was let go for it, and the car stood on three. So is how far off the floor each end of it is now.
        /// </summary>
        private void TurnTreads()
        {
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                int slot = c.RoundB ? c.SB : c.SA;
                if (slot < 0 || _far[slot]) continue;
                ref var st = ref _state[slot];
                if (!(st.DTheta.LengthSquared > 1e-24)) continue;
                if (c.TreadCount == 0)
                {
                    if (c.Runs.LengthSquared > 0 && !(_answers && _touchOf[i] >= 0) && !(_stackCount > 0 && _stackOf[i] >= 0)) TurnRim(ref c, i);
                    continue;
                }

                bool second = c.RoundB;
                var axis = AxleOf(c.RoundB ? c.B : c.A);
                var middle = MiddleOf(c.RoundB ? c.B : c.A) - st.X - st.DX;
                double turn = st.DTheta.Length;
                var back = Quat.FromAxisAngle(st.DTheta / turn, -turn);
                Vec3 was = back.Rotate(axis), from = back.Rotate(middle), by = was.Cross(axis);
                for (int q = c.TreadFirst; q < c.TreadFirst + c.TreadCount; q++) Turn(q);
                Turn(i);

                void Turn(int k)
                {
                    ref var p = ref _contacts[k];
                    var arm = second ? p.RB : p.RA;
                    double along = (arm - from).Dot(was);
                    var side = arm - from - was * along;
                    var moved = middle - from + (axis - was) * along + by.Cross(side);
                    double less = (moved - _state[second ? p.SB : p.SA].DTheta.Cross(arm)).Dot(p.N);
                    p.Left += second ? -less : less;
                    p.RA += moved;
                    p.RB += moved;
                    Weigh(k, false);
                }
            }
        }

        /// <summary>
        /// [yuvarlanan-para] A tilted disc touches with the lowest place of its rim, which runs on along the rim as its axle leans round: over the substep the floor holds the one it had
        /// halfway. Held at the one it began with, a coin wobbling flat at 150 rad/s was braked with six times what rolling takes, at 0.5 ms, and hopped 0.4 mm.
        /// </summary>
        private void TurnRim(ref Contact c, int i)
        {
            int round = c.RoundB ? c.B : c.A;
            ref var st = ref _state[c.RoundB ? c.SB : c.SA];
            double turn = st.DTheta.Length;
            Vec3 n = c.RoundB ? -c.N : c.N, axis = AxleOf(round), was = Quat.FromAxisAngle(st.DTheta / turn, -turn).Rotate(axis);
            c.Runs = Vec3.Zero;
            var shape = _rounds[round] ?? _shapes[round]!;
            double radius = shape.Radius, half = shape.HalfHeight;
            if (LowOf(was, n, radius, half) is not { } from || LowOf(axis, n, radius, half) is not { } to || LowOf((was + axis).Normalized(), n, radius, half) is not { } halfway
                || (to - from).LengthSquared > radius * radius) return;
            c.Left += (to - from - st.DTheta.Cross(from)).Dot(n);
            var moved = halfway - from;
            c.RA += moved;
            c.RB += moved;
            Weigh(i, false);
        }

        /// <summary>The way a round body's axle lies, and its tread's middle [yuvarlak-zarf].</summary>
        private Vec3 AxleOf(int body) => Bodies[body].Orientation.Rotate(_rounds[body] is { } turned ? turned.Axle : Vec3.UnitZ);

        private Vec3 MiddleOf(int body) => _rounds[body] is { } turned ? Bodies[body].Position + Bodies[body].Orientation.Rotate(turned.Middle) : Bodies[body].Position;

        /// <summary>Where, from its middle, a disc is lowest as its axle lies (null: flat).</summary>
        private static Vec3? LowOf(Vec3 axle, Vec3 n, double radius, double half)
        {
            double up = axle.Dot(n);
            var low = axle * up - n;
            double level = low.Length;
            return level > 1e-6 ? low * (radius / level) - axle * (up > 0 ? half : -half) : (Vec3?)null;
        }

        /// <summary>
        /// And how far it gets by halfway through the substep, as it turns now. What holds it is given where the substep begins, and it is that halfway place which is not to slip: so what the
        /// floor gives does no work, half of it before and half after. Held where it began, a steel coin gained 2 % of its energy in 0.2 s; given and held halfway, 1 %.
        /// </summary>
        private Vec3 RunsBy(in Contact c, double radius, double half, double h)
        {
            Vec3 n = c.RoundB ? -c.N : c.N, axle = AxleOf(c.RoundB ? c.B : c.A), turn = _state[c.RoundB ? c.SB : c.SA].W * (0.5 * h);
            return LowOf(axle, n, radius, half) is { } from && LowOf((axle + turn.Cross(axle)).Normalized(), n, radius, half) is { } halfway
                && (halfway - from).LengthSquared < 0.25 * radius * radius ? halfway - from : Vec3.Zero;
        }

        /// <summary>
        /// After the positions: two bodies sliding past each other have carried their contact's point two ways, and the
        /// relaxation's and the bounce's impulses, equal and opposite, would act along two lines (2 m/s of slip in a 0.5 ms
        /// substep: 1 mm apart, a moment nobody gave). Both arms meet at the middle of the two again.
        /// </summary>
        private void MeetContactArms()
        {
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.SB < 0) continue;
                ref var a = ref _state[c.SA];
                ref var b = ref _state[c.SB];
                if (a.InvMass == 0 || b.InvMass == 0 || !c.Far && (_far[c.SA] || _far[c.SB])) continue;
                var apart = (a.X + a.DX + c.RA - b.X - b.DX - c.RB) * 0.5;
                if (apart.LengthSquared == 0) continue;
                c.RA -= apart;
                c.RB += apart;
                // its bounce is of the approach this point had, and its masses are this point's: kept from the old one, a pair
                // of magnets fluttering against each other at thousands of rad/s bounced off harder than it met
                c.VnMet = c.Vn0 - (_spinGiven[c.SA] + _spinGiven[c.SB]).Cross(apart).Dot(c.N);
                Weigh(i, false);
            }
        }

        /// <summary>[firil-kiymik] Which bodies the substep has turned far, that no joint or rope holds.</summary>
        private bool FindFar(int count, double h)
        {
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                _far[i] = !double.IsNaN(_freeSpin[i].X) && _mid[i] && _turnParent[i] == -1 && _solvedSpin[i].Length * h > FarTurn;
                any |= _far[i];
            }

            if (!any) return false;
            void Held(int i)
            {
                if (i >= 0) _far[i] = false;
            }

            for (int k = 0; k < _pointCount; k++)
            {
                Held(_points[k].C);
                Held(_points[k].P);
            }

            for (int k = 0; k < _rowCount; k++)
            {
                Held(_rows[k].C);
                Held(_rows[k].P);
            }

            for (int k = 0; k < _couplingCount; k++)
            {
                Held(_couplingRows[k].B0);
                Held(_couplingRows[k].B1);
                if (_couplingRows[k].Count > 2) Held(_couplingRows[k].B2);
                if (_couplingRows[k].Count > 3) Held(_couplingRows[k].B3);
            }

            return true;
        }

        /// <summary>
        /// [firil-kiymik] What touches a body that turned far is pushed from here on by a push of its own: its gap is the one the solve left (the turn's
        /// would be an arm's length off), its friction starts anew (what the solve's rubbed off is not given back at another place), and it is thrown back with no
        /// more than it took. Struck glass threw a 25 mg splinter at 3·10⁵ rad/s, and 1 ms later its contacts had made 180 kJ out of 30 J.
        /// </summary>
        private void MeetFarContacts(double h)
        {
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                bool two = c.SB >= 0, fa = _far[c.SA], fb = two && _far[c.SB];
                if (!fa && !fb || c.Far) continue;
                ref var a = ref _state[c.SA];
                _farContacts.Add((i, c.Pt1, c.Pt2, c.Pr1, c.Pr2, c.Ps));
                Vec3 Solved(int s, bool far, Vec3 arm) => _state[s].V + (far ? _solvedSpin[s] : _state[s].W).Cross(arm);
                var solved = Solved(c.SA, fa, c.RA);
                Vec3 went = a.DX, swept = (fa ? _solvedSpin[c.SA] * h : a.DTheta).Cross(c.RA);
                if (two)
                {
                    ref var b = ref _state[c.SB];
                    solved -= Solved(c.SB, fb, c.RB);
                    went -= b.DX;
                    swept -= (fb ? _solvedSpin[c.SB] * h : b.DTheta).Cross(c.RB);
                    if (a.InvMass > 0 && b.InvMass > 0)
                    {
                        var apart = (a.X + a.DX + c.RA - b.X - b.DX - c.RB) * 0.5;
                        c.RA -= apart;
                        c.RB += apart;
                    }
                }

                double gap = c.Sep + (went + swept).Dot(c.N);
                c.Left = c.Pn > 0 ? Math.Min(0, gap) : gap;
                double took = Math.Max(0, -0.5 * c.Pn * (c.Dv0 + solved).Dot(c.N));
                c.Pt1 = c.Pt2 = c.Pr1 = c.Pr2 = c.Ps = 0;
                Weigh(i, true);
                c.VnMet = -Math.Min(Math.Max(0, -c.Vn0), Math.Sqrt(2 * took / c.MassN));
            }
        }

        /// <summary>And at the substep's end, what it gave in both halves.</summary>
        private void SettleFarContacts()
        {
            foreach (var f in _farContacts)
            {
                ref var c = ref _contacts[f.Contact];
                (c.Pt1, c.Pt2) = (c.Pt1 + f.Pt1, c.Pt2 + f.Pt2);
                (c.Pr1, c.Pr2, c.Ps) = (c.Pr1 + f.Pr1, c.Pr2 + f.Pr2, c.Ps + f.Ps);
            }

            _farContacts.Clear();
        }

        /// <summary>
        /// A contact's masses as its bodies lie now, and what was worked out of the old ones of its face and its stack: a plate of 8 g spinning under a
        /// cylinder of 3 kg was pushed by the old, turned by the new, and threw it back with half as much again as it came with.
        /// </summary>
        private void Weigh(int i, bool about)
        {
            ref var c = ref _contacts[i];
            ref var a = ref _state[c.SA];
            bool two = c.SB >= 0;
            var (invM, invI) = two ? (_state[c.SB].InvMass, _state[c.SB].InvI) : (0, Mat3.Zero);
            c.MassN = TangentMass(a.InvMass, a.InvI, c.RA, invM, invI, c.RB, c.N, two);
            c.MassT1 = TangentMass(a.InvMass, a.InvI, c.RA + c.In, invM, invI, c.RB + c.In, c.T1, two);
            c.MassT2 = TangentMass(a.InvMass, a.InvI, c.RA + c.In, invM, invI, c.RB + c.In, c.T2, two);
            if (_stackCount > 0 && _stackOf[i] >= 0) _stackPool[_stackOf[i]].LayAgain();

            if (_patchPoolCount > 0) _weighed[i] = true;
            if (!about) return;
            invI = invI + a.InvI;
            if (c.Rolling) (c.MassR1, c.MassR2) = (1 / c.T1.Dot(invI * c.T1), 1 / c.T2.Dot(invI * c.T2));
            if (c.MassS > 0) c.MassS = 1 / c.N.Dot(invI * c.N);
        }

        /// <summary>What touches the bodies that turned, weighed anew.</summary>
        private void WeighTurned()
        {
            for (int i = 0; i < _contactCount && _anyTurned; i++)
                if (_turnedNow[_contacts[i].SA] || _contacts[i].SB >= 0 && _turnedNow[_contacts[i].SB]) Weigh(i, true);
            for (int p = 0; p < _patchPoolCount; p++)
            {
                var pc = _patchPool[p];
                for (int i = pc.First; i < pc.First + pc.N && pc.Ready; i++) pc.Ready = !_weighed[i];
            }
        }

        private bool[] _turnedNow = Array.Empty<bool>(), _weighed = Array.Empty<bool>();   // by body: its inertia lies otherwise than as the substep began; by contact: weighed since
        private bool _anyTurned;

        /// <summary>
        /// After the positions: the inertia of what has turned, as it lies now. The relaxation's and the bounce's pushes were turned into spin
        /// by the one the substep began with, along the arms as they are now: a thin axle that carries a fast wheel (555 times as easily
        /// spun about itself as swung) was given a little spin about itself by every push across it, 2 rad/s in 12 ms, and flew apart.
        /// </summary>
        private void TurnInertias(int count)
        {
            Grow(ref _turnedNow, count);
            Grow(ref _weighed, _contactCount);
            Array.Clear(_weighed, 0, _contactCount);
            _anyTurned = false;
            for (int i = 0; i < count; i++)
            {
                ref var st = ref _state[i];
                _turnedNow[i] = false;
                if (st.InvMass == 0 || st.DTheta.LengthSquared == 0) continue;
                Mat3 now;
                if (!InWeldGroup(i)) now = Bodies[i].InverseInertiaWorld();
                else if (_groupOf[i]!.Rep == i) now = GroupInertia(_groupOf[i]!).Inverse();
                else continue;
                if (!Differ(now, st.InvI)) continue;   // (a wheel about its shaft)
                st.InvI = now;
                _turnedNow[i] = _anyTurned = true;
            }

            static bool Differ(Mat3 a, Mat3 b) =>
                Math.Abs(a.M00 - b.M00) + Math.Abs(a.M11 - b.M11) + Math.Abs(a.M22 - b.M22) + Math.Abs(a.M01 - b.M01) + Math.Abs(a.M02 - b.M02) + Math.Abs(a.M12 - b.M12) > 1e-9 * (a.M00 + a.M11 + a.M22);
        }

        /// <summary>
        /// A free body's spin after a time <paramref name="h"/>, from <paramref name="w0"/> with the inertia
        /// <paramref name="inertia"/> it starts with (world frame): <paramref name="mid"/> is the spin its orientation turns
        /// by, <paramref name="w1"/> the spin it ends with. False when the spin stays as it is (about a principal axis). [hizli-donus] One that
        /// turns farther in the step than the rule is good for takes it in as many turns of a radian, and in twice as many while one of them does not
        /// settle: a splinter at 6000 rad/s was left to the solver's own spin there, and its angular momentum went wherever that took it.
        /// </summary>
        internal static bool FreeTurn(Mat3 inertia, Vec3 w0, double h, out Vec3 mid, out Vec3 w1, Vec3 carried = default)
        {
            mid = w1 = w0;
            double far = w0.Length * h;
            var held = inertia * w0 + carried;
            if (!(far < 1000) || !(w0.Cross(held).Length * h > 1e-13 * held.Length)) return false;   // NaN too
            for (int parts = far > 2 ? (int)Math.Ceiling(far) : 1; parts < 1 << 14; parts *= 2)
            {
                if (parts == 1)
                {
                    if (Turn(inertia, w0, h, out mid, out w1, carried)) return true;
                    continue;
                }

                double part = h / parts;
                var all = Quat.Identity;
                bool settled = true;
                w1 = w0;
                for (int i = 0; i < parts && settled; i++)
                {
                    var turned = Mat3.FromColumns(all.Rotate(Vec3.UnitX), all.Rotate(Vec3.UnitY), all.Rotate(Vec3.UnitZ));
                    settled = Turn(turned * inertia * turned.Transpose(), w1, part, out var by, out var next, all.Rotate(carried));
                    all = (Quat.Identity.Spun(by, part) * all).Normalized();
                    w1 = next;
                }

                if (!settled) continue;
                // (the one spin that brings it where it ends)
                var axis = new Vec3(all.X, all.Y, all.Z);
                double size = axis.Length;
                mid = size > 0 ? axis * (2 * Math.Atan2(size, all.W) / (size * h)) : Vec3.Zero;
                return true;
            }

            mid = w1 = w0;
            return false;
        }

        /// <summary>
        /// One such turn, false when it does not settle; <paramref name="carried"/> is the momentum of the rotors it carries, which turns with it
        /// (world, as the step begins). Left where twelve rounds had brought it, a splinter's spin gave it 2 µJ of its 0.4 J.
        /// </summary>
        private static bool Turn(Mat3 inertia, Vec3 w0, double h, out Vec3 mid, out Vec3 w1, Vec3 carried)
        {
            mid = w1 = w0;
            double k = h;
            bool settled = false;
            for (int pass = 0; pass < 12 && !settled; pass++)
            {
                var im = inertia * mid + carried;
                var f = inertia * (mid - w0) + mid.Cross(im) * (0.5 * k);
                var d = (inertia + (Mat3.Skew(mid) * inertia - Mat3.Skew(im)) * (0.5 * k)).Inverse() * f;
                mid -= d;
                double half = 0.5 * h * mid.Length;
                if (!(half < 1.2)) return false;   // NaN too
                double next = half < 1e-4 ? h * (1 + half * half / 3) : h * Math.Tan(half) / half;
                settled = d.Length <= 1e-13 * mid.Length && Math.Abs(next - k) <= 1e-13 * h;
                k = next;
            }

            w1 = Quat.Identity.Spun(mid, h).Rotate(mid * 2 - w0);
            return settled;
        }
    }
}
