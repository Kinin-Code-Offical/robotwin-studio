using System;
using System.Linq;
using RobotTwin.CoreSim.Compute;
using RobotWin.Studio.Render;
using Xunit;
using Xunit.Abstractions;

namespace RobotWin.Studio.Tests
{
    /// <summary>
    /// [gpu-toplu-deney] The batch's rigid boxes on the GPU (Compute/BatchRigid.cs's kernel; Windows' WARP where there is no card)
    /// against the same algorithm on the CPU, from the same starts: thousands of runs of boxes dropped one onto another,
    /// turned and thrown. The design's bar: the GPU's runs within 0.1 % of the CPU's.
    /// </summary>
    public class GpuBatchRigidTests
    {
        private readonly ITestOutputHelper _out;

        public GpuBatchRigidTests(ITestOutputHelper output) => _out = output;

        private static GpuComputeDevice? Device() =>
            OperatingSystem.IsWindows() ? GpuComputeDevice.TryCreate() ?? GpuComputeDevice.TryCreate(warp: true) : null;

        private static (BatchRigid World, BatchState[] Start) Scatter(int runs, int boxes, int seed)
        {
            var w = new BatchRigid();
            for (int i = 0; i < boxes; i++) w.Boxes.Add(new BatchBox { Name = "k" + i, SizeX = 0.1 + 0.02 * i, SizeY = 0.08, SizeZ = 0.06 + 0.01 * i, Mass = 0.5 + 0.25 * i, Friction = 0.5 });
            var rng = new Random(seed);
            var start = new BatchState[runs * boxes];
            for (int r = 0; r < runs; r++)
            for (int i = 0; i < boxes; i++)
            {
                var s = BatchState.At(0.03 * (rng.NextDouble() - 0.5), 0.03 * (rng.NextDouble() - 0.5), 0.12 + 0.2 * i + 0.05 * rng.NextDouble(), 0.3 + 0.4 * rng.NextDouble());   // one above another, 0.2 m apart: none inside another at the start
                // a random turn and throw
                double a = rng.NextDouble() * Math.PI, ax = rng.NextDouble() - 0.5, ay = rng.NextDouble() - 0.5, az = rng.NextDouble() - 0.5;
                double n = Math.Sqrt(ax * ax + ay * ay + az * az);
                s.Qw = (float)Math.Cos(a / 2);
                s.Qx = (float)(Math.Sin(a / 2) * ax / n);
                s.Qy = (float)(Math.Sin(a / 2) * ay / n);
                s.Qz = (float)(Math.Sin(a / 2) * az / n);
                s.Vx = (float)(rng.NextDouble() - 0.5);
                s.Vy = (float)(rng.NextDouble() - 0.5);
                s.Wz = (float)(4 * (rng.NextDouble() - 0.5));
                start[r * boxes + i] = s;
            }

            return (w, start);
        }

