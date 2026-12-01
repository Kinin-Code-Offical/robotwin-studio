using RobotWin.Studio.Theme;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>[ui-sayi] A dragged label's step: a range's five-hundredth, else a two-hundredth of the value, on 1, 2 or 5.</summary>
public class NumberScrubTests
{
    [Theory]
    [InlineData(25, 0.3, 50, 0.1)]                   // a ground's width, 0.3 … 50 m: 0.0994 → 0.1 m a pixel
    [InlineData(0.6, 0.02, 2, 0.005)]                // a friction, 0.02 … 2: 0.00396 → 0.005
    [InlineData(20, -40, 125, 0.2)]                  // a temperature, −40 … 125 °C: 0.33 → 0.2
    [InlineData(1000, double.NegativeInfinity, double.PositiveInfinity, 5)]   // no range: 1000 / 200
    [InlineData(0, double.NegativeInfinity, double.PositiveInfinity, 0.000005)]   // zero: from a thousandth
    public void TheStepSuitsTheField(double value, double min, double max, double step) =>
        Assert.Equal(step, NumberScrub.StepFor(value, min, max), 9);

    [Fact]
    public void AWholeNumberStepsByWholeNumbers()
    {
        Assert.Equal(1, NumberScrub.StepFor(10, 1, 100, whole: true));
        Assert.Equal(20, NumberScrub.StepFor(5000, 0, 10000, whole: true));
    }
}
