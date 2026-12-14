using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yuk-eklem] Timed loads on hinges and slides: a twist between two parts, a speed and a place kept.</summary>
    public class JointLoadTests
    {
        private readonly ITestOutputHelper _out;

        public JointLoadTests(ITestOutputHelper output) => _out = output;

        /// <summary>Two bars on one hinge along z (the second none: hung on the world), or a block on a slide along x.</summary>
        private static (WorldPhysics P, SceneJoint Joint, WorldDocument W) Make(bool slide, bool onWorld, double gravity, Action<WorldJoint>? also, params TimedLoad[] loads)
        {
            var w = new WorldDocument { Loads = new List<TimedLoad>() };
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            w.Sdk.Aero.Drag = false;
            var a = w.AddBody("box", 0.2, 0.02, 0.02, new WorldPose { X = 0.1, Z = 1 }, "ÇELİK");
            a.MassKg = 0.5;
            string? b = null;
            if (!onWorld)
            {
                var other = w.AddBody("box", 0.1, 0.02, 0.02, new WorldPose { X = -0.05, Z = 1 }, "ÇELİK");
                other.MassKg = 0.3;
                b = other.Id;
            }

            var j = new WorldJoint { Id = "J1", Name = "omuz", Kind = slide ? WorldJointKind.Slider : WorldJointKind.Hinge, ObjectA = a.Id, ObjectB = b, AnchorZ = 1.01, AxisX = slide ? 1 : 0, AxisY = onWorld && !slide ? 1 : 0, AxisZ = slide || onWorld ? 0 : 1 };
            also?.Invoke(j);
            w.Joints.Add(j);
            foreach (var l in loads)
            {
                l.Id = "L" + (w.Loads.Count + 1);
                l.Target = "J1";
                Assert.Null(l.Problem());
                w.Loads.Add(l);
            }

            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var x in p.Scene.Bodies) x.LinearDrag = x.AngularDrag = x.LinearDamping = x.AngularDamping = 0;
            return (p, p.Scene.Joints.First(x => x.Id == "J1"), w);
        }

        private static void Run(WorldPhysics p, double until, Action? each = null)
        {
            while (p.Scene.Time < until - 1e-9)
            {
                p.Advance(p.Step, null);
                each?.Invoke();
            }
        }

        [Fact]
        public void ATwistBetweenTwoPartsTurnsThemAgainstEachOtherAndGivesTheWorldNothing()
        {
            var (p, j, _) = Make(false, false, 0, null, new TimedLoad { Kind = TimedLoadKind.JointForce, X = 0.02, Duration = 0.5 });
            Run(p, 0.5);
            var bodies = p.Scene.Bodies.Where(b => !b.IsStatic).ToList();
            var linear = bodies.Aggregate(Vec3.Zero, (s, b) => s + b.Velocity * b.Mass);
            double about = bodies.Sum(b => b.Mass * b.Position.Cross(b.Velocity).Z + b.Inertia.Z * b.AngularVelocity.Z);
            _out.WriteLine($"joint {j.Speed:F4} rad/s; momentum {linear.Length:E2} N·s, {about:E2} N·m·s");
            Assert.True(Math.Abs(j.Speed) > 3);
            Assert.InRange(linear.Length, 0, 1e-9);
            Assert.InRange(Math.Abs(about), 0, 1e-9);
        }

        [Fact]
        public void APushAlongASlideIsItsMassTimesItsAcceleration()
        {
            var (p, j, _) = Make(true, true, 0, null, new TimedLoad { Kind = TimedLoadKind.JointForce, XOf = "3*sin(pi*t)", Duration = 1 });
            Run(p, 1);
            double speed = 3 * 2 / Math.PI / 0.5;   // ∫ 3·sin(πt) over 1 s, on 0.5 kg
            _out.WriteLine($"{j.Speed:F6} of {speed:F6} m/s");
            Assert.InRange(Math.Abs(j.Speed), speed - 1e-5, speed + 1e-5);
        }

        [Fact]
        public void AnArmFollowsThePlaceItIsGivenAgainstItsWeight()
        {
            var (p, j, _) = Make(false, true, 9.81, null, new TimedLoad { Kind = TimedLoadKind.JointPosition, XOf = "0.6*sin(2*pi*t)", Duration = 3 });
            p.EnergyBalance();
            double worst = 0;
            Run(p, 3 - 1e-3, () => worst = p.Scene.Time > 0.3 ? Math.Max(worst, Math.Abs(j.Angle - 0.6 * Math.Sin(2 * Math.PI * p.Scene.Time))) : 0);
            double off = p.EnergyBalance().First(a => a.Account == EnergyAccount.Mechanical).Unaccounted;
            _out.WriteLine($"off its path by {worst * 1000:F4} mrad at most; the books by {off:E2} J; holds it with {p.TimedLoadNow("L1")!.Value.Torque.Length:F3} N·m");
            Assert.InRange(worst, 0, 1e-3);
            Assert.InRange(Math.Abs(off), 0, 2e-3);
        }

        /// <summary>Its functions read the joint's place: a twist of 0.02 − 0.5·x is a spring about 0.04 rad, and let go at 0 the arm swings to 0.08 and back.</summary>
        [Fact]
        public void ATwistThatReadsTheJointsPlaceIsASpring()
        {
            var (p, j, _) = Make(false, true, 0, null, new TimedLoad { Kind = TimedLoadKind.JointForce, XOf = "0.02 - 0.5*x", Duration = 10 });
            double most = 0, back = 1;
            Run(p, 4, () =>
            {
                most = Math.Max(most, j.Angle);
                if (p.Scene.Time > 1.5 && most > 0.07) back = Math.Min(back, j.Angle);
            });
            _out.WriteLine($"swings from {back * 1000:F3} to {most * 1000:F3} mrad");
            Assert.InRange(most, 0.0798, 0.0802);
            Assert.InRange(back, -3e-4, 3e-4);

            // a stiff one, 46 turns a second: read at the step's beginning it doubled its swing in a tenth of a second
            (p, j, _) = Make(false, true, 0, null, new TimedLoad { Kind = TimedLoadKind.JointForce, XOf = "0.02 - 600*x", Duration = 10 });
            most = 0;
            Run(p, 2, () => most = Math.Max(most, j.Angle));
            _out.WriteLine($"stiff: to {most * 1e6:F3} of {2 * 0.02 / 600 * 1e6:F3} µrad");
            Assert.InRange(most, 0.9 * 2 * 0.02 / 600, 1.1 * 2 * 0.02 / 600);
        }

        [Fact]
        public void TheJointsOwnMotorWaitsAndGoesOn()
        {
            void Motor(WorldJoint j) => (j.Drive, j.DriveTarget, j.DriveForce) = (WorldJoint.DriveSpeedMode, 90, 50);
            var (p, j, _) = Make(false, true, 0, Motor, new TimedLoad { Kind = TimedLoadKind.JointSpeed, X = -2, Start = 0.5, Duration = 0.5 });
            Run(p, 0.5);
            Assert.Equal(Math.PI / 2, j.Speed, 4);
            Run(p, 0.9);
            Assert.Equal(-2, j.Speed, 4);
            Run(p, 1.5);
            Assert.Equal(Math.PI / 2, j.Speed, 4);
            Assert.Equal(50, j.MaxTorque);

            // a held speed with a limit gives way to what is stronger
            (p, j, _) = Make(false, true, 9.81, null, new TimedLoad { Kind = TimedLoadKind.JointSpeed, X = 0, Duration = 1, Limit = 0.1 });
            Run(p, 0.5);
            Assert.True(Math.Abs(j.Angle) > 0.1);
        }

        [Fact]
        public void ACopyTakesItsJointsLoadsAndARemovedPartLeavesNone()
        {
            var (_, _, w) = Make(false, false, 0, null, new TimedLoad { Kind = TimedLoadKind.JointForce, X = 1, Duration = 1 });
            WorldFragment.Take(w, w.Objects.Select(o => o.Id).ToList()).PasteInto(w, new Vec3(1, 0, 0));
            Assert.Equal(2, w.Loads!.Count);
            Assert.Equal(w.Joints[1].Id, w.Loads[1].Target);
            w.Remove(w.Objects[0]);
            Assert.Single(w.Loads!);
        }

        [Fact]
        public void TheApiFindsTheJointByItsName()
        {
            var (_, _, w) = Make(true, true, 0, null);
            using var s = new ApiSession();
            JsonNode Call(string method, string json) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!;
            Call("world.load", new JsonObject { ["world_json"] = w.ToJson(), ["firmware"] = false }.ToJsonString());
            var load = Call("load.add", "{\"target\":\"omuz\",\"kind\":\"joint_force\",\"value\":\"2*t\",\"duration\":1}");
            _out.WriteLine(load.ToJsonString());
            Assert.Equal("J1", (string?)load["result"]!["target"]);
            Assert.Equal("N", (string?)load["result"]!["unit"]);
            Assert.Equal("2*t", (string?)load["result"]!["value"]);
            Assert.Contains("unknown_joint", Call("load.add", "{\"target\":\"yok\",\"kind\":\"joint_speed\",\"value\":1,\"duration\":1}").ToJsonString());
            Assert.Contains("in place of vector", Call("load.add", "{\"target\":\"omuz\",\"kind\":\"joint_speed\",\"vector\":[1,0,0],\"duration\":1}").ToJsonString());
        }
    }
}
