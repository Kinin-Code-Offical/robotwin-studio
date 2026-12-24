using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Fmi;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;
using RobotTwin.CoreSim.Sdk.Scripting;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [betik-ayri] A world's scripts that are to run apart run there with all of their code: nothing of theirs, not even a constructor
    /// that only gives a parameter its first value, runs in the process that loads them.
    /// </summary>
    [Collection("SharedTypes")]   // one list of script types for the whole process: a class that loads scripts takes away another's
    public sealed class ScriptApartTests
    {
        private readonly ITestOutputHelper _out;

        public ScriptApartTests(ITestOutputHelper output) => _out = output;

        private const string Source = @"
using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;

namespace ApartProbes
{
    public static class Here
    {
        public static void Mark(string what) => AppDomain.CurrentDomain.SetData(""apart-probe-"" + what, ""ran"");
    }

    [Behavior(""Kick"")]
    public sealed class Kick : WorldBehavior
    {
        private readonly double _first;

        public Kick()
        {
            Here.Mark(""behaviour"");
            _first = 0.25;
            Force = 2 * _first;
        }

        [Parameter(""force"", Unit = ""N"")] public double Force { get; set; }

        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            var wind = ctx.Air.WindAt(ctx.Self.Position);   // another script's: asked for while this one runs
            ctx.Publish(""wind"", wind.Y);
            ctx.Self.ApplyForce(new Vec3(Force, 0.01 * wind.Y, 0));
        }
    }

    [Behavior(""Pull"")]
    public sealed class Pull : ForceField
    {
        private double _x;

        public Pull() => Here.Mark(""field"");

        [Parameter(""rate"")] public double Rate { get; set; } = 5;

        public override void Configure(IReadOnlyDictionary<string, string> parameters, ForceFieldSpec spec) => _x = spec.X;

        public override bool Affects(ISimBody body) => body.Mass < 0.3;

        public override (Vec3 Force, Vec3 Torque) Evaluate(ISimBody body, IBehaviorContext ctx)
        {
            ctx.Publish(""pulled"", ctx.Time);
            return (new Vec3(Rate * (_x - body.Position.X), 0, 0.3 * ctx.Random.NextDouble()), new Vec3(0, 0, 1e-4));
        }
    }

    public sealed class Breeze : IWindSource
    {
        public Breeze() => Here.Mark(""wind"");

        public Vec3 WindAt(Vec3 point, double time) => new Vec3(0, 6 + 3 * point.Z + Math.Sin(20 * time), 0);
    }

    public sealed class Own : IPartProvider
    {
        public Own() => Here.Mark(""parts"");

        public IEnumerable<PartDefinition> Parts()
        {
            yield return new PartDefinition { Id = ""apart-probe-part"", Name = ""Probe"", Category = ""Probe"", Build = c => { } };
        }

        public IEnumerable<PartPreset> Presets() => Array.Empty<PartPreset>();
    }
}";

        private static readonly string[] Kinds = { "behaviour", "field", "wind", "parts" };

        private static readonly Lazy<string> Built = new Lazy<string>(() =>
        {
            var built = ScriptCompiler.Build(new[] { ("Apart.cs", Source) }, "ApartProbes", workRoot: Path.Combine(Path.GetTempPath(), "rw-apart-scripts"));
            if (!built.Success) throw new InvalidOperationException(built.Summary + "\n" + built.Output);
            return built.AssemblyPath!;
        });

        private static IEnumerable<string> RanHere() => Kinds.Where(k => AppDomain.CurrentDomain.GetData("apart-probe-" + k) != null);

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, -o.SizeZ / 2), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ / 2), MassKg = o.MassKg ?? 0.05 };

        private List<Vec3> Run(bool? apart, out WorldPhysics physics)
        {
            var w = new WorldDocument();
            var big = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.8 });
            big.MassKg = 0.4;
            var small = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 0.5, Z = 0.8 });
            small.MassKg = 0.1;
            w.Sdk.Behaviors.Add(new BehaviorAttachment { Id = "B1", ObjectId = big.Id, Type = "script:ApartProbes.Kick", Name = "Kick" });
            w.Sdk.Fields.Add(new ForceFieldSpec { Id = "F1", Name = "Pull", Kind = "plugin", PluginType = "script:ApartProbes.Pull", X = 0.1, Parameters = { ["Rate"] = "4" } });
            w.Sdk.Fields.Add(new ForceFieldSpec { Id = "F2", Name = "Breeze", Kind = "plugin", PluginType = "script:ApartProbes.Breeze" });
            using (WorldSdkRuntime.IsolationScope(apart)) physics = WorldPhysics.Build(w, Geometry, null);
            var path = new List<Vec3>();
            for (int i = 0; i < 100; i++)
            {
                physics.Advance(1e-3, null);
                path.Add(physics.Scene.FindBody(big.Id)!.Position);
                path.Add(physics.Scene.FindBody(small.Id)!.Position);
            }

            foreach (var e in physics.Sdk!.DrainEvents().Take(10)) _out.WriteLine(e.ToString());
            return path;
        }

        /// <summary>
        /// A world from elsewhere plays without a question because its scripts run apart. Loading them made one of each of their types in the
        /// app's own process, a script's force field and wind ran there too, and its behaviours could not be made in the other one.
        /// </summary>
        [ScriptSandboxFact]
        public void ScriptsThatRunApartRunNothingHere()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            foreach (string k in Kinds) AppDomain.CurrentDomain.SetData("apart-probe-" + k, null);
            var host = new PluginHost(BehaviorRegistry.Shared, new PartLibrary());
            var loaded = host.LoadScripts(Built.Value);
            Assert.Null(loaded.Error);
            Assert.Empty(RanHere());   // loaded, its types and their parameters known, and nothing of it ran
            Assert.Equal(new[] { "Breeze", "Kick", "Own", "Pull" }, loaded.Types.Select(t => t.Type.Name).OrderBy(n => n, StringComparer.Ordinal));
            var force = loaded.Types.Single(t => t.Name == "Kick").Parameters.Single();
            Assert.Equal(("Force", "N", "0.5"), (force.Name, force.Unit, force.DefaultText));   // its first value is the constructor's: worked out apart

            var apart = Run(true, out var physics);
            Assert.True(physics.Sdk!.Sandbox?.Alive ?? false);
            Assert.All(physics.Sdk.Status, s => Assert.True(s.Active && s.Errors == 0, s.Name + ": " + s.LastError));
            Assert.Equal(3, physics.Sdk.Status.Count);
            Assert.Empty(RanHere());
            Assert.True(physics.Sdk.Read("pulled") > 0.09);
            Assert.InRange(physics.Sdk.Read("wind"), 7.3, 9.5);
            physics.Sdk.Stop();

            // a world built only to look at (the cables' way, a check of its joints) runs none of them, here or apart
            Run(null, out physics);
            Assert.Null(physics.Sdk!.Sandbox);
            Assert.Empty(physics.Sdk.Status);
            Assert.Empty(RanHere());
            Assert.Throws<InvalidOperationException>(() => BehaviorRegistry.Create(loaded.Types.Single(t => t.Name == "Kick"), null));

            // and a run that asks for them here gets them apart, as their file is not trusted
            Assert.Equal(apart, Run(false, out physics));
            Assert.True(physics.Sdk!.Sandbox?.Alive ?? false);
            physics.Sdk.Stop();
            Assert.Empty(RanHere());

            // the same scripts, trusted: they run here, and the world moves bit for bit the same
            Assert.Null(host.LoadScripts(Built.Value, trusted: true).Error);
            foreach (string k in Kinds) AppDomain.CurrentDomain.SetData("apart-probe-" + k, null);   // loading made one of each
            var here = Run(false, out _);
            Assert.Equal(new[] { "behaviour", "field", "wind" }, RanHere());
            Assert.Equal(here, apart);
            Assert.True(here[^1].X < 0.5 && here[^1].Y > 0, "the field pulls and the wind pushes");
        }

        /// <summary>The parts of a script are code in the circuit's solver: they come only with scripts that are trusted.</summary>
        [ScriptSandboxFact]
        public void AScriptsOwnPartsComeOnlyWhenItIsTrusted()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var parts = new PartLibrary();
            var loaded = new PluginHost(new BehaviorRegistry(), parts).LoadScripts(Built.Value);
            Assert.Null(parts.Find("apart-probe-part"));
            Assert.Empty(loaded.PartIds);
            loaded = new PluginHost(new BehaviorRegistry(), parts).LoadScripts(Built.Value, trusted: true);
            Assert.NotNull(parts.Find("apart-probe-part"));
            Assert.Equal(new[] { "apart-probe-part" }, loaded.PartIds);
        }
    }
}
