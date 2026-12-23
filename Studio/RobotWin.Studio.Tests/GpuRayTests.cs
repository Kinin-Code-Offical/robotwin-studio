using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Compute;
using RobotTwin.CoreSim.Mechanics;
using RobotWin.Studio.Render;

namespace RobotWin.Studio.Tests
{
    /// <summary>
    /// [per-gpu] Rays against the physics scene on the GPU (Mechanics/SceneRaysGpu.cs) meet what the CPU's raycast meets: a box,
    /// a sphere, a cylinder, a convex hull, a triangle mesh, a cracked body's pieces and the ground, turned every way, from a
    /// camera's 160 × 120 rays. The same body for every ray but the few that graze an edge; 999 rays in 1000 within 10 µm of the
    /// CPU's distance, and every hit point within 1 µm of the CPU's surface (a ray nearly tangent to a sphere moves its hit far
    /// along itself for a tiny change across it: there the distance itself is ill-conditioned, the surface is not).
    /// </summary>
    [Collection("Gpu")]   // the core's GPU provider is one for the whole process: the tests that set it run one after another
    public class GpuRayTests
    {
        private static GpuComputeDevice? Device() =>
            OperatingSystem.IsWindows() ? GpuComputeDevice.TryCreate() ?? GpuComputeDevice.TryCreate(warp: true) : null;

        private static PhysicsScene Scene()
        {
            var scene = new PhysicsScene();
            SceneBody Add(string id, CollisionShape shape, Vec3 at, Quat q)
            {
                var b = new SceneBody(id) { Shape = shape, Position = at, Orientation = q };
                scene.AddBody(b);
                return b;
            }

            var tilt = Quat.FromAxisAngle(new Vec3(1, 2, 3).Normalized(), 0.7);
            Add("box", CollisionShape.Box(new Vec3(0.4, 0.3, 0.2)), new Vec3(3, -1, 0.4), tilt);
            Add("sphere", CollisionShape.Sphere(0.25), new Vec3(3.5, 0.2, 0.5), Quat.Identity);
            Add("cylinder", CollisionShape.Cylinder(0.15, 0.6), new Vec3(2.6, 0.9, 0.35), Quat.FromAxisAngle(Vec3.UnitX, 0.9));
            var hullPoints = new List<Vec3>();
            var rng = new Random(3);
            for (int i = 0; i < 40; i++) hullPoints.Add(new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5) * 0.5);
            Add("hull", CollisionShape.ConvexHull(hullPoints), new Vec3(4.2, -0.4, 0.8), Quat.FromYaw(0.4));
            Add("mesh", CollisionShape.TriangleMesh(MeshModel.CreateSphere(0.3, 24, 12)), new Vec3(5, 1.2, 0.6), Quat.FromAxisAngle(Vec3.UnitY, 0.3));
            var cracked = Add("cracked", CollisionShape.Box(new Vec3(0.3, 0.3, 0.3)), new Vec3(2.2, -0.2, 0.9), tilt);
            cracked.Pieces = new[] { CollisionShape.Sphere(0.12), CollisionShape.Cylinder(0.08, 0.4) };
            return scene;
        }

