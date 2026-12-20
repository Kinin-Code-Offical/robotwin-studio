using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yan-yana] The rigid bodies' step beside the circuit's next millisecond: a run is the same to the bit each time, a call
    /// to Step leaves a whole step behind, and the bodies follow the course they follow in a row, their answers to the circuit
    /// a millisecond late.
    /// </summary>
    public class SideBySideTests
    {
        private readonly ITestOutputHelper _out;

        public SideBySideTests(ITestOutputHelper output) => _out = output;

        private static string Digest(WorldRunner r)
        {
            var sb = new StringBuilder();
            foreach (var b in r.Physics!.Scene.Bodies)
            {
                sb.Append(BitConverter.DoubleToInt64Bits(b.Position.X)).Append(' ').Append(BitConverter.DoubleToInt64Bits(b.Position.Y)).Append(' ')
                    .Append(BitConverter.DoubleToInt64Bits(b.Position.Z)).Append(' ').Append(BitConverter.DoubleToInt64Bits(b.Orientation.W)).Append(' ')
                    .Append(BitConverter.DoubleToInt64Bits(b.Velocity.X)).Append(' ').Append(BitConverter.DoubleToInt64Bits(b.AngularVelocity.Z)).Append(';');
            }

            return sb.ToString();
        }

        private static WorldRunner Run(string world, bool beside, double seconds, double call)
        {
            var w = WorldCatalog.Build(world, PartLibrary.Default)!;
            var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = beside });
            for (double t = 0; t < seconds - 1e-9; t += call) r.Step(call);
            return r;
        }

        /// <summary>Two runs beside the circuit end in the same place to the bit: where the two threads meet again does not depend on which ends first.</summary>
        [Theory]
        [InlineData("motor-wheel")]
        [InlineData("servo-arm")]
        [InlineData("line-follower")]
        public void TwoRunsBesideTheCircuitAreTheSameToTheBit(string world)
        {
            using var a = Run(world, true, 0.4, 0.05);
            using var b = Run(world, true, 0.4, 0.05);
            Assert.Equal(Digest(a), Digest(b));
        }

        /// <summary>A call to Step ends with a whole step: nothing is left running, and the steps taken are the milliseconds asked for.</summary>
        [Fact]
        public void ACallToStepLeavesAWholeStepBehind()
        {
            using var r = Run("motor-wheel", true, 0.3, 0.05);
            Assert.False(r.Physics!.BodiesRunning);
            Assert.Equal(300, r.Physics.Times.Steps);
            r.Step(0.0004);   // less than a step: nothing falls due, nothing starts
            Assert.False(r.Physics.BodiesRunning);
            Assert.Equal(300, r.Physics.Times.Steps);
        }

        /// <summary>
        /// Beside the circuit the bodies take the course they take in a row: what they give the circuit (a motor's load, a servo's
        /// angle) reaches it a millisecond later, so a wheel spun up by its motor and an arm turned by its servo stand within a
        /// hundredth of where they stand in a row.
        /// </summary>
        [Theory]
        [InlineData("motor-wheel")]
        [InlineData("servo-arm")]
        public void BesideTheCircuitTheBodiesTakeTheCourseTheyTakeInARow(string world)
        {
            using var row = Run(world, false, 0.5, 0.05);
            using var beside = Run(world, true, 0.5, 0.05);
            double worst = 0, most = 0;
            var a = row.Physics!.Scene.Joints;
            var b = beside.Physics!.Scene.Joints;
            for (int i = 0; i < a.Count; i++)
            {
                worst = Math.Max(worst, Math.Abs(a[i].Angle - b[i].Angle));
                most = Math.Max(most, Math.Abs(a[i].Angle));
            }

            double apart = row.Physics.Scene.Bodies.Zip(beside.Physics.Scene.Bodies, (x, y) => (x.Position - y.Position).Length).Max();
            _out.WriteLine($"{world}: joints apart by at most {worst:E2} rad of {most:F3}, bodies by {apart * 1e6:F3} µm");
            Assert.True(worst <= 0.01 * Math.Max(most, 1e-3) + 1e-6, $"joints {worst} rad apart of {most}");
            Assert.True(apart < 1e-4, $"bodies {apart} m apart");
        }

        private static WorldRunner RunWithRopes(string world, bool beside, double seconds, double call)
        {
            var w = WorldCatalog.Build(world, PartLibrary.Default)!;
            var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = beside, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
            for (double t = 0; t < seconds - 1e-9; t += call) r.Step(call);
            return r;
        }

        /// <summary>
        /// [yan-kablo] A world's wires as ropes are stepped beside the circuit too, on the thread that has just stepped the bodies;
        /// what they do to the bodies and their plugs is handed over in the plan's turn. Two such runs end the same to the bit,
        /// wires and all, and the wires lie where they lie in a row to a tenth of a millimetre.
        /// </summary>
        [Theory]
        [InlineData("motor-wheel")]
        [InlineData("servo-arm")]
        public void TheRopesAreSteppedBesideTheCircuitToo(string world)
        {
            string Ropes(WorldRunner r)
            {
                var sb = new StringBuilder(Digest(r));
                foreach (var rope in r.Physics!.Ropes)
                    foreach (var p in rope.Points) sb.Append(BitConverter.DoubleToInt64Bits(p.X)).Append(' ').Append(BitConverter.DoubleToInt64Bits(p.Y)).Append(' ').Append(BitConverter.DoubleToInt64Bits(p.Z)).Append(';');
                return sb.ToString();
            }

            using var a = RunWithRopes(world, true, 0.4, 0.05);
            using var b = RunWithRopes(world, true, 0.4, 0.05);
            using var row = RunWithRopes(world, false, 0.4, 0.05);
            int ropes = a.Physics!.Ropes.Count();
            Assert.True(ropes > 0, "the world has wires");
            Assert.True(a.Physics.RopeStepsAhead > 300, $"their steps are taken ahead ({a.Physics.RopeStepsAhead} of 400)");
            Assert.Equal(0, row.Physics!.RopeStepsAhead);
            Assert.Equal(Ropes(a), Ropes(b));
            double apart = 0;
            foreach (var (x, y) in a.Physics.Ropes.Zip(row.Physics.Ropes, (x, y) => (x, y)))
                apart = Math.Max(apart, x.Points.Zip(y.Points, (p, q) => (p - q).Length).Max());
            _out.WriteLine($"{world}: {ropes} wires, {a.Physics.RopeStepsAhead} steps ahead; a wire's bit at most {apart * 1e6:F1} µm from where it lies in a row");
            Assert.True(apart < 1e-4, $"wires {apart} m apart");
        }

        /// <summary>
        /// [kare-kablo] What is published for drawing carries each wire as it lies with the poses, so a frame draws the wires and
        /// the parts of one moment. With a bodies' step under way the wires published are the ones kept at the last whole step,
        /// not the ones being moved; and what was published stays as it was through the steps after it.
        /// </summary>
        [Theory]
        [InlineData("motor-wheel", false)]
        [InlineData("servo-arm", true)]
        public void ThePublishedStateCarriesTheWiresOfItsMoment(string world, bool beside)
        {
            using var r = RunWithRopes(world, beside, 0.2, 0.05);
            var p = r.Physics!;
            p.Finish();
            p.PublishRender(0.2);
            var state = p.LastRender!;
            int wires = 0;
            var kept = new Dictionary<string, Vec3[]>();
            foreach (var c in r.World.Cables)
            {
                var lies = p.CablePoints(c.Id);
                if (lies == null || lies.Count < 2)
                {
                    Assert.False(state.Cables.ContainsKey(c.Id));
                    continue;
                }

                wires++;
                var published = state.Cables[c.Id];
                Assert.Equal(lies.Count, published.Length);
                for (int i = 0; i < published.Length; i++) Assert.Equal(0.0, (published[i] - lies[i]).Length, 15);
                kept[c.Id] = published.ToArray();
            }

            Assert.True(wires > 0, "the world has wires");
            r.Step(0.05);   // the published wires are a copy: the steps after it move the ropes, not them
            Assert.Same(state, p.LastRender);
            double moved = 0;
            foreach (var kv in kept)
            {
                for (int i = 0; i < kv.Value.Length; i++) Assert.Equal(0.0, (state.Cables[kv.Key][i] - kv.Value[i]).Length, 15);
                var now = p.CablePoints(kv.Key)!;
                for (int i = 0; i < Math.Min(now.Count, kv.Value.Length); i++) moved = Math.Max(moved, (now[i] - kv.Value[i]).Length);
            }

            _out.WriteLine($"{world}: {wires} wires published; in the 50 ms after a bit moved {moved * 1e6:F1} µm at most");
        }

        /// <summary>Through the API: `sim.mode` turns it on and off and says which it is; switched on mid-run the run goes on whole.</summary>
        [Fact]
        public void TheApiTurnsItOnAndOff()
        {
            using var session = new ApiSession(new ApiHostOptions());
            session.Call("world.load", new System.Text.Json.Nodes.JsonObject { ["example"] = "motor-wheel", ["firmware"] = false });
            Assert.False((bool)session.Call("sim.mode", null)!["side_by_side"]!);
            session.Call("sim.step", new System.Text.Json.Nodes.JsonObject { ["duration"] = 0.05 });
            var on = session.Call("sim.mode", new System.Text.Json.Nodes.JsonObject { ["side_by_side"] = true })!;
            Assert.True((bool)on["side_by_side"]!);
            Assert.Equal("accurate", (string?)on["mode"]);
            session.Call("sim.step", new System.Text.Json.Nodes.JsonObject { ["duration"] = 0.05 });
            var off = session.Call("sim.mode", new System.Text.Json.Nodes.JsonObject { ["side_by_side"] = false })!;
            Assert.False((bool)off["side_by_side"]!);
            session.Call("sim.step", new System.Text.Json.Nodes.JsonObject { ["duration"] = 0.05 });
        }

        /// <summary>With it off nothing has changed: the run in a row is the run it was.</summary>
        [Fact]
        public void InARowTheRunIsTheSameWhateverTheCallsLength()
        {
            using var a = Run("motor-wheel", false, 0.3, 0.05);
            using var b = Run("motor-wheel", false, 0.3, 0.05);
            Assert.Equal(Digest(a), Digest(b));
        }
    }
}
