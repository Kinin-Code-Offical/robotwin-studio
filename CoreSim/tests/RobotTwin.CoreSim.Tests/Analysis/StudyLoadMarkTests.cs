using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[yuk-oklari] Where a study's loads are drawn on the part, and what dragging them does to their size and direction.</summary>
    public class StudyLoadMarkTests
    {
        private static int Face(PolyMesh part, Vec3 n) => Enumerable.Range(0, part.Faces.Count).OrderByDescending(f => part.FaceNormal(f).Dot(n)).First();

        private static StudyLoadMark Mark(PolyMesh part, StudyLoad load) => Assert.Single(StudyLoadMarks.Of(part, new PartStudy { Loads = { load } }));

        [Fact]
        public void AForceStandsOnItsFaceAndEndsWhereItPushes()
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            int tip = Face(bar, Vec3.UnitX);
            var into = Mark(bar, new StudyLoad { Faces = { tip }, X = -1, Z = 0 });
            Assert.True((into.At - new Vec3(50, 0, 0)).Length < 1e-9 && into.Pushes && into.Steers && !into.Turns);
            Assert.False(Mark(bar, new StudyLoad { Faces = { tip }, X = 1, Z = 0 }).Pushes);   // pulled: the arrow leaves the face
            Assert.Empty(StudyLoadMarks.Of(bar, new PartStudy { Loads = { new StudyLoad { Faces = { 99 } } } }));   // the face is gone
        }

        [Fact]
        public void ABoltHasAnArrowAtEachEndOfItsHole()
        {
            var ring = PrimitiveBuilder.Tube(20, 5, 12, 32);
            var hole = Enumerable.Range(0, ring.Faces.Count).Where(f => Math.Abs(ring.FaceNormal(f).Z) < 0.1 && ring.FaceCenter(f).Length < 10).ToList();
            var m = Mark(ring, new StudyLoad { Kind = StudyLoad.Bolt, Faces = hole });
            Assert.Equal(12, (m.At - m.Other!.Value).Length, 6);
            Assert.True(m.Direction.Dot(m.Other.Value - m.At) > 0 && !m.Steers);   // into the part from the one end
        }

        [Fact]
        public void APressureIsSpreadOverItsFaces()
        {
            var box = PrimitiveBuilder.Box(60, 20, 10);
            var m = Mark(box, new StudyLoad { Kind = StudyLoad.Pressure, Faces = { Face(box, Vec3.UnitZ) } });
            Assert.InRange(m.Spread.Count, 6, StudyLoadMarks.MostArrows);
            Assert.All(m.Spread, s => Assert.True(Math.Abs(s.At.Z - 5) < 1e-9 && s.Way.Z < -0.999 && Math.Abs(s.At.X) < 30 && Math.Abs(s.At.Y) < 10));
            var tube = PrimitiveBuilder.Tube(20, 15, 30, 64);
            Assert.InRange(Mark(tube, new StudyLoad { Kind = StudyLoad.Pressure, Faces = Enumerable.Range(0, tube.Faces.Count).ToList() }).Spread.Count, 8, StudyLoadMarks.MostArrows);
        }

        [Fact]
        public void ArrowsCompareByTheirSize()
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            int tip = Face(bar, Vec3.UnitX);
            var marks = StudyLoadMarks.Of(bar, new PartStudy { Loads = { new StudyLoad { Faces = { tip }, Magnitude = 1000 }, new StudyLoad { Kind = StudyLoad.Remote, Faces = { tip }, Magnitude = 125, At = new double[] { 80, 0, 0 } }, new StudyLoad { Kind = StudyLoad.Torque, Faces = { tip }, Magnitude = 1 } } });
            Assert.Equal(new[] { 1, 0.5, 1 }, marks.Select(m => Math.Round(m.Share, 9)));
        }

        [Fact]
        public void DraggingDoublesAndSettles()
        {
            Assert.Equal(200, StudyLoadMarks.Sized(100, 60));
            Assert.Equal(50, StudyLoadMarks.Sized(100, -60));
            Assert.Equal(0.13, StudyLoadMarks.Sized(0.1, 23), 9);   // two figures
            var slope = new Vec3(1, 1, 0).Normalized();
            Assert.Equal(new Vec3(0, 0, -1), StudyLoadMarks.Steered(new Vec3(0.05, 0, -1), new[] { slope }));
            Assert.True((StudyLoadMarks.Steered(new Vec3(-1, -1.05, 0), new[] { slope }) + slope).Length < 1e-3);   // on the face's normal, inwards
            var free = new Vec3(1, 0.4, 0.2).Normalized();
            Assert.True((StudyLoadMarks.Steered(free, new[] { slope }) - free).Length < 1e-3);
        }
    }
}
