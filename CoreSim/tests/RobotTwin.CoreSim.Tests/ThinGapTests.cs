using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ince-aralik] [tas-sikismasi] The water under what comes down on a floor is out from under it by the time it lands.</summary>
    public class ThinGapTests
    {
        private readonly ITestOutputHelper _out;

        public ThinGapTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A steel cube of 20 mm dropped into a glass of water. Eight of the water's particles were under it when it had landed, where not one has room: pushed into the glass, they
        /// crept to the cube's edge in 30 ms and leapt out there on top of the water, which was 38 to 50 per cent too dense at them, for 9 to 39 ms on end.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(4)]
        [InlineData(8)]
        [InlineData(12)]
        public void NothingIsLeftUnderACubeThatHasLanded(int no)
        {
            var world = WorldExamples.SteamLid(PartLibrary.Default);
            var cube = world.Objects.First(o => o.Name.StartsWith("Kızgın", StringComparison.Ordinal));
            cube.Pose.X = no == 0 ? 0 : (no * 0.618034 % 1 - 0.5) * 0.004;
            cube.Pose.Y = no == 0 ? 0 : (no * 0.754878 % 1 - 0.5) * 0.004;
            foreach (var o in world.Objects) o.Parameters.Remove("temperature");
            var physics = WorldPhysics.Build(world, new ApproximateGeometry(world, PartLibrary.Default).GeometryOf, null);
            var water = physics.Liquids.Single().Body;
            var body = physics.Scene.Bodies.First(b => !b.IsStatic);
            const double Floor = 0.018, Half = 0.01;
            int landed = 0, dense = 0, under = 0;
            double most = 0;
            for (int ms = 1; ms <= 220; ms++)
            {
                physics.Advance(1e-3, null);
                most = Math.Max(most, water.MaxCompression);
                if (water.MaxCompression > 0.08) dense++;
                if (landed == 0 && body.Position.Z - Half - Floor < 3e-4) landed = ms;
                if (landed == 0 || ms != landed + 12) continue;
                for (int i = 0; i < water.Count; i++)
                {
                    var at = body.Orientation.Conjugate.Rotate(water.Position(i) - body.Position);
                    if (Math.Abs(at.X) < Half && Math.Abs(at.Y) < Half && at.Z < -0.8 * Half) under++;
                }
            }

            _out.WriteLine($"landed at {landed} ms; {under} under it 12 ms later; over 8 % too dense for {dense} ms, {100 * most:0.0} % at the most");
            Assert.InRange(landed, 60, 200);
            Assert.InRange(under, 0, 1);
            Assert.InRange(dense, 0, 2);
            Assert.InRange(most, 0, 0.12);
        }

        /// <summary>
        /// A thin cup of honey comes down in another glass's shallow water. Where a particle of that water stands over the floor is the honey's side of a bottom of 1 mm already: it was
        /// taken for there, met the honey and was thrown out at 8 to 12 m/s, and the cup was kicked to half a metre a second and more. [kap-yeri] And none of it goes through the
        /// bottom into the honey: the water round a cup that had come to rest askew had it up to 1.4 mm elsewhere, and 41 to 212 particles were on its other side.
        /// [carpma-tur] Nor is either pressed together: four rounds a substep left the water under the cup 12 to 23 % too dense for up to 30 ms.
        /// </summary>
        [Theory]
        [InlineData("cylinder", 0.020)]
        [InlineData("cylinder", 0.026)]
        [InlineData("box", 0.032)]
        public void AThinCupSetDownInWaterThrowsNone(string shape, double half)
        {
            const double Wall = 0.001, Floor = 0.023, High = 0.03;
            string F(double v) => v.ToString(CultureInfo.InvariantCulture);
            var world = new WorldDocument();
            world.AddBody("box", 0.5, 0.5, 0.02, new WorldPose(), "CAM").IsStatic = true;
            double wide = 2 * half + 0.05;
            var glass = world.AddBody("cylinder", wide, wide, 0.06, new WorldPose { Z = 0.02 }, "CAM");
            glass.IsStatic = true;
            (glass.Parameters["tube.wall"], glass.Parameters["tube.bottom"]) = ("0.003", "0.003");
            world.AddBody("cylinder", wide - 0.0066, wide - 0.0066, 0.012, new WorldPose { Z = Floor + 0.0003 }, "PLA").Parameters["liquid"] = "water";
            var cup = world.AddBody(shape, 2 * half, 2 * half, High, new WorldPose { Z = Floor + 0.014 }, "PLA");
            if (shape == "box") (cup.Parameters["shell"], cup.Parameters["wall"]) = ("true", F(Wall));
            else (cup.Parameters["tube.wall"], cup.Parameters["tube.bottom"]) = (F(Wall), F(Wall));
            double inside = 2 * (half - Wall) - 6e-4;
            world.AddBody(shape, inside, inside, 0.015, new WorldPose { Z = Floor + 0.014 + Wall + 3e-4 }, "PLA").Parameters["liquid"] = "honey";

            var physics = WorldPhysics.Build(world, new ApproximateGeometry(world, PartLibrary.Default).GeometryOf, null);
            var body = physics.Scene.FindBody(cup.Id)!;
            double fastest = 0, cupFastest = 0, dense = 0, from = body.Position.Z;
            for (int ms = 1; ms <= 160; ms++)
            {
                physics.Advance(1e-3, null);
                cupFastest = Math.Max(cupFastest, body.Velocity.Length);
                foreach (var l in physics.Liquids) dense = Math.Max(dense, l.Body.MaxCompression);
                if (ms > 60)
                    foreach (var l in physics.Liquids)
                        for (int i = 0; i < l.Body.Count; i++) fastest = Math.Max(fastest, l.Body.Velocity(i).Length);
            }

            _out.WriteLine($"{shape}: the liquids at most {fastest:0.00} m/s, the cup {cupFastest:0.000} m/s, come down {1e3 * (from - body.Position.Z):0.0} mm; at most {100 * dense:0.0} % too dense");
            Assert.Equal(2, physics.Liquids.Count());
            Assert.InRange(fastest, 0.2, 3.5);
            Assert.InRange(cupFastest, 0.1, 0.3);
            Assert.InRange(dense, 0, 0.11);
            Assert.InRange(from - body.Position.Z, 0.011, 0.0145);
        }
    }
}
