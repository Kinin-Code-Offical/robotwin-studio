using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [fuzyon-slam] 2D SLAM with a particle filter and an occupancy grid: each particle's pose moved by the odometry with
    /// noise, weighted by how well the scan's end points fall on occupied cells of the map (a likelihood field, blurred one
    /// cell), resampled when the weights grow uneven; the map (log-odds) updated along each beam from the best particle's
    /// pose — free cells to the end, occupied at it.
    /// </summary>
    public sealed class GridSlam
    {
        public readonly double Resolution;
        public readonly int Size;
        public readonly double OriginX, OriginY;
        public readonly float[] LogOdds;
        private readonly (double X, double Y, double Th, double W)[] _p;
        private readonly Random _rng;
        private const float Hit = 0.9f, Miss = -0.4f, Clamp = 6f;

        public double TransNoise { get; set; } = 0.05;
        public double RotNoise { get; set; } = 0.05;

        public GridSlam(double x, double y, double heading, double resolution = 0.05, double extent = 12, int particles = 30, int seed = 1)
        {
            Resolution = resolution;
            Size = (int)Math.Ceiling(extent / resolution);
            OriginX = x - Size * resolution / 2;
            OriginY = y - Size * resolution / 2;
            LogOdds = new float[Size * Size];
            _rng = new Random(seed);
            _p = Enumerable.Range(0, Math.Max(1, particles)).Select(_ => (x, y, heading, 1.0 / particles)).ToArray();
        }

        public (double X, double Y, double Th) Pose
        {
            get
            {
                var best = _p.OrderByDescending(q => q.W).First();
                return (best.X, best.Y, best.Th);
            }
        }

        private double Gauss()
        {
            double u1 = 1 - _rng.NextDouble(), u2 = _rng.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        /// <summary>The odometry's motion in its own frame since the last step: forward, sideways and turn.</summary>
        public void Move(double forward, double side, double turn)
        {
            double d = Math.Sqrt(forward * forward + side * side);
            for (int i = 0; i < _p.Length; i++)
            {
                var (x, y, th, w) = _p[i];
                double f = forward + Gauss() * TransNoise * d, s = side + Gauss() * TransNoise * d;
                double t = turn + Gauss() * (RotNoise * Math.Abs(turn) + 0.2 * RotNoise * d);
                double c = Math.Cos(th), sn = Math.Sin(th);
                _p[i] = (x + c * f - sn * s, y + sn * f + c * s, th + t, w);
            }
        }

        private int Cell(double x, double y)
        {
            int i = (int)Math.Floor((x - OriginX) / Resolution), j = (int)Math.Floor((y - OriginY) / Resolution);
            return i < 0 || j < 0 || i >= Size || j >= Size ? -1 : j * Size + i;
        }

        private double Occupied(double x, double y)
        {
            int c = Cell(x, y);
            if (c < 0) return 0;
            double best = LogOdds[c];
            // a cell's neighbours count too: the likelihood field's blur
            int i = c % Size, j = c / Size;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    int ii = i + di, jj = j + dj;
                    if (ii < 0 || jj < 0 || ii >= Size || jj >= Size) continue;
                    best = Math.Max(best, LogOdds[jj * Size + ii] - 1.5);
                }

            return best;
        }

        /// <summary>A scan (angle in the sensor frame, range; infinite for no return) weighs the particles, then builds the map.</summary>
        public void Observe(IReadOnlyList<(double Angle, double Range)> scan, double rangeMax, bool weigh)
        {
            if (weigh)
            {
                double max = double.NegativeInfinity;
                var score = new double[_p.Length];
                for (int k = 0; k < _p.Length; k++)
                {
                    var (x, y, th, _) = _p[k];
                    double s = 0;
                    foreach (var (a, r) in scan)
                    {
                        if (!double.IsFinite(r) || r >= rangeMax) continue;
                        s += Math.Max(-1, Math.Min(Clamp, Occupied(x + r * Math.Cos(th + a), y + r * Math.Sin(th + a))));
                    }

                    score[k] = s;
                    max = Math.Max(max, s);
                }

                double sum = 0;
                for (int k = 0; k < _p.Length; k++)
                {
                    double w = _p[k].W * Math.Exp((score[k] - max) / 2.0);
                    _p[k].W = w;
                    sum += w;
                }

                for (int k = 0; k < _p.Length; k++) _p[k].W /= sum;
                double neff = 1 / _p.Sum(q => q.W * q.W);
                if (neff < _p.Length / 2.0) Resample();
            }

            var (bx, by, bth) = Pose;
            foreach (var (a, r) in scan)
            {
                bool hit = double.IsFinite(r) && r < rangeMax;
                double len = hit ? r : rangeMax;
                int steps = (int)(len / (Resolution * 0.5));
                double ca = Math.Cos(bth + a), sa = Math.Sin(bth + a);
                int last = -1;
                for (int k = 0; k < steps; k++)
                {
                    double d = k * Resolution * 0.5;
                    int c = Cell(bx + d * ca, by + d * sa);
                    if (c < 0 || c == last) continue;
                    last = c;
                    LogOdds[c] = Math.Max(-Clamp, LogOdds[c] + Miss);
                }

                if (hit)
                {
                    int c = Cell(bx + r * ca, by + r * sa);
                    if (c >= 0) LogOdds[c] = Math.Min(Clamp, LogOdds[c] + Hit - Miss);
                }
            }
        }

        private void Resample()
        {
            var copy = _p.ToArray();
            double step = 1.0 / copy.Length, u = _rng.NextDouble() * step, c = copy[0].W;
            int i = 0;
            for (int m = 0; m < copy.Length; m++)
            {
                double target = u + m * step;
                while (target > c && i < copy.Length - 1) c += copy[++i].W;
                _p[m] = (copy[i].X, copy[i].Y, copy[i].Th, step);
            }
        }

        /// <summary>The occupied cells' centres (probability above 0.65).</summary>
        public IEnumerable<(double X, double Y)> OccupiedCells()
        {
            for (int c = 0; c < LogOdds.Length; c++)
                if (LogOdds[c] > 0.62f)
                    yield return (OriginX + (c % Size + 0.5) * Resolution, OriginY + (c / Size + 0.5) * Resolution);
        }

        /// <summary>The map as a greyscale picture (row 0 at the top: the largest y): free white, occupied black, unknown grey.</summary>
        public byte[] Grey()
        {
            var g = new byte[Size * Size];
            for (int j = 0; j < Size; j++)
                for (int i = 0; i < Size; i++)
                {
                    double pr = 1 - 1 / (1 + Math.Exp(LogOdds[j * Size + i]));
                    g[(Size - 1 - j) * Size + i] = (byte)Math.Round(255 * (1 - pr));
                }

            return g;
        }
    }
}
