using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Compute;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Render;

namespace RobotWin.Studio.Tests
{
    /// <summary>
    /// [per-gpu] The airflow's step on the GPU (Render/GpuComputeDevice.cs; Windows' WARP where there is no card) gives what the
    /// CPU's gives, rule by rule: the wind tunnel with curved walls and two parts over a sliding floor, the world box in wind with
    /// a moving block, a propeller disc and a shifted box, the pressure faces, and a nested fine box. Single precision against
    /// the CPU's double sums: the fields within 0.1 % of the fastest air, the forces within 0.5 %.
    /// </summary>
    [Collection("Gpu")]   // the core's GPU provider is one for the whole process: the tests that set it run one after another
    public class GpuAirTests
    {
        private static GpuComputeDevice? Device() =>
            OperatingSystem.IsWindows() ? GpuComputeDevice.TryCreate() ?? GpuComputeDevice.TryCreate(warp: true) : null;

        private static void Same(Lbm3D cpu, Lbm3D gpu, string what)
        {
            double top = 1e-9, worst = 0, rho = 0;
            for (int i = 0; i < cpu.Ux.Length; i++)
            {
                if (cpu.Solid[i]) continue;
                top = Math.Max(top, Math.Sqrt(cpu.Ux[i] * cpu.Ux[i] + cpu.Uy[i] * cpu.Uy[i] + cpu.Uz[i] * cpu.Uz[i]));
                worst = Math.Max(worst, Math.Max(Math.Abs(cpu.Ux[i] - gpu.Ux[i]), Math.Max(Math.Abs(cpu.Uy[i] - gpu.Uy[i]), Math.Abs(cpu.Uz[i] - gpu.Uz[i]))));
                rho = Math.Max(rho, Math.Abs(cpu.Rho[i] - gpu.Rho[i]));
            }

            Assert.True(worst / top < 1e-3, $"{what}: hız farkı en hızlı havanın {worst / top:P3}'i");
            Assert.True(rho < 1e-4, $"{what}: yoğunluk farkı {rho:G3}");
            double f = Math.Sqrt(cpu.BodyFx * cpu.BodyFx + cpu.BodyFy * cpu.BodyFy + cpu.BodyFz * cpu.BodyFz);
            double df = Math.Sqrt(Math.Pow(cpu.BodyFx - gpu.BodyFx, 2) + Math.Pow(cpu.BodyFy - gpu.BodyFy, 2) + Math.Pow(cpu.BodyFz - gpu.BodyFz, 2));
            if (f > 1e-6) Assert.True(df / f < 5e-3, $"{what}: kuvvet {cpu.BodyFx:G5}, {cpu.BodyFy:G5}, {cpu.BodyFz:G5} / GPU {gpu.BodyFx:G5}, {gpu.BodyFy:G5}, {gpu.BodyFz:G5}");
            Assert.Equal(cpu.PieceForce.Length, gpu.PieceForce.Length);
            for (int k = 0; k < cpu.PieceForce.Length; k += 6)
            {
                double pf = Math.Sqrt(cpu.PieceForce[k] * cpu.PieceForce[k] + cpu.PieceForce[k + 1] * cpu.PieceForce[k + 1] + cpu.PieceForce[k + 2] * cpu.PieceForce[k + 2]);
                for (int a = 0; a < 3; a++)
                    Assert.True(Math.Abs(cpu.PieceForce[k + a] - gpu.PieceForce[k + a]) <= 5e-3 * pf + 1e-7, $"{what}: parça {k / 6} kuvveti {cpu.PieceForce[k + a]:G5} / {gpu.PieceForce[k + a]:G5}");
                double pm = Math.Sqrt(cpu.PieceForce[k + 3] * cpu.PieceForce[k + 3] + cpu.PieceForce[k + 4] * cpu.PieceForce[k + 4] + cpu.PieceForce[k + 5] * cpu.PieceForce[k + 5]);
                for (int a = 3; a < 6; a++)
                    Assert.True(Math.Abs(cpu.PieceForce[k + a] - gpu.PieceForce[k + a]) <= 5e-3 * pm + 1e-6, $"{what}: parça {k / 6} momenti {cpu.PieceForce[k + a]:G5} / {gpu.PieceForce[k + a]:G5}");
            }
        }

