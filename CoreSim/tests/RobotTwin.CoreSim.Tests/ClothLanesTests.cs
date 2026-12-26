using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kumas-yan-yana] Sheets are stepped at once where none pushes a body another does (Sandbox/WorldPhysics.ClothLanes.cs): the run is the same to the bit as one after another,
    /// also with whatever is left to a thread done last, the way round a thread would do it only now and then.
    /// </summary>
    public class ClothLanesTests
    {
        private readonly ITestOutputHelper _out;

        public ClothLanesTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private static WorldObject Sheet(WorldDocument w, double x, double y, double z, double size, int cells)
        {
            var c = w.AddBody("box", size, size, 0.0003, new WorldPose { X = x, Y = y, Z = z }, "fabric");
            c.MassKg = 0.15 * size * size;
            c.Parameters[WorldPhysics.ClothKey] = "true";
            c.Parameters["cloth.cells"] = cells.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return c;
        }

        /// <summary>Two napkins over one loose box, one over a box of its own, one over a standing post, and one that falls on the floor.</summary>
        private static WorldDocument Napkins(bool ownBoxes)
        {
            var w = new WorldDocument();
            w.Environment.WindX = 2;
            w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), "wood").MassKg = 0.3;
            Sheet(w, -0.1, 0, 0.11, 0.2, 10);
            Sheet(w, 0.1, 0, 0.115, 0.2, 10);
            if (!ownBoxes) return w;
            w.AddBody("box", 0.08, 0.08, 0.08, new WorldPose { X = 2 }, "wood").MassKg = 0.02;
            Sheet(w, 2, 0, 0.1, 0.24, 12);
            w.AddBody("box", 0.05, 0.05, 0.2, new WorldPose { X = 4 }, "wood").IsStatic = true;
            Sheet(w, 4, 0, 0.21, 0.2, 10);
            Sheet(w, 6, 0, 0.03, 0.15, 8);
            return w;
        }

        private static (Vec3[] Places, long Apart) Run(WorldDocument w, bool lanes, bool last, int steps)
        {
            var p = WorldPhysics.Build(w, Geometry, null);
            (p.SideBySide, p.ForceLanes, p.LanesLast) = (true, lanes, last);
            for (int i = 0; i < steps; i++) p.Advance(1e-3, null);
            p.Finish();
            return (p.Cloths.SelectMany(c => c.Positions).Concat(p.Scene.Bodies.Select(b => b.Position)).ToArray(), p.ClothStepsApart);
        }

        [Fact]
        public void SheetsSteppedAtOnceEndWhereTheyDoOneAfterAnother()
        {
            const int steps = 400;
            var row = Run(Napkins(true), false, false, steps);
            var beside = Run(Napkins(true), true, false, steps);
            var last = Run(Napkins(true), true, true, steps);
            _out.WriteLine($"steps with a sheet on a thread of its own: {row.Apart}, {beside.Apart}, {last.Apart} of {steps}");
            Assert.Equal(0, row.Apart);
            Assert.InRange(beside.Apart, steps - 2, steps);
            Assert.InRange(last.Apart, steps - 2, steps);
            Assert.True(row.Places.Any(x => x.Z > 0.05), "some lie on what they fell on");
            Assert.True(row.Places.SequenceEqual(beside.Places), "beside one another");
            Assert.True(row.Places.SequenceEqual(last.Places), "the threads' share last");
        }

        [Fact]
        public void SheetsOnOneLooseBodyKeepToOneThread()
        {
            var both = Run(Napkins(false), true, true, 200);
            _out.WriteLine($"{both.Apart} steps apart");
            Assert.Equal(0, both.Apart);
        }
    }
}
