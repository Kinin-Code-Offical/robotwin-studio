using System;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneBody
    {
        /// <summary>
        /// [sakin-adim] For how many steps in a row nothing about what this body touches, what holds it and what pushes it has changed;
        /// 0 when something did in the last one, and while <see cref="PhysicsScene.LongerWhileQuiet"/> is off.
        /// </summary>
        public int QuietSteps { get; internal set; }

        /// <summary>What touched and held it as the last step ended, what pushed it, and whether something else began or ended in this one.</summary>
        internal long QuietWith;

        internal Vec3 QuietForce, QuietTorque;
        internal bool Restless;
    }

    public sealed partial class SceneJoint
    {
        /// <summary>[sakin-adim] What was asked of it in the last step: its motor's torque, its drive's speed and angle.</summary>
        internal double QuietMotor, QuietSpeed, QuietAngle;
    }

    /// <summary>
    /// [sakin-adim] Longer substeps while nothing changes. What makes a substep's length matter is what begins or ends in it: a wheel that
    /// starts to slip, a tooth that takes up its play, a stop that is met. Between those the solver finds in one round what it found before,
    /// and half a millisecond does the work of one twice. So each body counts the steps in which it touched the same things with the same
    /// ones pushing, what held by friction held and what slid slid, its joints stayed off or on their stops, its drives under or at their
    /// limit, its chain was solved at once and what pushed it from outside stayed as it was. When every moving body has for
    /// <see cref="QuietAfter"/> steps, the next one is taken in substeps twice as long; the first change brings the usual ones back. The springs
    /// of contacts and joints are the same in both (<see cref="MostOfRate"/>), so nothing that stands moves as they change.
    /// <para>
    /// What the length of a substep matters to by itself is never quiet: a part on its own in flight (its fall is off by half a substep's way), two that come
    /// at each other, a film being squeezed out, a flexible body, one that turns more than <see cref="QuietTurn"/> in it, a stack (<see cref="StirStacks"/>).
    /// </para>
    /// <para>The count comes from the state alone and is part of it: a run repeats exactly, and so does one taken up from a saved state.</para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [sakin-adim] Whether a scene in which nothing changes takes substeps twice as long as <see cref="MaxSubstep"/> asks for: two thirds of the work, for up to twice the usual
        /// ones' error along the way. False (the default): always the usual ones.
        /// </summary>
        public bool LongerWhileQuiet { get; set; }

        /// <summary>[sakin-adim] How many steps were taken in quiet substeps so far.</summary>
        public long QuietStepsTaken { get; private set; }

        /// <summary>For how many steps nothing may have changed.</summary>
        private const int QuietAfter = 4;

        /// <summary>A push that changed by less than this much of itself, or of the body's weight, has not.</summary>
        private const double QuietShare = 0.1, QuietOfWeight = 0.01;

        /// <summary>A chain that took more rounds than this in a pass was not solved at once: something in it began or ended.</summary>
        private const int QuietRounds = 8;

        /// <summary>How far (rad) a body may turn in one of the longer substeps.</summary>
        private const double QuietTurn = 0.5;

        private bool WatchesQuiet => LongerWhileQuiet;

        private double _quietSubstep;   // the longer one
        private long[] _quietWith = Array.Empty<long>();

        /// <summary>The substeps of a step in which nothing changes; <paramref name="n"/>, the usual ones, in any other.</summary>
        private int QuietCount(double dt, int n)
        {
            if (!LongerWhileQuiet || n < 2) return n;
            _quietSubstep = dt / ((n + 1) / 2);
            for (int i = 0; i < Bodies.Count; i++)
                if (!Bodies[i].IsStatic && !Asleep(i) && Bodies[i].QuietSteps < QuietAfter) return n;
            QuietStepsTaken++;
            return (n + 1) / 2;
        }

        /// <summary>What touches and holds each moving body as its substeps end (each rate's bodies after their own pass).</summary>
        private void LookQuiet(double dt)
        {
            if (!WatchesQuiet) return;
            int count = Bodies.Count;
            if (_quietWith.Length < count) _quietWith = new long[Math.Max(count, 2 * _quietWith.Length)];
            Array.Clear(_quietWith, 0, count);
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                double load = c.Pn;
                for (int q = c.TreadFirst; q < c.TreadFirst + c.TreadCount; q++) load += _contacts[q].Pn;
                if (!(load > 0))
                {
                    if (!(-2 * c.Vn0 * dt > c.Sep)) continue;
                    Stir(c.A);   // (they come at each other)
                    Stir(c.B);
                    continue;
                }

                if (c.Film > 0)
                {
                    Stir(c.A);
                    Stir(c.B);
                }

                bool slides = c.Mu > 0 && c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2 > 0.998 * c.Mu * c.Mu * load * load;
                With(c.A, c.B, 4 * c.Key + (slides ? 1 : 0));
            }

            for (int k = 0; k < Joints.Count; k++)
            {
                var j = Joints[k];
                if (!j.Enabled || j.Broken) continue;
                int at = j.Held ? 1 : 0;
                if (j.Lower is double lo && j.Angle <= lo + 1e-7) at += 2;
                if (j.Upper is double up && j.Angle >= up - 1e-7) at += 4;
                if (j.Drive != JointDrive.None && Math.Abs(j.StepDriveImpulse) >= 0.999 * j.MaxTorque * dt) at += 8;
                With(j.ParentSlot, j.ChildSlot, 32L * k + 2 * at + 1);
            }

            for (int k = 0; k < Couplings.Count; k++)
            {
                var c = Couplings[k];
                double pushes = c.Impulse - c.ImpulseHi;   // (which flank of its teeth bears)
                With(c.A.ChildSlot, c.B.ChildSlot, 8L * k + 2 * (Math.Sign(pushes) + 1) + (1L << 40));
            }

            for (int k = 0; k < Tethers.Count; k++)
            {
                var t = Tethers[k];
                if (!t.Enabled || !(t.StepImpulse > 0)) continue;
                With(TetherSlot(t.A), TetherSlot(t.B), k + (1L << 41));
                foreach (var w in t.Wraps) With(TetherSlot(w.Body), -1, 2L * k + (w.Off ? 1 : 0) + (1L << 42));
            }

            StirStacks(count);
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || Asleep(i)) continue;
                b.Restless |= _quietWith[i] != b.QuietWith || _quietWith[i] == 0 || b.PieceOf != 0 || b.AngularVelocity.Length * _quietSubstep > QuietTurn;
                b.QuietWith = _quietWith[i];
            }

            void Stir(int i)
            {
                if (i >= 0) Bodies[i].Restless = true;
            }

            void With(int a, int b, long what)
            {
                // (added up, for the order they are found in says nothing)
                ulong x = unchecked((ulong)what * 0x9E3779B97F4A7C15UL);
                x = unchecked((x ^ (x >> 32)) * 0xD6E8FEB86659FD93UL);
                long mixed = unchecked((long)(x ^ (x >> 32)));
                if (a >= 0) _quietWith[a] = unchecked(_quietWith[a] + mixed);
                if (b >= 0) _quietWith[b] = unchecked(_quietWith[b] + mixed);
            }
        }

        /// <summary>By body, how high it stands: on what does not move, or held by joints (1), on such a one (2), or higher (0).</summary>
        private byte[] _quietLayer = Array.Empty<byte>();

        /// <summary>
        /// [sakin-yigin] A stack is not solved at once, for all that nothing in it changes. Its contacts are solved in turn, and in one of four blocks a pass takes six
        /// thousandths off the slowest of what is left, the lean of them all; in substeps of a millisecond with springs as stiff as those of half of one what was left fed the lean:
        /// three blocks swayed at up to 0.4 mm/s for as long as they stood, five at 0.2 and ten at 2 to 7. In the usual ones they rest. What stands on a part that stands on
        /// another that moves makes a stack; the contacts a chain of joints solves within itself are not in turn.
        /// </summary>
        private void StirStacks(int count)
        {
            if (_quietLayer.Length < count) _quietLayer = new byte[Math.Max(count, 2 * _quietLayer.Length)];
            Array.Clear(_quietLayer, 0, count);
            for (int i = 0; i < _contactCount; i++)
            {
                ref readonly var c = ref _contacts[i];
                if (!(c.Pn > 0)) continue;
                bool held = _answers && _touchOf[i] >= 0;
                if (held || !MovesAt(c.B) || Hung(c.A)) _quietLayer[c.A] = 1;
                if (c.B >= 0 && (held || !MovesAt(c.A) || Hung(c.B))) _quietLayer[c.B] = 1;
            }

            for (int i = 0; i < _contactCount; i++)
            {
                ref readonly var c = ref _contacts[i];
                if (!InTurn(i, in c)) continue;
                if (_quietLayer[c.A] == 1 && _quietLayer[c.B] == 0) _quietLayer[c.B] = 2;
                if (_quietLayer[c.B] == 1 && _quietLayer[c.A] == 0) _quietLayer[c.A] = 2;
            }

            for (int i = 0; i < _contactCount; i++)
            {
                ref readonly var c = ref _contacts[i];
                if (InTurn(i, in c) && (_quietLayer[c.A] == 0 || _quietLayer[c.B] == 0)) Bodies[c.A].Restless = Bodies[c.B].Restless = true;
            }

            bool MovesAt(int body) => body >= 0 && !Bodies[body].IsStatic;
            bool InTurn(int i, in Contact c) => c.Pn > 0 && MovesAt(c.A) && MovesAt(c.B) && !(_answers && _touchOf[i] >= 0);
        }

        /// <summary>A chain's pass took <paramref name="rounds"/> rounds.</summary>
        private void NoteRounds(JointChain ch, long rounds)
        {
            if (!WatchesQuiet || rounds <= QuietRounds) return;
            for (int b = 0; b < ch.BodyCount; b++) Bodies[ch.Bodies[b]].Restless = true;
        }

        /// <summary>The step ends: whether what pushed each body stayed as it was, and one step more, or none, in which nothing changed.</summary>
        private void EndQuiet()
        {
            if (!WatchesQuiet) return;
            double g = Gravity.Length;
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || j.ChildSlot < 0) continue;
                var b = Bodies[j.ChildSlot];
                double arm = j.Kind == JointKind.Slider ? 1 : b.EffectiveShape?.BoundingRadius ?? 0.05;
                b.Restless |= Changed(j.MotorTorque, j.QuietMotor, QuietOfWeight * b.Mass * g * arm) || Changed(j.TargetSpeed, j.QuietSpeed, 1e-3) || Math.Abs(j.TargetAngle - j.QuietAngle) > 0.01;
                (j.QuietMotor, j.QuietSpeed, j.QuietAngle) = (j.MotorTorque, j.TargetSpeed, j.TargetAngle);
            }

            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || SitsOut(b)) continue;
                double weight = QuietOfWeight * b.Mass * g, arm = b.EffectiveShape?.BoundingRadius ?? 0.05;
                b.Restless |= Turned(b.ExternalForce, b.QuietForce, weight) || Turned(b.ExternalTorque, b.QuietTorque, weight * arm);
                (b.QuietForce, b.QuietTorque) = (b.ExternalForce, b.ExternalTorque);
                b.QuietSteps = b.Restless || Asleep(i) || _again != null ? 0 : Math.Min(b.QuietSteps + 1, 1_000_000);
                b.Restless = false;
            }

            static bool Changed(double now, double was, double least) => Math.Abs(now - was) > QuietShare * Math.Max(Math.Abs(now), Math.Abs(was)) + least;
            static bool Turned(Vec3 now, Vec3 was, double least) => (now - was).Length > QuietShare * Math.Max(now.Length, was.Length) + least;
        }
    }
}
