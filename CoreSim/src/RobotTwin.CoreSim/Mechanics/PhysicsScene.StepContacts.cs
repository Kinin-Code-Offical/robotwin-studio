using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [adim-temas] Each contact's force over the whole step. <see cref="CopyContacts"/> gives the last substep's, which is what a
    /// resting contact carries all along; a blow lasts a substep or two, and the last one may have none of it, while the joints'
    /// reactions and the bodies' change of speed are the whole step's.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private sealed class StepContact
        {
            public int A, B;
            public Vec3 Point, Normal, Impulse, Couple, OnA, OnB;
            public double Weight, Along, Across, Slip, Depth, When, Closing, Passing;   // (Closing: how fast the two came together where they met; Passing: where a blow one of them had had went on to the other)
            public bool Fresh;
        }

        /// <summary>Two that come together slower than this (m/s) only come to rest on each other.</summary>
        internal const double Meets = 0.01;

        /// <summary>
        /// [darbe-devami] Whether a body met something in the substep before (<see cref="SceneBody.StruckUntil"/>). A blow lasts a substep or two: the first stops the glass splinter a steel
        /// block comes down with, the next the block on it, though the two had touched all along. Written down as no blow, that was five times the block's weight for the splinter to carry at rest.
        /// </summary>
        private bool WasStruck(int body)
        {
            if (body < 0) return false;
            var b = Bodies[body];
            return Math.Abs(Time - b.StruckUntil) < 1e-3 * _h || Math.Abs(Time - b.StruckBefore) < 1e-3 * _h;
        }

        private void Strike(SceneBody b)
        {
            double until = Time + _h;
            if (b.IsStatic || b.StruckUntil == until) return;
            (b.StruckBefore, b.StruckUntil) = (b.StruckUntil, until);
        }

        private Dictionary<long, StepContact>? _stepContacts;

        /// <summary>
        /// [itip-biten] The pairs of bodies that met in a substep and in the end pushed each other with nothing. What is built into another is moved out of it, and leaves with no more speed than it
        /// had: no load, but they went together, and one of the two was taken back to the step's start without the other. A loose part went 0.52 mm in a step where it went 0.25. And what only stood
        /// near was solved with the others the first time and on its own the second.
        /// </summary>
        private readonly HashSet<long> _stepBeside = new HashSet<long>();
        private double _stepFrom;

        /// <summary>[darbe-defteri] What each contact booked as heat in the step's substeps (J).</summary>
        private readonly List<(int A, int B, double Heat)> _stepHeats = new List<(int, int, double)>();

        /// <summary>
        /// [duran-isi] The part of it that went into one that stands still, by whom, and into which of its cells: only what moves is put back to what it was as the step began,
        /// and a plate a part broke on, or was let slide on again, was warmed once for every time the step was lived.
        /// </summary>
        private readonly List<(SceneBody Still, SceneBody By, double Heat, int Cell)> _stillHeats = new List<(SceneBody, SceneBody, double, int)>();

        /// <summary>Whether the contacts of every substep are kept for <see cref="CopyStepContacts"/> (off: nothing is kept or spent).</summary>
        public bool KeepStepContacts
        {
            get => _stepContactsAsked;
            set
            {
                _stepContactsAsked = value;
                if (value) _stepContacts ??= new Dictionary<long, StepContact>();
                else _stepContacts = null;
                if (!value) HasStepContacts = false;
            }
        }

        private bool _stepContactsAsked;   // [kirbac-geri] (a scene of jointed parts keeps them for itself too: Mechanics/PhysicsScene.LateArcs.cs)

        /// <summary>[ai-katman] Whether the last step's contacts were kept: <see cref="KeepStepContacts"/> was on for it.</summary>
        public bool HasStepContacts { get; private set; }

        /// <summary>[darbe-yuku] The time the last step's contacts, joint reactions and ropes are averaged over (s).</summary>
        internal double StepTime => _pairStep;

        /// <summary>[darbe-yuku] A place of this substep on a body as it is now: its arm on what carries it, moved and turned along with it.</summary>
        private Vec3 PlaceOn(int body, int solver, Vec3 arm)
        {
            ref var s = ref _state[solver];
            return OnBody(Bodies[body], s.X + s.DX + arm + s.DTheta.Cross(arm));
        }

        private static Vec3 OnBody(SceneBody b, Vec3 p) => b.Orientation.InverseRotate(p - b.Position);

        private void AddStepContacts()
        {
            HasStepContacts = _stepContactsAsked;
            double when = Math.Max(0, Math.Min(_pairStep, Time - _stepFrom));
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.Film > 0 && c.A >= 0 && c.A < Bodies.Count)
                {
                    // [f-sikisma-filmi] a wet patch's film holds or pushes besides its contacts
                    ref var f = ref _films[c.Film - 1];
                    var gave = FilmPush(in f);
                    double fw = gave.Length;
                    if (fw > 0)
                    {
                        long key = ~c.Key;
                        if (!_stepContacts!.TryGetValue(key, out var fs)) _stepContacts[key] = fs = new StepContact { A = c.A, B = c.B };
                        fs.Point += (_state[f.SA].X + f.RA) * fw;
                        fs.Normal += f.N * fw;
                        fs.Impulse += gave;
                        fs.Couple += FilmCouple(in f);
                        fs.Weight += fw;
                        fs.OnA += PlaceOn(c.A, f.SA, f.RA) * fw;
                        if (c.B >= 0) fs.OnB += OnBody(Bodies[c.B], _state[f.SA].X + f.RA) * fw;
                        fs.When += when * fw;
                        fs.Along += f.P;
                    }
                }

                if (ContactHeatShare != null && _halves[i].Heat != 0) _stepHeats.Add((c.A, c.B, _halves[i].Heat));   // [darbe-defteri]
                var p = c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2;
                double w = p.Length;
                if (w == 0 && c.B >= 0) _stepBeside.Add(PairKey(c.A, c.B));   // [itip-biten]
                if (w == 0 || c.A < 0 || c.A >= Bodies.Count) continue;
                // (the substep before's impulses: StoreAndReport has just put this one's in their place)
                bool fresh = !(_warmNext.TryGetValue(c.Key, out var was) && was.Pn > 0);
                if (!_stepContacts!.TryGetValue(c.Key, out var s)) _stepContacts[c.Key] = s = new StepContact { A = c.A, B = c.B, Fresh = fresh };
                var at = _state[c.SA].X + c.RA;
                if (c.SB >= 0 && _state[c.SA].InvMass > 0 && _state[c.SB].InvMass > 0) at += _state[c.SA].DX;
                s.Point += at * w;
                s.Normal += c.N * w;
                s.Impulse += p;
                s.Couple += c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps + FrictionCouple(in c);
                s.Weight += w;
                s.OnA += PlaceOn(c.A, c.SA, c.RA) * w;
                if (c.SB >= 0 && c.B >= 0) s.OnB += PlaceOn(c.B, c.SB, c.RB) * w;
                s.When += when * w;
                s.Along += c.Pn;
                s.Across += Math.Sqrt(c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2);
                s.Slip += (c.Dv0 - c.N * c.Dv0.Dot(c.N)).Length * w;
                s.Depth = Math.Max(s.Depth, -c.Sep);
                if (fresh && -c.Vn0 > Meets)
                {
                    Strike(Bodies[c.A]);
                    if (c.B >= 0) Strike(Bodies[c.B]);
                }

                if (s.Fresh || fresh) s.Closing = Math.Max(s.Closing, -c.Vn0);
                else if (WasStruck(c.A) || WasStruck(c.B)) s.Passing = Math.Max(s.Passing, -c.Vn0);
            }

            KeepWarm();   // [kirbac-geri] Mechanics/PhysicsScene.LateArcs.cs
        }

        /// <summary>[cam-kosesi] Where a body touches another as the step ends, whether anything presses there or not: its contacts no further apart than <paramref name="within"/> (m).</summary>
        internal void TouchedAt(SceneBody body, double within, List<(SceneBody? By, Vec3 At, Vec3 Normal)> into)
        {
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (!(c.Sep < within) || c.A < 0 || c.A >= Bodies.Count || c.B >= Bodies.Count) continue;
                bool first = ReferenceEquals(Bodies[c.A], body);
                if (!first && (c.B < 0 || !ReferenceEquals(Bodies[c.B], body))) continue;
                into.Add((first ? c.B >= 0 ? Bodies[c.B] : null : Bodies[c.A], body.ToWorld(first ? PlaceOn(c.A, c.SA, c.RA) : PlaceOn(c.B, c.SB, c.RB)), first ? c.N : -c.N));
            }
        }

        /// <summary>
        /// Appends every contact of the last step with its impulse over the step divided by its length (N), at the mean point of
        /// its substeps weighed by their impulses. <see cref="KeepStepContacts"/> has to have been on for the step.
        /// </summary>
        public void CopyStepContacts(List<ContactSample> into)
        {
            if (_stepContacts == null || !(_pairStep > 0)) return;
            foreach (var s in _stepContacts.Values)
            {
                if (s.A >= Bodies.Count || s.B >= Bodies.Count) continue;
                into.Add(new ContactSample(Bodies[s.A], s.B >= 0 ? Bodies[s.B] : null, s.Point / s.Weight, s.Normal.Normalized(), s.Impulse / _pairStep,
                    s.Along / _pairStep, s.Across / _pairStep, s.Slip / s.Weight, Math.Max(0, s.Depth), s.Couple / _pairStep,
                    s.OnA / s.Weight, s.B >= 0 ? s.OnB / s.Weight : (Vec3?)null, s.When / s.Weight, Math.Max(s.Closing, s.Passing), s.Passing > s.Closing));
            }
        }
    }
}
