using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [zincir-disli] A gear, a belt or a screw between two joints of one chain is an axis of that chain, like a motor's or a stop's: the
    /// speed at which its two sides pull apart, and what it pushes with at that speed: anything that keeps it at nought (rigid), a
    /// straight line (a stretching belt), or one way only at either flank of its play. On its own it took its parts for free ones, or free but for
    /// what carries them, and the chain took the rest back on its next turn. A 4 g shaft with four 6 g wheels geared to it, a
    /// hundred and fifty times harder to turn than itself, came to them at a sixth of a radian a second a pass, and to a few newtons on a
    /// wheel that bears one.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private const int MostMembers = 4;   // bodies an axis's speed is of

        private sealed partial class JointChain
        {
            public int[] AxisBody = Array.Empty<int>();   // by axis: where each member's speed stands (−1: none that is pushed)
            public double[] AxisJac = Array.Empty<double>();   // and its lines (6)
            public int[] HeldBy = Array.Empty<int>();   // [iki-dayama] by axis: which of its rows it was last held by (NoRow: not looked at yet)
            public bool[] AxisStuck = Array.Empty<bool>();   // by axis: whether the chain's joints hold it altogether, so that no push turns it
            public bool[] AxisFixed = Array.Empty<bool>();   // by axis: whether something nothing pushes takes its share
            public double[] AxisFree = Array.Empty<double>();   // by axis: its speed from the members nothing pushes
        }

        /// <summary>The couplings whose parts are all of one chain, among its axes. Those solved as one train go together or not at all.</summary>
        private void TakeCouplings()
        {
            for (int i = 0; i < _couplingCount; i++)
            {
                if (_chainCount > 0 && _chainOf[i] >= 0) continue;
                if (ChainOf(ref _couplingRows[i]) is var k && k >= 0 && _jointChains[k].AxisCount < MostAxes) TakeCoupling(i, k);
            }

            for (int c = 0; c < _chainCount; c++)
            {
                var train = _chains[c];
                int k = ChainOf(ref _couplingRows[train.Rows[0]]);
                for (int i = 1; i < train.Count && k >= 0; i++)
                    if (ChainOf(ref _couplingRows[train.Rows[i]]) != k) k = -1;
                if (k < 0 || _jointChains[k].AxisCount + train.Count > MostAxes) continue;
                for (int i = 0; i < train.Count; i++) TakeCoupling(train.Rows[i], k);
            }
        }

        /// <summary>
        /// [yalniz-disli] Whether a coupling pushes a part of the chain. In a mechanism in the air, with neither a motor nor anything that touches it, a gear was the only
        /// thing that did, and was still solved beside the chain, its parts taken for free ones: an 80 g part held at both ends kept a fifth of a radian a second
        /// against what held it, more each substep, and after 0.2 s the mechanism flew apart.
        /// </summary>
        private bool PushesChain(ref CouplingRow r, int chain)
        {
            for (int m = 0; m < r.Count; m++)
                if (Body(ref r, m) is int body && Moves(body) && _answerChain[body] == chain) return true;
            return false;
        }

        private int ChainOf(ref CouplingRow r)
        {
            int k = -1;
            for (int m = 0; m < r.Count; m++)
            {
                int body = Body(ref r, m);
                if (!Moves(body)) continue;
                if (!Answers(body) || k >= 0 && _answerChain[body] != k) return -1;
                k = _answerChain[body];
            }

            return k;
        }

        private void TakeCoupling(int row, int chain)
        {
            var ch = _jointChains[chain];
            if (_axisCount == _axes.Length) Array.Resize(ref _axes, 2 * _axes.Length);
            if (ch.Axes.Length == ch.AxisCount) Array.Resize(ref ch.Axes, Math.Max(4, 2 * ch.AxisCount));
            ref var r = ref _couplingRows[row];
            _axes[_axisCount] = new JointAxis { First = -1, Coupling = row + 1, Count = r.Half > 0 && r.Gamma <= 0 ? 2 : 1, Chain = chain, Place = ch.AxisCount };
            ch.Axes[ch.AxisCount++] = _axisCount++;
            r.InChain = true;
        }

        /// <summary>A chain's axes' lines on its bodies, side by side.</summary>
        private void LayAxes(JointChain ch)
        {
            int n = ch.AxisCount;
            Grow(ref ch.AxisBody, MostMembers * n);
            Grow(ref ch.AxisJac, 6 * MostMembers * n);
            Grow(ref ch.AxisFree, n);
            Grow(ref ch.AxisFixed, n);
            for (int a = 0; a < n; a++)
            {
                ref var ax = ref _axes[ch.Axes[a]];
                for (int e = 0; e < MostMembers; e++) ch.AxisBody[MostMembers * a + e] = -1;
                (ch.AxisFree[a], ch.AxisFixed[a]) = (0, false);
                if (ax.Coupling > 0)
                {
                    ref var g = ref _couplingRows[ax.Coupling - 1];
                    ch.AxisFixed[a] = g.Coupling.A.ParentSlot < 0 || g.Coupling.B.ParentSlot < 0;
                    for (int m = 0; m < g.Count; m++) Lay(m, Body(ref g, m), Lin(ref g, m), Ang(ref g, m));
                    continue;
                }

                ref var r = ref _rows[ax.First];
                ch.AxisFixed[a] = r.P < 0;
                Lay(0, r.P, r.LP, r.AP);
                Lay(1, r.C, r.LC, r.AC);

                void Lay(int e, int body, Vec3 l, Vec3 t)
                {
                    if (body < 0) return;
                    int q = MostMembers * a + e, at = 6 * q;
                    var j = ch.AxisJac;
                    (j[at], j[at + 1], j[at + 2], j[at + 3], j[at + 4], j[at + 5]) = (l.X, l.Y, l.Z, t.X, t.Y, t.Z);
                    if (Moves(body)) ch.AxisBody[q] = 6 * _answerAt[body];
                    else
                    {
                        ch.AxisFixed[a] = true;
                        ch.AxisFree[a] += l.Dot(_state[body].V) + t.Dot(_state[body].W);
                    }
                }
            }
        }

        /// <summary>What a coupling pushes with at a speed of its two sides apart; what it pushes with now.</summary>
        private double LawsOfCoupling(int row, Span<AxisLaw> laws, bool useBias, double biasRate)
        {
            ref var r = ref _couplingRows[row];
            var c = r.Coupling;
            const double all = double.PositiveInfinity;
            if (r.Gamma > 0)
            {
                double past = r.Err - Math.Max(-r.Half, Math.Min(r.Half, r.Err));
                laws[0] = new AxisLaw { At = -r.BiasCoef * past, Gamma = r.Gamma, Lo = r.Half > 0 && past <= 0 ? 0 : -all, Hi = r.Half > 0 && past >= 0 ? 0 : all, Push = c.Impulse };
                return c.Impulse;
            }

            if (r.Half <= 0)
            {
                laws[0] = new AxisLaw { At = useBias ? -biasRate * r.Err - r.Aim : 0, Lo = -all, Hi = all, Push = c.Impulse };
                return c.Impulse;
            }

            double low = r.Err + r.Half, high = r.Half - r.Err, aim = useBias ? r.Aim : 0;
            laws[0] = new AxisLaw { At = -(low > 0 ? low / _couplingStep : useBias ? biasRate * low : 0) - aim, Lo = 0, Hi = all, Push = c.Impulse };
            laws[1] = new AxisLaw { At = (high > 0 ? high / _couplingStep : useBias ? biasRate * high : 0) - aim, Lo = -all, Hi = 0, Push = -c.ImpulseHi };
            return c.Impulse - c.ImpulseHi;
        }

        /// <summary>What a coupling was found to push with; by how much more.</summary>
        private double KeepCoupling(int row, ReadOnlySpan<AxisLaw> laws)
        {
            var c = _couplingRows[row].Coupling;
            double had = c.Impulse - c.ImpulseHi;
            c.Impulse = laws[0].Push;
            if (laws.Length > 1) c.ImpulseHi = -laws[1].Push;
            double more = c.Impulse - c.ImpulseHi - had;
            c.StepImpulse += more;
            return more;
        }

        /// <summary>How a coupling goes against a push, as <see cref="Slope"/>.</summary>
        private double SlopeOfCoupling(int row)
        {
            ref var r = ref _couplingRows[row];
            if (r.Half > 0 && r.Coupling.Impulse == r.Coupling.ImpulseHi) return 0;
            return r.Gamma > 0 ? 1 / r.Gamma : double.PositiveInfinity;
        }

        private void PushCoupling(int row, double by)
        {
            ref var r = ref _couplingRows[row];
            r.Coupling.StepImpulse += by;
            if (r.Half > 0 && r.Gamma <= 0 && r.Coupling.ImpulseHi > r.Coupling.Impulse) r.Coupling.ImpulseHi -= by;
            else r.Coupling.Impulse += by;
        }
    }
}
