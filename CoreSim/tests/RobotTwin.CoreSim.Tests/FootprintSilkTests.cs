using System.Linq;
using RobotTwin.CoreSim.Pcb;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [silk-pads] No built-in footprint draws its legend over its own pads: a 3 mm LED's circle, a TO-92's round back, a
    /// TO-220's front edge, a tactile switch's outline and a DO-201's reference did, so every new board with one of them
    /// opened with DRC warnings (the motor driver example with two) and a Gerber that clipped them.
    /// </summary>
    public class FootprintSilkTests
    {
        [Fact]
        public void NoFootprintsLegendCrossesItsOwnPads()
        {
            var flagged = FootprintLibrary.AllIds.Where(id =>
            {
                var board = new BoardDocument { Width = 200, Height = 200 };
                board.Components.Add(new BoardComponent { RefDes = "X1", FootprintId = id, X = 100, Y = 100 });
                return DesignRuleChecker.SilkOverPads(board).Count > 0;
            }).ToList();
            Assert.True(flagged.Count == 0, "legend over its own pads: " + string.Join(", ", flagged));
        }

        [Fact]
        public void TheOutlinesAreStillDrawn()
        {
            // broken where the pads are, not gone: a 3 mm LED keeps most of its circle, a TO-92 its round back
            foreach (var id in new[] { "LED-3MM", "TO92", "TACT-6", "TO220" })
            {
                var fp = FootprintLibrary.Get(id)!;
                Assert.True(fp.Silkscreen.Count + fp.SilkCircles.Count >= 4, id + " lost its outline");
            }
        }
    }
}
