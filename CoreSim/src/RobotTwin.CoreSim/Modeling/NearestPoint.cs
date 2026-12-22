using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>[en-yakin] How far the nearest of a set of points is: a tree split across its longest side, so a question reads a few of them, not all.</summary>
    internal sealed class NearestPoint
    {
        private const int Leaf = 8;

        private readonly Vec3[] _points;
        private readonly double[] _keys;
        private readonly byte[] _axis;   // what a middle point splits its stretch across

        public NearestPoint(IEnumerable<Vec3> points)
        {
            _points = points.ToArray();
            _keys = new double[_points.Length];
            _axis = new byte[_points.Length];
            Split(0, _points.Length);
        }

        private static double On(Vec3 p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;

        // [from, to) with its middle in place: what lies before it on the axis comes before it, the rest after it
        private void Split(int from, int to)
        {
            while (to - from > Leaf)
            {
                int axis = Axis(from, to), mid = (from + to) / 2;
                for (int i = from; i < to; i++) _keys[i] = On(_points[i], axis);
                Array.Sort(_keys, _points, from, to - from);
                _axis[mid] = (byte)axis;
                Split(from, mid);
                from = mid + 1;
            }
        }

        private int Axis(int from, int to)
        {
            double x0 = double.MaxValue, y0 = x0, z0 = x0, x1 = double.MinValue, y1 = x1, z1 = x1;
            for (int i = from; i < to; i++)
            {
                var p = _points[i];
                x0 = Math.Min(x0, p.X);
                y0 = Math.Min(y0, p.Y);
                z0 = Math.Min(z0, p.Z);
                x1 = Math.Max(x1, p.X);
                y1 = Math.Max(y1, p.Y);
                z1 = Math.Max(z1, p.Z);
            }

            double x = x1 - x0, y = y1 - y0, z = z1 - z0;
            return x >= y && x >= z ? 0 : y >= z ? 1 : 2;
        }

        /// <summary>The distance to the nearest point, or <paramref name="within"/> when none is nearer than that.</summary>
        public double Distance(Vec3 p, double within = double.MaxValue) => Look(p, 0, _points.Length, within);

        private double Look(Vec3 p, int from, int to, double best)
        {
            while (to - from > Leaf)
            {
                int mid = (from + to) / 2, axis = _axis[mid];
                best = Math.Min(best, (p - _points[mid]).Length);
                double side = On(p, axis) - On(_points[mid], axis);
                if (side < 0)
                {
                    best = Look(p, from, mid, best);
                    if (-side > best) return best;
                    from = mid + 1;
                }
                else
                {
                    best = Look(p, mid + 1, to, best);
                    if (side > best) return best;
                    to = mid;
                }
            }

            for (int i = from; i < to; i++) best = Math.Min(best, (p - _points[i]).Length);
            return best;
        }
    }
}
