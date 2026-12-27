using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[ortadan-olcek] Dragging the handle in the middle shrinks as readily as it grows.</summary>
    public class ScaleDragTests
    {
        [Fact]
        public void TheMiddleShrinksAsFarAsItGrows()
        {
            Assert.Equal(1, ScaleDrag.FromMiddle(0, 0), 12);
            Assert.Equal(2, ScaleDrag.FromMiddle(100, 0), 12);
            Assert.Equal(0.5, ScaleDrag.FromMiddle(-100, 0), 12);
            Assert.Equal(0.5, ScaleDrag.FromMiddle(0, 100), 12);   // down the screen
            for (int px = -600; px <= 600; px += 25)
                Assert.Equal(1, ScaleDrag.FromMiddle(px, 0) * ScaleDrag.FromMiddle(-px, 0), 9);
        }

        [Fact]
        public void AFartherDragIsAlwaysSmaller()
        {
            double last = double.MaxValue;
            for (int px = 0; px <= 660; px += 5)
            {
                double f = ScaleDrag.FromMiddle(-px, 0);
                Assert.InRange(f, ScaleDrag.Least, last - 1e-9);
                last = f;
            }
        }

        [Fact]
        public void NothingShrinksToNothing()
        {
            Assert.True(ScaleDrag.ByLever(80, 0) > 0);
            Assert.True(ScaleDrag.ByLever(80, -40) > 0);
            Assert.True(ScaleDrag.ToTenth(0.02) > 0);
            Assert.Equal(0.7, ScaleDrag.FromMiddle(ScaleDrag.ToMiddle(0.7), 0), 12);
        }
    }
}
