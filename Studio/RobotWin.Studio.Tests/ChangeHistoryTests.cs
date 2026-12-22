using System.Linq;
using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[u13] The circuit's and the board's undo says what each step did, and its words follow the step to redo and back.</summary>
    public class ChangeHistoryTests
    {
        [Fact]
        public void EachStepKeepsItsOwnWords()
        {
            var h = new ChangeHistory();
            string doc = "a";
            h.Begin(doc);
            doc = "b";
            h.Commit("R3 yerleştirildi");
            h.Commit("a later status");   // the step's words are its own, not the next message
            h.Begin(doc);
            doc = "c";
            h.Commit("2 öğe silindi");
            Assert.Equal("2 öğe silindi", h.UndoLabel);
            Assert.Equal(new[] { "2 öğe silindi", "R3 yerleştirildi" }, h.UndoLabels);

            var undone = h.Undo(doc)!.Value;
            Assert.Equal(("b", "2 öğe silindi"), (undone.State, undone.Label));
            doc = undone.State;
            Assert.Equal("2 öğe silindi", h.RedoLabel);
            Assert.Equal("R3 yerleştirildi", h.UndoLabel);

            var redone = h.Redo(doc)!.Value;
            Assert.Equal(("c", "2 öğe silindi"), (redone.State, redone.Label));
            Assert.Null(h.Redo("c"));
        }

        [Fact]
        public void AStepWithoutWordsOrNothingChangedAndANewChangeAfterUndo()
        {
            var h = new ChangeHistory();
            h.Begin("a");
            h.Commit(null);
            Assert.Equal(1, h.UndoCount);
            Assert.Null(h.UndoLabel);

            h.Begin("a2");
            h.Cancel();   // nothing changed after all
            Assert.Equal(1, h.UndoCount);

            h.Undo("b");
            Assert.Equal(1, h.RedoCount);
            h.Begin("a");   // a new change drops what could be redone
            Assert.Equal(0, h.RedoCount);
        }

        [Fact]
        public void ItKeepsTheLastTwoHundredSteps()
        {
            var h = new ChangeHistory();
            for (int i = 0; i < ChangeHistory.Limit + 25; i++)
            {
                h.Begin("s" + i);
                h.Commit("step " + i);
            }

            Assert.Equal(ChangeHistory.Limit, h.UndoCount);
            Assert.Equal("step " + (ChangeHistory.Limit + 24), h.UndoLabel);
            string? last = null;
            while (h.Undo("x") is { } s) last = s.Label;
            Assert.Equal("step 25", last);   // the oldest 25 went
        }

        [Fact]
        public void AChangeCalledOffGivesBackWhatItKeptAndLongStepsAreKeptPacked()
        {
            var h = new ChangeHistory();
            string big = string.Concat(Enumerable.Range(0, 20_000).Select(i => "{\"x\":" + i + ",\"net\":\"GND\"}"));
            for (int i = 0; i < 10; i++)
            {
                h.Begin(i + big);
                h.Commit("step " + i);
            }

            h.Begin("last" + big);
            Assert.Equal("last" + big, h.Cancel());
            Assert.Equal(10, h.UndoCount);
            h.WaitPacked();   // (not a while: with every core at other tests the packing had not had its turn in 20 s)
            Assert.True(h.Bytes < 10L * big.Length, $"{h.Bytes} bytes for ten times {2L * big.Length}");
            Assert.Equal("9" + big, h.Undo("now")!.Value.State);
            Assert.Null(new ChangeHistory().Cancel());
        }
    }
}
