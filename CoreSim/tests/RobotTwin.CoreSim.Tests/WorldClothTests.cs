using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kumas-zar] A body with "cloth" set is a sheet in the world (Sandbox/WorldPhysics.Cloth.cs): a tablecloth drapes over
    /// a table, a flag held on a pole by a joint streams in the world's wind and pulls on its pole.
    /// </summary>
    public class WorldClothTests
    {
        private readonly ITestOutputHelper _out;

        public WorldClothTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        [Fact]
        public void ATableclothDrapesOverATable()
        {
            var w = new WorldDocument();
            var table = w.AddBody("box", 0.4, 0.4, 0.7, new WorldPose(), "wood");
            table.IsStatic = true;
            var cloth = w.AddBody("box", 0.7, 0.7, 0.0003, new WorldPose { Z = 0.72 }, "fabric");
            cloth.MassKg = 0.15 * 0.7 * 0.7;
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
            var p = WorldPhysics.Build(w, Geometry, null);
            var sheet = p.ClothOf(cloth.Id)!;
            Assert.Null(p.PoseOf(cloth.Id));
            for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
            var x = sheet.Positions;
            double low = x.Min(q => q.Z), middle = x[sheet.Index(sheet.Nx / 2, sheet.Ny / 2)].Z;
            _out.WriteLine($"{sheet.Nx}×{sheet.Ny} particles: its middle at {middle * 1000:F1} mm (table top 700), its lowest {low * 1000:F0} mm");
            Assert.InRange(middle, 0.7, 0.705);
            Assert.True(low < 0.7 - 0.1, "it hangs over the edges");
        }

        /// <summary>[kumas-zemin] A sheet set 10 cm into the floor comes up out of it, as a body does, and gains no speed by that: it was thrown out at 100 m/s and more, to infinity.</summary>
        [Theory]
        [InlineData("fabric", 90)]
        [InlineData("PLA", 90)]
        [InlineData("ÇELİK", 90)]
        [InlineData("ÇELİK", 0)]
        public void ASheetSetIntoTheFloorComesOutOfItWithoutSpeed(string material, double pitch)
        {
            var w = new WorldDocument();
            var sheet = w.AddBody("box", 0.6, 0.6, 0.001, new WorldPose { Z = pitch > 0 ? 0.2 : -0.1, Pitch = pitch }, material);
            sheet.Parameters[WorldPhysics.ClothKey] = "true";
            var p = WorldPhysics.Build(w, Geometry, null);
            var cloth = p.ClothOf(sheet.Id)!;
            Assert.InRange(cloth.Positions.Min(x => x.Z), -0.101, -0.098);
            double fastest = 0;
            for (int i = 0; i < 130; i++)
            {
                p.Advance(1e-3, null);
                fastest = Math.Max(fastest, cloth.Velocities.Max(v => v.Length));
            }

            _out.WriteLine($"{material} at {pitch}°: at most {fastest:F2} m/s, its lowest at {cloth.Positions.Min(x => x.Z) * 1e3:F2} mm after 130 ms");
            Assert.InRange(fastest, 0, 0.6);
            Assert.InRange(cloth.Positions.Min(x => x.Z), 0, 0.005);
        }

        [Fact]
        public void AFlagOnAPoleStreamsInTheWindAndPullsOnIt()
        {
            var w = new WorldDocument();
            w.Environment.WindX = 8;
            var pole = w.AddBody("box", 0.02, 0.02, 1.6, new WorldPose(), "wood");
            pole.IsStatic = true;
            var flag = w.AddBody("box", 0.3, 0.0003, 0.2, new WorldPose { X = 0.16, Z = 1.35 }, "fabric");
            flag.MassKg = 0.15 * 0.3 * 0.2;
            flag.Parameters[WorldPhysics.ClothKey] = "true";
            flag.Parameters["cloth.pin"] = "edge";
            flag.Parameters["cloth.cells"] = "15";
            w.Joints.Add(new WorldJoint { Id = "hoist", Kind = WorldJointKind.Fixed, ObjectA = flag.Id, ObjectB = pole.Id, AnchorX = 0.01, AnchorZ = 1.45 });
            var p = WorldPhysics.Build(w, Geometry, null);
            var sheet = p.ClothOf(flag.Id)!;
            double sum = 0;
            int n = 0;
            for (int i = 0; i < 2500; i++)
            {
                p.Advance(1e-3, null);
                if (i < 1500) continue;
                sum += sheet.Positions.Max(q => q.X);
                n++;
            }

            _out.WriteLine($"its free edge {sum / n * 1000:F0} mm downwind of the pole on average");
            Assert.True(sum / n > 0.25, "it streams downwind");
            Assert.True(Enumerable.Range(0, sheet.Ny).All(j => sheet.IsPinned(sheet.Index(0, j))), "its hoist edge is on the pole");
        }
    }
}
