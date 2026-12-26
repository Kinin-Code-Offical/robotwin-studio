using System.Linq;
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[k10-k14] The one reading of a typed number: what it takes, what it refuses and why, and the echo.</summary>
    public class NumberInputTests
    {
        [Theory]
        [InlineData("4k7", "Ω", 4700)]
        [InlineData("100n", "F", 100e-9)]
        [InlineData("2.2M", "Ω", 2.2e6)]
        [InlineData("10 kΩ", "Ω", 1e4)]
        [InlineData("100R", "Ω", 100)]
        [InlineData("4R7", "Ω", 4.7)]
        [InlineData("3V3", "V", 3.3)]
        [InlineData("12 V", "V", 12)]
        [InlineData("500m", "bar", 0.5)]
        [InlineData("2.4GHz", "Hz", 2.4e9)]
        [InlineData("20 ms", "s", 0.02)]
        [InlineData("5mm", "m", 0.005)]
        [InlineData("2,5", "", 2.5)]
        [InlineData("2.5", "", 2.5)]
        [InlineData("20*2", "", 40)]
        [InlineData("max(2; 5)", "", 5)]
        [InlineData("45°", "°", 45)]
        [InlineData("80 %", "%", 80)]
        [InlineData("1e-3", "", 0.001)]
        [InlineData("−5", "", -5)]
        public void ReadsWhatIsTyped(string text, string unit, double expected)
        {
            var r = NumberInput.Read(text, unit);
            Assert.True(r.Ok, $"{text}: {r.Problem}");
            Assert.Equal(expected, r.Value, 9);
        }

        [Theory]
        [InlineData("abc", "Ω", NumberProblem.NotANumber)]
        [InlineData("12abc", "", NumberProblem.NotANumber)]
        [InlineData("1k2m", "Ω", NumberProblem.NotANumber)]
        [InlineData("∞", "", NumberProblem.NotFinite)]
        [InlineData("-Infinity", "", NumberProblem.NotFinite)]
        [InlineData("NaN", "", NumberProblem.NotFinite)]
        [InlineData("1e999", "", NumberProblem.NotFinite)]
        [InlineData("1e308", "", NumberProblem.TooLarge)]
        [InlineData("1.234,5", "", NumberProblem.Separators)]
        [InlineData("1,234.5", "", NumberProblem.Separators)]
        [InlineData("1.2.3", "", NumberProblem.Separators)]
        [InlineData("   ", "", NumberProblem.Empty)]
        public void RefusesWithTheReason(string text, string unit, NumberProblem problem)
        {
            var r = NumberInput.Read(text, unit);
            Assert.False(r.Ok);
            Assert.Equal(problem, r.Problem);
        }

        [Fact]
        public void TheRangeIsRefusedNotClamped()
        {
            var high = NumberInput.Read("60", "m", 0.3, 50);
            Assert.Equal(NumberProblem.AboveMax, high.Problem);
            Assert.Equal(50, high.Limit);
            var low = NumberInput.Read("0.1", "m", 0.3, 50);
            Assert.Equal(NumberProblem.BelowMin, low.Problem);
            Assert.Equal(0.3, low.Limit);
            Assert.Equal(NumberProblem.NotWhole, NumberInput.Read("2.5", whole: true).Problem);
            Assert.Equal(3, NumberInput.Read("3", whole: true).Value);
            // a field whose range reaches beyond the usual size takes the large value
            Assert.True(NumberInput.Read("2e15", string.Empty, 0, 1e18).Ok);
        }

        [Fact]
        public void TheEchoSaysHowItReads()
        {
            Assert.Equal("= 1 mΩ", NumberInput.Echo(0.001, "Ω"));
            Assert.Equal("= 4.7 kΩ", NumberInput.Echo(4700, "Ω"));
            Assert.Equal("= 25.4 mm", NumberInput.Echo(25.4, "mm"));
            Assert.Equal("= 45°", NumberInput.Echo(45, "°"));
        }

        [Fact]
        public void APartValueIsNeverInfinite()
        {
            Assert.False(SiValue.TryParse("NaN", out _));
            Assert.False(SiValue.TryParse("1e999", out _));
            Assert.True(SiValue.TryParse("4k7", out double v));
            Assert.Equal(4700, v, 9);
        }

        [Fact]
        public void AnUnreadableQuantityIsAProblem()
        {
            var s = new Schematic();
            s.Parts.Add(new SchematicPart { RefDes = "R1", PartId = "resistor", Position = new GridPoint(10, 10) });
            s.Parts[0].Parameters["resistance"] = "abc";
            var bad = ElectricalRulesChecker.Check(s, PartLibrary.Default).Where(v => v.Code == "value-unreadable").ToList();
            Assert.Single(bad);
            Assert.Contains("R1", bad[0].Message);
            Assert.Equal("R1: Resistance 'abc' does not read as a value; the simulation uses a default value in its place.", bad[0].English);   // [api-metin]
            s.Parts[0].Parameters["resistance"] = "4k7";
            Assert.DoesNotContain(ElectricalRulesChecker.Check(s, PartLibrary.Default), v => v.Code == "value-unreadable");
        }
    }
}
