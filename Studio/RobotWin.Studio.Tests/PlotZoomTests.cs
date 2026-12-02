using RobotWin.Studio.Analysis;

namespace RobotWin.Studio.Tests
{
    /// <summary>
    /// [d14-14] A plot's zoom: the range shown is held to the data's ends, a wheel notch zooms about the pointer, a pan
    /// moves the view without leaving the data, the y axis fits what is shown, and a view of everything is no view.
    /// </summary>
    public class PlotZoomTests
    {
        [Fact]
        public void TheViewIsHeldToTheDataAndAllOfItIsNoView()
        {
            Assert.Equal((4.0, 5.0), PlotZoom.Clamp(4, 5, 0, 10));
            Assert.Equal((8.0, 10.0), PlotZoom.Clamp(9, 11, 0, 10));   // past the end: slid back, its width kept
            Assert.Null(PlotZoom.Clamp(-1, 12, 0, 10));
            Assert.Equal((0.0, 10.0), PlotZoom.Shown(null, 0, 10));
            Assert.Equal((8.0, 10.0), PlotZoom.Shown((8, 50), 0, 10));
            Assert.Equal((0.0, 10.0), PlotZoom.Shown((20, 30), 0, 10));   // a view off the data shows all of it
            // never narrower than a millionth of the data
            var tiny = PlotZoom.Clamp(5, 5 + 1e-12, 0, 10)!.Value;
            Assert.Equal(1e-5, tiny.To - tiny.From, 9);
        }

        [Fact]
        public void TheWheelZoomsAboutThePointerAndThePanKeepsTheWidth()
        {
            // in about x = 2 on 0 … 10: 2 stays where it was on the plot (a fifth of the way), the range is 8 wide
            var v = PlotZoom.Wheel(2, 0, 10, true, 0, 10)!.Value;
            Assert.Equal(0.4, v.From, 9);
            Assert.Equal(8.4, v.To, 9);
            Assert.Equal(0.2, (2 - v.From) / (v.To - v.From), 9);
            // out again from there: all of it, no view
            Assert.Null(PlotZoom.Wheel(2, v.From, v.To, false, 0, 10));
            var p = PlotZoom.Pan(4, 5, 0.5, 0, 10)!.Value;
            Assert.Equal((4.5, 5.5), (p.From, p.To));
            Assert.Equal((9.0, 10.0), PlotZoom.Pan(8, 9, 3, 0, 10));
        }

        [Fact]
        public void TheYAxisFitsWhatIsShown()
        {
            var x = Enumerable.Range(0, 1001).Select(i => i * 0.01).ToArray();
            var y = x.Select(v => v * v).ToArray();
            var all = PlotZoom.YRange(new[] { (x, new double[]?[] { y }) }, 0, 10);
            Assert.Equal(-6, all.Lo, 9);
            Assert.Equal(106, all.Hi, 9);
            // y = x² over 4 … 5 is 16 … 25, widened 6 % either side
            var part = PlotZoom.YRange(new[] { (x, new double[]?[] { y, null }) }, 4, 5);
            Assert.Equal(16 - 0.54, part.Lo, 6);
            Assert.Equal(25 + 0.54, part.Hi, 6);
            Assert.True(double.IsNaN(PlotZoom.YRange(new[] { (x, new double[]?[] { y }) }, 20, 30).Lo));
        }
    }
}
