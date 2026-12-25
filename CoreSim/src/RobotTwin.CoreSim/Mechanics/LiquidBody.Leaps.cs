using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [altinda-ezilen] A particle freed from an overlap is put where there is room for it beside the wall, water or not. One caught under a block that comes down on the floor of
    /// its glass creeps outward to the block's edge, and there its nearest way out is all at once the block's side: two thirds of a spacing up and as much across, into the water that
    /// stands there. That move is no speed of its own (<see cref="_corr"/>), but what stood on top of one another after it was thrown apart in the next substep, at 2 to 5 m/s: 0.3 to
    /// 4.7 mJ that nobody had given, in half of the glasses something sank in. What it presses together is let go little by little instead, as what a blow leaves is.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>
        /// From how far on being freed is a leap, in spacings: less than that presses nothing together worth the name. [render-patlama] Solved to a tolerance, in a render's shorter
        /// steps, all of it goes off in one of them, and what is pressed less is thrown as fast: from 0.08 to 0.15 alike, at 0.03 and at 0.25 a block that sank threw more.
        /// </summary>
        private const double LeapsFrom = 0.25, LeapsFromToTolerance = 0.1;

        private byte[] _leapt = Array.Empty<byte>();   // by lasting number: it leapt in this substep or at the last one's end
        private int _leaps;
        private double[] _byLeaps = Array.Empty<double>();   // by place: how much denser the leaps beside it make it
        private readonly List<int> _leapers = new List<int>(), _besideLeaps = new List<int>();

        /// <summary>Marks a particle that was freed further than <see cref="LeapsFrom"/>.</summary>
        private void MarkLeap(int i)
        {
            int k = 3 * i, id = _id[i];
            double far = (CompressionTolerance > 0 ? LeapsFromToTolerance : LeapsFrom) * Spacing;
            if (_corr[k] * _corr[k] + _corr[k + 1] * _corr[k + 1] + _corr[k + 2] * _corr[k + 2] <= far * far || id >= _leapt.Length) return;
            _leapt[id] = 1;
            System.Threading.Interlocked.Increment(ref _leaps);
        }

        /// <summary>
        /// Where particles leapt, what they press together beyond the liquid's own density is left over, to be let go little by little: all of a leaper's own, and of what stands
        /// beside it as much as the leaper adds to it. Called with the densities of the first round; whether there were any.
        /// </summary>
        private bool EaseLeaps(int n)
        {
            if (_leaps == 0) return false;
            _leaps = 0;
            if (_byLeaps.Length < n) _byLeaps = new double[_x.Length / 3];
            _leapers.Clear();
            for (int i = 0; i < n; i++)
                if (_id[i] < _leapt.Length && _leapt[_id[i]] != 0) _leapers.Add(i);
            void Beside(int j, double share)
            {
                if (_byLeaps[j] == 0) _besideLeaps.Add(j);
                _byLeaps[j] += share;
            }

            foreach (int i in _leapers)
            {
                _leapt[_id[i]] = 0;
                Beside(i, 1e9);
                int k = 3 * i, b0 = i * MaxNeighbours;
                for (int a = 0; a < _nbCount[i]; a++)
                {
                    int j = _nb[b0 + a], kj = 3 * j;
                    double dx = _p[k] - _p[kj], dy = _p[k + 1] - _p[kj + 1], dz = _p[k + 2] - _p[kj + 2], w = W(Math.Sqrt(dx * dx + dy * dy + dz * dz));
                    if (w > 0) Beside(j, Mass * w / RestDensity);
                }
            }

            foreach (int i in _besideLeaps)
            {
                double pressed = _rho[i] / RestDensity - (_members != null ? _rests[_of[i]] : 1) - _slack;
                if (pressed > 0) _leftOver[_id[i]] = Math.Max(_leftOver[_id[i]], Math.Min(pressed, _byLeaps[i]));
                _byLeaps[i] = 0;
            }

            _besideLeaps.Clear();
            return true;
        }
    }
}
