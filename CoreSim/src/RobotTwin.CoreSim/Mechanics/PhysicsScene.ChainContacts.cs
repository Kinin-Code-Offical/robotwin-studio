using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [dr-zincir-temas] The contacts that carry what hangs from joints: a hoist's chain over its pulley, a belt of links round a drum, a
    /// hook in an eye. Each link there is pressed by the chain's pull with hundreds of times its own weight. Contacts and joints were
    /// solved in turn, each giving as a spring on the light link's mass does: a chain of 3 g links opened its hinges by 0.5 mm with half
    /// a kilogram on each end, and with 5 kg the two answered each other until nothing was finite.
    /// <para>
    /// Under a heavy load (Mechanics/PhysicsScene.HeavyLoads.cs) the contacts on the bodies of one set of joints are one system, and they
    /// push the bodies as their joints let them move: K = J·M⁻¹·Jᵀ less what the joints give back, K − Cᵀ·(G·M⁻¹·Gᵀ)⁻¹·C with G the
    /// joints' rows and C their coupling with the contacts' (the Schur complement, by the chain's own banded factor). Each solve's change is
    /// handed on through the joints at once, so what they held stays held; and the joints hold what the contacts push rigidly, as they
    /// hold the substep's forces and their drives.
    /// </para>
    /// <para>
    /// [bagli-zincir] A set of joints a gear or a belt couples is not held by its joints alone: the band holds no coupling, and its
    /// contacts solved through the joints turned the part the coupling held. A car whose two steering knuckles a belt ties to a servo horn
    /// stood on three wheels and pressed them with 16 to 100 N, its weight 3.7 N, through every turn. Such a set's contacts are under a
    /// heavy load only as a single part's are, by what they have carried for a while.
    /// </para>
    /// </summary>
    public sealed partial class SceneBody
    {
        /// <summary>[dr-zincir-temas] Until when (s) the chain it is in counts as leaning on something under a heavy load.</summary>
        internal double LeansUntil = double.NegativeInfinity;
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>Most points of a stack whose bodies hang from joints.</summary>
        private const int MostChainPoints = 24;

        /// <summary>
        /// A direction in which the contacts' bodies and all that is joined to them give less than this share of what their mass would in
        /// the open is the joints' own: two parts on one slide that are drawn into each other do not come apart whatever pushes them, and
        /// asked to they pushed with 10⁸ N.
        /// </summary>
        private const double HeldFast = 0.01;

        private int[] _jointGroup = Array.Empty<int>();
        private int[] _groupUnit = Array.Empty<int>();
        private bool[] _unitChained = Array.Empty<bool>();   // by unit: its stack's bodies hang from joints
        private bool[] _hung = Array.Empty<bool>();   // by body: a joint holds it
        private bool[] _unitGripped = Array.Empty<bool>(), _groupHangs = Array.Empty<bool>();   // by unit; by a set of joints' lowest body
        private bool[] _underStack = Array.Empty<bool>();   // by body: a heavy stack's

        [ThreadStatic] private static double[]? _answerRows;

        /// <summary>The set of joints each body is in: the lowest of its bodies, itself when no joint holds it.</summary>
        private void FindJointGroups()
        {
            int count = Bodies.Count;
            if (_jointGroup.Length < count) (_jointGroup, _groupUnit, _hung) = (new int[2 * count], new int[2 * count], new bool[2 * count]);
            Array.Clear(_hung, 0, count);
            for (int i = 0; i < count; i++) _jointGroup[i] = i;
            bool any = false;
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || j.HardPoint || j.ChildSlot < 0) continue;
                any = true;
                int c = SolverIndex(j.ChildSlot), p = j.ParentSlot < 0 ? -1 : SolverIndex(j.ParentSlot);
                _hung[c] = true;
                if (p >= 0) _hung[p] = true;
                if (p < 0 || !Moves(p) || !Moves(c)) continue;
                int a = GroupOf(p), b = GroupOf(c);
                if (a != b) _jointGroup[Math.Max(a, b)] = Math.Min(a, b);
            }

            if (_groupMass.Length < count) _groupMass = new double[2 * count];
            if (_groupCoupled.Length < count) _groupCoupled = new bool[2 * count];
            if (_groupBodies.Length < count) _groupBodies = new int[2 * count];
            Array.Clear(_groupMass, 0, count);
            Array.Clear(_groupCoupled, 0, count);
            Array.Clear(_groupBodies, 0, count);
            if (!any) return;
            for (int i = 0; i < count; i++)
                if (Moves(i) && SolverIndex(i) == i)
                {
                    int g = GroupOf(i);
                    _groupMass[g] += 1 / _state[i].InvMass;
                    _groupBodies[g]++;
                }

            for (int i = 0; i < _couplingCount; i++)   // [bagli-zincir] a stretching belt pulls as a spring does: a force the joints hold
            {
                ref var r = ref _couplingRows[i];
                if (r.Gamma > 0) continue;
                for (int m = 0; m < r.Count; m++)
                    if (Body(ref r, m) is int b && b >= 0 && Moves(b)) _groupCoupled[GroupOf(b)] = true;
            }
        }

        /// <summary>
        /// Whether what moves with a body, joined to it, weighs <see cref="HeavyLoad"/> times as much as it, and is too much to answer a push as one:
        /// a contact on a chain that does (Mechanics/PhysicsScene.ChainAnswers.cs) feels all of it anyway, and is solved with it.
        /// </summary>
        private bool HangsHeavy(int body) => body >= 0 && Hung(body) && GroupOf(body) is var g && _groupBodies[g] > MostAnswering && !_groupCoupled[g] && _groupMass[g] * _state[body].InvMass >= HeavyLoad;

        /// <summary>
        /// The faces of two bodies that push from opposite sides (a shaft in its bush, a nut on its screw): what presses them is how they were
        /// drawn into each other and no load; and the same of two bodies deeper in each other, anywhere, than twice what they push there sinks them by.
        /// Held without softness, such sides asked each other for pushes without end: a screw shaft in its coupling pushed with 2.7 MN.
        /// </summary>
        private void FindGripped()
        {
            if (_unitGripped.Length < _unitCount) _unitGripped = new bool[2 * _unitCount];
            if (_groupHangs.Length < Bodies.Count) _groupHangs = new bool[2 * Bodies.Count];
            Array.Clear(_unitGripped, 0, _unitCount);
            double soft = 2 * Math.PI * Math.Min(ContactHertz * _clock, MostOfRate / _h);
            for (int u = 0, end; u < _unitCount; u = end)
            {
                // the two bodies' units follow one another
                for (end = u + 1; end < _unitCount && _unitA[end] == _unitA[u] && _unitB[end] == _unitB[u]; end++) { }
                bool gripped = false;
                for (int v = u; v < end && !gripped; v++)
                    for (int q = _unitStart[v]; q < _unitStart[v] + _unitLength[v] && !gripped; q++)
                    {
                        // (each point against what pushes its way: a shaft lying on one side of a bore too narrow for it is 1.4 mm in the other, which bears nothing)
                        ref var c = ref _contacts[q];
                        if (!(-c.Sep > 5e-5)) continue;
                        // and they give side by side: forty points of a bore bear forty times what sinks one of them by that much
                        double push = 0, bears = 0;
                        for (int k = _unitStart[u]; k < _unitStart[end - 1] + _unitLength[end - 1]; k++)
                            if (_contacts[k].Pn > 0 && _contacts[k].N.Dot(c.N) is var along && along > 0)
                            {
                                push += _contacts[k].Pn * along;
                                bears += _contacts[k].MassN * along * along;
                            }

                        gripped = -c.Sep > 5e-5 + (push > 0 ? 2 * push / (_h * bears * soft * soft) : 0);
                    }

                gripped = gripped || TooWide(_unitStart[u], _unitStart[end - 1] + _unitLength[end - 1]);
                for (int v = u; v < end && !gripped; v++)
                {
                    if (!Pushes(v)) continue;
                    var n = _contacts[_unitStart[v]].N;
                    for (int w = u; w < v && !gripped; w++) gripped = n.Dot(_contacts[_unitStart[w]].N) < -0.5 && Pushes(w);
                }

                for (int v = u; v < end && gripped; v++) _unitGripped[v] = true;
            }

            // [gomulu-cift] what lies in the other further than the side across from there leaves it room for: a shaft of sixteen sides turned half a side on in a
            // bore of sixteen, 77 µm too wide for it, whichever of its sides pushes now (asked for by what they push alone, the two were held as a load's every other substep)
            bool TooWide(int from, int to)
            {
                for (int q = from; q < to; q++)
                {
                    ref var c = ref _contacts[q];
                    if (!(c.Sep < -LinearSlop)) continue;
                    for (int k = from; k < to; k++)
                    {
                        ref var d = ref _contacts[k];
                        if (!(c.Sep + d.Sep < -LinearSlop) || !(c.N.Dot(d.N) < -0.9)) continue;
                        var across = c.RA - d.RA;
                        double along = across.Dot(c.N);
                        if ((across - c.N * along).LengthSquared < 0.0625 * along * along) return true;   // (one over the other, or it need only straighten)
                    }
                }

                return false;
            }

            bool Pushes(int u)
            {
                for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++)
                    if (_contacts[q].Pn > 0) return true;
                return false;
            }
        }

        private int GroupOf(int body)
        {
            while (_jointGroup[body] != body)
            {
                _jointGroup[body] = _jointGroup[_jointGroup[body]];
                body = _jointGroup[body];
            }

            return body;
        }

        private bool Hung(int body) => Moves(body) && _hung[body];

        /// <summary>
        /// How far (rad) a link a load hangs from goes through its own swing in a substep of its own, and from how far in the scene's it takes
        /// one.
        /// </summary>
        private const double StrungTurn = 0.7, StrungMost = 1.2;

        private double[] _strung = Array.Empty<double>();   // by body: how hard its joints pull it straight (N·m/rad)

        /// <summary>
        /// The links a load pulls straight swing about their joints as a string's beads do, the faster the heavier it is and the lighter they
        /// are: at ω² = k/I, k = Σ F·r over a link's joints (its pull at each, along the arm to it) and I its inertia across them. A chain of
        /// 12 mm, 3 g links goes at 4000 rad/s under 5 kg, two radians in half a millisecond, where a step by the bodies' places at its
        /// start holds no more. Where the chain leans on something, such a link takes the substep its swing needs (the other islands keep
        /// theirs); a chain that swings free is held by its own system whatever the step, and a step that changed all along a weight's swing
        /// cost it 1 % of its energy.
        /// </summary>
        private void FindStrung()
        {
            bool any = false, anew = false;
            foreach (var j in Joints)
            {
                if (!Swings(j)) continue;
                if (!(j.ReactionForce.LengthSquared > 0))
                {
                    anew = true;
                    continue;
                }

                if (!any)
                {
                    any = true;
                    if (_strung.Length < Bodies.Count) _strung = new double[2 * Bodies.Count];
                    Array.Clear(_strung, 0, Bodies.Count);
                }

                Pull(j, j.ChildSlot, 1);
                Pull(j, j.ParentSlot, -1);
            }

            if (anew) any |= GuessPulls(any);
            if (!any) return;
            foreach (var j in Joints)
            {
                if (!Swings(j)) continue;
                Limit(j, j.ChildSlot);
                Limit(j, j.ParentSlot);
            }

            bool Swings(SceneJoint j) => j.Enabled && !j.Broken && !j.HardPoint && (j.Kind == JointKind.Hinge || j.Kind == JointKind.Ball) && j.ChildSlot >= 0;

            void Pull(SceneJoint j, int slot, double side)
            {
                if (slot < 0 || Bodies[slot].IsStatic || Asleep(slot)) return;
                _strung[slot] += side * j.ReactionForce.Dot(j.WorldAnchor - Bodies[slot].Position);
            }

            void Limit(SceneJoint j, int slot)
            {
                if (slot < 0 || Bodies[slot].IsStatic || Asleep(slot) || !(_strung[slot] > 0) || _groupOf[slot] != null) return;
                if (!(Bodies[slot].LeansUntil > Time) && j.ReactionForce.LengthSquared > 0) return;
                var b = Bodies[slot];
                var inverse = b.InverseInertiaWorld();
                var arm = j.WorldAnchor - b.Position;
                double turns;
                if (j.Kind == JointKind.Hinge) turns = j.WorldAxis.Dot(inverse * j.WorldAxis);
                else
                {
                    if (arm.LengthSquared < 1e-14) return;
                    var u = arm.AnyPerpendicular().Normalized();
                    var v = arm.Normalized().Cross(u);
                    turns = Math.Max(u.Dot(inverse * u), v.Dot(inverse * v));
                }

                double limit = StrungTurn / Math.Sqrt(_strung[slot] * turns);
                if (!(limit < MaxSubstep * (StrungTurn / StrungMost))) return;
                if (double.IsPositiveInfinity(b.LoadLimit)) _thrown.Add(b);
                b.LoadLimit = Math.Min(b.LoadLimit, Math.Max(1e-5, limit));
            }
        }

        /// <summary>
        /// A run's first step, before any joint has told what it carries: at most the weight of all that is joined to it, pulling along the
        /// links' arms.
        /// </summary>
        private bool GuessPulls(bool known)
        {
            int count = Bodies.Count;
            if (_strung.Length < count) _strung = new double[2 * count];
            if (!known) Array.Clear(_strung, 0, count);
            if (_jointGroup.Length < count) (_jointGroup, _groupUnit, _hung) = (new int[2 * count], new int[2 * count], new bool[2 * count]);
            if (_groupMass.Length < count) _groupMass = new double[2 * count];
            for (int i = 0; i < count; i++)
            {
                _jointGroup[i] = i;
                _groupMass[i] = 0;
            }

            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || j.HardPoint || j.ChildSlot < 0 || j.ParentSlot < 0 || Bodies[j.ChildSlot].IsStatic || Bodies[j.ParentSlot].IsStatic) continue;
                int a = GroupOf(j.ChildSlot), b = GroupOf(j.ParentSlot);
                if (a != b) _jointGroup[Math.Max(a, b)] = Math.Min(a, b);
            }

            for (int i = 0; i < count; i++)
                if (!Bodies[i].IsStatic) _groupMass[GroupOf(i)] += Bodies[i].Mass;
            bool any = false;
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || j.HardPoint || j.ChildSlot < 0 || j.Kind != JointKind.Hinge && j.Kind != JointKind.Ball || j.ReactionForce.LengthSquared > 0) continue;
                Guess(j, j.ChildSlot);
                Guess(j, j.ParentSlot);
            }

            return any;

            void Guess(SceneJoint j, int slot)
            {
                if (slot < 0 || Bodies[slot].IsStatic || Asleep(slot)) return;
                double all = _groupMass[GroupOf(slot)];
                if (all < HeavyLoad * Bodies[slot].Mass) return;
                _strung[slot] += all * Gravity.Length * (j.WorldAnchor - Bodies[slot].Position).Length;
                any = true;
            }
        }

        private double[] _groupMass = Array.Empty<double>();   // by a set of joints' lowest body: what moves in it (kg)
        private int[] _groupBodies = Array.Empty<int>();   // and how many
        private bool[] _groupCoupled = Array.Empty<bool>();   // [bagli-zincir] by a set of joints' lowest body: a coupling turns some of it

        /// <summary>
        /// How long (s) a contact under what hangs from joints is solved with them after it last bore a heavy load (a load that swings lets
        /// go of it and comes back), and how long one that only touched.
        /// </summary>
        private const double HungFor = 5e-2, TouchedFor = 2e-3;

        /// <summary>
        /// The contacts that meet only now on a light body that a load <see cref="HeavyLoad"/> times its own hangs from: what they will carry
        /// is not known yet, and learnt pass by pass it took a chain's two 5 kg weights 12 ms, falling. They are solved with their
        /// joints from the first; one that turns out to carry little is a plain contact in the next substep.
        /// </summary>
        private bool MeetHung(double least)
        {
            bool found = false;
            for (int u = 0; u < _unitCount; u++)
            {
                if (_unitHeavy[u] || _unitLoad[u] > 0 || _unitGripped[u]) continue;
                double near = double.PositiveInfinity;
                bool bore = false;
                for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++)
                {
                    near = Math.Min(near, _contacts[q].Sep);
                    bore |= _contacts[q].Pn > 0;
                }

                if (bore || near > 1e-4 || ForceBetween(_contacts[_unitStart[u]].A, _contacts[_unitStart[u]].B) > 0) continue;
                for (int e = 0; e < 2; e++)
                {
                    int x = e == 0 ? _unitA[u] : _unitB[u];
                    if (!HangsHeavy(x)) continue;
                    _unitLoad[u] = least / _state[x].InvMass;
                    found = true;
                    for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++) _contacts[q].Borne = HeavyAfter + TouchedFor / HungFor;   // (known from now on)
                    break;
                }
            }

            return found;
        }

        /// <summary>Where one contact on a set of joined bodies carries a heavy load, so do all that press on them: left out, the others gave way and the one took it all.</summary>
        private void SpreadOverChains()
        {
            for (int i = 0; i < Bodies.Count; i++) _groupUnit[i] = -1;
            for (int turn = 0; turn < 2; turn++)
                for (int u = 0; u < _unitCount; u++)
                {
                    if (_unitHeavy[u] || _unitGripped[u] || turn == 0 && !(_unitLoad[u] > 0)) continue;   // (built in, for now)
                    for (int e = 0; e < 2; e++)
                    {
                        int x = e == 0 ? _unitA[u] : _unitB[u];
                        if (!Hung(x) || turn == 0 && !HangsHeavy(x)) continue;
                        int g = GroupOf(x);
                        if (turn == 0)
                        {
                            if (_groupUnit[g] < 0 || _unitLoad[_groupUnit[g]] < _unitLoad[u]) _groupUnit[g] = u;
                        }
                        else if (_groupUnit[g] >= 0 && !(_unitLoad[u] > 0)) _unitLoad[u] = _unitLoad[_groupUnit[g]];
                    }
                }
        }

        /// <summary>The heavy units on bodies one set of joints holds together are one stack.</summary>
        private void JoinChainedUnits()
        {
            if (_unitChained.Length < _unitCount) _unitChained = new bool[2 * _unitCount];
            Array.Clear(_unitChained, 0, _unitCount);
            for (int i = 0; i < Bodies.Count; i++)
            {
                _groupUnit[i] = -1;
                _groupHangs[i] = false;
            }

            for (int u = 0; u < _unitCount; u++)
            {
                if (!_unitHeavy[u]) continue;
                if (HangsHeavy(_unitA[u])) _groupHangs[GroupOf(_unitA[u])] = true;
                if (HangsHeavy(_unitB[u])) _groupHangs[GroupOf(_unitB[u])] = true;
            }

            for (int u = 0; u < _unitCount; u++)
            {
                if (!_unitHeavy[u]) continue;
                for (int e = 0; e < 2; e++)
                {
                    int x = e == 0 ? _unitA[u] : _unitB[u];
                    if (!Moves(x) || !_groupHangs[GroupOf(x)]) continue;
                    int g = GroupOf(x);
                    if (_groupUnit[g] < 0) _groupUnit[g] = u;
                    else Join(_groupUnit[g], u);
                }
            }
        }

        /// <summary>The bodies the heavy stacks push, for the joints on them to be found (a lone joint's rows are one system too under such a load).</summary>
        private void NoteUnderStacks()
        {
            if (_underStack.Length < Bodies.Count) _underStack = new bool[2 * Bodies.Count];
            Array.Clear(_underStack, 0, _underStack.Length);
            for (int k = 0; k < _stackCount; k++)
            {
                var st = _stackPool[k];
                if (!st.Hung) continue;
                for (int i = 0; i < st.BodyCount; i++) _underStack[st.Bodies[i]] = true;
            }
        }

        private bool UnderStack(int body) => _stackCount > 0 && body >= 0 && _underStack[body];

        /// <summary>Each heavy stack's chains and each chain's stacks (once the chains' bodies are known).</summary>
        private void NoteStackChains()
        {
            for (int k = 0; k < _jointChainCount; k++) _jointChains[k].Stacks.Clear();
            for (int s = 0; s < _stackCount; s++)
            {
                var st = _stackPool[s];
                if (!st.Hung) continue;
                double moves = 0;
                for (int i = 0; i < st.BodyCount; i++)
                {
                    int g = GroupOf(st.Bodies[i]);
                    bool first = true;
                    for (int q = 0; q < i && first; q++) first = GroupOf(st.Bodies[q]) != g;
                    if (first) moves += _groupMass[g];
                }

                for (int i = 0; i < st.BodyCount; i++)
                {
                    int k = _chainOfBody[st.Bodies[i]];
                    if (k < 0 || st.Chains.Contains(k)) continue;
                    st.Chains.Add(k);
                    st.Least = moves > 0 ? HeldFast / moves : 0;
                    _jointChains[k].Stacks.Add(s);
                    var ch = _jointChains[k];
                    for (int u = 0; u < ch.Count; u++)
                    {
                        UnitBodies(ch.Units[u], out int p, out int c);
                        if (p >= 0) Bodies[p].LeansUntil = Time + HungFor;
                        if (c >= 0) Bodies[c].LeansUntil = Time + HungFor;
                    }
                }
            }
        }

        private void PushOn(int chain, in Contact c, Vec3 p, Vec3 at)
        {
            if (Moves(c.SA) && _chainOfBody[c.SA] == chain)
            {
                _drivenV[c.SA] += p * _state[c.SA].InvMass;
                _drivenW[c.SA] += _state[c.SA].InvI * (c.RA + at).Cross(p);
            }

            if (c.B >= 0 && Moves(c.SB) && _chainOfBody[c.SB] == chain)
            {
                _drivenV[c.SB] -= p * _state[c.SB].InvMass;
                _drivenW[c.SB] -= _state[c.SB].InvI * (c.RB + at).Cross(p);
            }
        }

        /// <summary>
        /// Whether a chain under a heavy load is to be aimed again at the velocities a pass leaves: as long as each aim is nearer to the last
        /// than that was to the one before. Its arcs go with ω², and where they turn the links faster than the aim before did, the passes
        /// and a blow's many rounds drove each other: 100 kg landing on 3 g links turned them at 10⁶ rad/s in one substep.
        /// </summary>
        private bool Nearing(JointChain ch, double h)
        {
            if (ch.Settled) return false;
            double far = 0;
            for (int i = 0; i < ch.Count; i++)
                if (ch.Units[i] < 0 && !ch.Dropped[i]) far = Math.Max(far, Math.Abs(AimOf(ch, i, h) - ch.Aim[i]));

            ch.Settled = !(far < 0.5 * ch.Turned);
            ch.Turned = far;
            return !ch.Settled;
        }

        private void ClearDriven(JointChain ch)
        {
            for (int i = 0; i < ch.Count; i++)
            {
                UnitBodies(ch.Units[i], out int p, out int c);
                if (p >= 0) _drivenV[p] = _drivenW[p] = Vec3.Zero;
                if (c >= 0) _drivenV[c] = _drivenW[c] = Vec3.Zero;
            }
        }

        /// <summary>How fast a chain's unit opens with what its bodies were given.</summary>
        private double DrivenRate(JointChain ch, int i)
        {
            if (Lies(ch, i))
            {
                ref var q = ref ch.Jac[i];
                return (q.C >= 0 ? q.LC.Dot(_drivenV[q.C]) + q.AC.Dot(_drivenW[q.C]) : 0) + (q.P >= 0 ? q.LP.Dot(_drivenV[q.P]) + q.AP.Dot(_drivenW[q.P]) : 0);
            }

            UnitJacobian(ch.Units[i], out int p, out int c, out var lp, out var ap, out var lc, out var ac);
            double v = 0;
            if (c >= 0) v += lc.Dot(_drivenV[c]) + ac.Dot(_drivenW[c]);
            if (p >= 0) v += lp.Dot(_drivenV[p]) + ap.Dot(_drivenW[p]);
            return v;
        }

        /// <summary>Takes from a stack's system what the joints on its bodies give back: K − Yᵀ·Y with L·Y = C, L the chain's factor.</summary>
        private void ThroughChains(ContactStack st, double[] full, int stride, int rows)
        {
            foreach (int k in st.Chains)
            {
                var ch = _jointChains[k];
                int n = ch.Count, b = ch.Band, w = b + 1;
                if (n == 0) continue;
                if (_answerRows == null || _answerRows.Length < rows * n) _answerRows = new double[2 * rows * n];
                var y = _answerRows;
                for (int r = 0; r < rows; r++)
                {
                    var d = StackDirection(st, r, out int q);
                    ClearDriven(ch);
                    PushOn(k, in _contacts[st.Contacts[q]], d, r < st.N ? Vec3.Zero : _contacts[st.Contacts[q]].In);
                    for (int i = 0; i < n; i++)
                    {
                        double s = ch.Dropped[i] ? 0 : DrivenRate(ch, i);
                        int from = Math.Max(0, i - b), row = i * w + b - i;
                        y[r * n + i] = (s - BandRows.Dot(ref ch.Factor[row + from], ref y[r * n + from], i - from)) * ch.Factor[row + i];
                    }
                }

                for (int a = 0; a < rows; a++)
                    for (int c = 0; c <= a; c++)
                    {
                        double s = 0;
                        for (int i = 0; i < n; i++) s += y[a * n + i] * y[c * n + i];
                        full[a * stride + c] -= s;
                        if (a != c) full[c * stride + a] -= s;
                    }
            }
        }

        /// <summary>Hands a solve's change of a stack's impulses (<c>Next</c> less <c>Acc</c>) on through the joints: their rows move as they did before it.</summary>
        private void AnswerChains(ContactStack st, PatchWork work, int rows)
        {
            foreach (int k in st.Chains)
            {
                var ch = _jointChains[k];
                int n = ch.Count;
                if (n == 0) continue;
                ClearDriven(ch);
                for (int r = 0; r < rows; r++)
                {
                    double change = work.Next[r] - work.Acc[r];
                    if (change == 0) continue;
                    var d = StackDirection(st, r, out int q);
                    PushOn(k, in _contacts[st.Contacts[q]], d * change, r < st.N ? Vec3.Zero : _contacts[st.Contacts[q]].In);
                }

                HoldDriven(ch);
            }
        }

        /// <summary>Holds what its bodies were given (<c>_drivenV</c>, <c>_drivenW</c>) with a chain's joints: their rows move as they did before.</summary>
        private void HoldDriven(JointChain ch)
        {
            int n = ch.Count;
            for (int i = 0; i < n; i++) ch.R[i] = ch.Dropped[i] ? 0 : DrivenRate(ch, i);
            Substitute(ch, ch.R, ch.X);
            for (int i = 0; i < n; i++)
            {
                if (!ch.Dropped[i] && ch.X[i] != 0) PushUnit(ch, i, -ch.X[i], true);
            }
        }

        /// <summary>
        /// A point pressed in is pushed out, and the joints turn that into a slide at its neighbours: friction that held them still besides
        /// asked the links to do two things at once, and got hundreds of times the load. They may slide as the push alone slides them.
        /// </summary>
        private void LetPushedOut(ContactStack st, PatchWork w, int rows)
        {
            int n = st.N, s = w.S, m = 0;
            bool any = false;
            for (int q = 0; q < n; q++)
            {
                if (st.Open[q]) continue;
                w.Map[m] = q;
                w.B[m] = -st.Target[q];
                any |= st.Target[q] != 0;
                m++;
            }

            if (!any) return;
            if (st.Chains.Count == 0)
                for (int r = n; r < rows; r++)   // [sikisan-yigin] and what holds by friction is not to slip for it
                {
                    int q = (r - n) / 2;
                    if (st.Open[q] || st.Slides[q] || !(_contacts[st.Contacts[q]].Mu > 0)) continue;
                    w.Map[m] = r;
                    w.B[m++] = 0;
                }

            if (st.Large is { } large)
            {
                if (large.Solve(w, m)) large.LetGo(w, m);
                return;
            }

            var set = RowsOf(st, w, m, rows > n);
            if (!set.Ok || !LeastSolve(set.K, set.Factor, m, w.B, w.X, w.Eig)) return;
            for (int a = 0; a < m; a++) w.Rhs[w.Map[a]] += BandRows.Dot(ref set.K[a * m], ref w.X[0], m) - w.B[a];
            if (st.Chains.Count == 0) return;
            for (int r = n; r < rows; r++)
                for (int a = 0; a < m; a++) w.Rhs[r] += w.Full[r * s + w.Map[a]] * w.X[a];
        }

        /// <summary>Most sweeps over a chained stack, and the change (m/s) at which it has settled.</summary>
        private const int MostSweeps = 400;

        private const double SweptNear = 1e-7;

        /// <summary>
        /// A chained stack whose sticking and sliding points do not settle together: point after point over the whole system, each pushed
        /// as its gap asks and its friction kept in its cone, sped up as a conjugate gradient is (as a blow's rounds are,
        /// Mechanics/PhysicsScene.Restitution.cs). From what the points bore before, so a sweep cut short has only come nearer.
        /// </summary>
        private bool SweepCones(ContactStack st, PatchWork w)
        {
            int n = st.N, s = w.S, rows = 3 * n;
            var x = w.Next;
            var last = w.X;
            var along = w.Eig;
            var large = st.Large;
            for (int q = 0; q < n; q++)
            {
                double most = MostRub(st, w.Acc, q), t1 = w.Acc[n + 2 * q], t2 = w.Acc[n + 2 * q + 1], t = Math.Sqrt(t1 * t1 + t2 * t2), keep = t > most ? most / t : 1;
                (x[q], x[n + 2 * q], x[n + 2 * q + 1]) = (Math.Max(0, w.Acc[q]), t1 * keep, t2 * keep);
            }

            double before = 0;
            for (int r = 0; r < rows; r++) (along[r], w.Step[r]) = (0, x[r] - w.Acc[r]);   // (Step goes with x)
            large?.Carry(w.Step, rows);
            for (int sweep = 0; sweep < MostSweeps; sweep++)
            {
                double change = 0, size = 0;
                for (int r = 0; r < rows; r++) last[r] = x[r];
                for (int q = 0; q < n; q++)
                {
                    int a = n + 2 * q, b = a + 1;
                    double k = large?.Between(q, q) ?? w.Full[q * s + q];
                    if (!(k > st.Least)) continue;
                    double next = Math.Max(0, x[q] + Left(q) / k);
                    change = Math.Max(change, Math.Abs(next - x[q]) * k);
                    x[q] = next;
                    Step(q, next - w.Acc[q]);
                    double r1 = Left(a), r2 = Left(b), k11 = large?.Between(a, a) ?? w.Full[a * s + a], k12 = large?.Between(a, b) ?? w.Full[a * s + b], k22 = large?.Between(b, b) ?? w.Full[b * s + b];
                    if (!(Math.Max(k11, k22) > st.Least)) continue;
                    double soft = 1e-9 * (k11 + k22) + st.Least;
                    var (t1, t2) = RubOne(k11 + soft, k12, k22 + soft, x[a], x[b], r1, r2, MostRub(st, x, q));
                    change = Math.Max(change, Math.Max(Math.Abs(t1 - x[a]) * k11, Math.Abs(t2 - x[b]) * k22));
                    (x[a], x[b]) = (t1, t2);
                    Step(a, t1 - w.Acc[a]);
                    Step(b, t2 - w.Acc[b]);
                }

                if (!double.IsFinite(change)) return false;
                if (change < SweptNear) break;
                for (int r = 0; r < rows; r++) size += (x[r] - last[r]) * (x[r] - last[r]);
                double on = sweep > 0 && size < before ? size / before : 0;
                before = size;
                for (int r = 0; r < rows; r++)
                {
                    double step = x[r] - last[r];
                    x[r] += on * along[r];
                    along[r] = on * along[r] + step;
                }

                if (on == 0) continue;
                for (int q = 0; q < n; q++)   // (followed further, yet never pulling nor out of its cone)
                {
                    int a = n + 2 * q, b = a + 1;
                    x[q] = Math.Max(0, x[q]);
                    double most = MostRub(st, x, q), t = Math.Sqrt(x[a] * x[a] + x[b] * x[b]);
                    if (t > most) (x[a], x[b]) = (x[a] * most / t, x[b] * most / t);
                }

                for (int r = 0; r < rows; r++) w.Step[r] = x[r] - w.Acc[r];
                large?.Carry(w.Step, rows);
            }

            for (int q = 0; q < n; q++) st.Slides[q] = false;
            return true;

            double Left(int r) => w.Rhs[r] - Along(st, w, r, rows);

            void Step(int r, double to)
            {
                large?.Push(r, to - w.Step[r]);
                w.Step[r] = to;
            }
        }

        /// <summary>
        /// [koni-yon] One point's friction of at most <paramref name="most"/>, all else held: what stops it, and where that is past its cone, the
        /// one on the cone's edge straight against the slip it leaves, (K + s·1)·t = K·x + r with s ≥ 0. The push that stops it, cut to the
        /// cone's length, points elsewhere where the point gives more one way than another: a loaded plate was braked 17° aside and slid 4 % too far.
        /// </summary>
        private static (double T1, double T2) RubOne(double k11, double k12, double k22, double x1, double x2, double r1, double r2, double most)
        {
            if (!(most > 0)) return (0, 0);
            double c1 = k11 * x1 + k12 * x2 + r1, c2 = k12 * x1 + k22 * x2 + r2, s = 0, t1 = x1, t2 = x2;
            for (int round = 0; round < 30; round++)
            {
                double a = k11 + s, b = k22 + s, det = a * b - k12 * k12;
                if (!(det > 0)) return (x1, x2);
                (t1, t2) = ((b * c1 - k12 * c2) / det, (a * c2 - k12 * c1) / det);
                double t = Math.Sqrt(t1 * t1 + t2 * t2);
                if (t <= most * (1 + 1e-12)) break;
                // Newton on 1/|t(s)| = 1/most, nearly straight in s: from below it never goes past
                double slope = (b * t1 * t1 - 2 * k12 * t1 * t2 + a * t2 * t2) / det / t;
                s += (t / most - 1) * t / slope;
            }

            double l = Math.Sqrt(t1 * t1 + t2 * t2);
            return l > most ? (t1 * most / l, t2 * most / l) : (t1, t2);
        }

        /// <summary>Whether a chained stack's change moves none of its points more than ten times what its rows ask and a few centimetres a second.</summary>
        private static bool ChainHolds(ContactStack st, PatchWork w, int rows)
        {
            double asked = 0;
            for (int r = 0; r < rows; r++) (asked, w.Step[r]) = (Math.Max(asked, Math.Abs(w.Rhs[r])), w.Next[r] - w.Acc[r]);
            st.Large?.Carry(w.Step, rows);
            for (int r = 0; r < rows; r++)
            {
                double v = Along(st, w, r, rows);
                if (!(Math.Abs(v) <= 10 * asked + 0.1)) return false;
            }

            return true;
        }
    }
}
