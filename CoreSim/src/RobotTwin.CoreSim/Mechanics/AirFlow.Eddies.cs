using System;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class AirFlow
    {
        // The eddies too small for the cells are carried with the air as their energy k (m²/s²) and the rate it turns to heat at,
        // ε (m²/s³): the k–ε model (Launder and Spalding 1974). They are fed by the flow's shear and by lighter air under
        // heavier, and mix as ν_t = C_μ·k²/ε. A plume a few cells wide spreads as a turbulent one does by them, and the picture
        // draws them with the size and speed they have. The room's own eddies (a person walking, a radiator) are never still:
        // k₀ and ε₀ far from everything, which is why steam over a cup wavers.

        /// <summary>The eddies' energy (m²/s²) and the rate it turns to heat at (m²/s³), in each cell.</summary>
        internal float[] EddyEnergy => _carried[3];

        internal float[] EddyLoss => _carried[4];

        /// <summary>The still room's: eddies of 2 cm/s that mix as 2 cm²/s.</summary>
        internal double RoomEnergy { get; set; } = 6e-4;

        internal double RoomMixing { get; set; } = 2e-4;

        internal const double Cmu = 0.09;

        /// <summary>
        /// The model's rates of making and losing ε. The first is the one used for round flows, 1.60: the usual 1.44, fitted to
        /// flows along walls, has a round plume take in half as much air again as measured ones do (α 0.165 for 0.10–0.12); this
        /// gives 0.101 (AirFlowTests).
        /// </summary>
        internal double MakeLoss { get; set; } = 1.60;

        internal double LoseLoss { get; set; } = 1.92;

        private double RoomLoss => Cmu * RoomEnergy * RoomEnergy / RoomMixing;

        /// <summary>How far from a wall a cell is, at most (m), 0 where none is beside it: no eddy there is larger than 0.41 of it.</summary>
        internal readonly float[] Near;

        /// <summary>The eddies as the room has them.</summary>
        internal void StillEddies()
        {
            for (int c = 0; c < Length; c++) (_carried[3][c], _carried[4][c]) = ((float)RoomEnergy, (float)RoomLoss);
        }

        /// <summary>What the eddies mix as in each cell (m²/s), and what feeds them: the shear's square and the weight's share.</summary>
        private void Stir(double dt)
        {
            var (ke, el) = (_carried[3], _carried[4]);
            float h = (float)dt, k0 = (float)RoomEnergy, e0 = (float)RoomLoss, c1 = (float)MakeLoss, c2 = (float)LoseLoss;
            float gx = (float)Gravity.X, gy = (float)Gravity.Y, gz = (float)Gravity.Z;
            for (int k = _k0; k <= _k1; k++)
                for (int j = _j0[k]; j <= _j1[k]; j++)
                {
                    int row = At(0, j, k);
                    for (int i = _i0[k]; i <= _i1[k]; i++)
                    {
                        int c = row + i;
                        if (Air[c] == 0) continue;
                        float sxx = (U[c + 1] - U[c]) / Dx[i], syy = (V[c + StrideY] - V[c]) / Dy[j], szz = (W[c + StrideZ] - W[c]) / Dz[k];
                        float sxy = 0, syz = 0, szx = 0, lift = 0;
                        if (i > 1 && j > 1 && k > 1 && i < Nx && j < Ny && k < Nz)
                        {
                            sxy = Across(_u0, c, StrideY, Dy[j], OpenY) + Across(_v0, c, 1, Dx[i], OpenX);
                            syz = Across(_v0, c, StrideZ, Dz[k], OpenZ) + Across(_w0, c, StrideY, Dy[j], OpenY);
                            szx = Across(_w0, c, 1, Dx[i], OpenX) + Across(_u0, c, StrideZ, Dz[k], OpenZ);
                            // lighter air under heavier feeds them
                            lift = gx * Across(Lightness, c, 1, Dx[i], OpenX) + gy * Across(Lightness, c, StrideY, Dy[j], OpenY) + gz * Across(Lightness, c, StrideZ, Dz[k], OpenZ);
                        }

                        float s2 = 2 * (sxx * sxx + syy * syy + szz * szz) + sxy * sxy + syz * syz + szx * szx;
                        float e = Math.Max(1e-8f, ke[c]), l = Math.Max(1e-9f, el[c]);
                        if (Near[c] > 0) l = Math.Max(l, 0.1643f * e * (float)Math.Sqrt(e) / (0.41f * Near[c]));
                        // (an eddy turns no slower than the shear it is in: Durbin's bound)
                        float turn = Math.Min(e / l, 0.6f / ((float)Math.Sqrt(6 * s2) * (float)Cmu * 0.5f + 1e-9f));
                        float mix = (float)Cmu * e * turn;
                        _eddy[c] = mix;
                        float made = mix * s2, up = mix / 0.85f * lift;
                        float gain = made + Math.Max(0, up), rate = l / e;
                        ke[c] = (e + h * (gain + e0)) / (1 + h * (rate + Math.Max(0, -up) / e));
                        el[c] = (l + h * (c1 * rate * gain + c2 * e0 * e0 / k0)) / (1 + h * c2 * rate);
                    }
                }
        }
    }
}