        [Fact]
        public void TheScenesRaysMeetWhatTheCpuMeets()
        {
            using var device = Device();
            if (device == null) return;   // no Direct3D 11 here (Linux): nothing to compare
            var scene = Scene();
            const int w = 160, h = 120;
            var eye = new Vec3(0, 0, 1.2);
            var rays = new List<SceneRay>();
            for (int v = 0; v < h; v++)
            for (int u = 0; u < w; u++)
            {
                var dir = new Vec3(1, -(u + 0.5 - w / 2.0) / 90, -(v + 0.5 - h / 2.0) / 90);
                rays.Add(new SceneRay(eye, dir, 20));
            }

            using var gpu = new SceneRaysGpu(device);
            var hits = new SceneRayHit[rays.Count];
            var found = new bool[rays.Count];
            gpu.Cast(scene, rays, hits, found);
            int differ = 0, met = 0;
            double worst = 0;
            var errors = new List<double>();
            string worstAt = string.Empty;
            var seen = new HashSet<string>();
            for (int i = 0; i < rays.Count; i++)
            {
                bool cpuFound = scene.Raycast(rays[i].Origin, rays[i].Direction, rays[i].MaxDistance, out var cpu);
                if (cpuFound != found[i] || (cpuFound && !ReferenceEquals(cpu.Body, hits[i].Body)))
                {
                    differ++;
                    continue;
                }

                if (!cpuFound) continue;
                met++;
                if (cpu.Body != null) seen.Add(cpu.Body.Id);
                double e = Math.Abs(cpu.Distance - hits[i].Distance);
                errors.Add(e);
                double across = e * Math.Abs(cpu.Normal.Dot(rays[i].Direction.Normalized()));
                Assert.True(across < 1e-6, $"ray {i}: the hit {across:G3} m off the CPU's surface ({cpu.Body?.Id ?? "ground"})");
                if (e > worst)
                {
                    worst = e;
                    worstAt = $"{cpu.Body?.Id ?? "ground"} at {cpu.Distance:G6} m, normal·ray {cpu.Normal.Dot(rays[i].Direction.Normalized()):G3}";
                }
                Assert.True(cpu.Normal.Dot(hits[i].Normal) > 0.999, $"ray {i}: normal {cpu.Normal} / {hits[i].Normal}");
            }

            Assert.Equal(6, seen.Count);
            Assert.True(differ <= rays.Count / 500, $"{differ} of {rays.Count} rays met another body");
            errors.Sort();
            Assert.True(errors[errors.Count * 999 / 1000] < 1e-5, $"distance differs by {worst:G3} m ({worstAt}); median {errors[errors.Count / 2]:G3}, 99 % {errors[errors.Count * 99 / 100]:G3}, 99.9 % {errors[errors.Count * 999 / 1000]:G3}; {differ} rays differ");
            Assert.True(met > rays.Count / 3);
        }

        [Fact]
        public void AFilterLeavesBodiesOutAsOnTheCpu()
        {
            using var device = Device();
            if (device == null) return;
            var scene = Scene();
            var rays = new List<SceneRay>();
            for (int k = 0; k < 400; k++) rays.Add(new SceneRay(new Vec3(0, 0, 1.2), new Vec3(1, Math.Sin(k * 0.01) * 0.5, -0.25 + k * 0.001), 20));
            using var gpu = new SceneRaysGpu(device);
            var hits = new SceneRayHit[rays.Count];
            var found = new bool[rays.Count];
            Func<SceneBody, bool> notSphere = b => b.Id != "sphere";
            gpu.Cast(scene, rays, hits, found, notSphere, ground: false);
            for (int i = 0; i < rays.Count; i++)
            {
                bool cpuFound = scene.Raycast(rays[i].Origin, rays[i].Direction, 20, out var cpu, notSphere, ground: false);
                Assert.Equal(cpuFound, found[i]);
                if (cpuFound) Assert.Same(cpu.Body, hits[i].Body);
                Assert.True(!found[i] || hits[i].Body!.Id != "sphere");
            }
        }

