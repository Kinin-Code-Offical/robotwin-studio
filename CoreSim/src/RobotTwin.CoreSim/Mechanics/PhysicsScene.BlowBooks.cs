using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [darbe-defteri] What a blow takes out of the motion, to the rounding. A substep gives its pushes in two halves: the solve's, then, once the
    /// bodies have moved on and turned, the relaxation's and the bounce's, at the places and along the arms they have come to. Each push's work is
    /// itself over the mean of the speeds its own half began and ended with. Counted as one push at one place, a blow on a part that spins
    /// (a 4 mm strip struck off its middle, 970 rad/s) warmed it by up to a sixth more than the motion lost, and one that broke glass by half as
    /// much again. A blow goes through all that is pressed or joined together at once: their contacts and joints are all counted so, and so are those of
    /// a bent part while its metal flows.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>What a contact gave in the solve: its push and couple (world), and what that took out of the motion (J; at the end the whole contact's).</summary>
        private struct Half
        {
            public Vec3 Push, Couple;
            public double Heat;
            public bool Struck;
        }

        private struct JointHalf
        {
            public Vec3 Push;
            public double Impulse, Work;
            public bool Struck;
        }

        private struct Speeds
        {
            public Vec3 V, W;
        }

        private Half[] _halves = Array.Empty<Half>();
        private JointHalf[] _rowHalves = Array.Empty<JointHalf>(), _pointHalves = Array.Empty<JointHalf>();
        private bool _anyStruck;

        /// <summary>The solver bodies' speeds as the first half begins and as it ends, added up; then as the second begins.</summary>
        private Speeds[] _rest = Array.Empty<Speeds>();

        private static Vec3 Sum(Speeds[] of, int s, Vec3 arm) => of[s].V + of[s].W.Cross(arm);

        private static void Grow<T>(ref T[] array, int count)
        {
            if (array.Length < count) array = new T[Math.Max(count, 2 * array.Length)];
        }

        /// <summary>Before the solve: what a blow goes through in this substep.</summary>
        private void BeginHalves(int count)
        {
            _anyStruck = false;
            Grow(ref _halves, _contactCount);
            Grow(ref _rowHalves, _rowCount);
            Grow(ref _pointHalves, _pointCount);
            bool books = ContactHeatShare != null;
            for (int n = _islandCount < 2 ? -1 : 0; ; n++)
            {
                var (from, to, index) = IslandRange(n, _contactCount, _islContactStart, _islContactIndex);
                bool struck = false;
                for (int t = from; books && t < to && !struck; t++) struck = _contacts[index == null ? t : index[t]].Vn0 < -RestitutionThreshold;
                var (first, last, points) = IslandRange(n, _pointCount, _islPointStart, _islPointIndex);
                for (int t = first; books && t < last && !struck; t++) struck = Joints[_points[points == null ? t : points[t]].Joint].FlowTorque != 0;   // [canli-hasar] metal that flows
                _anyStruck |= struck;
                for (int t = from; t < to; t++)
                {
                    int i = index == null ? t : index[t];
                    _halves[i].Struck = struck;
                }

                (from, to, index) = IslandRange(n, _rowCount, _islRowStart, _islRowIndex);
                for (int t = from; t < to; t++)
                {
                    int i = index == null ? t : index[t];
                    _rowHalves[i].Struck = struck && _rows[i].Joint >= 0 && !IsHold(_rows[i]);
                }

                for (int t = first; t < last; t++)
                {
                    int i = points == null ? t : points[t];
                    _pointHalves[i].Struck = struck;
                }

                if (n < 0 || n >= _islandCount - 1) break;
            }

            if (_anyStruck) Grow(ref _rest, count);
        }

        /// <summary>The solve done, before the bodies move on: what it gave, and what that took.</summary>
        private void EndFirstHalves(int count)
        {
            if (!_anyStruck) return;
            for (int i = 0; i < count; i++)
            {
                // (what a body's own turning gave its spin does no work, and is taken back as it turns)
                var own = double.IsNaN(_freeSpin[i].X) || _mid[i] || _turnParent[i] != -1 || _state[i].InvMass == 0 ? Vec3.Zero : _spinGiven[i] - _freeSpin[i];
                _rest[i].V = _state[i].V0 + _state[i].V;
                _rest[i].W = _state[i].W0 + _state[i].W - own;
            }

            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                ref var f = ref _halves[i];
                if (!f.Struck) continue;
                f.Push = c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2;
                f.Couple = c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps + FrictionCouple(in c);
                Vec3 slip = Sum(_rest, c.SA, c.RA), spin = _rest[c.SA].W;
                if (c.B >= 0) (slip, spin) = (slip - Sum(_rest, c.SB, c.RB), spin - _rest[c.SB].W);
                f.Heat = -0.5 * (f.Push.Dot(slip) + f.Couple.Dot(spin));
            }

            for (int i = 0; i < _rowCount; i++)
            {
                if (!_rowHalves[i].Struck) continue;
                ref var r = ref _rows[i];
                _rowHalves[i].Impulse = r.Acc;
                _rowHalves[i].Work = 0.5 * r.Acc * RowSum(ref r);
            }

            for (int t = 0; t < _pointCount; t++)
            {
                if (!_pointHalves[t].Struck) continue;
                ref var pr = ref _points[t];
                _pointHalves[t].Push = Joints[pr.Joint].PointImpulse;
                _pointHalves[t].Work = 0.5 * _pointHalves[t].Push.Dot(PointSum(ref pr));
            }
        }

        /// <summary>The bodies moved on and the arms turned with them: where the rest of the pushes start from.</summary>
        private void BeginSecondHalves(int count)
        {
            if (!_anyStruck) return;
            for (int i = 0; i < count; i++) (_rest[i].V, _rest[i].W) = (_state[i].V, _state[i].W);
        }

        /// <summary>
        /// What a body's fall has lost by its substeps since it was last taken (J): a substep moves it at the speed it ends with and speeds it up over the
        /// mean of the two, so half of m·g²·h² is gone in each (and comes back as it rises). Its landing books it.
        /// </summary>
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

        /// <summary>What a joint's row, or its point, did on the bodies in a blow (J): the solve's half and the rest.</summary>
        private double BlowWork(int i, ref Row r, double impulse) => _rowHalves[i].Work + 0.5 * (impulse - _rowHalves[i].Impulse) * (RowSum(ref r) + RowSpeed(ref r, false));

        private double BlowWork(int t, ref PointRow pr, Vec3 push) => _pointHalves[t].Work + 0.5 * (push - _pointHalves[t].Push).Dot(PointSum(ref pr) + PointSpeed(ref pr, false));
    }
}
