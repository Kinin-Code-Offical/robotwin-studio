using System.Linq;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[fbd-islev] Every block of the diagram's menu builds as it is placed, and the functions give what they are called for.</summary>
    public class FbdFunctionsTests
    {
        public static TheoryData<string> Kinds
        {
            get
            {
                var all = new TheoryData<string>();
                foreach (var k in FbdProgram.Kinds.Where(k => k.Key is not ("in" or "out" or "const"))) all.Add(k.Key);
                return all;
            }
        }

        private static StProgram Built(FbdProgram fbd)
        {
            var p = fbd.Compile(out var errors);
            Assert.True(p != null, string.Join("\n", errors.Select(e => e.InEnglish())) + "\n" + fbd.ToStructuredText(out _));
            Assert.True(p!.Scan(10), p.FaultEnglish);
            return p;
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public void EveryBlockOfTheMenuBuildsAndGivesItsOutputs(string key)
        {
            var kind = FbdProgram.KindOf(key)!;
            var fbd = new FbdProgram { Declarations = "VAR\n B : BOOL;\n T : TIME;\n N : LREAL;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var block = fbd.Add(net, key, 200, 0);
            foreach (var (pin, type, normally) in kind.Inputs)
                if (normally == null)
                    fbd.Connect(net, fbd.Add(net, "const", 0, 0, "", type switch { FbdType.Bool => "TRUE", FbdType.Time => "T#1s", _ => "1" }).Id, "OUT", block.Id, pin);
            foreach (var (pin, type) in kind.Outputs)
                fbd.Connect(net, block.Id, pin, fbd.Add(net, "out", 400, 0, type switch { FbdType.Bool => "B", FbdType.Time => "T", _ => "N" }).Id, "IN");
            Built(fbd);
        }

        [Theory]
        [InlineData("MOD", "17", "5", 2)]
        [InlineData("EXPT", "2.0", "0.5", 1.4142135623730951)]
        [InlineData("ATAN2", "1.0", "-1.0", 2.3561944901923448)]
        [InlineData("SHL", "3", "4", 48)]
        [InlineData("SHR", "48", "4", 3)]
        [InlineData("ROR", "1", "1", 2147483648)]
        [InlineData("ABS", "-2.5", null, 2.5)]
        [InlineData("SQRT", "2.0", null, 1.4142135623730951)]
        [InlineData("LN", "2.0", null, 0.69314718055994529)]
        [InlineData("LOG", "2.0", null, 0.3010299956639812)]
        [InlineData("EXP", "1.0", null, 2.7182818284590451)]
        [InlineData("SIN", "0.5", null, 0.479425538604203)]
        [InlineData("COS", "0.5", null, 0.87758256189037276)]
        [InlineData("TAN", "0.5", null, 0.54630248984379048)]
        [InlineData("ASIN", "0.5", null, 0.52359877559829882)]
        [InlineData("ACOS", "0.5", null, 1.0471975511965979)]
        [InlineData("ATAN", "0.5", null, 0.46364760900080609)]
        [InlineData("TRUNC", "-2.75", null, -2)]
        [InlineData("TRUNC", "1.0E300", null, 9223372036854774784)]
        public void AFunctionBlockGivesItsFunctionsValue(string key, string first, string? second, double expected)
        {
            var fbd = new FbdProgram { Declarations = "VAR\n N : LREAL;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var pins = FbdProgram.KindOf(key)!.Inputs.Select(i => i.Key).ToArray();
            var block = fbd.Add(net, key);
            fbd.Connect(net, fbd.Add(net, "const", 0, 0, "", first).Id, "OUT", block.Id, pins[0]);
            if (second != null) fbd.Connect(net, fbd.Add(net, "const", 0, 40, "", second).Id, "OUT", block.Id, pins[1]);
            fbd.Connect(net, block.Id, "OUT", fbd.Add(net, "out", 400, 0, "N").Id, "IN");
            Assert.Equal(expected, Built(fbd).Read("N"), 12);
        }

        [Theory]
        [InlineData(2, 0, 10)]
        [InlineData(2, 1, 11)]
        [InlineData(2, 3, 11)]   // past the inputs that are there: the last of them
        [InlineData(4, 2, 12)]
        [InlineData(4, 3, 13)]
        public void ASelectorTakesTheInputItsNumberSays(int inputs, int k, double expected)
        {
            var fbd = new FbdProgram { Declarations = "VAR\n K : INT := " + k + ";\n N : INT;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var mux = fbd.Add(net, "MUX");
            fbd.Connect(net, fbd.Add(net, "in", 0, 0, "K").Id, "OUT", mux.Id, "K");
            for (int i = 0; i < inputs; i++) fbd.Connect(net, fbd.Add(net, "const", 0, 0, "", (10 + i).ToString()).Id, "OUT", mux.Id, "IN" + i);
            fbd.Connect(net, mux.Id, "OUT", fbd.Add(net, "out", 0, 0, "N").Id, "IN");
            Assert.Equal(expected, Built(fbd).Read("N"));
        }

        [Fact]
        public void ASelectorWithAGapSaysWhichInputIsMissing()
        {
            var fbd = new FbdProgram { Declarations = "VAR\n N : INT;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var mux = fbd.Add(net, "MUX");
            foreach (string pin in new[] { "K", "IN0", "IN1", "IN3" }) fbd.Connect(net, fbd.Add(net, "const", 0, 0, "", "1").Id, "OUT", mux.Id, pin);
            Assert.Null(fbd.Compile(out var errors));
            Assert.Contains("IN2", errors.Single().English);
        }

        /// <summary>[fbd-tur] A variable's type is what the language makes of it, however its declaration is written.</summary>
        [Theory]
        [InlineData("Up", FbdType.Bool)]
        [InlineData("down", FbdType.Bool)]
        [InlineData("Speed", FbdType.Num)]
        [InlineData("Wait", FbdType.Time)]
        [InlineData("Points[2]", FbdType.Num)]
        [InlineData("Spot.There", FbdType.Bool)]
        [InlineData("T2.Q", FbdType.Bool)]
        [InlineData("T1.ET", FbdType.Time)]
        [InlineData("%IX0.3", FbdType.Bool)]
        [InlineData("%MW4", FbdType.Num)]
        [InlineData("Nothing", FbdType.Any)]
        [InlineData("", FbdType.Any)]
        public void AVariablesPinIsOfItsType(string name, FbdType type)
        {
            const string types = "TYPE\n Place : STRUCT\n  X, Y : LREAL;\n  There : BOOL;\n END_STRUCT;\nEND_TYPE\n";
            const string vars = "VAR\n Up, Down : BOOL; (* Speed : TIME; *)\n Speed, Gain : REAL; Wait : TIME;\n Points : ARRAY[0..3] OF REAL;\n Spot : Place;\n T1, T2 : TON;\nEND_VAR";
            Assert.Equal(type, new FbdProgram { Declarations = types + vars }.TypeOfVariable(name));
        }

        [Fact]
        public void EveryNameOfADeclarationIsFound() =>
            Assert.Equal(new[] { "A", "B", "Lamp", "T1", "T2", "Grid", "Said" }, StDeclarations.Names(
                "TYPE Place : STRUCT X, Y : REAL; END_STRUCT; END_TYPE\nFUNCTION F : INT\nVAR_INPUT In1 : INT; END_VAR\nF := In1;\nEND_FUNCTION\n" +
                "VAR A, B : BOOL; END_VAR\nVAR_GLOBAL CONSTANT\n Lamp AT %QX0.1 : BOOL; // it's Late : BOOL;\n T1,\n  T2 : TON; (* Gone : INT; *)\n" +
                " Grid : ARRAY[1..2, 1..3] OF INT := 1, 2;\n Said : STRING := 'x; Not : INT;';\nEND_VAR"));

        /// <summary>A copied timer does not take the name of one declared in a line with others.</summary>
        [Fact]
        public void ACopiedTimerTakesAFreeName()
        {
            var part = new FbdProgram();
            part.Networks.Add(new FbdNetwork());
            part.Add(part.Networks[0], "TON", 0, 0, "T1", "T#1s");
            var fbd = new FbdProgram { Declarations = "VAR\n T1, T2 : TON;\nEND_VAR" };
            fbd.Networks.Add(new FbdNetwork());
            string id = fbd.Insert(fbd.Networks[0], part, 0, 0).Single();
            Assert.Equal("T3", fbd.Networks[0].Block(id)!.Name);
        }

        /// <summary>Two timers declared in one line are the ones the blocks run, and a link from a REAL keeps its fraction.</summary>
        [Fact]
        public void NamesThatShareALineAreDeclared()
        {
            var fbd = new FbdProgram { Declarations = "VAR\n Run, Lamp : BOOL;\n T1, T2 : TON;\n Speed, Half : REAL;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var timer = fbd.Add(net, "TON", 0, 0, "T2", "T#20ms");
            fbd.Connect(net, fbd.Add(net, "in", 0, 0, "Run").Id, "OUT", timer.Id, "IN");
            fbd.Connect(net, timer.Id, "Q", fbd.Add(net, "out", 0, 0, "Lamp").Id, "IN");
            var half = fbd.Add(net, "MUL");
            fbd.Connect(net, fbd.Add(net, "in", 0, 0, "Speed").Id, "OUT", half.Id, "IN1");
            fbd.Connect(net, fbd.Add(net, "const", 0, 0, "", "0.5").Id, "OUT", half.Id, "IN2");
            fbd.Connect(net, half.Id, "OUT", fbd.Add(net, "out", 0, 0, "Half").Id, "IN");
            var p = Built(fbd);
            p.Write("Run", 1);
            p.Write("Speed", 2.5);
            for (int i = 0; i < 3; i++) p.Scan(10);
            Assert.Equal((1.0, 1.25, 20.0), (p.Read("Lamp"), p.Read("Half"), p.Read("T2.ET")));
            Assert.Contains("_F1_mul1_OUT : REAL;", fbd.ToStructuredText(out _));
            Assert.NotNull(StProgram.Compile(fbd.ToStructuredText(out _), out _));
        }

        [Fact]
        public void AnErrorSaysWhichBlockItIsIn()
        {
            var fbd = new FbdProgram { Declarations = "VAR\n Speed : REAL;\n N : INT;\nEND_VAR" };
            fbd.Networks.Add(new FbdNetwork { Comment = "first\nof two" });
            fbd.Connect(fbd.Networks[0], fbd.Add(fbd.Networks[0], "in", 0, 0, "N").Id, "OUT", fbd.Add(fbd.Networks[0], "out", 0, 0, "N").Id, "IN");
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var moved = fbd.Add(net, "ROR");
            fbd.Connect(net, fbd.Add(net, "in", 0, 0, "Speed").Id, "OUT", moved.Id, "IN");
            fbd.Connect(net, moved.Id, "OUT", fbd.Add(net, "out", 0, 0, "N").Id, "IN");
            Assert.Null(fbd.Compile(out var errors));
            Assert.Equal((2, "Network 2, 'ror1': ROR takes whole numbers."), (errors.Single().Line, errors.Single().English));
        }

        /// <summary>A divisor whose bits are all past the register is nought there: the program faults, nothing is thrown at whoever runs it.</summary>
        [Theory]
        [InlineData("/", "division")]
        [InlineData("MOD", "MOD")]
        public void ADivisorThatTheRegisterDoesNotHoldFaultsTheProgram(string op, string said)
        {
            var p = StProgram.Compile($"VAR\n Big, N : UDINT := 7;\nEND_VAR\nN := Big {op} (65536 * 65536);", out var errors);
            Assert.True(p != null, string.Join("\n", errors.Select(e => e.InEnglish())));
            Assert.False(p!.Scan(10));
            Assert.Equal($"Line 4: {said} by zero.", p.FaultEnglish);
        }

        [Fact]
        public void ACounterGoesBothWays()
        {
            var fbd = new FbdProgram { Declarations = "VAR\n Up, Down, Full, Empty : BOOL;\n N : INT;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var c = fbd.Add(net, "CTUD", 0, 0, "C1", "2");
            fbd.Connect(net, fbd.Add(net, "in", 0, 0, "Up").Id, "OUT", c.Id, "CU");
            fbd.Connect(net, fbd.Add(net, "in", 0, 0, "Down").Id, "OUT", c.Id, "CD");
            fbd.Connect(net, c.Id, "QU", fbd.Add(net, "out", 0, 0, "Full").Id, "IN");
            fbd.Connect(net, c.Id, "QD", fbd.Add(net, "out", 0, 0, "Empty").Id, "IN");
            fbd.Connect(net, c.Id, "CV", fbd.Add(net, "out", 0, 0, "N").Id, "IN");
            var p = Built(fbd);
            Assert.Equal((0.0, 0.0, 1.0), (p.Read("N"), p.Read("Full"), p.Read("Empty")));
            void Pulse(string name)
            {
                p.Write(name, 1);
                p.Scan(10);
                p.Write(name, 0);
                p.Scan(10);
            }

            Pulse("Up");
            Pulse("Up");
            Assert.Equal((2.0, 1.0, 0.0), (p.Read("N"), p.Read("Full"), p.Read("Empty")));
            Pulse("Down");
            Assert.Equal((1.0, 0.0, 0.0), (p.Read("N"), p.Read("Full"), p.Read("Empty")));
        }
    }
}
