using System.Linq;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[plc-adres] Variables bound to the process image: their first values, their width, and two names for one place.</summary>
    public class PlcAddressTests
    {
        private static StProgram Built(string source)
        {
            var p = StProgram.Compile(source, out var errors);
            Assert.True(p != null, string.Join("\n", errors.Select(e => e.InEnglish())));
            return p!;
        }

        [Fact]
        public void AnAddressedVariableStartsAtItsFirstValue()
        {
            var p = Built("VAR\n Speed AT %MW3 : INT := 50;\n Lamp AT %QX0.2 : BOOL := TRUE;\n Seen : INT;\nEND_VAR\nSeen := Speed;");
            Assert.Equal((50, true), (p.Memory[3], p.Outputs[2]));
            Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((50.0, 50, 1.0, true), (p.Read("Seen"), p.Memory[3], p.Read("Lamp"), p.Outputs[2]));
        }

        [Fact]
        public void AColdRestartBringsTheMemoryBackToo()
        {
            var p = Built("VAR\n Speed AT %MW3 : INT := 50;\n Count : INT;\nEND_VAR\nCount := Count + 1;\nSpeed := Speed + 1;\n%MW9 := %MW9 + 1;");
            for (int i = 0; i < 5; i++) Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((55, 5), (p.Memory[3], p.Memory[9]));
            p.Restart();
            Assert.Equal((50, 0), (p.Memory[3], p.Memory[9]));
            Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((51, 1, 1.0), (p.Memory[3], p.Memory[9], p.Read("Count")));
        }

        /// <summary>A word is 16 bits; what they mean is the variable's type.</summary>
        [Theory]
        [InlineData("INT", 40000, -25536)]
        [InlineData("UINT", 40000, 40000)]
        [InlineData("WORD", 40000, 40000)]
        [InlineData("SINT", -5, -5)]
        [InlineData("BYTE", 200, 200)]
        public void AWordHoldsItsVariablesType(string type, double written, double read)
        {
            var p = Built($"VAR\n W AT %MW0 : {type};\n Seen : DINT;\n Go : BOOL;\nEND_VAR\nSeen := W;\nIF W > 1000 THEN Go := TRUE; END_IF;");
            Assert.True(p.Write("W", written));
            for (int i = 0; i < 2; i++) Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((read, read, read > 1000 ? 1.0 : 0.0), (p.Read("W"), p.Read("Seen"), p.Read("Go")));
        }

        /// <summary>A type wider than its address takes the words after it, the low one first.</summary>
        [Theory]
        [InlineData("DINT", -100000, new[] { 31072, -2, 0, 0 })]
        [InlineData("UDINT", 4000000000, new[] { 10240, -4501, 0, 0 })]
        [InlineData("REAL", 1.5, new[] { 0, 16320, 0, 0 })]
        [InlineData("TIME", 100000, new[] { -31072, 1, 0, 0 })]
        [InlineData("LREAL", 1.1, new[] { -26214, -26215, -26215, 16369 })]
        [InlineData("LINT", -3, new[] { -3, -1, -1, -1 })]
        public void AWideTypeTakesTheWordsAfterIt(string type, double value, int[] words)
        {
            var p = Built($"VAR\n W AT %MW4 : {type};\n Seen : {type};\nEND_VAR\nSeen := W;");
            Assert.True(p.Write("W", value));
            Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((value, value), (p.Read("W"), p.Read("Seen")));
            Assert.Equal(words, p.Memory.Skip(4).Take(4).Select(w => (int)w));
        }

        [Theory]
        [InlineData("VAR\n W AT %MW0 : BOOL;\nEND_VAR\n;", "%MW0 is a word")]
        [InlineData("VAR\n W AT %MX0.1 : INT;\nEND_VAR\n;", "%MX0.1 is a bit")]
        [InlineData("VAR\n Wide AT %MW0 : DINT;\n Next AT %MW1 : INT;\nEND_VAR\n;", "WIDE is DINT")]
        [InlineData("VAR\n Wide AT %MW0 : REAL;\nEND_VAR\n%MW1 := 3;", "%MW1")]
        [InlineData("VAR\n Wide AT %MW255 : REAL;\nEND_VAR\n;", "past the end")]
        [InlineData("VAR\n W AT %MW256 : INT;\nEND_VAR\n;", "%MW256 is not known")]
        [InlineData("VAR\n W AT %IX8.0 : BOOL;\nEND_VAR\n;", "%IX8.0 is not known")]
        [InlineData("VAR\n W AT %MX0.8 : BOOL;\nEND_VAR\n;", "%MX0.8 is not known")]
        [InlineData("VAR\n W AT %KW0 : INT;\nEND_VAR\n;", "%KW0 is not known")]
        public void WhatAnAddressDoesNotHoldIsRefused(string source, string said)
        {
            Assert.Null(StProgram.Compile(source, out var errors));
            Assert.Contains(said, errors.Single().English);
        }

        /// <summary>One place under every size of address, and laid over each other on purpose.</summary>
        [Fact]
        public void BitsBytesWordsAndDoubleWordsAreOnePlace()
        {
            var p = Built("VAR\n Speed AT %MD1 : REAL;\n Low AT %MW2 : WORD;\n High AT %MW3 : WORD;\n Ready AT %MX8.1 : BOOL;\n Lamps AT %QB0 : BYTE;\n Pins, Whole : DINT;\nEND_VAR\n" +
                          "Speed := 1.5;\nReady := TRUE;\n%MX9.7 := TRUE;\nLamps := 16#A5;\n%Q0.1 := TRUE;\nPins := %IB0;\nWhole := %MD2;");
            p.Inputs[0] = p.Inputs[7] = true;
            Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((0.0, 0x3FC0, 0x8002, 129.0, 32770.0), (p.Read("Low"), (int)p.Read("High"), (ushort)p.Memory[4], p.Read("Pins"), p.Read("Whole")));
            Assert.Equal("11100101", string.Concat(p.Outputs.Take(8).Select(o => o ? 1 : 0)));
            Assert.Equal(0xA7, p.Read("Lamps"));
        }

        /// <summary>A panel may ask for a word that no line of the program names.</summary>
        [Fact]
        public void APlaceTheProgramDoesNotNameIsReadAndWritten()
        {
            var p = Built("VAR\n N : INT;\nEND_VAR\nN := N + 1;");
            Assert.Equal(0, p.Read("%MW7"));
            Assert.True(p.Write("%mw7", 25));
            Assert.True(p.Write("%MX16.0", 1));
            Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((25.0, 25, 1, 1.0), (p.Read("%MW7"), p.Memory[7], p.Memory[8], p.Read("%MX14.0")));
            Assert.False(p.Write("%IX0.0", 1));
            Assert.False(p.Write("%MW900", 1));
            Assert.Equal(double.NaN, p.Read("%MW900"));
        }

        /// <summary>A scan that faults leaves nothing of itself in the image.</summary>
        [Fact]
        public void AFaultedScanLeavesTheImageAsItWas()
        {
            var p = Built("VAR\n Lamp AT %QX0.0 : BOOL;\n Count AT %MW0 : INT;\n Zero : INT := 1;\nEND_VAR\nCount := Count + 1;\nLamp := Count < 3;\nIF Count = 3 THEN Zero := 0; END_IF;\nCount := Count / Zero;");
            Assert.True(p.Scan(10) && p.Scan(10), p.FaultEnglish);
            Assert.False(p.Scan(10));
            Assert.Equal((2, true), (p.Memory[0], p.Outputs[0]));
        }

        [Fact]
        public void TwoNamesOfOneAddressAreOnePlace()
        {
            var p = Built("VAR\n First AT %MW5 : INT;\n Second AT %MW5 : INT;\n Out1 AT %QX0.0 : BOOL;\n Seen, Direct : INT; Lit : BOOL;\nEND_VAR\n" +
                          "First := 7;\nSeen := Second;\n%MW5 := %MW5 + 1;\nDirect := First;\n%QX0.0 := TRUE;\nLit := Out1;");
            Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((7.0, 8.0, 1.0), (p.Read("Seen"), p.Read("Direct"), p.Read("Lit")));
            Assert.Equal((8, 8.0, 8.0, true), (p.Memory[5], p.Read("First"), p.Read("Second"), p.Outputs[0]));
        }

        [Fact]
        public void OneNameWritesAndTheOtherOnlyReads()
        {
            foreach (string order in new[] { " A AT %MW1 : INT;\n B AT %MW1 : INT;", " B AT %MW1 : INT;\n A AT %MW1 : INT;" })
            {
                var p = Built("VAR\n" + order + "\n Seen : INT;\nEND_VAR\nA := A + 1;\nSeen := B;");
                for (int i = 1; i <= 3; i++)
                {
                    Assert.True(p.Scan(10), p.FaultEnglish);
                    Assert.Equal((i, i, (double)i), (i, p.Memory[1], p.Read("Seen")));
                }
            }
        }

        /// <summary>A word read as a signed number and as an unsigned one is the same 16 bits.</summary>
        [Fact]
        public void OneWordUnderTwoTypes()
        {
            var p = Built("VAR\n Signed AT %MW1 : INT;\n Bits AT %MW1 : WORD;\n S, W : DINT;\nEND_VAR\nSigned := -2;\nW := Bits;\nBits := 16#8000;\nS := Signed;");
            Assert.True(p.Scan(10), p.FaultEnglish);
            Assert.Equal((65534.0, -32768.0), (p.Read("W"), p.Read("S")));
        }
    }
}
