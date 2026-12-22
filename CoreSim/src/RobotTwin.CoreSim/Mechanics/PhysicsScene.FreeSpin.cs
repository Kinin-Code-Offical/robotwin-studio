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
        private Vec3[] _spinTurned = new Vec3[16];   // the spin after the positions (X NaN: not followed)
        private Mat3[] _inertiaStart = new Mat3[16];

        /// <summary>[firil-kiymik] How far (rad) a body turns in a substep to be pushed by its new inertia, and to be nothing like where its contacts were found.</summary>
        private const double SomeTurn = 0.02, FarTurn = 0.5;

        private bool[] _far = new bool[16], _anew = new bool[16];
        private Vec3[] _solvedSpin = new Vec3[16];   // the spin the solve left it, before it turned
        private readonly List<(int Contact, double Sep, double Pt1, double Pt2, double Pr1, double Pr2, double Ps)> _farContacts = new List<(int, double, double, double, double, double, double)>();

        private void BeginFreeSpins(int count)
        {
            if (_freeSpin.Length < count)
            {
                int n = Math.Max(count, 2 * _freeSpin.Length);
                _freeSpin = new Vec3[n];
                _spinGiven = new Vec3[n];
                _spinTurned = new Vec3[n];
                _inertiaStart = new Mat3[n];
                _far = new bool[n];
                _anew = new bool[n];
                _solvedSpin = new Vec3[n];
            }

            var none = new Vec3(double.NaN, 0, 0);
            for (int i = 0; i < count; i++) _freeSpin[i] = _spinTurned[i] = none;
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
                var given = _spinGiven[i];
                if (st.InvMass == 0) continue;
                var pushed = st.W - given;
                bool free = pushed.X == 0 && pushed.Y == 0 && pushed.Z == 0;
                if (!(st.W.Length * h > 1e-6)) continue;
                var inertia = InertiaOf(i);
                _solvedSpin[i] = st.W;
                if (FreeTurn(inertia, free ? w0 : w0 + pushed, h, out var mid, out var w1, CarriedSpin(i)))
                {
                    _mid[i] = true;
                    _midV[i] = st.V;
                    _midW[i] = mid;
                    st.W = w1;
                }

                _spinTurned[i] = st.W;
                _inertiaStart[i] = inertia;
            }
        }

        /// <summary>
        /// [firil-kiymik] After the positions: a body no joint holds takes the relaxation and the bounce by the inertia it has now. By the
        /// one it began with, and taken over to this one at the end, a splinter's push about its thick side became one about its thin side:
        /// struck glass threw a 25 mg splinter at 3·10⁵ rad/s, and 1 ms later its contacts had made 180 kJ out of 30 J.
        /// </summary>
        private bool FindTurned(int count, double h)
        {
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                _far[i] = false;
                if (double.IsNaN(_spinTurned[i].X)) _solvedSpin[i] = _state[i].W;
                _anew[i] = !double.IsNaN(_spinTurned[i].X) && _solvedSpin[i].Length * h > SomeTurn;
                any |= _anew[i];
            }

            if (!any) return false;
            void Held(int i)
            {
                if (i >= 0) _anew[i] = false;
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

            any = false;
            for (int i = 0; i < count; i++)
            {
                if (!_anew[i]) continue;
                any = true;
                _far[i] = _solvedSpin[i].Length * h > FarTurn;
                _inertiaStart[i] = InertiaOf(i);
                _state[i].InvI = _inertiaStart[i].Inverse();
            }

            return any;
        }

        /// <summary>
        /// [firil-kiymik] And its contacts push by the masses their points have now. Of one that turned far the rest is a push of its
        /// own: its gap is the one the solve left (the turn's would be an arm's length off), its friction starts anew (what the solve's rubbed off is not
        /// given back at another place), and it is thrown back with no more than it took.
        /// </summary>
        private void MeetTurnedContacts(double h)
        {
            _farContacts.Clear();
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                bool two = c.SB >= 0;
                if (!_anew[c.SA] && !(two && _anew[c.SB])) continue;
                bool fa = _far[c.SA], fb = two && _far[c.SB];
                ref var a = ref _state[c.SA];
                var (invM, invI) = two ? (_state[c.SB].InvMass, _state[c.SB].InvI) : (0, Mat3.Zero);
                double took = 0;
                if (fa || fb)
                {
                    _farContacts.Add((i, c.Sep, c.Pt1, c.Pt2, c.Pr1, c.Pr2, c.Ps));
                    var solved = a.V + _solvedSpin[c.SA].Cross(c.RA);
                    Vec3 went = a.DX, turned = a.DTheta.Cross(c.RA), swept = fa ? (_solvedSpin[c.SA] * h).Cross(c.RA) : turned;
                    if (two)
                    {
                        ref var b = ref _state[c.SB];
                        var turnedB = b.DTheta.Cross(c.RB);
                        solved -= b.V + _solvedSpin[c.SB].Cross(c.RB);
                        went -= b.DX;
                        turned -= turnedB;
                        swept -= fb ? (_solvedSpin[c.SB] * h).Cross(c.RB) : turnedB;
                        if (a.InvMass > 0 && b.InvMass > 0)
                        {
                            var apart = (a.X + a.DX + c.RA - b.X - b.DX - c.RB) * 0.5;
                            c.RA -= apart;
                            c.RB += apart;
                            turned = a.DTheta.Cross(c.RA) - b.DTheta.Cross(c.RB);
                        }
                    }

                    double gap = c.Sep + (went + swept).Dot(c.N);
                    c.Sep = (c.Pn > 0 ? Math.Min(0, gap) : gap) - (went + turned).Dot(c.N);
                    took = Math.Max(0, -0.5 * c.Pn * (c.Dv0 + solved).Dot(c.N));
                    c.Pt1 = c.Pt2 = c.Pr1 = c.Pr2 = c.Ps = 0;
                }

                c.MassN = TangentMass(a.InvMass, a.InvI, c.RA, invM, invI, c.RB, c.N, two);
                c.MassT1 = TangentMass(a.InvMass, a.InvI, c.RA + c.In, invM, invI, c.RB + c.In, c.T1, two);
                c.MassT2 = TangentMass(a.InvMass, a.InvI, c.RA + c.In, invM, invI, c.RB + c.In, c.T2, two);
                if (fa || fb) c.VnMet = -Math.Min(Math.Max(0, -c.Vn0), Math.Sqrt(2 * took / c.MassN));
                invI = invI + a.InvI;
                if (c.Rolling) (c.MassR1, c.MassR2) = (1 / c.T1.Dot(invI * c.T1), 1 / c.T2.Dot(invI * c.T2));
                if (c.MassS > 0) c.MassS = 1 / c.N.Dot(invI * c.N);
                if (_patchOf[i] >= 0) _patchPool[_patchOf[i]].Ready = false;
                if (_stackCount > 0 && _stackOf[i] >= 0)
                {
                    var st = _stackPool[_stackOf[i]];
                    for (int q = 0; q < st.N; q++) _stackOf[st.Contacts[q]] = -1;   // point by point
                }
            }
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
                if (a.InvMass == 0 || b.InvMass == 0 || _far[c.SA] || _far[c.SB]) continue;
                var apart = (a.X + a.DX + c.RA - b.X - b.DX - c.RB) * 0.5;
                if (apart.LengthSquared == 0) continue;
                c.RA -= apart;
                c.RB += apart;
                // its bounce is of the approach this point had, and its masses are this point's: kept from the old one, a pair
                // of magnets fluttering against each other at thousands of rad/s bounced off harder than it met
                c.VnMet = c.Vn0 - (_spinGiven[c.SA] + _spinGiven[c.SB]).Cross(apart).Dot(c.N);
                c.MassN = TangentMass(a.InvMass, a.InvI, c.RA, b.InvMass, b.InvI, c.RB, c.N, true);
                c.MassT1 = TangentMass(a.InvMass, a.InvI, c.RA + c.In, b.InvMass, b.InvI, c.RB + c.In, c.T1, true);
                c.MassT2 = TangentMass(a.InvMass, a.InvI, c.RA + c.In, b.InvMass, b.InvI, c.RB + c.In, c.T2, true);
            }
        }

        /// <summary>
        /// After the relaxation and the bounce: their impulses were turned into spin by the inertia the substep began with; the
        /// body has turned since, and the angular momentum they gave is I₀·Δω, so its spin is I₁⁻¹·I₀·Δω.
        /// </summary>
        private void SettleFreeSpins(int count)
        {
            foreach (var f in _farContacts)
            {
                ref var c = ref _contacts[f.Contact];
                c.Sep = f.Sep;
                (c.Pt1, c.Pt2) = (c.Pt1 + f.Pt1, c.Pt2 + f.Pt2);
                (c.Pr1, c.Pr2, c.Ps) = (c.Pr1 + f.Pr1, c.Pr2 + f.Pr2, c.Ps + f.Ps);
            }

            _farContacts.Clear();
            for (int i = 0; i < count; i++)
            {
                var turned = _spinTurned[i];
                if (double.IsNaN(turned.X)) continue;
                ref var st = ref _state[i];
                var d = st.W - turned;
                if (d.X == 0 && d.Y == 0 && d.Z == 0) continue;
                st.W = turned + InertiaOf(i).Inverse() * (_inertiaStart[i] * d);
            }
        }

        /// <summary>
        /// A free body's spin after a time <paramref name="h"/>, from <paramref name="w0"/> with the inertia
        /// <paramref name="inertia"/> it starts with (world frame): <paramref name="mid"/> is the spin its orientation turns
        /// by, <paramref name="w1"/> the spin it ends with. False when the spin stays as it is (about a principal axis). [hizli-donus] One that
        /// turns farther in the step than the rule is good for (over 2 rad) takes it in as many turns of a radian: a splinter at 6000 rad/s was left
        /// to the solver's own spin there, and its angular momentum went wherever that took it.
        /// </summary>
        internal static bool FreeTurn(Mat3 inertia, Vec3 w0, double h, out Vec3 mid, out Vec3 w1, Vec3 carried = default)
        {
            double far = w0.Length * h;
            if (!(far > 2)) return Turn(inertia, w0, h, out mid, out w1, carried);
            mid = w1 = w0;
            var held = inertia * w0 + carried;
            if (!(far < 1000) || !(w0.Cross(held).Length * h > 1e-13 * held.Length)) return false;   // NaN too
            int parts = (int)Math.Ceiling(far);
            double part = h / parts;
            var all = Quat.Identity;
            for (int i = 0; i < parts; i++)
            {
                var turned = Mat3.FromColumns(all.Rotate(Vec3.UnitX), all.Rotate(Vec3.UnitY), all.Rotate(Vec3.UnitZ));
                if (!Turn(turned * inertia * turned.Transpose(), w1, part, out var by, out var next, all.Rotate(carried))) (by, next) = (w1, w1);
                all = (Quat.Identity.Spun(by, part) * all).Normalized();
                w1 = next;
            }

            // (the one spin that brings it where it ends)
            var axis = new Vec3(all.X, all.Y, all.Z);
            double size = axis.Length;
            mid = size > 0 ? axis * (2 * Math.Atan2(size, all.W) / (size * h)) : Vec3.Zero;
            return true;
        }

        /// <summary>One such turn; <paramref name="carried"/> is the momentum of the rotors it carries, which turns with it (world, as the step begins).</summary>
        private static bool Turn(Mat3 inertia, Vec3 w0, double h, out Vec3 mid, out Vec3 w1, Vec3 carried)
        {
            mid = w1 = w0;
            var l0 = inertia * w0 + carried;
            if (!(w0.Cross(l0).Length * h > 1e-13 * l0.Length)) return false;
            double k = h;
            for (int pass = 0; pass < 12; pass++)
            {
                var im = inertia * mid + carried;
                var f = inertia * (mid - w0) + mid.Cross(im) * (0.5 * k);
                var d = (inertia + (Mat3.Skew(mid) * inertia - Mat3.Skew(im)) * (0.5 * k)).Inverse() * f;
                mid -= d;
                double half = 0.5 * h * mid.Length;
                if (!(half < 1.2)) return false;   // NaN too
                double next = half < 1e-4 ? h * (1 + half * half / 3) : h * Math.Tan(half) / half;
                bool done = d.Length <= 1e-14 * mid.Length && Math.Abs(next - k) <= 1e-14 * h;
                k = next;
                if (done) break;
            }

            w1 = Quat.Identity.Spun(mid, h).Rotate(mid * 2 - w0);
            return true;
        }
    }
}
