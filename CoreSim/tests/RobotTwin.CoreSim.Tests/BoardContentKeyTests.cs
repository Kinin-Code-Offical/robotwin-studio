using RobotTwin.CoreSim.Pcb;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[bigscene] Copies of one board share what is drawn from it: the key follows the board's saved content.</summary>
    public class BoardContentKeyTests
    {
        [Fact]
        public void CopiesOfOneDesignShareAKeyAndAnEditChangesIt()
        {
            var board = new BoardDocument { Width = 60, Height = 40 };
            board.Tracks.Add(new Track { Net = "A", X1 = 5, Y1 = 5, X2 = 30, Y2 = 5 });
            var copy = board.Clone();
            Assert.NotSame(board, copy);
            Assert.Equal(board.ContentKey(), copy.ContentKey());

            copy.Tracks[0].X2 = 31;
            Assert.NotEqual(board.ContentKey(), copy.ContentKey());
            copy.Tracks[0].X2 = 30;
            copy.Width = 61;
            Assert.NotEqual(board.ContentKey(), copy.ContentKey());
        }
    }
}
