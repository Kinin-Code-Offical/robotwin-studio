using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [darbe-defteri] What every push of a substep takes from the motion or gives to it, to the rounding. A substep gives its pushes in two halves: the
    /// solve's, then, once the bodies have moved on and turned, the relaxation's and the bounce's, at the places and along the arms they have
    /// come to. Each push's work is itself over the mean of the speeds its own half began and ended with. Counted as one push at one place, a blow
    /// on a part that spins (a 4 mm strip struck off its middle, 970 rad/s) warmed it by up to a sixth more than the motion lost, and one
    /// that broke glass by half as much again. [saat-isi] At first only a blow was counted so, and the rest by how far a joint went or by the speeds the
    /// substep began and ended with: ten seconds of the example worlds then closed to a third of a joule, and close to a thousandth now.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>What a contact gave in the solve: its push and couple (world), and what that took out of the motion (J; at the end the whole contact's).</summary>
        private struct Half
        {
            public Vec3 Push, Couple;
            public double Heat;
            public double Kept;   // what it gave along its normal between the two (Mechanics/PhysicsScene.FarPairs.cs)
        }

        private struct JointHalf
        {
            public Vec3 Push;
            public double Impulse, Work;
            public double Speed;   // [sonum-isi] a row's: the mean of its speeds before and after the solve
        }

        private struct Speeds
        {
            public Vec3 V, W;
        }

        private Half[] _halves = Array.Empty<Half>();
        private JointHalf[] _rowHalves = Array.Empty<JointHalf>(), _pointHalves = Array.Empty<JointHalf>(), _couplingHalves = Array.Empty<JointHalf>();

        /// <summary>The solver bodies' speeds as the first half begins and as it ends, added up; then as the second begins.</summary>
        private Speeds[] _rest = Array.Empty<Speeds>();

        private static Vec3 Sum(Speeds[] of, int s, Vec3 arm) => of[s].V + of[s].W.Cross(arm);

        private static void Grow<T>(ref T[] array, int count)
        {
            if (array.Length < count) array = new T[Math.Max(count, 2 * array.Length)];
        }

        /// <summary>The solve done, before the bodies move on: what it gave, and what that took.</summary>
        private void EndFirstHalves(int count)
        {
            Grow(ref _halves, _contactCount);
            Grow(ref _rowHalves, _rowCount);
            Grow(ref _pointHalves, _pointCount);
            Grow(ref _couplingHalves, _couplingCount);
            Grow(ref _rest, count);
            for (int i = 0; i < count; i++)
            {
                _rest[i].V = _state[i].V0 + _state[i].V;
                _rest[i].W = _state[i].W0 + _state[i].W - OwnTurn(i);
            }

            for (int i = 0; i < _contactCount && ContactHeatShare != null; i++)
            {
                ref var c = ref _contacts[i];
                ref var f = ref _halves[i];
                f.Kept = 0;
                f.Push = c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2;
                f.Couple = c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps + FrictionCouple(in c);
                Vec3 slip = Sum(_rest, c.SA, c.RA), spin = _rest[c.SA].W;
                if (c.B >= 0) (slip, spin) = (slip - Sum(_rest, c.SB, c.RB), spin - _rest[c.SB].W);
                f.Heat = -0.5 * (f.Push.Dot(slip) + f.Couple.Dot(spin));
            }

            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                _rowHalves[i].Impulse = r.Acc;
                _rowHalves[i].Speed = 0.5 * RowSum(ref r);
                _rowHalves[i].Work = r.Acc * _rowHalves[i].Speed;
            }

            for (int t = 0; t < _pointCount; t++)
            {
                ref var pr = ref _points[t];
                _pointHalves[t].Push = Joints[pr.Joint].PointImpulse;
                _pointHalves[t].Work = 0.5 * _pointHalves[t].Push.Dot(PointSum(ref pr));
            }

            for (int k = 0; k < _couplingCount; k++)
            {
                ref var r = ref _couplingRows[k];
                double impulse = r.Coupling.Impulse - r.Coupling.ImpulseHi;
                (_couplingHalves[k].Impulse, _couplingHalves[k].Work) = (impulse, 0.5 * impulse * CouplingSum(ref r));
            }
        }

        /// <summary>What a body's own turning gave the spin it is solved at: that does no work, and is taken back as it turns (Mechanics/PhysicsScene.FreeSpin.cs).</summary>
        private Vec3 OwnTurn(int i) => double.IsNaN(_freeSpin[i].X) || _mid[i] || _turnParent[i] != -1 || _state[i].InvMass == 0 ? Vec3.Zero : _spinGiven[i] - _freeSpin[i];

        /// <summary>The bodies moved on and the arms turned with them: where the rest of the pushes start from.</summary>
        private void BeginSecondHalves(int count)
        {
            for (int i = 0; i < count; i++) (_rest[i].V, _rest[i].W) = (_state[i].V, _state[i].W);
        }

        /// <summary>
        /// [saat-isi] What each body's fall loses by the substep (J): it moves the body at the speed the solve leaves and speeds it up over the mean of
        /// that and the one it began with, so half of m·g²·h² is gone in each (and comes back as it rises). Reckoned from the start of the substep to
        /// its end, it is nought again whenever the body is at rest; what is pushed after the body has moved on loses its share by itself
        /// (<see cref="Late"/>). Reckoned to the solve's end, a pendulum's pivot, which turns its speed again after each move, booked
        /// a little more in every substep, and a clock's pallets were warmed by 3 % more than the weight's work.
        /// </summary>
        private void MeterFalls(int count, double h)
        {
            for (int i = 0; i < count; i++)
                if (_metered[i] && !InWeldGroup(i)) Bodies[i].Fallen += 0.5 * h * Bodies[i].Mass * Gravity.Dot(Bodies[i].Velocity - _state[i].V0);
            foreach (var g in _weldGroups)
                if (!Asleep(g.Rep)) Bodies[g.Rep].Fallen += 0.5 * h * g.Mass * Gravity.Dot(_state[g.Rep].V - _state[g.Rep].V0);
        }

        /// <summary>What a push after the move, on the first body and back on the second, gives to their fall (J): none between two that both fall.</summary>
        private double Late(int one, int other, Vec3 push)
        {
            int falls = (_state[one].InvMass > 0 ? 1 : 0) - (other >= 0 && _state[other].InvMass > 0 ? 1 : 0);
            return falls == 0 ? 0 : 0.5 * falls * _pass.H * Gravity.Dot(push);
        }

        /// <summary>What a body's fall has lost since it was last taken. Its landing books it.</summary>
        private double TakeFallen(int s)
        {
            if (_state[s].InvMass == 0 || s >= Bodies.Count) return 0;
            double fallen = Bodies[s].Fallen;
            Bodies[s].Fallen = 0;
            return fallen;
        }

        private double RowSum(ref Row r)
        {
            double u = r.LC.Dot(_rest[r.C].V) + r.AC.Dot(_rest[r.C].W);
            return r.P >= 0 ? u + r.LP.Dot(_rest[r.P].V) + r.AP.Dot(_rest[r.P].W) : u;
        }

        private Vec3 PointSum(ref PointRow pr) => Sum(_rest, pr.C, pr.RC) - (pr.P >= 0 ? Sum(_rest, pr.P, pr.RP) : Vec3.Zero);

        private double CouplingSum(ref CouplingRow r)
        {
            double u = 0;
            if (r.Count > 0) u += r.L0.Dot(_rest[r.B0].V) + r.A0.Dot(_rest[r.B0].W);
            if (r.Count > 1) u += r.L1.Dot(_rest[r.B1].V) + r.A1.Dot(_rest[r.B1].W);
            if (r.Count > 2) u += r.L2.Dot(_rest[r.B2].V) + r.A2.Dot(_rest[r.B2].W);
            if (r.Count > 3) u += r.L3.Dot(_rest[r.B3].V) + r.A3.Dot(_rest[r.B3].W);
            return u;
        }

        /// <summary>What a joint's row, its point or a coupling did on the bodies (J): the solve's half and the rest.</summary>
        private double PushWork(int i, ref Row r, double impulse) => _rowHalves[i].Work + 0.5 * (impulse - _rowHalves[i].Impulse) * (RowSum(ref r) + RowSpeed(ref r))
            + (r.Angular ? 0 : Late(r.C, r.P, r.LC * (impulse - _rowHalves[i].Impulse)));

        private double PushWork(int t, ref PointRow pr, Vec3 push) => _pointHalves[t].Work + 0.5 * (push - _pointHalves[t].Push).Dot(PointSum(ref pr) + PointSpeed(ref pr))
            + Late(pr.C, pr.P, push - _pointHalves[t].Push);

        private double PushWork(int k, ref CouplingRow r)
        {
            double rest = r.Coupling.Impulse - r.Coupling.ImpulseHi - _couplingHalves[k].Impulse;
            double work = _couplingHalves[k].Work + 0.5 * rest * (CouplingSum(ref r) + RowSpeed(ref r));
            if (r.Count > 0) work += Late(r.B0, -1, r.L0 * rest);
            if (r.Count > 1) work += Late(r.B1, -1, r.L1 * rest);
            if (r.Count > 2) work += Late(r.B2, -1, r.L2 * rest);
            if (r.Count > 3) work += Late(r.B3, -1, r.L3 * rest);
            return work;
        }
    }
}
