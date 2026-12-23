using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [tasiyici] What a rigid gear or belt leans on. A coupling turns a joint's child and leans on its parent, the carrier: a wheel's
    /// gear drive turns the wheel and leans on the steering knuckle the wheel turns in. Where joints hold the carrier in a chain, they
    /// hold it against that lean; the coupling's row counted it as a free body all the same. Its mass 1 / (J·M⁻¹·Jᵀ) was then the
    /// carrier's own, a 2.5 g knuckle's about the axle its hinge forbids it to turn about, and the row's push spun the knuckle until the
    /// chain's turn came again: held without the soft step's give ([sert-bag]), a gear turned the knuckle 3° about the axle.
    /// <para>
    /// The carrier's share of a rigid row is solved through its chain: J·M⁻¹·Jᵀ less yᵀ·y, L·y = C with L the chain's own banded factor
    /// and C what a unit of the row's lean asks of the chain's units (the Schur complement, as the contacts hung from a chain have it,
    /// Mechanics/PhysicsScene.ChainContacts.cs), in a row's mass and in the system of the rigid couplings solved together
    /// (Mechanics/PhysicsScene.CouplingChains.cs); and what each pass leans on a carrier is handed on through the joints at the pass's
    /// end, so what they held stays held. What a coupling turns it turns as before: taken through the chain as well, a belt on a
    /// knuckle that carries a wheel drove a car's mechanism apart as soon as it moved.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>By coupling row: the joint chains its carriers are in (at most two; −1 none) and where its y begins for each.</summary>
        private struct ChainAnswer
        {
            public int K0, At0, K1, At1;
        }

        private ChainAnswer[] _through = Array.Empty<ChainAnswer>();
        private double[] _throughY = Array.Empty<double>();

        /// <summary>How many rows' entries are this substep's (0 before the chains are known), and whether any row leans on a chain.</summary>
        private int _throughRows;

        private bool _throughAny;

        [ThreadStatic] private static List<int>? _handChains;

        /// <summary>Each rigid coupling row's answer from the joint chains its carriers are in, its mass with it, and the coupling chains' systems again.</summary>
        private void CoupleThroughChains()
        {
            _throughRows = 0;
            _throughAny = false;
            if (_couplingCount == 0 || _jointChainCount == 0) return;
            if (_through.Length < _couplingCount) _through = new ChainAnswer[2 * _couplingCount];
            int used = 0;
            for (int i = 0; i < _couplingCount; i++)
            {
                ref var r = ref _couplingRows[i];
                var t = new ChainAnswer { K0 = -1, K1 = -1 };
                double k = r.Own;
                bool rigid = r.Half <= 0 && r.Gamma <= 0 && !r.InChain;   // (play and stretch: a limit and a spring, the soft step's as before)
                for (int m = 0; m < r.Count && rigid && r.Carriers != 0; m++)
                {
                    if ((r.Carriers >> m & 1) == 0) continue;
                    int body = Body(ref r, m);
                    if (body < 0 || !Moves(body)) continue;
                    int c = _chainOfBody[body];
                    if (c < 0 || c == t.K0 || c == t.K1 || t.K1 >= 0 || _jointChains[c].Count == 0) continue;
                    int n = _jointChains[c].Count;
                    if (_throughY.Length < used + n) Array.Resize(ref _throughY, Math.Max(used + n, 2 * _throughY.Length));
                    k -= Answer(ref r, c, used);
                    if (t.K0 < 0) (t.K0, t.At0) = (c, used);
                    else (t.K1, t.At1) = (c, used);
                    used += n;
                }

                _through[i] = t;
                if (t.K0 < 0) continue;
                _throughAny = true;
                r.Mass = k > 1e-9 * r.Own ? 1 / k : 0;   // (nothing left: the joints hold all it would turn)
            }

            _throughRows = _couplingCount;
            if (!_throughAny) return;
            for (int c = 0; c < _chainCount; c++)
            {
                var ch = _chains[c];
                bool any = false;
                for (int p = 0; p < ch.Count && !any; p++) any = _through[ch.Rows[p]].K0 >= 0;
                ch.Plain = !any;
                if (ch.Plain || Factor(ch)) continue;
                ch.Plain = true;   // (the joints hold a row of it altogether: as between free bodies, the passes' way)
                Factor(ch);
            }
        }

        /// <summary>L·y = C for a unit of a row's lean on its carriers in a chain, y kept from <paramref name="at"/>; yᵀ·y.</summary>
        private double Answer(ref CouplingRow r, int chain, int at)
        {
            var ch = _jointChains[chain];
            int n = ch.Count, b = ch.Band, w = b + 1;
            ClearDriven(ch);
            for (int m = 0; m < r.Count; m++)
            {
                int body = Body(ref r, m);
                if ((r.Carriers >> m & 1) == 0 || body < 0 || !Moves(body) || _chainOfBody[body] != chain) continue;
                ref var s = ref _state[body];
                _drivenV[body] += Lin(ref r, m) * s.InvMass;
                _drivenW[body] += s.InvI * Ang(ref r, m);
            }

            var y = _throughY;
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double s = ch.Dropped[i] ? 0 : DrivenRate(ch.Units[i]);
                int from = Math.Max(0, i - b), row = i * w + b - i;
                y[at + i] = (s - BandRows.Dot(ref ch.Factor[row + from], ref y[at + from], i - from)) * ch.Factor[row + i];
                sum += y[at + i] * y[at + i];
            }

            ClearDriven(ch);
            return sum;
        }

        /// <summary>What the joints give back between two rows: yᵢᵀ·yⱼ over the chains both lean on (0 before the chains are known).</summary>
        private double Through(int i, int j)
        {
            if (i >= _throughRows || j >= _throughRows) return 0;
            var a = _through[i];
            var b = _through[j];
            if (a.K0 < 0 || b.K0 < 0) return 0;
            double sum = 0;
            if (a.K0 == b.K0) sum += Dot(a.At0, b.At0, _jointChains[a.K0].Count);
            else if (a.K0 == b.K1) sum += Dot(a.At0, b.At1, _jointChains[a.K0].Count);
            if (a.K1 >= 0 && a.K1 == b.K0) sum += Dot(a.At1, b.At0, _jointChains[a.K1].Count);
            else if (a.K1 >= 0 && a.K1 == b.K1) sum += Dot(a.At1, b.At1, _jointChains[a.K1].Count);
            return sum;

            double Dot(int p, int q, int n)
            {
                double s = 0;
                for (int u = 0; u < n; u++) s += _throughY[p + u] * _throughY[q + u];
                return s;
            }
        }

        /// <summary>What a row's solve leaned on its carriers, to be held by their chains' joints at the pass's end.</summary>
        private void HandOn(int row, double lambda)
        {
            var t = _through[row];
            if (t.K0 < 0) return;
            ref var r = ref _couplingRows[row];
            var chains = _handChains ??= new List<int>(4);
            for (int m = 0; m < r.Count; m++)
            {
                if ((r.Carriers >> m & 1) == 0) continue;
                int body = Body(ref r, m);
                if (body < 0 || !Moves(body)) continue;
                int k = _chainOfBody[body];
                if (k < 0 || k != t.K0 && k != t.K1) continue;
                if (!chains.Contains(k))
                {
                    chains.Add(k);
                    ClearDriven(_jointChains[k]);
                }

                ref var s = ref _state[body];
                _drivenV[body] += Lin(ref r, m) * (lambda * s.InvMass);
                _drivenW[body] += s.InvI * (Ang(ref r, m) * lambda);
            }
        }

        private void HandOnDone()
        {
            var chains = _handChains;
            if (chains == null || chains.Count == 0) return;
            foreach (int k in chains)
                if (_jointChains[k].Count > 0) HoldDriven(_jointChains[k]);
            chains.Clear();
        }
    }
}
