using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-gecersiz-durum] A step that leaves a body not a finite number stops the run at once: every body back where the last
    /// good step left it, the culprit named, the event raised, every later step refused; the API's step answers invalid_state.
    /// </summary>
    public class InvalidStateTests
    {
        private static (WorldPhysics P, WorldObject A, WorldObject B) Two()
        {
            var w = new WorldDocument();
            var a = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.3 });
            a.Name = "Kutu A";
            var b = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.2, Z = 0.3 });
            b.Name = "Kutu B";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            return (p, a, b);
        }

        private static SceneBody BodyOf(WorldPhysics p, WorldObject o) => p.Scene.Bodies.First(x => !x.IsStatic && x.Tag == o);

        [Fact]
        public void ANaNStopsTheRunPutsTheBodiesBackAndNamesTheCulprit()
        {
            var (p, a, b) = Two();
            for (int i = 0; i < 50; i++) p.Advance(1e-3, null);
            var ba = BodyOf(p, a);
            var bb = BodyOf(p, b);
            var goodB = bb.Position;
            ba.Velocity = new Vec3(double.NaN, 0, 0);   // as a solver blow-up leaves it
            var ex = Assert.Throws<WorldPhysics.InvalidStateException>(() =>
            {
                for (int i = 0; i < 10; i++) p.Advance(1e-3, null);
            });
            Assert.Equal("Kutu A", ex.State.Body);
            Assert.Equal("velocity", ex.State.Quantity);
            Assert.Same(ex.State, p.Halted);
            Assert.True(double.IsFinite(ba.Position.X + ba.Velocity.X), "A is back at its last good state");
            Assert.True((bb.Position - goodB).Length < 1e-3, "B is where the last good step left it");
            Assert.True(ex.State.LastValidTime <= ex.State.Time);
            Assert.Contains(p.Scene.PendingEvents, e => e.Code == EventCodes.InvalidState && e.Severe);
            Assert.Throws<WorldPhysics.InvalidStateException>(() => p.Advance(1e-3, null));   // it stays stopped
            Assert.Contains("Kutu A", ex.State.Turkish);
        }

        [Fact]
        public void AnInfinitePositionIsCaughtToo()
        {
            var (p, _, b) = Two();
            p.Advance(1e-3, null);
            BodyOf(p, b).Position = new Vec3(0, double.PositiveInfinity, 0);
            var ex = Assert.Throws<WorldPhysics.InvalidStateException>(() => p.Advance(5e-3, null));
            Assert.Equal(("Kutu B", "position"), (ex.State.Body, ex.State.Quantity));
        }

        [Fact]
        public void TheApiStepAnswersInvalidState()
        {
            using var s = new ApiSession();
            JsonObject Call(string method, string json) =>
                JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!.AsObject();

            Assert.Null(Call("world.load", "{\"example\":\"empty\",\"firmware\":false}")["error"]);
            Assert.Null(Call("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.3]}]}")["error"]);
            Assert.Null(Call("sim.step", "{\"dt\":0.01}")["error"]);
            var physics = ((WorldRunner)s.Runner!).Physics!;
            physics.Scene.Bodies.First(x => !x.IsStatic).AngularVelocity = new Vec3(0, 0, double.NaN);
            var r = Call("sim.step", "{\"dt\":0.01}");
            Assert.NotNull(r["error"]);
            Assert.Equal(EventCodes.InvalidState, (string)r["error"]!["data"]!["reason"]!);
            Assert.Contains("Kutu", (string)r["error"]!["message"]!);

            // whoever asks afterwards hears that it has stopped, and why, until the world is started again
            var status = Call("sim.status", "{}")["result"]!;
            Assert.True((bool)status["halted"]!);
            Assert.Contains("Kutu", (string)status["halt_reason"]!);
            Assert.NotNull(Call("sim.step", "{\"dt\":0.01}")["error"]);
            Assert.Null(Call("world.reset", "{}")["error"]);
            Assert.False((bool)Call("sim.status", "{}")["result"]!["halted"]!);
        }
    }
}
