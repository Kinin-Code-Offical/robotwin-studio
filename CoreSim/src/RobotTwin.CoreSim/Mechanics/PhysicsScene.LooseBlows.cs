using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sikisan-enerji] A blow on parts that nothing joins, one of them light and between two others. A 110 g wheel came down on a 22 g one that lay on the floor at 0.14 m/s and went up at 0.36.
    /// <para>
    /// What pushed them apart in the blow was given again as the next substep began, as the load a contact carries is, and the passes took back only part of it: the light one passes a push on
    /// to its other side, a little of it at a time. A blow is no load: they start from what was carried before it, and what has been carried for a while since.
    /// </para>
    /// <para>
    /// And the passes ended with the blow still going on: 155 g over 10 g went 2 mm into it, over nine milliseconds, and was thrown out of it again. Where a point still closes after them, or
    /// pushes what already parts, the island is solved to its end, as one that joints hold is (<see cref="Settle"/>).
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>How much of a blow's speed may be left at a point as its passes end.</summary>
        private const double BlowLeft = 0.05;

        /// <summary>The islands without a joint that may be struck in this substep, and by contact what it pushed as it began, and the speed of the blow on its island (0: none).</summary>
        private readonly List<int> _loose = new List<int>();
        private double[] _laid = new double[64], _struckAt = new double[64];

        /// <summary>Whether nothing but its contacts holds an island.</summary>
        private bool Loose(int k)
        {
            var (gf, gt, _) = IslandRange(k, _couplingCount, _islCouplingStart, _islCouplingIndex);
            return gf == gt && !JointsHold(k) && !Roped(k);
        }

        private bool MayBeStruck(int k, double h)
        {
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            for (int t = cf; t < ct; t++)
            {
                ref var c = ref _contacts[ci == null ? t : ci[t]];
                if (c.Vn0 < -SpringGives && c.Sep < 1e-5 - 2 * c.Vn0 * h) return true;
            }

            return false;
        }

        private void NoteLoose(int n, int k)
        {
            if (_loose.Count == 0)
            {
                Grow(ref _struckAt, _contactCount);
                Array.Clear(_struckAt, 0, _contactCount);
                Grow(ref _laid, _contactCount);
            }

            _loose.Add(n);
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            for (int t = cf; t < ct; t++)
            {
                int i = ci == null ? t : ci[t];
                _laid[i] = _contacts[i].Pn;
            }
        }

        /// <summary>The struck ones of them that the passes have left unfinished, solved to the end.</summary>
        private void SettleLoose(BlowPass pass)
        {
            var p = _pass;
            bool moving = pass == BlowPass.Moving;
            foreach (int n in _loose)
            {
                int k = _islandCount < 2 ? -1 : n;
                double met = Struck(k);
                if (!(met > 0)) continue;
                double most = Math.Max(BlowLeft * met, SpringGives);
                var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
                bool done = true;
                for (int t = cf; t < ct && done; t++)
                {
                    ref var c = ref _contacts[ci == null ? t : ci[t]];
                    if (c.Ahead || c.MaxPn == 0) continue;
                    double vn = RelativeVelocity(c).Dot(c.N), far = Math.Max(0, c.Sep / p.H);
                    double lets = far + (moving ? LetsIn(in c, p.CBias, p.CImp / p.CMass) : 0);
                    double parts = moving ? Math.Max(0, Math.Min(MaxPushout, -p.CBias * c.Sep)) : 0;
                    done = vn > -lets - most && !(c.Pn > c.MassN * most && vn > parts + most);
                }

                if (!done) Settle(k, pass, met);
            }
        }

        /// <summary>The fastest blow (m/s) in an island, 0 none.</summary>
        private double Struck(int k)
        {
            double met = 0;
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            for (int t = cf; t < ct; t++)
            {
                ref var c = ref _contacts[ci == null ? t : ci[t]];
                if (c.Vn0 < -SpringGives && c.Pn > 0 && !c.Ahead) met = Math.Max(met, -c.Vn0);
            }

            return met;
        }

        /// <summary>The substep over: what the contacts of its struck islands push more than they did as it began may be no load, and the speed of the blow.</summary>
        private void NoteStruck()
        {
            foreach (int n in _loose)
            {
                int k = _islandCount < 2 ? -1 : n;
                double met = Struck(k);
                var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
                for (int t = cf; t < ct; t++) _struckAt[ci == null ? t : ci[t]] = met;
            }
        }

        private (double Push, double At) StruckBy(int i) =>
            _loose.Count > 0 && _struckAt[i] > 0 && _contacts[i].Pn > _laid[i] ? (_contacts[i].Pn - _laid[i], _struckAt[i]) : (0, 0);

        /// <summary>
        /// Of a push that came with a blow an island's contacts keep, before anything is solved, as much as their parts still close: what has been stopped is over, and what is pressed on them
        /// all the time closes as fast in every substep (at 20 g each has a blow's speed). And what they have carried for a while they keep.
        /// </summary>
        private void ForgetBlow(int k)
        {
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            double now = -1;
            for (int t = cf; t < ct; t++)
            {
                ref var c = ref _contacts[ci == null ? t : ci[t]];
                if (!(c.Struck > 0)) continue;
                if (now < 0)
                {
                    now = 0;
                    for (int q = cf; q < ct; q++) now = Math.Max(now, -_contacts[ci == null ? q : ci[q]].Vn0);
                }

                double from = Math.Max(c.Pn - c.Struck * (1 - Math.Min(1, now / c.StruckAt)), c.Carried), share = from / c.Pn;
                if (!(share < 1)) continue;
                c.Pn = from;
                c.Pt1 *= share;
                c.Pt2 *= share;
                c.Pr1 *= share;
                c.Pr2 *= share;
                c.Ps *= share;
            }
        }
    }
}
