using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yerlesim-baski] Parts placed by the program have room for their legends: nine of the sixteen ready circuits' boards had one printed over another's or cut by the edge.</summary>
    public class LegendPlacingTests
    {
        private readonly ITestOutputHelper _out;

        public LegendPlacingTests(ITestOutputHelper output) => _out = output;

        public static IEnumerable<object[]> Names() => CircuitExamples.Names.Select(n => new object[] { n });

        [Theory]
        [MemberData(nameof(Names))]
        public void NoLegendLiesOverAnotherOrTheEdge(string name)
        {
            var board = BoardDocument.Synchronize(CircuitExamples.Build(name, PartLibrary.Default)!, PartLibrary.Default);
            var (w, h) = (board.Width, board.Height);
            var placed = AutoPlacer.Place(board);
            var bare = BoardDocument.Synchronize(CircuitExamples.Build(name, PartLibrary.Default)!, PartLibrary.Default);
            AutoPlacer.Place(bare, legend: false);
            _out.WriteLine($"{w:F0} × {h:F0} mm -> {board.Width:F0} × {board.Height:F0}, without the legends {bare.Width:F0} × {bare.Height:F0}, where {Legends(bare).Count} are printed over something");
            Assert.Empty(placed.Unplaced);
            Assert.Empty(Legends(board));
            Assert.True(new AutoRouter(board).Route().Complete);
            Assert.DoesNotContain(DesignRuleChecker.Check(board), v => v.Severity == DrcSeverity.Error);
            Assert.True(board.Width <= 1.2 * 1.2 * bare.Width);
        }

        private static List<string> Legends(BoardDocument board) => DesignRuleChecker.Check(board).Where(v => v.Rule.StartsWith("Serigrafi", System.StringComparison.Ordinal)).Select(v => v.Message).ToList();
    }
}