        private static void Run(Func<Lbm3D> make, int steps, string what, Action<Lbm3D, int>? between = null, int batch = 1)
        {
            using var device = Device();
            if (device == null) return;   // no Direct3D 11 here (Linux): nothing to compare
            var cpu = make();
            var gpu = make();
            Assert.True(gpu.UseGpu(device), what + ": GPU açılmadı: " + gpu.GpuProblem);
            try
            {
                for (int s = 0; s < steps; s += batch)
                {
                    between?.Invoke(cpu, s);
                    between?.Invoke(gpu, s);
                    cpu.Step(batch);
                    gpu.Step(batch);
                }

                Assert.Equal(cpu.Steps, gpu.Steps);
                Same(cpu, gpu, what);
            }
            finally
            {
                gpu.LeaveGpu();
            }
        }

        /// <summary>The ray from node (x, y, z) along link q meets the sphere at this fraction of the link, or NaN.</summary>
        private static double SphereFraction(int x, int y, int z, int q, double cx, double cy, double cz, double r)
        {
            double dx = Lbm3D.Cx[q], dy = Lbm3D.Cy[q], dz = Lbm3D.Cz[q];
            double px = x - cx, py = y - cy, pz = z - cz;
            double a = dx * dx + dy * dy + dz * dz, b = 2 * (dx * px + dy * py + dz * pz), c = px * px + py * py + pz * pz - r * r;
            double disc = b * b - 4 * a * c;
            if (disc < 0) return double.NaN;
            double t = (-b - Math.Sqrt(disc)) / (2 * a);
            return t > 0 && t <= 1 ? t : double.NaN;
        }

        [Fact]
        public void TheWindTunnelWithCurvedWallsAndTwoPartsMatchesTheCpu()
        {
            const double cx = 14, cy = 12, cz = 12, r = 4.5;
            Run(() =>
            {
                var l = new Lbm3D(48, 24, 24, 0.6, 0.05) { Sponge = 4, SpongeViscosity = 0.05, FloorSlip = true, SpongeBottom = false };
                var owner = new int[l.Solid.Length];
                for (int z = 0; z < l.Nz; z++)
                for (int y = 0; y < l.Ny; y++)
                for (int x = 0; x < l.Nx; x++)
                {
                    int i = l.Index(x, y, z);
                    bool s = (x - cx) * (x - cx) + (y - cy) * (y - cy) + (z - cz) * (z - cz) < r * r;
                    l.Solid[i] = s;
                    owner[i] = s ? (x < cx ? 0 : 1) : -1;
                }

                l.Owner = owner;
                l.Pieces = 2;
                l.SetWallFractions((x, y, z, q) => SphereFraction(x, y, z, q, cx, cy, cz, r));
                return l;
            }, 150, "rüzgâr tüneli, kaygan zemin");
        }

