using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[analysis] One contact of the last physics substep: where, between whom, and the force on <see cref="A"/>.</summary>
    public readonly struct ContactSample
    {
        public ContactSample(SceneBody a, SceneBody? b, Vec3 point, Vec3 normal, Vec3 forceOnA, double normalForce = double.NaN, double frictionForce = double.NaN,
            double slipSpeed = double.NaN, double penetration = double.NaN, Vec3 coupleOnA = default, Vec3? onA = null, Vec3? onB = null, double when = double.NaN, double met = 0, bool passedOn = false)
        {
            A = a;
            B = b;
            Point = point;
            Normal = normal;
            ForceOnA = forceOnA;
            NormalForce = normalForce;
            FrictionForce = frictionForce;
            SlipSpeed = slipSpeed;
            Penetration = penetration;
            CoupleOnA = coupleOnA;
            OnA = onA;
            OnB = onB;
            When = when;
            Met = met;
            PassedOn = passedOn;
        }

        /// <summary>[h-temas-kuvvet] The force along the normal (N), the friction across it (N), how fast the surfaces slide past (m/s) and how far they overlap (m).</summary>
        public double NormalForce { get; }

        /// <summary>[yuz-surtunme] The couple about the normal on <see cref="A"/> that the friction over the face and a round body's patch give besides <see cref="ForceOnA"/> at <see cref="Point"/>, and its rolling resistance (N·m).</summary>
        public Vec3 CoupleOnA { get; }

        public double FrictionForce { get; }

        /// <summary>The friction on <see cref="A"/> as a vector (N, world frame): a body's contacts' frictions add up as vectors.</summary>
        public Vec3 Friction => ForceOnA - Normal * NormalForce;

        public double SlipSpeed { get; }

        public double Penetration { get; }

        public SceneBody A { get; }

        /// <summary>The other body, or null for the ground.</summary>
        public SceneBody? B { get; }

        /// <summary>World contact point (m).</summary>
        public Vec3 Point { get; }

        /// <summary>
        /// [darbe-yuku] Where on each body it was (its own frame, m), and when in the step (s from its start, the mean weighed by the
        /// impulses): a body struck early in a step is elsewhere at its end, and <see cref="Point"/> is no longer on it. Null and NaN
        /// where they were not kept.
        /// </summary>
        public Vec3? OnA { get; }

        public Vec3? OnB { get; }

        public double When { get; }

        /// <summary>[darbe-yuku] How fast the two came together where they met in this step, or where a blow one of them had just had went on to the other (m/s); 0 where they touched already.</summary>
        public double Met { get; }

        /// <summary>[darbe-devami] Whether <see cref="Met"/> is of a blow passed on: the energy it brings came in where the one of them was struck.</summary>
        internal bool PassedOn { get; }

        public Vec3 Normal { get; }

        /// <summary>Contact force on A (normal + friction, N, world frame); B feels the opposite.</summary>
        public Vec3 ForceOnA { get; }
    }

    /// <summary>
    /// [analysis] Read-only access to the contact set for the offline analysis recorder (structural
    /// loads per part). Forces are the last substep's impulses divided by its length.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>[cizge-eksik] The last substep's contacts of bodies moved from outside since: no longer there.</summary>
        internal void ForgetContacts(IReadOnlyCollection<SceneBody> moved)
        {
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                foreach (var b in moved)
                    if (c.A >= 0 && c.A < Bodies.Count && ReferenceEquals(Bodies[c.A], b) || c.B >= 0 && c.B < Bodies.Count && ReferenceEquals(Bodies[c.B], b))
                    {
                        c.Pn = c.Pt1 = c.Pt2 = 0;
                        break;
                    }
            }
        }

        /// <summary>Appends the contacts of the last substep to <paramref name="into"/>.</summary>
        public void CopyContacts(List<ContactSample> into)
        {
            if (_h <= 0) return;
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.A < 0 || c.A >= Bodies.Count) continue;
                var p = c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2;
                if (p.LengthSquared == 0) continue;
                var a = Bodies[c.A];
                var b = c.B >= 0 && c.B < Bodies.Count ? Bodies[c.B] : null;
                var slip = c.Dv0 - c.N * c.Dv0.Dot(c.N);
                var at = _state[c.SA].X + c.RA;   // [weld] RA is from the solver body's centre
                if (c.SB >= 0 && _state[c.SA].InvMass > 0 && _state[c.SB].InvMass > 0) at += _state[c.SA].DX;   // [acisal-momentum] met where both bodies are now
                into.Add(new ContactSample(a, b, at, c.N, p / _h,
                    c.Pn / _h, System.Math.Sqrt(c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2) / _h, slip.Length, System.Math.Max(0, -c.Sep),
                    (c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps + FrictionCouple(in c)) / _h));
            }
        }
    }
}
