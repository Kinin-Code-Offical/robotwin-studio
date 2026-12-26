using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yigin-ince-adim] How long what turns on joints keeps the fine substep it asked for. A mechanism's speed rises and falls in every turn, and a substep that went with it would take
    /// some energy out at each change, always the same way: it has to outlast the turn. How long a turn is nobody says: the speed at its fastest may be six times its mean. So a body keeps
    /// one for a turn at the speed it asked with, and what turns on joints alone, and so comes round again, twice as long each time the same need is back after it had let go, up to
    /// <see cref="TurnKeep"/>. It lets go to the longest that would have done since.
    /// <para>
    /// It had been kept for half a second at each halving, whatever had asked: in a heap of jointed parts falling into a box some link is at 300 rad/s for a millisecond now and then, where
    /// its chain touches itself, and the whole heap went at 31 µs all the time it fell together and for two seconds after, lying still. Not to keep it at all is no better: a heap whose
    /// substep changes in every step does not come to rest.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>The longest a substep is kept after it was last needed (s): several turns of a fast linkage.</summary>
        private const double TurnKeep = 0.5;

        /// <summary>
        /// A body needs a substep of <paramref name="limit"/> in what it is jointed into, which turns at <paramref name="turn"/> (rad/s); <paramref name="comesRound"/> when joints alone make
        /// it turn so: a loop that a contact closes, or a step whose arcs did not settle, may never be there again.
        /// </summary>
        private static void AskTurn(SceneBody b, double limit, double turn, bool comesRound)
        {
            if (limit > b.TurnLimit)
            {
                b.TurnNext = Math.Min(b.TurnNext, limit);
                return;
            }

            if (limit < b.TurnLimit)
            {
                b.TurnHold = Math.Min(TurnKeep, Math.Max(2 * Math.PI / turn, comesRound && limit >= b.TurnFinest ? 2 * b.TurnHold : b.TurnHold));
                b.TurnFinest = Math.Min(b.TurnFinest, limit);
                b.TurnLimit = limit;
            }

            b.TurnKept = b.TurnHold;
            b.TurnNext = double.PositiveInfinity;
        }

        private volatile bool _openTurns;   // some body's TurnTouching is set
        private readonly HashSet<int> _landed = new HashSet<int>();   // the chains a contact presses

        /// <summary>
        /// A chain in the open whose step did not settle: two weights that fly apart and snap the links between them straight. All it has comes back, so it goes the same way again, and what
        /// each change of its substep takes is missed (0.8 % of it over two hundred such pairs, against 0.03 %): it keeps it for the longest, until it touches something.
        /// </summary>
        private void StaysFine(SceneBody b, double turn)
        {
            b.TurnHold = b.TurnKept = TurnKeep;
            b.TurnTouching = 2 * Math.PI / Math.Max(1e-9, turn);
            _openTurns = true;
        }

        /// <summary>Whether any of these bodies is pressed by a contact.</summary>
        private bool Touched(HashSet<int> slots)
        {
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.Pn > 0 && (slots.Contains(c.SA) || slots.Contains(c.SB))) return true;
            }

            return false;
        }

        /// <summary>The chains are found and the contacts have what they had: what was in the open and touches something now keeps its substep no longer than the rest.</summary>
        private void LandTurns()
        {
            if (!_openTurns) return;
            _landed.Clear();
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (!(c.Pn > 0)) continue;
                if (c.SA >= 0 && Moves(c.SA)) _landed.Add(_chainOfBody[c.SA]);
                if (c.SB >= 0 && Moves(c.SB)) _landed.Add(_chainOfBody[c.SB]);
            }

            bool some = false;
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (!(b.TurnTouching > 0)) continue;
                if (SolverIndex(i) is not (>= 0 and var at) || _chainOfBody[at] < 0 || !_landed.Contains(_chainOfBody[at]))
                {
                    some = true;
                    continue;
                }

                b.TurnHold = Math.Min(b.TurnHold, b.TurnTouching);
                b.TurnKept = Math.Min(b.TurnKept, b.TurnTouching);
                b.TurnTouching = 0;
            }

            _openTurns = some;
        }

        /// <summary>A step begins: what was not needed for as long as it is kept is let go.</summary>
        private void LetTurnsGo(double dt)
        {
            if (_again != null) return;   // (a step lived again is no more time gone)
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (b.TurnHold == 0 || (b.TurnKept -= dt) > 0) continue;
                if (b.TurnLimit == double.PositiveInfinity)
                {
                    if (b.TurnKept < -TurnKeep) (b.TurnHold, b.TurnTouching, b.TurnFinest) = (0, 0, double.PositiveInfinity);
                    continue;
                }

                (b.TurnLimit, b.TurnNext) = (b.TurnNext, double.PositiveInfinity);
                b.TurnKept = b.TurnLimit == double.PositiveInfinity ? 0 : b.TurnHold;
            }
        }
    }
}
