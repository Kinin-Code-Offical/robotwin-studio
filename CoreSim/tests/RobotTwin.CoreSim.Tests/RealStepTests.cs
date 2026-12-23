using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d10-11] RobotWin's STEP against an independent reader and writer: gmsh's own Open CASCADE kernel
    /// (tools/step/step_reference.py; RW_STEP_PYTHON names a Python with gmsh installed). The shapes gmsh writes (a box, a
    /// cylinder, a sphere, a plate with a hole, a block with rounded edges) read in RobotWin with gmsh's volume and box; what
    /// RobotWin writes (its own box, the screw fixture, those shapes read back) reads in gmsh as one solid each with the
    /// volume and box RobotWin's mesh has. Without RW_STEP_PYTHON it says so and checks nothing.
    /// </summary>
    public class RealStepTests
    {
        private readonly ITestOutputHelper _out;

        public RealStepTests(ITestOutputHelper output)
        {
            _out = output;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "third_party", "occt", (OperatingSystem.IsWindows() ? "win-" : "linux-") + (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64"));
                if (!Directory.Exists(candidate)) continue;
                OcctBridge.AddSearchFolder(candidate);
                break;
            }
        }

        private static string Script()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "tools", "step", "step_reference.py");
                if (File.Exists(candidate)) return candidate;
            }

            throw new FileNotFoundException("tools/step/step_reference.py");
        }

        /// <summary>The volume a closed triangle mesh encloses (the divergence theorem over its triangles).</summary>
        private static double Volume(MeshModel m)
        {
            double v = 0;
            for (int t = 0; t + 2 < m.Indices.Count; t += 3)
            {
                Vec3 a = m.Vertices[m.Indices[t]], b = m.Vertices[m.Indices[t + 1]], c = m.Vertices[m.Indices[t + 2]];
                v += a.X * (b.Y * c.Z - b.Z * c.Y) - a.Y * (b.X * c.Z - b.Z * c.X) + a.Z * (b.X * c.Y - b.Y * c.X);
            }

            return Math.Abs(v) / 6;
        }

        private static void Run(string python, params string[] args)
        {
            var psi = new ProcessStartInfo(python) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add(Script());
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            string stderr = p.StandardError.ReadToEnd();
            Assert.True(p.WaitForExit(180000), "step_reference.py did not finish");
            Assert.True(p.ExitCode == 0, "step_reference.py: " + stderr + stdout.Result);
        }

        private static void BoxNear(JsonNode? expected, MeshModel mesh, double tolerance, string what)
        {
            var e = ((JsonArray)expected!).Select(x => (double)x!).ToArray();
            var b = mesh.Bounds;
            var got = new[] { b.Min.X, b.Min.Y, b.Min.Z, b.Max.X, b.Max.Y, b.Max.Z };
            for (int i = 0; i < 6; i++)
                Assert.True(Math.Abs(e[i] - got[i]) < tolerance, $"{what} box[{i}]: gmsh {e[i]:R}, RobotWin {got[i]:R}");
        }

        /// <summary>
        /// [api-cad] The engine's own writer (Formats/StepWriter.cs), read by gmsh's kernel: one solid each, and its volume the solid's
        /// own formula. The kernel integrates over the surfaces the file holds, so a cylinder written as one gives π·r²·h to the last digits.
        /// </summary>
        [Fact]
        public void TheEnginesOwnStepIsTheExactSolid()
        {
            string? python = Environment.GetEnvironmentVariable("RW_STEP_PYTHON");
            if (string.IsNullOrEmpty(python))
            {
                _out.WriteLine("RW_STEP_PYTHON is not set: no independent STEP reader here (CI's Windows job installs gmsh)");
                return;
            }

            string dir = Path.Combine(Path.GetTempPath(), "rw-step-own-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                // a tooth's flank is a curve through its outline's points, so a gear is as near as those let it be
                var parts = StepWriterTests.Parts().Select(p => (Name: (string)p[0], Exact: StepWriterTests.Exact((string)p[0], (double)p[1]), Within: 1e-5, Make: (Func<string, Modeling.PolyMesh>)StepWriterTests.Make))
                    .Concat(StepSweepTests.Parts().Select(p => (Name: (string)p[0], Exact: StepSweepTests.Exact((string)p[0]), Within: ((string)p[0]).Contains("gear") ? 4e-5 : 1e-5, Make: (Func<string, Modeling.PolyMesh>)StepSweepTests.Make)))
                    .Where(p => !double.IsNaN(p.Exact)).ToList();
                foreach (var (name, _, _, make) in parts)
                {
                    var w = new StepWriter(name);
                    w.Add(make(name), name, "#3B82C4");
                    w.Save(Path.Combine(dir, name + ".step"));
                }

                string found = Path.Combine(dir, "found.json");
                Run(python, new[] { "read", found }.Concat(parts.Select(p => Path.Combine(dir, p.Name + ".step"))).ToArray());
                var files = ((JsonArray)JsonNode.Parse(File.ReadAllText(found))!["files"]!).ToDictionary(f => (string)f!["file"]!, f => f!);
                foreach (var (name, exact, within, _) in parts)
                {
                    double got = (double)files[name + ".step"]["volume"]! * 1e9;
                    _out.WriteLine($"{name}: gmsh {got:F6} mm³, the formula {exact:F6} ({got / exact - 1:+0.0e+0;-0.0e+0})");
                    Assert.Equal(1, (int)files[name + ".step"]["solids"]!);
                    Assert.True(Math.Abs(got / exact - 1) < within, $"{name}: {got:R} mm³, the formula {exact:R}");
                }
            }
            finally
            {
                Scratch.Delete(dir);
            }
        }

        [WindowsFact]
        public void StepReadsAndWritesAsAnIndependentKernelDoes()
        {
            string? python = Environment.GetEnvironmentVariable("RW_STEP_PYTHON");
            if (string.IsNullOrEmpty(python))
            {
                _out.WriteLine("RW_STEP_PYTHON is not set: no independent STEP reader here (CI's Windows job installs gmsh)");
                return;
            }

            Assert.True(OcctBridge.Available, OcctBridge.LoadError);
            string dir = Path.Combine(Path.GetTempPath(), "rw-step-ref-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                // gmsh writes, RobotWin reads.
                Run(python, "make", dir);
                var reference = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "reference.json")))!;
                _out.WriteLine("gmsh " + reference["gmsh"]);
                var written = new List<(string File, MeshModel Mesh)>();
                foreach (var shape in (JsonArray)reference["shapes"]!)
                {
                    string name = (string)shape!["name"]!;
                    var mesh = OcctBridge.Read(Path.Combine(dir, (string)shape["file"]!));
                    double want = (double)shape["volume"]!, got = Volume(mesh);
                    _out.WriteLine($"{name}: gmsh {want * 1e9:F3} mm³, RobotWin {got * 1e9:F3} mm³ ({(got / want - 1) * 100:+0.000;-0.000} %), {mesh.TriangleCount} triangles");
                    bool flat = name == "box";
                    Assert.True(Math.Abs(got / want - 1) < (flat ? 1e-9 : 0.01), $"{name} volume");
                    if (name != "plate_with_hole")   // a convex body's mesh, its points on the surface, lies inside it (a hole's lies outside)
                        Assert.True(got <= want * (1 + 1e-9), $"{name}: the mesh of a convex body lies inside it");
                    BoxNear(shape["bbox"], mesh, flat ? 1e-9 : 1e-4, name);
                    string back = Path.Combine(dir, "rw_" + name + ".step");
                    OcctBridge.WriteStep(mesh, back);
                    written.Add((back, mesh));
                }

                // RobotWin writes, gmsh reads: its own box and the screw fixture too.
                var box = MeshModel.CreateBox(new Vec3(0.04, 0.02, 0.01));
                string boxFile = Path.Combine(dir, "rw_own_box.step");
                OcctBridge.WriteStep(box, boxFile);
                written.Add((boxFile, box));
                var screw = PartModelFiles.LoadMesh(Path.Combine(AppContext.BaseDirectory, "Fixtures", "screw.step"));
                string screwFile = Path.Combine(dir, "rw_screw.step");
                OcctBridge.WriteStep(screw, screwFile);
                written.Add((screwFile, screw));

                string found = Path.Combine(dir, "found.json");
                Run(python, new[] { "read", found }.Concat(written.Select(w => w.File)).ToArray());
                var files = ((JsonArray)JsonNode.Parse(File.ReadAllText(found))!["files"]!).ToDictionary(f => (string)f!["file"]!, f => f!);
                foreach (var (file, mesh) in written)
                {
                    var f = files[Path.GetFileName(file)];
                    double want = Volume(mesh), got = (double)f["volume"]!;
                    _out.WriteLine($"{Path.GetFileName(file)}: RobotWin {want * 1e9:F4} mm³, gmsh {got * 1e9:F4} mm³, {(int)f["solids"]!} solid(s)");
                    if (file != screwFile) Assert.Equal(1, (int)f["solids"]!);   // the closed mesh became one solid
                    Assert.True((int)f["solids"]! >= 1, Path.GetFileName(file) + ": no solid");
                    Assert.True(Math.Abs(got / want - 1) < 1e-6, $"{Path.GetFileName(file)} volume: RobotWin {want:R}, gmsh {got:R}");
                    var e = ((JsonArray)f["bbox"]!).Select(x => (double)x!).ToArray();
                    var b = mesh.Bounds;
                    var mine = new[] { b.Min.X, b.Min.Y, b.Min.Z, b.Max.X, b.Max.Y, b.Max.Z };
                    for (int i = 0; i < 6; i++)
                        Assert.True(Math.Abs(e[i] - mine[i]) < 1e-7, $"{Path.GetFileName(file)} box[{i}]: RobotWin {mine[i]:R}, gmsh {e[i]:R}");
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(dir, true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
