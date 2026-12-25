using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [agdali-cozum] The viscosity of a liquid that drags itself along within a substep. Taken in one sweep, each particle was slowed towards where its neighbours had been,
    /// and what it gave them was not what they got: honey between two plates ran four times as fast as it should and hung on them with three times its weight. Here the drag
    /// between the particles, on the walls and on the bodies that give way ([sivi-govde]) is solved as one, by conjugate gradients, with the same share for both of each pair.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>How much of its neighbours' speed a particle may take in one substep before one sweep will not do.</summary>
        private const double OneSweep = 0.05;

        private double[] _dragR = Array.Empty<double>(), _dragZ = Array.Empty<double>(), _dragP = Array.Empty<double>(), _dragQ = Array.Empty<double>(), _dragV = Array.Empty<double>();   // 3 to a particle
        private double[] _dragD = Array.Empty<double>(), _dragW = Array.Empty<double>();   // each one's own share; each slot's
        private double[] _moverR = Array.Empty<double>(), _moverZ = Array.Empty<double>(), _moverP = Array.Empty<double>(), _moverQ = Array.Empty<double>(), _moverY = Array.Empty<double>(), _moverK = Array.Empty<double>();

        /// <summary>The rounds its last thick substep took (0: one sweep did).</summary>
        public int LastDragRounds { get; private set; }

        /// <summary>Whether, at this viscosity (m²/s) and with these eddies, one sweep leaves too much out.</summary>
        private bool Thick(double nu, double h, int n)
        {
            double most = 0;
            for (int i = 0; i < n; i++) most = Math.Max(most, _nut[i]);
            return 4 * h * (nu + most) * WallViscous(0) / (LatticeSum * _s3) > OneSweep;   // (all round a particle: twice what lies beyond a wall)
        }

        /// <summary>v − h·ν∇²v = v*, from <see cref="_vsrc"/> into <see cref="_vsrc"/>; the walls' and the bodies' shares into <see cref="_imp"/>.</summary>
        private void DragAlong(int n, double h, double nu)
        {
            if (_dragD.Length < n)
            {
                int cap = _x.Length / 3;
                (_dragD, _dragW) = (new double[cap], new double[cap * Slots]);
                (_dragR, _dragZ, _dragP, _dragQ, _dragV) = (new double[3 * cap], new double[3 * cap], new double[3 * cap], new double[3 * cap], new double[3 * cap]);
            }

            bool mixed = _members != null;
            double m = Mass, eta2 = 0.01 * _l * _l;
            var v = _vsrc;
            bool ride = PushedOn();
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i, cnt = _nbCount[i], b0 = i * MaxNeighbours;
                    double px = _p[k], py = _p[k + 1], pz = _p[k + 2], rhoi = Math.Max(_rho[i], 1e-9), own = MassOf(i) / m, mine = mixed ? _nus[_of[i]] : nu, film = _pulls ? _film[i] : 1;
                    double diag = own, rx = 0, ry = 0, rz = 0;
                    for (int a = 0; a < cnt; a++)
                    {
                        int j = _nb[b0 + a], kj = 3 * j;
                        double dx = px - _p[kj], dy = py - _p[kj + 1], dz = pz - _p[kj + 2], r2 = dx * dx + dy * dy + dz * dz, r = Math.Sqrt(r2);
                        _nbw[b0 + a] = 0;
                        if (r >= _h || r < 1e-12) continue;
                        // Morris' weight, the same for both: each one's momentum over the other's density, evened
                        double drags = !mixed ? (nu + 0.5 * (_nut[i] + _nut[j])) * (1 / rhoi + 1 / Math.Max(_rho[j], 1e-9))
                            : _of[i] == _of[j] ? own * (mine + 0.5 * (_nut[i] + _nut[j])) * (1 / rhoi + 1 / Math.Max(_rho[j], 1e-9))
                            : own * Between(i, j) / Math.Max(_rho[j], 1e-9) + MassOf(j) / m * Between(j, i) / rhoi;
                        double c = -h * drags * m * (Wd(r) * r) / (r2 + eta2);
                        if (a >= _nbWhole[i]) c *= _nbShows[b0 + a];   // [kenar-gorus]
                        _nbw[b0 + a] = c;
                        diag += c;
                        rx += c * (v[kj] - v[k]);
                        ry += c * (v[kj + 1] - v[k + 1]);
                        rz += c * (v[kj + 2] - v[k + 2]);
                    }

                    for (int s = 0; s < Slots; s++)
                    {
                        int ws = i * Slots + s;
                        _dragW[ws] = 0;
                        if (_wb[ws] == -1) continue;
                        double c = own * h * 2 * film * (mine * WallStill(_wd[ws]) + _nut[i] * WallViscous(_wd[ws])) / (LatticeSum * _s3);
                        _dragW[ws] = c;
                        diag += c;
                        rx += c * (_wv[3 * ws] - v[k]);
                        ry += c * (_wv[3 * ws + 1] - v[k + 1]);
                        rz += c * (_wv[3 * ws + 2] - v[k + 2]);
                    }

                    _dragD[i] = diag;
                    (_dragV[k], _dragV[k + 1], _dragV[k + 2]) = (v[k], v[k + 1], v[k + 2]);
                    (_dragR[k], _dragR[k + 1], _dragR[k + 2]) = (rx, ry, rz);
                    (_dragZ[k], _dragZ[k + 1], _dragZ[k + 2]) = (_dragP[k], _dragP[k + 1], _dragP[k + 2]) = (rx / diag, ry / diag, rz / diag);
                }
            });

            if (ride) DragOnMovers(v);
            double gone = 0, least = 1e-3 * 9.81 * h;
            for (int k = 0; k < 3 * n; k++) gone += _dragR[k] * _dragZ[k];
            for (int k = 0; k < 6 * _moving && ride; k++) gone += _moverR[k] * _moverZ[k];
            // until a thousandth of the drag is left, or of what a substep of gravity gives
            double enough = Math.Max(1e-6 * gone, n * least * least * 1e-2);
            LastDragRounds = 0;
            for (int round = 0; round < 80 && gone > enough; round++)
            {
                LastDragRounds = round + 1;
                For(n, (from, to) =>
                {
                    for (int i = from; i < to; i++)
                    {
                        int k = 3 * i, b0 = i * MaxNeighbours, end = b0 + _nbCount[i];
                        double qx = _dragD[i] * _dragP[k], qy = _dragD[i] * _dragP[k + 1], qz = _dragD[i] * _dragP[k + 2];
                        for (int a = b0; a < end; a++)
                        {
                            double c = _nbw[a];
                            if (c == 0) continue;
                            int kj = 3 * _nb[a];
                            qx -= c * _dragP[kj];
                            qy -= c * _dragP[kj + 1];
                            qz -= c * _dragP[kj + 2];
                        }

                        (_dragQ[k], _dragQ[k + 1], _dragQ[k + 2]) = (qx, qy, qz);
                    }
                });
                if (ride) MoversDrag();
                double all = 0;
                for (int k = 0; k < 3 * n; k++) all += _dragP[k] * _dragQ[k];
                for (int k = 0; k < 6 * _moving && ride; k++) all += _moverP[k] * _moverQ[k];
                if (!(all > 0)) break;
                double by = gone / all, left = 0;
                For(n, (from, to) =>
                {
                    for (int i = from; i < to; i++)
                        for (int k = 3 * i; k < 3 * i + 3; k++)
                        {
                            v[k] += by * _dragP[k];
                            _dragR[k] -= by * _dragQ[k];
                            _dragZ[k] = _dragR[k] / _dragD[i];
                        }
                });
                if (ride) MoversTake(by);
                for (int k = 0; k < 3 * n; k++) left += _dragR[k] * _dragZ[k];
                for (int k = 0; k < 6 * _moving && ride; k++) left += _moverR[k] * _moverZ[k];
                double on = left / gone;
                gone = left;
                if (gone <= enough) break;
                For(n, (from, to) =>
                {
                    for (int k = 3 * from; k < 3 * to; k++) _dragP[k] = _dragZ[k] + on * _dragP[k];
                });
                for (int k = 0; k < 6 * _moving && ride; k++) _moverP[k] = _moverZ[k] + on * _moverP[k];
            }

            if (ride) MoversFaces();
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i;
                    // it has gone as fast as its viscosity lets it, not as it would have without: moved before it, a stiff liquid ran on by g·h
                    double ux = h * (v[k] - _dragV[k]), uy = h * (v[k + 1] - _dragV[k + 1]), uz = h * (v[k + 2] - _dragV[k + 2]);
                    (_p[k], _p[k + 1], _p[k + 2]) = (_p[k] + ux, _p[k + 1] + uy, _p[k + 2] + uz);
                    for (int s = 0; s < Slots; s++)
                    {
                        int ws = i * Slots + s, t = 3 * ws;
                        if (_wb[ws] == -1) continue;
                        double d = _wd[ws] + _wn[t] * ux + _wn[t + 1] * uy + _wn[t + 2] * uz;
                        if (d < _touch && d < _wd[ws])   // (kept off the wall, for no push: the next substep finds what it takes)
                        {
                            double off = Math.Min(_touch, _wd[ws]) - d;
                            (_p[k], _p[k + 1], _p[k + 2]) = (_p[k] + off * _wn[t], _p[k + 1] + off * _wn[t + 1], _p[k + 2] + off * _wn[t + 2]);
                        }

                        if (_dragW[ws] == 0) continue;
                        // [enerji-momentum] what each wall dragged the liquid by, it is dragged by
                        double by = h * _dragW[ws] * m / MassOf(i);
                        _imp[t] += by * (_wv[t] - v[k]);
                        _imp[t + 1] += by * (_wv[t + 1] - v[k + 1]);
                        _imp[t + 2] += by * (_wv[t + 2] - v[k + 2]);
                    }
                }
            });
        }

        // ------------------------------------------------------------------ the bodies in it: six unknowns each, of unit mass (Mover.Root), what holds them taken out

        /// <summary>The movers' faces at the speed all the pushes so far bring them to.</summary>
        private bool PushedOn()
        {
            bool ride = false;
            if (_moving == 0) return false;
            PushMovers();
            FindHolds();
            int size = 6 * _moving;
            if (_moverR.Length < size) (_moverR, _moverZ, _moverP, _moverQ, _moverY, _moverK) = (new double[2 * size], new double[2 * size], new double[2 * size], new double[2 * size], new double[2 * size], new double[12 * size]);
            Array.Clear(_moverY, 0, size);
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                if (!m.Gives || m.Slots.Count == 0) continue;
                ride = true;
                foreach (int ws in m.Slots)
                {
                    int t = 3 * ws, b = _wb[ws];
                    var body = _near[b];
                    var at = FaceAt(ws);
                    var v = body.Velocity + body.AngularVelocity.Cross(at - _now[b].X) + m.V + m.W.Cross(at - CentreBy(b, m));
                    (_wv[t], _wv[t + 1], _wv[t + 2]) = (v.X, v.Y, v.Z);
                }
            }

            return ride;
        }

        private Vec3 FaceAt(int ws)
        {
            int k = 3 * (ws / Slots), t = 3 * ws;
            return new Vec3(_p[k] - _wn[t] * _wd[ws], _p[k + 1] - _wn[t + 1] * _wd[ws], _p[k + 2] - _wn[t + 2] * _wd[ws]);
        }

        /// <summary>How six unit speeds of a mover move its face at a slot: three rows of six.</summary>
        private void FaceBy(Mover m, int ws, Span<double> rows)
        {
            double root = Math.Sqrt(Mass / m.Mass), turns = Math.Sqrt(Mass);
            var arm = FaceAt(ws) - CentreBy(_wb[ws], m);
            for (int c = 0; c < 3; c++)
            {
                var turn = new Vec3(m.Root[0, c], m.Root[1, c], m.Root[2, c]) * turns;
                var goes = turn.Cross(arm);
                (rows[c], rows[6 + c], rows[12 + c]) = (c == 0 ? root : 0, c == 1 ? root : 0, c == 2 ? root : 0);
                (rows[c + 3], rows[9 + c], rows[15 + c]) = (goes.X, goes.Y, goes.Z);
            }
        }

        private static void Unhold(Mover m, Span<double> y)
        {
            for (int k = 0; k < m.Holds; k++)
            {
                Vec3 a = m.HoldA[k], b = m.HoldB[k];
                double d = y[0] * a.X + y[1] * a.Y + y[2] * a.Z + y[3] * b.X + y[4] * b.Y + y[5] * b.Z;
                (y[0], y[1], y[2]) = (y[0] - d * a.X, y[1] - d * a.Y, y[2] - d * a.Z);
                (y[3], y[4], y[5]) = (y[3] - d * b.X, y[4] - d * b.Y, y[5] - d * b.Z);
            }
        }

        /// <summary>What the liquid at speeds v drags the movers by, and how much more it takes for each of them to go faster (the solve's first round).</summary>
        private void DragOnMovers(double[] v)
        {
            Span<double> rows = stackalloc double[18], y = stackalloc double[6];
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                var k = _moverK.AsSpan(36 * g, 36);
                k.Clear();
                y.Clear();
                if (m.Gives)
                    foreach (int ws in m.Slots)
                    {
                        double c = _dragW[ws];
                        if (c == 0) continue;
                        FaceBy(m, ws, rows);
                        int i = 3 * (ws / Slots), t = 3 * ws;
                        double dx = v[i] - _wv[t], dy = v[i + 1] - _wv[t + 1], dz = v[i + 2] - _wv[t + 2];
                        for (int a = 0; a < 6; a++)
                        {
                            y[a] += c * (rows[a] * dx + rows[6 + a] * dy + rows[12 + a] * dz);
                            for (int b = 0; b < 6; b++) k[6 * a + b] += c * (rows[a] * rows[b] + rows[6 + a] * rows[6 + b] + rows[12 + a] * rows[12 + b]);
                        }
                    }

                Unhold(m, y);
                y.CopyTo(_moverR.AsSpan(6 * g, 6));
                EaseMover(g);
                _moverZ.AsSpan(6 * g, 6).CopyTo(_moverP.AsSpan(6 * g, 6));
            }
        }

        /// <summary>z of (1 + k)·z = r for one mover.</summary>
        private void EaseMover(int g)
        {
            Span<double> k = stackalloc double[36], z = _moverZ.AsSpan(6 * g, 6);
            _moverK.AsSpan(36 * g, 36).CopyTo(k);
            _moverR.AsSpan(6 * g, 6).CopyTo(z);
            for (int a = 0; a < 6; a++) k[7 * a] += 1;
            if (!LiquidPushes.Solve(k, z)) _moverR.AsSpan(6 * g, 6).CopyTo(z);
            Unhold(_movers[g], z);
        }

        /// <summary>The movers' part of the solve's operator: q of the liquid less what their faces going p do to it, and their own q.</summary>
        private void MoversDrag()
        {
            Span<double> rows = stackalloc double[18], q = stackalloc double[6];
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                var p = _moverP.AsSpan(6 * g, 6);
                p.CopyTo(q);
                if (m.Gives)
                    foreach (int ws in m.Slots)
                    {
                        double c = _dragW[ws];
                        if (c == 0) continue;
                        FaceBy(m, ws, rows);
                        int i = 3 * (ws / Slots);
                        for (int r = 0; r < 3; r++)
                        {
                            double goes = 0;
                            for (int a = 0; a < 6; a++) goes += rows[6 * r + a] * p[a];
                            _dragQ[i + r] -= c * goes;
                            double d = c * (goes - _dragP[i + r]);
                            for (int a = 0; a < 6; a++) q[a] += rows[6 * r + a] * d;
                        }
                    }

                Unhold(m, q);
                q.CopyTo(_moverQ.AsSpan(6 * g, 6));
            }
        }

        private void MoversTake(double by)
        {
            for (int k = 0; k < 6 * _moving; k++)
            {
                _moverY[k] += by * _moverP[k];
                _moverR[k] -= by * _moverQ[k];
            }

            for (int g = 0; g < _moving; g++) EaseMover(g);
        }

        /// <summary>The movers' faces at the speed the drag left them.</summary>
        private void MoversFaces()
        {
            Span<double> rows = stackalloc double[18];
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                if (!m.Gives) continue;
                foreach (int ws in m.Slots)
                {
                    FaceBy(m, ws, rows);
                    for (int r = 0; r < 3; r++)
                        for (int a = 0; a < 6; a++) _wv[3 * ws + r] += rows[6 * r + a] * _moverY[6 * g + a];
                }
            }
        }
    }
}