        /// <summary>
        /// A render's picture with its first rays on the GPU (render.frame's way in the app) is the CPU's: the same depth to a few
        /// micrometres on every pixel but those on an edge, the same colours, in a world of many bodies, a sheet in pieces and
        /// flexible bodies, from two sides.
        /// </summary>
        [Theory]
        [InlineData("factory-cell", 0.5)]
        [InlineData("kagit-dusurme", 1.0)]
        [InlineData("esnek-govdeler", 0.5)]
        public void ARendersPictureOnTheGpuIsTheCpusPicture(string example, double seconds)
        {
            using (var probe = Device())
            {
                if (probe == null) return;
            }

            var before = (GpuCompute.Provider, GpuCompute.Preference);
            GpuCompute.Provider = () => GpuComputeDevice.TryCreate() ?? GpuComputeDevice.TryCreate(warp: true);
            GpuCompute.Preference = ComputeDevice.Auto;
            try
            {
                using var r = new WorldRunner(RobotTwin.CoreSim.Sandbox.WorldCatalog.Build(example, RobotTwin.CoreSim.Design.PartLibrary.Default)!, new RunnerOptions { Firmware = false });
                r.Step(seconds);
                foreach (var eye in new[] { new Vec3(-1.6, -1.4, 1.4), new Vec3(0.3, 0.2, 2.5) })
                {
                    var q = LookAt(eye, new Vec3(0, 0, 0.4));
                    var depthCpu = Convert.FromBase64String((string)RayCamera.Render(r, eye, q, 160, 120, 60, 40, CameraOutput.Depth, null, "a")["data"]!);
                    var depthGpu = Convert.FromBase64String((string)RayCamera.Render(r, eye, q, 160, 120, 60, 40, CameraOutput.Depth, null, "a", gpu: true)["data"]!);
                    int edges = 0, pixels = depthCpu.Length / 4;
                    for (int i = 0; i < pixels; i++)
                    {
                        float a = BitConverter.ToSingle(depthCpu, 4 * i), b = BitConverter.ToSingle(depthGpu, 4 * i);
                        if (float.IsInfinity(a) && float.IsInfinity(b)) continue;
                        if (!(Math.Abs(a - b) < 1e-4)) edges++;
                    }

                    Assert.True(edges <= pixels / 200, $"{example}: {edges} of {pixels} pixels see another depth");
                    var rgbCpu = Convert.FromBase64String((string)RayCamera.Render(r, eye, q, 160, 120, 60, 40, CameraOutput.Rgb, null, "a", null, true)["data"]!);
                    var rgbGpu = Convert.FromBase64String((string)RayCamera.Render(r, eye, q, 160, 120, 60, 40, CameraOutput.Rgb, null, "a", null, true, gpu: true)["data"]!);
                    int other = 0;
                    for (int i = 0; i < rgbCpu.Length; i += 3)
                        if (Math.Abs(rgbCpu[i] - rgbGpu[i]) + Math.Abs(rgbCpu[i + 1] - rgbGpu[i + 1]) + Math.Abs(rgbCpu[i + 2] - rgbGpu[i + 2]) > 6) other++;
                    Assert.True(other <= rgbCpu.Length / 3 / 200, $"{example}: {other} pixels coloured otherwise");
                }
            }
            finally
            {
                (GpuCompute.Provider, GpuCompute.Preference) = before;
            }
        }

