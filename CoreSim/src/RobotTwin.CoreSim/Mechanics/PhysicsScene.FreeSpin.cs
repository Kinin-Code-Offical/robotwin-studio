using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [acisal-momentum] A body nothing holds (no contact, joint or rope pushed it in the substep) turns free: its energy
    /// ½ωᵀIω and its angular momentum Iω in the world both stay what they were. The implicit gyroscopic step the solver's
    /// velocities need kept only the energy (the size of ω was put back, its direction was not), so a body tumbling about its
    /// middle axis changed its angular momentum, by 8 % in ten seconds, with nothing to give or take it.
    /// <para>
    /// For such a body the substep's turn is taken again by the implicit midpoint rule on Euler's equations,
    /// I·(Ω₁ − Ω₀) = k·(I·Ω_m) × Ω_m with Ω_m = ½(Ω₀ + Ω₁), which keeps every quadratic invariant, ½Ω·IΩ and |IΩ|² both. In
    /// the body's frame it is IΩ₁ = cay(kΩ_m)ᵀ·IΩ₀, so the body turned by that same rotation keeps Iω as a vector in the world.
    /// The Cayley turn of k is 2·atan(½k|Ω_m|); k = h·tan(½h|Ω_m|)/(½h|Ω_m|) makes it h·|Ω_m|, the turn a steady spin takes.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private Vec3[] _freeSpin = new Vec3[16];   // by solver body: the spin with the substep's torques and no gyroscopic term (X NaN: not to be turned free)
        private Vec3[] _spinGiven = new Vec3[16];   // the spin the solver was given: unchanged after the solve, nothing pushed the body

        private void BeginFreeSpins(int count)
        {
            if (_freeSpin.Length < count)
            {
                int n = Math.Max(count, 2 * _freeSpin.Length);
                _freeSpin = new Vec3[n];
                _spinGiven = new Vec3[n];
            }

            var none = new Vec3(double.NaN, 0, 0);
            for (int i = 0; i < count; i++) _freeSpin[i] = none;
        }

        /// <summary>After the solve, before the positions: the bodies nothing pushed turn by the midpoint of their spin.</summary>
        private void TurnFreeSpins(int count, double h)
        {
            for (int i = 0; i < count; i++)
            {
                var w0 = _freeSpin[i];
                if (double.IsNaN(w0.X) || _mid[i] || _turnParent[i] != -1) continue;
                ref var st = ref _state[i];
                var given = _spinGiven[i];
                if (st.InvMass == 0 || st.W.X != given.X || st.W.Y != given.Y || st.W.Z != given.Z) continue;
                if (!FreeTurn(InertiaOf(i), w0, h, out var mid, out var w1)) continue;
                _mid[i] = true;
                _midV[i] = st.V;
                _midW[i] = mid;
                st.W = w1;
            }
        }

        /// <summary>
        /// A free body's spin after a time <paramref name="h"/>, from <paramref name="w0"/> with the inertia
        /// <paramref name="inertia"/> it starts with (world frame): <paramref name="mid"/> is the spin its orientation turns
        /// by, <paramref name="w1"/> the spin it ends with. False when the spin stays as it is (about a principal axis) or
        /// turns too far in the step for the rule (over 2.4 rad).
        /// </summary>
        internal static bool FreeTurn(Mat3 inertia, Vec3 w0, double h, out Vec3 mid, out Vec3 w1)
        {
            mid = w1 = w0;
            var l0 = inertia * w0;
            if (!(w0.Cross(l0).Length * h > 1e-13 * l0.Length)) return false;
            double k = h;
            for (int pass = 0; pass < 12; pass++)
            {
                var im = inertia * mid;
                var f = inertia * (mid - w0) + mid.Cross(im) * (0.5 * k);
                var d = (inertia + (Mat3.Skew(mid) * inertia - Mat3.Skew(im)) * (0.5 * k)).Inverse() * f;
                mid -= d;
                double half = 0.5 * h * mid.Length;
                if (!(half < 1.2)) return false;   // NaN too
                double next = half < 1e-4 ? h * (1 + half * half / 3) : h * Math.Tan(half) / half;
                bool done = d.Length <= 1e-14 * mid.Length && Math.Abs(next - k) <= 1e-14 * h;
                k = next;
                if (done) break;
            }

            w1 = Quat.Identity.Spun(mid, h).Rotate(mid * 2 - w0);
            return true;
        }
    }
}
