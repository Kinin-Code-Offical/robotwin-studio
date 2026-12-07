using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Compute;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gpu-toplu-deney] The batch's rigid boxes (Compute/BatchRigid.cs) on the CPU, against what they must do: a box in flight
    /// follows the substeps' own closed form, a box dropped tilted comes to rest flat at its half height, a box sliding at 2 m/s
    /// with μ 0.3 stops after v²/(2μg), three boxes stacked stay stacked, and the runs are the same however the cores share them.
    /// </summary>
    public sealed class BatchRigidTests
    {
        private readonly ITestOutputHelper _out;

        public BatchRigidTests(ITestOutputHelper output) => _out = output;

        private static BatchRigid Cubes(int n, double size = 0.1, double mu = 0.5)
        {
            var w = new BatchRigid();
            for (int i = 0; i < n; i++) w.Boxes.Add(new BatchBox { Name = "k" + i, SizeX = size, SizeY = size, SizeZ = size, Mass = 1, Friction = mu });
            return w;
        }

        [Fact]
        public void ABoxInFlightFollowsTheSubstepsClosedForm()
        {
            var w = Cubes(1);
            var s = BatchState.At(0, 0, 10, 0.5);
            s.Vx = 1;
            s.Vz = 5;
            const int steps = 30;
            var r = w.RunCpu(new[] { s }, 1, steps);
            int n = steps * w.Substeps;
            double h = w.Step / w.Substeps, g = w.Gravity;
            double z = 10 + h * (n * 5 - g * h * n * (n + 1) / 2.0), x = n * h * 1;
            var f = r.At(0, 0);
            _out.WriteLine($"z {f.Pz:F6} (closed {z:F6}), x {f.Px:F6} ({x:F6}), vz {f.Vz:F5} ({5 - g * h * n:F5})");
            Assert.Equal(z, f.Pz, 3);
            Assert.Equal(x, f.Px, 4);
            Assert.Equal(5 - g * h * n, f.Vz, 3);
        }

        [Fact]
        public void ABoxDroppedTiltedComesToRestFlat()
        {
            var w = Cubes(1);
            var s = BatchState.At(0, 0, 0.5, 0.5);
            // turned 30° about x and 20° about y
            double a = 30 * Math.PI / 360, b = 20 * Math.PI / 360;
            (s.Qw, s.Qx, s.Qy, s.Qz) = ((float)(Math.Cos(a) * Math.Cos(b)), (float)(Math.Sin(a) * Math.Cos(b)), (float)(Math.Cos(a) * Math.Sin(b)), (float)(Math.Sin(a) * Math.Sin(b)));
            var f = w.RunCpu(new[] { s }, 1, 240).At(0, 0);
            double speed = Math.Sqrt(f.Vx * f.Vx + f.Vy * f.Vy + f.Vz * f.Vz), spin = Math.Sqrt(f.Wx * f.Wx + f.Wy * f.Wy + f.Wz * f.Wz);
            _out.WriteLine($"z {f.Pz:F5} m; speed {speed:E2} m/s, spin {spin:E2} rad/s; q ({f.Qw:F4}, {f.Qx:F4}, {f.Qy:F4}, {f.Qz:F4})");
            Assert.InRange(f.Pz, 0.0495, 0.0505);   // on a face: its half height
            Assert.True(speed < 1e-3 && spin < 1e-2);
            // a face down: the box's axes lie along the world's (each quaternion of a cube's 24 rest turns)
            double Along(double x, double y, double z) => Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
            double qw = f.Qw, qx = f.Qx, qy = f.Qy, qz = f.Qz;
            // the world z components of the box's three axes (the rotation matrix's last row): one of them is ±1
            double xz = 2 * (qx * qz - qw * qy), yz = 2 * (qy * qz + qw * qx), zz = 1 - 2 * (qx * qx + qy * qy);
            Assert.True(Along(xz, yz, zz) > 0.999, $"the axes' heights {xz:F4} {yz:F4} {zz:F4}");
        }

        [Fact]
        public void ASlidingBoxStopsAfterVSquaredOverTwoMuG()
        {
            const double mu = 0.3, v = 2;
            var w = Cubes(1, 0.1, mu);
            var s = BatchState.At(0, 0, 0.05, mu);
            s.Vx = (float)v;
            var f = w.RunCpu(new[] { s }, 1, 90).At(0, 0);
            double closed = v * v / (2 * mu * w.Gravity);
            _out.WriteLine($"stopped after {f.Px:F4} m (closed {closed:F4}, {f.Px / closed - 1:P1}); vx {f.Vx:E2}, z {f.Pz:F5}");
            Assert.InRange(f.Px / closed, 0.97, 1.03);
            Assert.True(Math.Abs(f.Vx) < 1e-3);
            Assert.InRange(f.Pz, 0.0495, 0.0505);
        }

        [Fact]
        public void ThreeStackedBoxesStayStacked()
        {
            var w = Cubes(3);
            var start = new[] { BatchState.At(0, 0, 0.05, 0.5), BatchState.At(0.002, 0, 0.1505, 0.5), BatchState.At(-0.002, 0.001, 0.251, 0.5) };
            var r = w.RunCpu(start, 1, 120);
            for (int i = 0; i < 3; i++)
            {
                var f = r.At(0, i);
                _out.WriteLine($"box {i}: ({f.Px:F4}, {f.Py:F4}, {f.Pz:F4}), |v| {Math.Sqrt(f.Vx * f.Vx + f.Vy * f.Vy + f.Vz * f.Vz):E2}");
                Assert.InRange(f.Pz, 0.05 + 0.1 * i - 0.002, 0.05 + 0.1 * i + 0.002);
                Assert.InRange(Math.Abs(f.Px - start[i].Px), 0, 0.003);
            }
        }

        [Fact]
        public void ExperimentGpuBatchGivesTheEnsemble()
        {
            // 400 boxes slid at 2 m/s ± 0.1 with μ 0.3: each stops after v²/(2μg); on average 0.680 m + σ²/(2μg)
            using var s = new ApiSession();
            var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"experiment.gpu_batch\",\"params\":{\"boxes\":[{\"name\":\"kutu\",\"size\":[0.1,0.1,0.1],\"mass\":1,\"friction\":0.3,\"position\":[0,0,0.05],\"velocity\":[2,0,0]}],\"runs\":400,\"seconds\":1.5,\"vary\":{\"velocity_m_s\":0.1},\"seed\":3,\"device\":\"cpu\",\"ends\":true}}")!)!;
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            var res = r["result"]!;
            var box = res["boxes"]![0]!;
            double mean = (double)box["mean"]![0]!, closed = (4 + 0.01) / (2 * 0.3 * 9.80665);
            _out.WriteLine($"{res["device"]}: {res["runs_per_s"]} runs/s; mean stop {mean:F4} m (closed {closed:F4}), spread {(double)box["spread"]![0]!:F4}, moving {box["moving"]}");
            Assert.Equal("cpu", (string)res["device"]!);
            Assert.InRange(mean / closed, 0.98, 1.02);
            Assert.InRange((double)box["spread"]![0]! / (2 * 0.1 / (0.3 * 9.80665)), 0.95, 1.08);   // σ_d = v·σ_v/(μg) = 0.068 m
            Assert.Equal(0, (int)box["moving"]!);
            Assert.Equal(400, res["ends"]!.AsArray().Count);

            // a GPU asked for where there is none: refused with why
            var g = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"experiment.gpu_batch\",\"params\":{\"boxes\":[{\"size\":[0.1,0.1,0.1],\"mass\":1,\"position\":[0,0,0.05]}],\"runs\":4,\"steps\":2,\"device\":\"gpu\"}}")!)!;
            if (GpuCompute.Provider == null) Assert.Contains("no GPU", g["error"]!.ToJsonString());
        }

        [Fact]
        public void RunsAreTheSameHoweverTheCoresShareThem()
        {
            var w = Cubes(3);
            var rng = new Random(5);
            int runs = 200;
            var start = new BatchState[runs * 3];
            for (int r = 0; r < runs; r++)
            for (int i = 0; i < 3; i++)
            {
                var s = BatchState.At(rng.NextDouble() * 0.2, rng.NextDouble() * 0.2, 0.1 + 0.15 * i + rng.NextDouble() * 0.1, 0.4 + 0.2 * rng.NextDouble());
                s.Vx = (float)(rng.NextDouble() - 0.5);
                start[r * 3 + i] = s;
            }

            var one = w.RunCpu(start, runs, 60);
            var again = w.RunCpu(start, runs, 60);
            Assert.Equal(one.Final, again.Final);
            // a run alone is the same as in the batch
            var alone = w.RunCpu(start.Skip(3 * 17).Take(3).ToArray(), 1, 60);
            Assert.Equal(one.Final.Skip(3 * 17).Take(3), alone.Final);
            _out.WriteLine($"{runs} runs × 3 boxes × 60 steps: {one.Seconds:F3} s on the CPU, {one.RunsPerSecond:F0} runs/s");
        }
    }
}
