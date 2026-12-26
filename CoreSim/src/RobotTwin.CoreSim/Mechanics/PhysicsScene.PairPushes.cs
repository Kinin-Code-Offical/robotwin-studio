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
    /// <para>
    /// [miknatis-carpisma] A strong pair close by (<see cref="PushBetween"/>) does not keep one force for the step at all: two
    /// neodymium magnets fly several millimetres in a millisecond just before they meet. Their force is worked out again in
    /// every substep from where they are then, and the substep is as short as the pair asks for (<see cref="PairField.Longest"/>).
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        internal sealed class PairPush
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

        /// <summary>[miknatis-carpisma] What two bodies push each other with now: the force on B (A takes it back) and the twist on each about its centre.</summary>
        internal readonly struct PairForce
        {
            public PairForce(Vec3 force, Vec3 twistA, Vec3 twistB)
            {
                Force = force;
                TwistA = twistA;
                TwistB = twistB;
            }

            public Vec3 Force { get; }
            public Vec3 TwistA { get; }
            public Vec3 TwistB { get; }
        }

        /// <summary>[miknatis-carpisma] Two bodies whose force on each other is worked out in every substep.</summary>
        internal abstract class PairField
        {
            public SceneBody A = null!, B = null!;

            /// <summary>The longest substep (s) the pair can take as it last was: shorter as it is stiffer and as it closes in.</summary>
            public double Longest = double.PositiveInfinity;

            /// <summary>The force where the two bodies are now, over a substep of <paramref name="h"/> seconds.</summary>
            public abstract PairForce At(double h);

            internal PairForce First;
            internal readonly PairPush OnA = new PairPush(), OnB = new PairPush();
        }

        private readonly List<PairField> _pairFields = new List<PairField>();

        /// <summary>
        /// [miknatis-carpisma] Two bodies push each other through this step by <paramref name="pair"/>'s force, worked out again
        /// in every substep; <paramref name="first"/>: the one as the step begins, which the bodies' outside forces count.
        /// </summary>
        internal void PushBetween(PairField pair, PairForce first, string site)
        {
            pair.First = first;
            pair.OnA.Body = pair.A;
            pair.OnB.Body = pair.B;
            pair.OnA.Site = pair.OnB.Site = site;
            if (!pair.A.IsStatic)
            {
                pair.A.AddForce(-first.Force);
                pair.A.AddTorque(first.TwistA);
                pair.A.PairLimit = Math.Min(pair.A.PairLimit, pair.Longest);
            }

            if (!pair.B.IsStatic)
            {
                pair.B.AddForce(first.Force);
                pair.B.AddTorque(first.TwistB);
                pair.B.PairLimit = Math.Min(pair.B.PairLimit, pair.Longest);
            }

            _pairFields.Add(pair);
        }

        private bool PairMoves(PairField f) => !f.A.IsStatic && !Asleep(f.A.Slot) || !f.B.IsStatic && !Asleep(f.B.Slot);

        /// <summary>[miknatis-carpisma] Each live pair's force as it is now, over what its first one gives.</summary>
        private void RenewPairFields(double h)
        {
            foreach (var f in _pairFields)
            {
                if (!PairMoves(f)) continue;
                var now = f.At(h);
                Give(f.OnA, f.First.Force - now.Force, now.TwistA - f.First.TwistA);
                Give(f.OnB, now.Force - f.First.Force, now.TwistB - f.First.TwistB);
            }

            void Give(PairPush p, Vec3 force, Vec3 twist)
            {
                if (p.Body.IsStatic || p.Body.Slot < 0 || Asleep(p.Body.Slot)) return;
                p.Body.Force += force;
                p.Body.Torque += twist;
                p.MoreForce = force;
                p.MoreTorque = twist;
                p.Body.PairMore = (p.Body.PairMore.Push + force * h, p.Body.PairMore.Twist + twist * h, p.Body.PairMore.Work, p.Site);
                Impulse(MomentumSource.Outside, p.Body.Position, force * h, twist * h);
                Given(p.Body, 5, p.Body.Position, force * h, twist * h);
            }
        }

        /// <summary>[miknatis-carpisma] The shortest substep (s) the live pairs of this pass ask for as they last were, and the parts a force throws.</summary>
        private double PairSubstep()
        {
            double least = double.PositiveInfinity;
            foreach (var f in _pairFields)
                if (f.Longest < least && PairMoves(f)) least = f.Longest;
            foreach (var b in _thrown)   // [agir-yuk]
                if (b.LoadLimit < least && !Asleep(b.Slot)) least = b.LoadLimit;
            return least;
        }

        private void EndPairPushes()
        {
            _pairPushes.Clear();
            foreach (var f in _pairFields)
            {
                f.A.PairLimit = f.B.PairLimit = double.PositiveInfinity;
                f.OnA.MoreForce = f.OnA.MoreTorque = f.OnB.MoreForce = f.OnB.MoreTorque = Vec3.Zero;
            }

            _pairFields.Clear();
        }

        /// <summary>Whether the scene's contacts may hold these two apart: not two parts joined to each other, nor two listed as never meeting.</summary>
        internal bool MayTouch(SceneBody a, SceneBody b)
        {
            foreach (var (x, y) in NoCollide)
                if (ReferenceEquals(x, a) && ReferenceEquals(y, b) || ReferenceEquals(x, b) && ReferenceEquals(y, a)) return false;
            foreach (var j in Joints)
                if (j.Enabled && !j.Broken && !j.CollideConnected && (ReferenceEquals(j.ChildBody, a) && ReferenceEquals(j.Through ?? j.ParentBody, b) || ReferenceEquals(j.ChildBody, b) && ReferenceEquals(j.Through ?? j.ParentBody, a))) return false;
            return true;
        }

        /// <summary>The work (J) of the pushes' place in the step, over what their force would have done spread through it, since last taken, by its site in the ledger.</summary>
        internal double TakePairWork(string site) => _pairWork.Remove(site, out double work) ? work : 0;

        private void BookPairWork(string site, double work) => _pairWork[site] = (_pairWork.TryGetValue(site, out double was) ? was : 0) + work;

        /// <summary>
        /// [kirik-zaman] A body whose step is taken back has had from the pairs, by the way it went, more than their first forces tell, and the other of the pair has it still: it comes again
        /// spread through the step, with what else pushed it, and what it did is out of the books.
        /// </summary>
        private (Vec3 Push, Vec3 Twist) TakeBackPairs(SceneBody b, bool mended)
        {
            var (push, twist, work, site) = b.PairMore;
            if (site == null) return default;
            if (work != 0) BookPairWork(site, -work);
            if (mended)
            {
                b.PairMore = default;   // [kirbac-geri] (its fields still stand, and push it again)
                return (push, twist);
            }

            b.StepFrom.Force += push / _pairStep;
            b.StepFrom.Moment += twist / _pairStep;
            b.PairMean = (b.PairMean.Force + push / _pairStep, b.PairMean.Moment + twist / _pairStep, site);
            b.PairMore = default;
            return default;
        }

        /// <summary>[kirik-zaman] The work of that, over the way the body went when the step came again.</summary>
        private void MeterPairMean(SceneBody b)
        {
            var (force, moment, site) = b.PairMean;
            if (site == null) return;
            double work = force.Dot(b.ForceTravel) + moment.Dot(b.ForceTurn);
            BookPairWork(site, work);
            b.PairMore = (Vec3.Zero, Vec3.Zero, work, site);
        }

        /// <summary>After the positions: what each push's extra did over the way its body went in the substep.</summary>
        private void MeterPairPushes()
        {
            foreach (var p in _pairPushes) Meter(p);
            foreach (var f in _pairFields)
            {
                Meter(f.OnA);
                Meter(f.OnB);
            }

            void Meter(PairPush p)
            {
                if (p.MoreForce.LengthSquared == 0 && p.MoreTorque.LengthSquared == 0) return;
                double work = p.MoreForce.Dot(_mTravel[p.Body.Slot]) + p.MoreTorque.Dot(_mTurn[p.Body.Slot]);
                BookPairWork(p.Site, work);
                (p.Body.PairMore.Work, p.Body.PairMore.Site) = (p.Body.PairMore.Work + work, p.Site);
                p.MoreForce = p.MoreTorque = Vec3.Zero;
            }
        }

        private void SharePairPushes(double h)
        {
            RenewPairFields(h);   // [miknatis-carpisma]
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
                Given(p.Body, 5, p.Body.Position, f * h, t * h);
            }
        }
    }
}
