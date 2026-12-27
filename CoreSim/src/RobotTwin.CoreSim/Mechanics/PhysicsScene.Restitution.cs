using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [birlikte-sekme] Blows, and how the bodies part after them. Each struck point is thrown back at e times the speed it met at,
    /// several rounds over a face's corners, for one pass over them depends on their order and made flat-dropped boxes spin.
    /// <para>
    /// A part held by joints takes the blow with what holds it. Thrown back as if it were free, a steel bar on a hinge left its block
    /// at 0.64 of the speed it came with where its steel gives 0.92: its hinge parted for a substep, the next one pulled it back, the
    /// blow read a fraction of its force, and four fifths of its heat were booked to the hinge and not to the faces that met. The joints are
    /// solved again after each round, until the struck points leave as fast as they should.
    /// </para>
    /// <para>
    /// And it stops at once. The contact and the hinge are solved in turn, and where the push goes almost straight into the hinge (a
    /// clock's pin landing on a slanted pallet, nine tenths of it borne by the wheel's axle) each gives most of the push back to the
    /// other: the passes ended with the pin at two thirds of its speed, and it stopped over six milliseconds. In a substep with a
    /// blow on a jointed part the rounds go on until nothing changes, sped up as a conjugate gradient is (Silcowitz, Niebe and
    /// Erleben, The Visual Computer 26, 893, 2010: each round's change is a step, and the last steps are followed further).
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>A contact closing faster than this (m/s) is a blow.</summary>
        private const double BlowSpeed = 0.01;

        /// <summary>
        /// [darbe-yayi] The fastest (m/s) a contact's spring lets a part in. A load of <see cref="HeavyLoad"/> times its weight goes in at 7 mm/s; what comes faster
        /// is a blow, of which the springs let through a thirtieth: a plate resting on a wall and struck from behind at 40 m/s went 1 mm into it.
        /// </summary>
        private double SpringGives => BlowSpeed * _clock;

        /// <summary>
        /// [sikisan-parca] The fastest (m/s) a contact lets a part in under a blow: <see cref="SpringGives"/>, and what its spring gives way to of the push that has been there for
        /// a while (it grows by e in <see cref="CarriedWithin"/>). That is no blow. A roller between a wall and a leaning block had once been pushed by both with 59 kN, by a depth that gives 0.3; each could let go of no more than
        /// 7 mm/s of it a pass, one against the other, and they held it so for half a second.
        /// </summary>
        private double LetsIn(in Contact c, double biasRate, double softness) =>
            SpringGives + Math.Max(0, Math.Max(biasRate * (c.Sep + LinearSlop), -MaxPushout) + (c.Carried > 0 && c.MassN > 0 ? softness * c.Carried / (c.MassG > 0 ? c.MassG : c.MassN) : 0));

        private const double CarriedWithin = 1e-3;

        /// <summary>
        /// Whether a contact is held against a blow its spring would let in: a flexible sheet's is rigid as it is, and parts built into each other
        /// (<see cref="BuiltIn"/>) part gently: a shaft drawn half a millimetre into its coupling's bore was pushed out with 1.2 kN, not 0.4.
        /// </summary>
        private static bool HoldsBlows(in Contact c) => !c.Firm && !PartsGently(in c);

        /// <summary>
        /// [ic-ice] Whether what touches there is built into each other, or held into each other by joints: its spring parts it, and it is not thrown back.
        /// </summary>
        private static bool PartsGently(in Contact c) => c.Gentle;

        /// <summary>
        /// [ic-ice] Whether, of what parts gently, one has joints. There its spring alone pushes: the rigid pass after that may take of the push, and gives no more.
        /// Two parts of a linkage 30 mm into each other, their joints holding them that way, hardly moved each other: asked to stop them altogether the contact pushed
        /// with all it took, its friction turned that back on it, and one machine in 150 flew apart at 10³ to 10¹⁵ m/s.
        /// <para>
        /// [sikisan-parca] A part jammed between two others is no such thing: what one side pushes the other bears, and that only grows to what the springs hold if nothing takes it away.
        /// Held to the push of the soft pass, two of 600 such parts were pushed by a tenth of it, now and then by thirty times it, and never came to rest.
        /// </para>
        /// </summary>
        private bool GivesNoMore(in Contact c) => c.Gentle && (Hung(c.SA) || Hung(c.SB));

        /// <summary>Most rounds over a struck island, and how little (a share of the blow's speed) a round changes when it has settled.</summary>
        private const int MostBlowRounds = 60;

        private const double BlowNear = 1e-4;

        // what the joints and contacts bore before the blow: the next substep starts from that, not from the blow
        private readonly List<(int Island, int Row, double Impulse)> _calmRows = new List<(int, int, double)>();
        private readonly List<(int Island, SceneTether Rope, double[] Impulse)> _calmRopes = new List<(int, SceneTether, double[])>();
        private readonly List<(int Island, SceneJoint Joint, Vec3 Point)> _calmPoints = new List<(int, SceneJoint, Vec3)>();
        private readonly List<(int Island, SceneCoupling Coupling, double Low, double High)> _calmCouplings = new List<(int, SceneCoupling, double, double)>();
        private readonly List<(int Island, long Key, double Pn, Vec3 Pt, Vec3 Pr, double Ps)> _calmContacts = new List<(int, long, double, Vec3, Vec3, double)>();

        private double[] _blow = new double[8];   // by island: the fastest blow on a jointed part in it (m/s), 0 none
        private bool[] _calm = new bool[8];   // and whether what it bore before is kept

        /// <summary>
        /// [cekmez-dayama] Joints are being solved between the rounds of a bounce, with no contacts after them. What a stop, a motor or a bearing's friction may push with
        /// is seen to with a chain's contacts where it stands alone, and here none came: a slide's stop, thrown off its end by the floor, held on to it with
        /// 0.51 N·s, and two parts of 0.46 kg went from 2.5 J to 4.6 J in one substep.
        /// </summary>
        private bool _bouncing;

        private bool Bounces(in Contact c) => c.E > 0 && c.VnMet <= -RestitutionThreshold && c.MaxPn != 0 && !c.Ahead && !PartsGently(in c);

        /// <summary>What the jointed islands that may be struck in the substep bear, as its solve starts.</summary>
        private void FindBlows(double h)
        {
            _calmRows.Clear();
            _calmPoints.Clear();
            _calmRopes.Clear();
            _calmCouplings.Clear();
            _calmContacts.Clear();
            _loose.Clear();
            int islands = Math.Max(1, _islandCount);
            if (_blow.Length < islands) (_blow, _calm, _crowded) = (new double[2 * islands], new bool[2 * islands], new bool[2 * islands]);
            for (int n = 0; n < islands; n++)
            {
                int k = _islandCount < 2 ? -1 : n;
                (_blow[n], _calm[n], _crowded[n]) = (0, false, false);
                ForgetBlow(k);   // [sikisan-enerji] Mechanics/PhysicsScene.LooseBlows.cs
                if (!Jointed(k))
                {
                    if (Loose(k) && MayBeStruck(k, h)) NoteLoose(n, k);
                    continue;
                }

                var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
                for (int t = cf; t < ct && !_calm[n]; t++)
                {
                    ref var c = ref _contacts[ci == null ? t : ci[t]];
                    _calm[n] = c.Vn0 < -SpringGives && c.Sep < 1e-5 - 2 * c.Vn0 * h;
                }

                if (_calm[n]) KeepCalm(n);
            }
        }

        /// <summary>Whether an island's bodies are held by joints or ropes that are solved row by row (a flexible body's springs go by their own passes).</summary>
        private bool Jointed(int k)
        {
            var (rf, rt, _) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            var (pf, pt, _) = IslandRange(k, _pointCount, _islPointStart, _islPointIndex);
            var (gf, gt, _) = IslandRange(k, _couplingCount, _islCouplingStart, _islCouplingIndex);
            if (rf == rt && pf == pt && gf == gt && !Roped(k)) return false;
            if (_flexBlockCount == 0) return true;
            var order = k < 0 ? _rowPassAll : _islRowPassIndex;
            for (int t = rf; t < rt; t++)
                if (_flexBlockOfRow[order[t]] >= 0) return false;
            return true;
        }

        private enum BlowPass
        {
            /// <summary>The soft solve, whose velocities move the bodies.</summary>
            Moving,

            /// <summary>The rigid one after it, which leaves the velocities they go on with.</summary>
            Relaxing,

            /// <summary>And the struck points thrown back.</summary>
            Bouncing
        }

        /// <summary>
        /// After a solve's own passes: each struck island's contacts and joints to the end. The solve that moves the bodies too: a
        /// chain of links landing on a pulley one after the other, its blows settled only after it had moved, opened by 0.2 mm.
        /// </summary>
        private void SettleBlows(BlowPass pass)
        {
            for (int n = 0; n < Math.Max(1, _islandCount); n++)
            {
                if (!_calm[n]) continue;
                int k = _islandCount < 2 ? -1 : n;
                var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
                for (int t = cf; t < ct; t++)
                {
                    ref var c = ref _contacts[ci == null ? t : ci[t]];
                    if (c.Vn0 < -SpringGives && c.Pn > 0 && !c.Ahead) _blow[n] = Math.Max(_blow[n], -c.Vn0);
                }

                if (_blow[n] > 0) Settle(k, pass, _blow[n]);
            }

            SettleLoose(pass);
        }

        private void ApplyRestitution()
        {
            for (int n = 0; n < Math.Max(1, _islandCount); n++)
            {
                int k = _islandCount < 2 ? -1 : n;
                var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
                double met = 0;
                for (int t = cf; t < ct; t++)
                {
                    ref var c = ref _contacts[ci == null ? t : ci[t]];
                    if (Bounces(in c)) met = Math.Max(met, -c.VnMet);
                }

                if (met == 0) continue;
                if (Jointed(k))
                {
                    if (!_calm[n]) KeepCalm(n);
                    (_calm[n], _blow[n]) = (true, met);
                    StayPushes(k);
                    Settle(k, BlowPass.Bouncing, met);
                    PushAgain();
                }
                else
                {
                    // [sekme-payi] Beside a flexible body the joints are not solved again, but what a struck part passes
                    // on to them is theirs: unbooked, a pulley's axle read a quarter of the blow it held.
                    bool held = _answers && JointsHold(k);
                    if (held)
                    {
                        if (!_calm[n]) KeepCalm(n);
                        (_calm[n], _blow[n]) = (true, met);
                    }

                    for (int pass = 0; pass < Math.Max(1, RestitutionPasses); pass++) BounceOnce(cf, ct, ci);
                    if (_filmCount > 0) FilmsHoldBack(cf, ct, ci);
                    if (!held) continue;
                    TakeAllGiven(k);   // [zincir-yanit]
                    var (rf, rt, _) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
                    var order = k < 0 ? _rowPassAll : _islRowPassIndex;
                    for (int t = rf; t < rt; t++) KeepRowImpulse(order[t]);
                }
            }
        }

        /// <summary>
        /// [itilen-sekme] What pushes a body with a force does no more while its struck points are thrown back: a blow takes no time, and only what holds
        /// rigidly answers it. Pushing on, 700 N on a 4 g piece of a board drove its one corner into the floor at 1.2 m/s as the other was thrown back at 0.6, that
        /// one was thrown back in the next substep, each time a little faster, and the piece flew off at 7 m/s.
        /// </summary>
        private void StayPushes(int k)
        {
            if (Holds.Count == 0) return;
            var (rf, rt, _) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            var order = k < 0 ? _rowPassAll : _islRowPassIndex;
            for (int t = rf; t < rt; t++)
            {
                ref var r = ref _rows[order[t]];
                if (!IsHold(in r) || !HoldOf(in r).Pushes) continue;
                _stayed.Add((order[t], r.Lo, r.Hi));
                (r.Lo, r.Hi) = (r.Acc, r.Acc);
            }
        }

        private void PushAgain()
        {
            foreach (var (row, low, high) in _stayed) (_rows[row].Lo, _rows[row].Hi) = (low, high);
            _stayed.Clear();
        }

        private readonly List<(int Row, double Low, double High)> _stayed = new List<(int, double, double)>();

        /// <summary>Whether a joint holds anything in an island.</summary>
        private bool JointsHold(int k)
        {
            var (rf, rt, _) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            var (pf, pt, _) = IslandRange(k, _pointCount, _islPointStart, _islPointIndex);
            return rf < rt || pf < pt;
        }

        private void BlowRound(int k, BlowPass pass)
        {
            var p = _pass;
            if (pass == BlowPass.Bouncing)
            {
                var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
                BounceOnce(cf, ct, ci);
            }

            bool moving = pass == BlowPass.Moving;
            // (the joints rigid, drawn back together at the soft step's rate: solved to the end they need no give, and a blow of 0.3 m/s opened
            // them by 0.2 mm with it)
            _bouncing = pass == BlowPass.Bouncing;
            SolveJoints(moving, p.JBias, 1, 0, p.H, k);
            _bouncing = false;
            SolveCouplings(moving, p.JBias, 1, 0, k);
            if (_ropeCount > 0) SolveRopes(k);   // [ip-darbe]
            if (pass != BlowPass.Bouncing) SolveTouches(moving, p.CBias, p.CMass, p.CImp, p.H, !moving, k);
            TakeAllGiven(k);   // [zincir-yanit]
        }

        private double[] _at = new double[64], _next = new double[64], _way = new double[64];
        private readonly List<int> _blowBodies = new List<int>();
        private int[] _blowSeen = new int[16];
        private int _blowStamp;

        private void Settle(int k, BlowPass pass, double met)
        {
            GatherBlowBodies(k);
            int size = Carry(k, ref _at, false);
            if (pass == BlowPass.Bouncing) NoteSqueezed(k, size);
            if (_next.Length < size) _next = new double[2 * size];
            if (_way.Length < size) _way = new double[2 * size];
            double before = 0;
            int together = 0;
            for (int round = 0; round < MostBlowRounds; round++)
            {
                if (round == TogetherFrom && pass != BlowPass.Bouncing && !_crowded[Math.Max(0, k)])
                {
                    _crowded[Math.Max(0, k)] = true;   // [birlikte-temas] (no end of it one after the other)
                    before = 0;
                }

                BlowRound(k, pass);
                Carry(k, ref _next, false);
                double most = 0, size2 = 0;
                for (int i = 0; i < _blowBodies.Count; i++)
                {
                    int b = _blowBodies[i], at = 6 * i;
                    ref var st = ref _state[b];
                    double reach = Bodies[b].EffectiveShape?.BoundingRadius ?? 0.01;
                    double v = 0, w = 0;
                    for (int a = 0; a < 3; a++)
                    {
                        double dv = _next[at + a] - _at[at + a], dw = _next[at + 3 + a] - _at[at + 3 + a];
                        v += dv * dv;
                        w += dw * dw;
                    }

                    most = Math.Max(most, v + w * reach * reach);
                    size2 += (v + w * reach * reach) / st.InvMass;
                }

                bool whole = pass != BlowPass.Bouncing && _crowded[Math.Max(0, k)];
                if (whole && ++together > 1) break;   // [birlikte-temas] (what is solved whole gains nothing by being gone round; how it bounces is not)
                if (Math.Sqrt(most) < BlowNear * met || !double.IsFinite(size2)) break;
                // the last steps followed on by how much this one shrank; none shrinking, from here anew. The last round stands as solved.
                double on = round == 0 || before <= 0 || size2 >= before || whole ? 0 : size2 / before;
                before = size2;
                if (round == MostBlowRounds - 1) break;
                for (int i = 0; i < size; i++)
                {
                    double step = _next[i] - _at[i], far = on * _way[i];
                    _at[i] = _next[i] + far;
                    _way[i] = far + step;
                }

                if (!(on > 0)) continue;
                GoTo(k, _at);
            }

            if (pass == BlowPass.Bouncing) ReturnNoMore(k, size);
            var (rf, rt, _) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            var order = k < 0 ? _rowPassAll : _islRowPassIndex;
            for (int t = rf; t < rt; t++) KeepRowImpulse(order[t]);
            KeepRopes(k);
        }

        private double[] _squeezed = new double[64];   // an island's velocities and impulses as its blows have stopped it, before it is thrown back
        private double[] _squeezedSpeed = new double[16];   // by its contacts: how fast they part then, with what push; how fast they slip along both ways, and what rubs against it

        private const int OfSqueezed = 6;
        private double _rubbedIn;   // what their friction gave as they were stopped (J)

        private void NoteSqueezed(int k, int size)
        {
            Grow(ref _squeezed, size);
            Array.Copy(_at, _squeezed, size);
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            Grow(ref _squeezedSpeed, OfSqueezed * (ct - cf));
            _rubbedIn = 0;
            for (int t = cf; t < ct; t++)
            {
                ref var c = ref _contacts[ci == null ? t : ci[t]];
                var v = RelativeVelocity(c);
                var at = _squeezedSpeed.AsSpan(OfSqueezed * (t - cf), OfSqueezed);
                (at[0], at[1], at[2], at[3], at[4], at[5]) = (v.Dot(c.N), c.Pn, v.Dot(c.T1), v.Dot(c.T2), c.Pt1, c.Pt2);
                ref var sa = ref _state[c.SA];
                var slip = v + sa.V0 + sa.W0.Cross(c.RA);
                if (c.B >= 0) slip -= _state[c.SB].V0 + _state[c.SB].W0.Cross(c.RB);
                _rubbedIn += 0.5 * (c.Pt1 * slip.Dot(c.T1) + c.Pt2 * slip.Dot(c.T2));
            }
        }

        /// <summary>
        /// [sekme-isi] What an island's struck points give back as they part is no more than what they took as they closed. Thrown back at e times the speed it met at, a point
        /// gives back e² of it where nothing changes meanwhile. Where something does it may be anything: a part leaving its hinge's stop at 130 rad/s struck the floor with a corner, that turned the
        /// hinge against its stop, and thrown back against both of the parts the corner gave 0.69 J where it had taken 0.48. There the speed it met at says nothing, and it gives back e² of what it
        /// took (W. J. Stronge, Proc. R. Soc. Lond. A 431, 169, 1990): as far on the way from where the blow had stopped it as that is. Every bound that holds at both ends holds on the way.
        /// [birakilan-surtunme] What a point no longer rubs with, thrown off by another, counts with it. A ball on a slide's rod met two floors at one height and rubbed forward on the one, backward on
        /// the other; the harder threw it off, the other's rub was taken back, and what was left drove it on with 0.3 J where the blow had taken 0.75 J.
        /// </summary>
        private void ReturnNoMore(int k, int size)
        {
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            if (!(Over(1, false) > 0)) return;
            double low = 0, high = 1;
            for (int i = 0; i < 40; i++)
            {
                double mid = 0.5 * (low + high);
                if (Over(mid, true) > 0) high = mid;
                else low = mid;
            }

            Carry(k, ref _next, false);
            for (int i = 0; i < size; i++) _next[i] = _squeezed[i] + low * (_next[i] - _squeezed[i]);
            GoTo(k, _next);
            TakeAllGiven(k);

            // what it gives past what it took; by restitution: past what it is to give of that
            double Over(double far, bool byRestitution)
            {
                double took = 0, gives = 0, pushed = 0, asks = 0, rubs = Math.Max(0, _rubbedIn);
                for (int t = cf; t < ct; t++)
                {
                    ref var c = ref _contacts[ci == null ? t : ci[t]];
                    var was = _squeezedSpeed.AsSpan(OfSqueezed * (t - cf), OfSqueezed);
                    var v = RelativeVelocity(c);
                    rubs += far * ((c.Pt1 - was[4]) * (was[2] + 0.5 * far * (v.Dot(c.T1) - was[2])) + (c.Pt2 - was[5]) * (was[3] + 0.5 * far * (v.Dot(c.T2) - was[3])));
                    if (!Bounces(in c)) continue;
                    double from = was[0], had = was[1];
                    double to = from + far * (v.Dot(c.N) - from), more = far * (c.Pn - had);
                    double closing = 0.5 * Math.Min(from, 0), parting = 0.5 * Math.Max(from, 0);
                    if (from * to >= 0) (closing, parting) = (closing + 0.5 * Math.Min(to, 0), parting + 0.5 * Math.Max(to, 0));
                    else
                    {
                        double turns = from / (from - to);
                        (closing, parting) = (closing * turns + 0.5 * (1 - turns) * Math.Min(to, 0), parting * turns + 0.5 * (1 - turns) * Math.Max(to, 0));
                    }

                    took -= 0.5 * had * Math.Min(c.VnMet + from, 0) + more * closing;
                    double given = more * parting;
                    gives += given;
                    if (given <= 0) continue;
                    // (what lies on two floors at one height is stopped by both and thrown back by the harder: what each took is not each's to give)
                    pushed += given;
                    asks += given / (c.E * c.E);
                }

                return Math.Max(byRestitution && pushed > 0 ? gives * asks / pushed : gives, gives + rubs) - ReturnSlack * took;
            }
        }

        private const double ReturnSlack = 1.001;   // (the rounds end a ten-thousandth of the blow's speed off, and what is as elastic as can be gives back all)

        /// <summary>An island's velocities and impulses to those of a row of numbers: what its bodies are given for it comes from the fixed parts and the floor (between the bodies it adds up to nothing).</summary>
        private void GoTo(int k, double[] row)
        {
            for (int i = 0; i < _blowBodies.Count; i++)
            {
                ref var st = ref _state[_blowBodies[i]];
                int at = 6 * i;
                var dv = new Vec3(row[at], row[at + 1], row[at + 2]) - st.V;
                var dw = new Vec3(row[at + 3], row[at + 4], row[at + 5]) - st.W;
                FromGround(_blowBodies[i], dv * (1 / st.InvMass), st.InvI.Inverse() * dw);
            }

            Carry(k, ref row, true);
        }

        private void GatherBlowBodies(int k)
        {
            _blowBodies.Clear();
            if (_blowSeen.Length < Bodies.Count) _blowSeen = new int[2 * Bodies.Count];
            int stamp = ++_blowStamp;
            void Add(int b)
            {
                if (b < 0 || !(_state[b].InvMass > 0) || _blowSeen[b] == stamp) return;
                _blowSeen[b] = stamp;
                _blowBodies.Add(b);
            }

            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            for (int t = cf; t < ct; t++)
            {
                ref var c = ref _contacts[ci == null ? t : ci[t]];
                Add(c.SA);
                if (c.B >= 0) Add(c.SB);
            }

            var (rf, rt, _) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            var order = k < 0 ? _rowPassAll : _islRowPassIndex;
            for (int t = rf; t < rt; t++)
            {
                Add(_rows[order[t]].C);
                Add(_rows[order[t]].P);
            }

            var (pf, pt, pi) = IslandRange(k, _pointCount, _islPointStart, _islPointIndex);
            for (int t = pf; t < pt; t++)
            {
                ref var p = ref _points[pi == null ? t : pi[t]];
                Add(p.C);
                Add(p.P);
            }

            var (gf, gt, gi) = IslandRange(k, _couplingCount, _islCouplingStart, _islCouplingIndex);
            for (int t = gf; t < gt; t++)
            {
                ref var g = ref _couplingRows[gi == null ? t : gi[t]];
                if (g.Count > 0) Add(g.B0);
                if (g.Count > 1) Add(g.B1);
                if (g.Count > 2) Add(g.B2);
                if (g.Count > 3) Add(g.B3);
            }

            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                for (int q = 0; q < r.Count && (k < 0 || r.Island == k); q++) Add(r.B[q]);
            }
        }

        /// <summary>An island's velocities and impulses into a row of numbers, or back from it; how many there are.</summary>
        private int Carry(int k, ref double[] x, bool back)
        {
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            var (rf, rt, _) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            var (pf, pt, pi) = IslandRange(k, _pointCount, _islPointStart, _islPointIndex);
            var (gf, gt, gi) = IslandRange(k, _couplingCount, _islCouplingStart, _islCouplingIndex);
            int size = 6 * (_blowBodies.Count + pt - pf) + 9 * (ct - cf) + rt - rf + 2 * (gt - gf) + _ropeCount, n = 0;
            if (x.Length < size) x = new double[2 * size];
            var row = x;
            void One(ref double v)
            {
                if (back) v = row[n++];
                else row[n++] = v;
            }

            void Three(ref Vec3 v)
            {
                if (back) v = new Vec3(row[n], row[n + 1], row[n + 2]);
                else (row[n], row[n + 1], row[n + 2]) = (v.X, v.Y, v.Z);
                n += 3;
            }

            foreach (int b in _blowBodies)
            {
                ref var st = ref _state[b];
                Three(ref st.V);
                Three(ref st.W);
            }

            for (int t = cf; t < ct; t++)
            {
                ref var c = ref _contacts[ci == null ? t : ci[t]];
                One(ref c.Pn);
                One(ref c.Pt1);
                One(ref c.Pt2);
                One(ref c.Pr1);
                One(ref c.Pr2);
                One(ref c.Ps);

                // [tutucu-defteri] and what its face's friction turns the two with: the middle of the load it rubs about moves on between the rounds
                var turns = FrictionCouple(in c);
                Three(ref turns);
                if (!back || c.Nearer == 0) continue;
                var gives = FrictionCouple(in c);
                if ((gives - turns).LengthSquared > 1e-24 * gives.LengthSquared) ApplyAngular(c.SA, c.SB, gives - turns);
            }

            for (int t = pf; t < pt; t++)
            {
                var j = Joints[_points[pi == null ? t : pi[t]].Joint];
                Three(ref j.PointImpulse);
                Three(ref j.PointCoupled);
            }

            var order = k < 0 ? _rowPassAll : _islRowPassIndex;
            for (int t = rf; t < rt; t++) One(ref _rows[order[t]].Acc);
            for (int t = gf; t < gt; t++)
            {
                var g = _couplingRows[gi == null ? t : gi[t]].Coupling;
                One(ref g.Impulse);
                One(ref g.ImpulseHi);
            }

            for (int i = 0; i < _ropeCount; i++)
                if (k < 0 || _ropePool[i].Island == k) One(ref _ropePool[i].Acc);
            return n;
        }

        /// <summary>
        /// [ic-ice] What a struck point is thrown back with is at most what the blow pushed there and its restitution's share of that again. Two parts that a slide's stop
        /// holds from parting, a little askew to where they touch, cannot part at the speed they are asked to but by flying off at a thousand times it.
        /// (Asked only of what the joints hold: elsewhere the points of a face share a blow one way and its return another.)
        /// </summary>
        private double MostThrown(int contact)
        {
            if (!_answers || _touchOf[contact] < 0) return double.PositiveInfinity;
            var ch = _jointChains[_touchOf[contact]];
            int t = _touchAt[contact];
            ref var c = ref _contacts[contact];
            return MassOf(ch, t, 0) * ch.TouchAlone[RowsOfContact * t] > HeldBetween ? (1 + c.E) * c.MaxPn : double.PositiveInfinity;
        }

        /// <summary>One round over the struck points, a patch's together (Mechanics/PhysicsScene.Patches.cs).</summary>
        private void BounceOnce(int from, int to, int[]? index)
        {
            for (int t = from; t < to; t++)
            {
                int i = index == null ? t : index[t];
                int run = PatchesTogether ? PatchRun(i, _contactCount, null) : 1;   // [symmetric] (a pair's points follow each other)
                if (run >= 2 && PatchRestitution(i, run))
                {
                    for (int q = i; q < i + run; q++) KeepInCone(ref _contacts[q]);
                    t += run - 1;
                    continue;
                }

                ref var c = ref _contacts[i];
                MassesOf(i);   // [zincir-satir]
                if (!Bounces(in c))
                {
                    if (c.TreadCount > 0) KeepInCone(ref c);   // a cylinder's friction by what its struck points are left with
                    continue;
                }

                double vn = RelativeVelocity(c).Dot(c.N);
                double pn = Math.Min(Math.Max(c.Pn - c.MassN * (vn + c.E * c.VnMet), 0), MostThrown(i)), lambda = pn - c.Pn;
                c.Pn = pn;
                if (lambda != 0) ApplyImpulse(c.SA, c.SB, c.RA, c.RB, c.N * lambda);
                KeepInCone(ref c);
            }
        }

        private void KeepCalm(int n)
        {
            int k = _islandCount < 2 ? -1 : n;
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            for (int t = cf; t < ct; t++)
            {
                ref var c = ref _contacts[ci == null ? t : ci[t]];
                _calmContacts.Add((n, c.Key, c.Pn, c.T1 * c.Pt1 + c.T2 * c.Pt2, c.T1 * c.Pr1 + c.T2 * c.Pr2, c.Ps));
            }

            var (rf, rt, _) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            var order = k < 0 ? _rowPassAll : _islRowPassIndex;
            for (int t = rf; t < rt; t++) _calmRows.Add((n, order[t], RowImpulse(_rows[order[t]])));
            var (pf, pt, pi) = IslandRange(k, _pointCount, _islPointStart, _islPointIndex);
            for (int t = pf; t < pt; t++)
            {
                var j = Joints[_points[pi == null ? t : pi[t]].Joint];
                _calmPoints.Add((n, j, j.PointImpulse));
            }

            var (gf, gt, gi) = IslandRange(k, _couplingCount, _islCouplingStart, _islCouplingIndex);
            for (int t = gf; t < gt; t++)
            {
                var c = _couplingRows[gi == null ? t : gi[t]].Coupling;
                _calmCouplings.Add((n, c, c.Impulse, c.ImpulseHi));
            }

            for (int i = 0; i < _ropeCount; i++)
            {
                var r = _ropePool[i];
                if (r.Wrap == 0 && (k < 0 || r.Island == k)) _calmRopes.Add((n, r.Tether, (double[])r.Tether.RopeImpulse.Clone()));
            }
        }

        /// <summary>The substep's loads read, the struck islands start the next one from what they bore without the blow.</summary>
        private void CalmBlows()
        {
            foreach (var (n, row, impulse) in _calmRows)
            {
                if (!(_blow[n] > 0)) continue;
                _rows[row].Acc = impulse;
                KeepRowImpulse(row);
            }

            foreach (var (n, joint, point) in _calmPoints)
                if (_blow[n] > 0) joint.PointImpulse = point;
            foreach (var (n, rope, impulse) in _calmRopes)
                if (_blow[n] > 0) rope.RopeImpulse = impulse;
            foreach (var (n, coupling, low, high) in _calmCouplings)
                if (_blow[n] > 0) (coupling.Impulse, coupling.ImpulseHi) = (low, high);
            foreach (var (n, key, pn, pt, pr, ps) in _calmContacts)
                if (_blow[n] > 0 && _warm.TryGetValue(key, out var w)) _warm[key] = new WarmImpulse { Pn = pn, Pt = pt, Pr = pr, Ps = ps, H = w.H, Began = w.Began, Borne = w.Borne, Carried = w.Carried, A = w.A, B = w.B };
        }
    }
}
