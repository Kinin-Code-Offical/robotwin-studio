using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    public sealed partial class XtensaCore
    {
        // [d8-2-2] The LX6's seven-stage pipeline (core-isa.h: XCHAL_DATA_PIPE_DELAY 2). Every instruction issues in one
        // cycle, but a result can come later, and the instruction that reads it waits: a loaded word is there after three
        // cycles, a float result after four. The figures are the ones that give the cycles Espressif measured on the chip
        // for esp-dsp's hand-written routines (its benchmark table), most of them to the cycle; CoreMark, which had no part
        // in choosing them, comes out at 523 for the data sheet's 505 to 540 (XtensaPipelineTests).

        /// <summary>From a load's issue to the first instruction that can use the word (L8UI … L32I, L32R, LDINC).</summary>
        private const int LoadLatency = 3;

        /// <summary>ADD.S, MUL.S, MADD.S … to the next use. A float load, and a move between the register files, has no wait.</summary>
        private const int FloatLatency = 4;

        /// <summary>MULL, MULUH, MULSH, MUL16; the MAC16 accumulator before RSR; RSR before its result is used.</summary>
        private const int MultiplyLatency = 2;

        /// <summary>A branch, jump, call or return that is taken: the fetched instructions behind it are dropped.</summary>
        private const int TakenBranch = 4;

        /// <summary>A zero-overhead loop's first turn back: its start is fetched again, then the loop runs without a cost.</summary>
        private const int FirstLoopBack = 1;

        // When each register's value can be used, in Cycles: ar0–63, f0–15, the accumulator, m0–3, the booleans; the last
        // entry stands for "none" and is always ready. In a decoded entry 0–15 are the window's a0–a15.
        private const int FloatRegs = 64, Accumulator = 80, MacRegs = 81, Booleans = 85, None = 127;
        private readonly ulong[] _ready = new ulong[128];
        private ulong _lastReady;

        // What each instruction word reads and makes late, worked out once: the word itself (24 bits) over three registers
        // read and one written (7 bits each), the latency (3 bits; 0: nothing late) and whether the accumulator is late too.
        // One word per entry, so that cores on other threads can share it.
        private const int DecodedSize = 8192;
        private static readonly ulong[] Decoded = new ulong[DecodedSize];

        /// <summary>The cycles the instruction at hand waits for its operands; what it makes late itself is noted.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int Interlock(uint insn)
        {
            uint slot = (insn ^ insn >> 11) & (DecodedSize - 1);
            ulong e = Decoded[slot];
            if ((uint)(e >> 40) != insn) Decoded[slot] = e = Decode(insn);
            ulong now = Cycles;
            if (_lastReady <= now)
            {
                if ((e & 7ul << 28) != 0) MakeLate(e, now);
                return 0;
            }

            return Wait(e, now);
        }

        private int Wait(ulong e, ulong now)
        {
            ulong at = now, r = _ready[Register(e)];
            if (r > at) at = r;
            r = _ready[Register(e >> 7)];
            if (r > at) at = r;
            r = _ready[Register(e >> 14)];
            if (r > at) at = r;
            if ((e & 7ul << 28) != 0) MakeLate(e, at);
            return (int)(at - now);
        }

        private void MakeLate(ulong e, ulong at)
        {
            ulong ready = at + (e >> 28 & 7);
            _ready[Register(e >> 21)] = ready;
            if ((e & 1ul << 31) != 0) _ready[Accumulator] = at + MultiplyLatency;
            if (ready > _lastReady) _lastReady = ready;
        }

        private int Register(ulong field)
        {
            int r = (int)(field & 127);
            return r < 16 ? (WindowBase * 4 + r) & 63 : r;
        }

        private static ulong Decode(uint insn)
        {
            int op0 = (int)(insn & 0xF), t = (int)(insn >> 4 & 0xF), s = (int)(insn >> 8 & 0xF), r = (int)(insn >> 12 & 0xF);
            int op1 = (int)(insn >> 16 & 0xF), op2 = (int)(insn >> 20 & 0xF);
            int a = None, b = None, c = None, late = None, latency = 0;
            bool accumulator = false;
            switch (op0)
            {
                case 0x0:
                    switch (op1)
                    {
                        case 0:
                            if (op2 == 0) a = r == 0 ? (t & 0xE) == 8 ? 0 : s : r == 1 ? s : None;   // RET, RETW; JX, CALLXn; MOVSP
                            else if (op2 == 4) a = r < 4 || r >= 0xE ? s : None;                      // SSR, SSL, SSA8x; NSA, NSAU
                            else (a, b) = (op2 == 6 ? None : s, t);                                    // NEG, ABS read at only
                            break;
                        case 1:
                            a = op2 <= 1 || op2 == 0xA || op2 == 8 || op2 == 0xC || op2 == 0xD ? s : None;   // SLLI, SLL, SRC, MUL16
                            b = op2 <= 1 || op2 == 0xA ? None : t;
                            if (op2 == 0xC || op2 == 0xD) (late, latency) = (r, MultiplyLatency);
                            break;
                        case 2:
                            (a, b) = op2 <= 4 ? (Booleans, None) : (s, t);
                            if (op2 >= 8 && op2 <= 0xB) (late, latency) = (r, MultiplyLatency);   // MULL, MULUH, MULSH
                            break;
                        case 3:
                            if (op2 == 0) (a, late, latency) = (r == 1 && s <= 1 ? Accumulator : None, t, MultiplyLatency);   // RSR
                            else if (op2 == 1 || op2 == 0xF) a = t;                                                             // WSR, WUR
                            else if (op2 != 0xE) (a, b) = (s, op2 >= 0xC ? Booleans : op2 >= 4 ? t : None);   // SEXT, CLAMPS; MIN … MOVGEZ; MOVF, MOVT
                            break;
                        case 4:
                        case 5:
                            a = t;   // EXTUI
                            break;
                        case 8:
                            (a, b, c) = (s, t, op2 >= 4 ? FloatRegs + r : None);   // LSX, LSXP; SSX, SSXP
                            break;
                        case 9:
                            (a, b) = (s, op2 == 4 ? t : None);   // L32E, S32E
                            if (op2 == 0) (late, latency) = (t, LoadLatency);
                            break;
                        case 0xA:
                            if (op2 == 0xC || op2 == 0xD) (a, late, latency) = (s, FloatRegs + r, FloatLatency);   // FLOAT.S, UFLOAT.S
                            else if (op2 == 0xF)
                            {
                                // MOV.S, ABS.S, NEG.S, RFR, WFR: no wait; the divide and root helpers as the arithmetic
                                a = t == 5 ? s : FloatRegs + s;
                                if (t >= 7) (late, latency) = (FloatRegs + r, FloatLatency);
                            }
                            else if (op2 >= 8) (a, late, latency) = (FloatRegs + s, r, FloatLatency);   // ROUND.S … UTRUNC.S
                            else
                            {
                                (a, b, c) = (FloatRegs + s, FloatRegs + t, op2 >= 4 ? FloatRegs + r : None);   // MADD.S … add to their own register
                                (late, latency) = (FloatRegs + r, FloatLatency);
                            }

                            break;
                        case 0xB:
                            if (op2 < 8) (a, b, late, latency) = (FloatRegs + s, FloatRegs + t, Booleans, FloatLatency);   // the comparisons
                            else (a, b, c) = (FloatRegs + s, op2 >= 0xC ? Booleans : t, FloatRegs + r);
                            break;
                    }

                    break;
                case 0x1:
                    (late, latency) = (t, LoadLatency);   // L32R
                    break;
                case 0x2:
                    if (r != 0xA) a = s;                                     // all but MOVI
                    if (r is 4 or 5 or 6 or 0xE or 0xF) b = t;               // the stores, S32C1I
                    if (r is 0 or 1 or 2 or 9 or 0xB or 0xE) (late, latency) = (t, LoadLatency);
                    break;
                case 0x3:
                    (a, b) = (s, (r & 4) != 0 ? FloatRegs + t : None);      // LSI, LSIP; SSI, SSIP
                    break;
                case 0x4:
                {
                    bool load = op2 is 0 or 1 or 4 or 5 or 8 or 9, multiply = op2 <= 7;
                    if (load || op2 == 7 || op2 == 3) a = s;
                    if (multiply && op2 != 7 && op2 != 3) b = MacRegs + (r >> 2 & 1);
                    if (multiply) c = op2 >= 4 ? t : MacRegs + 2 + (t >> 2 & 1);
                    if (load) (late, latency, accumulator) = (MacRegs + (r & 3), LoadLatency, multiply);
                    else if (multiply) (late, latency) = (Accumulator, MultiplyLatency);
                    break;
                }

                case 0x6:
                    a = (t & 3) == 0 ? None : t == 7 && r < 2 ? Booleans : s;   // J; BF, BT; BEQZ … ENTRY, LOOP
                    break;
                case 0x7:
                    (a, b) = (s, (r & 6) == 6 ? None : t);                     // BBCI, BBSI test a fixed bit
                    break;
                case 0x8:
                    (a, late, latency) = (s, t, LoadLatency);                   // L32I.N
                    break;
                case 0x9:
                case 0xA:
                    (a, b) = (s, t);                                            // S32I.N, ADD.N
                    break;
                case 0xB:
                    a = s;                                                      // ADDI.N
                    break;
                case 0xC:
                    a = (t & 8) != 0 ? s : None;                                // BEQZ.N, BNEZ.N; MOVI.N
                    break;
                case 0xD:
                    a = r == 0 ? s : r == 0xF && t < 2 ? 0 : None;              // MOV.N; RET.N, RETW.N
                    break;
            }

            return (ulong)insn << 40 | (accumulator ? 1ul << 31 : 0) | (ulong)latency << 28 | (ulong)late << 21 | (ulong)c << 14 | (ulong)b << 7 | (uint)a;
        }
    }
}
