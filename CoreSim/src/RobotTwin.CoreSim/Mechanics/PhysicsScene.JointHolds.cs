using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [eklem-birlikte] The impulses with which one joint's point and rigid rows hold the substep's known forces together. A load beside
    /// the anchor pulls at the point and bends the joint at once: each taken alone, the point's push on a free-turning part is not what
    /// it is on one whose turning is held, and the rest was left to the soft step's give. A 60 g bar screwed to a still block at one
    /// end and pulled down at the other with 54 N stood 12 mrad down, its tip 2.4 mm.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private int _heldRows;
        private int[] _rowsOfJoint = Array.Empty<int>();   // by joint: its first rigid row + 1 (its rows stand in a run), 0 for none
        private readonly double[,] _holdK = new double[6, 6];
        private readonly double[] _holdX = new double[6];
        private readonly (Vec3 LP, Vec3 AP, Vec3 LC, Vec3 AC)[] _holdJ = new (Vec3, Vec3, Vec3, Vec3)[6];
        private readonly int[] _holdRow = new int[6];

        private void HoldPushes()
        {
            if (_rowsOfJoint.Length < Joints.Count) _rowsOfJoint = new int[Joints.Count * 2];
            Array.Clear(_rowsOfJoint, 0, Joints.Count);
            for (int t = _heldRows - 1; t >= 0; t--)
            {
                ref var r = ref _rows[t];
                r.Holds = -r.Mass * r.Pushed;
                if (r.Type == RowType.Equality && r.C >= 0 && !Apart(in r)) _rowsOfJoint[r.Joint] = t + 1;
            }

            for (int t = 0; t < _pointCount; t++)
            {
                ref var pr = ref _points[t];
                pr.Holds = -(pr.Mass * pr.Pushed);
                int first = _rowsOfJoint[pr.Joint] - 1;
                if (first < 0 || _jointChainCount > 0 && _jointChainOfPoint[t] >= 0) continue;   // alone, or the chain holds it
                for (int a = 0; a < 3; a++)
                {
                    var e = a == 0 ? Vec3.UnitX : a == 1 ? Vec3.UnitY : Vec3.UnitZ;
                    _holdJ[a] = (-e, -pr.RP.Cross(e), e, pr.RC.Cross(e));
                    _holdX[a] = -(a == 0 ? pr.Pushed.X : a == 1 ? pr.Pushed.Y : pr.Pushed.Z);
                }

                int n = TakeRows(first, pr.Joint, pr.P, pr.C, 3);
                _rowsOfJoint[pr.Joint] = 0;
                if (n <= 3 || !SolveHold(n, pr.P, pr.C)) continue;
                pr.Holds = new Vec3(_holdX[0], _holdX[1], _holdX[2]);
                for (int i = 3; i < n; i++) _rows[_holdRow[i]].Holds = _holdX[i];
            }

            // a slide has no point: its five rows
            for (int j = 0; j < Joints.Count; j++)
            {
                int first = _rowsOfJoint[j] - 1;
                if (first < 0 || _jointChainCount > 0 && _jointChainOfRow[first] >= 0) continue;
                int p = _rows[first].P, c = _rows[first].C, n = TakeRows(first, j, p, c, 0);
                if (n <= 1 || !SolveHold(n, p, c)) continue;
                for (int i = 0; i < n; i++) _rows[_holdRow[i]].Holds = _holdX[i];
            }
        }

        /// <summary>A joint's rigid rows after the units taken already; −1 when it has more than six in all, or one on other bodies.</summary>
        private int TakeRows(int first, int joint, int p, int c, int n)
        {
            for (int t = first; t < _heldRows && _rows[t].Joint == joint; t++)
            {
                ref var r = ref _rows[t];
                if (r.Type != RowType.Equality || Apart(in r)) continue;
                if (n == 6 || r.P != p || r.C != c) return -1;
                _holdJ[n] = (r.LP, r.AP, r.LC, r.AC);
                _holdRow[n] = t;
                _holdX[n++] = -r.Pushed;
            }

            return n;
        }

        /// <summary>K·x = −pushed for one joint's units, in place (Cholesky); false where they hold one another (a frozen axis).</summary>
        private bool SolveHold(int n, int p, int c)
        {
            ref var sc = ref _state[c];
            for (int i = 0; i < n; i++)
            {
                var u = _holdJ[i];
                var lc = u.LC * sc.InvMass;
                var ac = sc.InvI * u.AC;
                var lp = p >= 0 ? u.LP * _state[p].InvMass : Vec3.Zero;
                var ap = p >= 0 ? _state[p].InvI * u.AP : Vec3.Zero;
                for (int k = 0; k <= i; k++)
                {
                    var v = _holdJ[k];
                    _holdK[i, k] = lc.Dot(v.LC) + ac.Dot(v.AC) + lp.Dot(v.LP) + ap.Dot(v.AP);
                }
            }

            for (int i = 0; i < n; i++)
            {
                double whole = _holdK[i, i];
                for (int k = 0; k <= i; k++)
                {
                    double s = _holdK[i, k];
                    for (int m = 0; m < k; m++) s -= _holdK[i, m] * _holdK[k, m];
                    if (k < i) _holdK[i, k] = s / _holdK[k, k];
                    else if (s > 1e-9 * whole) _holdK[i, i] = Math.Sqrt(s);
                    else return false;
                }

                double x = _holdX[i];
                for (int m = 0; m < i; m++) x -= _holdK[i, m] * _holdX[m];
                _holdX[i] = x / _holdK[i, i];
            }

            for (int i = n - 1; i >= 0; i--)
            {
                double x = _holdX[i];
                for (int m = i + 1; m < n; m++) x -= _holdK[m, i] * _holdX[m];
                _holdX[i] = x / _holdK[i, i];
            }

            return true;
        }
    }
}
