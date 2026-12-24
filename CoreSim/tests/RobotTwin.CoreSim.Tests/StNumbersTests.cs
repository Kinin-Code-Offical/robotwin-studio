using System.Linq;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [st-tur] Structured Text reckons in the types it declares: whole numbers in 32 bits or more, signed or not, a REAL in
    /// single precision, NOT and the shifts in their operand's own width; IEC 61131-3's functions by place and by name; a
    /// function of the program's own is never taken for one of them.
    /// </summary>
    public class StNumbersTests
    {
        private static StProgram Run(string text, int scans = 1)
        {
            var p = StProgram.Compile(text, out var errors);
            Assert.True(p != null, string.Join("\n", errors.Select(e => e.InEnglish())));
            for (int k = 0; k < scans; k++) Assert.True(p!.Scan(10), p.FaultEnglish);
            return p!;
        }

        [Theory]
        // NOT keeps its operand's width
        [InlineData("w : WORD := 16#00FF; d : DWORD;", "d := NOT w;", "d", 65280)]
        [InlineData("w : WORD := 16#00FF; b : BOOL;", "b := (NOT w) = 16#FF00;", "b", 1)]
        [InlineData("y : BYTE := 16#0F; d : DINT;", "d := NOT y;", "d", 240)]
        [InlineData("i : INT := 5; d : DINT;", "d := NOT i;", "d", -6)]
        [InlineData("w : WORD := 16#FFFF; d : DWORD;", "d := w AND NOT 16#00F0;", "d", 65295)]
        // a timer that ran past the end of an unsigned 32-bit count still says how long it has been
        [InlineData("last : UDINT := 4294967290; now : UDINT := 4; b : BOOL;", "b := (now - last) >= 10;", "b", 1)]
        [InlineData("last : UDINT := 4294967290; now : UDINT := 4; r : REAL;", "r := UDINT_TO_REAL(now - last);", "r", 10)]
        // 32-bit products keep their low bits exactly
        [InlineData("x : UDINT := 4294967291;", "x := x * 1103515245 + 12345;", "x", 3072370712)]
        [InlineData("a : DINT := 2147483647; b : BOOL;", "b := a + 1 < 0;", "b", 1)]
        // two INTs are worked out in 32 bits, as they were
        [InlineData("a : INT := 30000; b : INT := 200; d : DINT;", "d := a * b / 100;", "d", 60000)]
        [InlineData("l : LINT := 5000000000;", "l := l + 1;", "l", 5000000001)]
        [InlineData("l : LINT;", "l := 1000000 * 10000;", "l", 10000000000)]
        // ** from left to right
        [InlineData("r : LREAL;", "r := 2.0 ** 3.0 ** 2.0;", "r", 64)]
        // a flag at the top of a double word
        [InlineData("d : DINT := -1; b : BOOL;", "b := (d AND 16#80000000) <> 0;", "b", 1)]
        // SEL and MIN of an integer and a real are real
        [InlineData("i : INT := 7; r : LREAL;", "r := SEL(FALSE, i, 2.5) / 2;", "r", 3.5)]
        public void WholeNumbersAreReckonedInTheirWidth(string vars, string body, string name, double expected) =>
            Assert.Equal(expected, Run("VAR " + vars + " END_VAR\n" + body).Read(name));

        [Fact]
        public void ARealIsSinglePrecisionAndAnLrealIsNot()
        {
            var p = Run("VAR r : REAL := 0.1; l : LREAL := 0.1; third : REAL; lthird : LREAL; same, off : BOOL; big : REAL := 16777216.0; END_VAR\n" +
                        "third := 1.0 / 3.0; lthird := 1.0 / 3.0; same := r = 0.1; off := r = l; big := big + 1.0;");
            Assert.Equal((double)0.1f, p.Read("r"));
            Assert.Equal(0.1, p.Read("l"));
            Assert.Equal((double)(1f / 3f), p.Read("third"));
            Assert.Equal(1.0 / 3.0, p.Read("lthird"));
            Assert.Equal(1, p.Read("same"));   // the literal is a REAL beside a REAL
            Assert.Equal(0, p.Read("off"));
            Assert.Equal(16777216, p.Read("big"));   // one is under a REAL's last digit here
            Assert.Equal(0.1, StProgram.Shown("REAL", p.Read("r")));   // said in its own digits
        }

        [Fact]
        public void ARealIsSaidInItsOwnDigitsWhereverItStands()
        {
            var p = Run(@"TYPE Pt : STRUCT X : REAL; Y : LREAL; END_STRUCT; END_TYPE
FUNCTION_BLOCK Half
VAR_INPUT IN : REAL; END_VAR
VAR_OUTPUT OUT : REAL; N : INT; END_VAR
OUT := IN / 2.0; N := 3;
END_FUNCTION_BLOCK
VAR r : REAL := 0.7; a : ARRAY[1..2] OF REAL; p : Pt; h : Half; END_VAR
a[2] := 0.3; p.X := 0.9; p.Y := 0.9; h(IN := 0.2);");
            Assert.Equal(new[] { 0.7, 0.3, 0.9, 0.9, 0.1, 3 }, new[] { "r", "a[2]", "p.X", "p.Y", "h.OUT", "h.N" }.Select(p.ReadShown));
            Assert.NotEqual(0.7, p.Read("r"));
        }

        [Fact]
        public void ASmallStepStopsAddingToALargeReal()
        {
            var p = Run("VAR sum : REAL := 100000.0; END_VAR\nsum := sum + 0.001;", 1000);
            Assert.Equal(100000, p.Read("sum"));   // half of a REAL's step there is 0.0039
        }

        [Theory]
        [InlineData("SHL(w, 4)", 0x2340)]
        [InlineData("SHR(w, 4)", 0x0123)]
        [InlineData("ROL(w, 4)", 0x2341)]
        [InlineData("ROR(w, 4)", 0x4123)]
        [InlineData("ROL(w, 20)", 0x2341)]
        [InlineData("SHL(w, 16)", 0)]
        [InlineData("SHL(IN := w, N := 8)", 0x3400)]
        [InlineData("SHL(1, k)", 8)]
        [InlineData("MOVE(w)", 0x1234)]
        [InlineData("MUX(k, 10, 11, 12, 13)", 13)]
        [InlineData("MUX(K := 1, IN0 := 10, IN1 := 11)", 11)]
        [InlineData("MUX(9, 10, 11)", 11)]
        [InlineData("LIMIT(MN := 0, IN := 7, MX := 5)", 5)]
        [InlineData("ADD(k, 4, 5)", 12)]
        [InlineData("SUB(k, 4)", -1)]
        [InlineData("MUL(k, 4, 5)", 60)]
        [InlineData("DIV(k, 2)", 1)]
        [InlineData("SEL(GT(k, 2, 1), 5, 6)", 6)]
        [InlineData("SEL(EQ(k, 3, 4), 5, 6)", 5)]
        [InlineData("TO_INT(2.5)", 2)]
        [InlineData("REAL_TO_INT(3.5)", 4)]
        public void TheStandardFunctionsOfWholeNumbers(string call, double expected) =>
            Assert.Equal(expected, Run("VAR w : WORD := 16#1234; k : INT := 3; d : DINT; END_VAR\nd := " + call + ";").Read("d"));

        [Fact]
        public void AShiftOfASignedNumberKeepsItsSign()
        {
            var p = Run("VAR i : INT := -16; a, b, c : INT; d : DWORD; END_VAR\na := SHR(i, 2); b := SHL(i, 1); c := SHR(i, 40); d := SHL(1, 31);");
            Assert.Equal(-4, p.Read("a"));
            Assert.Equal(-32, p.Read("b"));
            Assert.Equal(-1, p.Read("c"));
            Assert.Equal(2147483648, p.Read("d"));
        }

        [Theory]
        [InlineData("LOG(1000.0)", 3)]
        [InlineData("ASIN(0.5)", 0.52359877559829887)]
        [InlineData("ACOS(0.5)", 1.0471975511965979)]
        [InlineData("ATAN2(1.0, -1.0)", 2.3561944901923448)]
        [InlineData("ATAN2(Y := -1.0, X := 0.0)", -1.5707963267948966)]
        [InlineData("EXPT(2.0, 10)", 1024)]
        [InlineData("MOVE(1.25)", 1.25)]
        [InlineData("MUX(1, 0.5, 2)", 2)]
        public void TheStandardFunctionsOfReals(string call, double expected) =>
            Assert.Equal(expected, Run("VAR l : LREAL; END_VAR\nl := " + call + ";").Read("l"), 12);

        [Fact]
        public void TextsPassThroughMoveAndMux()
        {
            var p = Run("VAR s, t : STRING; k : INT := 2; END_VAR\ns := MUX(k, 'a', 'b', 'c'); t := MOVE(s);");
            Assert.Equal("c", p.ReadText("t"));
        }

        [Fact]
        public void AFunctionOfTheProgramsOwnIsNotTakenForAConversionOrANewName()
        {
            var p = Run(@"FUNCTION DEG_TO_RAD : LREAL
VAR_INPUT x : LREAL; END_VAR
DEG_TO_RAD := x * 3.14159265358979 / 180.0;
END_FUNCTION
FUNCTION LOG : INT
VAR_INPUT x : INT; END_VAR
LOG := x + 1;
END_FUNCTION
VAR a : LREAL; b : INT; END_VAR
a := DEG_TO_RAD(90.0);
b := LOG(4);");
            Assert.Equal(1.5707963267948966, p.Read("a"), 12);
            Assert.Equal(5, p.Read("b"));
        }

        [Theory]
        [InlineData("d := SHL(r, 1);", "SHL takes whole numbers")]
        [InlineData("d := SHL(b, 1);", "SHL takes whole numbers")]
        [InlineData("d := SHL(d);", "SHL takes 2 values")]
        [InlineData("d := LIMIT(LOW := 1, IN := d, MX := 5);", "has no input 'LOW'")]
        [InlineData("d := LIMIT(MN := 1, MN := 2, MX := 5);", "is given twice")]
        [InlineData("d := FOO_TO_BAR(d);", "FOO_TO_BAR")]
        [InlineData("d := MUX(r, 1, 2);", "MUX")]
        [InlineData("b := MUX(0, b, 2);", "MUX")]
        public void AWrongCallIsRefusedWhereItStands(string line, string says)
        {
            Assert.Null(StProgram.Compile("VAR d : DINT; r : REAL; b : BOOL; END_VAR\n\n" + line, out var errors));
            Assert.Contains(says, errors[0].InEnglish());
            Assert.Equal(3, errors[0].Line);
        }

        [Fact]
        public void ADividedNumberAtTheEndOfItsRangeDoesNotStopThePlc()
        {
            var p = Run("VAR a : DINT := -2147483648; m : DINT := -1; q, r : DINT; l : LINT := -9223372036854775807; END_VAR\nq := a / m; r := a MOD m; l := l / m;");
            Assert.Equal(-2147483648, p.Read("q"));   // the quotient wraps as the PLC's register does
            Assert.Equal(0, p.Read("r"));
        }

        [Fact]
        public void ADiagramsLinksHoldWhatTheirBlocksGive()
        {
            var fbd = new FbdProgram { Declarations = "VAR\n A : DINT := 100000;\n W : WORD := 40000;\n Sum, Top : DINT;\n L : LREAL := 0.1;\n LSum : LREAL;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            void Two(string kind, string first, string second, string to)
            {
                var a = fbd.Add(net, "in", 0, 0, first);
                var b = fbd.Add(net, "in", 0, 80, second);
                var k = fbd.Add(net, kind, 200, 0);
                var o = fbd.Add(net, "out", 400, 0, to);
                fbd.Connect(net, a.Id, "OUT", k.Id, "IN1");
                fbd.Connect(net, b.Id, "OUT", k.Id, "IN2");
                fbd.Connect(net, k.Id, "OUT", o.Id, "IN");
            }

            Two("ADD", "A", "A", "Sum");
            Two("MAX", "W", "W", "Top");
            Two("ADD", "L", "L", "LSum");
            var p = fbd.Compile(out var errors);
            Assert.True(p != null, string.Join("\n", errors.Select(e => e.InEnglish())));
            Assert.True(p!.Scan(10), p.FaultEnglish);
            Assert.Equal(200000, p.Read("Sum"));
            Assert.Equal(40000, p.Read("Top"));
            Assert.Equal(0.2, p.Read("LSum"));
        }
    }
}
