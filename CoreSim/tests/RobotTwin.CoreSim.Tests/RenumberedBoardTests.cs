using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [b47-yeniden-numara] An unnamed net is called after its first pin, so numbering the parts afresh passes names on from net
    /// to net. A drawn board used to keep its copper under the old names while the pads took the new ones: every track then
    /// shorted two nets.
    /// </summary>
    public class RenumberedBoardTests
    {
        private readonly ITestOutputHelper _out;

        public RenumberedBoardTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        /// <summary>Resistors in a chain, each joined to the next by an unlabelled wire, numbered from the left or from the right.</summary>
        private static Schematic Chain(int parts, bool fromTheRight = false)
        {
            var sch = new Schematic();
            for (int i = 0; i < parts; i++) sch.AddPart(Lib, "res-1000", new GridPoint((fromTheRight ? parts - 1 - i : i) * 20, 0));
            var row = sch.Parts.OrderBy(p => p.Position.X).ToList();
            for (int i = 1; i < parts; i++) sch.AddWire(row[i - 1].Transform(3, 0), row[i].Transform(-3, 0));
            sch.Labels.Add(new NetLabel { Name = "IN", Position = row[0].Transform(-3, 0) });
            sch.Labels.Add(new NetLabel { Name = "OUT", Position = row[^1].Transform(3, 0) });
            return sch;
        }

        private static BoardDocument Drawn(Schematic sch)
        {
            var board = BoardDocument.Synchronize(sch, Lib);
            AutoPlacer.Place(board);
            Assert.True(new AutoRouter(board).Route().Complete);
            Assert.Empty(Errors(board));
            return board;
        }

        private static List<string> Errors(BoardDocument board) =>
            DesignRuleChecker.Check(board).Where(v => v.Severity == DrcSeverity.Error).Select(v => v.ToString()).ToList();

        private void AssertClean(BoardDocument board, int tracks)
        {
            var errors = Errors(board);
            _out.WriteLine($"{board.Components.Count} parts, {tracks} tracks before and {board.Tracks.Count} after, {errors.Count} errors");
            Assert.True(errors.Count == 0, string.Join("\n", errors.Take(5)));
        }

        [Theory]
        [InlineData(12)]
        [InlineData(24)]
        public void DeletingAPartAndClosingTheNumbersLeavesNoShort(int parts)
        {
            var sch = Chain(parts);
            var board = Drawn(sch);
            int tracks = board.Tracks.Count;
            var gone = sch.Parts[parts / 2];
            sch.Parts.Remove(gone);   // its two nets each lose a pad; the wires at them go with it
            sch.Wires.RemoveAll(w => w.Points.Any(p => p.Equals(gone.Transform(3, 0)) || p.Equals(gone.Transform(-3, 0))));
            Annotator.Annotate(sch, Lib, new AnnotationOptions { ResetExisting = true });
            BoardDocument.Synchronize(sch, Lib, board);
            Assert.DoesNotContain(DesignRuleChecker.Check(board), v => v.Rule == "Kısa devre");
            var names = new HashSet<string>(board.PadConnections().Select(c => c.Net));
            foreach (var net in names) Assert.Contains(board.Tracks, t => t.Net == net);   // what is joined still has its copper
        }

        [Theory]
        [InlineData(12)]
        [InlineData(24)]
        public void NumberingTheOtherWayRoundChangesNothingOnTheBoard(int parts)
        {
            var sch = Chain(parts, fromTheRight: true);
            var board = Drawn(sch);
            int tracks = board.Tracks.Count;
            var changes = Annotator.Annotate(sch, Lib, new AnnotationOptions { ResetExisting = true });
            Assert.Equal(parts, changes.Count);
            var preview = BoardSync.Preview(sch, Lib, board);
            Assert.False(preview.Destructive);
            BoardDocument.Synchronize(sch, Lib, board);
            Assert.Equal(tracks, board.Tracks.Count);
            AssertClean(board, tracks);
        }

        [Fact]
        public void TwoLabelsThatSwapTheirNamesTakeEverythingAlong()
        {
            var sch = Chain(6);
            var row = sch.Parts.OrderBy(p => p.Position.X).ToList();
            foreach (var (name, i) in new[] { ("CLK", 1), ("DATA", 3), ("KEEP", 4) }) sch.Labels.Add(new NetLabel { Name = name, Position = row[i].Transform(3, 0) });
            var board = Drawn(sch);
            int tracks = board.Tracks.Count;
            var fast = board.DefaultClass.Clone();
            fast.Name = "Fast";
            board.NetClasses.Add(fast);
            board.AssignClass("CLK", "Fast");
            board.NetColors["CLK"] = "#112233";
            board.NetColors["DATA"] = "#445566";
            board.DiffPairs.Add(new DiffPair { Positive = "CLK", Negative = "KEEP" });
            board.LengthGroups.Add(new LengthGroup { Name = "bus", Nets = { "DATA", "KEEP" } });
            board.MountingHoles.Add(new MountingHole { X = -50, Y = -50, Net = "DATA" });
            var clk = board.Tracks.Where(t => t.Net == "CLK").ToList();
            Assert.NotEmpty(clk);

            foreach (var l in sch.Labels) l.Name = l.Name == "CLK" ? "DATA" : l.Name == "DATA" ? "CLK" : l.Name;
            BoardDocument.Synchronize(sch, Lib, board);
            board.MountingHoles[0].X = 3;
            Assert.Equal("CLK", board.MountingHoles[0].Net);
            board.MountingHoles.Clear();
            AssertClean(board, tracks);
            Assert.All(clk, t => Assert.Equal("DATA", t.Net));
            Assert.Equal("Fast", board.ClassFor("DATA").Name);
            Assert.NotEqual("Fast", board.ClassFor("CLK").Name);
            Assert.Equal(("#112233", "#445566"), (board.NetColorOf("DATA"), board.NetColorOf("CLK")));
            Assert.Equal(("DATA", "KEEP"), (board.DiffPairs[0].Positive, board.DiffPairs[0].Negative));
            Assert.Equal(new[] { "CLK", "KEEP" }, board.LengthGroups[0].Nets);
        }

        [Fact]
        public void AnAcceptedMarkerStaysAcceptedUnderTheNewNames()
        {
            var sch = Chain(4);
            var row = sch.Parts.OrderBy(p => p.Position.X).ToList();
            sch.Labels.Add(new NetLabel { Name = "N1", Position = row[1].Transform(3, 0) });
            var board = Drawn(sch);
            var t = board.Tracks.First(x => x.Net == "N1");
            board.Tracks.Add(new Track { Net = "N1", Layer = t.Layer, X1 = t.X1, Y1 = t.Y1, X2 = t.X1 + 0.4, Y2 = t.Y1 + 0.4, Width = 0.05 });   // a stub too thin for the rules
            var markers = DrcPolicy.Apply(board, DesignRuleChecker.Check(board)).Shown.Where(v => v.Message.Contains("N1")).ToList();
            Assert.NotEmpty(markers);
            foreach (var v in markers) DrcPolicy.Exclude(board, v, "tried");
            int shown = DrcPolicy.Apply(board, DesignRuleChecker.Check(board)).Shown.Count;

            sch.Labels.Single(l => l.Name == "N1").Name = "CLK";
            foreach (var (p, i) in row.Select((p, i) => (p, i))) p.RefDes = "RX" + (9 - i);
            BoardDocument.Synchronize(sch, Lib, board);
            var after = DrcPolicy.Apply(board, DesignRuleChecker.Check(board));
            Assert.Equal(shown, after.Shown.Count);
            Assert.Equal(markers.Count, after.Excluded.Count);
        }

        [Fact]
        public void CopperOfANetThatIsGoneDoesNotPassToTheNetThatTookItsName()
        {
            // R1–R2 and R3–R4 are two pairs; R1 and R2 are deleted and the others numbered from 1: "R3.x" is now "R1.x"
            var sch = new Schematic();
            for (int i = 0; i < 4; i++) sch.AddPart(Lib, "res-1000", new GridPoint(i * 20, 0));
            sch.AddWire(sch.Parts[0].Transform(3, 0), sch.Parts[1].Transform(-3, 0));
            sch.AddWire(sch.Parts[2].Transform(3, 0), sch.Parts[3].Transform(-3, 0));
            var board = Drawn(sch);
            var second = board.Tracks.Where(t => t.Net.StartsWith("R3")).ToList();
            Assert.NotEmpty(second);
            sch.Parts.RemoveRange(0, 2);
            sch.Wires.RemoveAt(0);
            Annotator.Annotate(sch, Lib, new AnnotationOptions { ResetExisting = true });
            Assert.True(BoardSync.Preview(sch, Lib, board).Destructive);   // what goes is told first
            BoardDocument.Synchronize(sch, Lib, board);
            Assert.Equal(second, board.Tracks);
            Assert.All(second, t => Assert.StartsWith("R1", t.Net));
            Assert.Empty(Errors(board));
        }
    }
}
