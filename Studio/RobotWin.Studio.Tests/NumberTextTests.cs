using System.Globalization;
using RobotWin.Studio.Pages;
using RobotWin.Studio.Theme;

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
            Assert.Equal(turkish, NumberCheck.Shown(stored));
            Assert.Equal(stored, NumberCheck.Stored(NumberCheck.Shown(stored)));
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(stored, NumberCheck.Shown(stored));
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
    public void WhatIsKeptIsWhatTheCircuitReads(string typed, double value, string kept) => Assert.Equal(kept, SchematicPage.StoredQuantity(typed, value));
}
