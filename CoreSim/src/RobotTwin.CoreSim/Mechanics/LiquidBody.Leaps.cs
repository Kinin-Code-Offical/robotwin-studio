using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [altinda-ezilen] A particle freed from an overlap is put where there is room for it beside the wall, water or not. One caught under a block that comes down on the floor of
    /// its glass creeps outward to the block's edge, and there its nearest way out is all at once the block's side: two thirds of a spacing up and as much across, into the water that
    /// stands there. That move is no speed of its own (<see cref="_corr"/>), but what stood on top of one another after it was thrown apart in the next substep, at 2 to 5 m/s: 0.3 to
    /// 4.7 mJ that nobody had given, in half of the glasses something sank in. What it presses together goes as it came instead: from its place, without speed (<see cref="Went"/>).
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>
        /// From how far on being freed is a leap, in spacings: less than that presses nothing together worth the name. [render-patlama] Solved to a tolerance, in a render's shorter
        /// steps, all of it goes off in one of them, and what is pressed less is thrown as fast: from 0.08 to 0.15 alike, at 0.03 and at 0.25 a block that sank threw more.
        /// </summary>
        private const double LeapsFrom = 0.25, LeapsFromToTolerance = 0.1;

        /// <summary>How many rounds move what the leaps pressed together out of the way; twelve do no more.</summary>
        private const int LeapRounds = 6;

        private byte[] _leapt = Array.Empty<byte>();   // by lasting number: 1 where it leapt in this substep or at the last one's end, 2 while anything is left of what that pressed together
        private int _leaps;
        private bool _leapsWent;   // in this substep
        private double[] _aim = Array.Empty<double>(), _goLam = Array.Empty<double>(), _madeWay = Array.Empty<double>(), _pushed = Array.Empty<double>();   // by place
        private double[] _byLeaps = Array.Empty<double>();   // by place: how much denser the leaps beside it make it
        private readonly List<int> _leapers = new List<int>(), _besideLeaps = new List<int>();

        /// <summary>Marks a particle that was freed further than <see cref="LeapsFrom"/>.</summary>
        private void MarkLeap(int i)
        {
            int k = 3 * i, id = _id[i];
            double far = (CompressionTolerance > 0 ? LeapsFromToTolerance : LeapsFrom) * Spacing;
            double x = _corr[k], y = _corr[k + 1], z = _corr[k + 2];
            if (_leapsWent) (x, y, z) = (x - _madeWay[k], y - _madeWay[k + 1], z - _madeWay[k + 2]);   // making way for one is no leap
            if (x * x + y * y + z * z <= far * far || id >= _leapt.Length) return;
            _leapt[id] = 1;
            System.Threading.Interlocked.Increment(ref _leaps);
        }

        /// <summary>Whether anything is left of what leaps pressed together.</summary>
        private bool Pressing(int n)
        {
            for (int i = 0; i < n; i++)
                if (_leapt[_id[i]] == 2 && _leftOver[_id[i]] > 0) return true;
            return false;
        }

        private void Stand(int n)
        {
            if (_aim.Length < n) (_aim, _goLam, _madeWay) = (new double[_x.Length / 3], new double[_x.Length / 3], new double[_x.Length]);
            if (_pushed.Length < _imp.Length) _pushed = new double[_imp.Length];
            Array.Clear(_goLam, 0, n);
            Array.Copy(_p, _madeWay, 3 * n);
            Array.Copy(_imp, _pushed, 3 * Slots * n);
        }

        /// <summary>
        /// [sessiz-birak] What leaps pressed together has gone, in rounds of its own after the substep's: a leap is a move without speed, and so is what makes way for it. It pushes no
        /// wall and leaves the pressure as it was found. Let go with speed, in 20 ms, up to sixty particles on end stood twice as dense as water beside a cup set down in it; in one,
        /// the water a block pressed out from under itself gained 1.4 % of all the energy in its glass within 10 ms.
        /// </summary>
        private void Went(int n)
        {
            for (int k = 0; k < 3 * n; k++) _corr[k] += _madeWay[k] = _p[k] - _madeWay[k];
            Array.Copy(_pushed, _imp, 3 * Slots * n);
            _leapsWent = true;
        }

        /// <summary>
        /// Where particles leapt, what they press together beyond the liquid's own density is left over, for the rounds to leave alone: all of a leaper's own, and of what stands
        /// beside it as much as the leaper adds to it. Called with the densities of the first round.
        /// </summary>
        private void EaseLeaps(int n)
        {
            if (_leaps == 0) return;
            _leaps = 0;
            if (_byLeaps.Length < n) _byLeaps = new double[_x.Length / 3];
            _leapers.Clear();
            for (int i = 0; i < n; i++)
                if (_id[i] < _leapt.Length && _leapt[_id[i]] == 1) _leapers.Add(i);
            void Beside(int j, double share)
            {
                if (_byLeaps[j] == 0) _besideLeaps.Add(j);
                _byLeaps[j] += share;
            }

            foreach (int i in _leapers)
            {
                _leapt[_id[i]] = 2;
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
                if (pressed > 0)
                {
                    _leftOver[_id[i]] = Math.Max(_leftOver[_id[i]], Math.Min(pressed, _byLeaps[i]));
                    _leapt[_id[i]] = 2;
                }

                _byLeaps[i] = 0;
            }

            _besideLeaps.Clear();
        }
    }
}
