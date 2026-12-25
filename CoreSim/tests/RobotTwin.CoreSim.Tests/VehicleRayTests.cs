using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[arac-lidar] What an added sensor or a camera on a vehicle meets is the arena as it stands: walls have a top, a slanted ray is as long as it is.</summary>
    public class VehicleRayTests
    {
        private readonly ITestOutputHelper _out;

        public VehicleRayTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ARayInAnyDirectionMeetsTheRoomAsItStands()
        {
            const double x = 3.2, y = 2.4, height = 0.3;
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = x, Depth = y, WallHeight = height };
            using var r = new VehicleRunner(sch);
            r.Step(0.05);
            var rnd = new Random(7);
            double U(double a, double b) => a + (b - a) * rnd.NextDouble();
            int wrong = 0, over = 0, wall = 0, floor = 0;
            double worst = 0;
            for (int i = 0; i < 4000; i++)
            {
                var from = new Vec3(U(-1.4, 1.4), U(-1.1, 1.1), U(0.02, 0.6));
                var d = new Vec3(U(-1, 1), U(-1, 1), U(-1, 1)).Normalized();
                // the nearest wall sideways, if the ray is under its top there; else the floor, inside the room or past the walls
                double t = Math.Min(d.X > 0 ? (x / 2 - from.X) / d.X : (-x / 2 - from.X) / d.X, d.Y > 0 ? (y / 2 - from.Y) / d.Y : (-y / 2 - from.Y) / d.Y);
                double ground = d.Z < 0 ? -from.Z / d.Z : double.PositiveInfinity, z = from.Z + d.Z * t;
                bool top = z > height && ground < double.PositiveInfinity && from.Z + d.Z * (t + 0.25) < height + 0.1;   // may come down on the wall's top: not asked
                if (top) continue;
                double expected = ground <= t ? ground : z <= height ? t : ground;
                bool met = r.Raycast(from, d, 50, VehicleRunner.VehicleId, out var hit);
                double said = met ? hit.Distance : double.PositiveInfinity;
                if (expected > 50) { over++; expected = double.PositiveInfinity; }
                else if (ground <= t) floor++;
                else wall++;
                bool same = double.IsInfinity(expected) ? !met : met && Math.Abs(said - expected) < 1e-6 && Math.Abs(Math.Abs(hit.Normal.Dot(d)) - Math.Max(0, expected == ground ? -d.Z : Math.Max(Math.Abs(d.X) * (t == Math.Abs((Math.Sign(d.X) * x / 2 - from.X) / d.X) ? 1 : 0), Math.Abs(d.Y) * (t == Math.Abs((Math.Sign(d.Y) * y / 2 - from.Y) / d.Y) ? 1 : 0)))) < 1e-6;
                if (same) continue;
                wrong++;
                if (met && !double.IsInfinity(expected)) worst = Math.Max(worst, Math.Abs(said - expected));
            }

            _out.WriteLine($"{wall} on the walls, {floor} on the floor, {over} over them: {wrong} wrong, the farthest off by {worst:F3} m");
            Assert.Equal(0, wrong);
        }

        /// <summary>A lamp shines through a window: an added laser goes through a clear pane and comes back from what is behind it.</summary>
        [Fact]
        public void LightGoesThroughGlass()
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = 4, Depth = 4, WallHeight = 0.5 };
            sch.Assembly.World.Obstacles.Add(new WorldObstacle { Shape = "box", X = 1, Y = 0, SizeX = 0.01, SizeY = 1, Height = 0.4, Material = "glass" });
            using var r = new VehicleRunner(sch);
            r.Step(0.05);
            var from = new Vec3(0.3, 0, 0.2);
            var d = new Vec3(Math.Cos(0.5), Math.Sin(0.5), 0);
            Assert.True(r.RaycastOptical(from, d, 10, VehicleRunner.VehicleId, 0, out var hit, out double through));
            _out.WriteLine($"met at {hit.Distance:F3} m, {through:P0} of the light through");
            Assert.InRange(hit.Distance, 1.7 / Math.Cos(0.5) - 1e-6, 1.7 / Math.Cos(0.5) + 1e-6);
            Assert.InRange(through, 0.5, 0.99);
        }
    }
}
