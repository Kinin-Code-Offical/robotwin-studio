using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[elle-cekme] A part taken hold of in the running world: it comes to the place it is pulled to, by a force no larger than the grip, and the pull can be given again as a clip.</summary>
    public class HandPullTests
    {
        private readonly ITestOutputHelper _out;

        public HandPullTests(ITestOutputHelper output) => _out = output;

        private static (WorldPhysics P, WorldObject Box, SceneBody Body) OneBox(double gravity = 9.81)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), "ÇELİK");
            box.MassKg = 2;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            return (p, box, p.Scene.Bodies.First(b => b.Tag == box));
        }

        [Fact]
        public void ALiftedBoxHangsFromThePointItIsHeldAt()
        {
            var (p, box, body) = OneBox();
            for (int i = 0; i < 200; i++) p.Advance(p.Step, null);
            Assert.True(p.BeginPull(box.Id, body.Position + new Vec3(0, 0, 0.05)));
            p.MovePull(new Vec3(0.2, 0.1, 0.5));
            double up = 0, was = 0;   // the mean over the last four seconds: it swings from its point as it hangs
            for (int i = 0; i < 6000; i++)
            {
                p.Advance(p.Step, null);
                if (i == 1999) was = body.Velocity.Z;
                if (i >= 2000) up += p.Pull!.Force.Z / 4000;
            }

            var pull = p.Pull!;
            _out.WriteLine($"the held point {(pull.Point - pull.Target).Length * 1000:F3} mm off, {up:F3} N up of {2 * 9.81:F3}; grip {pull.Limit:F0} N");
            Assert.InRange((pull.Point - pull.Target).Length, 0, 2e-3);
            up -= 2 * (body.Velocity.Z - was) / 4;   // (what its swing took)
            Assert.InRange(up, 2 * 9.81 * 0.999, 2 * 9.81 * 1.001);
            Assert.InRange(pull.Limit, 2 * 9.81 * 11.9, 2 * 9.81 * 12.1);
            p.EndPull();
            Assert.Null(p.Pull);
            Assert.Empty(p.Scene.Holds);
            for (int i = 0; i < 4000; i++) p.Advance(p.Step, null);
            Assert.InRange(body.Position.Z, 0.049, 0.051);   // dropped, and come to lie on one of its faces
        }

        [Fact]
        public void ItDoesNotPullHarderThanItsGripAndTakesHoldOfNothingThatIsFixed()
        {
            var w = new WorldDocument();
            var wall = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), "ÇELİK");
            wall.IsStatic = true;
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 0.3 }, "ÇELİK");
            box.MassKg = 20;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            Assert.False(p.BeginPull(wall.Id, new Vec3(0, 0, 0.1)));
            Assert.Null(p.Pull);
            for (int i = 0; i < 200; i++) p.Advance(p.Step, null);
            Assert.True(p.BeginPull(box.Id, new Vec3(0.3, 0, 0.1), 50));
            p.MovePull(new Vec3(0.3, 0, 2));
            for (int i = 0; i < 500; i++) p.Advance(p.Step, null);
            _out.WriteLine($"pulled with {p.Pull!.Force.Z:F2} N, the 20 kg box at {p.PoseOf(box.Id)!.Value.Position.Z * 1000:F2} mm");
            Assert.InRange(p.Pull.Force.Z, 49.9, 50.1);
            Assert.InRange(p.PoseOf(box.Id)!.Value.Position.Z, -1e-4, 1e-4);   // 196 N of weight: it stays
        }

        /// <summary>A thrown box, and the same world run again with the recorded pull as a clip: the same push, the same throw.</summary>
        [Fact]
        public void ARecordedPullThrowsTheBoxAgain()
        {
            var (p, box, body) = OneBox(0);
            for (int i = 0; i < 100; i++) p.Advance(p.Step, null);
            Assert.True(p.BeginPull(box.Id, body.Position));
            for (int i = 0; i < 300; i++)
            {
                double t = i * 1e-3;
                p.MovePull(body.Position * 0 + new Vec3(0.5 * t, 0.2 * Math.Sin(6 * t), 0.05 + 0.4 * t * t));
                p.Advance(p.Step, null);
            }

            var thrown = body.Velocity;
            var work = p.Energy.Sites.Where(s => s.Site == "elle çekme").Sum(s => s.From == EnergyAccount.Room ? s.Joules : -s.Joules);
            var clip = p.EndPull()!;
            Assert.NotNull(clip);
            Assert.Null(clip.Problem());
            var (again, box2, body2) = OneBox(0);
            clip.Id = "L1";
            clip.Target = box2.Id;
            again.SetTimedLoads(new List<TimedLoad> { clip });
            for (int i = 0; i < 400; i++) again.Advance(again.Step, null);
            _out.WriteLine($"thrown at {thrown} m/s, again at {body2.Velocity}; {clip.Track!.Length / 3} samples, at most {clip.Vector.Length:F1} N; work {work:F4} J of {0.5 * 2 * thrown.LengthSquared:F4}");
            Assert.InRange((body2.Velocity - thrown).Length, 0, 1e-3 * thrown.Length);
            Assert.InRange(work / (body.KineticEnergy + 1e-12), 0.98, 1.02);

            // twice as hard: twice the speed
            var (hard, box3, body3) = OneBox(0);
            var twice = clip.Clone();
            (twice.Target, twice.Vector) = (box3.Id, clip.Vector * 2);
            hard.SetTimedLoads(new List<TimedLoad> { twice });
            for (int i = 0; i < 400; i++) hard.Advance(hard.Step, null);
            Assert.InRange((body3.Velocity - thrown * 2).Length, 0, 2e-3 * thrown.Length);
        }

        [Fact]
        public void TheApiPullsAndKeepsThePull()
        {
            using var s = new Automation.ApiSession();
            System.Text.Json.Nodes.JsonNode? Call(string method, string p) => System.Text.Json.Nodes.JsonNode.Parse(s.Handle($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\",\"params\":{p}}}")!);
            System.Text.Json.Nodes.JsonNode Ok(string method, string p)
            {
                var reply = Call(method, p)!;
                Assert.True(reply["error"] == null, $"{method}: {reply["error"]}");
                return reply["result"]!;
            }

            Ok("world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"box\",\"position\":[0,0,0]},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"wall\",\"fixed\":true,\"position\":[1,0,0]}]}");
            Ok("sim.step", "{\"duration\":0.1}");
            Assert.NotNull(Call("load.pull", "{\"target\":\"wall\",\"to\":[0,0,1]}")!["error"]);
            Ok("load.pull", "{\"target\":\"box\",\"to\":[0.2,0,0.4]}");
            Ok("sim.step", "{\"duration\":0.5}");
            var pull = Ok("load.pull", "{\"target\":\"box\",\"to\":[0.2,0,0.4]}");
            Assert.Equal(0.1, (double)pull["since"]!, 3);   // the same hold, gone on
            Assert.InRange((double)pull["point"]![2]!, 0.39, 0.41);
            var kept = Ok("load.release", "{\"keep\":true}");
            Assert.True((bool)kept["released"]!);
            Assert.Equal("force", (string)kept["load"]!["kind"]!);
            Assert.Equal(50, (int)kept["load"]!["track"]!["samples"]!);
            Assert.Single(Ok("load.list", "{}").AsArray());
            Assert.False((bool)Ok("load.release", "{}")["released"]!);
        }
    }
}