        /// <summary>
        /// A compiled kernel is kept on disk and read from there by the next program; a file cut short, or one whose code the
        /// device refuses, is compiled again and put right; a changed source has another file.
        /// </summary>
        [Fact]
        public void ACompiledKernelIsKeptOnDisk()
        {
            using var device = Device();
            if (device == null) return;
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-kernels-" + Guid.NewGuid().ToString("N"));
            string? before = KernelCache.Root;
            KernelCache.Root = folder;
            try
            {
                static string Source(int by) => "RWStructuredBuffer<float> A : register(u0); [numthreads(1,1,1)] void Twice(uint3 i : SV_DispatchThreadID) { A[i.x] *= " + by + "; } // " + Guid.NewGuid();
                string one = Source(2), other = Source(3);
                device.CreateKernel(one, "Twice").Dispose();
                device.CreateKernel(other, "Twice").Dispose();
                var files = System.IO.Directory.GetFiles(folder);
                Assert.Equal(2, files.Length);
                string file = KernelCache.PathOf(one, "Twice", "cs_5_0 OptimizationLevel3")!;
                Assert.Contains(file, files);
                var code = KernelCache.Read(file)!;
                Assert.True(code.Length > 32);

                System.IO.File.WriteAllBytes(file, code.AsSpan(0, code.Length / 2).ToArray());
                Assert.Null(KernelCache.Read(file));

                // a whole file with a wrong byte: read, refused by the device, compiled again and kept
                string third = Source(4), kept = KernelCache.PathOf(third, "Twice", "cs_5_0 OptimizationLevel3")!;
                var bad = (byte[])code.Clone();
                bad[^8] ^= 0x5A;
                System.IO.File.WriteAllBytes(kept, bad);
                device.CreateKernel(third, "Twice").Dispose();
                Assert.NotEqual(bad, KernelCache.Read(kept));
            }
            finally
            {
                KernelCache.Root = before;
                if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true);
            }
        }

        private static Quat LookAt(Vec3 eye, Vec3 target)
        {
            var x = (target - eye).Normalized();
            var y = Vec3.UnitZ.Cross(x).Normalized();
            var z = x.Cross(y);
            double m00 = x.X, m01 = y.X, m02 = z.X, m10 = x.Y, m11 = y.Y, m12 = z.Y, m20 = x.Z, m21 = y.Z, m22 = z.Z;
            double tr = m00 + m11 + m22;
            if (tr > 0)
            {
                double s = Math.Sqrt(tr + 1) * 2;
                return new Quat(0.25 * s, (m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s);
            }

            if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1 + m00 - m11 - m22) * 2;
                return new Quat((m21 - m12) / s, 0.25 * s, (m01 + m10) / s, (m02 + m20) / s);
            }

            if (m11 > m22)
            {
                double s = Math.Sqrt(1 + m11 - m00 - m22) * 2;
                return new Quat((m02 - m20) / s, (m01 + m10) / s, 0.25 * s, (m12 + m21) / s);
            }

            double s2 = Math.Sqrt(1 + m22 - m00 - m11) * 2;
            return new Quat((m10 - m01) / s2, (m02 + m20) / s2, (m12 + m21) / s2, 0.25 * s2);
        }

        /// <summary>
        /// Light on the GPU (CastOptical) as RaycastOptical takes it: through a glass pane to what is behind it (its share of the
        /// light less), off a mirror to what the mirror shows, back from the pane where a beam meets it square on.
        /// </summary>
        [Fact]
        public void LightGoesThroughGlassAndOffMirrorsAsOnTheCpu()
        {
            using var device = Device();
            if (device == null) return;
            var scene = new PhysicsScene();
            scene.AddBody(new SceneBody("pane") { Shape = CollisionShape.Box(new Vec3(0.01, 1.2, 1.0)), Position = new Vec3(1.0, 0, 0.6), Material = "glass" });
            scene.AddBody(new SceneBody("wall") { Shape = CollisionShape.Box(new Vec3(0.1, 2, 1.5)), Position = new Vec3(2.5, 0, 0.7) });
            // a mirror at 45° beside the scanner: what comes up +y goes on along +x, to the target there
            scene.AddBody(new SceneBody("mirror") { Shape = CollisionShape.Box(new Vec3(0.02, 0.8, 0.8)), Position = new Vec3(0, 1.5, 0.6), Orientation = Quat.FromYaw(0.75 * Math.PI), Reflectance = 0.9 });
            scene.AddBody(new SceneBody("target") { Shape = CollisionShape.Cylinder(0.3, 1.2), Position = new Vec3(2.0, 1.5, 0.6) });
            scene.AddBody(new SceneBody("post") { Shape = CollisionShape.Cylinder(0.1, 1.2), Position = new Vec3(-1.2, 1.0, 0.6) });
            var rays = new List<SceneRay>();
            for (int k = 0; k < 720; k++)
            {
                double a = k * Math.PI / 360;
                rays.Add(new SceneRay(new Vec3(0, 0, 0.6), new Vec3(Math.Cos(a), Math.Sin(a), 0.02 * Math.Sin(3 * a)), 12));
            }

            using var gpu = new SceneRaysGpu(device);
            using var batch = gpu.CastOptical(scene, rays, null, Optics.ReturnAngle);
            int other = 0, square = 0, mirrored = 0, through = 0;
            for (int i = 0; i < rays.Count; i++)
            {
                bool cpuFound = scene.RaycastOptical(rays[i].Origin, rays[i].Direction, 12, out var cpu, out double cpuThrough, null, false, Optics.ReturnAngle);
                bool gpuFound = batch.HitOptical(i, rays[i].Origin, rays[i].Direction, 12, out var hit, out double gpuThrough);
                if (cpuFound != gpuFound || (cpuFound && !ReferenceEquals(cpu.Body, hit.Body)))
                {
                    other++;
                    continue;
                }

                if (!cpuFound) continue;
                Assert.True(Math.Abs(cpu.Distance - hit.Distance) < 1e-5, $"ray {i}: {cpu.Distance} / {hit.Distance}");
                Assert.True(Math.Abs(cpuThrough - gpuThrough) < 1e-5, $"ray {i}: light {cpuThrough} / {gpuThrough}");
                if (cpu.Body!.Id == "pane") square++;
                if (cpuThrough < 0.95 && cpuThrough > 0.85 && cpu.Body.Id == "wall") through++;
                if (Math.Abs(cpuThrough - 0.9) < 1e-9 && cpu.Body.Id != "mirror") mirrored++;   // off the mirror (90 %) to what it shows
            }

            Assert.True(other <= 3, $"{other} rays met another body");
            Assert.True(square > 0 && through > 0 && mirrored > 0, $"square {square}, through {through}, mirrored {mirrored}");
        }
    }
}
