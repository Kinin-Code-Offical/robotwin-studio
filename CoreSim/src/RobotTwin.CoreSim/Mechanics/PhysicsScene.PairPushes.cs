using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [cift-itis] Two bodies pushing each other at a distance (two magnets, a magnet and steel, a coil and a magnet) by a force
    /// worked out once a step from where they are. Held the same through the step's substeps, it does two things no pair of
    /// bodies does: the force's arm grows old as they fly at each other, and the pair turns itself; and a stiff pull feeds
    /// its own swing (at an angular frequency ω every step h grows it by about ω²h²/8: two magnets sticking together on a floor
    /// worked each other loose and flew off).
    /// <para>
    /// The step's whole push is given at its start instead: the arm is the one the force was worked out with, and a push
    /// followed by the way it gives is the symplectic step, which swings and does not grow (while ωh &lt; 2, which the callers
    /// see to by holding a push to what its gap or its turn leaves room for).
    /// </para>
    /// <para>
    /// A part held against a fixed one is not flying: its push stays spread through the step, so the contact carries it steadily.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private sealed class PairPush
        {
            public SceneBody Body = null!;
            public Vec3 Force, Torque, MoreForce, MoreTorque;
            public bool Given;
            public string Site = string.Empty;
        }

        private readonly List<PairPush> _pairPushes = new List<PairPush>();
        private readonly Dictionary<string, double> _pairWork = new Dictionary<string, double>();
        private double _pairStep;

        /// <summary>
        /// Pushes a body for this step with its whole impulse at the step's start: the force (N) and torque (N·m, about its
        /// centre) are added as usual, and the substeps share them out so. Both bodies of a pair are pushed this way.
        /// <paramref name="site"/> is the place in the energy ledger its work belongs to; <paramref name="touching"/>: spread
        /// evenly, against the contact that holds them.
        /// </summary>
        public void PushAtOnce(SceneBody body, Vec3 force, Vec3 torque, string site, bool touching = false)
        {
            if (body.IsStatic) return;
            body.AddForce(force);
            body.AddTorque(torque);
            if (!touching) _pairPushes.Add(new PairPush { Body = body, Force = force, Torque = torque, Site = site });
        }

        /// <summary>The work (J) of the pushes' place in the step, over what their force would have done spread through it, since last taken, by its site in the ledger.</summary>
        internal double TakePairWork(string site) => _pairWork.Remove(site, out double work) ? work : 0;

        /// <summary>After the positions: what each push's extra did over the way its body went in the substep.</summary>
        private void MeterPairPushes()
        {
            foreach (var p in _pairPushes)
            {
                if (p.MoreForce.LengthSquared == 0 && p.MoreTorque.LengthSquared == 0) continue;
                double work = p.MoreForce.Dot(_mTravel[p.Body.Slot]) + p.MoreTorque.Dot(_mTurn[p.Body.Slot]);
                _pairWork[p.Site] = (_pairWork.TryGetValue(p.Site, out double was) ? was : 0) + work;
                p.MoreForce = p.MoreTorque = Vec3.Zero;
            }
        }

        private void SharePairPushes(double h)
        {
            foreach (var p in _pairPushes)
            {
                int slot = p.Body.Slot;
                if (slot < 0 || p.Body.IsStatic || Asleep(slot)) continue;
                double more = p.Given ? -1 : _pairStep / h - 1;   // all of it now, nothing after
                p.Given = true;
                if (more == 0) continue;
                Vec3 f = p.Force * more, t = p.Torque * more;
                p.Body.Force += f;
                p.Body.Torque += t;
                p.MoreForce = f;
                p.MoreTorque = t;
                Impulse(MomentumSource.Outside, p.Body.Position, f * h, t * h);
            }
        }
    }
}
