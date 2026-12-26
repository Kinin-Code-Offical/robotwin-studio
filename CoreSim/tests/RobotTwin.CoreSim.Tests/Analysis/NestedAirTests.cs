using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [hava-testere] [iki-yonlu-kutu] [yan-emis] Thin air in boxes of cells: what the wind does to a body does not hang on whether an even or an odd number of cells lies between it
    /// and the finer box's face, the coarser box has the finer one's air where the two lie over each other, and what a tunnel's open sides draw in does not feed itself.
    /// </summary>
    public class NestedAirTests
    {
        private readonly ITestOutputHelper _out;

        public NestedAirTests(ITestOutputHelper output) => _out = output;

        private const double U = 0.06;

        /// <summary>A cube of <paramref name="d"/> of the finest cells in three boxes of 24 cells each, moved along the wind by <paramref name="shift"/> of them: its drag coefficient at Re 12 000.</summary>
        private static double CubeInThree(int d, int shift, double settles)
        {
            const int N = 24, Boxes = 3;
            var lbm = new List<Lbm3D>();
            var nests = new List<LbmNest>();
            for (int k = 0; k < Boxes; k++)
            {
                double cell = 1 << (Boxes - 1 - k);
                Lbm3D l;
                if (k == 0) l = new Lbm3D(N, N, N, 3 * U * d / cell / 12000 + 0.5, 0) { WorldBox = true, Smagorinsky = Lbm3D.Eddies, Sponge = 2, FarField = LbmFarField.Open, AmbientX = U };
                else
                {
                    var nest = new LbmNest(lbm[k - 1], N / 4, N / 4, N / 4, N / 2, N / 2, N / 2);
                    if (nests.Count > 0) nests[^1].Within = nest;
                    nests.Add(nest);
                    l = nest.Fine;
                }

                l.Settles = settles;
                l.WallDistance = new float[N * N * N];
                double Beyond(int at, double middle) => Math.Abs((at + 0.5 + Lbm3D.Aside - N / 2.0) * cell - middle) - d / 2.0;
                for (int z = 0, i = 0; z < N; z++)
                for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++, i++)
                {
                    double qx = Beyond(x, shift), qy = Beyond(y, 0), qz = Beyond(z, 0), ox = Math.Max(qx, 0), oy = Math.Max(qy, 0), oz = Math.Max(qz, 0);
                    double off = Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0);
                    l.WallDistance[i] = (float)(off / cell);
                    if (!(l.Solid[i] = off < 0)) l.SetCell(x, y, z, U, 0, 0);
                }

                l.Stir(U, new Vec3(1, 1, 1) * (-N * cell / 2), cell, N * (1 << (Boxes - 1)));
                lbm.Add(l);
            }

            lbm[^1].SumsForces = true;
            int pass = (int)(8 * d / U / (1 << (Boxes - 1)));   // the wind goes eight times its length
            nests[0].Step(pass);
            lbm[^1].TakeForces();
            nests[0].Step(pass);
            return lbm[^1].TakeForces().X / (pass * (1 << (Boxes - 1))) / (0.5 * U * U * d * d);
        }

        [Fact]
        public void ACubesDragDoesNotHangOnWhereItStandsInItsBoxes()
        {
            // left to themselves the stresses its corners put wrong went on to the finer box's face, a cell's one way and the next one's the other: 0.97 and 1.20
            double a = CubeInThree(8, 0, 0.04), b = CubeInThree(8, 1, 0.04);
            _out.WriteLine($"Cd {a:F3}, a cell further down the wind {b:F3}");
            Assert.InRange(b / a, 0.93, 1.07);
        }

        [Fact]
        public void TheCoarserBoxHasTheFinerOnesAirWhereTheyLieOverEachOther()
        {
            var coarse = new Lbm3D(20, 16, 16, 0.503, 0) { WorldBox = true, Smagorinsky = Lbm3D.Eddies, FarField = LbmFarField.Open, AmbientX = U };
            for (int z = 0; z < 16; z++)
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 20; x++) coarse.SetCell(x, y, z, U, 0, 0);
            var nest = new LbmNest(coarse, 5, 4, 4, 9, 8, 8);
            for (int z = 6; z < 10; z++)
            for (int y = 6; y < 10; y++)
            for (int x = 6; x < 10; x++) nest.Fine.Solid[nest.Fine.Index(x, y, z)] = true;   // in the finer one alone
            nest.Step(120);
            double most = 0, slowest = 1;
            for (int z = 1; z < 7; z++)
            for (int y = 1; y < 7; y++)
            for (int x = 1; x < 8; x++)
            {
                double rho = 0, ux = 0;
                int n = 0;
                for (int k = 0; k < 8; k++)
                {
                    int j = nest.Fine.Index(2 * x + (k & 1), 2 * y + (k >> 1 & 1), 2 * z + (k >> 2));
                    if (nest.Fine.Solid[j]) continue;
                    (rho, ux, n) = (rho + nest.Fine.Rho[j], ux + nest.Fine.Rho[j] * nest.Fine.Ux[j], n + 1);
                }

                if (n == 0) continue;
                int i = coarse.Index(5 + x, 4 + y, 4 + z);
                most = Math.Max(most, Math.Max(Math.Abs(coarse.Rho[i] - rho / n) / (1.5 * U * U), Math.Abs(coarse.Ux[i] - ux / rho) / U));
                slowest = Math.Min(slowest, coarse.Ux[i] / U);
            }

            _out.WriteLine($"apart by {most:E1} of the wind's; behind the block the coarser box has {slowest:F2} of the wind");
            Assert.True(most < 1e-4);
            Assert.True(slowest < 0.4, "the block stands in the finer box alone, its wake in both");
        }

        [Fact]
        public void NoAirIsLostWhereTheFinerBoxMeetsAFloor()
        {
            // the wind over a floor it slides along: what goes into the finer box's two lowest cells is what the coarser one's lowest has (it was 0.7 of it, and heaped up before the box)
            const int Nx = 40, Ny = 16, Nz = 16;
            var coarse = new Lbm3D(Nx, Ny, Nz, 0.503, 0) { WorldBox = true, Smagorinsky = Lbm3D.Eddies, FarField = LbmFarField.Open, AmbientX = U, SpongeBottom = false };
            for (int z = 0; z < Nz; z++)
            for (int y = 0; y < Ny; y++)
            for (int x = 0; x < Nx; x++)
                if (!(coarse.Solid[coarse.Index(x, y, z)] = z < 2)) coarse.SetCell(x, y, z, U, 0, 0);
            coarse.Floor = (bool[])coarse.Solid.Clone();
            var nest = new LbmNest(coarse, 10, 4, 1, 20, 8, 8);
            var fine = nest.Fine;
            for (int i = 0; i < fine.Solid.Length; i++) fine.Solid[i] = i / (fine.Nx * fine.Ny) < 2;
            fine.Floor = (bool[])fine.Solid.Clone();
            nest.Step(200);
            double into = 0, before = 0;
            for (int y = 2; y < 6; y++)
            {
                before += coarse.Ux[coarse.Index(9, 4 + y, 2)] / 4 / U;
                for (int k = 0; k < 4; k++) into += fine.Ux[fine.Index(0, 2 * y + (k & 1), 2 + (k >> 1))] / 16 / U;
            }

            _out.WriteLine($"by the floor {before:F3} of the wind comes up to the finer box and {into:F3} goes in");
            Assert.InRange(into / before, 0.95, 1.05);
        }

        [Fact]
        public void WhatTheOpenSidesDrawInDoesNotFeedItself()
        {
            // a patch of a side's air on its way in, at half the wind's speed: it came in faster and faster, and a tunnel eight cubes wide blew up at the first eddy that went by
            const int Nx = 60, Ny = 24, Nz = 24;
            var l = new Lbm3D(Nx, Ny, Nz, 0.5002, U) { Smagorinsky = Lbm3D.Eddies, FarField = LbmFarField.Open };
            for (int z = 0; z < Nz; z++)
            for (int y = 0; y < Ny; y++)
            for (int x = 0; x < Nx; x++) l.SetCell(x, y, z, U, 0, z > Nz - 7 && x is > 6 and < 16 && y is > 6 and < 17 ? -0.5 * U : 0);
            double most = 0;
            for (int s = 0; s < 600; s++)
            {
                l.Step();
                if (s % 20 == 19 && s > 100) most = Math.Max(most, l.Uz.Max(v => Math.Abs(v)) / U);
            }

            _out.WriteLine($"the fastest across the wind afterwards: {most:F2} of the wind's speed");
            Assert.InRange(most, 0, 0.5);
        }

        [Fact]
        public void TakingAStressFromTheSpeedsRoundItLeavesTheAirsMassAndMomentum()
        {
            // a closed room, its walls a cell thick, and the air in it going every way: with the whole of each stress taken anew at every step no air is made or lost
            const int N = 21;
            var l = new Lbm3D(N, N, N, 0.5005, 0) { Smagorinsky = Lbm3D.Eddies, Settles = 1 };
            var random = new Random(5);
            for (int z = 0; z < N; z++)
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                if (x == 0 || y == 0 || z == 0 || x == N - 1 || y == N - 1 || z == N - 1) l.Solid[l.Index(x, y, z)] = true;
                else l.SetCell(x, y, z, 0.04 * (random.NextDouble() - 0.5), 0.04 * (random.NextDouble() - 0.5), 0.04 * (random.NextDouble() - 0.5));
            }

            (double Mass, double Energy) Sum()
            {
                double m = 0, e = 0;
                for (int i = 0; i < l.Solid.Length; i++)
                    if (!l.Solid[i]) (m, e) = (m + l.Rho[i], e + l.Rho[i] * (l.Ux[i] * l.Ux[i] + l.Uy[i] * l.Uy[i] + l.Uz[i] * l.Uz[i]) / 2);
                return (m, e);
            }

            for (int i = 0; i < 3; i++) l.Step();
            var first = Sum();
            for (int i = 0; i < 300; i++) l.Step();
            var last = Sum();
            _out.WriteLine($"mass {first.Mass:F4} → {last.Mass:F4}, motion {first.Energy:E2} → {last.Energy:E2}");
            Assert.Equal(1, last.Mass / first.Mass, 5);
            Assert.InRange(last.Energy, 0, first.Energy);
        }

        [Fact]
        public void AirThatStillsItselfIsLeftAsItIs()
        {
            Assert.Equal(0, new Lbm3D(8, 8, 8, 0.56, 0).SettleShare);
            Assert.Equal(0.04, new Lbm3D(8, 8, 8, 0.5 + 1e-7, 0).SettleShare, 5);
        }
    }
}
