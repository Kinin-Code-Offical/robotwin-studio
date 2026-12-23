using System.Globalization;
using RobotWin.Studio.Theme;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>[k10-k14] A value kept as text with a point reads with the language's separator in its box, and comes back as it was.</summary>
public class NumberTextTests
{
    [Theory]
    [InlineData("0.65", "0,65")]
    [InlineData("-12.5", "-12,5")]
    [InlineData("180", "180")]
    [InlineData("4.7k", "4.7k")]
    [InlineData("GND:1,V+:2,SIG:3", "GND:1,V+:2,SIG:3")]
    [InlineData("SG90", "SG90")]
    public void APlainNumberReadsWithTheLanguagesSeparator(string stored, string turkish)
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = RobotTwin.CoreSim.Formats.TextCulture.Turkish;
            Assert.Equal(turkish, NumberText.Shown(stored));
            Assert.Equal(stored, NumberText.Stored(NumberText.Shown(stored)));
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(stored, NumberText.Shown(stored));
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }

    [Theory]
    [InlineData("0,65", 0.65, "0.65")]
    [InlineData("0.65", 0.65, "0.65")]
    [InlineData("4k7", 4700, "4k7")]
    [InlineData("1000/3", 1000.0 / 3, "333.333333")]
    [InlineData("-10/+50", -0.2, "-10/+50")]
    [InlineData("-20 % / +80 %", -0.25, "-20 % / +80 %")]
    public void WhatIsKeptIsWhatTheCircuitReads(string typed, double value, string kept) => Assert.Equal(kept, NumberText.Quantity(typed, value));

    /// <summary>[ondalik] A value with its unit: the language's separator on the screen, a point in what is written to a file.</summary>
    [Theory]
    [InlineData(3.3, "V", "3,3 V", "3.3 V")]
    [InlineData(0.0047, "A", "4,7 mA", "4.7 mA")]
    [InlineData(-0.5, "dB", "-0,5 dB", "-0.5 dB")]
    [InlineData(12, "V", "12 V", "12 V")]
    public void AValueWithItsUnitIsShownInTheLanguagesDecimals(double value, string unit, string turkish, string kept)
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = RobotTwin.CoreSim.Formats.TextCulture.Turkish;
            Assert.Equal(turkish, RobotTwin.CoreSim.Design.SiValue.Shown(value, unit));
            Assert.Equal(kept, RobotTwin.CoreSim.Design.SiValue.Format(value, unit));
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(kept, RobotTwin.CoreSim.Design.SiValue.Shown(value, unit));
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }
}
