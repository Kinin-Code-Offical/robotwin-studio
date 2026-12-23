using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [zincir-satir] A chain's axes and what touches its parts, solved against each other to the end before the pass goes on. With the
    /// chain's answer (Mechanics/PhysicsScene.ChainAnswers.cs) its joints hold whatever these push, so a wheel's load, its grip and its motor
    /// have only each other to wait for, and the chain's own system need not be gone through again for each of their rounds: what a row's
    /// push gives every part of the chain is worked out once a substep, the first time it pushes, and the speeds stand side by side.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>Most times over its contacts' normals before what they rub.</summary>
        private const int MostLoadSweeps = 8;

        /// <summary>[kayan-teker] How fast (m/s) what holds may still slip, all that hold together pushing their best; a gear closing its error under wheels that stand asks for less.</summary>
        private const double SlipsAtOdds = 1e-3;

        /// <summary>A push that moves its bodies by less than this of what it would with no joint to them moves nothing: what is left is rounding.</summary>
        private const double NothingMoves = 1e-9;

        /// <summary>Most contacts of a chain whose grips are worked out together; what may hold of each: its friction, its rolling, its spin; and whose loads are.</summary>
        private const int MostGrips = 21, GripsOfContact = 3, MostLoads = 32;

        private const int RowsOfContact = 6;   // its normal, its two of friction, its two of rolling, its spin
        private const int HadOfContact = 9;   // what each pushed, and where its friction acted

        private int[] _touchOf = Array.Empty<int>();   // by contact: the chain it is solved with (−1: none)
        private int[] _touchAt = Array.Empty<int>();   // and its place there

        private sealed partial class JointChain
        {
            public int[] Touch = Array.Empty<int>();
            public int TouchCount, TouchPhase, Width;   // (Width: of Speed, as the substep began)
            public double[] Speed = Array.Empty<double>(), SpeedWas = Array.Empty<double>();   // its bodies' (6 each), then what its axes are given (GivenAxes)
            public double[] TouchJac = Array.Empty<double>();   // by row: its lines on its two bodies (6 and 6)
            public int[] TouchBody = Array.Empty<int>();   // by contact: where its two bodies' speeds stand (−1: it moves nothing)
            public double[] TouchFree = Array.Empty<double>(), TouchMass = Array.Empty<double>(), TouchAlone = Array.Empty<double>();   // by row: what moves by itself beneath it; its mass (0: not worked out yet); what a push would give its bodies with no joint to them
            public double[] TouchGives = Array.Empty<double>();   // by row: what its push gives, as wide as Speed
            public readonly PushSets Loads = new PushSets(), Grips = new PushSets();   // what the contacts' loads give each other; and their friction, rolling and spin (5 by contact)
            public bool LoadsKnown, GripsKnown;
            public ulong Slides;   // which of them slid when last worked out, this substep
            public double[] TouchAim = Array.Empty<double>();   // by contact: its bias alone, and what it is to come to besides (AimTouches)
            public double[] TouchSofter = Array.Empty<double>();   // by contact: how much it gives, as speed for each push (0: not at all)
            public double[] TouchBias = Array.Empty<double>(), TouchHad = Array.Empty<double>();   // by contact: its bias and its softness (3); its impulses as the pass found them, and where its friction acted (9)
        }

        /// <summary>Which contacts are solved with which chain, once the chains' answers are known.</summary>
        private void FindTouching(bool moving)
        {
            Grow(ref _touchOf, _contactCount);
            Grow(ref _touchAt, _contactCount);
            Array.Fill(_touchOf, -1, 0, _contactCount);
            for (int k = 0; k < _jointChainCount; k++) _jointChains[k].TouchCount = _jointChains[k].TouchPhase = 0;
            if (!_answers) return;
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (_stackCount > 0 && _stackOf[i] >= 0 || c.Film > 0) continue;
                if (c.Nearer > 0 && !(i > 0 && _touchOf[i - 1] >= 0 && OneFace(i - 1, i)))
                {
                    // a face rubs about the middle of its load: all of its points, or none
                    int to = i + 1;
                    bool wet = false;
                    for (; to < _contactCount && OneFace(i, to); to++) wet |= _contacts[to].Film > 0;
                    if (wet)
                    {
                        i = to - 1;
                        continue;
                    }
                }

                bool a = Moves(c.SA), b = Moves(c.SB);
                int chain = a ? _answerChain[c.SA] : b ? _answerChain[c.SB] : -1;
                if (chain < 0 || a && b && _answerChain[c.SB] != chain) continue;
                var ch = _jointChains[chain];
                if (ch.Touch.Length == ch.TouchCount) Array.Resize(ref ch.Touch, Math.Max(8, 2 * ch.TouchCount));
                (_touchOf[i], _touchAt[i]) = (chain, ch.TouchCount);
                ch.Touch[ch.TouchCount++] = i;
            }

            bool OneFace(int i, int j) => _contacts[i].A == _contacts[j].A && _contacts[i].B == _contacts[j].B;
            for (int k = 0; k < _jointChainCount; k++)
            {
                var ch = _jointChains[k];
                int n = ch.TouchCount, w = 6 * ch.BodyCount + ch.YieldCount;
                if (ch.BodyCount == 0) continue;
                ch.Width = w;
                Grow(ref ch.Speed, w);
                Grow(ref ch.SpeedWas, w);
                if (n == 0) continue;
                Grow(ref ch.TouchJac, 12 * RowsOfContact * n);
                Grow(ref ch.TouchBody, 2 * n);
                Grow(ref ch.TouchFree, RowsOfContact * n);
                Grow(ref ch.TouchMass, RowsOfContact * n);
                Grow(ref ch.TouchAlone, RowsOfContact * n);
                Grow(ref ch.TouchGives, w * RowsOfContact * n);
                Grow(ref ch.TouchBias, 3 * n);
                Grow(ref ch.TouchSofter, n);
                Grow(ref ch.TouchAim, 2 * n);
                Grow(ref ch.TouchHad, HadOfContact * n);
                Array.Clear(ch.TouchMass, 0, RowsOfContact * n);
                ch.LoadsKnown = ch.GripsKnown = false;
                ch.Slides = 0;
                for (int t = 0; t < n; t++)
                {
                    ref var c = ref _contacts[ch.Touch[t]];
                    ch.TouchBody[2 * t] = Moves(c.SA) ? 6 * _answerAt[c.SA] : -1;
                    ch.TouchBody[2 * t + 1] = Moves(c.SB) ? 6 * _answerAt[c.SB] : -1;
                    for (int d = 0; d < RowsOfContact; d++) Lines(ch, t, d, in c);
                }

                if (moving) AimTouches(ch, _h);
            }
        }

        /// <summary>
        /// [iz-amac] What a chain's contacts are to come to besides: how much faster than its body's velocity says each goes off over the substep, as its joints'
        /// aims have it (Mechanics/PhysicsScene.ChainAims.cs). A steered wheel turning with its car is given a lean by its hinge that its spin takes
        /// back (0.16 rad/s of a toy's at 3 m/s), and never leans; its two ends saw the one and not the other, a millimetre a second down and up. The hinge and
        /// the floor were at odds over it, tens of newtons a pass, and what they were left with was three wheels on the floor, never the same.
        /// </summary>
        private void AimTouches(JointChain ch, double h)
        {
            for (int t = 0; t < ch.TouchCount; t++)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                ch.TouchAim[2 * t + 1] = _rotors.Count == 0 ? 0 : (Goes(c.SA) - Goes(c.SB)).Dot(c.N);
                if (c.TreadCount == 0 || !Moves(c.SA)) continue;
                var axis = Bodies[c.A].Orientation.Rotate(Vec3.UnitZ);
                var middle = Bodies[c.A].Position - _state[c.SA].X;
                for (int q = c.TreadFirst; q < c.TreadFirst + c.TreadCount; q++)
                    if (_touchOf[q] == _touchOf[ch.Touch[t]]) ch.TouchAim[2 * _touchAt[q] + 1] = Line(in _contacts[q]);
                ch.TouchAim[2 * t + 1] = Line(in c);

                double Line(in Contact p) => Arc(ch, p.SA, middle + axis * (p.RA - middle).Dot(axis), h).Dot(p.N) / h - (_rotors.Count == 0 ? 0 : Goes(p.SB).Dot(p.N));
            }

            Vec3 Goes(int slot)
            {
                if (!Moves(slot) || !_spinHeld[slot]) return Vec3.Zero;
                TurnsBy(ch, slot, h);
                return Aside(slot);
            }
        }

        /// <summary>A contact's row: its lines on its bodies, and what of its speed is of a body nothing pushes.</summary>
        private void Lines(JointChain ch, int t, int d, in Contact c)
        {
            var l = d == 0 ? c.N : d == 1 ? c.T1 : d == 2 ? c.T2 : Vec3.Zero;
            Vec3 a, b;
            if (d == 0) (a, b) = (c.RA.Cross(l), -c.RB.Cross(l));
            else if (d < 3) (a, b) = ((c.RA + c.In).Cross(l), -(c.RB + c.In).Cross(l));
            else
            {
                a = d == 3 ? c.T1 : d == 4 ? c.T2 : c.N;
                b = -a;
            }

            int row = RowsOfContact * t + d, at = 12 * row;
            var j = ch.TouchJac;
            (j[at], j[at + 1], j[at + 2], j[at + 3], j[at + 4], j[at + 5]) = (l.X, l.Y, l.Z, a.X, a.Y, a.Z);
            (j[at + 6], j[at + 7], j[at + 8], j[at + 9], j[at + 10], j[at + 11]) = (-l.X, -l.Y, -l.Z, b.X, b.Y, b.Z);
            double free = 0;
            if (ch.TouchBody[2 * t] < 0) free += l.Dot(_state[c.SA].V) + a.Dot(_state[c.SA].W);
            if (c.SB >= 0 && ch.TouchBody[2 * t + 1] < 0) free += b.Dot(_state[c.SB].W) - l.Dot(_state[c.SB].V);
            ch.TouchFree[row] = free;
        }

        /// <summary>What a push of one along a contact's row gives its chain's bodies and axes, and the row's mass.</summary>
        private double MassOf(JointChain ch, int t, int d)
        {
            int row = RowsOfContact * t + d;
            if (ch.TouchMass[row] is var known && known != 0) return known;
            ref var c = ref _contacts[ch.Touch[t]];
            int m = 6 * ch.BodyCount, w = ch.Width, to = w * row, at = 12 * row;
            var (j, gives, answer) = (ch.TouchJac, ch.TouchGives, ch.Answer);
            Array.Clear(gives, to, w);
            double alone = 0;
            for (int e = 0; e < 2; e++, at += 6)
            {
                int b = ch.TouchBody[2 * t + e];
                if (b < 0) continue;
                for (int q = 0; q < 6; q++)
                    if (j[at + q] is var v && v != 0) BandRows.Take(ref gives[to], ref answer[(b + q) * m], -v, m);
                ref var s = ref _state[e == 0 ? c.SA : c.SB];
                var it = s.InvI * new Vec3(j[at + 3], j[at + 4], j[at + 5]);
                gives[to + b] += j[at] * s.InvMass;
                gives[to + b + 1] += j[at + 1] * s.InvMass;
                gives[to + b + 2] += j[at + 2] * s.InvMass;
                gives[to + b + 3] += it.X;
                gives[to + b + 4] += it.Y;
                gives[to + b + 5] += it.Z;
                alone += (j[at] * j[at] + j[at + 1] * j[at + 1] + j[at + 2] * j[at + 2]) * s.InvMass + j[at + 3] * it.X + j[at + 4] * it.Y + j[at + 5] * it.Z;
                for (int i = 0; i < ch.YieldCount; i++)
                    gives[to + m + i] += BandRows.Dot(ref ch.Yield[i * m + b], ref j[at], 6);
            }

            double k = Across(j, 12 * row, ch.TouchBody[2 * t], ch.TouchBody[2 * t + 1], ref gives[to]);
            double mass = alone > 0 ? Felt(k, alone) : double.Epsilon;   // (what nothing moves: no push to speak of)
            (ch.TouchMass[row], ch.TouchAlone[row]) = (mass, alone);
            if (d == 0) c.MassN = mass;
            else if (d == 1) c.MassT1 = mass;
            else if (d == 2) c.MassT2 = mass;
            else if (d == 3) c.MassR1 = mass;
            else if (d == 4) c.MassR2 = mass;
            else c.MassS = mass;
            return mass;
        }

        private static double Across(double[] j, int at, int a, int b, ref double speed)
        {
            double s = 0;
            if (a >= 0) s += BandRows.Dot(ref j[at], ref System.Runtime.CompilerServices.Unsafe.Add(ref speed, a), 6);
            if (b >= 0) s += BandRows.Dot(ref j[at + 6], ref System.Runtime.CompilerServices.Unsafe.Add(ref speed, b), 6);
            return s;
        }

        /// <summary>The masses of a contact that is solved with a chain, for what pushes it on its own (a blow).</summary>
        private void MassesOf(int contact)
        {
            if (!_answers || _touchOf[contact] < 0) return;
            var ch = _jointChains[_touchOf[contact]];
            for (int d = 0; d < 3; d++) MassOf(ch, _touchAt[contact], d);
        }

        /// <summary>The chain's axes, and with <paramref name="touching"/> its contacts, over and over until they stand (at most <paramref name="rounds"/> times).</summary>
        private void SolveChainRows(JointChain ch, bool touching, int rounds, bool useBias, double biasRate, double massScale, double impulseScale, double invH, bool relax)
        {
            int n = touching ? ch.TouchCount : 0, bodies = ch.BodyCount, m = 6 * bodies, w = ch.Width;
            if (n == 0 && ch.AxisCount == 0) return;
            var speed = ch.Speed;
            for (int b = 0, at = 0; b < bodies; b++, at += 6)
            {
                ref var s = ref _state[ch.Bodies[b]];
                (speed[at], speed[at + 1], speed[at + 2], speed[at + 3], speed[at + 4], speed[at + 5]) = (s.V.X, s.V.Y, s.V.Z, s.W.X, s.W.Y, s.W.Z);
            }

            Array.Clear(speed, m, w - m);
            Array.Copy(ch.GivenAxes, 0, speed, m, ch.YieldCount);
            var had = ch.TouchHad;
            if (n > 0)
            {
                int phase = relax ? 1 : useBias ? 2 : 3;
                if (ch.TouchPhase != phase)
                {
                    TouchBiases(ch, useBias, biasRate, massScale, impulseScale, invH, relax);
                    ch.Loads.Forget();
                }

                if (!relax)
                    for (int t = 0; t < n; t++) ch.TouchBias[3 * t] = ch.TouchAim[2 * t] + ch.TouchAim[2 * t + 1];
                ch.TouchPhase = phase;
                for (int t = 0, q = 0; t < n; t++, q += HadOfContact)
                {
                    ref var c = ref _contacts[ch.Touch[t]];
                    (had[q], had[q + 1], had[q + 2], had[q + 3], had[q + 4], had[q + 5]) = (c.Pn, c.Pt1, c.Pt2, c.Pr1, c.Pr2, c.Ps);
                    (had[q + 6], had[q + 7], had[q + 8]) = (c.In.X, c.In.Y, c.In.Z);
                }
            }

            double last = 0;
            bool mixed = false;   // [tur-karisim]
            double ease = useBias && ch.Aimed == 1 ? 100 : 1;   // (the first pass's aims are the substep's start: the next one's move it by more than that)
            ch.Stands = n == 0;
            ch.MixCount = 0;
            Span<byte> holds = stackalloc byte[Math.Min(n, MostGrips)];
            for (int round = 0; round < rounds; round++)
            {
                bool moved = false;
                ch.RoundsDone++;
                if (rounds > 1) Array.Copy(speed, ch.SpeedWas, m);
                // what it stands on first, to the end, then what rubs: a wheel set down before the others tips the car, and what that rubs
                // off the floor stayed in its gears, one wheel's pull against the next
                for (int sweep = 0; ; sweep++)
                {
                    if (ch.AxisCount > 0)
                    {
                        if (ch.YieldCount > 0) TakeGivenAxes(ch, speed.AsSpan(m, ch.YieldCount));
                        SolveAxes(ch, speed, useBias, biasRate, invH);
                        if (ch.YieldCount > 0) moved |= Unyield(ch);
                    }

                    bool loaded = n > 0 && SolveLoads(ch, n, w, relax);
                    if (!loaded || sweep == MostLoadSweeps || ch.AxisCount == 0) break;
                }

                moved |= CentreFaces(ch, n, w);
                holds.Clear();
                if (n <= MostGrips) SolveGrips(ch, n, w, holds);
                for (int t = 0; t < n; t++) SolveTouch(ch, t, w, n > MostGrips ? 0 : holds[t]);
                if (rounds > 1 && Stand(speed, ch.SpeedWas, m, ref last, mixed ? 0.5 : 0.1, ease))
                {
                    ch.Stands = true;
                    break;
                }

                if (n > 0 && round + 1 < rounds) mixed |= MixRounds(ch, n, m, w, moved);
            }

            for (int b = 0, at = 0; b < bodies; b++, at += 6)
            {
                ref var s = ref _state[ch.Bodies[b]];
                s.V = new Vec3(speed[at], speed[at + 1], speed[at + 2]);
                s.W = new Vec3(speed[at + 3], speed[at + 4], speed[at + 5]);
            }

            Array.Copy(speed, m, ch.GivenAxes, 0, ch.YieldCount);
            for (int t = 0, q = 0; t < n; t++, q += HadOfContact)
            {
                // what each contact pushed in all: the joints' share of it, and the ground's
                ref var c = ref _contacts[ch.Touch[t]];
                double dn = c.Pn - had[q], d1 = c.Pt1 - had[q + 1], d2 = c.Pt2 - had[q + 2], r1 = c.Pr1 - had[q + 3], r2 = c.Pr2 - had[q + 4], ds = c.Ps - had[q + 5];
                var moved = c.In - new Vec3(had[q + 6], had[q + 7], had[q + 8]);
                if (dn == 0 && d1 == 0 && d2 == 0 && r1 == 0 && r2 == 0 && ds == 0 && moved.LengthSquared == 0) continue;
                Vec3 rub = c.T1 * d1 + c.T2 * d2, p = c.N * dn + rub, couple = c.In.Cross(rub) + moved.Cross(c.T1 * had[q + 1] + c.T2 * had[q + 2]) + c.T1 * r1 + c.T2 * r2 + c.N * ds;
                Vec3 la = c.RA.Cross(p) + couple, lb = -(c.RB.Cross(p) + couple);
                bool a = ch.TouchBody[2 * t] >= 0, b = ch.TouchBody[2 * t + 1] >= 0;
                ch.Owes = true;
                if (a) Give(ch, _answerAt[c.SA], p, la);
                if (b) Give(ch, _answerAt[c.SB], -p, lb);
                if (!b) FromGround(c.SA, p, la);   // [enerji-momentum]
                else if (!a) FromGround(c.SB, -p, lb);
            }

            void Give(JointChain to, int at, Vec3 p, Vec3 l)
            {
                to.GivenP[at] += p * _answerSoft;
                to.GivenL[at] += l * _answerSoft;
            }

            static bool Stand(double[] now, double[] was, int m, ref double last, double least, double ease)
            {
                const double byV = 1 / (SettledSpeed * SettledSpeed), byW = 1 / (SettledSpin * SettledSpin);
                double most = 0;
                for (int a = 0; a < m; a += 6)
                {
                    double x = now[a] - was[a], y = now[a + 1] - was[a + 1], z = now[a + 2] - was[a + 2];
                    double p = now[a + 3] - was[a + 3], q = now[a + 4] - was[a + 4], r = now[a + 5] - was[a + 5];
                    most = Math.Max(most, Math.Max((x * x + y * y + z * z) * byV, (p * p + q * q + r * r) * byW));
                }

                double change = Math.Sqrt(most), rate = last > 0 ? Math.Min(0.99, Math.Max(least, change / last)) : 0.99;
                last = change;
                return change * rate < (1 - rate) * ease;
            }
        }

        /// <summary>[yuz-surtunme] As <see cref="CentreFaceFriction"/>, for the faces that touch a chain: about the middle of the load they came to; what they rubbed so far with it.</summary>
        private bool CentreFaces(JointChain ch, int n, int w)
        {
            bool moved = false;
            for (int t = 0, run; t < n; t += run)
            {
                ref var first = ref _contacts[ch.Touch[t]];
                run = 1;
                if (!(first.Nearer > 0)) continue;
                double load = first.Pn;
                Vec3 middle = Vec3.Zero, rub = first.T1 * first.Pt1 + first.T2 * first.Pt2;
                for (; t + run < n; run++)
                {
                    ref var c = ref _contacts[ch.Touch[t + run]];
                    if (c.A != first.A || c.B != first.B) break;
                    load += c.Pn;
                    middle += (c.RA - first.RA) * c.Pn;
                    rub += c.T1 * c.Pt1 + c.T2 * c.Pt2;
                }

                if (!(load > 0)) continue;
                var by = middle * (first.Nearer / load) - first.In;
                by -= first.N * by.Dot(first.N);
                if (by.LengthSquared < 1e-18) continue;
                moved = true;
                double turn = by.Cross(rub).Dot(first.N);
                int spin = RowsOfContact * t + 5;
                if (turn != 0)
                {
                    MassOf(ch, t, 5);
                    BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[spin * w], -turn, w);
                }

                for (int k = t; k < t + run; k++)
                {
                    ref var c = ref _contacts[ch.Touch[k]];
                    c.In += by;
                    for (int d = 1; d < 3; d++)
                    {
                        Lines(ch, k, d, in c);
                        ch.TouchMass[RowsOfContact * k + d] = 0;
                        if (ch.GripsKnown) ch.Grips.Changed(5 * k + d - 1);
                    }
                }
            }

            return moved;
        }

        /// <summary>What each of a chain's contacts is to come to, for this kind of pass (as <see cref="SolvePointNormal"/>).</summary>
        private void TouchBiases(JointChain ch, bool useBias, double biasRate, double massScale, double impulseScale, double invH, bool relax)
        {
            // [sifir-aralik] once one of its supports has gone in, the others that rest give as it does. A contact is as stiff as can be at nought and a spring
            // a hair deeper: of the supports of a rigid thing the one that had never sunk bore whatever it was given and the others what
            // their springs did, and a block hinged behind a car bore half of the car on one edge, or nothing, as rounding had it
            bool gives = false;
            for (int t = 0; t < ch.TouchCount && useBias && !gives && ch.TouchCount > 1; t++) gives = GapNow(in _contacts[ch.Touch[t]], relax) < -LinearSlop - StackTouch;
            double mean = 0;
            for (int t = 0, q = 0, face = 0; t < ch.TouchCount; t++, q += 3, face--)
            {
                int i = ch.Touch[t];
                ref var c = ref _contacts[i];
                double s = GapNow(in c, relax), bias = 0, ms = 1, isc = 0;
                if (face <= 0 && _patchOf[i] >= 0 && _patchPool[_patchOf[i]] is { Flat: true } patch && t + patch.N <= ch.TouchCount && ch.Touch[t + patch.N - 1] == i + patch.N - 1)
                {
                    // [symmetric] a face on a face is open or pushed out as one: at exactly nought rounding split its corners, and it tipped
                    face = patch.N;
                    double lo = s, hi = s;
                    mean = 0;
                    for (int k = i; k < i + face; k++)
                    {
                        double at = GapNow(in _contacts[k], relax);
                        (lo, hi, mean) = (Math.Min(lo, at), Math.Max(hi, at), mean + at / face);
                    }

                    if (hi - lo > PatchFlatness) face = 0;
                }

                double way = face > 0 ? mean : s;
                if (way > 0) bias = Math.Max(s, 0) * invH;   // [egik-yuz] Mechanics/PhysicsScene.Patches.cs
                if (gives && way >= -LinearSlop && s >= -LinearSlop - StackTouch && c.Vn0 >= -BlowSpeed && !c.Firm) (ms, isc) = (massScale, impulseScale);   // (a corner in already of a face that is open stays as it is)
                else if (useBias && way < -LinearSlop)
                {
                    double rate;
                    (rate, ms, isc) = c.Firm ? _firm : (biasRate, massScale, impulseScale);
                    bias = Math.Max(rate * (s + LinearSlop), -MaxPushout);
                }

                (ch.TouchBias[q], ch.TouchBias[q + 1], ch.TouchBias[q + 2]) = (bias, ms, isc);
                ch.TouchSofter[t] = isc > 0 ? isc / (ms * SoftMass(ch, t, in c)) : 0;
                ch.TouchAim[2 * t] = bias;
            }
        }

        /// <summary>
        /// [dayali-kol] The mass a contact gives with as a spring of its own frequency: what it feels with the chain's joints holding and all their axes
        /// free, so that it is one spring whatever their friction, drives and stops do. By what it felt with them, an arm its motor pressed on a stop sank as
        /// one of its own weight until its friction could hold it; then the same few micrometres pushed as under a hundredfold, and the arm left
        /// its stop at 0.3 rad/s and came back, over and over.
        /// </summary>
        private double SoftMass(JointChain ch, int t, in Contact c)
        {
            int at = 12 * RowsOfContact * t, m = 6 * ch.BodyCount;
            var j = ch.TouchJac;
            var answer = ch.YieldFound > 0 ? ch.Rigid : ch.Answer;
            double alone = 0, k = 0;
            for (int e = 0; e < 2; e++)
            {
                int b = ch.TouchBody[2 * t + e], row = at + 6 * e;
                if (b < 0) continue;
                ref var s = ref _state[e == 0 ? c.SA : c.SB];
                var turn = new Vec3(j[row + 3], j[row + 4], j[row + 5]);
                alone += (j[row] * j[row] + j[row + 1] * j[row + 1] + j[row + 2] * j[row + 2]) * s.InvMass + turn.Dot(s.InvI * turn);
                for (int f = 0; f < 2; f++)
                {
                    int d = ch.TouchBody[2 * t + f];
                    if (d < 0) continue;
                    for (int q = 0; q < 6; q++)
                        if (j[row + q] is var v && v != 0) k += v * BandRows.Dot(ref answer[(b + q) * m + d], ref j[at + 6 * f], 6);
                }
            }

            return alone > 0 ? Math.Min(Felt(alone + k, alone), MostWeight(in c) / alone) : double.Epsilon;
        }

        /// <summary>How far apart a contact's bodies are at its point (in the relaxation, after their step).</summary>
        private static double GapNow(in Contact c, bool relax) => relax ? c.Left : c.Sep;

        /// <summary>
        /// [kalan-aralik] After the positions, before the arms go with them: how far apart each contact's bodies are now. Worked out of the arms where they
        /// have gone, a roller's turn about itself came in as a gap: 0.8 µm at the ends of a turning car's wheel, half the square of the turn times the
        /// radius under one that rolls on what can move (75 µm at 220 rad/s). A wheel that far off its floor carries nothing, and the others took its load.
        /// </summary>
        private void NoteGaps()
        {
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                ref var sa = ref _state[c.SA];
                var d = sa.DX + sa.DTheta.Cross(c.RA);
                if (c.B >= 0)
                {
                    ref var sb = ref _state[c.SB];
                    d -= sb.DX + sb.DTheta.Cross(c.RB);
                }

                c.Left = c.Sep + d.Dot(c.N);
            }
        }

        /// <summary>
        /// [zincir-yuk] The loads of all that touches a chain, together: those that push or are about to, as far as the first of them lets go; without it
        /// again; then any that close in by what the others push. Where they stand on more than it takes, the change that pushes least,
        /// unless one of them has to let go. True: they changed a speed by more than what counts as standing.
        /// </summary>
        private bool SolveLoads(JointChain ch, int n, int w, bool relax)
        {
            if (n == 1 || n > MostLoads)
            {
                bool any = false;
                for (int among = 0; among <= MostLoadSweeps; among++)
                {
                    double most = 0;
                    for (int t = 0; t < n; t++) most = Math.Max(most, SolveLoad(ch, t, w, relax));
                    if (!(most > SettledSpeed)) break;
                    any = true;
                    if (n == 1) break;
                }

                return any;
            }

            Span<int> rows = stackalloc int[n];
            Span<double> v = stackalloc double[n], was = stackalloc double[n], own = stackalloc double[n], r = stackalloc double[n], x = stackalloc double[n];
            uint on = 0;
            for (int t = 0; t < n; t++)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                (was[t], v[t]) = (c.Pn, 0);
                if (relax && c.Ahead) continue;
                if (c.Pn < 0)   // (followed on past nothing, a blow's rounds)
                {
                    SolveLoad(ch, t, w, relax);
                    was[t] = c.Pn;
                    t = -1;
                    on = 0;
                    continue;
                }

                v[t] = SpeedOf(ch, t, 0) + ch.TouchBias[3 * t];
                if (c.Pn > 0 || v[t] < 0) on |= 1u << t;
            }

            if (on == 0) return false;
            if (!ch.LoadsKnown)
            {
                ch.Loads.Start(n);
                ch.LoadsKnown = true;
            }

            var loads = ch.Loads;
            bool moved = false;
            for (int round = 0; round < 4 * n && on != 0; round++)
            {
                int m = 0;
                double fastest = 0, alone = 0;
                for (int t = 0; t < n; t++)
                {
                    if ((on >> t & 1) == 0) continue;
                    MassOf(ch, t, 0);
                    alone = Math.Max(alone, ch.TouchAlone[RowsOfContact * t]);
                    double softer = ch.TouchSofter[t];
                    own[m] = softer;
                    r[m] = -v[t] - softer * _contacts[ch.Touch[t]].Pn;
                    fastest = Math.Max(fastest, Math.Abs(r[m]));
                    rows[m++] = t;
                }

                double far = 1;
                x.Slice(0, m).Clear();
                if (fastest > 1e-4 * SettledSpeed)
                {
                    if (!loads.Knows(on))
                        for (int i = 0; i < m; i++)
                            for (int j = 0; j <= i; j++)
                                if (double.IsNaN(loads.K[rows[i] * n + rows[j]])) loads.K[rows[i] * n + rows[j]] = loads.K[rows[j] * n + rows[i]] = LoadGives(ch, rows[i], rows[j]);
                    double odd = fastest;
                    for (double before = double.PositiveInfinity; far >= 1 && odd > 1e-4 * SettledSpeed && odd < 0.5 * before;)
                    {
                        loads.Solve(on, rows.Slice(0, m), own, NothingMoves * alone, r, x);
                        far = Go(ch, rows, own, r, x, v, m, 1);
                        (before, odd) = (odd, 0);
                        for (int i = 0; i < m; i++) odd = Math.Max(odd, Math.Abs(r[i]));
                    }

                    // what no change of theirs gives: they are at odds, and the one that would part the fastest lets go
                    if (far >= 1 && odd > SettledSpeed)
                    {
                        int first = 0;
                        for (int i = 1; i < m; i++) if (r[i] < r[first]) first = i;
                        if (r[first] < -SettledSpeed && _contacts[ch.Touch[rows[first]]].Pn > 0)
                        {
                            x.Slice(0, m).Clear();
                            x[first] = -_contacts[ch.Touch[rows[first]]].Pn;
                            Go(ch, rows, own, r, x, v, m, 1);
                        }
                    }
                }

                uint now = 0;
                for (int i = 0; i < m; i++) if (_contacts[ch.Touch[rows[i]]].Pn > 0 || far < 1 && x[i] > 0) now |= 1u << rows[i];   // (one that has yet to push stays; what would pull lets go)
                bool let = now != on;
                on = now;
                if (let) continue;
                double least = -SettledSpeed;
                int next = -1;
                for (int t = 0; t < n; t++)
                    if ((on >> t & 1) == 0 && v[t] < least && !(relax && _contacts[ch.Touch[t]].Ahead)) (next, least) = (t, v[t]);
                if (next < 0) break;
                on |= 1u << next;
            }


            for (int t = 0; t < n; t++)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                double more = c.Pn - was[t];
                if (more == 0) continue;
                if (c.Pn > c.MaxPn) c.MaxPn = c.Pn;
                BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[RowsOfContact * t * w], -more, w);
                moved |= Math.Abs(more) > SettledSpeed * MassOf(ch, t, 0);
            }

            return moved;
        }

        /// <summary>The loads <paramref name="rows"/> changed by <paramref name="x"/>, as far as the first comes to nothing (at most <paramref name="most"/> times over): how far, the speeds with it.</summary>
        private double Go(JointChain ch, Span<int> rows, Span<double> own, Span<double> r, Span<double> x, Span<double> v, int m, double most)
        {
            double far = most;
            for (int i = 0; i < m; i++)
                if (x[i] < 0) far = Math.Min(far, _contacts[ch.Touch[rows[i]]].Pn / -x[i]);
            if (double.IsInfinity(far)) return far;
            for (int i = 0; i < m; i++)
            {
                ref var c = ref _contacts[ch.Touch[rows[i]]];
                double pn = c.Pn + far * x[i];
                if (x[i] < 0 && pn <= 1e-15 * -x[i] * far) pn = 0;
                double more = pn - c.Pn;
                c.Pn = pn;
                if (more != 0) for (int t = 0; t < v.Length; t++)
                {
                    ref double k = ref ch.Loads.K[t * v.Length + rows[i]];
                    if (double.IsNaN(k)) k = ch.Loads.K[rows[i] * v.Length + t] = LoadGives(ch, t, rows[i]);
                    v[t] += k * more;
                }
            }

            for (int i = 0; i < m; i++) r[i] = -v[rows[i]] - own[i] * _contacts[ch.Touch[rows[i]]].Pn;
            return far;
        }

        private double LoadGives(JointChain ch, int t, int from)
        {
            MassOf(ch, from, 0);
            return Across(ch.TouchJac, 12 * RowsOfContact * t, ch.TouchBody[2 * t], ch.TouchBody[2 * t + 1], ref ch.TouchGives[ch.Width * RowsOfContact * from]);
        }

        /// <summary>A contact's normal, against its chain; by how much that changed the speed there.</summary>
        private double SolveLoad(JointChain ch, int t, int w, bool relax)
        {
            ref var c = ref _contacts[ch.Touch[t]];
            if (relax && c.Ahead) return 0;
            int row = RowsOfContact * t;
            double vn = ch.TouchFree[row] + Across(ch.TouchJac, 12 * row, ch.TouchBody[2 * t], ch.TouchBody[2 * t + 1], ref ch.Speed[0]), bias = ch.TouchBias[3 * t];
            if (c.Pn == 0 && !(vn + bias < 0)) return 0;
            double mass = MassOf(ch, t, 0);
            double softer = ch.TouchSofter[t], pn = Math.Max(c.Pn - (softer > 0 ? (vn + bias + softer * c.Pn) / (1 / mass + softer) : mass * (vn + bias)), 0), more = pn - c.Pn;
            c.Pn = pn;
            if (pn > c.MaxPn) c.MaxPn = pn;
            if (more == 0) return 0;
            BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[row * w], -more, w);
            return Math.Abs(more) / mass;
        }

        /// <summary>
        /// [zincir-tutus] What holds a chain's contacts from slipping, rolling and spinning, worked out together: those that can hold altogether, and of the
        /// ways they can, the one that pushes least. Four wheels geared to one shaft stand on more than it takes to hold them, each can pull against
        /// the next, and solved one after the other they did: what a cart's setting down had rubbed off the floor stayed in its gears for good,
        /// and its motor turned against their teeth's friction. And a wheel that only the ground's rolling resistance keeps from turning took its
        /// grip for one on a free wheel, a twelfth of what stops the cart behind it. All go together as far as the first that comes to the most it can
        /// hold; that one slides, and the others are worked out again without it. [kayan-teker] So do those no push can hold altogether: a car's two front
        /// wheels turned alike in a bend, the axles' own bends apart. What still slips, slips against all its friction, so each pushes on against its slip
        /// till the first slides. Left at the least they could slip together, the car turned a third as far as its wheels pointed.
        /// </summary>
        private void SolveGrips(JointChain ch, int n, int w, Span<byte> holds)
        {
            Span<int> set = stackalloc int[GripsOfContact * n];   // contact and kind of what may hold
            Span<double> most = stackalloc double[GripsOfContact * n];
            int count = 0;
            for (int t = 0; t < n; t++)
            {
                ref var c = ref _contacts[ch.Touch[t]];
                double load = c.TreadCount > 0 ? TreadLoad(in c) : c.Pn;
                for (int kind = 0; kind < GripsOfContact; kind++)
                {
                    double at = Reckoned(in c, GripRow(in c, kind)), bound = at > 0 ? kind == 0 ? c.Mu * load : kind == 1 ? (c.Drag > 0 ? c.Drag : c.Crr) * load : c.Mu * load * SpinArm(in c, load) / at : 0;
                    if (!(bound > 0)) continue;
                    var (p1, p2) = Grip(in c, kind);
                    {
                        // sliding already, or faster than it could stop: it holds again only when that turns
                        bool slides = (ch.Slides >> (GripsOfContact * t + kind) & 1) != 0 || Math.Sqrt(p1 * p1 + p2 * p2) >= bound * (1 - 1e-12);
                        int row = 1 + GripRow(in c, kind);
                        p1 -= MassOf(ch, t, row) / at * SpeedOf(ch, t, row);
                        if (Paired(in c, kind)) p2 -= MassOf(ch, t, row + 1) / at * SpeedOf(ch, t, row + 1);
                        if (Math.Sqrt(p1 * p1 + p2 * p2) >= (slides ? 1 : 2) * bound) continue;
                        ch.Slides &= ~(1ul << (GripsOfContact * t + kind));
                    }

                    most[count] = bound;
                    set[count++] = GripsOfContact * t + kind;
                }
            }

            if (count < 2) return;
            int wide = 5 * n;
            if (!ch.GripsKnown)
            {
                ch.Grips.Start(wide);
                ch.GripsKnown = true;
            }

            Span<int> rows = stackalloc int[wide];
            Span<double> x = stackalloc double[wide], r = stackalloc double[wide];
            bool odd = false;
            while (count > 0)
            {
                int m = 0;
                ulong key = 0;
                for (int i = 0; i < count; i++)
                {
                    int t = set[i] / GripsOfContact, kind = set[i] % GripsOfContact, row = GripRow(in _contacts[ch.Touch[t]], kind);
                    key |= 1ul << set[i];
                    rows[m++] = 5 * t + row;
                    if (Wide(set[i]) > 1) rows[m++] = 5 * t + row + 1;
                }

                double fastest = 0;
                for (int i = 0; i < m; i++)
                {
                    r[i] = -Reckoned(in _contacts[ch.Touch[rows[i] / 5]], rows[i] % 5) * SpeedOf(ch, rows[i] / 5, 1 + rows[i] % 5);
                    fastest = Math.Max(fastest, Math.Abs(r[i]));
                }

                if (odd)
                {
                    double reach = double.PositiveInfinity;   // (far enough for one of them to slide)
                    for (int i = 0, o = 0; i < count; o += Wide(set[i]), i++)
                        reach = Math.Min(reach, 2 * most[i] / Math.Sqrt(r[o] * r[o] + (Wide(set[i]) > 1 ? r[o + 1] * r[o + 1] : 0)));
                    for (int i = 0; i < m; i++) x[i] = reach * r[i];
                }
                else if (fastest < 1e-4 * SettledSpeed) x.Slice(0, m).Clear();   // (they hold as they are)
                else
                {
                    if (!ch.Grips.Knows(key))
                        for (int i = 0; i < m; i++)
                            for (int j = 0; j <= i; j++)
                                if (double.IsNaN(ch.Grips.K[rows[i] * wide + rows[j]]))
                                    ch.Grips.K[rows[i] * wide + rows[j]] = ch.Grips.K[rows[j] * wide + rows[i]] = GripGives(ch, rows[i], rows[j]);
                    double alone = 0;
                    for (int i = 0; i < m; i++)
                        if (Reckoned(in _contacts[ch.Touch[rows[i] / 5]], rows[i] % 5) is var by) alone = Math.Max(alone, by * by * ch.TouchAlone[RowsOfContact * (rows[i] / 5) + 1 + rows[i] % 5]);
                    ch.Grips.Solve(key, rows.Slice(0, m), default, NothingMoves * alone, r, x);
                }

                double far = 1;
                for (int i = 0, o = 0; i < count; o += Wide(set[i]), i++)
                {
                    int kind = set[i] % GripsOfContact;
                    var (p1, p2) = Grip(in _contacts[ch.Touch[set[i] / GripsOfContact]], kind);
                    far = Math.Min(far, Until(p1, p2, x[o], Wide(set[i]) > 1 ? x[o + 1] : 0, most[i]));
                }

                int left = 0;
                for (int i = 0, o = 0; i < count; i++)
                {
                    int t = set[i] / GripsOfContact, kind = set[i] % GripsOfContact, wide2 = Wide(set[i]);
                    ref var c = ref _contacts[ch.Touch[t]];
                    int row = RowsOfContact * t + 1 + GripRow(in c, kind);
                    var (p1, p2) = Grip(in c, kind);
                    double n1 = p1 + far * x[o], n2 = wide2 > 1 ? p2 + far * x[o + 1] : 0, len = Math.Sqrt(n1 * n1 + n2 * n2), by = Reckoned(in c, GripRow(in c, kind));
                    o += wide2;
                    if (len >= most[i] * (1 - 1e-12))
                    {
                        (n1, n2) = (n1 * most[i] / len, n2 * most[i] / len);
                        ch.Slides |= 1ul << set[i];
                    }
                    else
                    {
                        (set[left], most[left]) = (set[i], most[i]);
                        left++;
                    }

                    if (n1 != p1) BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[row * w], (p1 - n1) * by, w);
                    if (n2 != p2) BandRows.Take(ref ch.Speed[0], ref ch.TouchGives[(row + 1) * w], (p2 - n2) * by, w);
                    if (kind < 2 && c.Drag > 0) (kind == 0 ? ref c.Pt1 : ref c.Pt2) = n1;
                    else if (kind == 0) (c.Pt1, c.Pt2) = (n1, n2);
                    else if (kind == 1) (c.Pr1, c.Pr2) = (n1 * by, n2 * by);
                    else c.Ps = n1 * by;
                }

                bool done = far >= 1 || left == count, pushed = odd;
                count = left;
                odd = false;
                if (!done) continue;
                for (int i = 0; i < m && !pushed; i++)
                    odd |= Math.Abs(SpeedOf(ch, rows[i] / 5, 1 + rows[i] % 5) * Reckoned(in _contacts[ch.Touch[rows[i] / 5]], rows[i] % 5)) > SlipsAtOdds;
                if (odd) continue;
                for (int i = 0; i < count; i++) holds[set[i] / GripsOfContact] |= (byte)(1 << set[i] % GripsOfContact);
                return;
            }

            int Wide(int grip) => Paired(in _contacts[ch.Touch[grip / GripsOfContact]], grip % GripsOfContact) ? 2 : 1;

            static (double, double) Grip(in Contact c, int kind) => kind < 2 && c.Drag > 0 ? (kind == 0 ? c.Pt1 : c.Pt2, 0) : kind == 0 ? (c.Pt1, c.Pt2) : kind == 1 ? (c.Pr1 / c.RollR, c.Pr2 / c.RollR) : (c.Ps / c.SpinR, 0);

            // how much of (x, y) more takes (a, b) to a length
            static double Until(double a, double b, double x, double y, double length)
            {
                double xx = x * x + y * y, ax = a * x + b * y, left = Math.Max(0, length * length - a * a - b * b);
                if (!(xx > 0) || !(xx + 2 * ax > left)) return 1;
                double root = Math.Sqrt(ax * ax + xx * left);
                return ax > 0 ? left / (ax + root) : (root - ax) / xx;
            }
        }

        /// <summary>The radius a contact's turn is reckoned at (its friction, its rolling and its spin, two rows, two and one): pushes in newton-seconds, speeds in metres a second.</summary>
        private static double Reckoned(in Contact c, int row) => row < 2 ? c.Mu > 0 ? 1 : 0 : row < 4 ? c.Rolling ? c.RollR : 0 : c.SpinR;

        /// <summary>Whether a grip of a contact holds two ways with one bound. [rulo-cekisi] On a free roller the first holds along it, the second is its own drag across.</summary>
        private static bool Paired(in Contact c, int kind) => kind < 2 && !(c.Drag > 0);

        /// <summary>The first of a grip's rows (of the five a contact holds with).</summary>
        private static int GripRow(in Contact c, int kind) => kind < 2 && c.Drag > 0 ? kind : 2 * kind;

        /// <summary>The speed along the grip <paramref name="k"/> from a push of one along <paramref name="l"/> (five a contact).</summary>
        private double GripGives(JointChain ch, int k, int l)
        {
            int tk = k / 5, tl = l / 5, rk = 1 + k % 5, rl = 1 + l % 5;
            MassOf(ch, tk, rk);
            MassOf(ch, tl, rl);
            return Reckoned(in _contacts[ch.Touch[tk]], k % 5) * Reckoned(in _contacts[ch.Touch[tl]], l % 5)
                * Across(ch.TouchJac, 12 * (RowsOfContact * tk + rk), ch.TouchBody[2 * tk], ch.TouchBody[2 * tk + 1], ref ch.TouchGives[ch.Width * (RowsOfContact * tl + rl)]);
        }

        /// <summary>The speed of a contact's row as its chain's bodies go.</summary>
        private static double SpeedOf(JointChain ch, int t, int d)
        {
            int row = RowsOfContact * t + d;
            return ch.TouchFree[row] + Across(ch.TouchJac, 12 * row, ch.TouchBody[2 * t], ch.TouchBody[2 * t + 1], ref ch.Speed[0]);
        }

        /// <summary>How far from its middle a contact's face rubs as it spins.</summary>
        private static double SpinArm(in Contact c, double load) => c.SpinK > 0 ? Math.Min(c.SpinR, c.SpinK * Math.Cbrt(Math.Max(0, load))) : c.SpinR;

        /// <summary>
        /// [koni-kesin] What two rows of one contact push with, within <paramref name="most"/>: its bodies give <paramref name="k1"/>, <paramref name="cross"/>
        /// and <paramref name="k2"/> to a push of one, and pushed as they are they go at (<paramref name="v1"/>, <paramref name="v2"/>). What holds stops them;
        /// what slides pushes straight against how they then slip, |push(μ)| = most with (K + μ)·push = K·had − v, μ the slip over the most. Taken row by
        /// row and cut back to the circle, a wheel that rolled slowly turned its rolling resistance the way it rolled by a thousandth of itself a round:
        /// tilting it takes five hundred times the mass of turning it, and a driving car's solve took all its rounds in every pass.
        /// </summary>
        internal static (double, double) InCone(double k1, double cross, double k2, double had1, double had2, double v1, double v2, double most)
        {
            if (!(most > 0) || double.IsInfinity(k1 + k2)) return (0, 0);   // (nothing to hold with, or nothing that moves)
            double limit = Math.Sqrt(k1 * k2) * (1 - 1e-9);
            cross = Math.Max(-limit, Math.Min(limit, cross));
            double g1 = k1 * had1 + cross * had2 - v1, g2 = cross * had1 + k2 * had2 - v2, l1 = 0, l2 = 0;
            double mu = 0;
            for (int step = 0; ; step++)
            {
                double a = k1 + mu, b = k2 + mu, det = a * b - cross * cross;
                (l1, l2) = ((b * g1 - cross * g2) / det, (a * g2 - cross * g1) / det);
                double len = Math.Sqrt(l1 * l1 + l2 * l2);
                if (len <= most * (1 + 1e-14) || step == 20)
                {
                    if (len > most) (l1, l2) = (l1 * most / len, l2 * most / len);
                    return (l1, l2);
                }

                // Newton's on 1/|push|, near a line in μ: from below, never past it
                double turn = (b * l1 * l1 - 2 * cross * l1 * l2 + a * l2 * l2) / det;   // push·(K + μ)⁻¹·push
                double more = len * len / turn * (len - most) / most;
                if (!(more > 1e-15 * mu)) return (l1 * most / len, l2 * most / len);
                mu += more;
            }
        }

        /// <summary>One contact with a chain: its friction's cone, its rolling and its spin, as <see cref="SolvePoint"/> takes them.</summary>
        private void SolveTouch(JointChain ch, int t, int w, int holds)
        {
            ref var c = ref _contacts[ch.Touch[t]];
            int o = RowsOfContact * t, a = ch.TouchBody[2 * t], b = ch.TouchBody[2 * t + 1];
            var (speed, j, gives) = (ch.Speed, ch.TouchJac, ch.TouchGives);
            double load = c.TreadCount > 0 ? TreadLoad(in c) : c.Pn;
            if (c.Drag > 0)   // [rulo-cekisi]
            {
                if (c.Mu > 0 && (load > 0 || c.Pt1 != 0 || c.Pt2 != 0)) OnRoller(ref c, (holds & 1) == 0, (holds & 2) == 0);
            }
            else if ((holds & 1) == 0 && c.Mu > 0 && (load > 0 || c.Pt1 != 0 || c.Pt2 != 0))
            {
                (c.Pt1, c.Pt2) = Two(1, MassOf(ch, t, 1), MassOf(ch, t, 2), c.Mu * load, c.Pt1, c.Pt2);
            }

            if ((holds & 2) == 0 && c.Rolling && (load > 0 || c.Pr1 != 0 || c.Pr2 != 0))
            {
                (c.Pr1, c.Pr2) = Two(3, MassOf(ch, t, 3), MassOf(ch, t, 4), c.Crr * c.RollR * load, c.Pr1, c.Pr2);
            }

            if ((holds & 4) == 0 && c.SpinR > 0 && (load > 0 || c.Ps != 0))   // [phys]
            {
                double mass = MassOf(ch, t, 5), most = c.Mu * load * SpinArm(in c, load);
                double next = Math.Max(-most, Math.Min(most, c.Ps - mass * At(5))), more = next - c.Ps;
                c.Ps = next;
                if (more != 0) Push(5, more);
            }

            double At(int d) => ch.TouchFree[o + d] + Across(j, 12 * (o + d), a, b, ref speed[0]);

            void Push(int d, double by) => BandRows.Take(ref speed[0], ref gives[(o + d) * w], -by, w);

            void OnRoller(ref Contact c, bool along, bool across)
            {
                double had1 = c.Pt1, had2 = c.Pt2;
                if (along && across)
                {
                    double m1 = MassOf(ch, t, 1), m2 = MassOf(ch, t, 2);
                    (c.Pt1, c.Pt2) = InBox(1 / m1, Across(j, 12 * (o + 1), a, b, ref gives[(o + 2) * w]), 1 / m2, had1, had2, At(1), At(2), c.Mu * load, c.Drag * load);
                }
                else if (along) c.Pt1 = Math.Max(-c.Mu * load, Math.Min(c.Mu * load, had1 - MassOf(ch, t, 1) * At(1)));
                else if (across) c.Pt2 = Math.Max(-c.Drag * load, Math.Min(c.Drag * load, had2 - MassOf(ch, t, 2) * At(2)));
                if (c.Pt1 != had1) Push(1, c.Pt1 - had1);
                if (c.Pt2 != had2) Push(2, c.Pt2 - had2);
            }

            (double, double) Two(int d, double m1, double m2, double most, double had1, double had2)
            {
                double cross = Across(j, 12 * (o + d), a, b, ref gives[(o + d + 1) * w]);
                var (l1, l2) = InCone(1 / m1, cross, 1 / m2, had1, had2, At(d), At(d + 1), most);
                if (l1 != had1) Push(d, l1 - had1);
                if (l2 != had2) Push(d + 1, l2 - had2);
                return (l1, l2);
            }
        }
    }
}
