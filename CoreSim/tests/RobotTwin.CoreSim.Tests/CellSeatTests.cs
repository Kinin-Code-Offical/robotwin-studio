using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[goz-oturma] A box of air's cells lie over its parts so that their faces fall where cells meet (Analysis/Cfd/CellSeat.cs).</summary>
    public class CellSeatTests
    {
        private readonly ITestOutputHelper _out;

        public CellSeatTests(ITestOutputHelper output) => _out = output;

        /// <summary>How many cells' middles a stretch holds.</summary>
        private static int Holds(double lo, double hi, double corner, double cell) => (int)Math.Floor((hi - corner) / cell + 0.5) - (int)Math.Floor((lo - corner) / cell + 0.5);

        [Fact]
        public void ABoxIsAsWideInCellsAsItIs()
        {
            var rng = new Random(5);
            double plain = 0, seated = 0;
            for (int k = 0; k < 400; k++)
            {
                double cell = 1e-3 * (1 + rng.NextDouble()), worst = 0, was = 0;
                var size = new Vec3(8 + 8 * rng.NextDouble(), 3 + 8 * rng.NextDouble(), 3 + 8 * rng.NextDouble()) * cell;
                var at = new Vec3(rng.NextDouble(), rng.NextDouble(), rng.NextDouble());
                int quarters = rng.Next(4);
                var seat = new CellSeat(cell);
                seat.Add(CollisionShape.Box(size), at, Quat.FromAxisAngle(new Vec3(0, 0, 1), Math.PI / 2 * quarters));
                double fit = seat.Fit();
                Assert.InRange(fit / cell, 1 - CellSeat.Slack - 1e-9, 1 + CellSeat.Slack + 1e-9);
                if (quarters % 2 == 1) size = new Vec3(size.Y, size.X, size.Z);
                foreach (var (axis, middle, wide) in new[] { (0, at.X, size.X), (1, at.Y, size.Y), (2, at.Z, size.Z) })
                {
                    double corner = seat.Corner(axis, 0);
                    Assert.InRange(corner, -0.5 * fit - 1e-12, 0.5 * fit + 1e-12);
                    worst = Math.Max(worst, Math.Abs(Holds(middle - wide / 2, middle + wide / 2, corner, fit) - wide / fit));
                    was = Math.Max(was, Math.Abs(Holds(middle - wide / 2, middle + wide / 2, middle, cell) - wide / cell));   // its middle where cells meet
                }

                plain += was / 400;
                seated += worst / 400;
                Assert.True(worst < 0.501, $"box {k}: {worst:F2} cells off");
            }

            _out.WriteLine($"a box's worst side is {seated:F2} cells off on the mean, {plain:F2} where it lies as it falls");
            Assert.True(seated < 0.6 * plain);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        public void TheLargerCellsRoundAFinerBoxFitTheSameFaces(int boxes)
        {
            // a cube twelve cells wide is three of the largest ones: they meet at its faces, not in its middle
            var rng = new Random(3);
            for (int k = 0; k < 60; k++)
            {
                double cell = 1e-3 * (1 + rng.NextDouble()), large = cell * (1 << (boxes - 1)), wide = (3 + rng.Next(3)) * large, near = rng.NextDouble();
                var at = new Vec3(rng.NextDouble(), rng.NextDouble(), rng.NextDouble());
                var seat = new CellSeat(cell, boxes);
                seat.Add(CollisionShape.Box(new Vec3(wide, wide, wide)), at, Quat.Identity);
                Assert.Equal(cell, seat.Fit(), 1e-9);
                double corner = seat.Corner(0, near), face = (at.X - wide / 2 - corner) / large;
                Assert.InRange(corner - near, -large / 2 - 1e-12, large / 2 + 1e-12);
                Assert.True(Math.Abs(face - Math.Round(face)) < 1e-6, $"{face:F4}");
            }
        }

        [Fact]
        public void ATurnedBoxIsLeftWhereItIs()
        {
            var seat = new CellSeat(1e-3);
            seat.Add(CollisionShape.Box(new Vec3(0.01, 0.02, 0.03)), Vec3.Zero, Quat.FromAxisAngle(new Vec3(1, 1, 0).Normalized(), 0.4));
            Assert.Equal(1e-3, seat.Fit());
            Assert.Equal(0.37, seat.Corner(1, 0.37));
        }

        [Fact]
        public void ASheetThinnerThanACellLiesInOne()
        {
            var rng = new Random(9);
            for (int k = 0; k < 50; k++)
            {
                double z = rng.NextDouble(), cell = 5e-3, thick = cell * (0.05 + 0.9 * rng.NextDouble());
                var seat = new CellSeat(cell);
                seat.Add(CollisionShape.Box(new Vec3(0.06, 0.06, thick)), new Vec3(0, 0, z), Quat.Identity);
                double fit = seat.Fit();
                Assert.Equal(1, Holds(z - thick / 2, z + thick / 2, seat.Corner(2, 0), fit));
            }
        }

        private static WorldPhysics Held(double x, double y, double z, Vec3 wind, int cells, double box, out string id, string fastest = "4")
        {
            var w = new WorldDocument();
            (w.Environment.Gravity, w.Environment.WindX, w.Environment.WindY, w.Environment.WindZ) = (0, wind.X, wind.Y, wind.Z);
            var o = w.AddBody("box", x, y, z, new WorldPose { Z = 5 }, "ÇELİK");
            o.IsStatic = true;
            o.Parameters[WorldPhysics.Air3DKey] = "1";
            o.Parameters[WorldPhysics.Air3DCellsKey] = cells.ToString(System.Globalization.CultureInfo.InvariantCulture);
            o.Parameters[WorldPhysics.Air3DBoxKey] = box.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            o.Parameters[WorldPhysics.Air3DSpeedKey] = fastest;
            id = o.Id;
            return WorldPhysics.Build(w, b => new WorldBodyGeometry { Min = new Vec3(-b.SizeX / 2, -b.SizeY / 2, 0), Max = new Vec3(b.SizeX / 2, b.SizeY / 2, b.SizeZ), MassKg = 0.05, Shape = "box" }, null);
        }

        private static Vec3 Push(WorldPhysics p, string id, int steps, double step = 1e-3)
        {
            var sum = Vec3.Zero;
            for (int i = 0; i < steps; i++)
            {
                p.Advance(step, null);
                if (2 * i >= steps) sum += p.AirForce(id)!.Value.Force;
            }

            return sum / (steps - steps / 2);
        }

        [Fact]
        public void HowTheCellsFallOnABoxDoesNotChangeWhatTheWindDoesToIt()
        {
            // a hundredth more air round it took the cells across it from 8 to 6: 1.32 times the push along y, 0.66 times the one up
            var wind = new Vec3(1.5, 1.8, 1.8);
            var a = Push(Held(0.1, 0.052, 0.039, wind, 40, 4.156, out string one), one, 240);
            var b = Push(Held(0.1, 0.052, 0.039, wind, 40, 4.208, out string other), other, 240);
            _out.WriteLine($"{a.X * 1000:F2}, {a.Y * 1000:F2}, {a.Z * 1000:F2} mN and {b.X * 1000:F2}, {b.Y * 1000:F2}, {b.Z * 1000:F2} mN");
            Assert.InRange(b.X / a.X, 0.95, 1.05);
            Assert.InRange(b.Y / a.Y, 0.95, 1.05);
            Assert.InRange(b.Z / a.Z, 0.95, 1.05);
        }

        [Fact]
        public void AWindStraightAtACubeDoesNotPushItAside()
        {
            // 11 cells wide it lay half a cell to one side: a tenth of its drag, sideways. (In a wind so slow, Re 160, that its wake stands still: a faster one's swings, and pushes it to and fro.)
            var f = Push(Held(0.06, 0.06, 0.06, new Vec3(0.04, 0, 0), 44, 4, out string id, "0.1"), id, 1000, 0.01);
            _out.WriteLine($"{f.X * 1e6:F3} µN along the wind, {f.Y * 1e6:F4} and {f.Z * 1e6:F4} µN across it");
            Assert.True(f.X > 1e-6);
            Assert.True(Math.Max(Math.Abs(f.Y), Math.Abs(f.Z)) < 0.02 * f.X, "nothing pushes it aside");
        }
    }
}
