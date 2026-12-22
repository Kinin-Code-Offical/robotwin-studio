using System;

namespace RobotTwin.CoreSim.Mechanics
{
    // [tarama] The broad phase's order along x and, where x alone keeps too few bodies apart, its bands along y or z.
    //
    // The sweep passes along x and looks at every body whose stretch of x meets the one it is at. In a row of bodies along y
    // that is all of them: 3200 spheres took 69 ms a step along y and 4.3 ms along x. There the bodies are also laid into
    // bands across y (or z), and a body is compared only with those of its own bands. The pairs found, and the order they are
    // tested in, are the sweep's own, so the contacts and the motion come out the same to the last bit.
    public sealed partial class PhysicsScene
    {
        private const int BandsFromBodies = 48, BandsFromLooks = 24;   // so many bodies, and so many looks for each of them
        private const int BandsRetryAfter = 2048, BandsReviewEvery = 8192;   // substeps

        private int[] _swept = Array.Empty<int>();   // the bodies with a shape in the last sweep, by place in the scene
        private int _sweptCount;

        private bool _banded, _notNumber;
        private long _sweeps, _bandsAgainAt, _plainLooks;
        private int _bandCount;
        private int[] _bandStart = Array.Empty<int>();   // where each band's bodies begin in _bandItems (one more at the end)
        private int[] _bandItems = Array.Empty<int>();   // places in the x order, ascending within a band
        private int[] _bandNext = Array.Empty<int>();    // the next of the band's bodies from here on that moves, or the band's end
        private int[] _bandFirst = Array.Empty<int>(), _bandLast = Array.Empty<int>();   // by place in the x order: its bands
        private int[] _bandAt = Array.Empty<int>(), _bandPlace = Array.Empty<int>();     // and where it stands in each of them

        /// <summary>[tarama] Tests: always (true) or never (false) in bands, instead of by the last sweep's looks.</summary>
        internal bool? ForceBands { get; set; }

        /// <summary>[tarama] How many candidates the last substep's sweep looked at.</summary>
        internal long SweepLooks { get; private set; }

        /// <summary>
        /// The bodies with a shape in <see cref="_order"/> by the start of their boxes along x, those that start together by
        /// their place in the scene. The last substep's order is nearly this one's: sorting it again from the scene's order took
        /// the square of the number of bodies.
        /// </summary>
        private int SortAlongX(int count)
        {
            int m = 0;
            bool same = true, number = true;
            for (int i = 0; i < count; i++)
            {
                if (_shapes[i] == null) continue;
                if (m == _swept.Length) Array.Resize(ref _swept, Math.Max(16, m * 2));
                if (m >= _sweptCount || _swept[m] != i) same = false;
                _swept[m++] = i;
                double x = _lo[i].X;
                if (double.IsNaN(x)) number = false;
                _minX[i] = x;
                _still[i] = Bodies[i].IsStatic || Asleep(i);
            }

            if (!same || m != _sweptCount || !number || _notNumber) Array.Copy(_swept, _order, m);
            _sweptCount = m;
            _notNumber = !number;
            for (int i = 1; i < m; i++)
            {
                int key = _order[i];
                double kx = _minX[key];
                int j = i - 1;
                while (j >= 0 && (_minX[_order[j]] > kx || (_minX[_order[j]] == kx && _order[j] > key)))
                {
                    _order[j + 1] = _order[j];
                    j--;
                }

                _order[j + 1] = key;
            }

            return m;
        }

        /// <summary>Whether this substep's sweep goes by bands, from what the last ones looked at; the bands are laid when it does.</summary>
        private void ChooseBands(int m)
        {
            long looked = _narrowMain.Looked;
            foreach (var run in _narrowRuns)
            {
                looked += run.Looked;
                run.Looked = 0;
            }

            _narrowMain.Looked = 0;
            SweepLooks = looked;
            _sweeps++;
            if (ForceBands is { } force) _banded = force;
            else if (m < BandsFromBodies) _banded = false;
            else if (_banded)
            {
                if (looked > _plainLooks / 2)
                {
                    _banded = false;
                    _bandsAgainAt = _sweeps + BandsRetryAfter;
                }
                else if (_sweeps % BandsReviewEvery == 0) _banded = false;   // looked at again along x alone, once
            }
            else if (looked > (long)BandsFromLooks * m && _sweeps >= _bandsAgainAt)
            {
                _plainLooks = looked;
                _banded = true;
            }

            if (_banded && (_notNumber || !LayBands(m)))
            {
                _banded = false;
                _bandsAgainAt = _sweeps + BandsRetryAfter;
            }
        }

