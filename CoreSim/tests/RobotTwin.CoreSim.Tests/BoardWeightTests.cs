using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kart-kutle] What a run without the app's models gives a board and the things beside it: their size and their weight.</summary>
    public class BoardWeightTests
    {
        private static (WorldDocument World, WorldObject Board, Schematic Design) BoardWith(params string[] presets)
        {
            var library = PartLibrary.Default;
            var design = new Schematic();
            int x = 0;
            foreach (var preset in presets) design.AddPart(library, preset, new GridPoint(10 * x++, 0));
            var world = new WorldDocument();
            var package = new ProjectPackage { Schematic = design };
            var d = world.AddDesign(package);
            return (world, world.AddBoard(d, new WorldPose()), design);
        }

        [Fact]
        public void ABoardWeighsItsLaminateAndItsParts()
        {
            var (world, board, design) = BoardWith("ecap-1000u", "res-470", "hdr-1x2");
            var layout = PinPlaces.BoardOf(design, PartLibrary.Default)!;
            var g = new ApproximateGeometry(world, PartLibrary.Default).GeometryOf(board);
            Assert.InRange(g.Max.X - g.Min.X, layout.Width * 1e-3 - 1e-9, layout.Width * 1e-3 + 1e-9);
            Assert.InRange(g.Max.Y - g.Min.Y, layout.Height * 1e-3 - 1e-9, layout.Height * 1e-3 + 1e-9);
            double laminate = layout.Width * layout.Height * 1e-6 * 0.0016 * 1850;
            // a 10 × 16 mm electrolytic 1.7 g, a quarter-watt resistor 0.25 g, a two-pin header 0.4 g
            Assert.InRange(g.MassKg - laminate, 0.0022, 0.0025);
            Assert.True(g.Max.Z > 0.015, $"as high as its capacitor: {g.Max.Z * 1e3:F1} mm");
        }

        [Fact]
        public void ABatteryOnWiresIsNotOnTheBoard()
        {
            var (world, board, _) = BoardWith("bat-9v", "hdr-1x2");
            var (bare, bareBoard, _) = BoardWith("hdr-1x2");
            var with = new ApproximateGeometry(world, PartLibrary.Default).GeometryOf(board);
            var without = new ApproximateGeometry(bare, PartLibrary.Default).GeometryOf(bareBoard);
            double area = ((with.Max.X - with.Min.X) * (with.Max.Y - with.Min.Y) - (without.Max.X - without.Min.X) * (without.Max.Y - without.Min.Y)) * 0.0016 * 1850;
            Assert.InRange(with.MassKg - without.MassKg - area, -1e-6, 1e-6);   // 45 g of battery beside it
        }

        [Theory]
        [InlineData("dualsense", 0.280, 0.150)]
        [InlineData("dualshock4", 0.210, 0.150)]
        [InlineData("xbox-pad", 0.287, 0.150)]
        [InlineData("wifi-router", 0.300, 0.180)]
        [InlineData("estop-40", 0.190, 0.070)]
        [InlineData("safety-relay-24", 0.200, 0.0225)]
        [InlineData("door-switch-tongue", 0.110, 0.030)]
        [InlineData("servo-mg996r", 0.055, 0.054)]
        [InlineData("servo-sg90", 0.009, 0.0313)]
        public void TheThingsBesideABoardAreAsLargeAndHeavyAsTheyAre(string preset, double mass, double width)
        {
            var world = new WorldDocument();
            var o = world.AddComponent(PartLibrary.Default, preset, new WorldPose());
            var g = new ApproximateGeometry(world, PartLibrary.Default).GeometryOf(o);
            Assert.InRange(g.MassKg, 0.999 * mass, 1.001 * mass);
            Assert.InRange(g.Max.X - g.Min.X, width - 1e-4, width + 1e-4);
            if (preset.StartsWith("servo", StringComparison.Ordinal) && ModelBody.Of(o) is { } app)
            {
                Assert.InRange((g.Min - app.Min).Length + (g.Max - app.Max).Length, 0, 1e-5);   // the app's body
                Assert.True(g.PortPivot.Z > g.Max.Z && g.PortPivot.Z < g.Max.Z + 0.007, "its horn over its gear tower");
            }
        }
    }
}
