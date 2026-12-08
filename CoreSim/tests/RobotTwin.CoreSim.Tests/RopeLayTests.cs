using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ip-cizim] A rope's way without a run (what the view draws while the world is stopped and while a rope is being drawn)
    /// is the way the run lays it when it starts: the same points over the pulley, the same taut length.
    /// </summary>
    public class RopeLayTests
    {
        private const double R = 0.05, Box = 0.04;

        private static (WorldDocument World, WorldRope Rope) Atwood()
        {
            var w = new WorldDocument();
            var pulley = w.AddBody("cylinder", 2 * R, 2 * R, 0.02, new WorldPose { Z = 1, Roll = 90 }, "ÇELİK");
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = pulley.Id, Kind = WorldJointKind.Hinge, AxisY = 1, AxisZ = 0 });
            var left = w.AddBody("box", Box, Box, Box, new WorldPose { X = -R, Z = 0.4 }, "ÇELİK");
            var right = w.AddBody("box", Box, Box, Box, new WorldPose { X = R, Z = 0.4 }, "ÇELİK");
            var rope = new WorldRope
            {
                Id = "R1", A = new WorldRopeEnd { ObjectId = left.Id, Z = Box }, B = new WorldRopeEnd { ObjectId = right.Id, Z = Box },
                Wraps = { new WorldRopeWrap { ObjectId = pulley.Id, Z = 0.01 } }
            };
            w.Ropes = new List<WorldRope> { rope };
            return (w, rope);
        }

        [Fact]
        public void TheWayWithoutARunIsTheRunsWayAtItsStart()
        {
            var (w, rope) = Atwood();
            var laid = WorldRopes.Lay(w, rope);
            Assert.NotNull(laid);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var way = p.RopeWay("R1");
            Assert.NotNull(way);
            Assert.Equal(way!.Count, laid!.Value.Way.Count);
            for (int i = 0; i < way.Count; i++) Assert.True((way[i] - laid.Value.Way[i]).Length < 1e-6, $"point {i}");
            // over the top of a 50 mm pulley: two runs of 0.6 − 0.04 − 1 … and half a turn
            double runs = 2 * (1 - (0.4 + Box)), arc = Math.PI * R;
            Assert.Equal(runs + arc, laid.Value.Length, 3);
        }

        [Fact]
        public void EachRopeGetsItsOwnId()
        {
            // a second rope through the API took the first one's id ("R1" again): the run kept one of them
            var (w, _) = Atwood();
            Assert.Equal("R2", w.NextId("R"));
        }

        [Fact]
        public void ARopeWithAMissingPartOrNoWrapsIsLaidOrRefused()
        {
            var (w, rope) = Atwood();
            rope.Wraps.Clear();
            var straight = WorldRopes.Lay(w, rope);
            Assert.NotNull(straight);
            Assert.Equal(2, straight!.Value.Way.Count);
            Assert.Equal(2 * R, straight.Value.Length, 6);   // end to end, straight

            rope.Wraps.Add(new WorldRopeWrap { ObjectId = "NO-SUCH-PART" });
            Assert.Null(WorldRopes.Lay(w, rope));
        }
    }
}