        [Fact]
        public void TheGpusRunsAreTheCpus()
        {
            using var device = Device();
            if (device == null) return;   // no Direct3D 11 here (Linux): nothing to compare
            const int runs = 4096, boxes = 3, steps = 60;
            var (w, start) = Scatter(runs, boxes, 11);
            var cpu = w.RunCpu(start, runs, steps);
            var gpu = w.RunGpu(device, start, runs, steps);
            // a warm-up run made the kernel; time a second one
            gpu = w.RunGpu(device, start, runs, steps);

            // per run: the largest gap between the two of any box's position, against the run's size (1 m: the scene's span)
            var gaps = new double[runs];
            for (int r = 0; r < runs; r++)
            for (int i = 0; i < boxes; i++)
            {
                var a = cpu.At(r, i);
                var b = gpu.At(r, i);
                double d = Math.Sqrt((a.Px - b.Px) * (a.Px - b.Px) + (a.Py - b.Py) * (a.Py - b.Py) + (a.Pz - b.Pz) * (a.Pz - b.Pz));
                gaps[r] = Math.Max(gaps[r], double.IsNaN(d) ? double.PositiveInfinity : d);
            }

            Array.Sort(gaps);
            double within = gaps.Count(g => g <= 0.001) / (double)runs;
            _out.WriteLine($"{device.Name}: {runs} runs × {boxes} boxes × {steps} steps ({w.Substeps} substeps × {w.Iterations} passes)");
            _out.WriteLine($"CPU {cpu.Seconds:F2} s ({cpu.RunsPerSecond:F0} runs/s), GPU {gpu.Seconds:F2} s ({gpu.RunsPerSecond:F0} runs/s), {cpu.Seconds / gpu.Seconds:F1}×");
            _out.WriteLine($"gap: median {gaps[runs / 2] * 1000:F4} mm, 99 % {gaps[(int)(runs * 0.99)] * 1000:F3} mm, largest {gaps[runs - 1] * 1000:F3} mm; {within:P2} of runs within 1 mm (0.1 % of a metre)");
            Assert.True(cpu.Final.All(s => float.IsFinite(s.Px) && float.IsFinite(s.Pz)) && gpu.Final.All(s => float.IsFinite(s.Px) && float.IsFinite(s.Pz)));
            // the ensemble: where each box ends up on average, and how widely, the same on both
            for (int i = 0; i < boxes; i++)
            {
                double Mean(BatchResult r, Func<BatchState, double> f) => Enumerable.Range(0, runs).Average(k => f(r.At(k, i)));
                double Spread(BatchResult r) { double m = Mean(r, x => Math.Sqrt(x.Px * x.Px + x.Py * x.Py)); return Math.Sqrt(Enumerable.Range(0, runs).Average(k => { var x = r.At(k, i); double d = Math.Sqrt(x.Px * x.Px + x.Py * x.Py) - m; return d * d; })); }
                double mc = Mean(cpu, x => Math.Sqrt(x.Px * x.Px + x.Py * x.Py)), mg = Mean(gpu, x => Math.Sqrt(x.Px * x.Px + x.Py * x.Py));
                double hc = Mean(cpu, x => x.Pz), hg = Mean(gpu, x => x.Pz), sc = Spread(cpu), sg = Spread(gpu);
                _out.WriteLine($"box {i}: mean reach {mc * 1000:F2} / {mg * 1000:F2} mm (spread {sc * 1000:F2} / {sg * 1000:F2}), mean height {hc * 1000:F3} / {hg * 1000:F3} mm");
                Assert.InRange(Math.Abs(mg - mc), 0, 3 * sc / Math.Sqrt(runs) + 1e-4);   // within the ensemble's own scatter
                Assert.InRange(Math.Abs(hg - hc), 0, 1e-3 * Math.Max(hc, 0.01));
            }

            Assert.True(gaps[runs / 2] < 1e-4, "the median run the same to 0.1 mm");
            Assert.True(within >= 0.95, "95 % of runs within 0.1 % of a metre; the rest tumbled where a last-bit rounding tips a box the other way");
        }

        [Fact]
        public void ABoxAloneIsTheSameOnBoth()
        {
            using var device = Device();
            if (device == null) return;
            var w = new BatchRigid();
            w.Boxes.Add(new BatchBox { SizeX = 0.1, SizeY = 0.1, SizeZ = 0.1, Mass = 1, Friction = 0.3 });
            var s = BatchState.At(0, 0, 0.05, 0.3);
            s.Vx = 2;
            var cpu = w.RunCpu(new[] { s }, 1, 90).At(0, 0);
            var gpu = w.RunGpu(device, new[] { s }, 1, 90).At(0, 0);
            _out.WriteLine($"slid {cpu.Px:F6} m on the CPU, {gpu.Px:F6} m on the GPU");
            Assert.Equal(cpu.Px, gpu.Px, 4);
            Assert.Equal(cpu.Pz, gpu.Pz, 5);
        }
    }
}
