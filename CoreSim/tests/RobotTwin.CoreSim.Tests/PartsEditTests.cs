using System;
using System.Linq;
using RobotTwin.CoreSim.Pcb;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[parca-tablosu] Parts edited where they stand: the tracks on their pads stay on them.</summary>
    public class PartsEditTests
    {
        private static (BoardDocument Board, BoardComponent Part, Track Track) OnePart()
        {
            var board = new BoardDocument { Width = 60, Height = 40 };
            var part = new BoardComponent { RefDes = "R1", FootprintId = "HDR-1x2", X = 20, Y = 20 };
            part.PadNets["1"] = "A";
            part.PadNets["2"] = "B";
            board.Components.Add(part);
            var pad = board.Pads().First(p => p.Net == "A");
            var track = new Track { Net = "A", Layer = CopperLayer.Top, X1 = pad.X, Y1 = pad.Y, X2 = 5, Y2 = 5, Width = 0.3 };
            board.Tracks.Add(track);
            return (board, part, track);
        }

        [Theory]
        [InlineData(7.5, -3, 0)]
        [InlineData(0, 0, 90)]
        [InlineData(-4, 6, 270)]
        public void ATracksEndStaysOnThePadOfAPartMovedOrTurned(double dx, double dy, int turn)
        {
            var (board, part, track) = OnePart();
            Assert.Equal(0, PartsEdit.Apply(board, new[] { part }, () => (part.X, part.Y, part.Rotation) = (part.X + dx, part.Y + dy, turn)));
            var pad = board.Pads().First(p => p.Net == "A");
            Assert.Equal((pad.X, pad.Y), (track.X1, track.Y1));
            Assert.Equal((5.0, 5.0), (track.X2, track.Y2));   // (its other end is on no pad of the part)
        }

        [Fact]
        public void ATrackOnAPartThatChangedSidesGoesAndTheOthersStay()
        {
            var (board, part, track) = OnePart();
            var far = new Track { Net = "A", Layer = CopperLayer.Top, X1 = 5, Y1 = 5, X2 = 5, Y2 = 15, Width = 0.3 };
            board.Tracks.Add(far);
            Assert.Equal(1, PartsEdit.Apply(board, new[] { part }, () => part.Side = CopperLayer.Bottom));
            Assert.Equal(new[] { far }, board.Tracks);
            Assert.DoesNotContain(track, board.Tracks);
        }

        [Fact]
        public void APartThatOnlyWasLockedKeepsItsTracks()
        {
            var (board, part, track) = OnePart();
            var was = (track.X1, track.Y1, track.X2, track.Y2);
            Assert.Equal(0, PartsEdit.Apply(board, new[] { part }, () => part.Locked = true));
            Assert.Equal(was, (track.X1, track.Y1, track.X2, track.Y2));
        }
    }
}
