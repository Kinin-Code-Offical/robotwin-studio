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
    /// <summary>
    /// [betik-saglam] What a world's script may print or work out wrong does not stop the scripts: in their own process they do what they
    /// do in this one, and a value that is no number stays out of the world and is told.
    /// </summary>
    [Collection("SharedTypes")]   // one list of script types for the whole process: a class that loads scripts takes away another's
    public sealed class ScriptFaultTests
    {
        private readonly ITestOutputHelper _out;

        public ScriptFaultTests(ITestOutputHelper output) => _out = output;

        private const string Source = @"
using System;
using System.Linq;
using RobotTwin.CoreSim.Sdk;
using RobotTwin.CoreSim.Mechanics;

namespace FaultProbes
{
    [Behavior(""Talker"")]
    public sealed class Talker : WorldBehavior
    {
        public override void OnStart(IBehaviorContext ctx) => Console.WriteLine(""ready"");

        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            if (ctx.StepIndex % 10 == 0)
            {
                Console.Write(""z = "");
                Console.WriteLine(""{0:0.0}"", 1.5);
                Console.Error.WriteLine(""careful"");
            }

            ctx.Self.ApplyForce(new Vec3(0, 0, ctx.Self.Mass * 9.0));
        }
    }

    [Behavior(""Shouter"")]
    public sealed class Shouter : WorldBehavior
    {
        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            using (var o = Console.OpenStandardOutput()) o.Write(new byte[] { 104, 101, 121, 32 }, 0, 4);
            ctx.Self.ApplyForce(new Vec3(0, 0, ctx.Self.Mass * 9.0));
        }
    }

    [Behavior(""Asker"")]
    public sealed class Asker : WorldBehavior
    {
        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            var self = ctx.Self;
            double volts = ctx.Circuit.Voltage(""nothing"", ""1""), signal = ctx.Circuit.Signal(""nothing"");
            if (!double.IsNaN(volts) || !double.IsNaN(signal)) ctx.Warn(""a circuit?"");
            ctx.Publish(""count"", ctx.StepIndex + 0.5);
            ctx.Publish(""twice"", 2 * ctx.Read(self.Name + "".count""));   // what it gave just before
            if (ctx.StepIndex == 20)
            {
                self.Teleport(new Vec3(5, 0, 2), new Quat(2, 0, 0, 0));
                ctx.Raycast(new Vec3(5, 0, 9), new Vec3(0, 0, -1), 20, out var hit);   // where it stands now
                ctx.Log(""met "" + (hit.Body?.Name ?? ""nothing"") + "" "" + Math.Round(hit.Distance, 6) + "" "" + self.Orientation.W + "" "" + self.LocalToWorld(Vec3.UnitX).X);
            }

            if (ctx.StepIndex == 30)
            {
                self.IsKinematic = true;
                ctx.Log(""held "" + self.IsStatic + "" "" + double.IsPositiveInfinity(self.Mass));
                self.SetVelocity(new Vec3(1, 0, 0), Vec3.Zero);
                foreach (var b in ctx.Bodies) if (b != self && b.IsStatic) b.SetVelocity(new Vec3(7, 0, 0), Vec3.Zero);
                ctx.Log(""speeds "" + string.Join("" "", System.Linq.Enumerable.Select(ctx.Bodies, b => Math.Round(b.Velocity.X, 6))));
            }
        }
    }

    [Behavior(""Loner"")]
    public sealed class Loner : WorldBehavior
    {
        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            if (ctx.StepIndex != 5) return;
            new System.Threading.Thread(() => throw new InvalidOperationException(""lost its way"")).Start();
            System.Threading.Thread.Sleep(3000);
        }
    }

    [Behavior(""Numbers"")]
    public sealed class Numbers : WorldBehavior
    {
        public override void OnStep(IBehaviorContext ctx, double dt)
        {
            var self = ctx.Self;
            double none = Math.Sqrt(-1 - self.Mass);
            var bad = new Vec3(none, 0, 1);
            var wheel = ctx.Joints.First();
            wheel.MaxTorque = double.PositiveInfinity;   // no limit
            wheel.Drive = JointDrive.Velocity;
            wheel.TargetSpeed = 3;
            wheel.Damping = 0.02;
            bool hit = ctx.Raycast(self.Position, new Vec3(0, 0, 1), double.PositiveInfinity, out var up, self);
            hit |= ctx.Raycast(self.Position, new Vec3(0, 0, -1), double.PositiveInfinity, out var down, self);
            int still = ctx.Bodies.Count(b => double.IsPositiveInfinity(b.Mass));
            self.ApplyForce(new Vec3(0, 0, self.Mass * (9 + 0.1 * still + (hit ? 0.1 * down.Distance : 0))));
            self.ApplyForce(bad);
            self.ApplyTorque(bad);
            self.ApplyForceAtPoint(new Vec3(0, 0, 1), bad);
            ctx.Publish(""ratio"", 1 / (dt - dt));
            ctx.Publish(""none"", none);
            if (ctx.StepIndex < 100) return;
            wheel.TargetSpeed = none;
            wheel.TargetAngle = none;
            wheel.Damping = none;
            wheel.Stiffness = double.NegativeInfinity;
            wheel.MaxTorque = none;
            self.SetVelocity(bad, Vec3.Zero);
            self.Teleport(bad, Quat.Identity);
            self.Teleport(self.Position, new Quat(0, 0, 0, 0));
            self.DragArea = bad;
        }
    }
}";

        private static readonly Lazy<Assembly> Probes = new Lazy<Assembly>(() =>
        {
            var built = ScriptCompiler.Build(new[] { ("Faults.cs", Source) }, "FaultProbes", workRoot: Path.Combine(Path.GetTempPath(), "rw-fault-scripts"));
            if (!built.Success) throw new InvalidOperationException(built.Summary + "\n" + built.Output);
            var asm = Assembly.LoadFrom(built.AssemblyPath!);
            foreach (var t in asm.GetExportedTypes()) BehaviorRegistry.Shared.RegisterType(t, BehaviorRegistry.ScriptId);
            return asm;
        });

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, -o.SizeZ / 2), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ / 2), MassKg = o.MassKg ?? 0.05 };

        /// <summary>A box with a wheel on a hinge and a script on the box, above a shelf that is fixed in the world.</summary>
        private static WorldPhysics World(bool apart, string type, out string box, out string wheel, bool hinge = true)
        {
            _ = Probes.Value;
            var w = new WorldDocument();
            w.Sdk.Aero.Drag = false;
            var o = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.8 });
            o.MassKg = 0.4;
            var r = w.AddBody("box", 0.06, 0.02, 0.06, new WorldPose { Y = 0.08, Z = 0.8 });
            r.MassKg = 0.05;
            var shelf = w.AddBody("box", 0.6, 0.6, 0.02, new WorldPose { Z = 0.3 });
            shelf.IsStatic = true;
            if (hinge) w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = r.Id, ObjectB = o.Id, AxisX = 0, AxisY = 1, AxisZ = 0 });
            w.Sdk.Behaviors.Add(new BehaviorAttachment { Id = "B1", ObjectId = o.Id, Type = "script:FaultProbes." + type, Name = type });
            (box, wheel) = (o.Id, r.Id);
            using (WorldSdkRuntime.IsolationScope(apart)) return WorldPhysics.Build(w, Geometry, null);
        }

        private static List<(Vec3 P, Vec3 W)> Move(WorldPhysics physics, string box, string wheel, int steps)
        {
            var path = new List<(Vec3, Vec3)>();
            for (int i = 0; i < steps; i++)
            {
                physics.Advance(1e-3, null);
                path.Add((physics.Scene.FindBody(box)!.Position, physics.Scene.FindBody(wheel)!.AngularVelocity));
            }

            return path;
        }

        /// <summary>
        /// Console.WriteLine is the first thing many a script does. What it printed stood between the answers of the scripts' process: the
        /// script counted as failed, and was switched off at its third line.
        /// </summary>
        [ScriptSandboxFact]
        public void WhatAScriptPrintsIsItsLog()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var here = Move(World(false, "Talker", out string box, out string wheel), box, wheel, 100);
            var physics = World(true, "Talker", out box, out wheel);
            var apart = Move(physics, box, wheel, 100);
            var events = physics.Sdk!.DrainEvents();
            foreach (var e in events.Take(8)) _out.WriteLine(e.ToString());
            Assert.True(physics.Sdk.Sandbox!.Alive);
            Assert.Equal(here, apart);
            Assert.DoesNotContain(events, e => e.Level == SdkEventLevel.Error);
            var said = events.Where(e => e.Source == "Talker").Select(e => (e.Message, e.Level)).ToList();
            Assert.Equal(("ready", SdkEventLevel.Info), said[0]);
            Assert.Equal(10, said.Count(e => e == ("z = 1.5", SdkEventLevel.Info)));
            Assert.Equal(10, said.Count(e => e == ("careful", SdkEventLevel.Warning)));
            physics.Sdk.Stop();
        }

        /// <summary>
        /// What a script, or a library it brings, writes straight to the process's output (no line of its own, past the console) does not stand
        /// in the conversation.
        /// </summary>
        [ScriptSandboxFact]
        public void WhatIsWrittenPastTheConsoleIsNoAnswer()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var here = Move(World(false, "Shouter", out string box, out string wheel), box, wheel, 40);
            var physics = World(true, "Shouter", out box, out wheel);
            var apart = Move(physics, box, wheel, 40);
            foreach (var e in physics.Sdk!.DrainEvents().Take(4)) _out.WriteLine(e.ToString());
            Assert.True(physics.Sdk.Sandbox!.Alive);
            Assert.Equal(here, apart);
            physics.Sdk.Stop();
        }

        /// <summary>
        /// What a script asks is answered of the world as its own calls just left it; a pin that is not there has no voltage, and that is an
        /// answer too (it ended the conversation in the middle).
        /// </summary>
        [ScriptSandboxFact]
        public void AScriptApartReadsWhatItJustDid()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            System.Globalization.CultureInfo.CurrentCulture = RobotTwin.CoreSim.Formats.TextCulture.Turkish;   // a script writes and reads numbers the same way on every computer
            var first = World(false, "Asker", out string box, out string wheel, false);
            var here = Move(first, box, wheel, 60);
            Assert.Equal(RobotTwin.CoreSim.Formats.TextCulture.Turkish, System.Globalization.CultureInfo.CurrentCulture);
            System.Globalization.CultureInfo.CurrentCulture = culture;
            var second = World(true, "Asker", out box, out wheel, false);
            var apart = Move(second, box, wheel, 60);
            var told = second.Sdk!.DrainEvents().Select(e => e.ToString()).ToList();
            foreach (string e in told) _out.WriteLine(e);
            Assert.Equal(first.Sdk!.DrainEvents().Select(e => e.ToString()), told);
            Assert.Equal(here, apart);
            Assert.Equal((59.5, 119.0), (second.Sdk.Read("count"), second.Sdk.Read("twice")));
            Assert.Contains(told, e => e.EndsWith("met Kutu 6.95 1 6", StringComparison.Ordinal));
            Assert.Contains(told, e => e.EndsWith("held True True", StringComparison.Ordinal));
            Assert.Contains(told, e => e.EndsWith("speeds 1 0 0", StringComparison.Ordinal));
            second.Sdk.Stop();
        }

        /// <summary>An exception on a thread of the script's own ends its process, here it would end the app; the event says what it was.</summary>
        [ScriptSandboxFact]
        public void AScriptsOwnThreadEndsOnlyItsProcessWithAReason()
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var physics = World(true, "Loner", out string box, out string wheel);
            var path = Move(physics, box, wheel, 20);
            var events = physics.Sdk!.DrainEvents();
            foreach (var e in events) _out.WriteLine(e.ToString());
            Assert.Contains(events, e => e.Level == SdkEventLevel.Error && e.Message.Contains("InvalidOperationException: lost its way"));
            Assert.Contains(events, e => CatalogueEnglish.Say(e.Message).Contains("the scripts' process ended (exit code"));
            Assert.True(path[^1].P.Z < path[4].P.Z, "the world goes on");
            physics.Sdk.Stop();
        }

        /// <summary>
        /// A division by zero, a limit that is none, a ray without an end, a body fixed in the world (its mass has no end): JSON has no word
        /// for them, and the scripts' process ended with every script of the world.
        /// </summary>
        [ScriptSandboxTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void AValueThatIsNoNumberStaysOutOfTheWorld(bool isolated)
        {
            SandboxedFmuInstance.HostPath = FmuSandboxTests.Host;
            var physics = World(isolated, "Numbers", out string box, out string wheel);
            var path = Move(physics, box, wheel, 200);
            var events = physics.Sdk!.DrainEvents();
            foreach (var e in events.Take(20)) _out.WriteLine(e.ToString());
            Assert.All(physics.Sdk.Status, s => Assert.True(s.Active && s.Errors == 0, s.LastError));
            _out.WriteLine($"box z {path[^1].P.Z:0.0000} m, wheel {path[99].W.Y:0.000} and {path[^1].W.Y:0.000} rad/s");
            Assert.InRange(path[^1].P.Z, 0.76, 0.77);   // held up only partly: 0.4 kg × 9.14 N/kg on 0.45 kg leave 1.7 m/s² down, 34 mm in 0.2 s
            Assert.True(Math.Abs(path[99].W.Y) > 1, "the joint turns: its torque has no limit");
            Assert.Equal(3, path[^1].W.Y, 3);   // the last speed that was one, 3 rad/s, is held
            Assert.True(double.IsPositiveInfinity(physics.Sdk.Read("ratio")));
            Assert.True(double.IsNaN(physics.Sdk.Read("none")));
            var told = events.Where(e => e.Source == "Numbers").ToList();
            Assert.All(told, e => Assert.Equal(SdkEventLevel.Warning, e.Level));
            Assert.Equal(told.Count, told.Select(e => e.Message).Distinct().Count());   // each kind once, not at every step
            foreach (string of in new[] { "force", "torque", "speed", "velocity", "position", "damping", "stiffness" })
                Assert.Contains(told, e => e.Code == EventCodes.ScriptValueRefused && e.English!.Contains(" " + of + " given for "));
            if (isolated)
            {
                Assert.True(physics.Sdk.Sandbox!.Alive);
                Assert.Equal(Move(World(false, "Numbers", out string b, out string r), b, r, 200), path);
            }

            physics.Sdk.Stop();
        }
    }

    /// <summary>As <see cref="ScriptSandboxFactAttribute"/>, with cases.</summary>
    public sealed class ScriptSandboxTheoryAttribute : TheoryAttribute
    {
        public ScriptSandboxTheoryAttribute() => Skip = new ScriptSandboxFactAttribute().Skip;
    }
}
