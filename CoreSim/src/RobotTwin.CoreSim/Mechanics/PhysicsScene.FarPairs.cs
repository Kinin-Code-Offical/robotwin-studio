using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [temas-payi] What two bodies that go together do to each other is what they do standing (Galileo). A contact was looked for as far ahead as each of the two goes in a substep, not as they
    /// go against each other: two parts on a cart at 12 m/s met from 2 cm, by corners that had nothing to do with where they touch, and what lay beside a part that far counted as about it: it
    /// bounced a substep early. They are met from as far as they go against each other. Only one of them may be stopped in this very substep (it hits a wall) and the other go on into it:
    /// where the solve leaves two of them so, the substep is solved again with those two looked for as far as each goes. That holds them on their way, and takes no speed of theirs: they meet in
    /// the next one, at the speed they have, and bounce from it (held to what closes the gap they lost a tenth of a train of blocks' energy at a wall).
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private const int MostFarLooks = 4;

        private readonly HashSet<long> _farMet = new HashSet<long>();
        private readonly List<(int A, int B)> _farPairs = new List<(int A, int B)>();
        private Vec3[] _farV = Array.Empty<Vec3>(), _farW = Array.Empty<Vec3>();
        private readonly List<int> _farSpun = new List<int>();   // who is held on its way in this substep
        private double[] _farEnergy = Array.Empty<double>();   // and its turning's energy without that; then how much more it has
        private int _farLooks;
        private (Vec3 Linear, Vec3 Angular) _farGround;   // what the ground had given by then

        /// <summary>[temas-payi] How many times a substep was solved again for two that went together until one was stopped.</summary>
        internal long FarMeetings { get; private set; }

        private bool GoTogether(int a, int b, double h)
        {
            double both = _state[a].V.Length + _state[b].V.Length;
            return both * h > 1e-3 && both > 1.05 * (_state[a].V - _state[b].V).Length;
        }

        private void LookFar(int a, int b, double h)
        {
            var nw = Narrow;
            if (!_farMet.Contains(PairKey(a, b)))
            {
                nw.Far.Add((a, b));
                return;
            }

            int first = nw.Count;
            nw.Ahead = true;
            CollidePieces(a, b, h);
            nw.Ahead = false;
            for (int i = first; i < nw.Count; i++) OnlyHolds(ref nw.Contacts[i]);
        }

        /// <summary>A contact of two that have not met: it holds them on their way, and nothing rubs.</summary>
        private static void OnlyHolds(ref Contact c)
        {
            c.Far = true;
            c.Rolling = false;
            c.Mu = c.RollR = c.SpinR = c.Pt1 = c.Pt2 = c.Pr1 = c.Pr2 = c.Ps = 0;
        }

        /// <summary>
        /// [kiymik-kose] After the solve: how those that are held turn without what holds them, and with how much energy. Held by a corner a splinter turns another way for a substep, and with the same
        /// angular momentum as before, lying otherwise, it had up to a tenth more energy.
        /// </summary>
        private void NoteFarSpins(int count)
        {
            _farSpun.Clear();
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (!c.Far || !(c.Pn > 0)) continue;
                Without(c.SA, c.RA, -c.Pn, c.N);
                if (c.SB >= 0) Without(c.SB, c.RB, c.Pn, c.N);
            }

            if (_farSpun.Count == 0) return;
            Grow(ref _farEnergy, count);
            foreach (int s in _farSpun) _farEnergy[s] = 0.5 * _farW[s].Dot(InertiaOf(s) * _farW[s]);

            void Without(int s, Vec3 arm, double push, Vec3 n)
            {
                if (_state[s].InvMass == 0) return;
                if (!_farSpun.Contains(s))
                {
                    _farSpun.Add(s);
                    Grow(ref _farW, count);
                    _farW[s] = _state[s].W - OwnTurn(s);
                }

                _farW[s] += _state[s].InvI * arm.Cross(n * push);
            }
        }

        /// <summary>The pairs the narrow phase left for later, and what all moves at before the solve, should it have to come again.</summary>
        private void KeepFar(int count)
        {
            _farPairs.Clear();
            _farPairs.AddRange(_narrowMain.Far);
            _narrowMain.Far.Clear();
            foreach (var run in _narrowRuns)
            {
                _farPairs.AddRange(run.Far);
                run.Far.Clear();
            }

            if (_farMet.Count == 0 && _mayMeet.Count == 0) _farLooks = 0;
            if (_farPairs.Count == 0 && _passers.Count == 0) return;
            Grow(ref _farV, count);
            Grow(ref _farW, count);
            for (int i = 0; i < count; i++) (_farV[i], _farW[i]) = (_state[i].V, _state[i].W);
            FoldGround();
            _farGround = (_momLinear[(int)MomentumSource.Ground], _momAngular[(int)MomentumSource.Ground]);
        }

        /// <summary>The positions are solved: what kept those two from going into each other is taken back from their speeds.</summary>
        private void LetFarGo()
        {
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (!c.Far) continue;
                c.Ahead = true;
                if (c.Pn == 0) continue;
                GiveImpulse(c.SA, c.SB, c.RA, c.RB, c.N * -c.Pn);
                c.Pn = 0;
            }

            if (_farSpun.Count == 0) return;
            foreach (int s in _farSpun) _farEnergy[s] = 0.5 * _state[s].W.Dot(InertiaOf(s) * _state[s].W) - _farEnergy[s];
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.Far) KeepToEnergy(ref c, ref _halves[i]);
            }
        }

        /// <summary>
        /// [kiymik-kose] What two that were held turn with now, more or less than they would have, is taken from them again or given back: a push along their contact, a little before they meet, and as
        /// even between them as any other. [darbe-defteri-3ms] It is booked with the contact's own; and the less counts as the more does: two blocks spinning at 1000 rad/s had lost up to a
        /// twenty-fifth of their energy before anything touched.
        /// </summary>
        private void KeepToEnergy(ref Contact c, ref Half gave)
        {
            double more = More(c.SA) + (c.SB >= 0 ? More(c.SB) : 0);
            if (!(Math.Abs(more) > 0)) return;
            double comes = -RelativeVelocity(c).Dot(c.N), gives = _state[c.SA].InvMass + Turned(c.SA, c.RA, c.N);
            if (c.SB >= 0) gives += _state[c.SB].InvMass + Turned(c.SB, c.RB, c.N);
            if (!(gives > 0)) return;
            double root = Math.Sqrt(Math.Max(0, comes * comes - 2 * gives * more)), push = (comes < 0 ? comes + root : comes - root) / gives;   // (the smaller of the two that do)
            GiveImpulse(c.SA, c.SB, c.RA, c.RB, c.N * push);
            gave.Kept = push;
            double left = more - push * (comes - 0.5 * gives * push);
            if (_state[c.SA].InvMass > 0) _farEnergy[c.SA] = left;
            if (c.SB >= 0 && _state[c.SB].InvMass > 0) _farEnergy[c.SB] = _state[c.SA].InvMass > 0 ? 0 : left;

            double More(int s) => _farSpun.Contains(s) ? _farEnergy[s] : 0;
            double Turned(int s, Vec3 arm, Vec3 n) => arm.Cross(n) is var turn ? turn.Dot(_state[s].InvI * turn) : 0;
        }

        /// <summary>After the solve: whether two that were left aside now go so against each other that they may meet in this substep. All is then as before the solve.</summary>
        private bool MeetFar(int count, double h)
        {
            if (_farPairs.Count == 0 && _passers.Count == 0 || _farLooks == MostFarLooks) return false;
            bool any = MayMeetAfterAll(h);   // [yandan-gecme] Mechanics/PhysicsScene.PassingBy.cs
            foreach (var (a, b) in _farPairs)
            {
                double clear = 0.002 + 1.5 * (_farV[a] - _farV[b]).Length * h;   // (nothing of theirs was as near as this)
                if ((Goes(a) - Goes(b)).Length * h > 0.9 * clear) any |= _farMet.Add(PairKey(a, b));
            }

            if (!any) return false;
            _farLooks++;
            FarMeetings++;
            for (int i = 0; i < count; i++) (_state[i].V, _state[i].W) = (_farV[i], _farW[i]);
            FoldGround();
            (_momLinear[(int)MomentumSource.Ground], _momAngular[(int)MomentumSource.Ground]) = _farGround;
            foreach (var o in Holds) o.Elapsed = Math.Max(0, o.Elapsed - h);
            return true;

            Vec3 Goes(int i)
            {
                ref var s = ref _state[SolverIndex(i)];
                return s.V + s.W.Cross(Bodies[i].Position - s.X);
            }
        }
    }
}
