using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[parca-pasta] Where a pie's items lie: by the pointer's direction, and by the number that stands there on a keypad.</summary>
    public class PieMenuTests
    {
        [Theory]
        [InlineData(0, -50, 8, 0)]
        [InlineData(40, -40, 8, 1)]
        [InlineData(50, 6, 8, 2)]
        [InlineData(0, 50, 8, 4)]
        [InlineData(-50, 0, 8, 6)]
        [InlineData(-40, -45, 8, 7)]
        [InlineData(5, 5, 8, -1)]
        [InlineData(50, 0, 4, 1)]
        [InlineData(50, 0, 0, -1)]
        public void TheDirectionPicksTheItem(double x, double y, int count, int item) => Assert.Equal(item, PieLayout.ItemAt(x, y, count));

        [Theory]
        [InlineData(8, 8, 0)]
        [InlineData(9, 8, 1)]
        [InlineData(6, 8, 2)]
        [InlineData(2, 8, 4)]
        [InlineData(4, 8, 6)]
        [InlineData(7, 8, 7)]
        [InlineData(5, 8, -1)]
        [InlineData(0, 8, -1)]
        [InlineData(6, 4, 1)]
        [InlineData(9, 4, -1)]
        [InlineData(6, 6, -1)]
        public void AKeypadsNumberPicksTheItemThatLiesThere(int digit, int count, int item) => Assert.Equal(item, PieLayout.ItemOn(digit, count));
    }
}
