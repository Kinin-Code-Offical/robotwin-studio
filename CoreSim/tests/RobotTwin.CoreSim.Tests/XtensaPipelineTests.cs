using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d8-2-2] The ESP32 core's cycles are the pipeline's: an instruction waits for a value still on its way. Each figure is
    /// checked alone, then two whole routines against the cycles Espressif publishes for the chip (esp-dsp's benchmark table,
    /// the ESP32 column: a 4 × 4 matrix by a vector 102, a biquad filter over 1024 samples 17442). The wider comparison (21
    /// routines, 15 compiled from C, CoreMark) is in docs/ESP32_MODES.md.
    /// </summary>
    public class XtensaPipelineTests
    {
        private readonly ITestOutputHelper _out;

        public XtensaPipelineTests(ITestOutputHelper output) => _out = output;

        /// <summary>The cycles a stretch takes, less the pair of RSR around nothing.</summary>
        private static int Cycles(string body, string setup = "")
        {
            const string common = "    movi a2, 1\n    wsr.cpenable a2\n    rsync\n    movi a3, 0x3FFB\n    slli a3, a3, 16\n    movi a4, 7\n    movi a5, 9\n    movi a6, 0\n    wfr f0, a6\n    wfr f1, a6\n    wfr f2, a6\n";
            int Run(string b) => (int)XtensaAsm.Run(common + setup + "    nop\n    nop\n    nop\n    nop\n    rsr.ccount a2\n" + b + "    rsr.ccount a15\n    sub a2, a15, a2\n").Core.A(2);
            return Run(body) - Run("");
        }

        [XtensaAsmFact]
        public void AValueIsUsedWhenItIsThere()
        {
            Assert.Equal(2, Cycles("    add a7, a4, a5\n    add a8, a7, a4\n"));                      // an ALU result at once
            Assert.Equal(2 + 2, Cycles("    l32i a7, a3, 0\n    add a8, a7, a4\n"));                  // a loaded word two cycles later
            Assert.Equal(3 + 1, Cycles("    l32i a7, a3, 0\n    nop\n    add a8, a7, a4\n"));         // one of them used for something else
            Assert.Equal(4, Cycles("    l32i a7, a3, 0\n    nop\n    nop\n    add a8, a7, a4\n"));
            Assert.Equal(2, Cycles("    l32i a7, a3, 0\n    add a8, a4, a5\n"));                      // nobody waits for what is not read
            Assert.Equal(2, Cycles("    l32i a7, a3, 0\n    slli a8, a4, 25\n"));                     // a shift amount is no register
            Assert.Equal(2 + 1, Cycles("    mull a7, a4, a5\n    add a8, a7, a4\n"));
            Assert.Equal(2 + 3, Cycles("    mul.s f3, f0, f1\n    add.s f4, f3, f2\n"));
            Assert.Equal(2, Cycles("    lsi f3, a3, 0\n    add.s f4, f3, f2\n"));                     // a float load does not hold the FPU
            Assert.Equal(2 + 3, Cycles("    mul.s f3, f0, f1\n    ssi f3, a3, 0\n"));
        }

        [XtensaAsmFact]
        public void ATakenBranchDropsWhatWasFetched()
        {
            Assert.Equal(1, Cycles("    beqz a4, 1f\n1:\n"));       // a4 = 7: not taken
            Assert.Equal(4, Cycles("    bnez a4, 1f\n1:\n"));
            Assert.Equal(4, Cycles("    j 1f\n1:\n"));
            // a counted loop of n turns over one instruction: the LOOP, n turns, one more at the first turn back
            Assert.Equal(1 + 100 + 1, Cycles("    loop a7, 1f\n    addi a8, a8, 1\n1:\n", "    movi a7, 100\n"));
            Assert.Equal(1 + 1, Cycles("    loop a7, 1f\n    addi a8, a8, 1\n1:\n", "    movi a7, 1\n"));
        }

        [XtensaAsmFact]
        public void AFloatPointerStepsAfterItsWordIsReadOrWritten()
        {
            // *p++ (esp-dsp's filters and transforms): the first word is the one at the pointer, not the one after it
            var (core, _) = XtensaAsm.Run(@"
    movi a2, 1
    wsr.cpenable a2
    rsync
    movi a3, 0x3FFB
    slli a3, a3, 16
    movi a4, 11
    s32i a4, a3, 0
    movi a4, 22
    s32i a4, a3, 4
    movi a4, 33
    s32i a4, a3, 8
    movi a9, 8
    mov a8, a3
    lsip f1, a8, 4
    lsxp f2, a8, a9
    rfr a5, f1
    rfr a6, f2
    sub a7, a8, a3
    addi a8, a3, 32
    ssip f2, a8, 4
    ssxp f1, a8, a9
    l32i a10, a3, 32
    l32i a11, a3, 36
    sub a12, a8, a3
");
            Assert.Equal(new uint[] { 11, 22, 12 }, new[] { core.A(5), core.A(6), core.A(7) });
            Assert.Equal(new uint[] { 22, 11, 44 }, new[] { core.A(10), core.A(11), core.A(12) });
        }

        [XtensaAsmFact]
        public void AMatrixTimesAVectorTakesTheChipsCycles()
        {
            // y = A·x for a 4 × 4 A, rows from a2, x from a3, y to a4: four products added in one register, each waiting for the last
            const string routine = @"
    j 2f
    .align 4
mulv:
    entry a1, 16
    movi a5, 0
    movi a6, 4
    lsi f12, a3, 0
    lsi f13, a3, 4
    lsi f14, a3, 8
    lsi f15, a3, 12
    loopnez a6, 1f
    wfr f0, a5
    lsi f2, a2, 0
    madd.s f0, f2, f12
    lsi f3, a2, 4
    madd.s f0, f3, f13
    lsi f4, a2, 8
    madd.s f0, f4, f14
    lsi f5, a2, 12
    madd.s f0, f5, f15
    addi a2, a2, 16
    ssi f0, a4, 0
    addi a4, a4, 4
1:
    movi.n a2, 0
    retw.n
    .align 4
2:
";
            int cycles = Cycles("    mov a10, a3\n    mov a11, a3\n    mov a12, a3\n    call8 mulv\n", routine);
            _out.WriteLine($"4 × 4 by 4: {cycles} cycles; the chip 102");
            Assert.InRange(cycles, 99, 105);
        }

        [XtensaAsmFact]
        public void ABiquadFilterTakesTheChipsCycles()
        {
            // direct form II: w = x − a1·w0 − a2·w1, y = b0·w + b1·w0 + b2·w1: nine instructions a sample, seventeen cycles
            const string loop = @"
    loop a7, 1f
    madd.s f9, f7, f5
    mul.s f10, f1, f7
    madd.s f9, f8, f6
    madd.s f10, f9, f0
    madd.s f10, f2, f8
    mov.s f8, f7
    mov.s f7, f9
    lsip f9, a8, 4
    ssip f10, a9, 4
1:
";
            string setup = "    movi a7, 1024\n    mov a8, a3\n    addmi a9, a3, 0x4000\n" + string.Concat(System.Linq.Enumerable.Select(new[] { 5, 6, 7, 8, 9 }, f => $"    wfr f{f}, a6\n"));
            int cycles = Cycles(loop, setup);
            _out.WriteLine($"1024 samples: {cycles} cycles, {cycles / 1024.0:F2} each; the chip 17442 with its call");
            Assert.InRange(cycles, 17442 * 0.995, 17442);
        }
    }
}
