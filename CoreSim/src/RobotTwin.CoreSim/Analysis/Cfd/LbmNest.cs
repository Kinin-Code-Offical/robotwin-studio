using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [d3-10] Local grid refinement: a fine box nested in a coarse one, its cells half as large and its steps half as long
    /// (acoustic scaling: the lattice velocity is the same in both, the lattice viscosity twice the coarse one). Each coarse
    /// step the fine box takes two; the air entering its faces is the coarse air there, interpolated in space (trilinear)
    /// and in time (between the coarse steps). The body is solid in both; its force is read from the fine box, where its
    /// surface is resolved twice as finely, at a fraction of the cells a uniformly fine box would need.
    /// [iki-yonlu-kutu] The coarse box takes the fine one's air back over the cells it covers (<see cref="Lbm3D.Take"/>): left to its own, the
    /// wake of the coarse body fed the fine box a wind the fine one's body would never have, a plate a quarter too much of it.
    /// </summary>
    public sealed class LbmNest
    {
        /// <summary>The fine box's first cell, in coarse cells (its lower corner sits on that cell's lower corner).</summary>
        public int X0 { get; }

        public int Y0 { get; }
        public int Z0 { get; }

        public Lbm3D Coarse { get; }
        public Lbm3D Fine { get; }

        /// <summary>[hava-kutusu] A finer box again inside the fine one, stepped with it; the body's force is then read there.</summary>
        public LbmNest? Within { get; set; }

        /// <summary>[hava-kutusu] Called before each of the fine box's two steps, with the coarse steps still to go after it (½, 0): where its parts are laid out.</summary>
        public Action<double>? Before { get; set; }

        /// <summary>[hava-kutusu] Called after each of the fine box's steps.</summary>
        public Action? After { get; set; }

        /// <summary>
        /// Nests a fine box of <paramref name="cx"/> × <paramref name="cy"/> × <paramref name="cz"/> coarse cells (twice as
        /// many fine ones each way) at (<paramref name="x0"/>, <paramref name="y0"/>, <paramref name="z0"/>) in
        /// <paramref name="coarse"/>, which keeps its own boundaries and solids. Mark the body in <see cref="Fine"/> too.
        /// </summary>
        public LbmNest(Lbm3D coarse, int x0, int y0, int z0, int cx, int cy, int cz)
        {
            if (x0 < 1 || y0 < 1 || z0 < 1 || x0 + cx > coarse.Nx - 1 || y0 + cy > coarse.Ny - 1 || z0 + cz > coarse.Nz - 1)
                throw new ArgumentException("The fine box must lie inside the coarse one, a cell clear of its faces.");
            Coarse = coarse;
            X0 = x0;
            Y0 = y0;
            Z0 = z0;
            Fine = new Lbm3D(2 * cx, 2 * cy, 2 * cz, 0.5 + 2 * (coarse.Tau - 0.5), coarse.Ux0)
            {
                // a world box's force is over the ambient pressure, in the finer one as well: without it a part standing on the ground, no air
                // under it, was pressed down by the whole of the atmosphere the lattice has
                WorldBox = coarse.WorldBox,
                Smagorinsky = coarse.Smagorinsky, Regularized = coarse.Regularized, Nest = new float[4 * 8 * cx * cy * cz]
            };
            var share = new double[8];
            var at = new int[8];
            for (int z = 0; z < Fine.Nz; z++)
            for (int y = 0; y < Fine.Ny; y++)
            for (int x = 0; x < Fine.Nx; x++)
            {
                Round(x, y, z, at, share, 0);
                double ux = 0, uy = 0, uz = 0, air = 0;
                for (int k = 0; k < 8; k++)
                {
                    if (coarse.Solid[at[k]]) continue;
                    (ux, uy, uz, air) = (ux + share[k] * coarse.Ux[at[k]], uy + share[k] * coarse.Uy[at[k]], uz + share[k] * coarse.Uz[at[k]], air + share[k]);
                }

                if (air > 0) Fine.SetCell(x, y, z, ux / air, uy / air, uz / air);
            }
        }

        /// <summary>
        /// The body's force in coarse lattice units (from the fine box: its lattice force / 4), the mean of the last coarse step's two fine ones
        /// ([hava-ince] a moving wall goes on before the first of them, whose push is not the second's).
        /// </summary>
        public double BodyFx { get; private set; }

        public double BodyFy { get; private set; }
        public double BodyFz { get; private set; }

        /// <summary>The fine cell's index containing coarse position (x, y, z), or −1 outside the fine box.</summary>
        public bool InFine(double x, double y, double z) =>
            x >= X0 && y >= Y0 && z >= Z0 && x < X0 + Fine.Nx / 2 && y < Y0 + Fine.Ny / 2 && z < Z0 + Fine.Nz / 2;

        /// <summary>One coarse step and two fine ones.</summary>
        public void Step()
        {
            if (Coarse.Gpu is { } coarse && Fine.Gpu is { } fine && ReferenceEquals(coarse.Device, fine.Device))
            {
                // [hava-hiz] both on one GPU: the coarse air goes into the finer box there
                coarse.KeepLast();
                Coarse.Step();
                (BodyFx, BodyFy, BodyFz) = (0, 0, 0);
                for (int k = 1; k <= 2; k++)
                {
                    fine.Enter(coarse, X0, Y0, Z0, k / 2.0);
                    FineStep(1 - k / 2.0);
                }

                coarse.Take(fine, X0, Y0, Z0);
                return;
            }

            if (Coarse.Gpu != null) Coarse.LeaveGpu();   // (the finer box could not come along)
            if (_face == null) FindFaces();
            Gather(_before);
            if (_walls) KeepAir();
            Coarse.Step();
            Gather(_after);
            (BodyFx, BodyFy, BodyFz) = (0, 0, 0);
            for (int k = 1; k <= 2; k++)
            {
                FillFaces(k / 2.0);
                FineStep(1 - k / 2.0);
            }

            Coarse.Take(Fine, X0, Y0, Z0);
        }

        private void FineStep(double left)
        {
            Before?.Invoke(left);
            if (Within is { } within)
            {
                within.Step();
                (BodyFx, BodyFy, BodyFz) = (BodyFx + within.BodyFx / 8, BodyFy + within.BodyFy / 8, BodyFz + within.BodyFz / 8);
            }
            else
            {
                Fine.Step();
                // [hava-hiz] (its own TakeForces has them where it sums them)
                if (!Fine.SumsForces) (BodyFx, BodyFy, BodyFz) = (BodyFx + Fine.BodyFx / 8, BodyFy + Fine.BodyFy / 8, BodyFz + Fine.BodyFz / 8);
            }

            After?.Invoke();
        }

        /// <summary>[hava-cerceve] Both boxes' air changes speed by the same (<see cref="Lbm3D.Boost"/>; the lattice's speeds are one in both).</summary>
        public void Boost(double dux, double duy, double duz)
        {
            Coarse.Boost(dux, duy, duz);
            if (Within != null) Within.Boost(dux, duy, duz);
            else Fine.Boost(dux, duy, duz);
        }

        public void Step(int steps)
        {
            for (int i = 0; i < steps; i++) Step();
        }

        // [hava-kutusu] The finer box's outermost cells (_face), the coarse cells round them (_round), which eight of those stand round the place just outside each face
        // cell (_faceFrom) and their shares of it. They stay as they are. The air of the coarse ones is gathered once before their step and once after it: read for each face
        // cell anew, from the box's own fields, it took half as long as the finer box's step.
        private int[]? _face;
        private int[] _round = Array.Empty<int>(), _faceFrom = Array.Empty<int>();
        private double[] _faceShare = Array.Empty<double>(), _before = Array.Empty<double>(), _after = Array.Empty<double>(), _now = Array.Empty<double>();
        private bool _walls;   // some of them are solid

        private void FindFaces()
        {
            int nx = Fine.Nx, ny = Fine.Ny, nz = Fine.Nz, n = 0;
            var face = new int[nx * ny * nz - (nx - 2) * (ny - 2) * (nz - 2)];
            (_faceFrom, _faceShare) = (new int[8 * face.Length], new double[8 * face.Length]);
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x += z == 0 || y == 0 || z == nz - 1 || y == ny - 1 ? 1 : nx - 1)
                {
                    // the air just outside: half a fine cell beyond the face along each axis the cell touches
                    double gx = x + (x == 0 ? -0.5 : x == nx - 1 ? 0.5 : 0), gy = y + (y == 0 ? -0.5 : y == ny - 1 ? 0.5 : 0), gz = z + (z == 0 ? -0.5 : z == nz - 1 ? 0.5 : 0);
                    face[n] = Fine.Index(x, y, z);
                    Round(gx, gy, gz, _faceFrom, _faceShare, 8 * n++);
                }

            var place = new Dictionary<int, int>();
            var round = new List<int>();
            for (int i = 0; i < _faceFrom.Length; i++)
            {
                if (!place.TryGetValue(_faceFrom[i], out int at))
                {
                    place.Add(_faceFrom[i], at = round.Count);
                    round.Add(_faceFrom[i]);
                }

                _faceFrom[i] = at;
            }

            _round = round.ToArray();
            (_before, _after, _now) = (new double[4 * _round.Length], new double[4 * _round.Length], new double[4 * _round.Length]);
            _face = face;
        }

        private void Gather(double[] into)
        {
            float[] rho = Coarse.Rho, ux = Coarse.Ux, uy = Coarse.Uy, uz = Coarse.Uz;
            var solid = Coarse.Solid;
            _walls = false;
            for (int k = 0; k < _round.Length; k++)
            {
                int i = _round[k];
                into[4 * k] = rho[i];
                into[4 * k + 1] = ux[i];
                into[4 * k + 2] = uy[i];
                into[4 * k + 3] = uz[i];
                _walls |= solid[i];
            }
        }

        private float[] _last = Array.Empty<float>();   // the coarse box's ux, uy, uz before its step (kept only where a wall meets the finer box's faces)

        private void KeepAir()
        {
            float[] ux = Coarse.Ux, uy = Coarse.Uy, uz = Coarse.Uz;
            int n = ux.Length;
            if (_last.Length != 3 * n) _last = new float[3 * n];
            Array.Copy(ux, 0, _last, 0, n);
            Array.Copy(uy, 0, _last, n, n);
            Array.Copy(uz, 0, _last, 2 * n, n);
        }

        /// <summary>
        /// [iki-yonlu-kutu] What stands for the air's speed in the solid coarse cell <paramref name="i"/>, corner <paramref name="q"/> of the eight round a place by a wall: the speed of the
        /// two air cells before it, drawn on in a line (over each axis that has them, and the mean). So the two finer cells before the wall carry between them what the coarse one does,
        /// whether its air slides along the wall or comes down to it: brought down to the wall's speed whatever the air did, a quarter of the wind over a floor was lost at the finer box's
        /// face, and heaped up before it once the coarser box knew. None (false): one cell of air alone.
        /// </summary>
        private bool Beyond(int i, int q, double t, out double x, out double y, out double z)
        {
            var c = Coarse;
            int n = c.Solid.Length, layer = c.Nx * c.Ny, count = 0;
            float[] ux = c.Ux, uy = c.Uy, uz = c.Uz;
            (x, y, z) = (0, 0, 0);
            for (int axis = 0; axis < 3; axis++)
            {
                int stride = axis == 0 ? 1 : axis == 1 ? c.Nx : layer, along = axis == 0 ? c.Nx : axis == 1 ? c.Ny : c.Nz, at = axis == 0 ? i % c.Nx : axis == 1 ? i / c.Nx % c.Ny : i / layer;
                int way = (q >> axis & 1) != 0 ? -1 : 1, far = at + 2 * way;
                if (far < 0 || far >= along) continue;
                int a = i + way * stride, b = a + way * stride;
                if (c.Solid[a] || c.Solid[b]) continue;
                x += 2 * Then(ux, 0, a) - Then(ux, 0, b);
                y += 2 * Then(uy, n, a) - Then(uy, n, b);
                z += 2 * Then(uz, 2 * n, a) - Then(uz, 2 * n, b);
                count++;
            }

            if (count == 0) return false;
            (x, y, z) = (x / count, y / count, z / count);
            return true;

            double Then(float[] now, int of, int k) => _last[of + k] + t * (now[k] - _last[of + k]);
        }

        /// <summary>The air just outside the finer box, <paramref name="t"/> of the way from the last coarse step to this one.</summary>
        private void FillFaces(double t)
        {
            var face = _face!;
            for (int k = 0; k < _now.Length; k++) _now[k] = _before[k] + t * (_after[k] - _before[k]);
            if (face.Length < 20000) Part(0, face.Length);   // (less than what sharing it out takes)
            else Parallel.For(0, (face.Length + 4095) / 4096, part => Part(4096 * part, Math.Min(face.Length, 4096 * (part + 1))));

            void Part(int first, int last)
            {
                var nest = Fine.Nest!;
                var now = _now;
                var wall = Coarse.WallVelocity;
                for (int k = first; k < last; k++)
                {
                    var from = new ReadOnlySpan<int>(_faceFrom, 8 * k, 8);
                    var share = new ReadOnlySpan<double>(_faceShare, 8 * k, 8);
                    double rho = 0, ux = 0, uy = 0, uz = 0, air = 0, ws = 0, sx = 0, sy = 0, sz = 0, gx = 0, gy = 0, gz = 0;
                    for (int q = 0; q < 8; q++)
                    {
                        double w = share[q];
                        if (_walls && Coarse.Solid[_round[from[q]]])
                        {
                            if (w == 0) continue;
                            if (Beyond(_round[from[q]], q, t, out double bx, out double by, out double bz))
                            {
                                (gx, gy, gz) = (gx + w * bx, gy + w * by, gz + w * bz);
                                continue;
                            }

                            ws += w;
                            int j = 3 * _round[from[q]];
                            if (wall != null) (sx, sy, sz) = (sx + w * wall[j], sy + w * wall[j + 1], sz + w * wall[j + 2]);
                            continue;   // the coarse body's cells hold no air
                        }

                        var c = new ReadOnlySpan<double>(now, 4 * from[q], 4);
                        rho += w * c[0];
                        ux += w * c[1];
                        uy += w * c[2];
                        uz += w * c[3];
                        air += w;
                    }

                    if (air < 1e-12) (rho, ux, uy, uz) = (1, 0, 0, 0);
                    else
                    {
                        rho /= air;
                        // [zemin-yasasi] with one cell of air alone by the wall its speed comes down to the wall's, as far beyond it as short of it
                        double left = (air - ws) / air;
                        (ux, uy, uz) = (left * ux + 2 * sx + gx, left * uy + 2 * sy + gy, left * uz + 2 * sz + gz);
                    }

                    int i = 4 * face[k];
                    nest[i] = (float)rho;
                    nest[i + 1] = (float)ux;
                    nest[i + 2] = (float)uy;
                    nest[i + 3] = (float)uz;
                }
            }
        }

        /// <summary>The eight coarse cells round fine position (x, y, z) (fine cell coordinates) and their shares of it.</summary>
        private void Round(double x, double y, double z, int[] from, double[] share, int at)
        {
            // fine cell centre (x + ½)/2 in coarse cells from the fine box's corner; coarse cell centres at integer + ½
            double px = X0 + (x + 0.5) / 2 - 0.5, py = Y0 + (y + 0.5) / 2 - 0.5, pz = Z0 + (z + 0.5) / 2 - 0.5;
            int ix = (int)Math.Floor(px), iy = (int)Math.Floor(py), iz = (int)Math.Floor(pz);
            double fx = px - ix, fy = py - iy, fz = pz - iz;
            var c = Coarse;
            for (int k = 0; k < 8; k++)
            {
                int ax = Math.Max(0, Math.Min(c.Nx - 1, ix + (k & 1))), ay = Math.Max(0, Math.Min(c.Ny - 1, iy + ((k >> 1) & 1))), az = Math.Max(0, Math.Min(c.Nz - 1, iz + ((k >> 2) & 1)));
                from[at + k] = c.Index(ax, ay, az);
                share[at + k] = ((k & 1) != 0 ? fx : 1 - fx) * (((k >> 1) & 1) != 0 ? fy : 1 - fy) * (((k >> 2) & 1) != 0 ? fz : 1 - fz);
            }
        }
    }
}
