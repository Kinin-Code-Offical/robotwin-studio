using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using RobotTwin.CoreSim.Fmi;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;
using RobotTwin.CoreSim.Sdk.Scripting;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>Runs where a .NET SDK compiles scripts and the headless program (the scripts' host) is built.</summary>
    public sealed class ScriptSandboxFactAttribute : FactAttribute
    {
        public ScriptSandboxFactAttribute()
        {
            if (!File.Exists(FmuSandboxTests.Host)) Skip = "RobotWin.Headless derlenmemiş.";
            else if (!ScriptCompiler.Detect().Available) Skip = ".NET SDK yok: betik derlenemez.";
        }
    }

    /// <summary>
    /// [e-ayri-surec] C# scripts in a process of their own: a body held up by a script that reads the world (its own state, a
    /// raycast, the wind, a random stream) moves bit for bit as it does with the script in this process; there the script
    /// cannot write the user's files, and one that never returns is stopped while the world goes on.
    /// </summary>
    [Collection("SharedTypes")]   // one list of script types for the whole process: a class that loads scripts takes away another's
    public sealed class ScriptSandboxTests
    {
        private readonly ITestOutputHelper _out;

        public ScriptSandboxTests(ITestOutputHelper output) => _out = output;

        private const string Source = @"
using System;
using RobotTwin.CoreSim.Sdk;
using RobotTwin.CoreSim.Mechanics;

namespace SandboxProbes
{
    [Behavior(""Hover probe"")]
    public sealed class HoverProbe : WorldBehavior
    {
        [Parameter(""lift"")] public double Lift { get; set; } = 0.9;

        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            var s = ctx.Self;
            if (s == null) return;
            bool hit = ctx.Raycast(s.Position, new Vec3(0, 0, -1), 10, out var h, s);
            double gap = hit ? h.Distance : 0;
            double jitter = ctx.Random.NextDouble() * 0.02;
            var wind = ctx.Air.WindAt(s.Position);
            s.ApplyForce(new Vec3(wind.X, 0, s.Mass * 9.81 * (Lift + 0.05 * gap + jitter)));
            s.ApplyTorque(new Vec3(0, 0, 1e-4 * ctx.Param(""Lift"", 0)));
            ctx.Publish(""gap"", gap);
            if (ctx.StepIndex % 100 == 0) ctx.Log(""gap "" + gap.ToString(""0.000""));
        }
    }

    [Behavior(""Escape probe"")]
    public sealed class EscapeProbe : WorldBehavior
    {
        public override void OnStart(IBehaviorContext ctx) => System.IO.File.WriteAllText(ctx.Parameters[""path""], ""escaped"");

        public override void OnStep(IBehaviorContext ctx, double dt) { }
    }

    [Behavior(""Never returns"")]
    public sealed class Forever : WorldBehavior
    {
        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            if (ctx.Time > 0.0095) while (true) { }
        }
    }

    [Behavior(""Glutton"")]
    public sealed class Glutton : WorldBehavior
    {
        private readonly System.Collections.Generic.List<byte[]> _kept = new System.Collections.Generic.List<byte[]>();

        [Parameter(""native"")] public double Native { get; set; }

        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            const int size = 16 << 20;
            if (Native == 0)
            {
                var b = new byte[size];
                for (int i = 0; i < size; i += 4096) b[i] = 1;
                _kept.Add(b);
                return;
            }

            var p = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i += 4096) System.Runtime.InteropServices.Marshal.WriteByte(p, i, 1);
        }
    }
}";

        private static readonly Lazy<Assembly> Probes = new Lazy<Assembly>(() =>
        {
            // (its own folder, given to the build: the compiler's shared folder is not changed under the tests that run beside this)
            var built = ScriptCompiler.Build(new[] { ("Probes.cs", Source) }, "SandboxProbes", workRoot: Path.Combine(Path.GetTempPath(), "rw-sandbox-scripts"));
            if (!built.Success) throw new InvalidOperationException(built.Summary + "\n" + built.Output);
            var asm = Assembly.LoadFrom(built.AssemblyPath!);
            foreach (var t in asm.GetExportedTypes()) BehaviorRegistry.Shared.RegisterType(t, BehaviorRegistry.ScriptId);
            return asm;
        });

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, -o.SizeZ / 2), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ / 2), MassKg = o.MassKg ?? 0.05 };

        private static (WorldDocument World, WorldObject Body) World(string type, Dictionary<string, string>? ps = null)
        {
            var w = new WorldDocument();
            w.Sdk.Aero.Drag = false;
            var o = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.5 });
            o.MassKg = 0.4;
            var a = new BehaviorAttachment { Id = "B1", ObjectId = o.Id, Type = "script:SandboxProbes." + type, Name = type };
            foreach (var kv in ps ?? new Dictionary<string, string>()) a.Parameters[kv.Key] = kv.Value;
            w.Sdk.Behaviors.Add(a);
            return (w, o);
        }

        private static List<Vec3> Fly(bool apart, out WorldPhysics physics, string type = "HoverProbe", int steps = 400, Dictionary<string, string>? ps = null)
        {
            _ = Probes.Value;
            var (w, o) = World(type, ps);
            using (WorldSdkRuntime.IsolationScope(apart)) physics = WorldPhysics.Build(w, Geometry, null);
            var path = new List<Vec3>();
            for (int i = 0; i < steps; i++)
            {
                physics.Advance(1e-3, null);
                path.Add(physics.Scene.FindBody(o.Id)!.Position);
            }

            return path;
        }

        [ScriptSandboxFact]
        public void AScriptInItsOwnProcessMovesTheWorldAsItDoesHere()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var here = Fly(false, out var p0);
            var apart = Fly(true, out var p1);
            var box = p1.Sdk!.Sandbox;
            Assert.NotNull(box);
            _out.WriteLine($"here z {here[^1].Z:F6} m, apart z {apart[^1].Z:F6} m; process {box!.ProcessId}, integrity 0x{box.IntegrityLevel:X}, memory limit {box.JobMemoryLimitMb:F0} MB");
            Assert.True(here[^1].Z < 0.5 && here[^1].Z > 0.3, "the script holds the body up only partly: it sinks slowly");
            for (int i = 0; i < here.Count; i++) Assert.Equal(here[i], apart[i]);   // bit for bit, the raycast, the wind and the random stream too
            Assert.Equal(1024, box.JobMemoryLimitMb, 6);
            if (SandboxSecurity.LowTemp != null) Assert.Equal(0x1000, box.IntegrityLevel);
            var logs = p1.Sdk.DrainEvents();
            Assert.Contains(logs, e => e.Message.StartsWith("gap ", StringComparison.Ordinal));   // its log lines come back
            int pid = box.ProcessId;
            p1.Sdk.Stop();
            Assert.Throws<ArgumentException>(() => System.Diagnostics.Process.GetProcessById(pid));   // gone with the run
        }

        [ScriptSandboxFact]
        public void AScriptApartCannotTakeTheComputersMemory()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            double limit = ScriptSandbox.MemoryLimitMb;
            ScriptSandbox.MemoryLimitMb = 300;
            try
            {
                foreach (string native in new[] { "0", "1" })
                {
                    // 16 MB more at every step, the runtime's own memory or native: 1.6 GB if nothing held it
                    var path = Fly(true, out var p, "Glutton", 100, new Dictionary<string, string> { ["Native"] = native });
                    var events = p.Sdk!.DrainEvents();
                    _out.WriteLine($"native {native}: " + string.Join("\n", events.Select(e => e.ToString()).Distinct().Take(4)));
                    Assert.Contains(events, e => e.Level == SdkEventLevel.Error);
                    Assert.True(path[^1].Z < path[0].Z);   // the world goes on: the body falls
                    p.Sdk.Stop();
                }
            }
            finally
            {
                ScriptSandbox.MemoryLimitMb = limit;
            }
        }

        /// <summary>[esp32-linux] What Linux says of a process's memory: its own pages, not the files it maps.</summary>
        [Fact]
        public void AProcessesOwnMemoryIsReadFromItsPages()
        {
            Assert.Equal((25000L - 9000) * 4096, LinuxMemoryHold.OwnBytes("68000000 25000 9000 20 0 60000 0\n", 4096));
            Assert.Equal(0, LinuxMemoryHold.OwnBytes("100 10 12 0 0 0 0\n", 4096));
            Assert.Equal(-1, LinuxMemoryHold.OwnBytes("", 4096));
        }

        [ScriptSandboxFact]
        public void AScriptApartCannotWriteTheUsersFilesNorHangTheWorld()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            if (SandboxSecurity.LowTemp == null) return;   // low integrity is a Windows thing
            string dir = Path.Combine(Path.GetTempPath(), "rw-sandbox-escape-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string target = Path.Combine(dir, "escaped.txt");
                Fly(true, out var p, "EscapeProbe", 5, new Dictionary<string, string> { ["path"] = target });
                Assert.False(File.Exists(target));
                var events = p.Sdk!.DrainEvents();
                _out.WriteLine(string.Join("\n", events.Select(e => e.ToString())));
                Assert.Contains(events, e => e.Level == SdkEventLevel.Error && e.Message.Contains("UnauthorizedAccessException"));
                p.Sdk.Stop();
            }
            finally
            {
                Directory.Delete(dir, true);
            }

            int timeout = ScriptSandbox.TimeoutMs;
            ScriptSandbox.TimeoutMs = 1500;
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var path = Fly(true, out var q, "Forever", 40);
                watch.Stop();
                _out.WriteLine($"40 steps with a script that never returns after 9.5 ms: {watch.Elapsed.TotalSeconds:F1} s");
                Assert.InRange(watch.Elapsed.TotalSeconds, 1, 10);
                Assert.False(q.Sdk!.Sandbox?.Alive ?? false);   // its process was stopped
                Assert.True(path[^1].Z < path[0].Z);   // and the world went on: the body falls
                Assert.Contains(q.Sdk.Status, s => s.Errors > 0);
            }
            finally
            {
                ScriptSandbox.TimeoutMs = timeout;
            }
        }
    }
}