        [Fact]
        public void TheWorldBoxInWindWithAMovingBlockADiscAndAShiftMatchesTheCpu()
        {
            // The box starts in still air: a face blends ambient and edge air through a still edge, so single and double precision
            // take no different sides there (with a switch on the sign they parted by up to 4 %).
            const int nx = 32, ny = 24, nz = 20;
            bool Block(int x, int y, int z, int at) => x >= at && x <= at + 4 && y >= 8 && y <= 14 && z >= 7 && z <= 12;
            Run(() =>
            {
                var l = new Lbm3D(nx, ny, nz, 0.58, 0)
                {
                    WorldBox = true, AmbientX = 0.03, Sponge = 3,
                    WallVelocity = new float[3 * nx * ny * nz], WallDistance = new float[nx * ny * nz], ForceMask = new bool[nx * ny * nz],
                    Owner = new int[nx * ny * nz], Pieces = 1
                };
                for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int i = l.Index(x, y, z);
                    l.Solid[i] = Block(x, y, z, 10);
                    l.ForceMask[i] = l.Solid[i];
                    l.Owner[i] = l.Solid[i] ? 0 : -1;
                    l.WallVelocity[3 * i] = l.Solid[i] ? 0.02f : 0;
                    // the block's signed distance: + in the air, − inside
                    double ox = Math.Max(10 - 0.5 - x, x - (14 + 0.5)), oy = Math.Max(8 - 0.5 - y, y - (14 + 0.5)), oz = Math.Max(7 - 0.5 - z, z - (12 + 0.5));
                    l.WallDistance[i] = (float)Math.Max(ox, Math.Max(oy, oz));
                }

                return l;
            }, 220, "dünya kutusu", (l, s) =>
            {
                l.AddMomentum(l.Index(22, 12, 10), 0.002, 0, 0.001);
                l.AddMomentum(l.Index(22, 13, 10), 0.002, 0, 0.001);
                if (s == 40)
                {
                    // the block moves a cell along x: the cells it leaves are filled from the air round them, all together
                    var left = new List<int>();
                    for (int z = 0; z < nz; z++)
                    for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        int i = l.Index(x, y, z);
                        bool now = Block(x, y, z, 11);
                        if (l.Solid[i] && !now) left.Add(i);
                        else if (now) l.Solid[i] = true;
                        l.ForceMask![i] = now;
                        l.Owner![i] = now ? 0 : -1;
                        l.WallVelocity![3 * i] = now ? 0.02f : 0;
                    }

                    foreach (int i in left) l.Uncover(i, 0.02, 0, 0);
                    foreach (int i in left) l.Solid[i] = false;

                    l.SetCell(25, 4, 12, 0.01, 0.005, 0);
                }

                if (s == 20)
                {
                    // [hava-cerceve] the box goes faster along x: all its air slower by as much
                    l.Boost(-0.01, 0, 0.002);
                    l.AmbientX -= 0.01;
                    l.AmbientZ += 0.002;
                }

                if (s == 80)
                {
                    l.AmbientY = 0.01;
                    l.Shift(1, 0, 0);
                }
            });
        }

        /// <summary>[zemin-yasasi] A block on a floor that goes under it, the floor's drag the wall law's.</summary>
        [Fact]
        public void ABlockOnAMovingFloorMatchesTheCpu()
        {
            const int nx = 40, ny = 24, nz = 20;
            Run(() =>
            {
                int n = nx * ny * nz;
                var l = new Lbm3D(nx, ny, nz, 0.502, 0) { WorldBox = true, AmbientX = -0.05, Smagorinsky = 0.17, Sponge = 3, WallVelocity = new float[3 * n], WallDistance = new float[n], ForceMask = new bool[n], Floor = new bool[n] };
                for (int i = 0; i < n; i++)
                {
                    int x = i % nx, y = i / nx % ny, z = i / (nx * ny);
                    bool block = x >= 18 && x < 25 && y >= 9 && y < 15 && z < 8, floor = z < 2;
                    l.SetCell(x, y, z, -0.05, 0, 0);
                    l.Solid[i] = block || floor;
                    l.Floor[i] = floor;
                    l.ForceMask[i] = block && !floor;
                    if (floor) l.WallVelocity[3 * i] = -0.05f;
                    double box = Math.Max(Math.Max(18 - x - 0.5, x + 0.5 - 25), Math.Max(Math.Max(9 - y - 0.5, y + 0.5 - 15), z + 0.5 - 8));
                    l.WallDistance[i] = (float)Math.Min(box, z + 0.5 - 2);
                }

                return l;
            }, 60, "zemin");
        }

        [Fact]
        public void ThePressureFacesAcrossAPeriodicCylinderMatchTheCpu()
        {
            Run(() =>
            {
                var l = new Lbm3D(32, 20, 16, 0.62, 0)
                {
                    InletDensity = 1.006, OutletDensity = 0.994, PeriodicZ = true, FarField = LbmFarField.Open, Regularized = false, Smagorinsky = 0
                };
                for (int z = 0; z < l.Nz; z++)
                for (int y = 0; y < l.Ny; y++)
                for (int x = 0; x < l.Nx; x++)
                    l.Solid[l.Index(x, y, z)] = (x - 10) * (x - 10) + (y - 10) * (y - 10) < 9;
                return l;
            }, 160, "basınç yüzleri", batch: 8);
        }

        [Fact]
        public void TheSidePressureFacesAndTheVelocityInletMatchTheCpu()
        {
            Run(() =>
            {
                var l = new Lbm3D(24, 20, 16, 0.6, 0.03)
                {
                    YMinDensity = 1.003, YMaxDensity = 0.997, ZMinDensity = 1.0, ZMaxDensity = 1.0
                };
                for (int z = 6; z < 10; z++)
                for (int y = 8; y < 12; y++)
                for (int x = 8; x < 12; x++)
                    l.Solid[l.Index(x, y, z)] = true;
                return l;
            }, 120, "yan basınç yüzleri");
        }

        [Fact]
        public void ANestedFineBoxMatchesTheCpu()
        {
            using var device = Device();
            if (device == null) return;
            LbmNest Make()
            {
                var coarse = new Lbm3D(40, 24, 24, 0.6, 0.04) { Sponge = 3 };
                for (int z = 0; z < coarse.Nz; z++)
                for (int y = 0; y < coarse.Ny; y++)
                for (int x = 0; x < coarse.Nx; x++)
                    coarse.Solid[coarse.Index(x, y, z)] = (x - 15.5) * (x - 15.5) + (y - 11.5) * (y - 11.5) + (z - 11.5) * (z - 11.5) < 6.25;
                var nest = new LbmNest(coarse, 10, 6, 6, 12, 12, 12);
                var fine = nest.Fine;
                for (int z = 0; z < fine.Nz; z++)
                for (int y = 0; y < fine.Ny; y++)
                for (int x = 0; x < fine.Nx; x++)
                {
                    double px = 10 + (x + 0.5) / 2 - 15.5 - 0.5, py = 6 + (y + 0.5) / 2 - 11.5 - 0.5, pz = 6 + (z + 0.5) / 2 - 11.5 - 0.5;
                    fine.Solid[fine.Index(x, y, z)] = px * px + py * py + pz * pz < 6.25;
                }

                return nest;
            }

            var cpu = Make();
            var gpu = Make();
            Assert.True(gpu.Coarse.UseGpu(device), gpu.Coarse.GpuProblem);
            Assert.True(gpu.Fine.UseGpu(device), gpu.Fine.GpuProblem);
            try
            {
                cpu.Step(60);
                gpu.Step(60);
                Same(cpu.Coarse, gpu.Coarse, "iç içe: kaba kutu");
                Same(cpu.Fine, gpu.Fine, "iç içe: ince kutu");
            }
            finally
            {
                gpu.Coarse.LeaveGpu();
                gpu.Fine.LeaveGpu();
            }
        }

        /// <summary>A device that counts the bytes read back from it.</summary>
        private sealed class Counted : IGpuDevice
        {
            private readonly IGpuDevice _inner;

            public Counted(IGpuDevice inner) => _inner = inner;

            public long Back { get; set; }

            public string Name => _inner.Name;

            public IGpuBuffer CreateBuffer(int count, int stride) => _inner.CreateBuffer(count, stride);

            public IGpuKernel CreateKernel(string source, string entry) => _inner.CreateKernel(source, entry);

            public void Dispatch(IGpuKernel kernel, int groupsX, int groupsY, int groupsZ, ReadOnlySpan<byte> constants, params IGpuBuffer[] buffers) =>
                _inner.Dispatch(kernel, groupsX, groupsY, groupsZ, constants, buffers);

            public void Upload<T>(IGpuBuffer buffer, ReadOnlySpan<T> data, int start = 0) where T : unmanaged => _inner.Upload(buffer, data, start);

            public void Download<T>(IGpuBuffer buffer, Span<T> data, int start = 0) where T : unmanaged
            {
                Back += data.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
                _inner.Download(buffer, data, start);
            }

            public void Dispose() => _inner.Dispose();
        }

        /// <summary>
        /// [hava-hiz] Two nested boxes on one card keep their air there: a moving slab runs through the finer one's side, the box changes speed, a disc
        /// pushes and cells are left, each step the CPU's, while only the forces come back until somebody reads the air.
        /// </summary>
        [Fact]
        public void NestedBoxesKeepTheirAirOnTheCardUntilItIsRead()
        {
            using var card = Device();
            if (card == null) return;
            var device = new Counted(card);
            LbmNest Make()
            {
                var coarse = new Lbm3D(36, 24, 24, 0.55, 0) { Sponge = 3, WorldBox = true, FarField = LbmFarField.Open, Smagorinsky = 0.17, AmbientX = 0.03 };
                coarse.WallVelocity = new float[3 * coarse.Solid.Length];
                var nest = new LbmNest(coarse, 9, 6, 6, 14, 12, 12);
                nest.Fine.WallVelocity = new float[3 * nest.Fine.Solid.Length];
                Lay(coarse, 9, false);
                Lay(nest.Fine, 6, true);
                return nest;

                // a slab six coarse cells high through the finer box's lower side, going along x
                void Lay(Lbm3D box, int top, bool fine)
                {
                    for (int i = 0; i < box.Solid.Length; i++)
                    {
                        int z = i / (box.Nx * box.Ny), y = i / box.Nx % box.Ny;
                        if (z >= top || !fine && (y < 3 || y > 20)) continue;
                        box.Solid[i] = true;
                        box.WallVelocity![3 * i] = 0.02f;
                    }
                }
            }

            var (cpu, gpu) = (Make(), Make());
            Assert.True(gpu.Coarse.UseGpu(device), gpu.Coarse.GpuProblem);
            using (gpu.Fine.OnGpuOf(gpu.Coarse))
            {
                Assert.NotEqual("CPU", gpu.Fine.Device);
                foreach (var nest in new[] { cpu, gpu })
                {
                    device.Back = 0;
                    for (int s = 0; s < 40; s++)
                    {
                        if (s % 10 == 5) nest.Boost(0.002, -0.001, 0);
                        nest.Coarse.AddMomentum(nest.Coarse.Index(16, 12, 14), 1e-3, 0, -1e-3);
                        nest.Step();
                    }
                }

                long step = device.Back / 40;
                Assert.True(step < 4 * gpu.Fine.Solid.Length, $"a step brought {step} bytes back");
                Same(cpu.Coarse, gpu.Coarse, "kartta kalan hava: kaba kutu");
                Same(cpu.Fine, gpu.Fine, "kartta kalan hava: ince kutu");
                Assert.True(Math.Abs(cpu.BodyFx - gpu.BodyFx) <= 5e-3 * Math.Abs(cpu.BodyFx) + 1e-7, $"{cpu.BodyFx:G5} / {gpu.BodyFx:G5}");

                // a cell left to the air, filled from what the card holds
                foreach (var nest in new[] { cpu, gpu })
                {
                    int i = nest.Fine.Index(14, 12, 5);
                    nest.Fine.Uncover(i, 0.02, 0, 0);
                    nest.Fine.Solid[i] = false;
                    for (int s = 0; s < 5; s++) nest.Step();
                }

                Same(cpu.Fine, gpu.Fine, "kartta kalan hava: bırakılan hücre");

                // the forces summed on the card over the steps, and nothing of them back until they are asked for
                var sums = new List<(double X, double Y, double Z)>();
                foreach (var nest in new[] { cpu, gpu })
                {
                    nest.Fine.SumsForces = nest.Coarse.SumsForces = true;
                    device.Back = 0;
                    for (int s = 0; s < 25; s++) nest.Step();
                    if (nest == gpu) Assert.Equal(0, device.Back);
                    sums.Add(nest.Fine.TakeForces());
                    Assert.Equal((0.0, 0.0, 0.0), nest.Fine.TakeForces());
                }

                double size = Math.Sqrt(sums[0].X * sums[0].X + sums[0].Y * sums[0].Y + sums[0].Z * sums[0].Z);
                Assert.True(size > 1e-4, $"{size:G3}");
                Assert.True(Math.Max(Math.Abs(sums[0].X - sums[1].X), Math.Max(Math.Abs(sums[0].Y - sums[1].Y), Math.Abs(sums[0].Z - sums[1].Z))) < 5e-3 * size, $"{sums[0]} / {sums[1]}");
            }

            gpu.Coarse.LeaveGpu();
        }

        /// <summary>
        /// The analysis itself on the GPU: a 40 × 30 × 20 mm block falling 0.2 m in the air that follows it (shifted boxes, cells
        /// uncovered, moving walls), its device in the result, its drag as the CPU's.
        /// </summary>
        [Fact]
        public void AFallingBlocksAirRunsOnTheGpuAsOnTheCpu()
        {
            using (var probe = Device())
            {
                if (probe == null) return;
            }

            var before = (GpuCompute.Provider, GpuCompute.Preference);
            GpuCompute.Provider = () => GpuComputeDevice.TryCreate() ?? GpuComputeDevice.TryCreate(warp: true);
            try
            {
                AnalysisResult Fall(ComputeDevice device)
                {
                    var world = new WorldDocument();
                    world.AddBody("box", 0.04, 0.03, 0.02, new WorldPose { Z = 0.25 }, "PLA");
                    var s = new AnalysisSettings
                    {
                        Preset = AnalysisPreset.Custom, Duration = 0.2, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false,
                        Aero = true, Aero3D = true, AeroResolution = 12, AeroFollow = true, Device = device
                    };
                    return AnalysisRun.Run(world, s);
                }

                var cpu = Fall(ComputeDevice.Cpu);
                var gpu = Fall(ComputeDevice.Gpu);
                Assert.Equal("CPU", cpu.ComputeDevice);
                Assert.NotEqual("CPU", gpu.ComputeDevice);
                Assert.Equal(cpu.AeroFrames.Count, gpu.AeroFrames.Count);
                double a = cpu.AeroFrames[^1].Force.Z, b = gpu.AeroFrames[^1].Force.Z;
                Assert.True(Math.Abs(a - b) <= 0.01 * Math.Abs(a), $"sürükleme CPU {a * 1000:G5} mN, GPU ({gpu.ComputeDevice}) {b * 1000:G5} mN");
            }
            finally
            {
                (GpuCompute.Provider, GpuCompute.Preference) = before;
            }
        }

        [Fact]
        public void PopulationsComeBackToTheCpuAndTheCpuCarriesOn()
        {
            using var device = Device();
            if (device == null) return;
            Lbm3D Make()
            {
                var l = new Lbm3D(24, 16, 16, 0.6, 0.04);
                for (int z = 5; z < 11; z++)
                for (int y = 5; y < 11; y++)
                    l.Solid[l.Index(8, y, z)] = true;
                return l;
            }

            var cpu = Make();
            var mixed = Make();
            Assert.True(mixed.UseGpu(device), mixed.GpuProblem);
            Assert.Equal(device.Name, mixed.Device);
            cpu.Step(40);
            mixed.Step(40);
            mixed.LeaveGpu();
            Assert.Equal("CPU", mixed.Device);
            cpu.Step(40);
            mixed.Step(40);
            Same(cpu, mixed, "GPU'dan CPU'ya dönüş");
        }
    }
}
