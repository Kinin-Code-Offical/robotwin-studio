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
            public Vec3 Point, Normal, Impulse, Couple;
            public double Weight, Along, Across, Slip, Depth;
        }

        private Dictionary<long, StepContact>? _stepContacts;

        /// <summary>Whether the contacts of every substep are kept for <see cref="CopyStepContacts"/> (off: nothing is kept or spent).</summary>
        public bool KeepStepContacts
        {
            get => _stepContacts != null;
            set
            {
                if (value) _stepContacts ??= new Dictionary<long, StepContact>();
                else _stepContacts = null;
                if (!value) HasStepContacts = false;
            }
        }

        /// <summary>[ai-katman] Whether the last step's contacts were kept: <see cref="KeepStepContacts"/> was on for it.</summary>
        public bool HasStepContacts { get; private set; }

        private void AddStepContacts()
        {
            HasStepContacts = true;
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.Film > 0 && c.A >= 0 && c.A < Bodies.Count)
                {
                    // [f-sikisma-filmi] a wet patch's film holds or pushes besides its contacts
                    ref var f = ref _films[c.Film - 1];
                    double fw = Math.Abs(f.P);
                    if (fw > 0)
                    {
                        long key = ~c.Key;
                        if (!_stepContacts!.TryGetValue(key, out var fs)) _stepContacts[key] = fs = new StepContact { A = c.A, B = c.B };
                        fs.Point += (_state[f.SA].X + f.RA) * fw;
                        fs.Normal += f.N * fw;
                        fs.Impulse += f.N * f.P;
                        fs.Couple += f.T1 * f.Pt1 + f.T2 * f.Pt2;
                        fs.Weight += fw;
                        fs.Along += f.P;
                    }
                }

                var p = c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2;
                double w = p.Length;
                if (w == 0 || c.A < 0 || c.A >= Bodies.Count) continue;
                if (!_stepContacts!.TryGetValue(c.Key, out var s)) _stepContacts[c.Key] = s = new StepContact { A = c.A, B = c.B };
                var at = _state[c.SA].X + c.RA;
                if (c.SB >= 0 && _state[c.SA].InvMass > 0 && _state[c.SB].InvMass > 0) at += _state[c.SA].DX;
                s.Point += at * w;
                s.Normal += c.N * w;
                s.Impulse += p;
                s.Couple += c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps + FrictionCouple(in c);
                s.Weight += w;
                s.Along += c.Pn;
                s.Across += Math.Sqrt(c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2);
                s.Slip += (c.Dv0 - c.N * c.Dv0.Dot(c.N)).Length * w;
                s.Depth = Math.Max(s.Depth, -c.Sep);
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
                    s.Along / _pairStep, s.Across / _pairStep, s.Slip / s.Weight, Math.Max(0, s.Depth), s.Couple / _pairStep));
            }
        }
    }
}