        /// <summary>The bodies laid into bands across y or z, whichever they are spread wider over for their size; false when over neither.</summary>
        private bool LayBands(int m)
        {
            var (lowY, widthY, spreadY) = Spread(m, false);
            var (lowZ, widthZ, spreadZ) = Spread(m, true);
            bool z = spreadZ > spreadY;
            double low = z ? lowZ : lowY, width = z ? widthZ : widthY, spread = z ? spreadZ : spreadY;
            if (!(spread >= 3)) return false;
            int bands = (int)Math.Min(m, Math.Ceiling(spread));
            width *= spread / bands;
            if (_bandStart.Length < bands + 1) _bandStart = new int[bands + 1];
            if (_bandFirst.Length < m)
            {
                _bandFirst = new int[_order.Length];
                _bandLast = new int[_order.Length];
                _bandAt = new int[_order.Length];
            }

            Array.Clear(_bandStart, 0, bands + 1);
            int total = 0;
            for (int ii = 0; ii < m; ii++)
            {
                int a = _order[ii];
                double lo = z ? _lo[a].Z : _lo[a].Y, hi = z ? _hi[a].Z : _hi[a].Y;
                if (!(Math.Abs(lo) < 1e12 && Math.Abs(hi) < 1e12)) return false;
                int first = Band(lo), last = Band(hi);
                _bandFirst[ii] = first;
                _bandLast[ii] = last;
                _bandAt[ii] = total;
                total += last - first + 1;
                for (int b = first; b <= last; b++) _bandStart[b + 1]++;
            }

            for (int b = 0; b < bands; b++) _bandStart[b + 1] += _bandStart[b];
            if (_bandItems.Length < total)
            {
                int cap = Math.Max(total, _bandItems.Length * 2);
                _bandItems = new int[cap];
                _bandNext = new int[cap];
                _bandPlace = new int[cap];
            }

            for (int ii = 0; ii < m; ii++)
                for (int b = _bandFirst[ii]; b <= _bandLast[ii]; b++)
                {
                    int k = _bandStart[b]++;   // (the starts run ahead to the next band's: put back below)
                    _bandItems[k] = ii;
                    _bandPlace[_bandAt[ii] + b - _bandFirst[ii]] = k;
                }

            for (int b = bands; b > 0; b--) _bandStart[b] = _bandStart[b - 1];
            _bandStart[0] = 0;
            for (int b = 0; b < bands; b++)
            {
                int next = _bandStart[b + 1];
                for (int k = next - 1; k >= _bandStart[b]; k--) _bandNext[k] = _still[_order[_bandItems[k]]] ? next : next = k;
            }

            _bandCount = bands;
            return true;

            int Band(double u) => Math.Max(0, Math.Min(bands - 1, (int)Math.Floor((u - low) / width)));
        }

        /// <summary>Where the bodies begin along y or z, a band's width for them (twice the size of one, the very large left out), and how many such widths they stretch over.</summary>
        private (double Low, double Width, double Spread) Spread(int m, bool z)
        {
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            for (int ii = 0; ii < m; ii++)
            {
                int a = _order[ii];
                double mid = z ? 0.5 * (_lo[a].Z + _hi[a].Z) : 0.5 * (_lo[a].Y + _hi[a].Y);
                low = Math.Min(low, mid);
                high = Math.Max(high, mid);
            }

            double range = high - low, sum = 0;
            int counted = 0;
            for (int ii = 0; ii < m; ii++)
            {
                int a = _order[ii];
                double size = z ? _hi[a].Z - _lo[a].Z : _hi[a].Y - _lo[a].Y;
                if (!(size < range / 3)) continue;
                sum += size;
                counted++;
            }

            if (counted == 0 || !(range > 0)) return (low, 1, 0);
            double width = Math.Max(2 * sum / counted, 1e-6);
            return (low, width, range / width);
        }

        /// <summary><see cref="SweepFrom"/> by bands: the same pairs, in the same order.</summary>
        private void SweepBands(int ii, double h, NarrowWork? into)
        {
            int a = _order[ii];
            var ba = Bodies[a];
            if (!ba.IsStatic && GroundEnabled && !Asleep(a))
            {
                if (into != null) into.AddOp(a, -1, 0);
                else CollideGroundSoil(a, h);
            }

            double maxX = _hi[a].X;
            var loA = _lo[a];
            var hiA = _hi[a];
            bool stillA = _still[a];
            var groups = _groupOf;
            var groupA = a < groups.Length ? groups[a] : null;
            var work = into ?? _narrowMain;
            int hits = 0, looked = 0, first = _bandFirst[ii], last = _bandLast[ii];
            for (int band = first; band <= last; band++)
            {
                int end = _bandStart[band + 1];
                int k = _bandPlace[_bandAt[ii] + band - first] + 1;
                for (k = Next(k); k < end; k = Next(k + 1))
                {
                    int jj = _bandItems[k];
                    int b = _order[jj];
                    looked++;
                    if (_minX[b] > maxX) break;
                    if (band != first && _bandFirst[jj] < band) continue;   // the two met in an earlier band
                    if (groupA != null && b < groups.Length && ReferenceEquals(groups[b], groupA)) continue;
                    ref var lb = ref _lo[b];
                    ref var hb = ref _hi[b];
                    if ((lb.Y > hiA.Y) | (hb.Y < loA.Y) | (lb.Z > hiA.Z) | (hb.Z < loA.Z)) continue;
                    if (hits == work.Hits.Length) Array.Resize(ref work.Hits, hits * 2);
                    work.Hits[hits++] = jj;
                }

                int Next(int from) => !stillA || from >= end ? from : _bandNext[from];
            }

            work.Looked += looked;
            if (last > first && hits > 1) Array.Sort(work.Hits, 0, hits);   // the bands' finds, back in the x order
            for (int k = 0; k < hits; k++) TryPair(a, ba, _order[work.Hits[k]], h, into);
        }
    }
}
