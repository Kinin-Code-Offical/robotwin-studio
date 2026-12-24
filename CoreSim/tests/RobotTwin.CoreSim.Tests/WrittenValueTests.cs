using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[deger-yazimi] The value written beside a part, as people write it: read as they mean it, or not read at all.</summary>
    public sealed class WrittenValueTests
    {
        /// <summary>Symbol, what is written, the value in the part's own unit; null: it says none, so the part keeps its own.</summary>
        private static readonly (string Symbol, string Written, double? Value)[] Written =
        {
            ("R", "10k", 1e4), ("R", "4k7", 4700), ("R", "0R", 0), ("R", "0", 0), ("R", "0 Ω", 0), ("R", "R47", 0.47), ("R", "R005", 0.005), ("R", "10 k\u2126", 1e4), ("R", "10kOhm", 1e4), ("R", "10 KOHM", 1e4),
            ("R", "1MEG", 1e6), ("R", "1M", 1e6), ("R", "2M2", 2.2e6), ("R", "5m", 0.005), ("R", "5mΩ 1%", 0.005), ("R", "10k 1%", 1e4), ("R", "10 k 1%", 1e4), ("R", "4.7 k 1%", 4700), ("R", "1% 10k", 1e4),
            ("R", "10k±5%", 1e4), ("R", "10k/0.1W", 1e4), ("R", "0.25W 10k", 1e4), ("R", "1/4W 100", 100), ("R", "100, 1%", 100), ("R", "4,7k", 4700), ("R", "4K7J", 4700), ("R", "10KF", 1e4), ("R", "100RJ", 100),
            ("R", "2.2", 2.2), ("R", "0402 10k", 1e4), ("R", "10k_0402", 1e4), ("R", "1k5 0603", 1500), ("R", "10k NTC", 1e4), ("R", "NTC 10K 3950", 1e4),
            ("R", "0805", null), ("R", "RC0402FR-0710KL", null), ("R", "NC", null), ("R", "DNP", null), ("R", "1.5.2", null),
            ("C", "100n", 1e-7), ("C", "100nF/50V", 1e-7), ("C", "10 uF", 1e-5), ("C", "10 uF 50V", 1e-5), ("C", "10 \u03BCF 50V", 1e-5), ("C", "100 nF X7R", 1e-7), ("C", "100NF", 1e-7), ("C", "10UF", 1e-5),
            ("C", "22PF", 22e-12), ("C", "22p NP0", 22e-12), ("C", "4u7/16V", 4.7e-6), ("C", "50V 10uF", 1e-5), ("C", "470µ 35V", 470e-6), ("C", "2n2 X7R 0402", 2.2e-9), ("C", "n47", 0.47e-9), ("C", "1F", 1), ("C", "1e-7", 1e-7),
            ("C", "104", 1e-7), ("C", "103K", 1e-8), ("C", "104J", 1e-7), ("C", "220K", 22e-12),
            ("C", "100", null), ("C", "0.1", null), ("C", "10k", null),
            ("L", "10uH", 1e-5), ("L", "10 uH 2A", 1e-5), ("L", "4u7", 4.7e-6), ("L", "2.2 mH", 2.2e-3), ("L", "100N", 1e-7), ("L", "10", null), ("L", "600R@100MHz", null), ("L", "SRN6045-100M", null),
            ("Fuse", "500mA", 0.5), ("Fuse", "2A/250V", 2), ("Fuse", "250V 2A", 2), ("Fuse", "T500mA", 0.5), ("Fuse", "F2A", 2), ("Fuse", "1.5", 1.5), ("Fuse", "Polyfuse 500mA", 0.5)
        };

        [Fact]
        public void AnImportedPartHasTheValueWrittenBesideIt()
        {
            var wrong = new List<string>();
            foreach (var (symbol, written, value) in Written)
            {
                string key = symbol switch { "R" => "resistance", "C" => "capacitance", "L" => "inductance", _ => "rating" };
                string Pin(string number, string y, int angle) =>
                    $"(pin passive line (at 0 {y} {angle}) (length 1.27) (name \"~\" (effects (font (size 1.27 1.27)))) (number \"{number}\" (effects (font (size 1.27 1.27)))))";
                string text = $"(kicad_symbol_lib (version 20220914) (generator kicad_symbol_editor) (symbol \"{symbol}\" (in_bom yes) (on_board yes) (property \"Reference\" \"{symbol[0]}\" (at 0 0 0)) "
                              + $"(property \"Value\" \"{written}\" (at 0 0 0)) (symbol \"{symbol}_1_1\" {Pin("1", "3.81", 270)} {Pin("2", "-3.81", 90)})))";
                var part = KiCadLibraryImport.ToCustomPart(KiCadLibraryImport.ImportSymbolLibrary(text, "Device")[0], null, PartLibrary.Default, out _)!;
                double? read = part.Parameters.TryGetValue(key, out string? kept) ? SiValue.Parse(kept, double.NaN) : null;
                if (read.HasValue != value.HasValue || read is { } v && !(Math.Abs(v - value!.Value) <= 1e-9 * Math.Abs(value.Value))) wrong.Add($"{symbol} '{written}': {read?.ToString("G6") ?? "nothing"} read, not {value?.ToString("G6") ?? "nothing"}");
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        [Theory]
        [InlineData("10 \u03BCF", 1e-5)]
        [InlineData("10 µF", 1e-5)]
        [InlineData("10 k\u2126", 1e4)]
        [InlineData("10 KOHM", 1e4)]
        [InlineData("1MEG", 1e6)]
        [InlineData("2.2 Meg", 2.2e6)]
        [InlineData("\u22125", -5)]
        [InlineData("1\u00A0k", 1000)]
        [InlineData("10 000", 1e4)]
        [InlineData("1 000,5", 1000.5)]
        [InlineData("3V3", 3.3)]
        [InlineData("1A5", 1.5)]
        [InlineData("5 mV", 5e-3)]
        public void AValueIsReadHoweverItIsWritten(string text, double value)
        {
            Assert.True(SiValue.TryParse(text, out double v));
            Assert.Equal(value, v, 1e-9 * Math.Abs(value));
        }

        [Theory]
        [InlineData("2N2222")]
        [InlineData("1N4148")]
        [InlineData("0x10")]
        [InlineData("3x3")]
        [InlineData("1h30")]
        [InlineData("4k7 0603")]
        [InlineData("10 20")]
        [InlineData("10 0000")]
        [InlineData("R47")]
        public void WhatIsNoValueIsNotReadAsOne(string text) => Assert.False(SiValue.TryParse(text, out double v), text + " read as " + v);

        [Fact]
        public void AFieldKnowsItsUnit()
        {
            foreach (var (text, unit, value) in new[] { ("R47", "Ω", 0.47), ("n47", "F", 0.47e-9), ("p5", "F", 0.5e-12), ("1MEG", "Ω", 1e6), ("10 k\u2126", "Ω", 1e4), ("10 KOHM", "Ω", 1e4), ("4k7", "Ω", 4700) })
            {
                var read = NumberInput.Read(text, unit);
                Assert.True(read.Ok, text);
                Assert.Equal(value, read.Value, 1e-9 * value);
            }

            Assert.False(NumberInput.Read("n47", "Ω").Ok);
            Assert.False(NumberInput.Read("10 20", "mm").Ok);
            Assert.Equal(12, NumberInput.Read("R47", "Ω", lookup: name => name == "R47" ? 12 : null).Value);   // a variable of that name goes first
        }

        [Fact]
        public void ASizeIsAsManyNumbersAsItNeeds()
        {
            ParameterDefinition Of(string part, string key) => PartLibrary.Default.Find(part)!.Parameters.First(p => p.Key == key);
            var plate = Of("pneumatic-cylinder", "plate");
            Assert.Equal("140x60", PartValues.Read(plate, "140x60"));
            Assert.Equal("140.5x60", PartValues.Read(plate, "140,5×60"));
            Assert.Equal("120", PartValues.Read(plate, "120"));
            Assert.Null(PartValues.Read(plate, "wide"));
            var box = PartLibrary.Default.Parts.SelectMany(p => p.Parameters).First(p => p.Key == "box");
            Assert.Equal("200x100x50", PartValues.Read(box, "200x100x50"));
            Assert.Null(PartValues.Read(box, "200x100"));
        }

        /// <summary>What a field keeps of a sum it worked out: six digits, small ones too ("1/30000" was kept as 0.000033).</summary>
        [Fact]
        public void AShownNumberKeepsItsDigits()
        {
            var r = new Random(4);
            for (int i = 0; i < 20000; i++)
            {
                double v = Math.Pow(10, r.NextDouble() * 24 - 12) * (r.Next(2) * 2 - 1);
                string shown = NumberInput.Show(v);
                Assert.True(Math.Abs(double.Parse(shown, CultureInfo.InvariantCulture) - v) <= 5.1e-6 * Math.Abs(v), $"{v:R} shown as {shown}");
                foreach (string written in new[] { SiValue.Format(v, "V", 6), SiValue.Shown(v, "V", 6) })
                    Assert.True(SiValue.TryParse(written, out double back) && Math.Abs(back - v) <= 5.1e-6 * Math.Abs(v), $"{v:R} written as {written}");
            }

            Assert.Equal("0.001", NumberInput.Show(0.001));
            Assert.Equal("0.00001", NumberInput.Show(1e-5));
            Assert.Equal("0", NumberInput.Show(0));
        }

        /// <summary>Every quantity of every part, written in the ways a field takes: the circuit gets that value, not the part's default.</summary>
        [Fact]
        public void TheCircuitReadsWhatAFieldTakes()
        {
            var wrong = new List<string>();
            int tried = 0;
            var library = PartLibrary.Default;
            foreach (var part in library.Parts)
                foreach (var p in part.Parameters.Where(PartValues.IsQuantity))
                    foreach (string written in new[] { "7*3", "21 " + p.Unit, "21" + p.Unit, "21" })
                    {
                        if (p.Unit == "m" && written == "21m") continue;   // (thousandths)
                        tried++;
                        string kept = library.ResolveParameters(part, null, new Dictionary<string, string> { [p.Key] = written })[p.Key];
                        if (!(Math.Abs(SiValue.Parse(kept, double.NaN) - 21) < 1e-9)) wrong.Add($"{part.Id}.{p.Key} '{written}' → '{kept}'");
                    }

            Assert.True(tried > 1000, tried + " tried");
            Assert.True(wrong.Count == 0, wrong.Count + " of " + tried + "\n" + string.Join("\n", wrong.Take(30)));
        }
    }
}
